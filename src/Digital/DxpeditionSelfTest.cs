// Selbsttest „DXpedition“: Doppelmeldung lesen, Ablauf mit vier Anrufen, Tonwechsel und Ende mit RR73, Logbuch, Bedienung. Sendet nichts.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Digital;

internal static class DxpeditionSelfTest
{
    private const string Fox = "T88XYZ", My = "W9XYZ";
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        if (!condition) { ok = false; log.WriteLine("  DXpedition FEHLER: " + what); }
    }

    private static DateTimeOffset At(long slot) => DateTimeOffset.UnixEpoch.AddSeconds(1_800_000_000 + slot * 15.0);
    private static FtxSpot Spot(long slot, string message, double hz = 380, int snr = -11) => new("FT8", At(slot), snr, 0.1, hz, message);

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        try
        {
            Messages();
            Air();
            Tones();
            Contact();
            NoAnswer();
            Unheard();
            MultiStream();
            Band();
            Normal();
            Lists();
            Frequencies();
            string call = TxGuard.Callsign;
            try { BandNote(); Page(); }
            finally { TxGuard.SetCallsign(call); }
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        log.WriteLine("DXpedition mit Fox/Hound: Doppelmeldung, vier Anrufe, Tonwechsel, Ende mit RR73, Logbuch, Bedienung " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static void Messages()
    {
        foreach (var (done, next, fox, report, want) in new[]
        {
            ("K1ABC", My, Fox, -12, "K1ABC RR73; W9XYZ <T88XYZ> -12"), ("K1ABC", My, "PJ4/K1ABC", 4, "K1ABC RR73; W9XYZ <PJ4/K1ABC> +04"),
            ("G4ABC", "JA1XYZ", "3Y0J", 0, "G4ABC RR73; JA1XYZ <3Y0J> +00"), ("G4ABC", "JA1XYZ", Fox, -30, "G4ABC RR73; JA1XYZ <T88XYZ> -30"), ("G4ABC", "JA1XYZ", Fox, 32, "G4ABC RR73; JA1XYZ <T88XYZ> +32")
        })
        {
            var bits = Ftx.PackFox(done, next, fox, report);
            string? known = Ftx.Unpack(bits, new FtxCallHash(() => [My, fox]));
            Check(known == want, $"„{want}“ gelesen als „{known}“");
            Check(Ftx.Unpack(bits, new FtxCallHash())?.Contains("<...>") == true, "unbekannte DXpedition: " + Ftx.Unpack(bits, new FtxCallHash()));
            var heard = new FtxCallHash();
            Ftx.HashCall(fox, heard);
            Check(Ftx.Unpack(bits, heard) == want, "DXpedition nach einem CQ-Ruf bekannt: " + want);
        }
        string both = "K1ABC RR73; W9XYZ <T88XYZ> -12";
        Check(string.Join("|", QsoFlow.Split(both)) == "K1ABC <T88XYZ> RR73|W9XYZ <T88XYZ> -12", "Aufteilung");
        Check(QsoFlow.Split("CQ T88XYZ PJ77").Length == 1 && QsoFlow.Split("K1ABC W9XYZ RR73").Length == 1 && QsoFlow.Split("RR73; TNX").Length == 1, "andere Meldungen bleiben ganz");
        Check(QsoFlow.IsFor(both, My) && QsoFlow.IsFor(both, "K1ABC") && !QsoFlow.IsFor(both, Fox) && !QsoFlow.IsFor(both, "") && QsoFlow.IsFrom(both, Fox) && !QsoFlow.IsFrom(both, My), "an wen, von wem");
    }

    /// <summary>Doppelmeldung und eine normale daneben als Ton durch den Empfänger, 60 Hz auseinander wie bei einer DXpedition.</summary>
    private static void Air()
    {
        const int rate = 12000, symbol = 1920;
        var audio = new float[rate * 15];
        var random = new Random(5);
        for (int i = 0; i < audio.Length; i++) audio[i] = (float)(0.1 * (random.NextDouble() - 0.5));
        foreach (var (payload, hz) in new[] { (Ftx.PackFox("K1ABC", My, Fox, -12), 380.0), (Ftx.Pack("JA1XYZ T88XYZ -13")!, 440.0) })
        {
            var tones = FtxProtocol.Ft8.TonesFor(payload);
            double phase = 0;
            for (int i = 0; i < tones.Length * symbol; i++)
            {
                phase += 2 * Math.PI * (hz + 6.25 * tones[i / symbol]) / rate;
                audio[rate / 2 + i] += (float)(0.1 * Math.Sin(phase));
            }
        }
        var spots = new List<FtxSpot>();
        var decoder = new FtxDecoder(rate, FtxProtocol.Ft8, new FtxCallHash(() => [My, Fox])) { DecodeSynchronously = true };
        decoder.SpotDecoded += spots.Add;
        decoder.ProcessAt(audio, At(0).ToUnixTimeSeconds());
        decoder.Flush();
        Check(spots.Any(s => s.Message == "K1ABC RR73; W9XYZ <T88XYZ> -12" && Math.Abs(s.AudioHz - 380) < 4) && spots.Any(s => s.Message == "JA1XYZ T88XYZ -13"),
            "über Ton gelesen: " + string.Join(" | ", spots.Select(s => $"{s.AudioHz} {s.Message}")));
    }

    private static void Tones()
    {
        Check(FoxTone.Free([]) is >= 1000 and <= 2840, "leeres Band");
        foreach (var heard in new double[][] { [1100, 1200, 2700], [1000, 2840], [320, 380], [2000], [.. Enumerable.Range(0, 30).Select(i => 1000.0 + 62 * i)] })
        {
            int hz = FoxTone.Free(heard);
            Check(hz is >= FoxTone.CallFrom and <= FoxTone.CallTo, $"Anruf auf {hz} Hz");
            if (heard.Length < 10) Check(heard.All(h => Math.Abs(h - hz) >= 55), $"Anruf auf {hz} Hz liegt auf einem anderen Anrufer");
        }
        Check(FoxTone.Usable(1500, [1100, 1600]) && !FoxTone.Usable(1500, [1530]) && !FoxTone.Usable(640, []), "eigener Ton brauchbar");
        Check(FoxTone.Answer(380, 0) == 380 && FoxTone.Answer(380, 1) == 680 && FoxTone.Answer(380, 2) == 380 && FoxTone.Answer(720, 1) == 420, "R+Rapport: Frequenz und Ausweichen um 300 Hz");
    }

    /// <summary>Hound-Seite ohne Oberfläche; Takte gerade = DXpedition, ungerade = ich.</summary>
    private sealed class Hound
    {
        internal readonly QsoFlow Flow = new();
        internal readonly QsoRunner Runner;
        internal readonly ContactTracker Contacts = new();
        internal readonly List<QsoRecord> Log = [];
        internal readonly List<string> Sent = [];

        internal Hound(bool dxpedition = true)
        {
            Flow.Dxpedition = dxpedition;
            Flow.Reset("FT8");
            Runner = new(Flow);
            Contacts.Completed += Log.Add;
        }

        internal string Next => Flow.Text(Flow.Step, My, "EN61");

        internal void Send(long slot)
        {
            string text = Next;
            Sent.Add(text);
            Contacts.Ftx("FT8", text, true, At(slot).UtcDateTime, 14091700, My);
            Runner.Sent(text, text, At(slot).AddSeconds(0.5));
            Flow.Sent(text, My, "EN61");
            Runner.Ended(true, At(slot).AddSeconds(13));
        }

        internal QsoAction Hear(long slot, params string[] messages)
        {
            foreach (string m in messages)
            {
                var spot = Spot(slot, m);
                Contacts.Ftx("FT8", m, false, spot.Time.UtcDateTime, 14090000, My);
                Flow.Receive(spot, My);
                Runner.Heard(spot, My);
            }
            return Runner.SlotDecoded(At(slot));
        }
    }

    private static Hound Calling()
    {
        var h = new Hound();
        h.Contacts.Ftx("FT8", "CQ T88XYZ PJ77", false, At(0).UtcDateTime, 14090000, My); // Locator fürs Logbuch, wie im Programm vor dem Klick gehört
        Check(h.Flow.Click(Spot(0, "CQ T88XYZ PJ77"), My) && h.Flow.Step == QsoStep.Call, "CQ der DXpedition anklicken");
        h.Runner.Arm();
        h.Send(1);
        return h;
    }

    private static void Contact()
    {
        var h = Calling();
        Check(h.Hear(2, "K1ABC T88XYZ -09", "G4ABC RR73; JA1XYZ <T88XYZ> -08") == QsoAction.Send, "DXpedition antwortet anderen: weiter rufen");
        h.Send(3);
        Check(h.Hear(4, "K1ABC RR73; W9XYZ <T88XYZ> -12") == QsoAction.Send && h.Flow.Step == QsoStep.RogerReport && h.Flow.Received == "-12", "Rapport in der Doppelmeldung");
        h.Send(5);
        Check(h.Hear(6, "G4ABC T88XYZ -08") == QsoAction.Send, "R+Rapport wiederholen, solange kein RR73 kommt");
        h.Send(7);
        Check(h.Hear(8, "W9XYZ RR73; G4ABC <T88XYZ> -08") == QsoAction.Finish && h.Flow.Done && !h.Runner.Active, "RR73 in der Doppelmeldung beendet den Kontakt");
        Check(string.Join(" | ", h.Sent) == "T88XYZ W9XYZ EN61 | T88XYZ W9XYZ EN61 | T88XYZ W9XYZ R-11 | T88XYZ W9XYZ R-11", "gesendet: " + string.Join(" | ", h.Sent));
        Check(h.Log.Count == 1 && h.Log[0].Call == Fox && h.Log[0]["RST_RCVD"] == "-12" && h.Log[0]["RST_SENT"] == "-11" && h.Log[0]["GRIDSQUARE"] == "PJ77", "Logbuch");
        Check(h.Hear(10, "W9XYZ T88XYZ RR73") == QsoAction.None && h.Log.Count == 1, "wiederholtes RR73");

        // RR73 ohne eigenen R+Rapport zählt nicht
        h = Calling();
        Check(h.Hear(2, "W9XYZ T88XYZ RR73") == QsoAction.Send && !h.Flow.Done && h.Flow.Step == QsoStep.Call, "RR73 ohne Rapport");

        // Sonderrufzeichen
        h = new Hound();
        h.Flow.Click(Spot(0, "CQ PJ4/K1ABC"), My);
        h.Runner.Arm();
        h.Send(1);
        Check(h.Hear(2, "G4ABC RR73; W9XYZ <PJ4/K1ABC> -10") == QsoAction.Send, "zusammengesetztes Rufzeichen: Rapport");
        h.Send(3);
        Check(h.Hear(4, "W9XYZ RR73; G4ABC <PJ4/K1ABC> -08") == QsoAction.Finish && h.Log.Count == 1 && h.Log[0].Call == "PJ4/K1ABC", "zusammengesetztes Rufzeichen: RR73");
    }

    private static void NoAnswer()
    {
        var h = Calling();
        long slot = 1;
        QsoAction next;
        while ((next = h.Hear(slot + 1, "K1ABC T88XYZ -09")) == QsoAction.Send && slot < 40) h.Send(slot += 2);
        Check(next == QsoAction.Ask && h.Sent.Count == 4 && h.Runner.Pause == QsoPause.NoAnswer, $"{h.Sent.Count} Anrufe statt 4, dann {next}");
        h.Hear(slot + 3, "K1ABC RR73; W9XYZ <T88XYZ> -12");
        Check(h.Runner.AnsweredLate && h.Flow.Step == QsoStep.RogerReport && h.Sent.Count == 4, "späte Antwort: fragt nur, sendet nicht");
        h.Runner.Continue(At(slot + 3));
        Check(h.Hear(slot + 5, "K1ABC T88XYZ -09") == QsoAction.Send, "nach „Weiter versuchen“");

        // R+Rapport wie sonst höchstens dreimal
        h = Calling();
        slot = 1;
        h.Hear(2, "W9XYZ T88XYZ -12");
        do h.Send(slot += 2); while ((next = h.Hear(slot + 1, "K1ABC T88XYZ -09")) == QsoAction.Send && slot < 40);
        Check(next == QsoAction.Ask && h.Sent.Count(s => s.EndsWith("R-11", StringComparison.Ordinal)) == 3, "R+Rapport dreimal, dann Rückfrage");
    }

    private static void Unheard()
    {
        var h = Calling();
        Check(h.Hear(2) == QsoAction.None && h.Hear(2, "K1ABC T88XYZ -09") == QsoAction.Send, "erst am Taktende gelesen: trotzdem rufen");
        h = Calling();
        Check(h.Hear(2) == QsoAction.None && h.Hear(4, "K1ABC G4ABC -09") == QsoAction.None && h.Runner.Active && h.Sent.Count == 1, "nicht zu lesen: nicht rufen");
        Check(h.Runner.Tick(At(4)) == QsoAction.None && h.Runner.Tick(At(1).AddSeconds(80)) == QsoAction.Ask && h.Runner.Pause == QsoPause.NoReception, "eine Minute nicht zu lesen: Rückfrage");
    }

    /// <summary>Sendebandbreite im Datenbetrieb: senken, zurückstellen, Absturz, Beenden, von Hand geändert, nie beim Senden.</summary>
    private static void Band()
    {
        var keep = RigProfiles.Current;
        string file = Path.Combine(Path.GetTempPath(), "trx-band-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            Check(TxBand.Widen(RigProfiles.Ic7110, "35") == "34" && TxBand.Widen(RigProfiles.Ic7110, "13") == "13" && TxBand.Widen(RigProfiles.Ic705, "03") == "02" && TxBand.Widen(RigProfiles.Ic7300, "13") == "12"
                && TxBand.Widen(RigProfiles.Ts590s, "05") == "03" && TxBand.Widen(RigProfiles.Ts590s, "00") == "00" && TxBand.Widen(RigProfiles.Ic7110, "99") == null, "Sendebandbreite: Rohwerte");
            Check(TxBand.Parse(RigProfiles.Ic7110, "14") == (300, 2700) && TxBand.Parse(RigProfiles.Ic705, "12") == (300, 2700) && TxBand.Parse(RigProfiles.Ts590s, "03", "02") == (300, 2700), "Sendebandbreite: Klartext");
            foreach (var rig in RigProfiles.All)
                Check(rig.TxBandKey is null == (rig == RigProfiles.Ft991a || rig == RigProfiles.IcR8500 || rig == RigProfiles.Ic910h) && (rig.TxBandKey is null || TxBand.Parse(rig, MenuSwitch.Find(rig, rig.TxBandKey)?.Factory)?.Low == 300), rig.Id + ": Einstellung oder Werkswert der Sendebandbreite");
            foreach (var (rig, menu, narrow, wide) in new (IcomProfile, int, byte, byte)[] { (RigProfiles.Ic7110, 22, 0x15, 0x14), (RigProfiles.Ic705, 22, 0x13, 0x12), (RigProfiles.Ic7300, 196, 0x33, 0x32) })
            {
                var sim = rig == RigProfiles.Ic7110 ? new SimulatedCivRadio(0xBA, 4, true) : rig == RigProfiles.Ic705 ? new SimulatedCivRadio(0xA4, 4) : new SimulatedCivRadio(0x94);
                BandAt(rig, () => new CivCatBridge(sim, rig), () => sim.Menus[menu][0].ToString("X2"), v => sim.Menus[menu] = [Convert.ToByte(v, 16)], on => sim.Transmitting = on,
                    () => sim.Written.ToArray().Count(w => w.StartsWith("1A 05", StringComparison.Ordinal)), narrow.ToString("X2"), wide.ToString("X2"), file);
            }
            var ts = new SimulatedKenwoodRadio();
            BandAt(RigProfiles.Ts590s, () => new KenwoodCatBridge(ts, RigProfiles.Ts590s), () => "0" + ts.Menus[27], v => ts.Menus[27] = v[1..], on => ts.Transmitting = on,
                () => ts.Written.ToArray().Count(w => w.StartsWith("EX", StringComparison.Ordinal)), "05", "03", file);
            Check(!TxGuard.AllowKenwood("EX02700003;"), "TS-590S: Menü sonst nicht gesperrt");
        }
        finally { RigProfiles.Current = keep; try { File.Delete(file); } catch (IOException) { } }
        Check(FoxTone.Top(2700) == 2640 && FoxTone.Top(0) == FoxTone.CallTo && FoxTone.Top(2900) == FoxTone.CallTo, "oberes Ende zum Anrufen");
        for (int n = 0; n < 12; n++) Check(FoxTone.Free(Enumerable.Range(0, n).Select(i => 1000.0 + 140 * i), 2440) is >= 1000 and <= 2440, "Ton über der Sendebandbreite");
    }

    private static void BandAt(RigProfile rig, Func<ICatTransport> open, Func<string> value, Action<string> set, Action<bool> transmit, Func<int> writes, string narrow, string wide, string file)
    {
        RigProfiles.Current = rig;
        TxBandState? got = null;
        LiveController Start()
        {
            var l = new LiveController(open, _ => { }, rig) { MenuChanges = new MenuChanges(file, rig.Id) };
            l.TxBandChanged += r => got = r;
            l.Start();
            return l;
        }
        TxBandState? Fit(LiveController l, bool on)
        {
            got = null;
            l.FitTxBand(on);
            SpinWait.SpinUntil(() => got is not null, 5000);
            return got;
        }
        string Where(string what) => $"{rig.Id}, Sendebandbreite: {what} (Gerät {value()}, {got?.Outcome}, {writes()} geschrieben)";
        int before = writes();
        set(wide);
        var live = Start();
        try
        {
            Check(SpinWait.SpinUntil(() => live.AcceptsCommands, 5000) && Fit(live, true) is { Outcome: TxBandOutcome.Fits, Low: 300 } && Fit(live, false) is { Outcome: TxBandOutcome.Released } && writes() == before, Where("passt schon, nichts schreiben"));
            set(narrow);
            Check(Fit(live, true) is { Outcome: TxBandOutcome.Widened, Low: 300, BeforeLow: 500, High: > 0 } && value() == wide && writes() == before + 1, Where("senken"));
            Check(Fit(live, true) is { Outcome: TxBandOutcome.Widened, BeforeLow: 500 } && writes() == before + 1, Where("schon gesenkt"));
            transmit(true);
            Check(Fit(live, false) is { Outcome: TxBandOutcome.Busy } && value() == wide, Where("beim Senden geschrieben"));
            transmit(false);
            Check(Fit(live, false) is { Outcome: TxBandOutcome.Released } && value() == narrow && live.MenuChanges.Entries.Count == 0, Where("zurück"));
            Fit(live, true);
        }
        finally { live.Stop(); }
        // Beenden stellt zurück
        Check(SpinWait.SpinUntil(() => value() == narrow && new MenuChanges(file, rig.Id).Entries.Count == 0, 5000), Where("nach dem Beenden"));
        // Absturz: Wert steht noch, die nächste Verbindung räumt auf
        new MenuChanges(file, rig.Id).Record(rig.TxBandKey, narrow, wide);
        set(wide);
        live = Start();
        try
        {
            Check(SpinWait.SpinUntil(() => live.AcceptsCommands, 5000) && Fit(live, false) is { Outcome: TxBandOutcome.Released } && value() == narrow, Where("nach einem Absturz"));
            // inzwischen am Gerät anders eingestellt: bleibt
            Fit(live, true);
            string other = rig.TxBandHighKey is null ? "0" + narrow[1] : "04";
            set(other);
            Check(Fit(live, false) is { Outcome: TxBandOutcome.Released } && value() == other, Where("von Hand geändert"));
            Check(Fit(live, true) is { Outcome: TxBandOutcome.Widened } && Fit(live, false) is { Outcome: TxBandOutcome.Released } && value() == other, Where("danach zählt der neue Wert"));
        }
        finally { live.Stop(); }
    }

    /// <summary>MSHV-Mehrfachsendung: normale Meldungen, auch gleich mit R+Rapport beantwortet.</summary>
    private static void MultiStream()
    {
        var h = Calling();
        Check(h.Hear(2, "W9XYZ T88XYZ R-12") == QsoAction.Send && h.Next == "T88XYZ W9XYZ RR73", "R+Rapport als Antwort: " + h.Next);
        h.Send(3);
        Check(h.Hear(4, "K1ABC T88XYZ -01") == QsoAction.Finish, "danach fertig");
    }

    /// <summary>Ohne DXpedition-Modus bleibt der Ablauf, wie er war; eine Doppelmeldung stört nicht.</summary>
    private static void Normal()
    {
        var h = new Hound(false);
        h.Flow.Click(Spot(0, "CQ T88XYZ PJ77"), My);
        h.Runner.Arm();
        h.Send(1);
        Check(h.Hear(2, "K1ABC T88XYZ -09") == QsoAction.Ask && h.Runner.Pause == QsoPause.Busy, "normal: beschäftigt hält an");
        h = new Hound(false);
        h.Flow.Click(Spot(0, "CQ T88XYZ PJ77"), My);
        h.Runner.Arm();
        long slot = 1;
        h.Send(slot);
        while (h.Hear(slot + 1) == QsoAction.Send && slot < 40) h.Send(slot += 2);
        Check(h.Sent.Count == 3, $"normal: {h.Sent.Count} Versuche statt 3");
        h = new Hound(false);
        h.Flow.Click(Spot(0, "CQ T88XYZ PJ77"), My);
        h.Runner.Arm();
        h.Send(1);
        h.Hear(2, "K1ABC RR73; W9XYZ <T88XYZ> -12");
        h.Send(3);
        var last = h.Hear(4, "W9XYZ RR73; G4ABC <T88XYZ> -08");
        Check(last == QsoAction.Send && h.Next.EndsWith(" 73", StringComparison.Ordinal) && h.Log.Count == 1, $"normal: Doppelmeldung gelesen, mit 73 beendet ({last}, {h.Runner.Pause}, {h.Next}, {h.Log.Count}; {string.Join(" | ", h.Sent)})");
    }

    private static void Lists()
    {
        var fox = new FoxActivity();
        fox.Add(Spot(2, "K1ABC RR73; W9XYZ <T88XYZ> -12"), Fox);
        fox.Add(Spot(2, "JA1XYZ T88XYZ -13", 440), Fox);
        fox.Add(Spot(2, "G4ABC F5ABC -13", 1440), Fox);
        Check(fox.Signals == 2 && string.Join(",", fox.Stations.Select(s => s.Call + s.Last)) == "K1ABCRR73,W9XYZ-12,JA1XYZ-13", "wem sie antwortet");
        fox.Add(Spot(4, "CQ T88XYZ PJ77"), Fox);
        Check(fox.Signals == 1 && fox.Stations.Count == 0, "neuer Takt");
        fox.Add(Spot(4, "CQ 3Y0J JD15"), "3Y0J");
        Check(fox.Call == "3Y0J" && fox.Signals == 1, "andere DXpedition");

        var callers = new CqCallers { Dxpedition = true };
        callers.Add(Spot(2, "K1ABC RR73; G4ABC <T88XYZ> -12"), My);
        callers.Arrange(4, At(2), "");
        Check(callers.Count == 1 && callers.Places[0] is { Call: Fox, With: "" }, "DXpedition ohne CQ-Ruf in den Kacheln");
        callers = new CqCallers();
        callers.Add(Spot(2, "K1ABC RR73; G4ABC <T88XYZ> -12"), My);
        Check(callers.Count == 0, "normal: nur CQ-Rufer");
    }

    private static void Frequencies()
    {
        Check(DigitalPresets.For("FT8", true).All(p => p.Band.Length > 0 && DigitalPresets.TxHint("FT8", p.DialHz, 1500, true) is null && DigitalPresets.TxHint("FT8", p.DialHz, 380, true) is null), "Hinweis auf einer DXpeditions-Frequenz");
        Check(DigitalPresets.TxHint("FT8", 14074000, 1500, true) is not null && DigitalPresets.TxHint("FT8", 14074000, 1500) is null, "normale FT8-Frequenz im DXpedition-Modus");
        Check(DigitalPresets.TxHint("FT8", 14200000, 1500, true) is null && DigitalPresets.TxHint("FT8", 13900000, 1500, true) is not null, "angekündigte Frequenz im Band, außerhalb des Bandes");
        Check(DigitalPresets.For("FT4", true).All(p => p.Mode == "FT4"), "nur für FT8");
    }

    /// <summary>Anzeige: Knopf an → senken, neue Verbindung → neu fragen, Knopf aus → zurück.</summary>
    private static void BandNote()
    {
        var keep = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        var sim = new SimulatedCivRadio(0xBA, 4, true);
        sim.Menus[22] = [0x15];
        TxBandState? got = null;
        LiveController? live = null;
        LiveController Start()
        {
            var l = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            l.TxBandChanged += r => got = r;
            l.Start();
            SpinWait.SpinUntil(() => l.AcceptsCommands, 5000);
            return l;
        }
        try
        {
            live = Start();
            var rig = new RigControl(() => live);
            using var page = new DigitalPage(rig) { Dock = System.Windows.Forms.DockStyle.None, Width = 1500, Height = 800 };
            void Answer() { SpinWait.SpinUntil(() => got is not null, 5000); if (got is { } r) { got = null; rig.OnTxBand(r); } }
            var status = new RadioStatus { Valid = true, FrequencyHz = 14090000, Mode = 'C' };
            page.TestDxpedition(true);
            Answer();
            Check(page.TestBandNote == L.F("Sendebandbreite jetzt {0}, danach wieder ab {1} Hz", "300 – 2700 Hz", 500) && sim.Menus[22][0] == 0x14, "Anzeige Sendebandbreite: " + page.TestBandNote);
            rig.OnStatus(status);
            Thread.Sleep(300);
            Check(got is null && page.TestBandNote.Length > 0, "Sendebandbreite: fragt laufend");
            live.Stop();
            SpinWait.SpinUntil(() => sim.Menus[22][0] == 0x15, 5000);
            Check(sim.Menus[22][0] == 0x15, "Sendebandbreite: Beenden stellt nicht zurück");
            live = Start();
            rig.OnStatus(status);
            Answer();
            Check(sim.Menus[22][0] == 0x14 && page.TestBandNote.Length > 0, "Sendebandbreite: neue Verbindung");
            page.TestDxpedition(false);
            Answer();
            Check(sim.Menus[22][0] == 0x15 && page.TestBandNote.Length == 0, "Sendebandbreite: Knopf aus: " + page.TestBandNote);
        }
        finally { live?.Stop(); RigProfiles.Current = keep; }
    }

    private static void Page()
    {
        TxGuard.SetCallsign(My);
        using var page = new DigitalPage(new RigControl(() => null)) { Dock = System.Windows.Forms.DockStyle.None, Width = 1420, Height = 700, Visible = true };
        page.ApplyTheme();
        page.TestSelect("FT8");
        page.TestDxpedition(true);
        var now = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 30 * 30).AddSeconds(-60);
        FtxSpot S(int slot, string m, double hz, int snr = -11) => new("FT8", now.AddSeconds(15 * slot), snr, 0.1, hz, m);
        page.TestReceive(S(0, "CQ T88XYZ PJ77", 320));
        page.TestReceive(S(1, "T88XYZ F5ABC JN05", 1900));
        page.TestClick(S(1, "T88XYZ F5ABC JN05", 1900));
        Check(page.TransmitBar.Prepared.Text.Length == 0, "Klick auf einen anderen Anrufer bereitet etwas vor: " + page.TransmitBar.Prepared.Text);
        page.TestClick(S(0, "CQ T88XYZ PJ77", 320));
        var call = page.TransmitBar.Prepared;
        Check(call.Text.StartsWith("T88XYZ W9XYZ", StringComparison.Ordinal) && call.Tone is >= 1000 and <= 2840 && call.Slot == 2, $"Anruf vorbereitet: {call}");
        Check(page.Contact.Card.TestSteps.Length == 3, "drei Schritte");
        page.TestReceive(S(2, "K1ABC RR73; W9XYZ <T88XYZ> -12", 380));
        var answer = page.TransmitBar.Prepared;
        Check(answer.Text == "T88XYZ W9XYZ R-11" && answer.Tone == 380, $"R+Rapport auf der Frequenz der DXpedition: {answer}");
        page.TestSent(answer.Text);
        page.TestReceive(S(4, "W9XYZ RR73; G4ABC <T88XYZ> -08", 440));
        Check(page.TransmitBar.Prepared.Text.Length == 0, "nach RR73 steht noch etwas zum Senden bereit: " + page.TransmitBar.Prepared.Text);
        page.TestSelect("FT4");
        Check(!page.TestDxpeditionOn, "nach dem Wechsel zu FT4 noch eingeschaltet");
        page.TestSelect("FT8");
        page.TestReceive(S(0, "CQ K1ABC FN42", 640));
        page.TestClick(S(0, "CQ K1ABC FN42", 640));
        Check(page.TransmitBar.Prepared.Tone == 640 && page.Contact.Card.TestSteps.Length == 6, "normales FT8 danach: Ton der Station, sechs Schritte");
    }
}
