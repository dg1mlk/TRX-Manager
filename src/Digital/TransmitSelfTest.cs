// Selbsttest „Senden“: Signale erzeugen und zurückdecodieren, Ablauf mit simulierten Geräten, Sicherheitsfälle. Sendet nie wirklich.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Im Selbsttest läuft keine Nachrichtenschleife: Ohne festen Kontext käme „await“ aus der Oberfläche auf einem anderen Thread zurück.</summary>
internal sealed class UiContext : IDisposable
{
    private readonly SynchronizationContext? before = SynchronizationContext.Current;
    private readonly bool auto = System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall;
    private readonly System.Windows.Forms.WindowsFormsSynchronizationContext context = new();

    public UiContext()
    {
        System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(context);
    }

    public void Dispose()
    {
        System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = auto;
        SynchronizationContext.SetSynchronizationContext(before);
        // context nicht freigeben: Eine beim Schließen abgebrochene Sendung meldet ihr Ende erst danach
    }
}

internal static class TransmitSelfTest
{
    private const string Call = "W9XYZ";
    internal static readonly AudioOutputDevice Device = new(0, "Test");
    private static readonly object gate = new();
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        lock (gate) if (!condition) { ok = false; log.WriteLine("  Senden FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        return All(output, "Senden: Bandgrenzen, Vorlagen, Takt, Rückdecodieren, FT-991A/Icom/Kenwood simuliert, Zeitgrenze, Abbruch, Fehlerfälle, WLAN-Ton ", () =>
        {
            TxGuard.SetCallsign("");
            Locked();
            TxGuard.SetCallsign(Call);
            Plans();
            Texts();
            Slots();
            Cycle();
            Power();
            // Signale und Geräteabläufe sind unabhängig voneinander: gleichzeitig prüfen
            Together(RoundTrips, Rigs, Failures, ReleaseRetries, Network, Voice, ModInput, Calibrate, KeyedAtRadio, Shifted, LevelWhileSending, PowerWhileSending);
            Together(SlowRadio, SlowKeying, KnownKeyingBeforeSlot, IcomMemoryWhileSending, LostAnswers);
            SilenceWhileSending(); // rechnet lange auf allen Kernen und würde die Zeitprüfungen stören
            SpectrumTempo();
            Pairs();
            SliderSteps();
            if (OperatingSystem.IsWindows()) { Layout(); Numbers(); Warnings(); SendStop(); LevelSlider(); LevelPerBand(); SstvPictures(); ShiftWarning(); ShiftDisplay(); TableWidth(); BarLayout(); BarRows(); HeadButtons(); TabRow(); PreampByBand(); NothingTwice(); TxLamp(); SpectrumAfterSending(); }
            CallsignRemoved(); // ändert die gemeinsame Freigabe: allein
        });
    }

    /// <summary>Messen Echtzeit: nicht neben den rechenintensiven Prüfungen (auf GitHub nur wenige Kerne).</summary>
    public static bool RunTiming(TextWriter output)
    {
        return All(output, "Senden: Takt in Echtzeit, am Gerät verstellt, Ablage beim Kanalwechsel ", () =>
        {
            Timed();
            MovedWhileWaiting();
            ChannelShift(); // wechselt das gemeinsame Gerät: allein
        });
    }

    public static bool RunWsprSeries(TextWriter output)
    {
        return All(output, "Senden: WSPR-Serie ", () => { if (OperatingSystem.IsWindows()) WsprSeries(); });
    }

    /// <summary>
    /// Gleichzeitig, jede Prüfung in einem eigenen Thread. Sie warten viel; aus dem Thread-Pool genommen, fehlten dessen Threads auf Rechnern mit wenigen
    /// Kernen dem Sendeablauf selbst: Der Ton begann Sekunden zu spät.
    /// </summary>
    private static void Together(params Action[] tests)
        => Task.WaitAll(tests.Select(test => Task.Factory.StartNew(test, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray());

    private static bool All(TextWriter output, string what, Action tests)
    {
        log = output; ok = true;
        string keep = TxGuard.Callsign;
        try { TxGuard.SetCallsign(Call); tests(); }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine(what + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    // ---------------------------------------------------------------- Hilfen

    /// <summary>Tonausgabe, die nur mitschreibt.</summary>
    internal sealed class FakeSink : ITxAudioSink
    {
        public Func<bool>? Keyed;
        public Action<CancellationToken>? OnPlay;
        public short[]? Played;
        public bool KeyedWhilePlaying;
        public DateTimeOffset PlayedAt;
        public int SampleRate => 48000;
        public double LatencySeconds => 0;
        public TxStream? Audio;
        /// <summary>Nicht alles auf einmal holen: Der Test liest in OnPlay selbst.</summary>
        public bool Blockwise;
        public void Play(TxStream audio, CancellationToken cancel)
        {
            PlayedAt = TimeSync.UtcNow;
            KeyedWhilePlaying = Keyed?.Invoke() ?? false;
            Audio = audio;
            if (!Blockwise) audio.Read(Played = new short[audio.Length]);
            OnPlay?.Invoke(cancel);
        }
        public void Dispose() { }
    }

    internal static LiveController Live(ICatTransport transport, RigProfile rig, Action<string>? messages = null)
    {
        var live = new LiveController(() => transport, messages ?? (_ => { }), rig);
        using var ready = new ManualResetEventSlim();
        live.StatusChanged += _ => { try { ready.Set(); } catch (ObjectDisposedException) { } };
        live.Start();
        Check(ready.Wait(10000), rig.Name + ": Live-Betrieb startet nicht");
        return live;
    }

    private static TxSignal Signal(string mode, string text, double hz)
    {
        var signal = TxSignal.Create(new TxRequest(mode, text, hz), Call, out var error);
        return signal ?? throw new InvalidOperationException(mode + ": " + error);
    }

    private static TxResult Send(LiveController live, FakeSink sink, TxSignal signal)
        => new DigitalTransmitter(live.TransmitAsync, _ => sink).SendAsync(signal, Device, 0.5).GetAwaiter().GetResult();

    // ---------------------------------------------------------------- Prüfungen

    private static void Locked()
    {
        var sim = new SimulatedRadio { SimVfo = true };
        var live = Live(sim, RigProfiles.Ft991a);
        var sink = new FakeSink();
        var r = Send(live, sink, Signal("CW", "TEST", 700));
        var direct = live.TransmitAsync(new TxJob { LowHz = 1000, HighHz = 1100, Prepare = _ => 1 }).GetAwaiter().GetResult();
        Check(r.Error != null && !r.WasKeyed && direct.Error != null && !direct.WasKeyed && sink.Played == null && !sim.WrittenCommands.Contains("TX1;"), "ohne Rufzeichen gesendet");
        string? vox = null;
        live.ValueChanged += (key, value) => { if (key == "VOX" && value == "1") vox = value; };
        live.Set(RigProfiles.Ft991a.LiveFuncs.First(f => f.Key == "VOX"), "1");
        Check(live.TransmitAsync(TxJob.Voice()).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null } && vox == null && !sim.WrittenCommands.Contains("TX1;") && !sim.WrittenCommands.Contains("VX1;"), "TX/VOX ohne Rufzeichen");
        live.Stop();
    }

    private static void Plans()
    {
        TxPlan Plan(char mode, long hz, TxJob job, char state = '0') => TxPlan.For(new RadioStatus { Valid = true, Mode = mode, FrequencyHz = hz, State = state }, job);
        var ft8 = new TxJob { Name = "FT8", LowHz = 1500, HighHz = 1550, UsbOnly = true };
        var rtty = new TxJob { Name = "RTTY", LowHz = 1900, HighHz = 2200 };
        var cw = new TxJob { Name = "CW", LowHz = 640, HighHz = 760, CwToneHz = 700 };
        var a = Plan('2', 14074000, ft8);
        Check(a.Error == null && a.Mode == 'C' && a.DialHz == 14074000 && !a.Lsb, "USB → DATA-USB");
        Check(Plan('1', 7074000, ft8).Error != null && Plan('4', 145500000, ft8).Error != null && Plan('3', 14060000, ft8).Error != null, "FT8 nur in USB");
        var b = Plan('1', 7045000, rtty);
        Check(b.Error == null && b.Mode == '8' && b.Lsb, "RTTY in LSB → DATA-LSB");
        var c = Plan('3', 14060000, cw);
        Check(c.Error == null && c.Mode == 'C' && c.DialHz == 14059300, "CW: Träger bleibt auf der angezeigten Frequenz");
        Check(Plan('C', 14074000, ft8, '1').Error != null, "Speicherbetrieb: nicht senden");
        // Bandgrenzen gelten für das ausgesendete Signal, nicht für die Anzeige
        Check(Plan('C', 14348600, ft8).Error != null && Plan('C', 13998600, ft8).Error == null && Plan('1', 7001000, rtty).Error != null
            && Plan('1', 4585000, rtty).Error != null && Plan('C', 27000000, ft8).Error != null && Plan('C', 5357000, ft8).Error == null, "Bandgrenzen");
        foreach (var p in DigitalPresets.All.Where(p => p.Band != "DWD" && TxSignal.CanSend(p.Mode) && p.RigMode != "FM"))
        {
            var s = p.Mode == "SSTV" ? TxSignal.Picture(SstvEncoder.Find("Martin M1")!, []) : Signal(p.Mode, p.Mode == "WSPR" ? Call + " JO31 37" : p.Mode.StartsWith("FT", StringComparison.Ordinal) ? "CQ " + Call : "TEST", p.Mode == "CW" ? 700 : p.AudioCenterHz);
            char mode = RigControl.ModeCode(p.RigMode, p.DialHz);
            var plan = Plan(mode, p.DialHz, new TxJob { Name = p.Mode, LowHz = s.LowHz, HighHz = s.HighHz, UsbOnly = s.UsbOnly, CwToneHz = s.CwToneHz });
            Check(plan.Error == null, $"Frequenzliste {p.Mode} {p.DialHz}: {plan.Error}");
            Check(Logbook.Adif.BandOf(p.DialHz) == p.Band.Replace(" ", "", StringComparison.Ordinal), $"Frequenzliste {p.Mode} {p.DialHz}: Band im Logbuch");
        }
        PresetsPerRig();
    }

    /// <summary>2 m und 70 cm nur bei Geräten, die dort empfangen; der Klick stellt Band und Betriebsart wirklich ein.</summary>
    private static void PresetsPerRig()
    {
        bool Until(Func<bool> done) => SpinWait.SpinUntil(done, 8000);
        var ft8 = new TxJob { Name = "FT8", LowHz = 1500, HighHz = 1550, UsbOnly = true };
        foreach (var fm in DigitalPresets.All.Where(p => p.RigMode == "FM")) Check(TxPlan.For(new RadioStatus { Valid = true, Mode = '4', FrequencyHz = fm.DialHz, State = '0' }, ft8).Error != null && fm.Note.Contains("nur Empfang", StringComparison.Ordinal), "FM: nur Empfang");
        var keep = RigProfiles.Current;
        try
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                string[] offered = DigitalPresets.For("FT8").Select(p => p.Band).ToArray();
                Check(offered.Contains("2 m") == rig.InRxRange(144174000) && offered.Contains("70 cm") == rig.InRxRange(432174000) && offered.Contains("20 m") == rig.InRxRange(14074000), "Frequenzliste " + rig.Id);
            }
            Check(!RigProfiles.Ic7300.InRxRange(144174000) && !RigProfiles.Ts590s.InRxRange(432174000) && RigProfiles.Ic7110.InRxRange(432174000), "Bänder der Geräte");
            RigProfiles.Current = RigProfiles.Ic7110;
            var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14074000 };
            RadioStatus? now = null;
            var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            live.StatusChanged += s => Volatile.Write(ref now, s);
            var control = new RigControl(() => live);
            live.Start();
            try
            {
                Check(Until(() => Volatile.Read(ref now) is { Valid: true }), "2 m/70 cm: kein Gerätestand");
                foreach (long hz in new[] { 144174000L, 432174000, 14074000 })
                {
                    var p = DigitalPresets.For("FT8").Single(x => x.DialHz == hz);
                    Check(control.Tune(p.DialHz, p.RigMode, "FT8", digital: true) && Until(() => sim.FrequencyHz == hz && Volatile.Read(ref now) is { Mode: 'C' } s && s.FrequencyHz == hz), "Bandwechsel auf " + p.Band);
                }
            }
            finally { live.Stop(); }
        }
        finally { RigProfiles.Current = keep; }
    }

    private static void Texts()
    {
        string? R(string m, int snr = -7)
        {
            var f = new QsoFlow();
            f.Reset("FT8");
            return f.Click(new FtxSpot("FT8", DateTimeOffset.UnixEpoch, snr, 0, 1500, m), Call) ? f.Text(f.Step, Call, "jo31ab") : null;
        }
        Check(R("CQ K1ABC FN42") == "K1ABC W9XYZ JO31" && R("CQ DX K1ABC FN42") == "K1ABC W9XYZ JO31" && R("CQ W9XYZ JO31") == null, "Antwort auf CQ");
        Check(R("W9XYZ K1ABC FN42") == "K1ABC W9XYZ -07" && R("W9XYZ K1ABC -12", 3) == "K1ABC W9XYZ R+03" && R("W9XYZ K1ABC R-12") == "K1ABC W9XYZ RR73"
            && R("W9XYZ K1ABC RR73") == "K1ABC W9XYZ 73" && R("W9XYZ K1ABC RRR") == "K1ABC W9XYZ 73" && R("W9XYZ K1ABC 73") == "K1ABC W9XYZ 73", "Antworten im QSO");
        Check(R("G4ABC K1ABC R-12") == "K1ABC W9XYZ JO31" && R("G4ABC W9XYZ R-12") == null && R("▲ CQ W9XYZ JO31") == null && R("TNX BOB 73 GL") == null && R("CQ DX") == null, "Meldung an andere: anrufen; freier Text und eigene: nichts");
        foreach (var m in new[] { "CQ K1ABC FN42", "W9XYZ K1ABC FN42", "W9XYZ K1ABC -12", "W9XYZ K1ABC R-12", "W9XYZ K1ABC RR73" })
            Check(Ftx.Pack(R(m)!) is { } bits && Ftx.Unpack(bits, new FtxCallHash()) == R(m), "Antwort lässt sich senden: " + R(m));
        Check(TxSignal.Template("FT8", Call, "JO31AB", 0) == "CQ W9XYZ JO31" && TxSignal.Template("WSPR", Call, "JO31", 5) == "W9XYZ JO31 37"
            && TxSignal.Template("FT4", Call, "", 0) == "CQ W9XYZ" && TxSignal.Dbm(0.2) == 23 && TxSignal.Dbm(100) == 50, "Vorlagen");
        Check(TxSignal.FillWspr("", "", Call, "JO31ab", 5) == "W9XYZ JO31 37" && TxSignal.FillWspr("W9XYZ JO31 37", "W9XYZ JO31 37", Call, "JO32", 10) == "W9XYZ JO32 40"
            && TxSignal.FillWspr("W9XYZ JO31 23", "W9XYZ JO31 37", Call, "JO31", 5) == "W9XYZ JO31 23" && TxSignal.FillWspr("mein Text", "", Call, "JO31", 5) == "mein Text"
            && TxSignal.FillWspr("", "", Call, "", 5) == "" && TxSignal.FillWspr("", "", "", "JO31", 5) == "", "WSPR-Text selbst einsetzen");
        // Leistung vom Gerät; nicht sicher bekannt: keine Zahl erfinden
        Check(TxSignal.FillWspr("W9XYZ JO31 37", "W9XYZ JO31 37", Call, "JO31", -1) == "W9XYZ JO31" && TxSignal.FillWspr("W9XYZ JO31", "W9XYZ JO31", Call, "JO31", 1) == "W9XYZ JO31 30"
            && TxSignal.WsprDbm("W9XYZ JO31 30") == 30 && TxSignal.WsprDbm("W9XYZ JO31") == null && TxSignal.Dbm(50) == 47 && TxSignal.Dbm(2) == 33, "WSPR-Leistung im Text");
        Check(TxSignal.SetWatts(RigProfiles.Ic7110, 14095600, 5) == 5 && TxSignal.SetWatts(RigProfiles.Ic7110, 144489000, 50) == 50 && TxSignal.SetWatts(RigProfiles.Ic7110, 14095600, 0) == -1
            && TxSignal.SetWatts(RigProfiles.Ic705, 14095600, 5) == -1 && TxSignal.SetWatts(RigProfiles.Ic7300, 14095600, 20) == 20 && TxSignal.SetWatts(RigProfiles.Ic7300, 70091000, 20) == -1
            && TxSignal.SetWatts(RigProfiles.Ts590s, 14095600, 5) == 5 && TxSignal.SetWatts(RigProfiles.Ic7110, 0, 5) == -1, "Eingestellte Leistung sicher bekannt");
        foreach (var mode in new[] { "CW", "RTTY", "PSK31", "MFSK", "OLIVIA", "FT8", "FT4", "WSPR" }) Check(TxSignal.Example(mode, Call, "JO31").Length > 0, "Beispieltext " + mode);
        Check(TxSignal.Example("FAX", Call, "JO31") == "", "Beispieltext ohne Senden");
        bool Bad(string mode, string text, double hz) => TxSignal.Create(new TxRequest(mode, text, hz), Call, out var e) == null && e.Length > 0;
        Check(Bad("FT8", "DIES IST ZU LANG FUER FT8", 1500) && Bad("CW", "A#B", 700) && Bad("RTTY", "Ä", 2000) && Bad("PSK31", "Grüße", 1000) && Bad("MFSK", "Ω", 1500) && Bad("OLIVIA", new string('X', 400), 1500) && Bad("OLIVIA", "TEST", 260) && Bad("CW", " ", 700)
            && Bad("WSPR", "K1ABC FN42 37", 1500) && Bad("WSPR", "W9XYZ JO31 36", 1500) && Bad("WSPR", "W9XYZ JO31 37", 1000) && Bad("SSTV", "X", 1500)
            && Bad("FT8", "CQ W9XYZ", 2880) && Bad("CW", "E", 210), "ungültige Eingaben abgelehnt");
        AudioOutputDevice speaker = new(0, "Lautsprecher"), usb = new(1, "USB Audio CODEC"), usb2 = new(2, "2- USB Audio CODEC");
        Check(TxAudioOutput.Preferred([speaker, usb], "", false) == usb && TxAudioOutput.Preferred([speaker], "", false) == null
            && TxAudioOutput.Preferred([speaker, usb, usb2], "", false) == null && TxAudioOutput.Preferred([speaker, usb, usb2], usb2.Name, false) == usb2
            && TxAudioOutput.Preferred([speaker, usb], "", true) == null, "Tonausgabe nie von selbst auf die Lautsprecher");
    }

    private static void Slots()
    {
        var t = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        string N(double at, string mode, int parity) => TxSignal.NextStart(t.AddSeconds(at), TxSignal.PeriodOf(mode), mode == "WSPR" ? 1 : 0.5, parity, 2).ToString("mm:ss.f", System.Globalization.CultureInfo.InvariantCulture);
        Check(N(1, "FT8", -1) == "00:15.5" && N(1, "FT8", 0) == "00:30.5" && N(1, "FT8", 1) == "00:15.5" && N(14, "FT8", 1) == "00:45.5"
            && N(1, "FT4", -1) == "00:08.0" && N(1, "FT4", 0) == "00:15.5" && N(1, "WSPR", -1) == "02:01.0" && N(-3, "WSPR", -1) == "00:01.0", "Taktanfang");
        // FT8 darf bis 1,5 s nach dem regulären Beginn noch in den laufenden Takt, aber nur in den richtigen
        double late = 1 - Signal("FT8", "CQ W9XYZ", 1500).MaxLateSeconds;
        string L8(double at, int parity) => TxSignal.NextStart(t.AddSeconds(at), 15, 0.5, parity, late).ToString("mm:ss.f", System.Globalization.CultureInfo.InvariantCulture);
        Check(L8(14.5, 1) == "00:15.5" && L8(16.9, 1) == "00:15.5" && L8(17.1, 1) == "00:45.5" && L8(16, 0) == "00:30.5" && Signal("WSPR", "W9XYZ JO31 37", 1500).MaxLateSeconds == 0, "verspäteter Sendebeginn");
        var cut = TxSignal.CutStart(Enumerable.Repeat(1000f, 1000).ToArray(), 1000, 0.25);
        Check(cut.Length == 750 && cut[0] == 0 && cut[10] == 1000 && TxSignal.CutStart(new float[10], 1000, 5).Length == 0, "Anfang weglassen");
        Check(TxSignal.SlotIndex(t, 15) % 2 == 0 && TxSignal.SlotIndex(t.AddSeconds(15), 15) % 2 == 1, "gerader und ungerader Takt");
    }

