// Sendesignale der digitalen Betriebsarten: Text prüfen, Tonbereich, Takt und Signalerzeugung; Vorlagen.
#nullable enable
using System;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Angaben aus der Bedienung. AudioHz: Tonlage (CW/PSK31 Träger, RTTY Mitte, WSPR Mitte, FT8/FT4 tiefster Ton).</summary>
internal sealed record TxRequest(string Mode, string Text, double AudioHz, int Wpm = 20, int RttyBaudX100 = 4545, int RttyShiftHz = 170, string Variant = "", FtxProtocol? Js8 = null);

/// <summary>Fertig geprüftes Sendesignal. Render(Abtastrate, unteres Seitenband) liefert den Ton mit Amplitude 1.</summary>
internal sealed record TxSignal(string Mode, string Text, double LowHz, double HighHz, Func<int, bool, float[]> Render)
{
    internal bool UsbOnly => Mode is "FT8" or "FT4" or "JS8" or "WSPR" or "MFSK" or "OLIVIA";
    /// <summary>Betriebsart für das Logbuch: bei MFSK und Olivia mit der Variante, z. B. „MFSK16“.</summary>
    internal string LogMode { get => field ?? Mode; init; }
    internal int CwToneHz { get; init; }
    /// <summary>Schwankende Hüllkurve: Die ALC würde das Signal verzerren und verbreitern. Olivia blendet die Töne ineinander. Alle anderen Verfahren senden immer nur einen Ton.</summary>
    internal static bool IsLinear(string mode) => mode is "PSK31" or "OLIVIA";
    /// <summary>JS8: Geschwindigkeit; lange Meldungen bestehen aus mehreren Durchgängen, jeder ein eigenes Signal.</summary>
    internal FtxProtocol? Js8 { get; init; }
    internal int Part { get; init; } = 1;
    internal int Parts { get; init; } = 1;
    /// <summary>JS8: Text bis zum Ende dieses Teils im Verhältnis zur ganzen Meldung (0 … 1).</summary>
    internal double Share { get; init; } = 1;
    /// <summary>Folgender Teil, null = der letzte.</summary>
    internal TxSignal? Next { get; init; }
    /// <summary>JS8: längste Meldung; danach muss man neu auf „Senden“ drücken.</summary>
    internal const int Js8MaxSeconds = 300;

    /// <summary>Takt in Sekunden (FT8 15, FT4 7,5, WSPR 120); 0 = Beginn jederzeit.</summary>
    internal double Period { get => field > 0 ? field : Js8?.SlotSeconds ?? PeriodOf(Mode); init; }
    /// <summary>Beginn des Tons nach dem Taktanfang.</summary>
    internal double StartOffset => Js8?.StartDelay ?? (Mode == "WSPR" ? 1.0 : Period > 0 ? 0.5 : 0);

    /// <summary>
    /// FT8/FT4: So viel später als geplant darf der Ton noch einsetzen. Der Anfang fehlt dann, der Rest liegt genau im Takt;
    /// die Fehlerkorrektur der Gegenstation gleicht das aus. 0 = nur pünktlich.
    /// </summary>
    internal double MaxLateSeconds => Mode switch { "FT8" => 2.5, "FT4" => 1.0, "JS8" => Js8 is { SlotSeconds: >= 15 } ? 1.5 : 1.0, _ => 0 };

    internal static double PeriodOf(string mode) => mode switch { "FT8" or "JS8" => 15, "FT4" => 7.5, "WSPR" => 120, _ => 0 };
    internal static bool CanSend(string mode) => mode is "CW" or "RTTY" or "PSK31" or "FT8" or "FT4" or "JS8" or "WSPR" or "SSTV" or "MFSK" or "OLIVIA";
    /// <summary>Freier Text ohne festen Takt: Verbindungen in Klartext, Rufzeichen im Text sind anklickbar.</summary>
    internal static bool IsText(string mode) => mode is "CW" or "RTTY" or "PSK31" or "MFSK" or "OLIVIA";
    /// <summary>MFSK und Olivia: längste Sendung am Stück; das Gerät schaltet nach TxJob.HardLimitSeconds in jedem Fall ab.</summary>
    internal const int LongestText = 120;

