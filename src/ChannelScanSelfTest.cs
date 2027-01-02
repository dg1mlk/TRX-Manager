using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Suchlauf über die Speicherkanäle: nur simulierte Geräte, nichts wird gesendet oder gespeichert. Dazu die Tonangaben der Liste.</summary>
    public static class ChannelScanSelfTest
    {
        private static TextWriter o;
        private static bool ok;
        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Suchlauf FEHLER: " + what); } }
        private static bool Wait(Func<bool> c, int ms = 8000) { var d = Deadline.After(ms); while (!c() && !d.Passed) Thread.Sleep(10); return c(); }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            string call = TxGuard.Callsign;
            try
            {
                Sequence();
                Tones();
                Details();
                Settings();
                foreach (var rig in new[] { RigProfiles.Ic7110, RigProfiles.Ic7300, RigProfiles.Ft991a, RigProfiles.Ts590s }) Radio(rig);
                Transmit();
                Refused();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Suchlauf FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; TxGuard.SetCallsign(call); }
            o.WriteLine("Suchlauf über Speicherkanäle " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static ScanChannel Ch(string key, long hz = 145500000) { return new ScanChannel(key, key, "MC" + key + ";", hz); }

        /// <summary>Reihenfolge, Überspringen, Halten, Weiter und Ende, ohne Gerät.</summary>
        private static void Sequence()
        {
            var s = new ChannelScan(new[] { Ch("001"), Ch("002"), Ch("003") }, "002", new[] { "001" }, ScanHold.UntilClear);
            Check(s.TryLeave().Key == "003" && s.TryLeave().Key == "002", "beginnt nach dem aktuellen Kanal und lässt übersprungene aus");
            Check(s.State is { Index: 1, Count: 2, Key: "002" }, "Zähler ohne übersprungene");
            Check(s.Stay() && s.TryLeave() == null, "hält");
            s.Skip(new[] { "001", "002" });
            Check(s.TryLeave().Key == "003", "Überspringen geht sofort weiter");
            s.Stay(); s.Next();
            Check(s.TryLeave().Key == "003", "einziger Kanal bleibt dran");
            s.Stay();
            Check(s.End(out bool first) && first && s.TryLeave() == null && !s.Stay(), "beendet im Halten");
            s.End(out first);
            Check(!first, "nur einmal beendet");
            s = new ChannelScan(new[] { Ch("001") }, null, new string[0], ScanHold.UntilClear);
            s.TryLeave();
            Check(!s.End(out _), "beendet beim Suchen");
            s.SetHold(15);
            Check(s.HoldTime == 15000 && new ChannelScan(new[] { Ch("001") }, null, new string[0], 30).HoldTime == 30000, "Haltezeit 15 und 30 s");
            using (var page = new LivePage())
            {
                Check(page.HoldChoices.Select(c => c.Text).SequenceEqual(new[] { L.T("bis Signalende"), "3 s", "15 s", "30 s" }) && page.HoldChoices.Single(c => c.On).Text == L.T("bis Signalende"), "Auswahl der Haltezeit");
                foreach (int room in new[] { 346, 220 }) Check(page.HoldWidth(room) <= room, "Haltezeiten passen in " + room + " Punkte: " + page.HoldWidth(room));
            }
            s = new ChannelScan(new[] { Ch("001") }, null, new[] { "001" }, ScanHold.UntilClear);
            Check(s.Empty && s.TryLeave() == null, "alles übersprungen");
        }

        private static string Tone(RigProfile rig, string raw, string mode = "FM") { return ChannelTones.Of(new MemoryEntry { Raw = raw, Mode = mode }, rig); }

        private static string Shift(RigProfile rig, string raw, string key = "001") { return ChannelTones.ShiftOf(new MemoryEntry { Raw = raw, Mode = "FM", Channel = key }, rig); }

        /// <summary>Aufteilung der Zeile (jedes Zeichen 1 breit), Hinweis je nach Stand.</summary>
        private static void Details()
        {
            var m = new MemItem { Shift = "−7,6", Tone = "T 88,5" };
            string Fit(int room, int name) => m.FitDetails(room, name, 6, x => x.Length);
            Check(Fit(20, 0) == "−7,6 · T 88,5" && Fit(20, 7) == "−7,6 · T 88,5" && Fit(20, 8) == "T 88,5" && Fit(12, 16) == "T 88,5" && Fit(11, 16) == "", "Platz für Ablage und Ton");
            Check(new MemItem { Shift = "−7,6", Tone = "" }.FitDetails(10, 5, 5, x => x.Length) == "−7,6" && new MemItem().Incomplete && !new MemItem { Shift = "", Tone = "" }.Incomplete, "keiner oder unbekannt");

            RigProfiles.Current = RigProfiles.Ic7110;
            var c = new MemoryChannel { Rx = new ChannelSide { Hz = 438650000, Mode = ChannelMode.Fm, Duplex = -1, OffsetHz = 7600000, Tone = ChannelTone.Tone } };
            string with = IcomBackup.ToHex(IcomMemoryCodec.Build(c));
            c.Rx.Tone = ChannelTone.Off;
            var data = new BackupData
            {
                RadioId = "IC-7110", Created = "2027-01-02T09:00:00",
                Memories = new List<MemoryEntry> { new MemoryEntry { Channel = "02-29", Frequency = "438.650000", Mode = "FM", Raw = with }, new MemoryEntry { Channel = "02-30", Frequency = "438.650000", Mode = "FM", Raw = IcomBackup.ToHex(IcomMemoryCodec.Build(c)) } }
            };
            string file = Path.Combine(Path.GetTempPath(), "trx-kanaele-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using var page = new LivePage();
                page.SetMemories(data.Memories.Select(MemItem.From));
                Check(page.MemoryHint.EndsWith(L.F("{0} Kanäle, {1} mit Ton", 2, 1)), "Hinweis frisch gelesen: " + page.MemoryHint);
                var one = MemItem.From(data.Memories[1]);
                page.SetSkipped(one, true);
                page.SetMemories(data.Memories.Select(MemItem.From)); // neu gelesen
                Check(page.MemoryHint.EndsWith(L.F("⊘ {0} übersprungen", 1)), "übersprungene Kanäle gezählt, auch nach dem Neulesen: " + page.MemoryHint);
                page.SetSkipped(one, false);
                Check(!page.MemoryHint.Contains("⊘"), "wieder aufgenommen");
                LastChannels.From(data, RigProfiles.Ic7110).Save(file);
                var last = LastChannels.Load(file, RigProfiles.Ic7110);
                Check(last.Channels[0].Details == "−7,6 · T 88,5" && last.Channels[1].Details == "−7,6", "gemerkter Stand mit Ablage und Ton");
                // Stand einer früheren Version: ohne die Felder
                File.WriteAllText(file, string.Join("\n", File.ReadAllLines(file).Where(x => !x.Contains("\"Tone\"") && !x.Contains("\"Shift\""))).Replace(",\n    }", "\n    }"));
                last = LastChannels.Load(file, RigProfiles.Ic7110);
                page.ShowRemembered(last);
                Check(last is { Channels.Count: 2 } && page.MemoryHint.EndsWith(L.T("Ton und Ablage fehlen in diesem Stand: bitte neu lesen.")), "alter Stand: Hinweis neu zu lesen, " + page.MemoryHint);
            }
            finally { File.Delete(file); }
        }

        private static void Tones()
        {
            foreach (var rig in new[] { RigProfiles.Ic705, RigProfiles.Ic7110 })
            {
                string Raw(Action<ChannelSide> set, bool split = false)
                {
                    var c = new MemoryChannel { Split = split };
                    c.Rx = new ChannelSide { Hz = 438650000, Mode = ChannelMode.Fm };
                    c.Tx = new ChannelSide { Hz = 431050000, Mode = ChannelMode.Fm };
                    set(split ? c.Tx : c.Rx);
                    return IcomBackup.ToHex(IcomMemoryCodec.Build(c));
                }
                Check(Tone(rig, Raw(x => { })) == "", rig.Name + ": ohne Ton");
                Check(Tone(rig, Raw(x => { x.Tone = ChannelTone.Tone; x.RepeaterTone = 1230; })) == "T 123,0", rig.Name + ": Ton beim Senden");
                Check(Tone(rig, Raw(x => x.Tone = ChannelTone.Tsql)) == "TSQ 88,5", rig.Name + ": Tonsquelch");
                Check(Tone(rig, Raw(x => x.Tone = ChannelTone.Dtcs)) == "DCS 023", rig.Name + ": DCS");
                Check(Tone(rig, Raw(x => x.Tone = ChannelTone.Tone, true)) == "T 88,5", rig.Name + ": Split, Ton auf der Sendeseite");
                Check(Shift(rig, Raw(x => { })) == "" && Shift(rig, Raw(x => { x.Duplex = -1; x.OffsetHz = 7600000; })) == "−7,6" && Shift(rig, Raw(x => { x.Duplex = 1; x.OffsetHz = 600000; })) == "+0,6"
                    && Shift(rig, Raw(x => x.Duplex = -1)) == "DUP−" && Shift(rig, Raw(x => { }, true)) == "TX 431,0500", rig.Name + ": Ablage und Split");
                Check(Tone(rig, Raw(x => x.Tone = ChannelTone.Tone), "USB") == "", rig.Name + ": nur in FM");
                Check(Tone(rig, "00") == null && Shift(rig, "00") == null && Tone(rig, null) == null, rig.Name + ": unlesbarer Datensatz");
            }
            var sim = new SimulatedCivRadio(0x94);
            var d = sim.MakeMemory(29600000, CivMode.Fm, "Relais");
            Bcd.ToBcd(885, 3).CopyTo(d, 9); Bcd.ToBcd(1035, 3).CopyTo(d, 12);
            string R(byte b) { d[8] = b; return IcomBackup.ToHex(d); }
            Check(Tone(RigProfiles.Ic7300, R(0x00)) == "" && Tone(RigProfiles.Ic7300, R(0x01)) == "T 88,5" && Tone(RigProfiles.Ic7300, R(0x12)) == "TSQ 103,5", "IC-7300: Ton");
            var back = new IcomBackup(new CivCatBridge(sim, RigProfiles.Ic7300), (IcomProfile)RigProfiles.Ic7300, x => { }, () => false);
            d[8] = 0x01; string tone = back.Decode("001", d).Mode; d[8] = 0x10;
            Check(tone == "FM" && back.Decode("001", d).Mode == "DATA-FM", "IC-7300: Ton ist kein Datenmodus (" + tone + ", " + back.Decode("001", d).Mode + ")");

            string K(char kind, string tn, string cn) { var c = SimulatedKenwoodRadio.MakeMemory(29600000, '4', false, "FM").ToCharArray(); c[13] = kind; tn.CopyTo(0, c, 14, 2); cn.CopyTo(0, c, 16, 2); return new string(c); }
            Check(Tone(RigProfiles.Ts590s, K('0', "08", "08")) == "" && Tone(RigProfiles.Ts590s, K('1', "08", "00")) == "T 88,5" && Tone(RigProfiles.Ts590s, K('2', "00", "41")) == "TSQ 254,1"
                && Tone(RigProfiles.Ts590s, K('1', "42", "00")) == "T 1750" && Tone(RigProfiles.Ts590s, K('3', "12", "08")) == "T 100,0 TSQ 88,5", "TS-590S: Ton");
            Check(Tone(RigProfiles.Ft991a, "MT010145600000+0000004120000DB0XF HOLLED;") == "T" && Tone(RigProfiles.Ft991a, "MT010145600000+0000004100000DB0XF HOLLED;") == "", "FT-991A: nur die Tonart");
            Check(Shift(RigProfiles.Ft991a, "MT010145600000+0000004120020DB0XF HOLLED;") == "DUP−" && Shift(RigProfiles.Ft991a, "MT010145600000+0000004120000DB0XF HOLLED;") == "", "FT-991A: Ablage ohne Betrag");
            string half = SimulatedKenwoodRadio.MakeMemory(29600000, '4', false, "FM"), other = SimulatedKenwoodRadio.MakeMemory(29500000, '4', false, "FM");
            Check(Shift(RigProfiles.Ts590s, half) == "" && Shift(RigProfiles.Ts590s, half + "|" + other) == "TX 29,5000" && Shift(RigProfiles.Ts590s, half + "|" + other, "100") == "", "TS-590S: Split");
        }

        private static void Settings()
        {
            string file = Path.Combine(Path.GetTempPath(), "trx-suchlauf-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                var m = new MemItem { Key = "00-01", FrequencyHz = 145500000 };
                var s = new ScanSettings(file);
                Check(s.Hold == ScanHold.UntilClear && !s.Skips(m), "Voreinstellung: bis Signalende");
                foreach (int hold in ScanHold.Seconds) { s.SetHold(hold); Check(new ScanSettings(file).Hold == hold, hold + " s gemerkt"); }
                File.WriteAllLines(file, new[] { "halten=3s" }); // so schrieb es der erste Stand
                s = new ScanSettings(file);
                s.Skip(m, true);
                s = new ScanSettings(file);
                Check(s.Hold == 3 && s.Skips(m) && !s.Skips(new MemItem { Key = "00-01", FrequencyHz = 145525000 }), "gemerkt, neu belegter Platz gehört dazu");
                s.Skip(m, false); s.SetHold(ScanHold.UntilClear);
                s = new ScanSettings(file);
                Check(s.Hold == ScanHold.UntilClear && !s.Skips(m), "zurückgenommen");
                Check(s.Bands.Count == 0, "ohne Wahl: alle Bänder");
                s.ToggleBand("70 cm"); s.ToggleBand("2 m"); s.Skip(m, true);
                s = new ScanSettings(file);
                Check(s.Bands.SequenceEqual(new[] { "2 m", "70 cm" }) && s.Skips(m), "zwei Bänder gemerkt: " + string.Join(",", s.Bands));
                using (var page = new LivePage())
                {
                    page.SetMemories(new[] { ("00-01", 7074000L), ("00-02", 145500000L), ("00-03", 433500000L), ("00-04", 118100000L) }.Select(x => new MemItem { Key = x.Item1, Label = x.Item1, Name = "", Mode = "FM", Tone = "", Shift = "", FrequencyHz = x.Item2 }));
                    page.UseScanSettings(s);
                    string Shown() => string.Join(" ", page.ListedKeys) + " | " + string.Join(" ", page.CheckedBands);
                    Check(Shown() == "00-02 00-03 | 2 m 70 cm" && page.MemoryHint.Contains(L.F("{0} Kanäle, {1} mit Ton", 2, 0)), "2 m und 70 cm zusammen: " + Shown());
                    page.PressBand("2 m");
                    Check(Shown() == "00-03 | 70 cm", "2 m weggenommen: " + Shown());
                    page.PressBand("70 cm");
                    Check(Shown() == "00-01 00-02 00-03 00-04 | Alle", "letztes Band weggenommen: " + Shown());
                    page.PressBand("KW"); page.PressBand("70 cm");
                    Check(Shown() == "00-01 00-03 | KW 70 cm", "KW und 70 cm: " + Shown());
                    page.PressBand("Alle");
                    Check(Shown() == "00-01 00-02 00-03 00-04 | Alle" && new ScanSettings(file).Bands.Count == 0, "Alle: " + Shown());
                }
            }
            finally { File.Delete(file); }
        }

        /// <summary>Simuliertes Gerät mit Kanälen; busy = belegte Frequenz.</summary>
        private sealed class Bench : IDisposable
        {
            internal long Busy;
            internal readonly LiveController Live;
            internal readonly SimulatedCivRadio Civ;
            internal readonly LivePage Page = new LivePage();
            internal readonly List<ScanState> States = new List<ScanState>();
            internal readonly MemItem[] Items;
            internal ScanState Last { get { lock (States) return States.LastOrDefault(); } }
            internal ScanState[] All { get { lock (States) return States.ToArray(); } }
            internal RadioStatus Status;
            internal string Written = "";

            internal Bench(RigProfile rig, bool knowsSquelch = true)
            {
                RigProfiles.Current = rig;
                Func<long, bool> open = hz => hz == Interlocked.Read(ref Busy);
                Func<ICatTransport> make;
                string[] keys; long[] hz;
                if (rig is IcomProfile icom)
                {
                    Civ = new SimulatedCivRadio(icom.Address, icom.HasMemoryGroups ? 4 : 2, icom.IsIc7110) { SquelchOpen = open, NoSquelch = !knowsSquelch };
                    keys = icom.HasMemoryGroups ? new[] { "00-01", "02-05", "02-06", "02-07" } : new[] { "001", "005", "006", "007" };
                    hz = new[] { 7074000L, 145500000, 145525000, 145550000 };
                    for (int i = 2; i < 4; i++) Civ.Memories[icom.HasMemoryGroups ? "0002000" + (i + 4) : "000" + (i + 4)] = Civ.MakeMemory(hz[i], CivMode.Fm, "K" + i);
                    make = () => new CivCatBridge(Civ, icom);
                }
                else if (rig.Protocol == RigProtocol.KenwoodCat)
                {
                    var kw = new SimulatedKenwoodRadio { SquelchOpen = open };
                    keys = new[] { "000", "005", "006", "020" };
                    kw.Memories[6] = new[] { SimulatedKenwoodRadio.MakeMemory(14100000, '2', false, "K6"), null };
                    hz = new[] { 7074000L, 14074000, 14100000, 29600000 };
                    make = () => new KenwoodCatBridge(kw, (KenwoodProfile)rig);
                }
                else
                {
                    var ya = new SimulatedRadio { SquelchOpen = open };
                    List<MemoryFields> all;
                    using (var r = new Ft991a(new SimulatedRadio(), s => { })) { r.Connect(); all = r.Backup(false, true, (a, b) => { }).Memories.Select(m => MemoryFields.Parse(m.Raw)).Where(f => f != null && f.FrequencyHz > 0).GroupBy(f => f.FrequencyHz).Select(g => g.First()).Take(4).ToList(); }
                    keys = all.Select(f => f.Channel.ToString("000")).ToArray(); hz = all.Select(f => f.FrequencyHz).ToArray();
                    make = () => ya;
                }
                Items = keys.Select((k, i) => new MemItem { Key = k, Label = k, Name = "", Mode = "FM", FrequencyHz = hz[i] }).ToArray();
                Page.SetMemories(Items);
                Live = new LiveController(make, s => { }, rig);
                Live.ScanChanged += s => { lock (States) States.Add(s); };
                Live.StatusChanged += s => Status = s;
                Page.Controller = Live;
                Live.Start();
                Check(Wait(() => Status != null), rig.Name + ": Live-Betrieb");
                Page.SetLive(true, null);
            }

            public void Dispose() { Live.Stop(); Page.Dispose(); }
        }

        private static void Radio(RigProfile rig)
        {
            using (var b = new Bench(rig))
            {
                string n = rig.Name + ": ";
                Check(b.Items.Length == 4, n + "vier Kanäle");
                long tuned = 0;
                b.Page.ScanStarting += hz => tuned = hz;
                b.Page.StartScan();
                Check(tuned == b.Items[0].FrequencyHz, n + "Start meldet die Frequenz (Satelliten geben ab)");
                Check(Wait(() => b.All.Length > 6), n + "schaltet weiter");
                Check(b.All.Skip(1).Take(5).Select(s => s.Key).SequenceEqual(new[] { 0, 1, 2, 3, 0 }.Select(i => b.Items[i].Key)) && b.All.All(s => s.Active && !s.Held), n + "Reihenfolge " + string.Join(" ", b.All.Take(7).Select(s => s.Key)));
                Check(b.Live.Seeking, n + "sucht");

                // Belegter Kanal: hält, das Gerät steht darauf; bis zum Signalende
                Interlocked.Exchange(ref b.Busy, b.Items[2].FrequencyHz);
                Check(Wait(() => b.Last.Held), n + "hält auf dem belegten Kanal");
                Check(b.Last.Key == b.Items[2].Key && Wait(() => b.Status.FrequencyHz == b.Items[2].FrequencyHz && b.Status.MemoryKey == b.Items[2].Key, 1000) && !b.Live.Seeking, n + "steht auf dem belegten Kanal");
                if (rig == RigProfiles.Ic7110)
                {
                    Thread.Sleep(ChannelScan.HoldMs + 500);
                    Check(b.Last.Held, n + "bleibt, solange belegt");
                    var clear = System.Diagnostics.Stopwatch.StartNew();
                    Interlocked.Exchange(ref b.Busy, 0);
                    Check(Wait(() => !b.Last.Held) && clear.ElapsedMilliseconds > ChannelScan.HoldMs - 600, n + "3 s nach dem Signalende weiter (" + clear.ElapsedMilliseconds + " ms)");
                    b.Live.SetScanHold(3);
                    Interlocked.Exchange(ref b.Busy, b.Items[1].FrequencyHz);
                    Check(Wait(() => b.Last.Held), n + "hält wieder");
                    var fixedTime = System.Diagnostics.Stopwatch.StartNew();
                    Check(Wait(() => !b.Last.Held) && fixedTime.ElapsedMilliseconds > ChannelScan.HoldMs - 600, n + "feste 3 s trotz Signal (" + fixedTime.ElapsedMilliseconds + " ms)");
                    Check(Wait(() => b.Last.Held), n + "nächste Runde hält erneut");
                    // Anzeige
                    b.Page.ShowScan(b.Last); b.Page.ShowStatus(b.Status);
                    Check(b.Page.Scanning && b.Page.ScanText.Title == L.F("Hält auf {0}", b.Items[1].Label) && b.Page.CurrentKey == b.Items[1].Key, n + "Anzeige „Hält auf“");
                    b.Page.SetSkipped(b.Items[1], true);
                    Check(Wait(() => !b.Last.Held), n + "Überspringen geht weiter");
                    int from = b.All.Length;
                    Check(Wait(() => b.All.Length > from + 6) && b.All.Skip(from).All(s => s.Key != b.Items[1].Key && s.Count == 3), n + "übersprungener Kanal bleibt aus");
                    // Am Gerät gedreht
                    b.Civ.FrequencyHz = 145600000; b.Civ.MemoryMode = false;
                    Check(Wait(() => !b.Last.Active) && b.Last.Ended != null, n + "Drehen am Gerät beendet");
                    b.Page.ShowScan(b.Last);
                    Check(!b.Page.Scanning && b.Page.MemoryHint.Contains(b.Last.Ended), n + "Grund in der Karte");
                    Check(b.Civ.Written.Contains("08 00 05") && b.Civ.Written.Count(w => w == "08 A0 00 02") < b.Civ.Written.Count(w => w == "08 00 06" || w == "08 00 05" || w == "08 00 07"), n + "gleiche Gruppe: nur die Kanalnummer");
                    Check(!b.Civ.Written.Any(w => w.StartsWith("09") || w.StartsWith("0B") || w.StartsWith("1A 00") || w.StartsWith("1C 00 01")), n + "nichts gespeichert, nicht gesendet");
                    return;
                }
                b.Live.ScanNext();
                Check(Wait(() => !b.Last.Held), n + "Weiter");
                Check(Wait(() => b.Last.Held), n + "hält erneut");
                // Ein Klick auf einen Kanal beendet und gilt
                b.Live.Enqueue(rig.MemoryRecall(b.Items[1].Key), "Kanal");
                Check(!b.Last.Active && !b.Live.Scanning && Wait(() => b.Status.FrequencyHz == b.Items[1].FrequencyHz), n + "Klick auf einen Kanal beendet den Suchlauf");
                int count = b.All.Length;
                Thread.Sleep(600);
                Check(b.All.Length == count && b.Status.FrequencyHz == b.Items[1].FrequencyHz, n + "danach schaltet nichts mehr weiter");
                if (rig.Protocol == RigProtocol.YaesuCat) return; // der zählt selbst weiter (CH0/CH1)
                b.Page.ShowStatus(b.Status);
                b.Page.PressStep(false);
                Check(Wait(() => b.Status.FrequencyHz == b.Items[2].FrequencyHz), n + "▼ ruft den Kanal darunter auf");
                b.Page.ShowStatus(b.Status);
                b.Page.PressStep(true);
                Check(Wait(() => b.Status.FrequencyHz == b.Items[1].FrequencyHz), n + "▲ ruft den Kanal darüber auf");
                if (rig == RigProfiles.Ic7300)
                {
                    // 2 m und 70 cm zusammen: KW bleibt draußen
                    Interlocked.Exchange(ref b.Busy, 0);
                    b.Items[3].FrequencyHz = 433500000; b.Civ.Memories["0007"] = b.Civ.MakeMemory(433500000, CivMode.Fm, "K3");
                    lock (b.States) b.States.Clear();
                    b.Page.PressBand("2 m"); b.Page.PressBand("70 cm");
                    b.Page.StartScan();
                    Check(Wait(() => b.All.Count(x => x.Key != null) > 7) && b.All.Skip(1).All(s => s.Count == 3 && s.Key != b.Items[0].Key) && b.All.Any(s => s.Key == b.Items[3].Key), n + "Suchlauf durch 2 m und 70 cm");
                    b.Page.ShowScan(b.Last);
                    Check(b.Page.ScanText.Title == L.T("Suchlauf") + " 2 m + 70 cm", n + "Anzeige " + b.Page.ScanText.Title);
                    b.Page.PressBand("Alle");
                    Check(Wait(() => !b.Live.Scanning), n + "andere Auswahl beendet den Suchlauf");
                }
            }
        }

        /// <summary>Senden: Beim Suchen wird nur beendet, im Halten geht es auf dem gehaltenen Kanal; sendet das Gerät von selbst, hört der Suchlauf auf.</summary>
        private static void Transmit()
        {
            TxGuard.SetCallsign("DG1MLK");
            using (var b = new Bench(RigProfiles.Ic7110))
            {
                b.Page.StartScan();
                Check(Wait(() => b.All.Length > 2), "Senden: sucht");
                var r = b.Live.TransmitAsync(TxJob.Voice());
                Check(Wait(() => r.IsCompleted) && !b.Live.Scanning && !b.Civ.Written.Any(w => w.StartsWith("1C 00 01")), "beim Suchen wird nicht gesendet, nur beendet");
                b.Page.StartScan();
                Check(Wait(() => b.All.Count(s => s.Active) > 5), "zweiter Suchlauf");
                b.Civ.Transmitting = true;
                Check(Wait(() => !b.Last.Active), "Mikrofontaste am Gerät beendet den Suchlauf");
                b.Civ.Transmitting = false;
                b.Page.StartScan();
                Check(b.Live.Scanning && b.Page.StopScan() == false, "Esc ohne angezeigten Suchlauf tut nichts");
                b.Page.ShowScan(b.Last);
                Check(b.Page.StopScan() && !b.Live.Scanning && b.Last.Ended == null, "Stopp");
            }
        }

        private static void Refused()
        {
            using (var b = new Bench(RigProfiles.Ic7110, false))
            {
                b.Page.StartScan();
                Check(Wait(() => b.Last is { Active: false }) && b.Last.Ended != null, "Gerät ohne Abfrage der Rauschsperre: Meldung statt blindem Weiterschalten");
            }
            using (var b = new Bench(RigProfiles.Ic7110))
            {
                foreach (var k in b.Civ.Memories.Keys.ToList()) b.Civ.Memories[k] = b.Civ.MakeMemory(50000000, CivMode.Fm, "neu");
                b.Page.StartScan();
                Check(Wait(() => b.Last is { Active: false }) && b.Last.Ended == L.T("Die Kanäle am Gerät passen nicht zur Liste. Bitte neu lesen."), "veraltete Liste: " + b.Last.Ended);
            }
        }
    }
}