    /// <summary>Live-Anzeige: Zyklus beim Empfang, Warten auf den Takt, Restzeit beim Senden, Stopp.</summary>
    private static void Cycle()
    {
        var zero = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000); // durch 120, 15 und 7,5 teilbar: gerader Takt
        string At(string mode, double second, TxTiming? tx = null, bool unconfirmed = false)
        {
            var v = CycleView.At(mode, zero.AddSeconds(second), tx, unconfirmed);
            return $"{v.Phase}|{v.Text}|{v.Fraction.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";
        }
        void Is(string got, CyclePhase phase, string text, string part) => Check(got == $"{phase}|{text}|{part}", $"Anzeige: {got} statt {phase}|{text}|{part}");
        Is(At("WSPR", 78), CyclePhase.Receive, L.F("RX · nächster Zyklus in {0}", "0:42"), "0.65");
        Is(At("FT8", 3), CyclePhase.Receive, L.F("RX · nächster Takt (ungerade) in {0}", "0:12"), "0.20");
        Is(At("FT8", 15), CyclePhase.Receive, L.F("RX · nächster Takt (gerade) in {0}", "0:15"), "0.00");
        Is(At("FT4", 4.1), CyclePhase.Receive, L.F("RX · nächster Takt (ungerade) in {0}", L.F("{0:0.0} s", 3.4)), "0.55");
        Is(At("CW", 5), CyclePhase.Idle, "RX", "0.00");
        var waiting = new TxTiming(zero.AddSeconds(100), zero.AddSeconds(121));
        Is(At("WSPR", 103, waiting), CyclePhase.Wait, L.F("Senden beginnt in {0}", "0:18"), "0.14");
        Is(At("WSPR", 103, waiting with { Stopping = true }), CyclePhase.Receive, L.F("RX · nächster Zyklus in {0}", "0:17"), "0.86");
        var sending = waiting with { End = zero.AddSeconds(231.6) };
        Is(At("WSPR", 148.6, sending), CyclePhase.Transmit, L.F("TX · noch {0}", "1:23"), "0.25");
        Is(At("CW", 148.6, sending), CyclePhase.Transmit, L.F("TX · noch {0}", "1:23"), "0.25");
        Is(At("WSPR", 232, sending), CyclePhase.Transmit, L.T("TX · wird beendet …"), "1.00");
        Is(At("WSPR", 150, sending with { Stopping = true }), CyclePhase.Transmit, L.T("TX · wird beendet …"), "1.00");
        Is(At("CW", 5, null, true), CyclePhase.Transmit, L.T("TX? · Empfang nicht bestätigt, bitte am Gerät prüfen"), "1.00");
    }

    /// <summary>Meldungszeile: Warnungen fett, rot und blinkend, auch in der dunklen Phase lesbar; Hinweise und „Sendet …“ ruhig.</summary>
    private static void Warnings()
    {
        using var parent = new System.Windows.Forms.Panel { Font = new System.Drawing.Font("Segoe UI", 9.5f) };
        using var line = new StatusLine { Bounds = new System.Drawing.Rectangle(3, 5, 500, 40) };
        parent.Controls.Add(line);
        var bounds = line.Bounds;
        line.ShowNote("Hinweis");
        var calm = line.ForeColor;
        line.Blink();
        Check(!line.Font.Bold && line.ForeColor == calm && calm == Theme.Current.Muted, "Meldungszeile: Hinweis nicht ruhig");
        line.ShowWarning("Warnung");
        var bright = line.ForeColor;
        Check(line.Font.Bold && line.Font.Size == parent.Font.Size && bright == Theme.Current.Danger, "Meldungszeile: Warnung nicht rot und fett");
        line.Blink();
        var dimmed = line.ForeColor;
        line.ShowWarning("Warnung"); // dieselbe Warnung darf den Takt nicht neu beginnen
        Check(dimmed != bright && line.ForeColor == dimmed, "Meldungszeile: Warnung blinkt nicht");
        line.Blink();
        Check(line.ForeColor == bright, "Meldungszeile: Warnung wird nicht wieder hell");
        line.Blink();
        line.ShowWarning("andere Warnung");
        Check(line.ForeColor == bright, "Meldungszeile: neue Warnung beginnt nicht hell");
        line.ShowActive("Sendet");
        line.Blink();
        Check(!line.Font.Bold && line.ForeColor == Theme.Current.Danger, "Meldungszeile: „Sendet“ blinkt");
        line.ShowNote("Hinweis");
        Check(!line.Font.Bold && line.ForeColor == calm && line.Bounds == bounds, "Meldungszeile: nach der Warnung nicht wie vorher");
        foreach (var t in new[] { Theme.Dark, Theme.Light, Theme.Radio(0) })
            foreach (bool dim in new[] { false, true })
                Check(Contrast(StatusLine.WarnColor(t, dim), t.Bg) >= 3, $"Warnfarbe {t.Name}, {(dim ? "dunkel" : "hell")}: Kontrast nur {Contrast(StatusLine.WarnColor(t, dim), t.Bg):0.0}");

        static double Contrast(System.Drawing.Color a, System.Drawing.Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
        static double Luminance(System.Drawing.Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(int v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>Eine Schaltfläche für Senden und Stopp: gleiche Größe, Anhalten geht immer, kein versehentlicher Neustart.</summary>
    private static void SendStop()
    {
        long now = 0;
        int sent = 0, stopped = 0;
        using var b = new SendStopButton { Clock = () => now };
        b.SendClicked += () => { sent++; b.Set(true, true); };
        b.StopClicked += () => { stopped++; b.Set(false, true); };
        void Click(long at, bool downOnStop = false) { now = at; b.Press(downOnStop); }
        b.Set(false, true);
        var size = b.Size;
        Check(b.Text == L.T("Senden") && b.Enabled, "Senden/Stopp: Ruhe");
        now = 5000;
        b.Press(false);
        Check(sent == 1 && b.Text == L.T("Stopp (Esc)") && b.Size == size, "Senden/Stopp: Senden beginnt nicht oder Größe springt");
        Click(5100);
        Check(stopped == 0 && b.Stops, "Senden/Stopp: Doppelklick auf Senden hält gleich wieder an");
        Click(7000);
        Check(stopped == 1 && !b.Stops && b.Size == size, "Senden/Stopp: hält nicht an");
        Click(7200);
        Check(sent == 1, "Senden/Stopp: Doppelklick auf Stopp sendet neu");
        Click(9000);
        Check(sent == 2, "Senden/Stopp: neue Sendung nach der Pause geht nicht");
        // Sendung endet von selbst, während der Klick auf „Stopp“ unterwegs ist
        now = 20000;
        b.Set(false, true);
        Click(20300);
        Click(23000, downOnStop: true);
        Check(sent == 2, "Senden/Stopp: Klick beim Ende der Sendung sendet neu");
        // Taste gehalten: höchstens ein Start und ein Stopp, danach nichts mehr
        for (long t = 30000; t < 40000; t += 30) Click(t);
        Check(sent == 3 && stopped == 2 && !b.Stops, "Senden/Stopp: gehaltene Taste sendet immer wieder");
        b.Set(true, false);
        Check(b.Enabled && b.Stops, "Senden/Stopp: Stopp gesperrt");
        b.Set(false, false);
        Check(!b.Enabled, "Senden/Stopp: Senden nicht gesperrt");
    }

    /// <summary>Frequenztabelle: nur so breit wie ihr Inhalt, daneben das Spektrum; in schmalen Fenstern bleibt beides brauchbar.</summary>
    private static void TableWidth()
    {
        foreach (int width in new[] { 1900, 1460, 1140, 860 })
        {
            using var page = new DigitalPage(new RigControl(() => null)) { Dock = System.Windows.Forms.DockStyle.None, Width = width + 2 * DigitalPage.Side, Height = 700, Visible = true };
            page.PerformLayout();
            foreach (var mode in DigitalPresets.Modes.Select(m => m[0]))
            {
                page.Table.Mode = mode;
                page.TestSelect(mode);
                page.PerformLayout();
                var table = page.Table;
                var spectrum = page.Spectrum;
                var results = page.Results;
                bool three = mode == "WSPR" && width >= 1460, ftxWide = page.FtxWide;
                int gap = spectrum.Parent!.Left - (three ? results.Right : table.Parent!.Left + table.Right);
                string at = $"Frequenztabelle {width} px, {mode}: ";
                Check((results.Parent == table.Parent!.Parent) == (three || ftxWide), at + "Ergebnisse am falschen Platz");
                if (three) Check(results.Left >= table.Right && results.Width >= DigitalPage.MinWsprWidth - 10 && spectrum.Parent.Right == table.Parent!.Parent!.Width && spectrum.Width == spectrum.Parent.ClientSize.Width - 2 * Areas.Edge,
                    at + $"Spalten {table.Bounds}, {results.Bounds}, {spectrum.Parent.Bounds}");
                Check(gap is >= 0 and <= 20 && spectrum.Width >= 330 && spectrum.Right <= spectrum.Parent.ClientSize.Width, at + $"Spektrum {spectrum.Bounds}, Abstand {gap}");
                Check(mode is not ("WSPR" or "SSTV") || table.InfoText.Contains('\n'), at + $"Erklärung nicht nach dem ersten Satz umbrochen: {table.InfoText}");
                Check(table.Width == table.ContentWidth || table.Width < table.ContentWidth && width < 1140, at + $"Breite {table.Width} statt {table.ContentWidth}");
            }
            // Rapporte unter der Bedienzeile, im schmalen Fenster zusammen mit den Ergebnissen
            page.Table.Mode = "WSPR";
            page.TestSelect("WSPR");
            page.WsprBelow.Controls.Add(new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill });
            page.PerformLayout();
            var below = page.WsprBelow;
            string where = $"Platz für die WSPR-Rapporte {width} px: {below.Bounds}";
            Check(below.Width >= 420 && below.Height >= 130 && below.Right <= below.Parent!.Width && below.Bottom <= below.Parent.Height, where);
            Check(page.Results.Parent != below.Parent || !page.Results.Bounds.IntersectsWith(below.Bounds) && page.Results is { Width: >= 550, Height: >= 130 }, where + $", Ergebnisse {page.Results.Bounds}");
            page.TestSelect("FT8");
            page.PerformLayout();
            Check(page.FtxWide || page.Results.Parent == below.Parent && page.Results.Size == below.Parent!.ClientSize, where + ": FT8 hat nicht den ganzen unteren Bereich");
        }
    }

    /// <summary>Gemeinsames Feld für Ton vom und zum Gerät: nur sichere Paare, nie die PC-Lautsprecher.</summary>
    private static void Pairs()
    {
        AudioInputDevice[] In(params string[] names) => names.Select((n, i) => new AudioInputDevice((uint)i, n)).ToArray();
        AudioOutputDevice[] Out(params string[] names) => names.Select((n, i) => new AudioOutputDevice((uint)i, n)).ToArray();
        string Names(AudioPair[] all) => string.Join(" | ", all.Select(p => $"{p.Name}:{p.Input.Id}>{p.Output.Id}"));
        var pcIn = In("Mikrofon (Realtek Audio)", "Mikrofon (USB Audio CODEC )");
        var pcOut = Out("Lautsprecher (Realtek Audio)", "Lautsprecher (USB Audio CODEC )");
        var one = AudioPair.Find(pcIn, pcOut, false);
        Check(Names(one) == "USB Audio CODEC:1>1", "Tonpaar: ein Funkgerät: " + Names(one));
        Check(AudioPair.Find(In("Mikrofon (Realtek Audio)"), Out("Lautsprecher (Realtek Audio)"), false).Length == 0, "Tonpaar: PC-Lautsprecher als Funkgerät");
        Check(Names(AudioPair.Find(In("Mikrofon (2- USB Audio CODEC )", "Mikrofon (USB Audio CODEC )"), Out("Lautsprecher (USB Audio CODEC )", "Lautsprecher (2- USB Audio CODEC"), false)) == "2- USB Audio CODEC:0>1 | USB Audio CODEC:1>0", "Tonpaar: zwei Funkgeräte");
        Check(AudioPair.Find(In("Mikrofon (2- USB Audio CODEC )", "Mikrofon (3- USB Audio CODEC )"), Out("Lautsprecher (4- USB Audio CODEC )"), false).Length == 0, "Tonpaar: uneindeutig zugeordnet");
        Check(AudioPair.Find(pcIn, pcOut, true) is [{ Input.Id: IcomNetAudio.DeviceId, Output.Id: IcomNetAudio.DeviceId }], "Tonpaar: WLAN");
        Check(!AudioPair.Separate(false, one, pcIn[1], pcOut[1]) && AudioPair.Separate(true, one, pcIn[1], pcOut[1]), "Tonpaar: getrennt nur auf Wunsch");
        Check(AudioPair.Separate(false, one, pcIn[1], pcOut[0]) && AudioPair.Separate(false, one, pcIn[1], null) && !AudioPair.Separate(false, one, null, null), "Tonpaar: verschiedene Geräte als gemeinsam gezeigt");
    }

    /// <summary>Tempo des Spektrums: Zeit im Bild je Stufe, ruhigere Kurve bei Rauschen, Ton bleibt gleich hoch und erscheint zügig.</summary>
    private static void SpectrumTempo()
    {
        const double frame = 4 * 1024 / 48000.0;
        foreach (var (mode, seconds, rate, calm) in new[] { (SpectrumSpeed.Slow, 20.0, 5.0, 3.0), (SpectrumSpeed.Medium, 10.0, 8.0, 5.0), (SpectrumSpeed.Fast, 6.14, 11.7, 7.0) })
        {
            var pace = SpectrumPace.For(mode);
            var smoother = new SpectrumSmoother();
            var random = new Random(1);
            int lines = 0, curves = 0, count = (int)(seconds / frame);
            var noise = new List<double>();
            float[] shown = [];
            float[] Frame(float tone) => [(float)(0.01 * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble()))), tone];
            for (int i = 0; i < count; i++)
            {
                var (curve, _, line) = smoother.Add(Frame(0), 0.1f, i * frame, pace);
                if (line is not null) lines++;
                if (curve is null) continue;
                curves++;
                shown = curve;
                if (i * frame > 3) noise.Add(20 * Math.Log10(curve[0]));
            }
            Check(Math.Abs(lines - DigitalSpectrum.History) <= 3, $"Spektrum {mode}: {lines} Zeilen in {seconds} s");
            Check(Math.Abs(curves / seconds - rate) < 0.6, $"Spektrum {mode}: Kurve {curves / seconds:0.0} mal je s");
            double mean = noise.Average(), spread = Math.Sqrt(noise.Average(v => (v - mean) * (v - mean)));
            Check(spread < calm, $"Spektrum {mode}: Kurve schwankt um {spread:0.0} dB"); // ungemittelt 5,6 dB
            // Ton setzt ein: nach zwei Mittelungszeiten fast volle Höhe
            for (double t = 0; t < 2 * pace.Average + pace.Repaint + frame; t += frame) if (smoother.Add(Frame(0.5f), 0.1f, count++ * frame, pace).Curve is { } c) shown = c;
            Check(shown[1] is > 0.45f and <= 0.501f, $"Spektrum {mode}: Ton erscheint mit {shown[1]:0.00} statt 0,5");
            // Lücke (Senden): beginnt sofort neu
            Check(smoother.Add([0, 0.2f], 0.1f, count * frame + 10, pace) is { Curve: { } fresh, Line: not null } && Math.Abs(fresh[1] - 0.2f) < 0.001, $"Spektrum {mode}: nach einer Lücke nicht neu begonnen");
        }
    }

    /// <summary>
    /// Bedienzeile: Empfang und Senden bei genügend Breite in einer Zeile, sonst untereinander; nichts abgeschnitten oder überdeckt.
    /// Ohne sendbare Betriebsart ist alles zum Senden gesperrt. Es werden keine Einstellungen geschrieben.
    /// </summary>
    private static void Layout()
    {
        // mit angenommenen Tongeräten, sonst hinge die Anordnung vom Rechner ab
        foreach (var (inner, apart) in new[] { (1460, false), (1460, true), (1140, false), (1140, true), (860, false), (860, true) })
        {
            int width = inner + 2 * DigitalPage.Side; // mit dem Abstand zum Fensterrand
            using var page = new DigitalPage(new RigControl(() => null)) { Automatic = false, Dock = System.Windows.Forms.DockStyle.None, Width = width, Height = 560, Visible = true };
            page.TestAudio(new AudioInputDevice(1, "Mikrofon (USB Audio CODEC )"), new AudioOutputDevice(1, "Lautsprecher (USB Audio CODEC )"), apart);
            Check(page.SeparateAudio == apart, $"Bedienzeile {width} px: Tonfelder " + (apart ? "nicht getrennt" : "getrennt"));
            page.ApplyTheme();
            page.PerformLayout();
            var bar = page.TransmitBar;
            foreach (var mode in new[] { "CW", "FT8", "WSPR", "RTTY", "AUTO", "FAX", "SSTV" })
            {
                page.TestSelect(mode);
                bar.SetSelection(new DecoderSelection(mode));
                bar.SendButton.Set(true, true); // wie nach einer Sendung
                bar.SendButton.Set(false, TxSignal.CanSend(mode));
                int height = bar.Arrange(width);
                var parts = new List<(string Name, System.Drawing.Rectangle Bounds)>();
                void Collect(System.Windows.Forms.Control owner, System.Drawing.Point at)
                {
                    owner.PerformLayout();
                    foreach (System.Windows.Forms.Control c in owner.Controls)
                    {
                        if (!c.Visible || c.Width <= 1) continue;
                        var bounds = c.Bounds;
                        if (owner != bar) Check(bounds.Right <= owner.Width && bounds.Bottom <= owner.Height, $"Bedienzeile {width} px, {mode}: „{c.Text}“ abgeschnitten");
                        bounds.Offset(at);
                        if (c is System.Windows.Forms.FlowLayoutPanel or TextField) Collect(c, bounds.Location);
                        else parts.Add((c.AccessibleName ?? (c.Text.Length > 0 ? c.Text : c.GetType().Name), bounds));
                    }
                }
                Collect(bar, System.Drawing.Point.Empty);
                // Bedienfläche: umschließt alle Bedienelemente, und was selbst zeichnet, setzt sie hinter sich nahtlos fort
                foreach (var name in new[] { "Pegel", "Einmessen", "Senden", "Vorlage" }) Check(parts.Find(p => p.Name == L.T(name)).Bounds is var b && b.Top >= 4 && b.Bottom <= bar.BarSize - 3, $"Bedienzeile {width} px, {mode}: „{name}“ {b} nicht in der Zeile bis {bar.BarSize}");
                if (mode is "FT8" or "RTTY")
                {
                    bar.Height = height;
                    using var picture = new System.Drawing.Bitmap(width, height);
                    bar.DrawToBitmap(picture, new System.Drawing.Rectangle(0, 0, width, height));
                    foreach (var name in new[] { "Einmessen", "Senden" })
                    {
                        var at = parts.Find(p => p.Name == L.T(name)).Bounds.Location;
                        Check(picture.GetPixel(at.X, at.Y).ToArgb() == Areas.Field.ToArgb(), $"Bedienzeile {width} px, {mode}: Hintergrund von „{name}“ {picture.GetPixel(at.X, at.Y)} statt {Areas.Field}");
                    }
                }
                Check(inner != 1460 || apart || mode is not ("FT8" or "WSPR") || bar.Compact, $"Bedienzeile {width} px, {mode}: nicht einzeilig");
                if (inner < 1140) Check(!bar.Compact, $"Bedienzeile {width} px, {mode}: einzeilig");
                var measure = parts.Find(p => p.Name == L.T("Einmessen")).Bounds;
                Check(parts.Find(p => p.Name == L.T("Pegel")).Bounds.Top / 42 == measure.Top / 42, $"Bedienzeile {width} px, {mode}: „Pegel“ und „Einmessen“ getrennt");
                if (mode == "FT8") Check(parts.FindIndex(p => p.Name == L.T("Takt")) is >= 0 and var label && parts[label].Bounds.Right <= parts[label + 1].Bounds.Left, "Bedienzeile: „Takt“ steht nicht vor der Auswahl");
                foreach (var p in parts) Check(p.Bounds.Left >= 0 && p.Bounds.Right <= width && p.Bounds.Bottom <= height, $"Bedienzeile {width} px, {mode}: „{p.Name}“ außerhalb");
                for (int i = 0; i < parts.Count; i++)
                    for (int j = i + 1; j < parts.Count; j++)
                        Check(!parts[i].Bounds.IntersectsWith(parts[j].Bounds), $"Bedienzeile {width} px, {mode}: „{parts[i].Name}“ und „{parts[j].Name}“ überdecken sich");
                var send = parts.Find(p => p.Name == L.T("Senden")).Bounds;
                var listen = parts.Find(p => p.Name == L.T("Aktualisieren")).Bounds;
                static int Middle(System.Drawing.Rectangle r) => r.Top + r.Height / 2;
                Check(inner < 1400 || Middle(send) == Middle(listen), $"Bedienzeile {width} px: Empfang und Senden nicht in einer Zeile");
                Check(Middle(send) != Middle(listen) || send.Left - listen.Right > 150, $"Bedienzeile {width} px: „Senden“ zu nah am Empfang");
                Check(parts.Exists(p => p.Name == L.T("Ton vom und zum Gerät")) != apart && parts.Exists(p => p.Name == L.T("Audioeingang")) == apart && parts.Exists(p => p.Name == L.T("Tonausgabe")) == apart,
                    $"Bedienzeile {width} px, {mode}: falsche Tonfelder");
                // alle Felder gleich hoch und auf einer Linie
                foreach (var name in new[] { mode == "SSTV" ? "Verfahren (Senden)" : "Ton (Hz)", "Einmessen", "Pegelton 10 s" })
                    Check(parts.FindLast(p => p.Name == L.T(name)).Bounds.Height == FieldPanel.FieldHeight, $"Bedienzeile {width} px, {mode}: „{name}“ andere Höhe"); // die Beschriftung davor kann genauso heißen
                foreach (var name in new[] { "Ton vom und zum Gerät", "Audioeingang", "Tonausgabe" })
                    Check(parts.Find(p => p.Name == L.T(name)).Bounds.Height is var high && (high == 0 || high == FieldPanel.FieldHeight), $"Bedienzeile {width} px, {mode}: „{name}“ andere Höhe");
                Check(parts.Find(p => p.Name == L.T("Einmessen")).Bounds.Right == parts.Find(p => p.Name == L.T("Pegelton 10 s")).Bounds.Left, $"Bedienzeile {width} px, {mode}: „Einmessen“ und „Pegelton“ nicht verbunden");
                bool Shown(string name) => parts.Exists(p => p.Name == L.T(name));
                Check(Shown("Erkennung neu starten") == (mode is "CW" or "RTTY" or "AUTO" or "FAX" or "SSTV"), $"Bedienzeile {mode}: „Erkennung neu starten“");
                Check(Shown("Bild speichern …") == (mode is "FAX" or "SSTV"), $"Bedienzeile {mode}: „Bild speichern …“");
                Check(bar.CanTransmit == TxSignal.CanSend(mode), $"Bedienzeile {mode}: Senden falsch freigegeben");
            }
        }
        // Betriebsart, Band und Haken: immer oben fest (nicht im rollenden Bereich) und auch in schmalen Fenstern nicht abgeschnitten
        // extra: Zusatz neben den Betriebsarten, 1 = „DXpedition“ (FT8), 2 = Geschwindigkeit (JS8), 3 = „Contest“ (RTTY), 0 = keiner
        foreach (var (width, height, extra) in new[] { (1140, 560, 0), (860, 300, 0), (1533, 560, 1), (1140, 560, 1), (860, 300, 1), (1533, 560, 2), (1140, 560, 2), (860, 300, 2), (1533, 560, 3), (1140, 560, 3), (860, 300, 3) })
        {
            using var page = new DigitalPage(new RigControl(() => null)) { Dock = System.Windows.Forms.DockStyle.None, Width = width, Height = height };
            page.ApplyTheme();
            page.PerformLayout();
            var top = page.TopRow;
            var all = top.Controls.Cast<System.Windows.Forms.Control>().ToList();
            ((ModeRow)top).Extra = extra > 0 ? all[1 + extra] : null;
            var shown = all.Take(2).ToList();
            if (extra > 0) shown.Add(all[1 + extra]);
            Check(top.Parent == page && top.Top == 0 && top.Controls.Count == 5 && top.Controls[0].Controls.Count == DigitalPresets.Modes.Length, $"Digital {width}×{height}: Betriebsartwahl nicht fest oben");
            foreach (var c in shown)
                Check(c.Left >= 0 && c.Right <= top.Width && c.Bottom <= top.Height, $"Digital {width}×{height}: „{c.Text}“ abgeschnitten");
            foreach (var part in shown)
                foreach (System.Windows.Forms.Control c in part.Controls)
                    Check(c.Left >= 0 && c.Right <= part.Width && c.Bottom <= part.Height, $"Digital {width}×{height}: „{c.Text}“ abgeschnitten");
            Check(!shown.Any(a => shown.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))), $"Digital {width}×{height}: Betriebsarten und Band überdecken sich");
            foreach (System.Windows.Forms.Control c in page.Controls)
                Check(c == top || c.Top >= top.Bottom, $"Digital {width}×{height}: Betriebsartwahl überdeckt");
        }
    }

    /// <summary>Eigenes Zahlenfeld: Grenzen, Schritte und nicht bestätigte Eingabe.</summary>
    private static void Numbers()
    {
        using var box = new NumberBox { Minimum = 200, Maximum = 2850, Increment = 10, Value = 1500 };
        int changes = 0;
        box.ValueChanged += (_, _) => changes++;
        var field = box.Controls[0];
        box.Step(1);
        Check(box.Value == 1510 && field.Text == "1510" && changes == 1, "Zahlenfeld: Schritt");
        field.Text = "9999";
        Check(box.Value == 2850, "Zahlenfeld: getippter Wert über der Grenze");
        box.Step(1);
        Check(box.Value == 2850 && field.Text == "2850", "Zahlenfeld: obere Grenze");
        field.Text = "";
        Check(box.Value == 2850, "Zahlenfeld: leer gilt der letzte Wert");
        box.Value = 100;
        Check(box.Value == 200 && field.Text == "200", "Zahlenfeld: untere Grenze");
        changes = 0;
        box.Value = 200;
        box.Enabled = false;
        box.Step(1);
        Check(box.Value == 200 && changes == 0, "Zahlenfeld: gesperrt");
    }

    /// <summary>Jedes Sendesignal mit niedrigem Pegel und Rauschen durch den eigenen Empfänger schicken.</summary>
    private static void RoundTrips()
    {
        const int rate = 48000;
        const string line = "CQ CQ DE W9XYZ W9XYZ PSE K 599";
        Parallel.ForEach(new[] { "CW", "RTTY", "PSK31", "MFSK", "OLIVIA", "FT8", "FT4", "WSPR", "LSB" }, item =>
        {
            string mode = item == "LSB" ? "RTTY" : item;
            string text = mode switch { "FT8" or "FT4" => "K1ABC W9XYZ R-09", "WSPR" => "W9XYZ JO31 37", _ => line };
            double hz = mode switch { "CW" => 700, "RTTY" => 2000, "PSK31" => 1000, "WSPR" => 1480, _ => 1500 };
            var signal = Signal(mode, text, hz);
            var pcm = TxSignal.ToPcm(signal.Render(rate, item == "LSB"), rate, 0.2);
            Check(pcm.Max(v => Math.Abs((int)v)) <= 0.2 * 32767 + 1 && pcm[0] == 0 && pcm[^1] == 0, mode + ": Pegel oder Flanken");
            var random = new Random(4);
            float[] Noisy(double before, double total)
            {
                var a = new float[(int)(total * rate)];
                for (int i = 0; i < a.Length; i++)
                    a[i] = (float)(0.02 * (random.NextDouble() - 0.5)) + (i >= (int)(before * rate) && i - (int)(before * rate) < pcm.Length ? pcm[i - (int)(before * rate)] / 32768f : 0);
                return a;
            }
            const double slot = 1_800_000_000;
            if (mode is "FT8" or "FT4")
            {
                var protocol = mode == "FT8" ? FtxProtocol.Ft8 : FtxProtocol.Ft4;
                var spots = new List<FtxSpot>();
                var decoder = new FtxDecoder(rate, protocol) { DecodeSynchronously = true };
                decoder.SpotDecoded += spots.Add;
                var audio = Noisy(signal.StartOffset, protocol.SlotSeconds);
                for (int p = 0; p < audio.Length; p += 4800) decoder.ProcessAt(audio[p..Math.Min(audio.Length, p + 4800)], slot + p / (double)rate);
                decoder.Flush();
                Check(spots.Any(s => s.Message == text && Math.Abs(s.AudioHz - hz) < 5 && Math.Abs(s.Dt) < 0.3), $"{mode} zurückdecodiert: {string.Join(" | ", spots)}");
                return;
            }
            if (mode == "WSPR")
            {
                var spots = new List<WsprSpot>();
                var decoder = new WsprDecoder(rate, new WsprSettings(1500, 200, 20, 2000)) { DecodeSynchronously = true };
                decoder.SpotDecoded += spots.Add;
                var audio = Array.ConvertAll(Noisy(signal.StartOffset, 120), v => (short)(v * 32767));
                for (int p = 0; p < audio.Length; p += 4800) decoder.ProcessAt(audio[p..Math.Min(audio.Length, p + 4800)], slot + p / (double)rate);
                decoder.Flush();
                Check(spots.Any(s => s is { Call: Call, Locator: "JO31", Dbm: 37 } && Math.Abs(s.AudioHz - hz) < 3), "WSPR zurückdecodiert: " + string.Join(" | ", spots));
                return;
            }
            var settings = new DecoderSelection(mode, AudioCenterHz: (int)hz).Settings(rate);
            if (item == "LSB") settings = settings with { RttyReverse = true }; // unteres Seitenband: Mark ist der tiefere Ton
            var received = new StringBuilder();
            var engine = new DecoderEngine(settings);
            engine.TextDecoded += value => { lock (received) received.Append(value); };
            var samples = Array.ConvertAll(Noisy(1, pcm.Length / (double)rate + 3), v => (short)(v * 32767));
            for (int p = 0; p < samples.Length; p += 1024) engine.Process(samples[p..Math.Min(samples.Length, p + 1024)]);
            Check(received.ToString().Contains("DE W9XYZ W9XYZ PSE K 599", StringComparison.Ordinal), item + " zurückdecodiert: " + received);
        });
    }

    /// <summary>Ein kurzer Durchgang je Gerätefamilie: umstellen, tasten, Ton, Empfang, alte Einstellung.</summary>
    private static void Rigs()
    {
        var yaesu = new SimulatedRadio { SimVfo = true, SimMode = '3', SimFrequencyHz = 14060000 };
        Cycle("FT-991A", yaesu, RigProfiles.Ft991a, () => yaesu.Transmitting, Signal("CW", "TEST", 700), () => yaesu.SimMode == '3' && yaesu.SimFrequencyHz == 14060000);
        int on = yaesu.WrittenCommands.IndexOf("TX1;");
        Check(on > 0 && yaesu.WrittenCommands.Take(on).Reverse().Take(2).SequenceEqual(["FA014059300;", "MD0C;"]) && yaesu.WrittenCommands.Count(c => c == "TX1;") == 1,
            "FT-991A: Reihenfolge " + string.Join(" ", yaesu.WrittenCommands));

        var icom = new SimulatedCivRadio(0xA4, 4) { Mode = CivMode.Usb, Data = false, FrequencyHz = 14070000 };
        Cycle("IC-705", new CivCatBridge(icom, RigProfiles.Ic705), RigProfiles.Ic705, () => icom.Transmitting, Signal("PSK31", "TEST", 1000), () => icom.Mode == CivMode.Usb && !icom.Data && icom.FrequencyHz == 14070000);
        Check(icom.Written.Contains("1C 00 01") && icom.Written.Contains("1C 00 00"), "IC-705: 1C 00 01 / 1C 00 00");

        var kenwood = new SimulatedKenwoodRadio { FrequencyHz = 7045000, Mode = '1', Data = false };
        Cycle("TS-590S", new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), RigProfiles.Ts590s, () => kenwood.Transmitting, Signal("RTTY", "TEST", 2000), () => kenwood.Mode == '1' && !kenwood.Data && kenwood.FrequencyHz == 7045000);
        Check(kenwood.Written.Contains("TX1") && kenwood.Written.Contains("RX") && !kenwood.Written.Contains("TX0"), "TS-590S: TX1 / RX, nie TX0");
    }

    private static void Cycle(string name, ICatTransport transport, RigProfile rig, Func<bool> keyed, TxSignal signal, Func<bool> restored)
    {
        var live = Live(transport, rig);
        int power = 0;
        var shown = new System.Collections.Concurrent.ConcurrentQueue<bool>(); // Anzeige „TX“
        live.StatusChanged += st => { if (keyed() && st.PoRaw > 8) Interlocked.Increment(ref power); shown.Enqueue(st.Transmitting); };
        var sink = new FakeSink { Keyed = keyed, OnPlay = c => c.WaitHandle.WaitOne(700) };
        var r = Send(live, sink, signal);
        Check(r is { WasKeyed: true, Error: null, MayStillTransmit: false, TimedOut: false }, $"{name}: {r.Error}");
        Check(sink.KeyedWhilePlaying && sink.Played is { Length: > 1000 } && !keyed(), name + ": Ton nur bei getastetem Gerät, danach Empfang");
        Check(restored(), name + ": Betriebsart und Frequenz danach wie vorher");
        Check(power > 0, name + ": Leistungsanzeige beim Senden");
        var steps = shown.Where((on, i) => i == 0 || on != shown.ElementAt(i - 1)).SkipWhile(on => !on).ToArray();
        Check(steps.SequenceEqual([true, false]), name + ": Anzeige TX genau einmal an und wieder aus: " + string.Join(" ", steps));
        Check(!live.Transmitting && live.Stop(), name + ": Live-Betrieb läuft weiter und endet");
    }

    /// <summary>Anzeige „TX“, wenn am Gerät getastet wird (PTT, VOX, Tuner) statt vom Programm.</summary>
    private static void KeyedAtRadio()
    {
        var yaesu = new SimulatedRadio { SimVfo = true };
        var icom = new SimulatedCivRadio(0xA4, 4);
        var kenwood = new SimulatedKenwoodRadio();
        (RigProfile Rig, ICatTransport Port, Action<bool> Key)[] rigs =
        [
            (RigProfiles.Ft991a, yaesu, on => yaesu.KeyedAtRadio = on),
            (RigProfiles.Ic705, new CivCatBridge(icom, RigProfiles.Ic705), on => icom.Transmitting = on),
            (RigProfiles.Ts590s, new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), on => kenwood.Transmitting = on),
        ];
        foreach (var (rig, port, key) in rigs)
        {
            var live = Live(port, rig);
            bool shown = false;
            live.StatusChanged += st => Volatile.Write(ref shown, st.Transmitting);
            foreach (bool on in new[] { true, false })
            {
                key(on);
                Check(SpinWait.SpinUntil(() => Volatile.Read(ref shown) == on, 5000), $"{rig.Name}: am Gerät {(on ? "getastet" : "losgelassen")}, Anzeige TX folgt nicht");
            }
            live.Stop();
        }
    }

    /// <summary>Anzeige „TX“ im Kopfbereich: bleibt nach Verbindungsverlust nicht stehen, außer das Ende ist unbestätigt.</summary>
    private static void TxLamp()
    {
        using var display = new RadioDisplay();
        RadioStatus St(bool on, bool unconfirmed = false) => new() { Valid = true, Channel = "000", FrequencyHz = 7038600, Mode = '2', Transmitting = on, TxUnconfirmed = unconfirmed };
        display.SetStatus(St(true), "USB");
        Check(display.TxLit, "Anzeige TX leuchtet nicht");
        display.TxOff();
        Check(!display.TxLit, "Anzeige TX bleibt nach Verbindungsverlust stehen");
        display.SetStatus(St(true, true), "USB");
        display.TxOff();
        Check(display.TxLit, "Anzeige TX: unbestätigtes Ende muss stehen bleiben");
        display.SetStatus(St(false), "USB");
        Check(!display.TxLit, "Anzeige TX erlischt nicht");
    }

    /// <summary>
    /// Spektrum im Reiter Digital nach dem Senden: ohne Empfang wieder das Bild von vorher, mit Empfang läuft der Empfang weiter.
    /// Jeweils nach normalem Ende, Stopp und Fehler der Tonausgabe.
    /// </summary>
    private static void SpectrumAfterSending()
    {
        using var ui = new UiContext();
        bool network = IcomNetAudio.Selected;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 21094600 };
        sim.Menus[128] = [5];
        var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
        var rig = new RigControl(() => live);
        using var stopNoise = new CancellationTokenSource();
        using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1200, 600), ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(-5000, 0) };
        bool Pump(Func<bool> done, int ms)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { System.Windows.Forms.Application.DoEvents(); if (done()) return true; }
            return false;
        }
        Task noise = Task.CompletedTask;
        try
        {
            IcomNetAudio.Selected = true;
            var page = new DigitalPage(rig) { Automatic = false, Visible = true };
            form.Controls.Add(page);
            form.Show();
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            live.Start();
            Check(Pump(() => rig.LastStatus is { Valid: true, DataMod: not null }, 10000), "Spektrum: keine Gerätedaten");
            // Empfangston 800 Hz, wie er über WLAN hereinkommt
            noise = Task.Run(() =>
            {
                var block = new short[960];
                for (long n = 0; !stopNoise.IsCancellationRequested; Thread.Sleep(10))
                {
                    for (int i = 0; i < block.Length; i++, n++) block[i] = (short)(3000 * Math.Sin(2 * Math.PI * 800 * n / 48000));
                    IcomNetAudio.Publish((short[])block.Clone());
                }
            });
            // Windows begrenzt das Fenster auf die Bildschirmgröße: gegen die tatsächliche Breite prüfen
            int room = page.Spectrum.Parent!.ClientSize.Width, whole = page.Spectrum.Parent.Parent!.Width;
            Check(room >= 330 && page.Spectrum.Width == Math.Min(room, Math.Max(340, (whole / 2 - 10) * 3 / 5)) - 2 * Areas.Edge, $"Spektrum: Breite {page.Spectrum.Width} von {room}");
            foreach (bool receiving in new[] { false, true })
            {
                if (receiving) { page.Automatic = true; Check(Pump(() => Math.Abs(page.Spectrum.Peak - 800) < 40, 5000), "Spektrum: Empfang läuft nicht an"); }
                foreach (string end in new[] { "Ende", "Stopp", "Fehler" })
                {
                    string name = $"Spektrum nach dem Senden ({(receiving ? "mit" : "ohne")} Empfang, {end}): ";
                    string picture = page.Spectrum.Picture();
                    page.TransmitBar.OpenSink = _ => new FakeSink
                    {
                        OnPlay = cancel => { cancel.WaitHandle.WaitOne(end == "Stopp" ? 8000 : 900); if (end == "Fehler") throw new InvalidOperationException("Test"); }
                    };
                    page.TransmitBar.Transmit(TxSignal.LevelTone(1500));
                    Check(Pump(() => page.Spectrum.Transmitting && Math.Abs(page.Spectrum.Peak - 1500) < 40, 5000), name + "Sendeton nicht gezeigt");
                    Check(page.TransmitBar.SendButton is { Stops: true, Enabled: true }, name + "Schaltfläche zeigt nicht „Stopp“");
                    if (end == "Stopp") page.TransmitBar.SendButton.Press(false);
                    Check(Pump(() => !page.TransmitBar.Active && !page.Spectrum.Transmitting, 5000) && !page.TransmitBar.SendButton.Stops, name + "Anzeige bleibt auf Senden");
                    if (receiving) Check(page.Receiving && Pump(() => Math.Abs(page.Spectrum.Peak - 800) < 40, 3000), name + "Empfang läuft nicht weiter");
                    else Check(!page.Receiving && page.Spectrum.Picture() == picture, name + "Sendesignal bleibt stehen");
                }
            }
            // Eingang weg und wieder da: der Empfang kommt von selbst zurück
            page.Automatic = true;
            IcomNetAudio.Selected = false;
            Check(Pump(() => !page.Receiving, 5000), "Empfang: läuft ohne WLAN-Eingang weiter");
            IcomNetAudio.Selected = true;
            Check(Pump(() => page.Receiving && Math.Abs(page.Spectrum.Peak - 800) < 40, 8000), "Empfang: kommt nach einem Abriss nicht von selbst zurück");
            page.Visible = false;
            Check(!Pump(() => !page.Receiving, 1500), "Empfang: endet beim Wechsel in einen anderen Reiter");
            AudioInputDevice mic = new(0, "Mikrofon"), codec = new(1, "Mikrofon (USB Audio CODEC)"), wlan = DigitalAudioInput.NetworkDevice;
            Check(DigitalPage.PreferredInput([mic], "", "", false) == null && DigitalPage.PreferredInput([mic, codec], "", "", false) == codec
                && DigitalPage.PreferredInput([wlan, mic, codec], "", "Mikrofon", true) == wlan && DigitalPage.PreferredInput([mic, codec], "", "Mikrofon", false) == mic
                && DigitalPage.PreferredInput([wlan, mic, codec], codec.Name, "", true) == codec, "Empfang: Wahl des Toneingangs");
        }
        finally
        {
            stopNoise.Cancel();
            noise.Wait(2000);
            live.Stop();
            form.Close();
            IcomNetAudio.Selected = network;
        }
    }

    /// <summary>FT4 im echten Takt: erst tasten, Ton 0,5 s nach Taktanfang.</summary>
    private static void Timed()
    {
        var sim = new SimulatedRadio { SimVfo = true, SimMode = 'C', SimFrequencyHz = 14080000 };
        var live = Live(sim, RigProfiles.Ft991a);
        var sink = new FakeSink { Keyed = () => sim.Transmitting };
        double Phase() => TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 % 7.5;
        // Rechtzeitig vor dem nächsten Takt beginnen: Kurz nach Taktanfang sendet das Programm absichtlich noch verspätet im laufenden Takt (Prüfung darunter)
        if (Phase() is < 2 or > 6) Thread.Sleep((int)((7.5 + 2.1 - Phase()) % 7.5 * 1000));
        var r = Send(live, sink, Signal("FT4", "CQ W9XYZ", 1500));
        double phase = sink.PlayedAt.ToUnixTimeMilliseconds() / 1000.0 % 7.5;
        Check(r is { WasKeyed: true, Error: null } && sink.KeyedWhilePlaying && Math.Abs(phase - 0.5) < 0.25, $"FT4 im Takt: Beginn {phase:0.00} s nach Taktanfang, {r.Error}");
        // Knapp vor dem Sendebeginn gedrückt und die Tonausgabe braucht zu lange: gleicher Takt, der Anfang fehlt, das Ende stimmt
        Thread.Sleep((int)((7.5 + 0.2 - Phase()) % 7.5 * 1000));
        var slow = new FakeSink { Keyed = () => sim.Transmitting };
        var ft4 = Signal("FT4", "CQ W9XYZ", 1500);
        r = new DigitalTransmitter(live.TransmitAsync, _ => { Thread.Sleep(700); return slow; }).SendAsync(ft4, Device, 0.5).GetAwaiter().GetResult();
        double began = slow.PlayedAt.ToUnixTimeMilliseconds() / 1000.0 % 7.5, whole = ft4.Render(48000, false).Length / 48000.0, played = (slow.Played?.Length ?? 0) / 48000.0;
        Check(r is { WasKeyed: true, Error: null } && began is > 0.7 and < 1.6 && played < whole && Math.Abs(began + played - (0.5 + whole)) < 0.15, $"FT4 verspätet: Beginn {began:0.00} s, {played:0.00} von {whole:0.00} s, {r.Error}");
        // viel zu spät: gar nicht tasten
        Thread.Sleep((int)((7.5 + 0.2 - Phase()) % 7.5 * 1000));
        r = new DigitalTransmitter(live.TransmitAsync, _ => { Thread.Sleep(1600); return new FakeSink(); }).SendAsync(ft4, Device, 0.5).GetAwaiter().GetResult();
        Check(r is { WasKeyed: false, Error.Length: > 0 }, "FT4 zu spät: trotzdem gesendet");
        // Abbruch während des Wartens auf den Takt: es wird nicht getastet
        int before = sim.WrittenCommands.Count(c => c == "TX1;");
        var tx = new DigitalTransmitter(live.TransmitAsync, _ => sink);
        var waiting = tx.SendAsync(Signal("WSPR", "W9XYZ JO31 37", 1500), Device, 0.5);
        SpinWait.SpinUntil(() => tx.Timing?.Start is not null, 3000);
        var planned = tx.Timing;
        Check(planned is { Keyed: false, Start: { } at } && at.ToUnixTimeMilliseconds() % 120000 == 1000 && at > TimeSync.UtcNow, "Anzeige: Sendebeginn beim Warten");
        tx.Stop();
        Check(tx.Timing is null or { Stopping: true, Keyed: false }, "Anzeige nach Stopp");
        Check(waiting.Wait(2000) && !waiting.Result.WasKeyed && sim.WrittenCommands.Count(c => c == "TX1;") == before, "Abbruch vor dem Takt");
        Check(tx.Timing is null, "Anzeige nach dem Durchgang");
        // Restzeit einer Sendung ohne Takt: Dauer des Tons ab Tonbeginn
        double error = 99;
        DigitalTransmitter? sender = null;
        var watched = new FakeSink();
        watched.OnPlay = _ => { if (sender?.Timing?.End is { } end) error = (end - TimeSync.UtcNow).TotalSeconds - watched.Played!.Length / (double)watched.SampleRate; };
        sender = new DigitalTransmitter(live.TransmitAsync, _ => watched);
        sender.SendAsync(Signal("PSK31", "TEST", 1000), Device, 0.5).GetAwaiter().GetResult();
        Check(Math.Abs(error) < 0.15, $"Anzeige: Restzeit um {error:0.00} s falsch");
        live.Stop();
    }

    private static void Failures()
    {
        var sim = new SimulatedRadio { SimVfo = true, SimMode = 'C', SimFrequencyHz = 14074000 };
        var live = Live(sim, RigProfiles.Ft991a);
        int Keyings() => sim.WrittenCommands.Count(c => c == "TX1;");
        var psk = Signal("PSK31", "TEST", 1000);

        // Tonausgabe lässt sich nicht öffnen: gar nicht tasten
        var r = new DigitalTransmitter(live.TransmitAsync, _ => throw new InvalidOperationException("kein Gerät")).SendAsync(psk, Device, 0.5).GetAwaiter().GetResult();
        Check(r is { WasKeyed: false, Error: "kein Gerät" } && Keyings() == 0, "ohne Tonausgabe getastet");
        // Ton bricht mit Fehler ab: sofort Empfang, Fehler gemeldet
        r = Send(live, new FakeSink { OnPlay = _ => throw new InvalidOperationException("Ton weg") }, psk);
        Check(r is { WasKeyed: true, Error: "Ton weg", MayStillTransmit: false } && !sim.Transmitting, "Tonfehler: " + r.Error);
        // außerhalb der Bänder
        sim.SimFrequencyHz = 13900000;
        int before = Keyings();
        r = Send(live, new FakeSink(), psk);
        Check(r is { WasKeyed: false, Error: not null } && Keyings() == before, "außerhalb des Bandes getastet");
        sim.SimFrequencyHz = 14074000;
        // zu langer Durchgang
        r = Send(live, new FakeSink(), Signal("CW", new string('0', 200), 700));
        Check(r is { WasKeyed: false, Error: not null } && Keyings() == before, "überlanger Text getastet");

        // Stopp: Gerät geht rasch auf Empfang, auch wenn der Ton noch hängt
        using (var playing = new ManualResetEventSlim())
        {
            var tx = new DigitalTransmitter(live.TransmitAsync, _ => new FakeSink { OnPlay = c => { playing.Set(); c.WaitHandle.WaitOne(20000); } });
            var task = tx.SendAsync(psk, Device, 0.5);
            bool heard = playing.Wait(5000);
            Check(heard && sim.Transmitting && live.Transmitting, $"Stopp: vorher auf Senden (Ton {heard}, Gerät {sim.Transmitting}, Live {live.Transmitting}, {(task.IsCompleted ? "beendet: " + task.Result.Error : "läuft noch")}, Pool-Threads {ThreadPool.ThreadCount}, wartend {ThreadPool.PendingWorkItemCount})");
            Check(tx.SendAsync(psk, Device, 0.5).GetAwaiter().GetResult().Error != null, "zweiter Durchgang gleichzeitig");
            live.Enqueue("FA007000000;", "Test"); // Befehle während des Sendens werden verworfen
            var clock = Stopwatch.StartNew();
            tx.Stop();
            // Gemessen wird das Gerät. Die Rückmeldung danach kommt über den Thread-Pool, den die Prüfungen nebenan auf GitHub sekundenlang belegen.
            while (sim.Transmitting && clock.ElapsedMilliseconds < 3000) Thread.Sleep(1);
            Check(!sim.Transmitting && clock.ElapsedMilliseconds < 1500, "Stopp dauert " + clock.ElapsedMilliseconds + " ms");
            Check(task.Wait(15000) && !sim.Transmitting, "Stopp: Durchgang nicht beendet oder wieder auf Senden");
            Check(sim.SimFrequencyHz == 14074000, "Frequenz während des Sendens verstellt");
        }

        // Niemand gibt frei (Oberfläche und Ton hängen): die Zeitgrenze beendet das Senden
        var stuck = Stopwatch.StartNew();
        var job = live.TransmitAsync(new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 1.0 });
        Check(job.Wait(5000) && job.Result is { WasKeyed: true, TimedOut: true, MayStillTransmit: false } && !sim.Transmitting && stuck.ElapsedMilliseconds < 3000, "Zeitgrenze");

        // Live-Betrieb wird beendet (Fenster schließen): erst Empfang, dann Verbindung zu
        using (var keyed = new ManualResetEventSlim())
        {
            var last = live.TransmitAsync(new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 60, Keyed = keyed.Set });
            Check(keyed.Wait(5000) && live.Stop(5000) && !sim.Transmitting && last.Wait(1000) && last.Result.WasKeyed, "Live-Betrieb beendet: Gerät sendet weiter");
        }
        Check(live.TransmitAsync(new TxJob()).GetAwaiter().GetResult().Error != null, "nach Stop kein Senden");
    }

    /// <summary>Messwerte bei kleiner Leistung, Erkennen von „keine Leistung“, Hinweis bei unüblicher Frequenz.</summary>
    private static void Power()
    {
        string sep = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Check(MeterCal.WattsText(0) == "0 W" && MeterCal.WattsText(IcomMeter.PoRaw(3, 100)) == "0" + sep + "7 W" && IcomMeter.PoRaw(1, 10) > 0
            && MeterCal.PoWatts(IcomMeter.PoRaw(26, 100)) is > 5.8 and < 6.4 && MeterCal.WattsAbout(0) == "0 W" && MeterCal.WattsAbout(100) == "≈ 26 W" && MeterCal.WattsText(100) == "26 W", "Leistung als Text: " + MeterCal.WattsText(IcomMeter.PoRaw(3, 100)));
        var start = DateTimeOffset.FromUnixTimeSeconds(1_800_000_001);
        var tx = new TxTiming(start.AddSeconds(-20), start, start.AddSeconds(110));
        TxPowerWatch Watch(params (double Second, int Raw)[] values)
        {
            var w = new TxPowerWatch();
            foreach (var (second, raw) in values) w.Feed(start.AddSeconds(second), tx, raw);
            return w;
        }
        Check(Watch((0.5, 0), (1.5, 0), (2, 0), (2.5, 0), (3.1, 0)).NoPower, "0 W nicht erkannt");
        Check(!Watch((0.5, 0), (1.5, 0), (2, 0), (2.5, 0)).NoPower, "0 W zu früh gemeldet");
        Check(Watch((1.5, 0), (2, 0), (2.5, 3), (3.1, 0), (3.5, 0)) is { NoPower: false, Max: 3, Last: 0 }, "kleine Leistung als 0 W gemeldet");
        Check(Watch((1.5, -1), (2, -1), (2.5, -1), (3.1, -1), (4, -1)) is { NoPower: false, Max: -1 }, "fehlende Messwerte als 0 W gemeldet");
        TxPowerWatch Alc(params int[] percent)
        {
            var w = new TxPowerWatch();
            for (int i = 0; i < percent.Length; i++) w.Feed(start.AddSeconds(1 + i * 0.3), tx, 20, percent[i] * MeterCal.AlcFull / 100);
            return w;
        }
        Check(Alc(80, 80, 80, 80) is { HighAlc: true, HadHighAlc: true } && Alc(80, 80, 0, 80, 80, 80).HighAlc, "ALC hoch nicht erkannt");
        Check(!Alc(80, 80, 0, 0, 80, 0, 0).HadHighAlc && !Alc(30, 30, 30, 30, 30, 30).HadHighAlc, "ALC hoch bei Spitzen oder kleinem Ausschlag gemeldet");
        Check(Alc(80, 80, 80, 80, 0, 0, 0, 0) is { HighAlc: false, HadHighAlc: true }, "Hinweis ALC hoch geht nicht weg");
        Check(DigitalPresets.TxHint("WSPR", 21094600, 1500) == null && DigitalPresets.TxHint("FT8", 14074000, 200) == null && DigitalPresets.TxHint("CW", 21340000, 700) == null
            && DigitalPresets.TxHint("WSPR", 0, 1500) == null, "Frequenz passt, trotzdem Hinweis");
        Check(DigitalPresets.TxHint("WSPR", 21340000, 1500)?.Contains("15 m") == true && DigitalPresets.TxHint("WSPR", 21074000, 1500) != null && DigitalPresets.TxHint("FT8", 144300000, 1500)?.Contains("2 m") == true && DigitalPresets.TxHint("FT8", 144174000, 1500) == null && DigitalPresets.TxHint("WSPR", 432300000, 1500) == null, "Hinweis bei unüblicher Frequenz fehlt");
    }

    /// <summary>Während der eigenen Sendung bekommen die Decoder Stille: Sie dürfen dabei nichts ausgeben und müssen danach weiter empfangen.</summary>
    private static void SilenceWhileSending()
    {
        const int rate = 12000;
        foreach (string mode in new[] { "FT8", "FT4", "WSPR" })
        {
            string message = mode == "WSPR" ? "K1ABC FN42 37" : "CQ K1ABC FN42";
            double period = TxSignal.PeriodOf(mode), zero = 1_800_000_000 / 120 * 120;
            var signal = TxSignal.Create(new TxRequest(mode, message, 1500), "K1ABC", out _)!;
            var heard = new List<string>();
            var ftx = mode == "WSPR" ? null : new FtxDecoder(rate, mode == "FT8" ? FtxProtocol.Ft8 : FtxProtocol.Ft4) { DecodeSynchronously = true };
            var wspr = mode == "WSPR" ? new WsprDecoder(rate, new WsprSettings(1500, 200, 20, 2000)) { DecodeSynchronously = true } : null;
            if (ftx is not null) ftx.SpotDecoded += spot => { lock (heard) heard.Add(spot.Message); };
            if (wspr is not null) wspr.SpotDecoded += spot => { lock (heard) heard.Add(spot.Call); };
            var all = new short[(int)(rate * period * 3.2)];
            var tone = TxSignal.ToPcm(signal.Render(rate, false), rate, 0.1);
            var random = new Random(4);
            int from = (int)(rate * 2 * period), begin = from + (int)(rate * signal.StartOffset); // zwei Takte Stille, dann ein Signal im Rauschen
            for (int i = from; i < all.Length; i++) all[i] = (short)(random.Next(-300, 301) + (i >= begin && i - begin < tone.Length ? tone[i - begin] : 0));
            for (int i = 0; i < all.Length; i += rate)
            {
                var block = all[i..Math.Min(all.Length, i + rate)];
                if (ftx is not null) ftx.ProcessAt(block, zero + i / (double)rate); else wspr!.ProcessAt(block, zero + i / (double)rate);
                if (i == (int)(rate * (int)(2 * period))) { Thread.Sleep(300); lock (heard) Check(heard.Count == 0, mode + ": Stille ergibt eine Meldung"); }
            }
            Check(SpinWait.SpinUntil(() => { lock (heard) return heard.Count == 1 && heard[0].Contains("K1ABC", StringComparison.Ordinal); }, 20000), mode + ": Empfang nach Stille: " + string.Join(" | ", heard));
        }
    }

    /// <summary>Pegel einmessen: Auswertung mit gedachten Kennlinien und ein vollständiger Durchgang mit simuliertem IC-7110.</summary>
    private static void Calibrate()
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        double seconds = LevelCalibration.Steps.Length * LevelCalibration.StepSeconds;
        var timing = new TxTiming(start, start, start.AddSeconds(seconds));
        Check(seconds <= 10 && TxSignal.LevelSweep(1500).Render(48000, false) is var tone && Math.Abs(tone.Length / 48000.0 - seconds) < 0.01
            && Math.Abs(tone.Take(4800).Max() - 0.03) < 0.002 && Math.Abs(tone.Skip(tone.Length - 4800).Max() - 0.8) < 0.01, "Einmesston: Länge oder Pegel");
        // Kennlinie: Leistung steigt mit dem Quadrat des Pegels bis zur eingestellten Leistung, darüber greift die ALC ein
        CalibrationResult Curve(double knee, double watts, Func<int, int>? alcRaw = null, double until = 99)
        {
            var c = new LevelCalibration();
            double t = 0;
            for (; t < Math.Min(seconds, until) && !c.Done; t += 0.3)
            {
                int l = LevelCalibration.LevelAt(start.AddSeconds(t), timing);
                double x = l / knee;
                c.Feed(start.AddSeconds(t), timing, MeterCal.RawFromWatts(watts * Math.Min(1, x * x)), alcRaw?.Invoke(l) ?? (x <= 1 ? 0 : 40));
            }
            return c.Result();
        }
        Check(Curve(12, 30) is { Outcome: CalibrationOutcome.Found, Level: 10, AlcRaw: 0, LinearLevel: 8 }, "Einmessen: Knick bei 12 %");
        Check(Curve(12, 30, l => l >= 13 ? 40 : l >= 7 ? 3 : 0) is { Outcome: CalibrationOutcome.Found, Level: 10, LinearLevel: 4 }, "Einmessen: PSK31 ganz ohne ALC-Ausschlag");
        Check(Curve(50, 30) is { Outcome: CalibrationOutcome.Found, Level: 45 }, "Einmessen: Knick bei 50 %");
        Check(Curve(25, 30, _ => 0) is { Outcome: CalibrationOutcome.Found, Level: 25 }, "Einmessen: ohne ALC-Ausschlag nicht unnötig laut");
        Check(Curve(2, 30).Outcome == CalibrationOutcome.AlwaysHigh, "Einmessen: ALC schon bei kleinstem Pegel");
        int reading = 0;
        CalibrationResult Early(int highs) { reading = 0; return Curve(12, 30, l => reading++ < highs || l > 12 ? 40 : 0); }
        Check(Early(4) is { Outcome: CalibrationOutcome.Found, Level: 10 } && Early(6) is { Outcome: CalibrationOutcome.Found, Level: 10 }, $"Einmessen: ALC nur am Anfang gilt als zu hoher Pegel: {Early(4)}, {Early(6)}");
        Check(Curve(50, 30, l => reading++ % 11 == 10 || l > 50 ? 40 : 0) is { Outcome: CalibrationOutcome.Found, Level: 45 or 33 }, "Einmessen: einzelner Ausreißer der ALC beendet die Messung");
        Check(Curve(12, 0, _ => 0).Outcome == CalibrationOutcome.NoPower, "Einmessen: keine Leistung");
        Check(Curve(12, 30, _ => -1).Outcome == CalibrationOutcome.NoReadings, "Einmessen: keine Messwerte");
        Check(Curve(50, 30, null, 2).Outcome == CalibrationOutcome.Aborted, "Einmessen: Abbruch übernimmt einen Pegel");

        // SWR: über 3 sofort Schluss, aber nicht bei einem Ausreißer, ohne Leistung oder ohne Messwert
        (CalibrationResult Result, double Ended) Swr(Func<int, double> swrAt, double watts = 30, int po = -2)
        {
            var c = new LevelCalibration();
            int i = 0;
            double t = 0.1;
            for (; t < seconds; t += 0.3, i++)
            {
                double x = LevelCalibration.LevelAt(start.AddSeconds(t), timing) / 50.0, s = swrAt(i);
                if (c.Feed(start.AddSeconds(t), timing, po != -2 ? po : MeterCal.RawFromWatts(watts * Math.Min(1, x * x)), x <= 1 ? 0 : 40, s < 0 ? -1 : MeterCal.RawFromSwr(s))) break;
            }
            return (c.Result(), t);
        }
        Check(Swr(_ => 1.3) is { Result: { Outcome: CalibrationOutcome.Found, Level: 45, Swr: > 1.2 and < 1.4 } }, "Einmessen: gutes SWR");
        Check(Swr(_ => 3.0).Result.Outcome == CalibrationOutcome.Found, "Einmessen: SWR genau 3 bricht ab");
        Check(Swr(i => i >= 20 ? 3.4 : 1.5) is { Result: { Outcome: CalibrationOutcome.HighSwr, Swr: > 3.3 and < 3.5 }, Ended: < 6.6 }, "Einmessen: SWR über 3 bricht nicht nach zwei Messwerten ab: " + Swr(i => i >= 20 ? 3.4 : 1.5));
        Check(Swr(i => i == 0 || i == 12 ? 5 : 1.5).Result.Outcome == CalibrationOutcome.Found, "Einmessen: einzelner Ausreißer beim SWR bricht ab");
        Check(Swr(_ => 5, 30, MeterCal.RawFromWatts(0.3)) is { Result.Outcome: CalibrationOutcome.HighSwr, Ended: < 1.7 }, "Einmessen: hohes SWR bei kleiner Leistung");
        Check(Swr(_ => 5, 30, 0).Result is { Outcome: not CalibrationOutcome.HighSwr, Swr: 0 }, "Einmessen: SWR ohne Leistung gewertet");
        Check(Swr(_ => -1) is { Result: { Outcome: CalibrationOutcome.Found, Swr: 0 } }, "Einmessen: fehlendes SWR nicht erkennbar");

        // Gerät folgt dem Ton, den es gerade bekommt: ab 12 % Aussteuerung greift die ALC ein
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 21094600 };
        sim.Menus[128] = [5];
        var live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
        var sink = new FakeSink();
        sink.OnPlay = cancel =>
        {
            var clock = Stopwatch.StartNew();
            sim.TxMeter = sub =>
            {
                int at = (int)Math.Min(clock.Elapsed.TotalSeconds * 48000, sink.Played!.Length - 480);
                double x = sink.Played!.Skip(at).Take(480).Max(v => (int)v) / 32767.0 / 0.12;
                return sub == 0x11 ? (int)(60 * Math.Min(1, x * x)) : sub == 0x13 && x > 1 ? 70 : 0;
            };
            cancel.WaitHandle.WaitOne((int)(sink.Played!.Length / 48.0));
        };
        var tx = new DigitalTransmitter(live.TransmitAsync, _ => sink);
        var calibration = new LevelCalibration();
        // Spektrum: genau der Ton, der zum Gerät geht, und nur beim Senden
        Check(tx.AudioAt(TimeSync.UtcNow, 100) is null, "TX-Spektrum ohne Senden");
        double strongest = 0, amplitude = 0;
        live.StatusChanged += st =>
        {
            if (tx.Timing is not { Start: { } begin, Keyed: true } || TimeSync.UtcNow < begin.AddSeconds(0.3) || tx.AudioAt(TimeSync.UtcNow, 8192) is not { } audio) return;
            var bins = new DisplaySpectrum(audio.Rate).Process(audio.Samples);
            int top = Array.IndexOf(bins, bins.Max());
            strongest = (top + 1) * DigitalSpectrum.MaxHz / 256.0;
            amplitude = bins[top];
        };
        // Nach dem ersten hohen ALC-Messwert muss der nächste das Ende bringen. In Messwerten geprüft, nicht in Sekunden: Wie dicht sie kommen, hängt vom Rechner ab
        var spent = Stopwatch.StartNew();
        double stoppedAt = -1, wantedAt = -1;
        bool overdue = false;
        live.StatusChanged += st =>
        {
            if (!st.Transmitting) return;
            var (now, timing) = (TimeSync.UtcNow, tx.Timing);
            bool done = calibration.Feed(now, timing, st.PoRaw, st.AlcRaw, st.SwrRaw);
            if (done) { stoppedAt = spent.Elapsed.TotalSeconds; tx.Stop(); }
            if (stoppedAt >= 0 || timing is not { Start: { } begin, End: not null }) return;
            if (wantedAt >= 0) overdue = true;
            else if (MeterCal.AlcPercent(st.AlcRaw) > 10 && (now - begin).TotalSeconds is > 0 and var at && at % LevelCalibration.StepSeconds > 0.5) wantedAt = spent.Elapsed.TotalSeconds;
        };
        var sent = tx.SendAsync(TxSignal.LevelSweep(1500), Device, 1).GetAwaiter().GetResult();
        var found = calibration.Result();
        Check(Math.Abs(strongest - 1500) < 25 && amplitude is > 0.02 and < 0.2 && tx.AudioAt(TimeSync.UtcNow, 100) is null, $"TX-Spektrum: {strongest:0} Hz, {amplitude:0.000}");
        Check(sent is { WasKeyed: true, Error: null, MayStillTransmit: false } && !sim.Transmitting && stoppedAt >= 0 && !overdue && spent.Elapsed.TotalSeconds - stoppedAt < 4, $"Einmessen endet nicht, sobald die ALC eingreift: Messwert {wantedAt:0.0} s, Stopp {stoppedAt:0.0} s, Ende {spent.Elapsed.TotalSeconds:0.0} s, {sent.Error}");
        // Auf einem ausgelasteten Rechner kann auf einer Stufe der Messwert fehlen, dann gilt die nächstkleinere: nie eine lautere
        Check(found is { Outcome: CalibrationOutcome.Found, Level: 10 or 7 }, "Einmessen am simulierten Gerät: " + found);
        Check(sim.Written.ToArray().All(w => !w.StartsWith("1A 05", StringComparison.Ordinal) && !w.StartsWith("14 ", StringComparison.Ordinal)), "Einmessen verstellt etwas am Gerät");

        // Zweites Einmessen gleich danach, die ALC zeigt vom ersten noch bis 1 s nach Tonbeginn an: gleiches Ergebnis (Gerätetest DG1MLK 2026-12-30)
        var follow = sink.OnPlay;
        sink.OnPlay = cancel =>
        {
            var clock = Stopwatch.StartNew();
            Task.Run(() => { Thread.Sleep(30); var meter = sim.TxMeter; sim.TxMeter = sub => sub == 0x13 && clock.ElapsedMilliseconds < 1000 ? 70 : meter!(sub); });
            follow!(cancel);
        };
        calibration = new LevelCalibration();
        sent = tx.SendAsync(TxSignal.LevelSweep(1500), Device, 1).GetAwaiter().GetResult();
        found = calibration.Result();
        Check(sent is { WasKeyed: true, Error: null } && found is { Outcome: CalibrationOutcome.Found, Level: 10 or 7 }, "Zweites Einmessen am simulierten Gerät: " + found);

        // Antenne schlecht: nach gut einer Sekunde steigt das SWR (Icom-Rohwert 160 = 4,0)
        sink.OnPlay = cancel =>
        {
            var clock = Stopwatch.StartNew();
            sim.TxMeter = sub => sub == 0x11 ? 40 : sub == 0x12 && clock.ElapsedMilliseconds > 1200 ? 160 : 0;
            cancel.WaitHandle.WaitOne((int)(sink.Played!.Length / 48.0));
        };
        calibration = new LevelCalibration();
        spent.Restart();
        sent = tx.SendAsync(TxSignal.LevelSweep(1500), Device, 1).GetAwaiter().GetResult();
        found = calibration.Result();
        Check(found is { Outcome: CalibrationOutcome.HighSwr, Swr: > 3.8 and < 4.2 } && sent is { WasKeyed: true, Error: null, MayStillTransmit: false } && !sim.Transmitting && spent.Elapsed.TotalSeconds < 6,
            $"Einmessen bei hohem SWR am simulierten Gerät: {found}, {spent.Elapsed.TotalSeconds:0.0} s, {sent.Error}");
        live.Stop();
    }

    /// <summary>
    /// Ablage und Split: digital nie tasten (Fall DG1MLK 2026-12-30: Einmessen auf 7,074 MHz mit DUP− ging auf 6,574 MHz), Knopf TX und VOX
    /// nach der wirklichen Sendefrequenz, ausschalten nur mit eigenem Befehl, nie einschalten.
    /// </summary>
    private static void Shifted()
    {
        bool Sent(LiveController live, TxSignal signal, out TxResult r) { r = new DigitalTransmitter(live.TransmitAsync, _ => new FakeSink()).SendAsync(signal, Device, 1).GetAwaiter().GetResult(); return r.WasKeyed; }
        bool Voiced(LiveController live) { var job = TxJob.Voice(); job.Prepare = _ => 0.3; return live.TransmitAsync(job).GetAwaiter().GetResult().WasKeyed; }

        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 7074000, Shift = 0x11, OffsetHz = 500000 };
        sim.Menus[128] = [5];
        var said = new List<string>();
        RadioStatus? shown = null;
        var live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110, x => { lock (said) said.Add(x); });
        live.StatusChanged += st => shown = st;
        Check(SpinWait.SpinUntil(() => shown?.Shift is { State: TxShift.Kind.Minus, TxHz: 6574000, Name: "DUP−" }, 5000), "DUP− nicht gelesen");
        foreach (var signal in new[] { TxSignal.LevelSweep(1500), TxSignal.LevelTone(1500), Signal("PSK31", "TEST", 1500) })
            Check(!Sent(live, signal, out var r) && r.Error?.Contains("DUP−") == true && r.Error.Contains("6,574"), "trotz DUP− getastet: " + r.Error);
        Check(!Voiced(live), "TX: DUP− führt aus dem Band");
        sim.Shift = 0x12; sim.OffsetHz = 100000;
        Check(!Sent(live, TxSignal.LevelTone(1500), out _) && Voiced(live), "DUP+ im Band: digital gesperrt, TX erlaubt");
        sim.Shift = 0x01; sim.SplitHz = 7060000;
        Check(!Sent(live, TxSignal.LevelTone(1500), out var split) && split.Error?.Contains("Split") == true && Voiced(live), "Split: digital gesperrt, TX im Band erlaubt");
        sim.SplitHz = 7250000;
        Check(!Voiced(live), "TX: Split außerhalb des Bands");
        sim.SplitHz = -1;
        Check(!Sent(live, TxSignal.LevelTone(1500), out _) && !Voiced(live), "Split mit unbekannter Sendefrequenz");

        // VOX und Relaisbetrieb
        var vox = RigProfiles.Ic7110.LiveFuncs.First(f => f.Key == "VOX");
        bool VoxOn() { live.Set(vox, "1"); SpinWait.SpinUntil(() => sim.Written.ToArray().Contains("16 46 01"), 700); return sim.Written.ToArray().Contains("16 46 01"); }
        Check(!VoxOn(), "VOX trotz Sendefrequenz außerhalb des Bands");
        sim.FrequencyHz = 145600000; sim.Mode = CivMode.Fm; sim.Data = false; sim.Shift = 0x11; sim.OffsetHz = 600000;
        Check(Voiced(live) && VoxOn(), "Relaisbetrieb mit DUP− gesperrt");
        sim.OffsetHz = 2000000;
        Check(!Voiced(live), "Relais: Eingabe außerhalb des Bands");
        Check(!sim.Written.ToArray().Any(w => w.StartsWith("0F", StringComparison.Ordinal)), "Ablage von selbst verstellt");

        // Ausschalten auf Knopfdruck, danach geht digital wieder
        live.Enqueue(TxShift.Command + "0;", "Test");
        Check(SpinWait.SpinUntil(() => sim.Shift == 0 && shown?.Shift is { Active: false }, 5000) && sim.Written.ToArray().Contains("0F 10"), "DUP nicht ausgeschaltet");
        sim.Shift = 0x01;
        live.Enqueue(TxShift.Command + "0;", "Test");
        Check(SpinWait.SpinUntil(() => sim.Shift == 0 && sim.Written.ToArray().Contains("0F 00"), 5000) && sim.Written.ToArray().Count(w => w == "0F 00") == 1, "Split nicht ausgeschaltet");
        sim.FrequencyHz = 7074000; sim.Mode = CivMode.Usb; sim.Data = true;
        Check(Sent(live, Signal("PSK31", "E", 1500), out var free) && free.Error == null, "ohne Ablage nicht gesendet: " + free.Error);
        // erst nach der Prüfung eingeschaltet: vor dem ersten Ton wieder auf Empfang
        bool toned = false;
        var late = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, Prepare = _ => { sim.OffsetHz = 500000; sim.Shift = 0x11; return 2.0; }, Keyed = () => toned = true };
        var cut = live.TransmitAsync(late).GetAwaiter().GetResult();
        Check(cut.Error?.Contains("6,574") == true && !toned && !sim.Transmitting, "DUP− nach der Prüfung eingeschaltet: " + cut.Error);
        // Keine, unverständliche oder abgelehnte Antwort: unbekannt ist nicht „aus“
        foreach (int state in new[] { -1, -2, 0x13 })
        {
            sim.Shift = state;
            int on = sim.Written.ToArray().Count(w => w is "16 46 01" or "1C 00 01");
            Check(!Sent(live, TxSignal.LevelTone(1500), out var unknown) && unknown.Error?.Contains(TxShift.NoAnswer.Problem) == true && !Voiced(live), $"Ablage unbekannt ({state}), trotzdem getastet: {unknown.Error}");
            live.Set(vox, "1");
            Check(SpinWait.SpinUntil(() => shown?.Shift is { Known: false }, 9000) && sim.Written.ToArray().Count(w => w is "16 46 01" or "1C 00 01") == on, $"Ablage unbekannt ({state}): VOX eingeschaltet oder Anzeige meldet „aus“");
            sim.Shift = 0;
            Check(Sent(live, Signal("PSK31", "E", 1500), out var again), "Ablage wieder lesbar, trotzdem gesperrt: " + again.Error);
            Check(SpinWait.SpinUntil(() => shown?.Shift is { State: TxShift.Kind.None }, 5000), "Ablage bleibt in der Anzeige unbekannt");
        }
        live.Stop();
        // Gerät hat den Befehl noch nie beantwortet: Es kennt ihn nicht, kein Grund zum Sperren
        sim.Shift = -1;
        live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
        Check(Sent(live, Signal("PSK31", "E", 1500), out var old), "Gerät ohne Abfrage der Ablage gesperrt: " + old.Error);
        live.Stop();

        foreach (var (rig, transport, on, off, garble) in new (RigProfile, ICatTransport, Action, Action, Action<int>)[] { Yaesu(), Kenwood() })
        {
            var other = Live(transport, rig);
            on();
            Check(!Sent(other, TxSignal.LevelTone(1500), out var blocked) && blocked.Error?.Contains("Split") == true && !Voiced(other), rig.Name + ": Split: " + blocked.Error);
            foreach (int kind in new[] { 1, 2 })
            {
                garble(kind);
                Check(!Sent(other, TxSignal.LevelTone(1500), out var unread) && unread.Error?.Contains(TxShift.NoAnswer.Problem) == true && !Voiced(other), $"{rig.Name}: Split nicht lesbar ({kind}), trotzdem getastet: {unread.Error}");
            }
            garble(0);
            off();
            Check(Sent(other, Signal("PSK31", "E", 1500), out var fine), rig.Name + ": ohne Split gesperrt: " + fine.Error);
            other.Stop();
        }
        static (RigProfile, ICatTransport, Action, Action, Action<int>) Yaesu()
        {
            var radio = new SimulatedRadio { SimVfo = true, SimFrequencyHz = 14070000 };
            return (RigProfiles.Ft991a, radio, () => radio.SimSplitHz = 14500000, () => radio.SimSplitHz = 0, kind => radio.SimSplitAnswer = kind == 0 ? null : kind == 1 ? "?;" : "");
        }
        static (RigProfile, ICatTransport, Action, Action, Action<int>) Kenwood()
        {
            var radio = new SimulatedKenwoodRadio { FrequencyHz = 14070000, Mode = '2', Data = true };
            return (RigProfiles.Ts590s, new KenwoodCatBridge(radio, RigProfiles.Ts590s), () => radio.SplitHz = 14500000, () => radio.SplitHz = 0, kind => radio.SplitUnreadable = kind != 0);
        }
        VoxWhileSending();
        // FT-991A in FM: Ablage aus Menü 082, außerhalb von FM ohne Wirkung
        var fm = new SimulatedRadio { SimVfo = true, SimMode = '4', SimFrequencyHz = 145600000, SimShift = '2' };
        fm.Menus["082"] = "0600";
        TxShift? Read() { using var radio = new Ft991a(fm, _ => { }); return TxShift.Read(RigProfiles.Ft991a, radio); }
        Check(Read() is { State: TxShift.Kind.Minus, TxHz: 145000000 }, "FT-991A: Ablage in FM: " + TxShift.Key(Read()));
        fm.SimMode = 'C';
        Check(Read() is { Active: false }, "FT-991A: Ablage außerhalb von FM");

        Check(RigProfiles.All.SelectMany(r => r.LiveFuncs).All(f => f.Prefix != TxShift.Command && f.ReadCmd != TxShift.Command), "Kürzel für die Ablage ist schon vergeben");
        bool Allowed(params byte[] p) => TxGuard.CivBlockReason(p) == null;
        Check(Allowed(0x0F) && Allowed(0x0C) && Allowed(0x1C, 0x03) && Allowed(0x0F, 0x00) && Allowed(0x0F, 0x10), "Ablage lesen und ausschalten");
        Check(!Allowed(0x0F, 0x01) && !Allowed(0x0F, 0x11) && !Allowed(0x0F, 0x12) && !Allowed(0x0D, 0, 0, 0) && !Allowed(0x0C, 0) && !Allowed(0x1C, 0x03, 0), "Ablage einschalten muss gesperrt sein");
    }

    /// <summary>
    /// Am Gerät verstellt, während der Durchgang auf seinen Takt wartet: nicht tasten, die neue Einstellung bleibt. Beim Senden verstellt: sofort
    /// Empfang. Unverändert: Das Tasten bleibt trotz der zweiten Prüfung im Takt.
    /// </summary>
    private static void MovedWhileWaiting()
    {
        var civ = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14070000 };
        civ.Menus[128] = [5];
        var yaesu = new SimulatedRadio { SimVfo = true, SimFrequencyHz = 14070000 };
        // Kanal auf derselben Frequenz: nur daran zu erkennen, dass das Gerät nicht mehr im VFO-Betrieb steht
        yaesu.Memories["009"] = yaesu.Memories["003"].Replace("014074000", "014070000");
        var kenwood = new SimulatedKenwoodRadio { FrequencyHz = 14070000, Mode = '2', Data = true };
        var rigs = new (RigProfile Rig, ICatTransport, Action, Action, Action, Action, Action, Func<long>)[]
        {
            (RigProfiles.Ic7110, new CivCatBridge(civ, RigProfiles.Ic7110), () => { civ.FrequencyHz = 14070000; civ.Mode = CivMode.Usb; civ.Data = true; civ.Shift = 0; civ.MemoryMode = false; }, () => civ.FrequencyHz = 20000000, () => civ.Data = false, () => { civ.SplitHz = 14500000; civ.Shift = 0x01; }, () => { civ.MemoryMode = true; civ.FrequencyHz = 14100000; }, () => civ.FrequencyHz),
            (RigProfiles.Ft991a, yaesu, () => { yaesu.SimFrequencyHz = 14070000; yaesu.SimMode = 'C'; yaesu.SimSplitHz = 0; yaesu.SimVfo = true; }, () => yaesu.SimFrequencyHz = 20000000, () => yaesu.SimMode = '2', () => yaesu.SimSplitHz = 14500000, () => { yaesu.Send("MC009;"); }, () => yaesu.SimFrequencyHz),
            (RigProfiles.Ts590s, new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), () => { kenwood.FrequencyHz = 14070000; kenwood.Mode = '2'; kenwood.Data = true; kenwood.SplitHz = 0; kenwood.Function = 0; }, () => kenwood.FrequencyHz = 20000000, () => kenwood.Data = false, () => kenwood.SplitHz = 14500000, () => kenwood.Function = 2, () => kenwood.FrequencyHz)
        };
        Task.WaitAll(rigs.Select(r => Task.Run(() => Run(r))).ToArray());

        static void Run((RigProfile, ICatTransport, Action, Action, Action, Action, Action, Func<long>) of)
        {
            var (rig, transport, reset, frequency, mode, split, memory, hz) = of;
            long Wanted(Action change) => change == frequency ? 20000000 : change == memory && rig.Protocol == RigProtocol.IcomCiv ? 14100000 : 14070000;
            var live = Live(transport, rig);
            foreach (var (what, change) in new (string, Action?)[] { ("Frequenz", frequency), ("Betriebsart", mode), ("Split", split), ("Speicherkanal", memory), ("nichts", null) })
            {
                reset();
                var at = DateTime.UtcNow.AddSeconds(1.5);
                DateTime? keyed = null;
                var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, KeyAtUtc = at, Prepare = _ => { Task.Delay(500).ContinueWith(_ => change?.Invoke()); return 0.3; } };
                job.Keyed = () => keyed = DateTime.UtcNow;
                var r = live.TransmitAsync(job).GetAwaiter().GetResult();
                if (change is null) Check(r.WasKeyed && keyed is { } k && (k - at).TotalSeconds is > -0.05 and < 0.4, $"{rig.Name}: Takt durch die zweite Prüfung verschoben: {(keyed - at)?.TotalSeconds:0.00} s, {r.Error}");
                else Check(!r.WasKeyed && keyed == null && r.Error != null && hz() == Wanted(change), $"{rig.Name}: {what} beim Warten verstellt, trotzdem getastet: {r.Error}, {hz()}");
            }
            // ohne Takt (CW, RTTY, PSK31, Pegelton, Einmessen), mit kurzem Vorlauf oder nach langer Berechnung: verstellt, während der Ton berechnet wird
            foreach (var (what, change) in new (string, Action)[] { ("Frequenz", frequency), ("Betriebsart", mode), ("Split", split), ("Speicherkanal", memory) })
            foreach (var (sweep, lead, render) in new[] { (false, -1, 50), (true, -1, 50), (false, 0, 50), (false, 80, 10), (false, 300, 400) })
            {
                reset();
                bool keyed = false;
                var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, FixedPower = sweep, KeyAtUtc = lead < 0 ? DateTime.MinValue : DateTime.UtcNow.AddMilliseconds(lead), Prepare = _ => { Thread.Sleep(render); change(); return 0.3; }, Keyed = () => keyed = true };
                var r = live.TransmitAsync(job).GetAwaiter().GetResult();
                Check(!r.WasKeyed && !keyed && r.Error != null && hz() == Wanted(change), $"{rig.Name}: {what} beim Berechnen verstellt (Vorlauf {lead} ms), trotzdem getastet: {r.Error}, {hz()}");
            }
            foreach (var (what, change) in new (string, Action)[] { ("Frequenz", frequency), ("Betriebsart", mode), ("Split", split), ("Speicherkanal", memory) })
            foreach (bool sweep in new[] { false, true })
            {
                reset();
                var clock = Stopwatch.StartNew();
                var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, FixedPower = sweep, Prepare = _ => 12, Keyed = () => Task.Delay(300).ContinueWith(_ => change()) };
                var r = live.TransmitAsync(job).GetAwaiter().GetResult();
                Check(r.WasKeyed && !r.TimedOut && r.Error != null && !r.MayStillTransmit && clock.Elapsed.TotalSeconds < 6, $"{rig.Name}: {what} beim {(sweep ? "Einmessen" : "Senden")} verstellt, Durchgang läuft weiter: {r.Error}");
            }
            live.Stop();
        }
    }

    /// <summary>Verbindung mit langsamem Gerät: Jede Antwort braucht Delay Millisekunden.</summary>
    private sealed class SlowTransport(ICatTransport inner) : ICatTransport
    {
        public volatile int Delay, KeyDelay;
        public bool IsSimulation => inner.IsSimulation;
        public void Send(string command) { inner.Send(command); if (command == "TX1;") Thread.Sleep(KeyDelay); }
        public void DiscardInput() => inner.DiscardInput();
        public string? ReadAnswer(int timeoutMs) { if (Delay > 0) Thread.Sleep(Delay); return inner.ReadAnswer(timeoutMs); }
        public void Dispose() => inner.Dispose();
    }

    /// <summary>FT8 und FT4 beginnen nie später als erlaubt, auch wenn das Gerät langsam antwortet: lieber gar nicht senden.</summary>
    private static void SlowRadio()
    {
        Task.WaitAll(new[] { 0, 60, 150, 250, 350 }.Select(delay => Task.Run(() =>
        {
            var radio = new SimulatedRadio { SimVfo = true, SimFrequencyHz = 14080000 };
            var slow = new SlowTransport(radio);
            var live = Live(slow, RigProfiles.Ft991a);
            var signal = Signal("FT4", "CQ W9XYZ JO31", 1500);
            double Offset(DateTimeOffset at) => (at.ToUnixTimeMilliseconds() / 1000.0 - signal.StartOffset) % signal.Period;
            // Klick kurz vor dem Takt: Die Abfragen dauern bis in den Takt hinein
            while (Offset(TimeSync.UtcNow) is var o && (o < signal.Period - 0.3 || o > signal.Period - 0.1)) Thread.Sleep(20);
            slow.Delay = delay;
            var sink = new FakeSink();
            var r = new DigitalTransmitter(live.TransmitAsync, _ => sink).SendAsync(signal, Device, 0.5).GetAwaiter().GetResult();
            double late = sink.Played == null ? -1 : Offset(sink.PlayedAt);
            Check(sink.Played == null ? r.Error == (r.WasKeyed ? TxJob.SlowKeyingText : TxJob.TooLateText) && !radio.Transmitting : late <= signal.MaxLateSeconds + 0.1 || late > signal.Period - 0.5, $"FT4 bei {delay} ms je Antwort: Beginn {late:0.00} s nach dem Takt, {r.Error}");
            Check(delay > 0 || sink.Played != null, "FT4 mit schnellem Gerät nicht gesendet: " + r.Error);
            Check(delay < 350 || sink.Played == null, "FT4 mit sehr langsamem Gerät gesendet");
            live.Stop();
        })).ToArray());
    }

    /// <summary>
    /// Schnelle Antworten, aber langsames Umschalten: Beim ersten Mal steht das Gerät kurz ohne Ton auf Senden, das sagt der Text auch. Beim nächsten
    /// Mal ist die Dauer bekannt, es wird nicht getastet. Danach wird neu gemessen, ein Ausreißer sperrt also nicht dauerhaft.
    /// </summary>
    private static void SlowKeying()
    {
        var radio = new SimulatedRadio { SimVfo = true, SimFrequencyHz = 14080000 };
        var slow = new SlowTransport(radio) { KeyDelay = 1700 };
        var live = Live(slow, RigProfiles.Ft991a);
        (TxResult Result, bool Played) Once()
        {
            var sink = new FakeSink();
            var r = new DigitalTransmitter(live.TransmitAsync, _ => sink).SendAsync(Signal("FT4", "CQ W9XYZ JO31", 1500), Device, 0.5).GetAwaiter().GetResult();
            Check(!radio.Transmitting, "nach langsamem Umschalten noch auf Senden");
            return (r, sink.Played != null);
        }
        var (first, played) = Once();
        Check(first.WasKeyed && !played && first.Error == TxJob.SlowKeyingText, "langsames Umschalten: " + first.Error);
        (first, played) = Once();
        Check(!first.WasKeyed && !played && first.Error == TxJob.TooLateText, "langsames Umschalten bekannt, trotzdem getastet: " + first.Error);
        slow.KeyDelay = 0;
        (first, played) = Once();
        Check(first.WasKeyed && played && first.Error == null, "nach langsamem Umschalten gesperrt geblieben: " + first.Error);
        live.Stop();
    }

    /// <summary>
    /// Umschaltzeit bekannt, die Abfragen sind lange vor dem Takt fertig, danach wird noch gewartet: Gerechnet wird ab dem geplanten Tasten, nicht
    /// ab dem Ende der Abfragen. Reicht die Zeit dann nicht, darf das Gerät gar nicht erst umschalten.
    /// </summary>
    private static void KnownKeyingBeforeSlot()
    {
        var radio = new SimulatedRadio { SimVfo = true, SimFrequencyHz = 14070000 };
        var slow = new SlowTransport(radio) { KeyDelay = 600 };
        var live = Live(slow, RigProfiles.Ft991a);
        TxResult Once(double? lead, double latest)
        {
            slow.Delay = 150; // die ersten Abfragen dauern, also beginnt die Neuprüfung früh; sie selbst ist dann schnell fertig
            var at = lead is { } l ? DateTime.UtcNow.AddSeconds(l) : DateTime.MinValue;
            var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, KeyAtUtc = at, Prepare = _ => { slow.Delay = 0; return 0.3; } };
            if (lead != null) job.LatestKeyUtc = at.AddSeconds(latest);
            return live.TransmitAsync(job).GetAwaiter().GetResult();
        }
        var r = Once(null, 0);
        Check(r.WasKeyed && r.Error == null, "Umschaltzeit messen: " + r.Error);
        r = Once(3, 0.3);
        Check(!r.WasKeyed && r.Error == TxJob.TooLateText, "bekannte Umschaltzeit, Wartezeit bis zum Takt nicht mitgerechnet: getastet, " + r.Error);
        r = Once(3, 10);
        Check(r.WasKeyed && r.Error == null, "genug Zeit zum Umschalten, trotzdem nicht getastet: " + r.Error);
        live.Stop();
    }

    /// <summary>CI-V wie über WLAN: Rahmen gehen verloren (Drop, je Rahmen nach Payload) oder die Antworten kommen Delay ms später.</summary>
    private sealed class LossyCivPort(SimulatedCivRadio radio) : ICivPort
    {
        private readonly object gate = new();
        private readonly Queue<(DateTime Due, byte[] Data)> coming = new();
        public volatile int Delay;
        /// <summary>0 = Antwort kommt an, 1 = Antwort verloren, 2 = Befehl verloren.</summary>
        public volatile Func<byte[], int>? Drop;
        public bool IsSimulation => false;
        public bool Write(byte[] frame)
        {
            lock (gate)
            {
                int lost = CivFrame.Parse(frame) is { } f ? Drop?.Invoke(f.Payload) ?? 0 : 0;
                if (lost == 2) return TxGuard.AllowCiv(frame);
                bool ok = radio.Write(frame);
                var buffer = new byte[4096];
                int n = radio.Read(buffer, 0);
                if (n > 0 && lost == 0) coming.Enqueue((DateTime.UtcNow.AddMilliseconds(Delay), buffer[..n]));
                return ok;
            }
        }
        public bool WriteWake(byte[] frame) => radio.WriteWake(frame);
        public int Read(byte[] buffer, int timeoutMs)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                lock (gate)
                    if (coming.TryPeek(out var next) && next.Due <= DateTime.UtcNow) { coming.Dequeue(); next.Data.CopyTo(buffer, 0); return next.Data.Length; }
                if (DateTime.UtcNow >= end) return 0;
                Thread.Sleep(2);
            }
        }
        public void DiscardInput() { lock (gate) while (coming.TryPeek(out var next) && next.Due <= DateTime.UtcNow) coming.Dequeue(); }
        public void Dispose() { }
    }

    /// <summary>
    /// Icom über WLAN: Ein einzelner verlorener Rahmen, verspätete Antworten oder ein kurzer Aussetzer verhindern keine Sendung und stellen das Gerät
    /// nicht um. Bleiben die Antworten ganz aus, wird nicht getastet.
    /// </summary>
    private static void LostAnswers()
    {
        static (SimulatedCivRadio, LossyCivPort, LiveController) Rig()
        {
            // USB ohne Datenmodus: Der Durchgang stellt um und danach zurück, auch diese Befehle können verloren gehen
            var civ = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14070000, Mode = CivMode.Usb, Data = false };
            civ.Menus[128] = [5];
            var port = new LossyCivPort(civ);
            return (civ, port, Live(new CivCatBridge(port, RigProfiles.Ic7110), RigProfiles.Ic7110));
        }
        static TxJob Job() => new() { Name = "Test", LowHz = 1500, HighHz = 1510, NetworkAudio = true, Prepare = _ => 1 };
        static bool Unchanged(SimulatedCivRadio civ) => !civ.Transmitting && civ is { FrequencyHz: 14070000, Mode: CivMode.Usb, Data: false };

        // Der n-te Rahmen ab dem Klick geht verloren: jede Abfrage und jeder Befehl kommt einmal dran
        const int workers = 8;
        Task.WaitAll(Enumerable.Range(0, workers).Select(w => Task.Factory.StartNew(() =>
        {
            var (civ, port, live) = Rig();
            for (int k = w; k < 120; k += workers)
            {
                int n = k / 2, lost = 1 + k % 2, count = 0;
                string what = "";
                port.Drop = p => { if (count++ != n) return 0; what = CivFrame.Hex(p); return lost; };
                var r = live.TransmitAsync(Job()).GetAwaiter().GetResult();
                port.Drop = null;
                Check(r is { WasKeyed: true, Error: null, MayStillTransmit: false } && Unchanged(civ), $"{(lost == 1 ? "Antwort" : "Befehl")} {n} ({what}) verloren: {r.Error}, {civ.Mode:X2}, {civ.Data}, {civ.FrequencyHz}");
            }
            live.Stop();
        }, TaskCreationOptions.LongRunning)).Append(Task.Factory.StartNew(() =>
        {
            var (civ, port, live) = Rig();
            foreach (int delay in new[] { 100, 250, 400 })
            {
                port.Delay = delay;
                var r = live.TransmitAsync(Job()).GetAwaiter().GetResult();
                Check(r is { WasKeyed: true, Error: null, MayStillTransmit: false } && Unchanged(civ), $"Antworten {delay} ms verspätet: {r.Error}, {civ.Mode:X2}, {civ.Data}");
            }
            live.Stop();
        }, TaskCreationOptions.LongRunning)).Append(Task.Factory.StartNew(() =>
        {
            var (civ, port, live) = Rig();
            int Keyings() => civ.Written.ToArray().Count(w => w == "1C 00 01");
            // Aussetzer: Das Gerät gilt schon als aus. Kommt es beim Klick gleich wieder, wird gesendet, sonst nicht
            foreach (bool back in new[] { true, false })
            {
                port.Drop = _ => 1;
                Check(SpinWait.SpinUntil(() => live.RadioOn == false, 15000), "Aussetzer nicht bemerkt");
                int before = Keyings();
                var sending = live.TransmitAsync(Job());
                if (back) { Thread.Sleep(800); port.Drop = null; }
                var r = sending.GetAwaiter().GetResult();
                if (back) Check(r is { WasKeyed: true, Error: null } && live.RadioOn == true && Unchanged(civ), "nach kurzem Aussetzer nicht gesendet: " + r.Error);
                else Check(!r.WasKeyed && Keyings() == before && r.Error == L.T("Nicht gesendet: Das Gerät antwortet gerade nicht. Bitte Verbindung prüfen und noch einmal „Senden“ drücken."), "ohne Antwort: " + r.Error);
                port.Drop = null;
                Check(SpinWait.SpinUntil(() => live.RadioOn == true, 15000), "Gerät nach dem Aussetzer nicht wieder da");
            }
            // Adresse im Kopf: Ein einzelner Aussetzer direkt vor der Sendung lässt sie nicht bis zum Ende der Sendung rot
            bool? shown = null, whileSending = null;
            live.StateChanged += (ok, _) => shown = ok;
            port.Drop = p => p.Length == 1 && p[0] == 0x03 ? 1 : 0;
            Check(SpinWait.SpinUntil(() => shown == false, 15000), "einzelner Aussetzer nicht angezeigt");
            var noticed = Job();
            noticed.Keyed = () => whileSending = shown;
            var waiting = live.TransmitAsync(noticed);
            port.Drop = null;
            Check(waiting.GetAwaiter().GetResult().WasKeyed && whileSending == true, $"Verbindung beim Senden weiter als gestört angezeigt: {whileSending}");
            // Eine Prüfung bleibt dauerhaft ohne Antwort: Frequenz, Betriebsart, Datenmodus, Ablage
            foreach (byte cmd in new byte[] { 0x03, 0x04, 0x1A, 0x0F })
            {
                civ.Data = true; // nichts umzustellen
                port.Drop = p => p[0] == cmd && (cmd != 0x1A || p[1] == 0x06) && p.Length == (cmd == 0x1A ? 2 : 1) ? 1 : 0;
                int before = Keyings();
                var r = live.TransmitAsync(Job()).GetAwaiter().GetResult();
                Check(!r.WasKeyed && Keyings() == before && r.Error != null, $"ohne Antwort auf {cmd:X2} getastet");
                port.Drop = null;
            }
            live.Stop();
        }, TaskCreationOptions.LongRunning)).ToArray());
    }

    /// <summary>Icom: Speicherbetrieb beim Senden auch dann erkennen, wenn Frequenz und Betriebsart des Kanals gleich sind.</summary>
    private static void IcomMemoryWhileSending()
    {
        var civ = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14070000, Mode = CivMode.Usb, Data = true };
        civ.Menus[128] = [5];
        var bridge = new CivCatBridge(civ, RigProfiles.Ic7110);
        var live = Live(bridge, RigProfiles.Ic7110);
        foreach (bool recall in new[] { false, true })
        {
            // Keyed läuft auf dem Thread der Verbindung, darf den Befehl also geben
            var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, Prepare = _ => 4, Keyed = () => { if (recall) bridge.Send("MC001;"); civ.FrequencyHz = 14070000; civ.Mode = CivMode.Usb; civ.Data = true; } };
            var r = live.TransmitAsync(job).GetAwaiter().GetResult();
            Check(r.WasKeyed && !r.MayStillTransmit && r.TimedOut == !recall && (r.Error != null) == recall, $"Icom, Speicherkanal beim Senden ({recall}): {r.Error}");
        }
        live.Stop();
    }

    /// <summary>
    /// VOX beim Senden mit Knopf TX eingeschaltet: geht erst nach dem Durchgang ans Gerät und nur, wenn die Sendefrequenz dann im Band liegt.
    /// </summary>
    private static void VoxWhileSending()
    {
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 7074000 };
        var live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
        string shown = "";
        live.ValueChanged += (key, value) => { if (key == "VOX") shown = value; };
        var vox = RigProfiles.Ic7110.LiveFuncs.First(f => f.Key == "VOX");
        int On() => sim.Written.ToArray().Count(w => w == "16 46 01");
        void Voice(Action inside, string what)
        {
            var job = TxJob.Voice();
            var task = live.TransmitAsync(job);
            Check(SpinWait.SpinUntil(() => sim.Transmitting, 5000), what + ": TX startet nicht");
            Thread.Sleep(300);
            int before = On();
            inside();
            Thread.Sleep(700);
            Check(On() == before && sim.Transmitting, what + ": VOX ging beim Senden ungeprüft ans Gerät");
            job.Release();
            Check(task.Wait(5000) && !task.Result.MayStillTransmit, what + ": TX endet nicht");
        }
        Voice(() => { sim.Shift = 0x11; sim.OffsetHz = 500000; live.Set(vox, "1"); }, "VOX mit DUP− aus dem Band");
        Check(SpinWait.SpinUntil(() => shown == "0", 4000) && On() == 0, "VOX nach dem Senden trotz Sendefrequenz außerhalb des Bands, Anzeige " + shown);
        sim.Shift = 0;
        Voice(() => { live.Set(vox, "1"); Thread.Sleep(400); live.Set(vox, "0"); }, "VOX ein und wieder aus");
        Thread.Sleep(600);
        Check(On() == 0, "VOX trotz Ausschaltens eingeschaltet");
        Voice(() => live.Set(vox, "1"), "VOX im Band");
        Check(SpinWait.SpinUntil(() => On() == 1, 4000), "VOX nach dem Senden nicht eingeschaltet");
        live.Stop();
    }

    /// <summary>
    /// Fall DG1MLK 2026-12-30: Speicherkanal mit Ablage aufgerufen, dann digital. Die Ablage bleibt am Gerät stehen und muss beim Einstellen
    /// ausgehen. FM (Relais) bleibt unverändert, von Hand eingeschalteter Split auch, der Speicher wird nie geschrieben.
    /// </summary>
    private static void ChannelShift()
    {
        var keep = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { OffsetHz = 500000, SplitHz = 7090000 };
        sim.Menus[128] = [5];
        var stored = sim.Memories.ToDictionary(m => m.Key, m => (byte[])m.Value.Clone());
        var live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
        try
        {
            var rig = new RigControl(() => live);
            live.StatusChanged += rig.OnStatus;
            bool Until(Func<bool> done) => SpinWait.SpinUntil(done, 5000);
            void Recall(int shift)
            {
                sim.Shift = 0; sim.RecallShift = shift;
                live.Enqueue("MC000001;", "Test");
                Check(Until(() => rig.LastStatus is { State: '1', Shift.Active: true }) && sim.Shift == shift, $"Kanal mit Ablage {shift:X2} nicht aufgerufen");
            }
            void Jump(string what, int shift, bool stays, Action go, long hz)
            {
                go();
                Check(Until(() => rig.LastStatus is { State: '0' } st && st.FrequencyHz == hz && st.Shift?.Active == stays) && sim.Shift == (stays ? shift : 0), $"{what}, Ablage {shift:X2}: am Gerät {sim.Shift:X2}, {rig.LastStatus?.FrequencyHz}");
            }
            foreach (int shift in new[] { 0x11, 0x12, 0x01 })
            {
                Recall(shift);
                Jump("Kanal, dann digital", shift, false, () => rig.Tune(7074000, "DATA-USB", "FT8", digital: true), 7074000);
                Recall(shift);
                Jump("Kanal, dann Betriebsart", shift, false, () => rig.SetMode("DATA-USB"), sim.FrequencyHz);
                Recall(shift);
                Jump("Kanal, dann Rundfunk", shift, false, () => rig.Tune(6070000, "AM", "Test"), 6070000);
                Recall(shift);
                Jump("Kanal, dann FM", shift, true, () => rig.Tune(145600000, "FM", "Test"), 145600000);
            }
            sim.FrequencyHz = 7074000; sim.Mode = CivMode.Usb; sim.Data = true;
            sim.Shift = 0x01;
            Check(Until(() => rig.LastStatus is { State: '0', Shift.State: TxShift.Kind.Split }), "Split im VFO-Betrieb nicht gemeldet");
            Jump("Split von Hand, neue Station", 0x01, true, () => rig.Tune(7080000, "LSB", "Test"), 7080000);
            Jump("Split von Hand, dann digital", 0x01, false, () => rig.Tune(7074000, "DATA-USB", "FT8", digital: true), 7074000);
            // am Gerät aufgerufener Kanal: das Programm erfährt nichts davon
            sim.MemoryMode = true; sim.Shift = 0x11;
            Jump("Kanal am Gerät, dann digital", 0x11, false, () => rig.Tune(7075000, "DATA-USB", "FT8", digital: true), 7075000);
            Check(!sim.MemoryMode && Send(live, new FakeSink(), Signal("PSK31", "E", 1500)) is { WasKeyed: true, Error: null }, "nach dem Kanal nicht gesendet");
            Check(sim.Memories.All(m => stored[m.Key].SequenceEqual(m.Value)) && !sim.Written.ToArray().Any(w => w.StartsWith("09", StringComparison.Ordinal) || w.StartsWith("0B", StringComparison.Ordinal) || w.StartsWith("1A 00", StringComparison.Ordinal)), "Speicherkanal verändert");
            Check(sim.Written.ToArray().Where(w => w.StartsWith("0F", StringComparison.Ordinal)).All(w => w is "0F 00" or "0F 10"), "Ablage eingeschaltet");
        }
        finally { live.Stop(); RigProfiles.Current = keep; }
    }

    /// <summary>Frequenzanzeige: DUP−, DUP+ oder SPLIT mit Sendefrequenz über der Frequenz, innerhalb des Felds.</summary>
    private static void ShiftDisplay()
    {
        using var display = new RadioDisplay();
        string Shown(long hz, TxShift? shift, long preview = 0, bool sending = false)
        {
            display.SetStatus(new RadioStatus { Valid = true, Channel = "000", FrequencyHz = hz, Mode = '2', Shift = shift, Transmitting = sending }, "USB");
            display.PreviewHz = preview;
            using var image = new System.Drawing.Bitmap(display.Width, display.Height);
            display.DrawToBitmap(image, display.ClientRectangle);
            return display.ShiftText;
        }
        Check(Shown(7074000, new TxShift(TxShift.Kind.Minus, 6574000, true)) == "DUP− TX 6.574.00", "Anzeige DUP−: " + display.ShiftText);
        Check(Shown(438000000, new TxShift(TxShift.Kind.Plus, 445600000, true)) == "DUP+ TX 445.600.00", "Anzeige DUP+: " + display.ShiftText);
        Check(Shown(7074000, new TxShift(TxShift.Kind.Split, -1, true)) == "SPLIT", "Anzeige SPLIT ohne Sendefrequenz: " + display.ShiftText);
        Check(Shown(7074000, new TxShift(TxShift.Kind.Minus, 6574000, true), 7075000) == "DUP−", "Anzeige beim Abstimmen: " + display.ShiftText);
        Check(Shown(7074000, new TxShift(TxShift.Kind.None, 7074000, true)) == "" && Shown(7074000, null) == "", "Anzeige ohne Ablage: " + display.ShiftText);
        Check(Shown(145687500, new TxShift(TxShift.Kind.Minus, 145087500, true)) == "DUP− TX 145.087.50" && display.FrequencyText == "145.687.50", "Anzeige Relais, Empfang: " + display.FrequencyText);
        Check(Shown(145687500, new TxShift(TxShift.Kind.Minus, 145087500, true), 0, true) == "DUP−" && display.FrequencyText == "145.087.50", "Anzeige Relais, Senden: " + display.FrequencyText);

        // Suchlauf: Jede Ziffer bleibt an ihrer Stelle, das Mausrad trifft die Ziffer unter dem Zeiger, auch bei weniger Stellen
        long[] Steps(long hz) { Shown(hz, null); return Enumerable.Range(0, display.Width).Select(display.StepAt).ToArray(); }
        var wide = Steps(438888880);
        Check(wide.SequenceEqual(Steps(111111110)) && wide.Where(s => s > 0).Distinct().SequenceEqual(new long[] { 100000000, 10000000, 1000000, 100000, 10000, 1000, 100, 10 }), "Frequenzanzeige: Ziffern springen");
        Check(Steps(7111110).Select((s, x) => s > 0 && s != wide[x]).All(moved => !moved), "Frequenzanzeige: Kurzwelle mit weniger Stellen steht anders");
        using var font = new System.Drawing.Font("Bahnschrift SemiBold", 22f);
        var cells = new DigitCells(font);
        Check(cells.Width("111.111.11") == cells.Width("438.850.00") && cells.Left("145.600 MHz", 3) == 3 * cells.Cell, "Ziffern sind nicht gleich breit");
        Check(MeterBars.AlcNeutral('1') == false && MeterBars.AlcNeutral('4') == (RigProfiles.Current.Protocol == RigProtocol.IcomCiv), "ALC: Farbe in FM");
    }

    /// <summary>Reiter Digital: Warnung und Knopf zum Ausschalten, „Senden“ tastet nicht, der Knopf schaltet DUP aus.</summary>
    private static void ShiftWarning()
    {
        using var context = new UiContext();
        var keep = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 7074000, Shift = 0x11, OffsetHz = 500000 };
        LiveController? live = null;
        try
        {
            var rig = new RigControl(() => live);
            using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1400, 700), ShowInTaskbar = false };
            using var page = new DigitalPage(rig) { Visible = true };
            form.Controls.Add(page);
            form.Show();
            live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            bool Until(Func<bool> done) { var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < 8000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); } return done(); }
            var bar = page.TransmitBar;
            bar.SetSelection(new DecoderSelection("FT8"));
            bar.TestType("CQ W9XYZ JO31");
            Check(Until(() => bar.StatusText.Contains("DUP−")) && bar.StatusText.Contains("6,574"), "Warnung bei DUP− fehlt: " + bar.StatusText);
            bool pressed = false;
            bar.SendPressed += () => pressed = true;
            bar.TestSend(Device);
            System.Windows.Forms.Application.DoEvents();
            Check(!bar.Active && !pressed && bar.StatusText.StartsWith(L.F("Nicht gesendet: {0}", "DUP−"), StringComparison.Ordinal), "Senden trotz DUP−: " + bar.StatusText);
            Check(bar.SendNext("CQ W9XYZ JO31", 0) != true && !bar.Active, "Ablauf sendet trotz DUP−");
            IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control c) => c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x => new[] { x }.Concat(All(x)));
            var off = All(bar).OfType<ModernButton>().FirstOrDefault(b => b.Visible && b.Text == L.F("{0} ausschalten", "DUP−"));
            Check(off != null && sim.Shift == 0x11, "Knopf zum Ausschalten fehlt");
            off?.PerformClick();
            Check(Until(() => sim.Shift == 0 && bar.StatusText == L.F("{0} ist jetzt aus, gesendet wird auf der angezeigten Frequenz.", "DUP−")) && off is { Visible: false }, "DUP− nach dem Knopf: " + bar.StatusText);
            Check(!sim.Written.ToArray().Contains("1C 00 01"), "mit DUP− getastet");
            form.Close();
        }
        finally { live?.Stop(); RigProfiles.Current = keep; }
    }

    /// <summary>DATA MOD (IC-7110, IC-705): lesen, bei falschem Eingang nicht tasten, umstellen nur auf Netzwerk oder USB und nur über die Brücke.</summary>
    private static void ModInput()
    {
        foreach (var (rig, sim, menu, net, netName) in new[]
        {
            (RigProfiles.Ic7110, new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 21094600 }, 128, 5, "Wi-Fi"),
            (RigProfiles.Ic705, new SimulatedCivRadio(0xA4, 4) { FrequencyHz = 21094600 }, 119, 3, "WLAN")
        })
        {
            RadioStatus? shown = null;
            int watts = -1;
            var live = Live(new CivCatBridge(sim, rig), rig);
            live.StatusChanged += st => { shown = st; if (st.Transmitting) watts = Math.Max(watts, st.PoRaw); };
            Check(SpinWait.SpinUntil(() => shown?.DataMod is { Name: "USB", LevelPercent: 50 }, 5000), rig.Name + ": DATA MOD nicht gelesen");
            TxResult Send(bool network)
            {
                TxJob? job = null;
                job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, NetworkAudio = network, Prepare = _ => 1.0 };
                return live.TransmitAsync(job).GetAwaiter().GetResult();
            }
            Check(Send(true) is { WasKeyed: false, Error: not null }, rig.Name + ": trotz falschem DATA MOD getastet");
            Check(!TxGuard.AllowCiv(CivFrame.Build(rig.Address, 0xE0, 0x1A, 0x05, 0x01, Bcd.ToBcd(menu % 100, 1)[0], (byte)net)) && sim.Menus[menu][0] == 1, rig.Name + ": DATA MOD ohne Knopf geschrieben");
            live.Enqueue("ZQ2;", "Test");
            live.Enqueue(MenuSwitch.SetCommand("0001", "01"), "Test"); // nicht freigegeben
            live.Enqueue(DataMod.SetCommand(rig, true), "Test");
            Check(SpinWait.SpinUntil(() => shown?.DataMod is { Network: true }, 5000) && shown!.DataMod.Name == netName && sim.Menus[menu][0] == net, rig.Name + ": DATA MOD nicht umgestellt");
            Check(sim.Written.ToArray().Count(w => w.StartsWith("1A 05", StringComparison.Ordinal)) == 1, rig.Name + ": andere Menüs geschrieben");
            Check(live.MenuChanges.Entries is [{ Before: "01" } change] && change.Now == "0" + net, rig.Name + ": Wert vor DATA MOD nicht gemerkt");
            sim.PoMeter = 0;
            Check(Send(true) is { WasKeyed: true } && watts == 0, rig.Name + ": 0 W nicht gemeldet");
            sim.PoMeter = 3;
            Check(Send(true).WasKeyed && watts is > 0 and < 20, rig.Name + ": kleine Leistung nicht gemeldet: " + watts);
            live.Stop();
        }
        Check(DataMod.SetCommand(RigProfiles.Ic7300, false) == null && DataMod.SetCommand(RigProfiles.Ft991a, true) == null, "DATA MOD bei Geräten ohne belegte Nummer");
    }

    /// <summary>Knopf TX: nichts umstellen, Mic Gain beim Senden einstellbar, Bandgrenzen, Zeitgrenze, Ende am Gerät, reiner Empfänger.</summary>
    private static void Voice()
    {
        TxPlan Plan(char mode, long hz, char state = '0') => TxPlan.For(new RadioStatus { Valid = true, Mode = mode, FrequencyHz = hz, State = state }, TxJob.Voice());
        Check(Plan('1', 7100000) is { Error: null, Mode: '1', DialHz: 7100000 } && Plan('4', 145600000, '1').Error == null && Plan('2', 14347000).Error == null && Plan('1', 3503000).Error == null, "TX: im Band erlaubt");
        Check(Plan('1', 7002000).Error != null && Plan('2', 14348000).Error != null && Plan('4', 145995000).Error != null && Plan('5', 6070000).Error != null && Plan('0', 14200000).Error != null, "TX: Bandgrenzen");

        void Rig(string name, ICatTransport transport, RigProfile rig, Func<bool> keyed, Func<bool> micSet, Func<bool> unchanged)
        {
            var live = Live(transport, rig);
            var micg = rig.LiveFuncs.First(f => f.Key == "MICG");
            using var on = new ManualResetEventSlim();
            var job = TxJob.Voice();
            job.Keyed = on.Set;
            var task = live.TransmitAsync(job);
            Check(on.Wait(5000) && keyed() && live.Transmitting, name + ": TX tastet nicht");
            Check(live.TransmitAsync(TxJob.Voice()).GetAwaiter().GetResult().Error != null, name + ": zweites TX gleichzeitig");
            live.Set(micg, "40");
            live.Set(rig.LiveFuncs.First(f => f.Key == "WIDTH"), "3"); // beim Senden nicht einstellbar
            Check(SpinWait.SpinUntil(micSet, 3000) && keyed(), name + ": Mic Gain beim Senden");
            Thread.Sleep(600);
            Check(keyed() && !task.IsCompleted, name + ": TX endet von selbst");
            job.Release();
            Check(task.Wait(3000) && task.Result is { WasKeyed: true, Error: null, TimedOut: false, MayStillTransmit: false } && !keyed(), name + ": TX aus");
            Check(unchanged(), name + ": Betriebsart oder Frequenz verstellt");
            live.Stop();
        }
        var yaesu = new SimulatedRadio { SimVfo = true, SimMode = '1', SimFrequencyHz = 7100000 };
        Rig("TX FT-991A", yaesu, RigProfiles.Ft991a, () => yaesu.Transmitting, () => Wrote(yaesu, "MG040;"), () => !yaesu.WrittenCommands.Any(c => c.StartsWith("MD", StringComparison.Ordinal) || c.StartsWith("FA", StringComparison.Ordinal) || c.StartsWith("SH", StringComparison.Ordinal)));
        var icom = new SimulatedCivRadio(0x94, 2) { Mode = CivMode.Lsb, Data = false, FrequencyHz = 7100000 };
        Rig("TX IC-7300", new CivCatBridge(icom, RigProfiles.Ic7300), RigProfiles.Ic7300, () => icom.Transmitting, () => icom.Written.ToArray().Contains("14 0B 00 40"), () => icom.Mode == CivMode.Lsb && !icom.Data && icom.FrequencyHz == 7100000);
        var kenwood = new SimulatedKenwoodRadio { FrequencyHz = 7100000, Mode = '1', Data = false };
        Rig("TX TS-590S", new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), RigProfiles.Ts590s, () => kenwood.Transmitting, () => kenwood.Written.ToArray().Contains("MG040"), () => kenwood.Mode == '1' && !kenwood.Data && kenwood.FrequencyHz == 7100000);
        Check(kenwood.Written.Contains("TX0") && !kenwood.Written.Contains("TX1") && kenwood.Written.Contains("RX"), "TX TS-590S: Mikrofon (TX0), zurück mit RX");

        var sim = new SimulatedRadio { SimVfo = true, SimMode = '1', SimFrequencyHz = 7100000 };
        var radio = Live(sim, RigProfiles.Ft991a);
        var limited = TxJob.Voice();
        limited.Prepare = _ => 1.0;
        Check(radio.TransmitAsync(limited).GetAwaiter().GetResult() is { WasKeyed: true, TimedOut: true, MayStillTransmit: false } && !sim.Transmitting, "TX: Zeitgrenze");
        var tooLong = TxJob.Voice();
        tooLong.Prepare = _ => TxJob.VoiceLimitSeconds + 1;
        Check(radio.TransmitAsync(tooLong).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "TX: länger als erlaubt");
        var ended = TxJob.Voice();
        ended.Keyed = () => sim.Transmitting = false; // Sendezeitbegrenzung am Gerät
        Check(radio.TransmitAsync(ended).Wait(5000), "TX: am Gerät beendet, Programm zeigt weiter Senden");
        sim.SimFrequencyHz = 6070000;
        Check(radio.TransmitAsync(TxJob.Voice()).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "TX außerhalb der Bänder");
        radio.Stop();

        var receiver = Live(RigProfiles.IcR8500.CreateSimulation(), RigProfiles.IcR8500);
        Check(receiver.TransmitAsync(TxJob.Voice()).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "TX am reinen Empfänger");
        receiver.Stop();
    }

    private static bool Wrote(SimulatedRadio radio, string command)
    {
        try { return radio.WrittenCommands.ToArray().Contains(command); }
        catch (ArgumentException) { return false; } // Liste wird gerade erweitert
    }

    /// <summary>Leiste oben: RF Power und Mic Gain stehen am rechten Rand, auch wenn die Empfängerseite umbricht. TX und VOX gehören zu den Tasten im Kopf.</summary>
    private static void BarLayout()
    {
        foreach (int width in new[] { 900, 1366, 1895 })
        {
            using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(width, 300) };
            using var bar = new ReceiverBar();
            form.Controls.Add(bar);
            form.CreateControl();
            bar.Demo();
            bar.ApplyTheme(System.Drawing.Color.Black);
            bar.SetMode('2', false); // SSB: auch der Sprachprozessor steht da
            form.PerformLayout();
            var strips = bar.Controls.OfType<LiveFuncStrip>().ToArray();
            LiveFuncStrip rx = strips[0], tx = strips[1];
            Check(rx.ControlsOf("AGC").Single() is ModernButton { Text: "AGC AUTO", Kind: ButtonKind.Normal }, "Leiste: AGC mit Wert, nicht blau");
            Check(tx.Controls.OfType<ModernButton>().Single() is SplitButton && bar.ShowsProcessor && tx.Controls.OfType<MiniSlider>().Count() == 2, "Leiste: RF PWR, Mic Gain");
            Check(tx.Width is > 150 and < 600 && tx.Right == bar.ClientSize.Width - bar.Padding.Right && rx.Right <= tx.Left, $"Leiste {width}: rechts {tx.Left}–{tx.Right}, links bis {rx.Right}");
            Check(tx.Controls.Cast<System.Windows.Forms.Control>().Where(c => c is not System.Windows.Forms.Label { Text: var s } || s != L.T("Empfänger")).All(c => c.Right <= tx.Width && c.Bottom <= bar.Height)
                && rx.Controls.OfType<ModernButton>().All(c => c.Bottom <= rx.Height), $"Leiste {width}: etwas abgeschnitten");
        }
    }

    /// <summary>Reiterzeile: bei der Mindestbreite passen alle Reiter samt Zählern in jeder Sprache in eine Zeile, mit größerer Schrift als sonst.</summary>
    private static void TabRow()
    {
        string keep = L.Code;
        try
        {
            foreach (var lang in L.Codes)
            {
                L.Set(lang);
                string[] tabs = [L.T("Live-Betrieb"), "DX-Cluster", "Digital", L.T("Logbuch"), L.T("KW-Hörplan"), L.T("Baken"), L.T("Speicherkanäle  ") + "505", L.T("Menü-Einstellungen  ") + "430"];
                var fit = MainForm.TabFit(tabs, 900 - 16 - 36); // Fensterrand, Innenabstand
                string[] all = [.. tabs, L.T("Satelliten"), L.T("Conteste")];
                var wideFit = MainForm.TabFit(all, 1400);
                using var tabFont = new System.Drawing.Font("Segoe UI", wideFit.Size);
                int[] widths = [.. all.Select(s => System.Windows.Forms.TextRenderer.MeasureText(s, tabFont).Width + wideFit.Padding)];
                int used = widths.Sum(w => w + 4);
                Check(used <= 1400 && MainForm.TabPush(widths, used + 200) == 200 && MainForm.TabPush(widths, used + 23) == 0 && MainForm.TabPush(widths, used - 5) == 0, $"Reiterzeile {lang}: Lücke vor Speicherkanäle");
                // Taste „Live“: vier Zustände, jeder passt hinein, die Breite bleibt gleich
                using var keyFont = new System.Drawing.Font("Segoe UI Semibold", 9f);
                int keyWidth = MainForm.LiveKeyWidth(keyFont);
                var keys = new[] { MainForm.LiveKey(false, null, false), MainForm.LiveKey(true, true, false), MainForm.LiveKey(true, false, false), MainForm.LiveKey(true, true, true) };
                Check(keys.Select(k => k.Kind).SequenceEqual([ButtonKind.Start, ButtonKind.Running, ButtonKind.Silent, ButtonKind.Normal]) && keys.Select(k => k.Text).Distinct().Count() == 4
                    && MainForm.LiveKey(false, false, true).Kind == ButtonKind.Start && MainForm.LiveKey(true, null, false).Kind == ButtonKind.Normal && MainForm.LiveKey(true, false, true).Kind == ButtonKind.Silent, $"Taste Live {lang}: Zustände");
                Check(keys.All(k => System.Windows.Forms.TextRenderer.MeasureText(k.Text, keyFont).Width <= keyWidth) && keyWidth <= 112, $"Taste Live {lang}: {keyWidth} Bildpunkte breit");
                Check(fit.Size > 10, $"Reiterzeile {lang}: Schrift nur {fit.Size} Punkt");
            }
        }
        finally { L.Set(keep); }
    }

    /// <summary>P.AMP 2 wird auf VHF und UHF nicht angeboten, ein gemeldeter Wert aber gezeigt; die Auswahl geht beim Bandwechsel mit.</summary>
    private static void PreampByBand()
    {
        var keep = RigProfiles.Current;
        try
        {
            foreach (var (id, hz, steps, att) in new[] { ("IC-7110", 14074000L, 3, 2), ("IC-7110", 70200000L, 3, 2), ("IC-7110", 145600000L, 2, 2), ("IC-7110", 433500000L, 2, 2),
                ("IC-705", 50313000L, 3, 2), ("IC-705", 145600000L, 2, 1), ("IC-7300", 50313000L, 3, 2), ("IC-910H", 145600000L, 2, 2), ("FT-991A", 145600000L, 3, 2) })
            {
                RigProfiles.Current = RigProfiles.All.First(r => r.Id == id);
                LiveFunc amp = LiveFuncs.All.First(f => f.Key == "AMP"), a = LiveFuncs.All.First(f => f.Key == "ATT");
                Check(amp.OptionsAt(hz).Length == steps && a.OptionsAt(hz).Length == att && amp.OptionsAt(0).Length == amp.Options.Length, $"{id}, {hz} Hz: P.AMP {amp.OptionsAt(hz).Length}, ATT {a.OptionsAt(hz).Length} Stufen");
            }
            RigProfiles.Current = RigProfiles.All.First(r => r.Id == "IC-705");
            using var strip = new LiveFuncStrip("ATT", "AMP");
            LiveFuncStrip.SetConnected(true);
            ModernButton att2 = (ModernButton)strip.ControlsOf("ATT").Single(), key = (ModernButton)strip.ControlsOf("AMP").Single();
            LiveFuncStrip.Publish("ATT", "0"); LiveFuncStrip.Publish("AMP", "1");
            strip.SetFrequency(14074000);
            Check(key.Text == "P.AMP1" && att2.Enabled, "Leiste KW: " + key.Text);
            strip.SetFrequency(145600000);
            Check(key.Text == "P.AMP" && key.Kind == ButtonKind.Primary && key.Enabled && !att2.Enabled, "Leiste 2 m: " + key.Text);
            LiveFuncStrip.Publish("AMP", "2");
            Check(key.Text == "P.AMP2" && key.Enabled, "Leiste 2 m: vom Gerät gemeldete Stufe 2 nicht gezeigt");
            strip.SetFrequency(14074000);
            Check(key.Text == "P.AMP2" && att2.Enabled, "Leiste zurück auf KW: " + key.Text);
            LiveFuncStrip.SetConnected(false);
        }
        finally { RigProfiles.Current = keep; }
    }

    /// <summary>Tasten neben der Frequenz: je Gerät vollständig, ohne Lücke und ohne Überlappung; RF PWR endet bei der Höchstleistung des Bands.</summary>
    private static void HeadButtons()
    {
        var keep = RigProfiles.Current;
        bool keepAudio = IcomNetAudio.Selected;
        try
        {
            foreach (var rig in RigProfiles.All)
                foreach (bool pcAudio in rig is IcomProfile { CanTransmit: true } ? new[] { false, true } : new[] { false })
                {
                    RigProfiles.Current = rig;
                    IcomNetAudio.Selected = pcAudio;
                    using var bar = new ReceiverBar();
                    bar.RefreshPcAudio();
                    // Visible ist ohne gezeigtes Fenster immer false, daher nach Text (Symbolschrift: E7F8 = Ton am PC)
                    var shown = bar.HeadButtons.Controls.OfType<ModernButton>().Where(b => pcAudio || b.Text[0] != '\uE7F8').ToArray();
                    string name = $"Tasten im Kopf {rig.Name}, Ton am PC {pcAudio}";
                    Check(shown.Length == 1 + (pcAudio ? 1 : 0) + (rig.CanTransmit ? 2 : 0) && shown.Any(b => b.Text == "TX") == rig.CanTransmit && shown.Any(b => b.Text == "VOX") == rig.CanTransmit, name + ": Anzahl");
                    Check(shown.All(b => bar.HeadButtons.ClientRectangle.Contains(b.Bounds)) && shown.Max(b => b.Right) == bar.HeadButtons.Width
                        && shown.Where(b => b.Top == 0).Max(b => b.Right) == bar.HeadButtons.Width, name + ": Lücke oder abgeschnitten");
                    Check(!shown.Any(a => shown.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))), name + ": überlappen");
                    if (!rig.CanTransmit) continue;
                    var power = bar.Controls.OfType<LiveFuncStrip>().SelectMany(s => s.ControlsOf("PWR")).OfType<MiniSlider>().Single();
                    foreach (long hz in new[] { 7050000L, 145500000L, 14200000L })
                    {
                        bar.SetFrequency(hz);
                        Check(power.Max == (int)rig.MaxPowerWattsAt(hz), $"RF PWR {rig.Name} {hz}: bis {power.Max} W");
                    }
                    // − und +: jeder Schritt ist genau 1 W, an den Grenzen ist Schluss; ohne Wert vom Gerät passiert nichts
                    power.Enabled = true;
                    var seen = new List<int>();
                    power.Changing += seen.Add;
                    power.Value = 7;
                    Check(!power.Known, $"RF PWR {rig.Name}: Wert gilt ohne Gerät als bekannt");
                    power.StepKey(1);
                    power.Known = true;
                    power.StepKey(1); power.StepKey(1); power.StepKey(-1);
                    power.Value = power.Max - 1; power.StepKey(1); power.StepKey(1);
                    power.Value = power.Min + 1; power.StepKey(-1); power.StepKey(-1);
                    Check(seen.SequenceEqual(new[] { 8, 9, 8, power.Max, power.Min }), $"RF PWR {rig.Name}: Schritte {string.Join(" ", seen)}");
                    Check(power.KeyAt(2) == -1 && power.KeyAt(power.Width / 2) == 0 && power.KeyAt(power.Width - 3) == 1, $"RF PWR {rig.Name}: Tasten − und +");
                }
        }
        finally { RigProfiles.Current = keep; IcomNetAudio.Selected = keepAudio; }
    }

    /// <summary>Tasten − und + an den Reglern: Jeder Klick ändert die Anzeige um einen Schritt, bei Prozent um genau 1 %, bis zu beiden Enden.</summary>
    private static void SliderSteps()
    {
        var keep = RigProfiles.Current;
        char keepMode = FilterWidth.Mode;
        bool? keepNarrow = FilterWidth.Narrow;
        try
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                foreach (var f in rig.LiveFuncs.Where(x => x.Kind == LiveKind.Level && x.Key != "WIDTH"))
                    foreach (int direction in new[] { 1, -1 })
                    {
                        int v = direction > 0 ? f.Min : f.Max, end = direction > 0 ? f.Max : f.Min, count = 0;
                        string Shown(int x) => f.Display(x.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        while (v != end && count++ < 300)
                        {
                            int next = f.Next(v, direction);
                            Check(Math.Sign(next - v) == direction && next >= f.Min && next <= f.Max && Shown(next) != Shown(v), $"{rig.Name} {f.Key}: {Shown(v)} → {Shown(next)}");
                            if (Shown(v).EndsWith(" %"))
                                Check(int.Parse(Shown(next)[..^2]) == int.Parse(Shown(v)[..^2]) + direction, $"{rig.Name} {f.Key}: mehr als 1 % von {Shown(v)} auf {Shown(next)}");
                            if (next == v) break;
                            v = next;
                        }
                        Check(v == end && f.Next(v, direction) == v, $"{rig.Name} {f.Key}: Ende nicht erreicht ({v})");
                    }
                // Bandbreite: nur Stufen, die das Gerät in der Betriebsart kennt, jede genau einmal
                FilterWidth.Narrow = false;
                foreach (char mode in "123")
                {
                    FilterWidth.Mode = mode;
                    var steps = FilterWidth.Steps(mode, false);
                    if (steps.Length == 0) { Check(FilterWidth.Next(3, 1) == 3, $"{rig.Name}: feste Bandbreite verstellt"); continue; }
                    var up = new List<int> { steps[0] };
                    while (up.Count < 100 && FilterWidth.Next(up[^1], 1) is var n && n != up[^1]) up.Add(n);
                    Check(up.SequenceEqual(steps) && FilterWidth.Next(steps[0], -1) == steps[0] && FilterWidth.Next(steps[1], -1) == steps[0], $"{rig.Name}: Bandbreite Betriebsart {mode}");
                }
            }
        }
        finally { RigProfiles.Current = keep; FilterWidth.Mode = keepMode; FilterWidth.Narrow = keepNarrow; }
    }

    /// <summary>Leiste oben: ab 1480 Punkten alles in einer Zeile; sonst bricht sie nur zwischen Gruppen um (Knopf NB nie ohne seinen Regler).</summary>
    private static void BarRows()
    {
        var keep = RigProfiles.Current;
        bool keepAudio = IcomNetAudio.Selected;
        try
        {
            foreach (var rig in RigProfiles.All)
                foreach (bool pcAudio in rig is IcomProfile { CanTransmit: true } ? new[] { false, true } : new[] { false })
                {
                    RigProfiles.Current = rig;
                    IcomNetAudio.Selected = pcAudio;
                    foreach (int width in new[] { 900, 1024, 1180, 1366, 1480, 1900 })
                    {
                        using var form = new System.Windows.Forms.Form { Font = new System.Drawing.Font("Segoe UI", 9.5f), ClientSize = new System.Drawing.Size(width, 300) }; // Schrift wie im Hauptfenster
                        using var bar = new ReceiverBar();
                        form.Controls.Add(bar);
                        form.CreateControl();
                        bar.RefreshPcAudio();
                        bar.SetMode('2', false); // SSB: mit Sprachprozessor, die breiteste Leiste
                        form.PerformLayout();
                        // gleiche Zeile: höchstens 20 Punkte versetzt (Beschriftung und Knopf haben verschiedene Abstände nach oben)
                        var groups = bar.Groups();
                        var split = groups.Where(g => g.Max(c => c.Top) - g.Min(c => c.Top) > 20).Select(g => string.Join("/", g.Select(c => c.Text))).ToArray();
                        Check(split.Length == 0, $"Leiste {rig.Name} {width}: getrennt {string.Join(", ", split)}");
                        if (width >= 1480) Check(bar.Height < 50, $"Leiste {rig.Name} {width}, Ton am PC {pcAudio}: nicht in einer Zeile");
                    }
                }
        }
        finally { RigProfiles.Current = keep; IcomNetAudio.Selected = keepAudio; }
    }

    /// <summary>Jede Funktion steht je Gerät genau einmal da: in der Leiste oben, in den Karten des Live-Reiters oder im Filter-Block.</summary>
    private static void NothingTwice()
    {
        var keep = RigProfiles.Current;
        try
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                using var bar = new ReceiverBar();
                using var page = new LivePage();
                using var filter = new FilterPanel();
                page.SetFilter(filter);
                var cards = page.CardKeys.ToArray();
                var strips = bar.Controls.OfType<LiveFuncStrip>().ToArray();
                foreach (var f in rig.LiveFuncs)
                {
                    bool above = strips.Any(s => s.ControlsOf(f.Key).Any()) || f.Key == "MOX" && rig.CanTransmit;
                    int below = cards.Count(k => k == f.Key) + (f.Key == "SHIFT" || f.Key == "WIDTH" && !above ? 1 : 0);
                    Check(above == ReceiverBar.Shows(f.Key), $"{rig.Name}: {f.Key} in der Leiste: {above}");
                    if (!f.Hidden) Check((above ? 1 : 0) + below == 1, $"{rig.Name}: {f.Key} oben {above}, unten {below}");
                }
                Check(ReceiverBar.Shows("AGC") && !cards.Contains("AGC"), rig.Name + ": AGC gehört in die Leiste oben");
            }
        }
        finally { RigProfiles.Current = keep; }
    }

    private static void CallsignRemoved()
    {
        var sim = new SimulatedRadio { SimVfo = true, SimMode = 'C' };
        var live = Live(sim, RigProfiles.Ft991a);
        using var keyed = new ManualResetEventSlim();
        var job = live.TransmitAsync(new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 60, Keyed = keyed.Set });
        Check(keyed.Wait(5000), "Rufzeichen löschen: vorher auf Senden");
        TxGuard.SetCallsign("");
        Check(job.Wait(3000) && !sim.Transmitting, "Rufzeichen gelöscht: Gerät sendet weiter");
        live.Stop();
    }

    /// <summary>FT-991A mit gestörter Verbindung: die ersten TX0 gehen verloren bzw. lösen Fehler aus; oder das Gerät tastet nicht.</summary>
    private sealed class FaultyTransport(SimulatedRadio radio) : ICatTransport
    {
        public int LoseRelease, FailRelease;
        public bool RefuseKey, NeverRelease;
        public volatile bool FailMeters;
        public void Send(string command)
        {
            if (command == "TX1;" && RefuseKey) return;
            if (command == "TX0;" && NeverRelease) return;
            if (command == "TX0;" && FailRelease > 0) { FailRelease--; throw new IOException("Störung"); }
            if (command == "TX0;" && LoseRelease > 0) { LoseRelease--; return; }
            if (command == "RM5;" && FailMeters && radio.Transmitting) throw new IOException("Störung");
            radio.Send(command);
        }
        public string? ReadAnswer(int timeoutMs) => radio.ReadAnswer(timeoutMs);
        public void DiscardInput() => radio.DiscardInput();
        public bool IsSimulation => true;
        public void Dispose() { }
    }

    private static void ReleaseRetries()
    {
        TxResult Try(string what, Action<FaultyTransport> setup, out bool stillOn, out bool warned)
        {
            var sim = new SimulatedRadio { SimVfo = true, SimMode = 'C' };
            var faulty = new FaultyTransport(sim);
            var messages = new List<string>();
            var live = Live(faulty, RigProfiles.Ft991a, m => { lock (messages) messages.Add(m); });
            setup(faulty);
            var job = live.TransmitAsync(new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 0.4 });
            Check(job.Wait(8000), what + ": endet nicht");
            stillOn = sim.Transmitting;
            lock (messages) warned = messages.Any(m => m.StartsWith('⚠'));
            live.Stop();
            return job.Result;
        }
        Check(Try("verlorene Befehle", f => f.LoseRelease = 3, out var on, out var warned) is { MayStillTransmit: false } && !on && !warned, "TX0 verloren: nicht wiederholt");
        Check(Try("Schreibfehler", f => f.FailRelease = 3, out on, out _) is { MayStillTransmit: false } && !on, "TX0 mit Fehler: nicht wiederholt");
        Check(Try("Messfehler", f => f.FailMeters = true, out on, out _) is { WasKeyed: true, Error: not null } && !on, "Fehler beim Senden: Gerät sendet weiter");
        Check(Try("Gerät tastet nicht", f => f.RefuseKey = true, out on, out _) is { Error: not null } && !on, "nicht getastet: kein Fehler gemeldet");
        Check(Try("Gerät bleibt auf Senden", f => f.NeverRelease = true, out on, out warned) is { MayStillTransmit: true } && on && warned, "hängendes Senden: keine Warnung");
    }

    /// <summary>Pegel mitten in der Sendung: wirkt mit dem nächsten Block, gleitet ohne Sprung; beim Einmessen bleibt der Prüfton.</summary>
    private static void LevelWhileSending()
    {
        const int rate = 48000;
        var tone = Enumerable.Range(0, rate).Select(i => (float)Math.Sin(2 * Math.PI * 1500 * i / rate)).ToArray();
        var audio = new TxStream(TxSignal.SoftEdges(tone, rate), rate, 0.2);
        var all = new List<short>();
        var block = new short[960];
        for (int n; (n = audio.Read(block)) > 0;)
        {
            all.AddRange(block.Take(n));
            if (all.Count == 960 * 20) audio.Level = 0.6;
            if (all.Count == 960 * 35) audio.Level = 0.1;
        }
        double Peak(int from, int count) => all.Skip(from).Take(count).Max(v => Math.Abs((int)v)) / 32767.0;
        Check(all.Count == rate && Math.Abs(Peak(5000, 9000) - 0.2) < 0.002 && Math.Abs(Peak(960 * 26, 5000) - 0.6) < 0.005 && Math.Abs(Peak(960 * 41, 5000) - 0.1) < 0.002, "Pegel mitten im Ton");
        // Steilster Schritt eines 1500-Hz-Tons mit 60 %: 0,6 · 2π · 1500 / 48000 = 0,118; ein Knackser läge darüber
        double steepest = all.Zip(all.Skip(1), (a, b) => Math.Abs(b - a)).Max() / 32767.0;
        Check(steepest < 0.125, $"Pegeländerung knackt: {steepest:0.000}");
        Check(audio.Sent(960 * 21, 960).SequenceEqual(all.Skip(960 * 20).Take(960).ToArray()) && audio.Sent(-5, 10).All(v => v == 0), "Spektrum zeigt nicht den gesendeten Pegel");

        foreach (bool sweep in new[] { false, true })
        {
            var sim = new SimulatedRadio { SimVfo = true };
            var live = Live(sim, RigProfiles.Ft991a);
            var sink = new FakeSink { Blockwise = true };
            var tx = new DigitalTransmitter(live.TransmitAsync, _ => sink);
            double first = 0, second = 0;
            sink.OnPlay = _ =>
            {
                var part = new short[9600];
                sink.Audio!.Read(part); first = part.Max(v => (int)v) / 32767.0;
                tx.SetLevel(0.5);
                sink.Audio.Read(part); sink.Audio.Read(part); second = part.Max(v => (int)v) / 32767.0;
            };
            var sent = tx.SendAsync(sweep ? TxSignal.LevelSweep(1500) : TxSignal.LevelTone(1500), Device, sweep ? 1 : 0.1, sweep: sweep).GetAwaiter().GetResult();
            Check(sent.Error == null && (sweep ? second < 0.1 : Math.Abs(first - 0.1) < 0.002 && Math.Abs(second - 0.5) < 0.005), $"Pegel beim Senden (Einmessen {sweep}): {first:0.000}, {second:0.000}, {sent.Error}");
            tx.SetLevel(0.9); // ohne Sendung wirkungslos
            live.Stop();
        }
    }

    /// <summary>RF PWR und MIC GAIN beim digitalen Senden: kommen an, werden zurückgelesen; Ablehnung steht im Protokoll; beim Einmessen gesperrt.</summary>
    private static void PowerWhileSending()
    {
        void Rig(string name, ICatTransport transport, RigProfile rig, Func<bool> keyed, Action<bool>? refuse)
        {
            var said = new List<string>();
            var values = new List<(string Key, string Value)>();
            var live = Live(transport, rig, x => { lock (said) said.Add(x); });
            live.ValueChanged += (key, value) => { lock (values) values.Add((key, value)); };
            string? Last(string key) { lock (values) return values.LastOrDefault(v => v.Key == key).Value; }
            bool Said(string part) { lock (said) return said.Any(x => x.Contains(part)); }
            var pwr = rig.LiveFuncs.First(f => f.Key == "PWR");
            var micg = rig.LiveFuncs.First(f => f.Key == "MICG");
            Check(SpinWait.SpinUntil(() => Last("PWR") != null && Last("MICG") != null, 15000), name + ": Leistung nicht gelesen");
            RadioStatus? shown = null;
            live.StatusChanged += st => { if (st.Transmitting) shown = st; };
            (TxJob Job, Task<TxResult> Task) Key(bool fixedPower)
            {
                using var on = new ManualResetEventSlim();
                var job = new TxJob { Name = "Test", LowHz = 1500, HighHz = 1510, FixedPower = fixedPower, Prepare = _ => 20.0 };
                job.Keyed = on.Set;
                var task = live.TransmitAsync(job);
                Check(on.Wait(5000), name + ": tastet nicht");
                return (job, task);
            }
            string wanted = pwr.Max >= 100 ? "20" : (pwr.Max / 2).ToString();
            var (job, task) = Key(false);
            live.SetLive(pwr, "10");
            live.Set(pwr, wanted);
            live.Set(micg, "40");
            Check(SpinWait.SpinUntil(() => shown?.PowerW is { } w && Math.Abs(w - int.Parse(wanted)) <= 1, 4000) && keyed(), $"{name}: RF PWR beim Senden: {shown?.PowerW} W statt {wanted}");
            Check(SpinWait.SpinUntil(() => int.TryParse(Last("MICG"), out int m) && Math.Abs(m - 40) <= 1, 4000) && !task.IsCompleted && !Said("nicht übernommen"), name + ": MIC GAIN beim Senden: " + Last("MICG"));
            var width = rig.LiveFuncs.First(f => f.Key == "WIDTH");
            live.Set(width, width.Min.ToString());
            Check(Said(L.F("{0} lässt sich beim Senden nicht verstellen.", width.Label)), name + ": Sperre beim Senden ohne Meldung");
            if (refuse != null)
            {
                refuse(true);
                live.Set(pwr, "10");
                string expected = L.F("{0}: Das Gerät hat den Wert beim Senden nicht übernommen, eingestellt ist {1}.", pwr.Label, "|").Split('|')[0];
                bool Kept() => Math.Abs(int.Parse(Last("PWR") ?? "0") - int.Parse(wanted)) <= 1; // der zurückgelesene Wert kommt gleich nach der Meldung
                Check(SpinWait.SpinUntil(() => Said(expected) && Kept(), 4000), $"{name}: abgelehnte Leistung nicht gemeldet: {Last("PWR")}, Meldung {Said(expected)}");
                refuse(false);
            }
            job.Release();
            Check(task.Wait(5000) && task.Result is { Error: null, MayStillTransmit: false } && !keyed(), name + ": Ende nach dem Verstellen: " + task.Result.Error);

            (job, task) = Key(true);
            live.SetLive(pwr, "5");
            live.Set(pwr, "5");
            Thread.Sleep(700);
            Check(Said(L.F("{0} bleibt während des Einmessens gleich.", pwr.Label)) && shown?.PowerW is { } still && Math.Abs(still - int.Parse(wanted)) <= 1 && Math.Abs(int.Parse(Last("PWR") ?? "0") - int.Parse(wanted)) <= 1, $"{name}: Leistung beim Einmessen verstellt: {Last("PWR")}, {shown?.PowerW}");
            job.Release();
            Check(task.Wait(5000), name + ": Einmessen endet nicht");
            live.Stop();
        }
        var yaesu = new SimulatedRadio { SimVfo = true };
        var icom = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14074000 };
        var kenwood = new SimulatedKenwoodRadio { FrequencyHz = 14074000, Mode = '2', Data = true };
        Task.WaitAll(
            Task.Run(() => Rig("FT-991A", yaesu, RigProfiles.Ft991a, () => yaesu.Transmitting, null)),
            Task.Run(() => Rig("IC-7110", new CivCatBridge(icom, RigProfiles.Ic7110), RigProfiles.Ic7110, () => icom.Transmitting, on => icom.RefuseWhileSending = on ? "14 0A" : null)),
            Task.Run(() => Rig("TS-590S", new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), RigProfiles.Ts590s, () => kenwood.Transmitting, null)));
    }

    /// <summary>Regler „Pegel“ im Reiter Digital: beim Senden bedienbar, beim Einmessen nicht.</summary>
    private static void LevelSlider()
    {
        using var context = new UiContext();
        var sim = new SimulatedRadio { SimVfo = true };
        LiveController? live = null;
        var rig = new RigControl(() => live);
        using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1400, 700), ShowInTaskbar = false };
        using var page = new DigitalPage(rig) { Visible = true };
        form.Controls.Add(page);
        form.Show();
        live = Live(sim, RigProfiles.Ft991a);
        bool Until(Func<bool> done) { var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < 8000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); } return done(); }
        var bar = page.TransmitBar;
        bar.SetSelection(new DecoderSelection("PSK31"));
        IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control c) => c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x => new[] { x }.Concat(All(x)));
        var slider = All(bar).OfType<MiniSlider>().First();
        var sink = new FakeSink { Blockwise = true, OnPlay = cancel => cancel.WaitHandle.WaitOne(15000) };
        bar.OpenSink = _ => sink;
        bar.TestDevices = [Device];
        bar.TestOutput(Device);
        int before = slider.Value;
        bar.Transmit(TxSignal.LevelTone(1500));
        Check(Until(() => sink.Audio != null) && slider.Enabled && Math.Abs(sink.Audio!.Level - before / 100.0) < 0.001, "Pegel beim Senden gesperrt");
        slider.StepKey(1);
        Check(slider.Value == before + 1 && Math.Abs(sink.Audio!.Level - slider.Value / 100.0) < 0.001, $"Pegel wirkt nicht beim Senden: {sink.Audio?.Level}");
        slider.StepKey(-1);
        bar.StopTransmission();
        Check(Until(() => !bar.Active), "Senden endet nicht");
        sink.Audio = null;
        // Active endet im Hintergrund etwas früher, als das Fenster die Knöpfe freigibt; ein Klick davor bliebe ohne Wirkung
        var measure = All(bar).OfType<ModernButton>().First(b => b.Text == L.T("Einmessen"));
        Check(Until(() => measure.Enabled), "Einmessen nach dem Senden gesperrt");
        measure.PerformClick();
        Check(Until(() => sink.Audio != null), "Einmessen sendet nicht: " + bar.StatusText);
        Check(!slider.Enabled, "Pegel beim Einmessen bedienbar");
        bar.StopTransmission();
        Check(Until(() => !bar.Active) && Until(() => slider.Enabled) && slider.Value == before, "Pegel nach dem Einmessen");
        live.Stop();
        form.Close();
    }

    /// <summary>Pegel je Band: gilt nur für gleiches Gerät, Band, Leistung und gleichen Tonweg; von Hand Verstelltes bleibt.</summary>
    private static void LevelPerBand()
    {
        var key = new LevelKey("IC-7110", "20 m", 8, "Wi-Fi 50 / Icom WLAN Audio");
        var store = new LevelMemory();
        store.Set(key, 0, new StoredLevel(30, true));
        store.Set(key, 1, new StoredLevel(24, true));
        store.Set(key with { Band = "40 m" }, 0, new StoredLevel(18, false));
        store.Set(key, 0, new StoredLevel(31, true));
        var lines = store.Lines().ToList();
        var read = LevelMemory.Parse(lines.Concat(["", "Unsinn", "IC-7110\t20 m\tx\ty\t0\t30\tM", "IC-7110\t20 m\t8\ty\t2\t30\tM", "IC-7110\t20 m\t8\ty\t0\t0\tM", "IC-7110\t20 m\t8\ty\t0\t101\tM", "IC-7110\t20 m\t8\ty\t0\t30\t?", "\t20 m\t8\ty\t0\t30\tM"]));
        Check(read.Count == 3 && read.Find(key, 0) == new StoredLevel(31, true) && read.Find(key, 1) == new StoredLevel(24, true) && read.Find(key with { Band = "40 m" }, 0) == new StoredLevel(18, false)
            && read.Find(key with { PowerW = 5 }, 0) == null && read.Find(key with { Rig = "IC-705" }, 0) == null && read.Find(key with { Path = "Wi-Fi 60 / Icom WLAN Audio" }, 0) == null, "Pegel je Band: Datei " + string.Join(" | ", lines));
        for (int i = 0; i < LevelMemory.Most + 5; i++) read.Set(key with { PowerW = 100 + i }, 0, new StoredLevel(10, true));
        Check(read.Count == LevelMemory.Most && read.Find(key, 0) == null && LevelMemory.Clean(" a\tb\r\n") == "a b", "Pegel je Band: Höchstzahl");

        var previous = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        try
        {
            using var page = new DigitalPage(new RigControl(() => null)) { Visible = true };
            var bar = page.TransmitBar;
            bar.TestDevices = [Device];
            bar.TestOutput(Device);
            bar.SetSelection(new DecoderSelection("FT8"));
            IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control c) => c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x => new[] { x }.Concat(All(x)));
            var slider = All(bar).OfType<MiniSlider>().First();
            var usb = DataMod.Parse(RigProfiles.Ic7110, "ZQ1128;");
            void Radio(long hz, int watts, DataMod? mod) => bar.TestStatus(new RadioStatus { Valid = true, FrequencyHz = hz, Mode = 'C', PowerW = watts, DataMod = mod });
            void Shows(int percent, bool measured, string what) => Check(slider.Value == percent && bar.LevelText == percent + " %" + (measured ? " ✓" : ""), $"Pegel je Band, {what}: {slider.Value}, „{bar.LevelText}“ statt {percent}{(measured ? " ✓" : "")} ({bar.StatusText})");
            string again = L.F("Der Pegel ist für {0} und {1} W eingemessen, jetzt ist etwas anderes eingestellt. Bitte neu einmessen.", "20 m", 8);

            Radio(14074000, 8, usb);
            int first = slider.Value;
            Shows(first, false, "Anfang");
            bar.TestCalibrated(new CalibrationResult(CalibrationOutcome.Found, 30, 60, 0, 24, 1.2));
            Shows(30, true, "nach dem Einmessen");
            Radio(7074000, 8, usb);
            Shows(30, false, "neues Band");
            Check(bar.StatusText == again || TxGuard.Callsign.Length == 0, "Pegel je Band: kein Hinweis im neuen Band: " + bar.StatusText);
            bar.TestCalibrated(new CalibrationResult(CalibrationOutcome.Found, 18, 60, 0, 14, 1.2));
            Shows(18, true, "zweites Band");
            Radio(14076000, 8, usb);
            Shows(30, true, "zurück im ersten Band");
            bar.SetSelection(new DecoderSelection("PSK31"));
            Shows(24, true, "PSK31");
            Radio(7074000, 8, usb);
            Shows(14, true, "PSK31 im zweiten Band");
            bar.SetSelection(new DecoderSelection("FT8"));
            Shows(18, true, "FT8 im zweiten Band");

            Radio(7074000, 20, usb);
            Shows(18, false, "andere Leistung");
            Radio(7074000, 8, null); // Eingang gerade nicht gelesen
            Radio(7074000, 8, usb);
            Shows(18, true, "Leistung zurück");
            Radio(7074000, 8, DataMod.Parse(RigProfiles.Ic7110, "ZQ1200;"));
            Shows(18, false, "anderer MOD Level");
            Radio(7074000, 8, usb);

            slider.StepKey(1);
            Shows(19, false, "von Hand");
            Radio(14074000, 8, usb);
            Shows(30, true, "nach dem Verstellen im anderen Band");
            Radio(7074000, 8, usb);
            Shows(19, false, "von Hand Verstelltes überschrieben");
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 700) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); } // der Regler meldet die Tasten verspätet
            Radio(14074000, 8, usb);
            Shows(30, true, "verspätete Meldung des Reglers im falschen Band");
            slider.StepKey(1);
            bar.SetSelection(new DecoderSelection("PSK31"));
            Shows(24, true, "PSK31 nach dem Verstellen in FT8");
            bar.SetSelection(new DecoderSelection("FT8"));
            Shows(31, false, "FT8 verstellt");
            Radio(7074000, 8, usb);
            var other = new AudioOutputDevice(7, "Andere Soundkarte");
            bar.TestDevices = [other];
            bar.TestOutput(other);
            Radio(14074000, 8, usb);
            Shows(19, false, "andere Tonausgabe");
        }
        finally { RigProfiles.Current = previous; }
    }

    /// <summary>SSTV: Bild aufbereiten, senden, während der Sendung gesperrt; ohne Bild oder Rufzeichen nicht ohne Weiteres.</summary>
    private static void SstvPictures()
    {
        using var context = new UiContext();
        // Hochformat: füllen schneidet oben und unten ab, ganzes Bild bekommt schwarze Ränder
        using (var tall = new System.Drawing.Bitmap(100, 200))
        {
            using (var g = System.Drawing.Graphics.FromImage(tall)) { g.Clear(System.Drawing.Color.Lime); g.FillRectangle(System.Drawing.Brushes.Red, 0, 0, 100, 40); }
            using var filled = SstvPicture.Compose(tall, 320, 256, true, "", false, out bool a);
            using var whole = SstvPicture.Compose(tall, 320, 256, false, "", false, out bool b);
            Check(a && b && filled.GetPixel(2, 2).G > 240 && filled.GetPixel(317, 253).G > 240 && whole.GetPixel(2, 128).G < 10 && whole.GetPixel(160, 5).R > 240 && whole.GetPixel(160, 250).G > 240, "SSTV-Bild: Ausschnitt");
            using var top = SstvPicture.Compose(tall, 320, 256, true, "CQ SSTV DE W9XYZ", false, out bool c);
            using var low = SstvPicture.Compose(tall, 320, 256, true, "CQ SSTV DE W9XYZ", true, out bool d);
            static int White(System.Drawing.Bitmap p, int from) { int n = 0; for (int y = from; y < from + 128; y++) for (int x = 0; x < 320; x++) if (p.GetPixel(x, y) is { R: > 240, G: > 240, B: > 240 }) n++; return n; }
            Check(c && d && White(top, 0) > 300 && White(top, 128) == 0 && White(low, 0) == 0 && White(low, 128) > 300, "SSTV-Bild: Text oben und unten");
            using var full = SstvPicture.Compose(tall, 320, 256, true, new string('W', 60), false, out bool e);
            Check(!e, "SSTV-Bild: zu langer Text nicht erkannt");
        }

        var keep = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14230000 };
        LiveController? live = null;
        try
        {
            var rig = new RigControl(() => live);
            using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1400, 700), ShowInTaskbar = false };
            using var page = new DigitalPage(rig) { Visible = true, Automatic = false };
            form.Controls.Add(page);
            form.Show();
            live = Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            bool Until(Func<bool> done, int ms = 8000) { var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < ms) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); } return done(); }
            int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
            var bar = page.TransmitBar;
            page.TestSelect("SSTV");
            bar.TestDevices = [Device];
            bar.TestOutput(Device);
            bar.Picture.TestMode("Robot 36");
            using var go = new ManualResetEventSlim();
            FakeSink? sink = null;
            bar.OpenSink = _ => sink = new FakeSink { OnPlay = cancel => WaitHandle.WaitAny([go.WaitHandle, cancel.WaitHandle], 10000) };
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14230000), "SSTV: kein Gerätestand");
            Check(bar.Prepared.Text == "CQ SSTV DE " + Call && bar.Picture.Visible && !page.Contact.Visible, "SSTV: Text nicht vorbereitet oder Sendebild nicht zu sehen");
            bar.TestSend(Device);
            Check(!bar.Active && bar.StatusText == L.T("Zum Senden bitte zuerst ein Bild wählen."), "SSTV ohne Bild: " + bar.StatusText);

            var points = SstvEncoderSelfTest.TestPicture(320, 240);
            var picture = new System.Drawing.Bitmap(320, 240);
            for (int y = 0, i = 0; y < 240; y++) for (int x = 0; x < 320; x++, i += 3) picture.SetPixel(x, y, System.Drawing.Color.FromArgb(points[i], points[i + 1], points[i + 2]));
            bar.Picture.Take(picture, "Test");
            bar.TestType("73");
            bar.TestSend(Device);
            Check(!bar.Active && bar.StatusText.Contains(L.T("Im Text im Bild fehlt das eigene Rufzeichen.")), "SSTV ohne Rufzeichen: keine Nachfrage: " + bar.StatusText);
            bar.TestType("DE " + Call);
            bar.TestSend(Device);
            Check(Until(() => sink?.Played is not null) && sim.Transmitting && bar.Picture.Sending && !bar.Picture.Format.Enabled, "SSTV wird nicht gesendet: " + bar.StatusText);
            bar.TestType("73"); // gilt erst für das nächste Bild
            go.Set();
            Check(Until(() => !bar.Active && !bar.Picture.Sending) && !sim.Transmitting && Keyed() == 1 && bar.Picture.Format.Enabled, "SSTV: Ende der Sendung: " + bar.StatusText);

            string? mode = null;
            int lines = 0;
            double sum = 0;
            var decoder = new SstvDecoder(48000, new SstvSettings("Auto (VIS)", 160, 0, 0));
            decoder.ModeIdentified += value => mode = value;
            decoder.LineReady += (row, rgb) => { lines++; if (row >= 120) for (int i = 0; i < rgb.Length; i++) sum += Math.Abs(rgb[i] - points[row * rgb.Length + i]); };
            decoder.Process(new short[24000]);
            decoder.Process(sink!.Played!);
            decoder.Process(new short[24000]);
            Check(mode == "Robot 36" && lines == 240 && sum / (120 * 960) < 12, $"SSTV: gesendetes Bild {mode}, {lines} Zeilen, Fehler {sum / (120 * 960):0.0}");

            // Abbruch mitten im Bild
            Until(() => false, 1100);
            go.Reset();
            bar.TestType("DE " + Call);
            bar.TestSend(Device);
            Check(Until(() => sim.Transmitting) && bar.StopTransmission(), "SSTV: Stopp nicht angenommen: " + bar.StatusText);
            // Das Bild gibt erst die Oberfläche frei, kurz nachdem der Sender fertig ist
            Check(Until(() => !bar.Active && !bar.Picture.Sending) && !sim.Transmitting, $"SSTV: Stopp: aktiv {bar.Active}, Bild gesperrt {bar.Picture.Sending}, sendet {sim.Transmitting}");
            page.TestSelect("CW");
            Check(!bar.Picture.Visible && page.Contact.Visible, "SSTV: Sendebild bleibt in CW stehen");
        }
        finally { live?.Stop(); RigProfiles.Current = keep; }
    }

    /// <summary>
    /// WSPR: Ein Klick sendet fünfmal, dazwischen Empfang, dann ist Schluss. Der Zyklus ist wählbar. Frequenz- oder Moduswechsel, DUP, Stopp und hohes SWR
    /// beenden die Serie. Hier mit einem kurzen Signal und Zyklen von 2 s statt 120 s.
    /// </summary>
    private static void WsprSeries()
    {
        using var context = new UiContext();
        var keep = RigProfiles.Current;
        string locator = ShortwaveInfo.MyLocator;
        RigProfiles.Current = RigProfiles.Ic7110;
        ShortwaveInfo.MyLocator = "JO31";
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14095600 };
        LiveController? live = null;
        try
        {
            var rig = new RigControl(() => live);
            using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1400, 700), ShowInTaskbar = false };
            using var page = new DigitalPage(rig) { Visible = true };
            form.Controls.Add(page);
            form.Show();
            var line = new QsoSelfTest.MuteTransport(new CivCatBridge(sim, RigProfiles.Ic7110));
            live = Live(line, RigProfiles.Ic7110);
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            bool Until(Func<bool> done, int ms = 8000) { var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < ms) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); } return done(); }
            int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
            var bar = page.TransmitBar;
            bar.SetSelection(new DecoderSelection("WSPR"));
            bar.SeriesCycleSeconds = 2;
            bar.TestDevices = [Device];
            bar.TestOutput(Device);
            bar.TestPace(0); // unabhängig von der gespeicherten Wahl
            string sent = "";
            bar.SeriesSignal = s => { sent = s.Text; return new TxSignal("Test", s.Text, s.LowHz, s.HighHz, (rate, _) => new float[rate / 4]); };
            bar.OpenSink = _ => new FakeSink();
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14095600), "WSPR-Serie: kein Gerätestand");

            void Start(string text = "W9XYZ JO31 37") { bar.TestType(text); bar.TestSend(Device); }
            // Gerät antwortet gerade bei der ersten Sendung nicht: Die Serie geht im nächsten Takt weiter
            var normal = bar.SeriesSignal;
            bar.SeriesSignal = s => normal(s) with { Period = 2 };
            line.Mute = true;
            Start();
            Check(Until(() => !bar.Active && bar.StatusText == DigitalTransmitPanel.MissedText, 10000) && bar.SeriesOn && Keyed() == 0, "WSPR-Serie: erste Sendung fällt nicht aus: " + bar.StatusText);
            line.Mute = false;
            Check(Until(() => bar.SeriesSentCount == 1, 12000) && Keyed() == 1, "WSPR-Serie: geht nach einem Ausfall der ersten Sendung nicht weiter: " + bar.StatusText);
            bar.StopTransmission();
            bar.SeriesSignal = normal;
            Until(() => false, 1100);
            sim.Written.Clear();

            Start();
            Check(bar.SeriesOn && bar.SendButton.Stops, "WSPR-Serie beginnt nicht: " + bar.StatusText);
            Check(Until(() => bar.SeriesSentCount == 1) && !bar.Active && !sim.Transmitting && bar.SendButton.Stops && bar.SendButton.Enabled && bar.StatusText.Contains(L.F("Sendung {0} von {1}", 2, 5)), "WSPR-Serie: Empfang nach der ersten Sendung: " + bar.StatusText);
            var pause = Stopwatch.StartNew();
            Check(Until(() => Keyed() == 2) && pause.Elapsed.TotalSeconds > 2, $"WSPR-Serie: Empfangszyklus nur {pause.Elapsed.TotalSeconds:0.0} s");
            bar.TestType("W9XYZ JO31 30"); // neue Leistung für die nächste Sendung
            Check(Until(() => !bar.SeriesOn, 30000) && Keyed() == 5 && sent == "W9XYZ JO31 30" && bar.StatusText == L.F("WSPR: Alle {0} Sendungen sind fertig, das Programm sendet nicht weiter.", 5), $"WSPR-Serie: {Keyed()} Sendungen, „{sent}“, {bar.StatusText}");
            Until(() => false, 1200);
            Check(Keyed() == 5 && !bar.SendButton.Stops, "WSPR-Serie sendet weiter");

            // Auswahl des Zyklus: nie zwei Sendungen direkt hintereinander, Minuten passen, zufällig im Mittel jeder 4.
            var random = new Random(1);
            var begin = new DateTimeOffset(2026, 12, 30, 23, 50, 1, TimeSpan.Zero);
            int Gap(int choice, int minute) => DigitalTransmitPanel.SeriesGap(choice, begin.AddMinutes(minute).ToUnixTimeSeconds() / 120, random);
            for (int m = 0; m < 40; m += 2)
                Check(Gap(0, m) == 2 && Gap(1, m) >= 2 && Gap(2, m) >= 2 && begin.AddMinutes(m + 2 * Gap(1, m)).Minute % 4 == 0 && begin.AddMinutes(m + 2 * Gap(2, m)).Minute % 4 == 2, "WSPR-Serie: Zyklus nach Minute " + m);
            var gaps = Enumerable.Range(0, 4000).Select(_ => Gap(3, 0)).ToArray();
            Check(gaps.Min() == 2 && gaps.Max() == 6 && Math.Abs(gaps.Average() - 4) < 0.1, "WSPR-Serie: zufällige Abstände");
            Check(TxSignal.NextStart(begin.AddSeconds(5), 120, 1, 0, 2).Minute % 4 == 0 && TxSignal.NextStart(begin.AddSeconds(5), 120, 1, 1, 2).Minute % 4 == 2, "WSPR-Serie: erster Zyklus");

            void Ends(string what, Action change, string? message)
            {
                Until(() => false, 1100); // Sperre gegen Doppelklick nach dem Ende
                int before = Keyed();
                Start();
                Check(Until(() => bar.SeriesSentCount == 1), what + ": Serie beginnt nicht: " + bar.StatusText);
                change();
                Check(Until(() => !bar.SeriesOn, 3000) && (message is null || bar.StatusText.Contains(message)), $"WSPR-Serie, {what}: {bar.StatusText}");
                Until(() => false, 1500);
                Check(Keyed() == before + 1 && !sim.Transmitting, "WSPR-Serie sendet weiter, " + what);
            }
            Ends("Stopp im Empfangszyklus", () => bar.StopTransmission(), L.T("WSPR-Serie beendet."));
            Ends("DUP", () => sim.Shift = 0x11, "DUP−");
            sim.Shift = 0;
            Check(Until(() => rig.LastStatus?.Shift is { Active: false }), "WSPR-Serie: DUP bleibt");
            // Zyklus während der Serie wechseln: gilt für die nächste, die Serie läuft weiter
            Until(() => false, 1100);
            // Das kurze Testsignal hat keinen festen Takt (WSPR schon) und beginnt je Sendung etwas später: am Anfang eines Zyklus starten,
            // damit die Verspätung nicht in den nächsten Zyklus reicht
            Check(Until(() => TimeSync.UtcNow.ToUnixTimeMilliseconds() % 2000 is >= 100 and < 300), "WSPR-Serie: Anfang eines Zyklus");
            int keyedBefore = Keyed();
            Start();
            Check(Until(() => bar.SeriesSentCount == 1), "WSPR-Serie vor dem Wechsel des Zyklus");
            int other = bar.TestPace(null) == 1 ? 2 : 1;
            foreach (int choice in new[] { other, 3 - other }) bar.TestPace(choice);
            Check(bar.SeriesOn && Until(() => bar.SeriesSentCount == 2) && Keyed() == keyedBefore + 2 && ((long)Math.Floor(bar.LastSeriesStart.ToUnixTimeMilliseconds() / 2000.0) & 1) == 2 - other, $"WSPR-Serie: Wechsel des Zyklus: {Keyed() - keyedBefore} Sendungen, Beginn {bar.LastSeriesStart:HH:mm:ss.fff}, {bar.StatusText}");
            bar.StopTransmission();
            // schon vorgemerkt: neu einplanen statt abbrechen
            bar.SeriesSignal = s => s;
            Until(() => false, 1100);
            Start();
            Check(bar.Active && bar.SeriesOn, "WSPR-Serie nicht vorgemerkt");
            bar.TestPace(other); bar.TestPace(3 - other);
            Check(Until(() => bar.Active && bar.SendStart is { } at && at.Minute % 4 == (other == 1 ? 2 : 0)) && bar.SeriesOn, "WSPR-Serie: vorgemerkte Sendung nicht umgeplant: " + bar.SendStart);
            bar.StopTransmission();
            Check(Until(() => !bar.Active) && !bar.SeriesOn && Keyed() == keyedBefore + 2, "WSPR-Serie: Stopp beim Warten");
            bar.SeriesSignal = s => new TxSignal("Test", s.Text, s.LowHz, s.HighHz, (rate, _) => new float[rate / 4]);
            bar.TestPace(0);
            // vor der ersten Sendung (wartet auf den Takt): jeder Wechsel verwirft sie
            var quick = bar.SeriesSignal;
            void Drops(string what, Action change, string message, Action back)
            {
                Until(() => false, 1100);
                bar.SeriesSignal = s => s; // echter Takt, wartet bis zu zwei Minuten
                while (DateTime.UtcNow is { Second: > 45 } at && at.Minute % 2 == 1) Until(() => false, 500);
                int before = Keyed();
                Start();
                Check(bar.Active && bar.SeriesOn, what + ": erste Sendung nicht vorgemerkt: " + bar.StatusText);
                change();
                Check(Until(() => !bar.SeriesOn && !bar.Active, 5000) && Keyed() == before && bar.StatusText.Contains(message), $"WSPR vor der ersten Sendung, {what}: {bar.StatusText}");
                back();
                bar.SeriesSignal = quick;
            }
            Drops("andere Frequenz", () => sim.FrequencyHz = 10138700, L.T("WSPR-Serie beendet: Die Frequenz wurde geändert."), () => { sim.FrequencyHz = 14095600; Until(() => rig.LastStatus?.FrequencyHz == 14095600); });
            Drops("andere Betriebsart", () => bar.SetSelection(new DecoderSelection("FT8")), L.T("WSPR-Serie beendet: Die Betriebsart wurde gewechselt."), () => bar.SetSelection(new DecoderSelection("WSPR")));
            Drops("DUP", () => sim.Shift = 0x11, "DUP−", () => { sim.Shift = 0; Until(() => rig.LastStatus?.Shift is { State: TxShift.Kind.None }); });
            Drops("Speicherkanal", () => { sim.MemoryMode = true; sim.FrequencyHz = 14100000; }, L.T("WSPR-Serie beendet: Die Frequenz wurde geändert."), () => { sim.MemoryMode = false; sim.FrequencyHz = 14095600; Until(() => rig.LastStatus is { State: '0', FrequencyHz: 14095600 }); });
            // FT8: auch eine einzelne vorgemerkte Sendung verfällt
            bar.SetSelection(new DecoderSelection("FT8"));
            Until(() => false, 1100);
            sim.FrequencyHz = 14074000;
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14074000), "FT8: Frequenz");
            for (int i = 0; i < 2; i++)
            {
                while (DateTime.UtcNow.Second % 15 is < 2 or > 8) Until(() => false, 200);
                int before = Keyed();
                Start("CQ W9XYZ JO31");
                Check(bar.Active, "FT8 nicht vorgemerkt: " + bar.StatusText);
                if (i == 0) sim.FrequencyHz = 14076000; else bar.SetSelection(new DecoderSelection("FT4"));
                Check(Until(() => !bar.Active, 3000) && Keyed() == before, "FT8: vorgemerkte Sendung geht nach dem Wechsel hinaus: " + bar.StatusText);
                sim.FrequencyHz = 14074000;
                Until(() => rig.LastStatus?.FrequencyHz == 14074000);
                Until(() => false, 1100);
            }
            bar.SetSelection(new DecoderSelection("WSPR"));
            sim.FrequencyHz = 14095600;
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14095600), "WSPR: Frequenz zurück");
            // hohes SWR in einer Sendung: keine weitere
            bar.SeriesSignal = s => new TxSignal("Test", s.Text, s.LowHz, s.HighHz, (rate, _) => new float[rate * 4]);
            bar.OpenSink = _ => new FakeSink { OnPlay = cancel => cancel.WaitHandle.WaitOne(3500) };
            sim.TxMeter = kind => kind == 0x12 ? 200 : kind == 0x11 ? 143 : 0;
            Until(() => false, 1100);
            int high = Keyed();
            Start();
            Check(Until(() => !bar.SeriesOn, 12000) && bar.StatusText.Contains("SWR"), "WSPR-Serie geht trotz hohem SWR weiter: " + bar.StatusText);
            Until(() => false, 4500);
            Check(Keyed() == high + 1, "WSPR-Serie sendet trotz hohem SWR noch einmal");
            sim.TxMeter = null;
            bar.OpenSink = _ => new FakeSink();
            bar.SeriesSignal = quick;
            Ends("andere Frequenz", () => sim.FrequencyHz = 10138700, L.T("WSPR-Serie beendet: Die Frequenz wurde geändert."));
            Ends("andere Betriebsart", () => bar.SetSelection(new DecoderSelection("FT8")), L.T("WSPR-Serie beendet: Die Betriebsart wurde gewechselt."));
            bar.SetSelection(new DecoderSelection("WSPR"));
            sim.FrequencyHz = 14095600;
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14095600), "WSPR: Frequenz vor dem Trennen");
            Ends("Verbindung getrennt", () => { live?.Stop(); }, L.T("WSPR-Serie beendet: Die Verbindung zum Gerät wurde getrennt."));
            form.Close();
        }
        finally { live?.Stop(); RigProfiles.Current = keep; ShortwaveInfo.MyLocator = locator; }
    }

    /// <summary>WLAN: Sendeton kommt vollständig und in der richtigen Reihenfolge beim simulierten Gerät an.</summary>
    private static void Network()
    {
        var sim = new SimulatedCivRadio(0xBA, 4, true);
        using var server = new IcomNetSimServer(sim, "dg1test", "geheim1", "IC-7110");
        var settings = new IcomNetSettings { Host = "127.0.0.1", ControlPort = server.ControlPort, SerialPort = server.SerialPort, AudioPort = server.AudioPort, User = "dg1test", Password = "geheim1" };
        using var port = new IcomNetCivPort(settings, "IC-7110");
        Check(server.TxAudioRequested == 1 && port.TxAudioEnabled, "WLAN: Ton senden mit Rufzeichen angefordert");
        using var sink = new WlanTxSink();
        var pcm = Enumerable.Range(0, 48000 / 2 + 100).Select(i => (short)(i % 20011)).ToArray();
        var clock = Stopwatch.StartNew();
        sink.Play(new TxStream(pcm.Select(v => v / 32767f).ToArray(), 48000, 1), CancellationToken.None);
        double seconds = clock.Elapsed.TotalSeconds;
        Thread.Sleep(200);
        short[] got;
        lock (server.TxAudio) got = server.TxAudio.ToArray();
        Check(server.BadTxAudio == 0 && got.Length == (pcm.Length + 959) / 960 * 960 && got.Take(pcm.Length).SequenceEqual(pcm), $"WLAN-Ton: {got.Length} Werte, {server.BadTxAudio} fehlerhafte Pakete");
        Check(seconds is > 0.7 and < 1.5, $"WLAN-Ton: Dauer {seconds:0.00} s");
    }
}
