// Selbsttest „JS8“: Text in Rahmen und zurück, Signale aller Geschwindigkeiten, Meldungen aus mehreren Teilen, Sendetexte, Logbuch. Sendet nichts.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Digital;

internal static class Js8SelfTest
{
    private const string Me = "W9XYZ", Other = "K1ABC";
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private static readonly object gate = new();
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        lock (gate) if (!condition) { ok = false; log.WriteLine("  JS8 FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        string keep = TxGuard.Callsign;
        try
        {
            TxGuard.SetCallsign(Me);
            Task.WaitAll([Task.Run(Texts), .. FtxProtocol.Js8All.Select(p => Task.Run(() => Signals(p)))]);
            Requests();
            Assembling();
            Talk();
            Contact();
            Presets();
            if (OperatingSystem.IsWindows()) { using var ui = new UiContext(); Page(); Sending(); }
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine("JS8: Texte, Signale in vier Geschwindigkeiten, mehrteilige Meldungen, Gespräch, Logbuch " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static FtxSpot Spot(Js8Part part, int slot, double hz = 1000, int snr = -5, FtxProtocol? speed = null) => new("JS8", T0.AddSeconds((speed ?? FtxProtocol.Js8Normal).SlotSeconds * slot), snr, 0, hz, "")
        { Js8 = Js8Text.Read(part.Payload), Js8Speed = speed ?? FtxProtocol.Js8Normal };

    private static List<Js8Message> Assemble(IEnumerable<FtxSpot> spots)
    {
        var list = new List<Js8Message>();
        var assembler = new Js8Assembler();
        assembler.Updated += m => { if (!list.Contains(m)) list.Add(m); };
        foreach (var s in spots) assembler.Add(s);
        return list;
    }

    private static void Texts()
    {
        // Rufzeichen als Zahl, von Hand gerechnet: ((((a·36+b)·10+c)·27+d)·27+e)·27+f, Leerzeichen = 36 bzw. 26
        foreach (var (call, want) in new[] { ("LL3AJG", 152996208), ("L0ABC", 259225139), ("LL3JG", 153002708) })
            Check(Js8Text.PackCall(call, out _) == want, "Rufzeichen " + call);
        foreach (bool fast in new[] { false, true })
            foreach (string call in new[] { Other, "EA8/K1ABC" })
                foreach (var (text, to, line) in new[]
                {
                    ("CQ CQ CQ FN42", "", "CQ CQ CQ FN42"), ("W9XYZ SNR -04", Me, "W9XYZ SNR -04"), ("W9XYZ SNR?", Me, "W9XYZ SNR?"), ("W9XYZ 73", Me, "W9XYZ 73"),
                    ("W9XYZ AGN?", Me, "W9XYZ AGN?"), ("W9XYZ QSL", Me, "W9XYZ QSL"), ("W9XYZ GRID FN42", Me, "W9XYZ GRID FN42"), ("HALLO AN ALLE", "", "HALLO AN ALLE"),
                    ("W9XYZ Hier Jürgen aus Köln, RIG IC-7110", Me, "W9XYZ HIER JUERGEN AUS KOELN, RIG IC-7110"), ("W9XYZ MSG BITTE UM 18 UHR AUF 40M", Me, "W9XYZ MSG BITTE UM 18 UHR AUF 40M"),
                    ("@ALLCALL TEST", "@ALLCALL", "@ALLCALL TEST"), ("PJ4/K1ABC SNR +05", "PJ4/K1ABC", "PJ4/K1ABC SNR +05"), ("FN42 IST MEIN LOCATOR", "", "FN42 IST MEIN LOCATOR")
                })
                {
                    var parts = Js8Text.Frames(call, "FN42", text, fast);
                    Check(parts.All(p => Js8Code.CheckCrc(Js8Code.Codeword(p.Payload)) is { } back && back.SequenceEqual(p.Payload)), "Prüfsumme: " + text);
                    var got = Assemble(parts.Select((p, i) => Spot(p, i)));
                    Check(got is [{ Complete: true, Gap: false } m] && m.From == call && m.To == to && m.Line == line, $"{call}: {text} → {string.Join(" / ", got.Select(m => m.From + ": " + m.Line))}");
                }
        var random = new Random(8);
        for (int i = 0; i < 500; i++)
        {
            string text = Js8Text.Clean("X " + new string([.. Enumerable.Range(0, random.Next(1, 40)).Select(_ => (char)random.Next(32, 127))]));
            var data = Js8Text.Frames(Other, "", text, true).Where(p => Js8Text.Read(p.Payload)?.Kind == Js8Kind.Data).ToArray();
            Check(data.Length > 0 && data.All(p => Js8Text.Read(p.Payload)!.Text == p.Text), "Zufallstext " + text);
        }
    }

    /// <summary>Drei Stationen gleichzeitig im Rauschen, mit Zeitversatz; dazu ein Takt nur Rauschen.</summary>
    private static void Signals(FtxProtocol p)
    {
        const int rate = 12000;
        const double sigma = .05;
        var random = new Random((int)p.SlotSeconds);
        double weakest = p == FtxProtocol.Js8Slow ? -20 : p == FtxProtocol.Js8Normal ? -17 : p == FtxProtocol.Js8Fast ? -15 : -12;
        var want = new[] { ("W9XYZ SNR -04", 600.0, weakest, .3), ("W9XYZ HW CPY?", 1500, -5, -.2), ("CQ CQ CQ FN42", 2300, 3, 0) };
        foreach (bool signals in new[] { true, false })
        {
            var x = new float[(int)(p.SlotSeconds * rate)];
            for (int i = 0; i < x.Length; i++) x[i] = (float)(sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
            if (signals)
                foreach (var (text, hz, snr, dt) in want)
                {
                    var audio = FtxEncoder.Audio(p, p.TonesFor(Js8Text.Frames(Other, "FN42", text, p != FtxProtocol.Js8Normal)[0].Payload), rate, hz, Math.Sqrt(2 * sigma * sigma * 2500 / 6000 * Math.Pow(10, snr / 10)));
                    int at = (int)((p.StartDelay + dt) * rate), skip = Math.Max(0, -at);
                    for (int i = skip; i < audio.Length && at + i < x.Length; i++) x[at + i] += audio[i];
                }
            var got = new List<FtxSpot>();
            var decoder = new FtxDecoder(rate, p) { DecodeSynchronously = true };
            decoder.SpotDecoded += got.Add;
            decoder.ProcessAt(x, T0.ToUnixTimeSeconds());
            decoder.Flush();
            string name = p.SlotSeconds + " s";
            if (!signals) { Check(got.Count == 0, name + ": Meldung aus reinem Rauschen"); continue; }
            foreach (var (text, hz, snr, _) in want)
                Check(got.Any(s => Math.Abs(s.AudioHz - hz) < 5 && Math.Abs(s.Snr - snr) <= 4 && s.Js8Speed == p && Assemble([s])[0] is { } m && m.From == Other && m.Line == text), $"{name}: „{text}“ mit {snr} dB nicht gelesen");
            Check(got.Count == want.Length, name + ": zusätzliche Meldungen");
        }
    }

    private static TxSignal? Create(string text, FtxProtocol speed, out string error, double hz = 1500) => TxSignal.Create(new TxRequest("JS8", text, hz, Js8: speed), Me, out error);

    private static void Requests()
    {
        foreach (var p in new[] { FtxProtocol.Js8Normal, FtxProtocol.Js8Fast, FtxProtocol.Js8Slow })
        {
            var first = Create("K1ABC HIER ALEX AUS CHICAGO, RIG IC-7110 MIT 10 W", p, out _);
            var chain = new List<TxSignal>();
            for (var s = first; s is not null; s = s.Next) chain.Add(s);
            Check(chain.Count >= 3 && chain.Select(s => s.Part).SequenceEqual(Enumerable.Range(1, chain.Count)) && chain.All(s => s.Parts == chain.Count && s.UsbOnly && s.Period == p.SlotSeconds && s.StartOffset == p.StartDelay)
                && chain[^1].Share == 1 && chain.Zip(chain.Skip(1)).All(z => z.First.Share < z.Second.Share), "Teile der Meldung, " + p.SlotSeconds + " s");
            // Das ganze Signal wieder hören: jeden Teil in seinen Takt
            var got = new List<FtxSpot>();
            var decoder = new FtxDecoder(12000, p) { DecodeSynchronously = true };
            decoder.SpotDecoded += got.Add;
            for (int i = 0; i < chain.Count; i++)
            {
                var x = new float[(int)(p.SlotSeconds * 12000)];
                var audio = chain[i].Render(12000, false);
                Check(p.StartDelay + audio.Length / 12000.0 <= p.SlotSeconds - 1.5, "zu wenig Pause zwischen zwei Teilen, " + p.SlotSeconds + " s");
                for (int k = 0, at = (int)(p.StartDelay * 12000); k < audio.Length; k++) x[at + k] = audio[k] * .1f;
                decoder.ProcessAt(x, T0.ToUnixTimeSeconds() + i * p.SlotSeconds);
            }
            decoder.Flush();
            Check(got.Count == chain.Count && got.All(s => s.AudioHz is > 1495 and < 1505), "Tonhöhe starker Signale: " + string.Join(", ", got.Select(s => s.AudioHz)));
            Check(Assemble(got) is [{ Complete: true, Gap: false } m] && m.From == Me && m.To == Other && m.Line == first!.Text, "eigene Meldung zurückgelesen, " + p.SlotSeconds + " s");
        }
        Check(Create("K1ABC ", FtxProtocol.Js8Normal, out var empty) is null && empty.Length > 0, "nur ein Rufzeichen ist keine Meldung");
        Check(Create("K1ABC €", FtxProtocol.Js8Normal, out var bad) is null && bad.Contains('€'), "nicht sendbares Zeichen");
        Check(Create("K1ABC " + string.Concat(Enumerable.Repeat("QWX9 ", 180)), FtxProtocol.Js8Slow, out var lengthy) is null && lengthy.Contains(':'), "zu lange Meldung");
        Check(Create("K1ABC 73", FtxProtocol.Js8Normal, out _, 2880) is null, "Ton über dem Sendebereich");
        Check(TxSignal.Template("JS8", Me, "FN42AB", 5) == "CQ CQ CQ FN42", "Vorlage");
        // Nach einem Teil bleibt genug Zeit für den direkt folgenden Takt
        var part = Create("K1ABC HIER IST ALEX", FtxProtocol.Js8Fast, out _)!;
        var ended = T0.AddSeconds(part.StartOffset + FtxProtocol.Js8Fast.SignalSeconds + .6);
        Check(DigitalTransmitter.NextStart(part, ended, -1) == T0.AddMilliseconds(10200), "nächster Teil im nächsten Takt");
        Check(CycleView.At("JS8", T0.AddSeconds(4), null, false, 30).Text.Contains("0:26"), "Zyklusanzeige nach Geschwindigkeit");
    }

    private static void Assembling()
    {
        var a = Js8Text.Frames(Other, "", "W9XYZ HIER ALEX AUS CHICAGO, RIG IC-7110 MIT 10 W", false);
        var b = Js8Text.Frames("G4ABC", "", "K1XYZ WX RAIN AND WIND TODAY", false);
        // Zwei Stationen gleichzeitig, dazu dieselbe Tonhöhe in anderer Geschwindigkeit
        var mixed = new List<FtxSpot>();
        for (int i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i < a.Count) mixed.Add(Spot(a[i], i, 1000 + i));
            if (i < b.Count) mixed.Add(Spot(b[i], i, 1400));
        }
        var got = Assemble(mixed);
        Check(got.Count == 2 && got.All(m => m is { Complete: true, Gap: false }) && got.Any(m => m.From == Other && m.Line.EndsWith("MIT 10 W")) && got.Any(m => m.From == "G4ABC" && m.Line.EndsWith("TODAY")), "zwei Meldungen gleichzeitig");
        // Anfang verpasst, Teil in der Mitte verloren, Ende bleibt aus
        Check(Assemble(a.Skip(1).Select((p, i) => Spot(p, i))) is [{ Gap: true, From: "" }], "Meldung ohne Anfang");
        Check(Assemble(a.Select((p, i) => Spot(p, i)).Where((_, i) => i != 1)) is [{ Gap: true, Complete: true } hole] && hole.From == Other && hole.Text.Contains('…'), "Lücke in der Meldung");
        var open = new Js8Assembler();
        Js8Message? last = null;
        open.Updated += m => last = m;
        open.Add(Spot(a[0], 0));
        Check(last is { Complete: false }, "angefangene Meldung");
        open.Expire(T0.AddSeconds(15 * 3));
        Check(last is { Complete: false }, "zu früh aufgegeben");
        open.Expire(T0.AddSeconds(15 * 5));
        Check(last is { Complete: true, Gap: true }, "abgebrochene Meldung bleibt offen");
    }

    private static void Hear(Js8Log log, string call, string text, int slot, int snr = -5, double hz = 1000)
    {
        foreach (var p in Js8Text.Frames(call, "FN42", text, false)) log.Add(Spot(p, slot++, hz, snr));
    }

    private static void Talk()
    {
        var log = new Js8Log();
        Hear(log, Other, "CQ CQ CQ FN42", 0, 2);
        Check(log.Partner == "" && log.Stations.Single() is { CallsCq: true, Grid: "FN42", Snr: 2 }, "Station aus CQ-Ruf");
        Hear(log, Other, "G4ABC SNR +01", 2, 1);
        Check(log.Partner == "" && log.Stations.Single() is { CallsCq: false }, "Meldung an andere öffnet kein Gespräch");
        Hear(log, Other, "W9XYZ SNR -04", 4, 1);
        Check(log.Partner == Other && log.PartnerStation is { HearsMe: "-04" }, "Rapport an mich");
        Check(log.Messages.Count == 3 && log.Messages.Count(log.InTalk) == 2, "Gespräch zeigt nur, was dazugehört");
        var first = Create("K1ABC HIER ALEX AUS CHICAGO, RIG IC-7110", FtxProtocol.Js8Normal, out _)!;
        var own = log.Sending(first, T0.AddMinutes(2), new TxPowerNote());
        Check(own is { Own: true, Complete: false, To: Other, Part: 1 } && own.Share is > 0 and < 1 && log.InTalk(own) && log.IsSending, "eigene Meldung läuft");
        Check(log.Sending(first.Next!, T0.AddMinutes(2.25), new TxPowerNote()) == own && own.Part == 2 && log.Messages.Count == 4, "zweiter Teil gehört zur selben Meldung");
        Check(log.Sent(false) == own && own is { Complete: true, Gap: true } && !log.IsSending && log.Sent(true) is null, "abgebrochene eigene Meldung");
        Check(Js8Log.Report(2) == "+02" && Js8Log.Report(-15) == "-15" && Js8Log.Report(0) == "+00" && Js8Log.Report(60) == "+31", "Rapport");
        Hear(log, "SP5ABC", "HB KO02", 400);
        Check(log.Stations.Count == 2 && log.Stations.Any(s => s.Call == Other), "Gegenstation bleibt, auch wenn sie lange schweigt");
        Hear(log, "SM0ABC", "HB JO99", 800);
        Check(log.Stations.All(s => s.Call != "SP5ABC"), "alte Station bleibt stehen");
    }

    private static void Contact()
    {
        var tracker = new ContactTracker();
        var done = new List<QsoRecord>();
        tracker.Completed += done.Add;
        var t = T0.UtcDateTime;
        tracker.Js8(Other, "73", "", "", true, t, 14079500);
        Check(done.Count == 0, "Logbuch: Kontakt ohne Antwort der Gegenstation");
        tracker = new ContactTracker();
        tracker.Completed += done.Add;
        tracker.Js8(Other, "SNR -04", "-04", "FN42", false, t, 14078000);
        tracker.Js8(Other, "SNR +02", "+02", "", true, t.AddSeconds(30), 14079500);
        tracker.Js8(Other, "RIG FT-991A 73 W", "", "", false, t.AddSeconds(60), 14078000);
        tracker.Js8(Other, "73", "", "", true, t.AddSeconds(90), 14079500);
        Check(done is [{ Call: Other, Mode: "JS8", FrequencyHz: 14079500 } r] && r["RST_SENT"] == "+02" && r["RST_RCVD"] == "-04" && r["GRIDSQUARE"] == "FN42" && Adif.ModeFields(r.Mode) == ("MFSK", "JS8"), "Logbuch");
    }

    private static void Presets()
    {
        var list = DigitalPresets.For("JS8");
        Check(list.Count == 11 && list.Any(p => p.Band == "2 m") && list.All(p => p is { RigMode: "DATA-USB", Decodable: true } && p.Band != "DWD"), "Frequenzliste");
        Check(DigitalPresets.TxHint("JS8", 14078000, 1500) is null && DigitalPresets.TxHint("JS8", 14300000, 1500) is not null, "Hinweis auf falsche Frequenz");
        Check(DigitalFilter.WantedHz("JS8", 'C') == 3000 && DigitalFilter.WantedHz("JS8", '3') == 0, "Filterbreite");
        foreach (string mode in new[] { "JS8" }) Check(new DecoderSelection(mode).Settings(12000).Mode == DecodeMode.JS8 && TxSignal.CanSend(mode), "Betriebsart wählbar");
    }

    private static void Page()
    {
        using var form = new Form { ShowInTaskbar = false };
        var rig = new RigControl(() => null);
        using var page = new DigitalPage(rig) { Automatic = false };
        page.Js8.Volatile = true;
        page.TransmitBar.TestDevices = [];
        form.Controls.Add(page);
        page.Visible = true;
        form.Show();
        foreach (var size in new[] { new System.Drawing.Size(1500, 1000), new System.Drawing.Size(700, 600) })
        {
            form.ClientSize = size;
            page.TestSelect("JS8");
            Application.DoEvents();
            Check(page.Js8.List.Visible && page.Js8.Talk.Visible && !page.Contact.Visible && !page.Messages.Visible, "Bereiche bei JS8");
            page.TestSelect("FT8");
            Application.DoEvents();
            Check(!page.Js8.List.Visible && !page.Js8.Talk.Visible && !page.Js8.Stations.Visible && page.Contact.Visible, "Bereiche bei FT8");
        }
        page.TestSelect("JS8");
        int slot = 0;
        foreach (var (call, text) in new[] { ("SP5ABC", "HB KO02"), (Other, "CQ CQ CQ FN42") })
            foreach (var p in Js8Text.Frames(call, "", text, false)) page.TestReceive(Spot(p, slot++, 1200, 2));
        Check(page.Js8.List.Items.Length == 2, "Meldungen in der Liste");
        using (var stations = new Js8Stations(page.Js8.Log) { Dock = DockStyle.None, Size = new System.Drawing.Size(500, 300) }) // feste Größe: Im Reiter ist auf einem kleinen Bildschirm nur Platz für eine Kachel
        {
            stations.Renew();
            int polish = Array.IndexOf(stations.Calls, "SP5ABC");
            Check(stations.TestTip(polish, true) == Countries.Of("SP5ABC")!.Name && stations.TestTip(polish, false) == L.T("Klick wählt die Station für das Gespräch. Das Mausrad blättert."), "Kachel: Land zur Flagge");
        }
        page.Js8.List.ShowHeartbeats = false;
        Check(page.Js8.List.Items is [{ From: Other }], "Lebenszeichen ausgeblendet");
        page.Js8.Answer(Other);
        Check(page.TransmitBar.Prepared.Text == "K1ABC SNR +02" && !page.TransmitBar.Active, "Klick auf CQ bereitet den Rapport nur vor");
        page.Js8.Talk.TestClick(4);
        Check(page.TransmitBar.Prepared.Text == "K1ABC 73" && !page.TransmitBar.Active, "Knopf 73 bereitet nur vor");
        Check(page.Js8.Talk.Items is [{ IsCq: true }], "Gespräch mit dem CQ-Ruf");
        form.Close();
    }

    /// <summary>Mehrteilige Meldung am simulierten Gerät, mit verkürztem Takt: alle Teile, Stopp, Wechsel von Frequenz und Betriebsart.</summary>
    private static void Sending()
    {
        var keep = RigProfiles.Current;
        RigProfiles.Current = RigProfiles.Ic7110;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14078000 };
        LiveController? live = null;
        try
        {
            var rig = new RigControl(() => live);
            using var form = new Form { ClientSize = new System.Drawing.Size(1400, 700), ShowInTaskbar = false };
            using var page = new DigitalPage(rig) { Automatic = false, Visible = true };
            page.Js8.Volatile = true;
            form.Controls.Add(page);
            form.Show();
            live = TransmitSelfTest.Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            bool Until(Func<bool> done, int ms = 20000) { var clock = System.Diagnostics.Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } return done(); }
            int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
            var bar = page.TransmitBar;
            page.TestSelect("JS8");
            bar.TestDevices = [TransmitSelfTest.Device];
            bar.TestOutput(TransmitSelfTest.Device);
            bar.OpenSink = _ => new TransmitSelfTest.FakeSink();
            bar.Js8Speed = FtxProtocol.Js8Turbo with { SlotSeconds = 3 };
            Check(Until(() => rig.LastStatus?.FrequencyHz == 14078000), "Senden: kein Gerätestand");
            const string message = "K1ABC HIER ALEX AUS CHICAGO";
            int parts = Create(message, FtxProtocol.Js8Turbo, out _)!.Parts;
            bool? finished = null;
            bar.Finished += done => finished = done;

            void Start() { finished = null; bar.TestType(message); bar.TestSend(TransmitSelfTest.Device); }
            Start();
            Check(parts == 3 && bar.Active, $"Senden beginnt nicht ({parts} Teile): " + bar.StatusText);
            Check(Until(() => finished is not null, 25000) && finished == true && Keyed() == parts && !sim.Transmitting, $"Senden: {Keyed()} von {parts} Teilen, {bar.StatusText}");
            var own = page.Js8.Log.Messages.FirstOrDefault();
            Check(own is { Own: true, Complete: true, Gap: false, Share: 1 } && own.Line == message && page.Js8.Log.Messages.Count == 1, "Senden: eigene Meldung in der Liste");
            Check(own is not null && (own.LastTime - own.Time).TotalSeconds is > 2.9 * 2 and < 3.1 * 2, $"Senden: Teile nicht in aufeinander folgenden Takten ({(own is null ? 0 : (own.LastTime - own.Time).TotalSeconds):0.0} s)");
            Check(bar.Prepared.Text == "K1ABC ", "Senden: Feld für die nächste Meldung");
            Until(() => false, 1200); // Sperre gegen Doppelklick nach dem Ende
            Check(Keyed() == parts, "Senden geht nach dem letzten Teil weiter");

            foreach (var (what, change) in new (string, Action)[] { ("Stopp", () => bar.StopTransmission()), ("Frequenzwechsel", () => sim.FrequencyHz = 14079000), ("Betriebsart gewechselt", () => page.TestSelect("FT8")) })
            {
                int before = Keyed();
                Start();
                Check(Until(() => Keyed() == before + 1 && !sim.Transmitting), what + ": erster Teil fehlt: " + bar.StatusText);
                change();
                Check(Until(() => finished is not null) && finished == false && !bar.Active, what + " beendet die Meldung nicht");
                Until(() => false, 3500);
                Check(Keyed() == before + 1 && page.Js8.Log.Messages[0] is { Complete: true, Gap: true }, what + ": es wird weiter gesendet");
                page.TestSelect("JS8");
                sim.FrequencyHz = 14078000;
                Until(() => rig.LastStatus?.FrequencyHz == 14078000 && !bar.Active);
            }
            form.Close();
        }
        finally { live?.Stop(); RigProfiles.Current = keep; }
    }
}