    /// <summary>Nummer des Takts seit 1970 (gerade/ungerade wie bei WSJT-X: FT8 gerade = Sekunde 0 und 30).</summary>
    internal static long SlotIndex(DateTimeOffset time, double period) => (long)Math.Floor(time.ToUnixTimeMilliseconds() / (period * 1000));

    /// <summary>Beginn des nächsten Tons, der mindestens lead Sekunden entfernt ist. parity: 0/1 = nur gerade/ungerade Takte, sonst jeder.</summary>
    internal static DateTimeOffset NextStart(DateTimeOffset now, double period, double offset, int parity, double lead)
    {
        long n = SlotIndex(now, period);
        while (true)
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round((n * period + offset) * 1000));
            if ((parity is not (0 or 1) || n % 2 == parity) && (start - now).TotalSeconds >= lead) return start;
            n++;
        }
    }

    /// <summary>Prüft Text und Tonlage. Bei Fehlern null und eine Meldung für die Anzeige.</summary>
    internal static TxSignal? Create(TxRequest r, string myCall, out string error)
    {
        error = "";
        string text = r.Text.Trim();
        double f = r.AudioHz;
        if (text.Length == 0) { error = L.T("Kein Sendetext: „Vorlage“ setzt einen fertigen Text ein, oder selbst etwas eintippen."); return null; }
        TxSignal? signal = null;
        switch (r.Mode)
        {
            case "CW":
                f = Math.Round(f / 10) * 10;
                if (Reject(CwEncoder.Unsupported(text), out error)) return null;
                if (CwEncoder.Morse(text).Length == 0) { error = L.T("Kein Sendetext: „Vorlage“ setzt einen fertigen Text ein, oder selbst etwas eintippen."); return null; }
                int wpm = Math.Clamp(r.Wpm, 5, 50);
                signal = new("CW", text, f - 60, f + 60, (rate, _) => CwEncoder.Audio(text, rate, f, wpm)) { CwToneHz = (int)f };
                break;
            case "RTTY":
                if (Reject(RttyEncoder.Unsupported(text), out error)) return null;
                double half = r.RttyShiftHz / 2.0;
                // Üblich ist: Mark = höhere Sendefrequenz. Im unteren Seitenband ist das der tiefere Ton.
                signal = new("RTTY", text, f - half - 100, f + half + 100, (rate, lsb) =>
                    RttyEncoder.Audio("\n" + text + "\n", rate, f + half, r.RttyShiftHz, r.RttyBaudX100 / 100.0, reverse: lsb));
                break;
            case "PSK31":
                if (Reject(new string(text.Where(c => c > 126 || c < 32 && c != '\n' && c != '\r').Distinct().ToArray()), out error)) return null;
                signal = new("PSK31", text, f - 40, f + 40, (rate, _) => Array.ConvertAll(Psk31Encoder.Audio(text + "\n", rate, f, 1.0), v => v / 32768f));
                break;
            case "MFSK":
                if (Reject(ByteText.Unsupported(text), out error)) return null;
                var mfsk = MfskVariant.Find(r.Variant);
                if (TooLong(MfskEncoder.Seconds(text, mfsk), out error)) return null;
                signal = new("MFSK", text, f - mfsk.Bandwidth / 2, f + mfsk.Bandwidth / 2, (rate, _) => MfskEncoder.Audio(text, rate, f, mfsk)) { LogMode = "MFSK" + mfsk.Name };
                break;
            case "OLIVIA":
                if (Reject(ByteText.Unsupported(text), out error)) return null;
                var olivia = OliviaVariant.Find(r.Variant);
                if (TooLong(OliviaEncoder.Seconds(text + "\n", olivia), out error)) return null;
                signal = new("OLIVIA", text, f - olivia.Bandwidth / 2.0, f + olivia.Bandwidth / 2.0, (rate, _) => OliviaEncoder.Audio(text + "\n", rate, f, olivia)) { LogMode = "OLIVIA " + olivia.Name };
                break;
            case "FT8" or "FT4":
                var protocol = r.Mode == "FT8" ? FtxProtocol.Ft8 : FtxProtocol.Ft4;
                text = text.ToUpperInvariant();
                if (FtxEncoder.Tones(protocol, text) is not { } tones)
                {
                    var calls = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(c => c.Trim('<', '>')).ToArray();
                    error = calls.Length == 2 && calls.All(c => Ftx.IsCall(c) && !Ftx.IsStandard(c))
                        ? L.F("{0} überträgt keinen Rapport zwischen zwei langen oder zusammengesetzten Rufzeichen.", r.Mode)
                        : L.F("Dieser Text passt nicht in eine {0}-Meldung (freier Text: höchstens 13 Zeichen).", r.Mode);
                    return null;
                }
                signal = new(r.Mode, text, f, f + (r.Mode == "FT8" ? 50 : 84), (rate, _) => FtxEncoder.Audio(protocol, tones, rate, f));
                break;
            case "JS8":
                return CreateJs8(text, f, r.Js8 ?? FtxProtocol.Js8Normal, myCall, out error);
            case "WSPR":
                var p = text.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                byte[]? symbols = p.Length == 3 && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int dbm) ? WsprEncoder.Symbols(p[0], p[1], dbm) : null;
                if (symbols is null) { error = L.T("WSPR braucht „Rufzeichen Locator dBm“, z. B. K1ABC FN42 37 (Leistung: 0, 3, 7, 10 … 60 dBm; Rufzeichen ohne Zusatz)."); return null; }
                if (p[0] != myCall) { error = L.T("WSPR: Das Rufzeichen im Text ist nicht das eigene."); return null; }
                if (f is < 1400 or > 1600) { error = L.T("WSPR: Der Ton muss zwischen 1400 und 1600 Hz liegen."); return null; }
                signal = new("WSPR", string.Join(' ', p), f - 5, f + 5, (rate, _) => WsprEncoder.Audio(symbols, rate, f));
                break;
            default:
                error = L.T("Senden geht in CW, RTTY, SSTV, PSK31, MFSK, Olivia, FT8, FT4, JS8 und WSPR – bitte oben eine dieser Betriebsarten wählen.");
                return null;
        }
        if (OutOfRange(signal.LowHz, signal.HighHz, out error)) return null;
        return signal;

    }

    private static bool TooLong(double seconds, out string message)
    {
        message = seconds <= LongestText ? "" : L.F("Der Text ist zu lang: Er braucht {0} s, am Stück gehen höchstens {1} s. Bitte kürzen oder eine schnellere Variante wählen.", Math.Ceiling(seconds), LongestText);
        return message.Length > 0;
    }

    private static bool Reject(string bad, out string message)
    {
        message = bad.Length == 0 ? "" : L.F("Diese Zeichen lassen sich nicht senden: {0}", bad);
        return bad.Length > 0;
    }

    private static bool OutOfRange(double low, double high, out string message)
    {
        bool outside = low < 200 || high > 2900;
        message = outside ? L.T("Der Ton liegt außerhalb des Sendebereichs (200–2900 Hz).") : "";
        return outside;
    }

    /// <summary>JS8: Meldung in Teile zerlegen, je Teil ein Durchgang.</summary>
    private static TxSignal? CreateJs8(string text, double f, FtxProtocol speed, string myCall, out string error)
    {
        if (Reject(Js8Text.Unsupported(text), out error)) return null;
        text = Js8Text.Clean(text);
        double high = f + 8 * speed.ToneSpacing;
        if (OutOfRange(f, high, out error)) return null;
        // Nur ein Rufzeichen: Der Klick auf eine Station setzt es schon ein, die Meldung fehlt noch
        var parts = Js8Text.IsCall(text) ? [] : Js8Text.Frames(myCall, Grid4(ShortwaveInfo.MyLocator), text, speed != FtxProtocol.Js8Normal);
        if (parts.Count == 0) { error = L.T("Kein Sendetext: „Vorlage“ setzt einen fertigen Text ein, oder selbst etwas eintippen."); return null; }
        if (parts.Count * speed.SlotSeconds > Js8MaxSeconds)
        {
            error = L.F("Die Meldung ist zu lang: {0}. Erlaubt sind höchstens {1} Minuten.", Js8Length(parts.Count, speed), Js8MaxSeconds / 60);
            return null;
        }
        double all = parts.Sum(x => x.Text.Length), done = all;
        TxSignal? next = null;
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var tones = speed.TonesFor(parts[i].Payload);
            next = new("JS8", text, f, high, (rate, _) => FtxEncoder.Audio(speed, tones, rate, f)) { Js8 = speed, Part = i + 1, Parts = parts.Count, Share = done / all, Next = next };
            done -= parts[i].Text.Length;
        }
        return next;
    }

    /// <summary>Umfang einer JS8-Meldung, z. B. „4 Teile · 1:00“.</summary>
    internal static string Js8Length(int parts, FtxProtocol speed)
    {
        int seconds = (int)(parts * speed.SlotSeconds);
        return (parts == 1 ? L.T("1 Teil") : L.F("{0} Teile", parts)) + $" · {seconds / 60}:{seconds % 60:00}";
    }

    /// <summary>SSTV-Bild (RGB in der Größe des Verfahrens). Die Tonlage ist fest: 1100 bis 2300 Hz.</summary>
    internal static TxSignal Picture(SstvModeSpec mode, byte[] rgb)
        => new("SSTV", mode.Name, SstvEncoder.LowHz, SstvEncoder.HighHz, (rate, _) => SstvEncoder.Audio(mode, rgb, rate));

    /// <summary>Dauerton zum Einstellen des Pegels (ALC), höchstens 10 s.</summary>
    internal static TxSignal LevelTone(double hz)
    {
        hz = Math.Clamp(hz, 300, 2800);
        return new("TUNE", "", hz - 10, hz + 10, (rate, _) =>
        {
            var tone = new float[rate * 10];
            for (int i = 0; i < tone.Length; i++) tone[i] = (float)Math.Sin(2 * Math.PI * hz * i / rate);
            return tone;
        });
    }

    /// <summary>Prüfton zum Einmessen: gleiche Tonhöhe, Pegel steigt in den Stufen von LevelCalibration; insgesamt unter 10 s. Mit Pegel 1 senden.</summary>
    internal static TxSignal LevelSweep(double hz)
    {
        hz = Math.Clamp(hz, 300, 2800);
        return new("TUNE", "", hz - 10, hz + 10, (rate, _) =>
        {
            int step = (int)(rate * LevelCalibration.StepSeconds);
            var tone = new float[step * LevelCalibration.Steps.Length];
            double level = 0, slope = 1.0 / (rate / 100); // weiche Übergänge, höchstens 10 ms
            for (int i = 0; i < tone.Length; i++)
            {
                level = Math.Min(level + slope, LevelCalibration.Steps[i / step] / 100.0);
                tone[i] = (float)(level * Math.Sin(2 * Math.PI * hz * i / rate));
            }
            return tone;
        });
    }

    /// <summary>Signal auf 16 Bit mit Pegel (0 … 1); 5 ms weiche Flanken an Anfang und Ende gegen Knackser.</summary>
    internal static short[] ToPcm(float[] signal, int rate, double level)
    {
        var pcm = new short[signal.Length];
        new TxStream(SoftEdges(signal, rate), rate, level).Read(pcm);
        return pcm;
    }

    /// <summary>5 ms weiche Flanken an Anfang und Ende gegen Knackser (ändert das Signal selbst).</summary>
    internal static float[] SoftEdges(float[] signal, int rate)
    {
        int ramp = Math.Min(rate / 200, signal.Length / 2);
        for (int i = 0; i < ramp; i++)
        {
            double env = (1 - Math.Cos(Math.PI * i / ramp)) / 2;
            signal[i] = (float)(signal[i] * env);
            signal[^(i + 1)] = (float)(signal[^(i + 1)] * env);
        }
        return signal;
    }

    /// <summary>Verspäteter Beginn: die ersten Sekunden weglassen, mit weicher Flanke.</summary>
    internal static float[] CutStart(float[] pcm, int rate, double seconds)
    {
        int skip = Math.Clamp((int)Math.Round(seconds * rate), 0, pcm.Length);
        var rest = pcm[skip..];
        int ramp = Math.Min(rate / 200, rest.Length);
        for (int i = 0; i < ramp; i++) rest[i] = (float)(rest[i] * (1 - Math.Cos(Math.PI * i / ramp)) / 2);
        return rest;
    }

    // ---------------------------------------------------------------- Vorlagen

    /// <summary>Vierstelliger Locator oder "".</summary>
    internal static string Grid4(string? locator)
    {
        string l = (locator ?? "").Trim().ToUpperInvariant();
        return l.Length >= 4 && l[0] is >= 'A' and <= 'R' && l[1] is >= 'A' and <= 'R' && char.IsAsciiDigit(l[2]) && char.IsAsciiDigit(l[3]) ? l[..4] : "";
    }

    /// <summary>CQ-Ruf bzw. WSPR-Bakentext mit eigenem Rufzeichen und Locator.</summary>
    internal static string Template(string mode, string myCall, string? locator, double watts)
    {
        string grid = Grid4(locator);
        return mode switch
        {
            "FT8" or "FT4" => $"CQ {myCall} {(myCall.Length == 0 || Ftx.IsStandard(myCall) ? grid : "")}".Trim(), // sonst ist für den Locator kein Platz
            "JS8" => $"CQ CQ CQ {grid}".Trim(), // das eigene Rufzeichen steckt im Rahmen
            "WSPR" => $"{myCall} {(grid.Length > 0 ? grid : "????")} {(watts > 0 ? Dbm(watts) : "")}".TrimEnd(),
            "SSTV" => $"CQ SSTV DE {myCall}",
            _ => $"CQ CQ CQ DE {myCall} {myCall} {myCall} PSE K"
        };
    }

    /// <summary>Kurzes Beispiel für das leere Textfeld.</summary>
    internal static string Example(string mode, string myCall, string? locator)
    {
        string call = myCall.Length > 0 ? myCall : "K1ABC";
        return mode switch
        {
            "WSPR" => L.T("Rufzeichen Locator dBm"),
            "FT8" or "FT4" => L.F("z. B. {0}", $"CQ {call} {(myCall.Length > 0 ? Grid4(locator) : "FN42")}".Trim()),
            "JS8" => L.F("z. B. {0}", "K1ABC SNR?"),
            "SSTV" => L.F("z. B. {0}", $"CQ SSTV DE {call}"),
            "CW" or "RTTY" or "PSK31" or "MFSK" or "OLIVIA" => L.F("z. B. {0}", $"CQ CQ DE {call} {call} PSE K"),
            _ => ""
        };
    }

    /// <summary>
    /// WSPR-Text ist durch Rufzeichen, Locator und Leistung festgelegt: leeres Feld oder bisherige Vorlage durch den aktuellen Text ersetzen,
    /// selbst Geschriebenes behalten. Ohne Rufzeichen oder Locator bleibt das Feld leer; ist die Leistung unbekannt (≤ 0), fehlt die dBm-Zahl.
    /// </summary>
    internal static string FillWspr(string current, string lastTemplate, string myCall, string? locator, double watts)
        => current.Trim().Length > 0 && current != lastTemplate ? current
            : myCall.Length == 0 || Grid4(locator).Length == 0 ? "" : Template("WSPR", myCall, locator, watts);

    /// <summary>Am Gerät eingestellte Leistung in Watt, -1 = nicht sicher bekannt.</summary>
    internal static int SetWatts(RigProfile rig, long hz, int powerW) => powerW > 0 && rig.SetPowerKnown(hz) ? powerW : -1;

    /// <summary>dBm-Zahl eines vollständigen WSPR-Texts, sonst null.</summary>
    internal static int? WsprDbm(string text)
        => text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } p && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int dbm) ? dbm : null;

    /// <summary>Leistung (größer 0 W) auf die bei WSPR erlaubten Stufen (0, 3, 7, 10 … 60 dBm).</summary>
    internal static int Dbm(double watts)
    {
        double exact = 10 * Math.Log10(watts * 1000);
        return Enumerable.Range(0, 61).Where(v => v % 10 is 0 or 3 or 7).MinBy(v => Math.Abs(v - exact));
    }
}
