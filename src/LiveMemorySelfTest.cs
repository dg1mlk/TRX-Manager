using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Speicherliste im Live-Betrieb: Anzeige je Gerät, Bandauswahl, Aufruf am (simulierten) Gerät, nichts wird gespeichert.</summary>
    public static class LiveMemorySelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  Speicherliste FEHLER: " + what); }
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            try
            {
                Items();
                Page();
                IcomRecall();
                Rejected();
                ModeFollows();
                OtherRecall();
                LastState();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Speicherliste FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; }
            o.WriteLine("Speicherliste im Live-Betrieb " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static MemoryEntry Entry(string key, string mhz, string label = null) { return new MemoryEntry { Channel = key, Label = label, Frequency = mhz, Mode = "FM", Name = " Test " }; }

        private static void Items()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            var m = MemItem.From(Entry("100-00", "144.300000", "144 C1"));
            Check(m.Key == "100-00" && m.Label == "144 C1" && m.FrequencyHz == 144300000 && m.Name == "Test" && m.Band == "2 m", "Anrufkanal");
            Check(MemItem.From(Entry("00-01", "")) == null && MemItem.From(Entry("00-01", "0")) == null && MemItem.From(Entry(null, "7.1")) == null, "leerer Kanal");
            foreach (var x in new[] { "7.074000=KW", "50.313000=", "98.500000=", "121.500000=", "145.500000=2 m", "156.800000=", "433.500000=70 cm", "446.006250=70 cm", "1296.200000=" })
                Check(MemItem.From(Entry("00-01", x.Split('=')[0])).Band == x.Split('=')[1], "Band " + x);

            Check(RigProfiles.Ic7110.MemoryRecall("00-01") == "MC000001;" && RigProfiles.Ic705.MemoryRecall("100-03") == "MC100003;" && RigProfiles.Ic7110.MemoryRecall("100-04") == null
                && RigProfiles.Ic7110.MemoryRecall("005") == null && RigProfiles.Ic7110.MemoryRecall(null) == null, "Aufruf IC-705/IC-7110");
            Check(RigProfiles.Ic7300.MemoryRecall("100") == "MC100;" && RigProfiles.Ts590s.MemoryRecall("005") == "MC005;" && RigProfiles.Ft991a.MemoryRecall("117") == "MC117;"
                && RigProfiles.IcR8500.MemoryRecall("02-55") == "MC002055;", "Aufruf übrige Geräte");

            RigProfiles.Current = RigProfiles.Ft991a;
            using (var radio = new Ft991a(new SimulatedRadio(), s => { }))
            {
                radio.Connect();
                var d = radio.Backup(false, true, (a, b) => { });
                var items = d.Memories.Select(MemItem.From).Where(x => x != null).ToList();
                Check(items.Count > 0 && items.All(i => i.Key.Length == 3 && i.FrequencyHz > 0), "FT-991A: Kanäle");
            }
        }

        private static void Page()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            using (var page = new LivePage())
            {
                Check(page.ShowsEmptyHint, "leere Liste: Hinweis mit Schaltfläche");
                page.SetMemories(new[] { Entry("100-00", "144.300000"), Entry("99-99", "7.074000"), Entry("00-01", "433.500000"), Entry("00-02", "118.100000") }.Select(MemItem.From));
                Check(page.ListedKeys.SequenceEqual(new[] { "00-01", "00-02", "99-99", "100-00" }), "Reihenfolge " + string.Join(" ", page.ListedKeys));
                Check(!page.ShowsEmptyHint, "Kanäle da: kein Hinweis");
                page.SelectBand("KW");
                Check(page.ListedKeys.SequenceEqual(new[] { "99-99" }), "Bandauswahl KW");
                page.SetMemories(new MemItem[0]);
                page.AddMemories(new[] { MemItem.From(Entry("00-03", "145.500000")), null });
                Check(page.ListedKeys.Length == 0 && page.MemoryHint == L.F("Kein Kanal in diesem Band. Unter „Alle“ stehen {0}.", 1), "Hinweis bei leerem Band");
                page.AddMemories(new[] { MemItem.From(Entry("00-04", "14.060000")) });
                Check(page.ListedKeys.SequenceEqual(new[] { "00-04" }), "Anhängen beim Lesen");
                page.SelectBand("Alle");
                Check(page.ListedKeys.Length == 2, "alle Kanäle");

                // Hervorheben nur, solange die Frequenz zum Kanal passt (das Gerät meldet den Kanal nicht)
                page.ShowStatus(new RadioStatus { Valid = true, State = '1', MemoryKey = "00-04", FrequencyHz = 14060000 });
                Check(page.CurrentKey == "00-04", "Kanal hervorgehoben");
                page.ShowStatus(new RadioStatus { Valid = true, State = '1', MemoryKey = "00-04", FrequencyHz = 7000000 });
                Check(page.CurrentKey == null, "am Gerät weitergedreht: nicht mehr hervorgehoben");
                page.ShowStatus(new RadioStatus { Valid = true, State = '0', MemoryKey = "00-04", FrequencyHz = 14060000 });
                Check(page.CurrentKey == null, "VFO-Betrieb: nichts hervorgehoben");
            }
            Check(LivePage.NextIndex(-1, 1, 5) == 0 && LivePage.NextIndex(-1, -1, 5) == 4 && LivePage.NextIndex(4, 1, 5) == 0 && LivePage.NextIndex(0, -1, 5) == 4 && LivePage.NextIndex(2, 1, 5) == 3, "▲/▼");
        }

        /// <summary>IC-705/IC-7110: Gruppe und Kanal aus der Liste, über den Live-Betrieb bis zum simulierten Gerät.</summary>
        private static void IcomRecall()
        {
            foreach (var rig in new[] { RigProfiles.Ic705, RigProfiles.Ic7110 })
            {
                RigProfiles.Current = rig;
                var sim = new SimulatedCivRadio(rig.Address, 4, rig.IsIc7110);
                sim.Memories["01000002"] = sim.MakeMemory(433500000, CivMode.Fm, "Anruf");
                var before = sim.Memories.ToDictionary(m => m.Key, m => IcomBackup.ToHex(m.Value));
                RadioStatus last = null;
                var log = new List<string>();
                var lc = new LiveController(() => new CivCatBridge(sim, rig), s => { lock (log) log.Add(s); }, rig);
                lc.StatusChanged += s => last = s;
                lc.Start();
                try
                {
                    Check(Wait(() => last != null), rig.Name + ": Live-Betrieb");
                    foreach (var x in new[] { ("02-05", 145500000L), ("100-02", 433500000L), ("99-99", 14060000L), ("00-01", 7074000L) })
                    {
                        lc.Enqueue(rig.MemoryRecall(x.Item1), "Kanal");
                        Check(Wait(() => last.State == '1' && last.MemoryKey == x.Item1 && last.FrequencyHz == x.Item2), rig.Name + ": Kanal " + x.Item1 + " aufrufen, Gerät steht auf " + last.FrequencyHz);
                    }
                    lock (log) Check(log.Count(s => s.StartsWith("✓")) == 4 && !log.Any(s => s.StartsWith("⚠")), rig.Name + ": Bestätigung im Protokoll");
                }
                finally { lc.Stop(); }
                Check(sim.Written.Contains("08 A0 01 00") && sim.Written.Contains("08 00 02"), rig.Name + ": Rahmen 08 A0 und 08");
                Check(!sim.Written.Any(w => w.StartsWith("09") || w.StartsWith("0B") || w.StartsWith("1A 00") || w.StartsWith("1C 00 01"))
                    && sim.Memories.Count == before.Count && sim.Memories.All(m => before[m.Key] == IcomBackup.ToHex(m.Value)), rig.Name + ": Speicher unverändert, nicht gesendet");
            }
            Func<byte[], bool> allow = p => TxGuard.CivBlockReason(p) == null;
            Check(allow(new byte[] { 0x08, 0xA0, 0x01, 0x00 }) && !allow(new byte[] { 0x08, 0x00, 0x01, 0x00 }) && !allow(new byte[] { 0x08, 0xA0, 0x01, 0x00, 0x00 }), "Freigabeliste 08");
        }

        /// <summary>Gerät lehnt ab: Warnung im Protokoll, kein Kanal hervorgehoben, zurück auf VFO geht weiter.</summary>
        private static void Rejected()
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true);
            using (var r = new Ft991a(new CivCatBridge(sim, RigProfiles.Ic7110), s => { }, RigProfiles.Ic7110))
            {
                r.Connect();
                r.SendCommand("MC100002;");
                Check(r.ReadIf().MemoryKey == "100-02", "Anrufkanal gewählt");
                r.SendCommand("CH0;"); r.SendCommand("CH0;");
                Check(r.ReadIf().MemoryKey == "100-00", "▲ bleibt in den Anrufkanälen");
                int n = sim.Written.Count;
                r.SendCommand("MC100004;"); r.SendCommand("MC101000;");
                Check(sim.Written.Count == n, "ungültige Kanäle ohne Busverkehr abgelehnt");
                sim.MemoryGroup = 100; // am Gerät auf Anrufkanäle gestellt: Kanal 50 gibt es dort nicht
                r.SendCommand("MC050;");
                var st = r.ReadIf();
                Check(st.State == '1' && st.MemoryKey == null, "abgelehnter Kanal gilt nicht als aufgerufen");
                r.SendCommand("MA;");
                Check(!sim.MemoryMode && r.ReadIf().State == '0', "zurück auf VFO");
            }
        }

        /// <summary>FT8 (USB-D), dann Klick auf einen FM-Kanal (DG1MLK 2027-01-02): Die Betriebsart kommt vom Kanal und bleibt beim Abstimmen danach.</summary>
        private static void ModeFollows()
        {
            var civ = new SimulatedCivRadio(RigProfiles.Ic7110.Address, 4, true);
            Follow(RigProfiles.Ic7110, () => new CivCatBridge(civ, RigProfiles.Ic7110), "02-05", 145500000, n => civ.LateModeAfterRecall = n);
            var kw = new SimulatedKenwoodRadio();
            Follow(RigProfiles.Ts590s, () => new KenwoodCatBridge(kw, RigProfiles.Ts590s), "020", 29600000, null);
        }

        private static void Follow(RigProfile rig, Func<ICatTransport> port, string key, long hz, Action<int> late)
        {
            RigProfiles.Current = rig;
            RadioStatus last = null;
            var log = new List<string>();
            var lc = new LiveController(() => port(), s => { lock (log) log.Add(s); }, rig);
            var tune = new RigControl(() => lc);
            lc.StatusChanged += s => { last = s; tune.OnStatus(s); };
            string[] Log() { lock (log) return log.ToArray(); }
            bool Logged(string part, int count = 1) => Wait(() => Log().Count(x => x.Contains(part)) >= count);
            void Ft8() { tune.Tune(14074000, "DATA-USB", "FT8", digital: true); Check(Wait(() => last is { FrequencyHz: 14074000, Mode: 'C', State: '0' }), rig.Name + ": FT8 eingestellt"); }
            lc.Start();
            try
            {
                Check(Wait(() => last != null), rig.Name + ": Live-Betrieb");
                Ft8();
                lc.Recall(rig.MemoryRecall(key), "Kanal", hz, "FM");
                Check(Wait(() => last.FrequencyHz == hz && last.Mode == '4' && last.State == '1'), rig.Name + ": Betriebsart vom Kanal, gemeldet " + last.Mode);
                tune.Tune(hz + 25000, null, "Eingabe");
                Check(Wait(() => last.FrequencyHz == hz + 25000 && last.State == '0') && last.Mode == '4', rig.Name + ": Abstimmen nach dem Kanal behält FM, gemeldet " + last.Mode);
                if (late == null) return;

                Ft8();
                Check(!Log().Any(x => x.StartsWith("⚠")), rig.Name + ": ohne Störung keine Warnung");
                late(1);
                lc.Recall(rig.MemoryRecall(key), "Kanal", hz, "FM");
                Check(Logged(L.F("Nach dem Aufruf meldet das Gerät {0}. Der Kanal wird noch einmal aufgerufen.", "145,500 MHz USB-D")) && Wait(() => last.FrequencyHz == hz && last.Mode == '4'), rig.Name + ": alter Befehl kommt zu spät, zweiter Aufruf");
                Check(Wait(() => Log().Last().StartsWith("✓")), rig.Name + ": zweiter Aufruf bestätigt: " + Log().Last());
                late(2);
                lc.Recall(rig.MemoryRecall(key), "Kanal", hz, "FM");
                Check(Logged(L.F("In der Liste steht {0}, das Gerät meldet {1}. Wurde der Kanal am Gerät geändert, bitte die Kanäle neu lesen.", "145,500 MHz FM", "145,500 MHz USB-D")), rig.Name + ": bleibende Abweichung genannt: " + Log().Last());
            }
            finally { lc.Stop(); }
        }

        private static void OtherRecall()
        {
            var r85 = new SimulatedR8500();
            using (var r = new Ft991a(new CivCatBridge(r85, RigProfiles.IcR8500), s => { }, RigProfiles.IcR8500))
            {
                r.Connect();
                r.SendCommand(RigProfiles.IcR8500.MemoryRecall("01-05"));
                var st = r.ReadIf();
                Check(st.MemoryKey == "01-05" && st.State == '1' && st.FrequencyHz == 1296200000 && r.QueryFast("BK0;", "BK0") == "BK001;", "IC-R8500: Bank 01, Kanal 05");
            }
            var ic = new SimulatedCivRadio(0x94);
            using (var r = new Ft991a(new CivCatBridge(ic, RigProfiles.Ic7300), s => { }, RigProfiles.Ic7300))
            {
                r.Connect();
                r.SendCommand(RigProfiles.Ic7300.MemoryRecall("100"));
                Check(r.ReadIf().MemoryKey == "100" && ic.FrequencyHz == 14060000, "IC-7300: P1");
            }
            var kw = new SimulatedKenwoodRadio();
            using (var r = new Ft991a(new KenwoodCatBridge(kw, RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s))
            {
                r.Connect();
                r.SendCommand(RigProfiles.Ts590s.MemoryRecall("005"));
                Check(r.ReadIf().MemoryKey == "005" && r.ReadIf().State == '1', "TS-590S: Kanal 05");
            }
        }

        /// <summary>Zuletzt gelesener Stand: speichern, laden, Zeitangabe, Abbruch, anderes Modell, kaputte Datei, nach dem Schreiben.</summary>
        private static void LastState()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            string file = Path.Combine(Path.GetTempPath(), "trx-kanaele-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Check(LastChannels.Load(file, RigProfiles.Ic7110) == null, "Stand: ohne Datei");
                var data = new BackupData { RadioId = "IC-7110", Created = "2026-12-29T19:30:12", Memories = new List<MemoryEntry> { Entry("00-01", "145.500000"), Entry("100-00", "144.300000", "144 C1") } };
                LastChannels.From(data, RigProfiles.Ic7110).Save(file);
                var last = LastChannels.Load(file, RigProfiles.Ic7110);
                Check(last != null && last.Channels.Count == 2 && last.Channels[1].Key == "100-00" && last.Channels[1].Label == "144 C1" && last.Channels[1].FrequencyHz == 144300000
                    && last.Note == L.F("Zuletzt gelesen am {0}", "29.12.2026, 19:30"), "Stand: speichern und laden");
                Check(LastChannels.Load(file, RigProfiles.Ic705) == null, "Stand: anderes Modell");
                bool refused = false;
                try { BackupFileStore.ReadFile(file); } catch (InvalidDataException) { refused = true; }
                Check(refused, "Stand: lässt sich nicht als Sicherung öffnen");

                using (var page = new LivePage())
                {
                    page.ShowRemembered(last);
                    Check(page.ShowsRemembered && page.ListedKeys.Length == 2 && page.MemoryHint.StartsWith(last.Note), "Stand: Anzeige mit Zeitangabe");
                    page.SelectBand("KW");
                    Check(page.MemoryHint.StartsWith(last.Note), "Stand: Zeitangabe auch bei leerem Band");
                    page.SetMemories(data.Memories.Select(MemItem.From));
                    Check(!page.ShowsRemembered && !page.MemoryHint.Contains(last.Note), "Stand: frisch gelesen ohne Zeitangabe");
                    page.ShowRemembered(null);
                    Check(!page.ShowsRemembered && page.MemoryHint == L.T("Noch keine Kanäle – „Aus Gerät lesen“ oder eine Sicherung öffnen."), "Stand: keiner gemerkt");
                }

                data.NoAnswer = 5;
                data.MenuGaps = new Dictionary<string, MenuGap> { ["0001"] = MenuGap.NoAnswer, ["0002"] = MenuGap.NoAnswer, ["0003"] = MenuGap.Refused };
                Check(LastChannels.From(data, RigProfiles.Ic7110).Missing == 3, "Stand: Kanäle ohne Antwort");
                data.MemoriesIncomplete = true;
                Check(LastChannels.From(data, RigProfiles.Ic7110) == null, "Stand: abgebrochenes Lesen");

                var written = LastChannels.AfterWrite(data, new BackupData { Memories = new List<MemoryEntry> { Entry("00-01", "433.500000"), Entry("00-07", "7.100000") } });
                Check(written.Memories.Count == 3 && written.Memories.Single(m => m.Channel == "00-01").Frequency == "433.500000" && written.Created == data.Created, "Stand: nach dem Schreiben");

                File.WriteAllText(file, "{ kaputt");
                Check(LastChannels.Load(file, RigProfiles.Ic7110) == null, "Stand: kaputte Datei");
            }
            finally { File.Delete(file); }
        }

        private static bool Wait(Func<bool> c) { for (int i = 0; i < 200 && !c(); i++) Thread.Sleep(25); return c(); }
    }
}
