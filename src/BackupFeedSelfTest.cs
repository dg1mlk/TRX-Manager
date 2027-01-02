using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Lesen mit sofortiger Anzeige: Zwischenstand gleich Endstand, Abbruch gekennzeichnet und gesperrt, volle Gruppen verkürzen das Lesen.</summary>
    public static class BackupFeedSelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  Lesen mit Anzeige FEHLER: " + what); }
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            try
            {
                Icom();
                FullGroups();
                Quick();
                Others();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Lesen mit Anzeige FEHLER: " + ex); }
            o.WriteLine("Lesen mit Anzeige " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static IcomBackup Ic7110(SimulatedCivRadio sim, Func<bool> cancel = null)
        {
            return new IcomBackup(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110, s => { }, cancel);
        }

        /// <summary>Alles, was geliefert wurde, muss dem Ergebnis entsprechen (Reihenfolge eingeschlossen).</summary>
        private static void Same(BackupData d, BackupFeedUpdate u, string rig)
        {
            Check(u.Menus.Select(m => m.Key + m.Value).SequenceEqual(d.Menus.Select(m => m.Key + m.Value)) && u.Memories.SequenceEqual(d.Memories), rig + ": Anzeige und Ergebnis verschieden");
            Check(u.Gaps.Count == d.MenuGaps.Count && u.Gaps.All(g => d.MenuGaps[g.Key] == g.Value), rig + ": Lücken");
            Check(u.MenuTotal > 0 && u.MenuDone == u.MenuTotal && u.Menus.Count + u.Gaps.Count == u.MenuTotal, rig + ": Menüzähler " + u.MenuDone + "/" + u.MenuTotal);
            Check(u.MemoryTotal > 0 && u.MemoryDone == u.MemoryTotal && u.MemoryCount == d.Memories.Count, rig + ": Kanalzähler " + u.MemoryDone + "/" + u.MemoryTotal);
        }

        private static void Icom()
        {
            var ib = Ic7110(new SimulatedCivRadio(0xBA, 4, true));
            var feed = ib.Feed = new BackupFeed();
            Check(feed.Partial(new BackupData()) == null, "Teilstand vor dem Lesen");
            var d = ib.Backup(true, true, (a, b) => { });
            Same(d, feed.Take(), "IC-7110");
            Check(feed.Take().Menus.Count == 0, "Einträge doppelt geliefert");
            Check(!feed.Partial(null).Incomplete, "vollständiges Lesen als unvollständig gekennzeichnet");
            var gaps = RigDataView.ListedGaps(RigProfiles.Ic7110, d);
            Check(gaps.Count > 0 && gaps.Values.All(g => g == MenuGap.Refused) && RigProfiles.Ic7110.Menus.Items.All(i => d.Menus.ContainsKey(i.Key) != gaps.ContainsKey(i.Key)), "fehlende Menüpunkte nicht vollständig benannt");
            Check(d.NoAnswer == 0, "abgelehnte Menüpunkte als fehlende Antwort gezählt");

            // Abbruch mitten in den Kanälen: Menüs vollständig, Kanäle unvollständig
            int asked = 0;
            ib = Ic7110(new SimulatedCivRadio(0xBA, 4, true), () => ++asked > ib.MenuLast + 300);
            feed = ib.Feed = new BackupFeed();
            Canceled(() => ib.Backup(true, true, (a, b) => { }));
            var part = feed.Partial(null);
            Check(!part.MenusIncomplete && part.MemoriesIncomplete && part.Incomplete && part.Menus.Count == d.Menus.Count && part.Memories.Count == 2, "Teilstand nach Abbruch: " + part.Menus.Count + "/" + part.Memories.Count);
            string file = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N") + ".json");
            bool refused = false;
            try { part.Save(file); } catch (InvalidOperationException) { refused = true; }
            Check(refused && !File.Exists(file), "unvollständiger Stand gespeichert");
            refused = false;
            try { new BackupService(RigProfiles.Ic7110, null, s => { }, (a, b) => { }).Write(null, new BackupRequest { Menus = true, Data = part }, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "unvollständiger Stand zurückgeschrieben");

            // Abbruch in den Menüs: Die Kanäle kamen nicht an die Reihe und behalten den früheren Stand (auch dessen Kennzeichnung)
            asked = 0;
            ib = Ic7110(new SimulatedCivRadio(0xBA, 4, true), () => ++asked > 20);
            feed = ib.Feed = new BackupFeed();
            Canceled(() => ib.Backup(true, true, (a, b) => { }));
            var next = feed.Partial(part);
            Check(next.MenusIncomplete && next.MemoriesIncomplete && next.Memories == part.Memories && feed.Take().MenuDone == 20, "Teilstand nach Abbruch in den Menüs");
            var keep = new BackupData(); keep.KeepMemories(part);
            Check(keep.Incomplete && !keep.MenusIncomplete, "Kennzeichnung beim Übernehmen verloren");
        }

        private static void Canceled(Action read)
        {
            bool c = false;
            try { read(); } catch (OperationCanceledException) { c = true; }
            Check(c, "nicht abgebrochen");
        }

        /// <summary>„Schnell lesen“: nur bekannte Gruppen und Anrufkanäle, Gelöschtes verschwindet, nie als Sicherung oder zum Zurückschreiben brauchbar.</summary>
        private static void Quick()
        {
            var keepRig = RigProfiles.Current;
            RigProfiles.Current = RigProfiles.Ic7110;
            string file = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var sim = new SimulatedCivRadio(0xBA, 4, true);
                sim.Memories["01000002"] = sim.MakeMemory(433500000, CivMode.Fm, "Anruf");
                var full = Ic7110(sim).Backup(false, true, (a, b) => { });
                var first = LastChannels.From(full, RigProfiles.Ic7110);
                Check(!full.Incomplete && first.Groups.SequenceEqual(new[] { 0, 2, 99 }) && first.FullRead == "", "bekannte Gruppen: " + string.Join(" ", first.Groups));
                first.Save(file);
                // Stand einer früheren Version nennt die Gruppen nicht
                File.WriteAllText(file, File.ReadAllText(file).Replace("\"Groups\"", "\"Alt\""));
                first = LastChannels.Load(file, RigProfiles.Ic7110);
                Check(first != null && first.Groups.SequenceEqual(new[] { 0, 2, 99 }), "Gruppen aus einem Stand ohne diese Angabe");

                // Am Gerät: einen Kanal gelöscht (Gruppe 99 ist jetzt leer), einen in bekannter und einen in neuer Gruppe angelegt
                sim.Memories.Remove("00990099");
                sim.Memories["00020006"] = sim.MakeMemory(145600000, CivMode.Fm, "neu");
                sim.Memories["00500000"] = sim.MakeMemory(145700000, CivMode.Fm, "fremd");
                int asked = 0;
                var ib = Ic7110(sim, () => { asked++; return false; });
                ib.OnlyGroups = first.Groups;
                var feed = ib.Feed = new BackupFeed();
                var d = ib.Backup(false, true, (a, b) => { });
                Check(asked == 304 && feed.Take() is { MemoryDone: 304, MemoryTotal: 304 }, "Schnell lesen: " + asked + " Plätze");
                Check(d.Memories.Select(m => m.Channel).SequenceEqual(new[] { "00-01", "02-05", "02-06", "100-02" }), "Schnell lesen: " + string.Join(" ", d.Memories.Select(m => m.Channel)));
                Check(d.QuickRead && d.MemoriesIncomplete && feed.Partial(null) is { QuickRead: true, MemoriesIncomplete: true }, "Schnell lesen: als unvollständig gekennzeichnet");
                bool refused = false;
                try { d.Save(file + ".x"); } catch (InvalidOperationException) { refused = true; }
                Check(refused && !File.Exists(file + ".x"), "Schnell lesen: als Sicherung gespeichert");
                refused = false;
                try { new BackupService(RigProfiles.Ic7110, null, s => { }, (a, b) => { }).Write(null, new BackupRequest { Memories = true, Data = d }, null); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "Schnell lesen: zurückgeschrieben");
                var kept = new BackupData(); kept.KeepMemories(d);
                Check(kept.QuickRead && kept.Incomplete, "Schnell lesen: Kennzeichnung beim Übernehmen verloren");

                Check(LastChannels.From(d, RigProfiles.Ic7110) == null, "Schnell lesen ohne früheren Stand gemerkt");
                var next = LastChannels.From(d, RigProfiles.Ic7110, first);
                next.Save(file);
                next = LastChannels.Load(file, RigProfiles.Ic7110);
                Check(next.Channels.Count == 4 && next.Groups.SequenceEqual(new[] { 0, 2, 99 }) && next.FullRead == full.Created && next.Note == L.F("Schnell gelesen am {0}", LastChannels.Date(d.Created)), "Schnell lesen: gemerkter Stand, " + next.Note);

                // Abbruch: kein neuer Stand
                asked = 0;
                ib = Ic7110(sim, () => ++asked > 150);
                ib.OnlyGroups = first.Groups;
                feed = ib.Feed = new BackupFeed();
                Canceled(() => ib.Backup(false, true, (a, b) => { }));
                var part = feed.Partial(null);
                Check(part is { QuickRead: false, MemoriesIncomplete: true } && LastChannels.From(part, RigProfiles.Ic7110, first) == null, "Schnell lesen abgebrochen");
            }
            finally { RigProfiles.Current = keepRig; File.Delete(file); }
        }

        /// <summary>500 Kanäle in den Gruppen gefunden: Rest überspringen, Anrufkanäle trotzdem lesen. Bei 499 wird bis zum Ende gesucht.</summary>
        private static void FullGroups()
        {
            for (int n = IcomBackup.GroupChannelsMax - 1; n <= IcomBackup.GroupChannelsMax; n++)
            {
                var sim = new SimulatedCivRadio(0xBA, 4, true);
                sim.Memories.Clear();
                for (int i = 0; i < n - 1; i++) sim.Memories[IcomBackup.ToHex(Bcd.ToBcd(i / 50, 2)) + IcomBackup.ToHex(Bcd.ToBcd(i % 50, 2))] = sim.MakeMemory(145500000, CivMode.Fm, "K" + i);
                bool full = n == IcomBackup.GroupChannelsMax;
                sim.Memories[full ? "00200000" : "00990099"] = sim.MakeMemory(433500000, CivMode.Fm, "letzter");
                sim.Memories["01000003"] = sim.MakeMemory(433500000, CivMode.Fm, "Anruf");
                int asked = 0;
                var ib = Ic7110(sim, () => { asked++; return false; });
                var feed = ib.Feed = new BackupFeed();
                int done = 0, total = 0;
                var d = ib.Backup(false, true, (a, b) => { done = a; total = b; });
                var u = feed.Take();
                Check(d.Memories.Count == n + 1 && d.Memories.Any(m => m.Name == "letzter") && d.Memories.Last().Channel == "100-03", n + " Kanäle: " + d.Memories.Count);
                Check(done == total && u.MemoryDone == u.MemoryTotal && !feed.Partial(null).Incomplete, n + " Kanäle: Zähler");
                Check(full ? asked < 3000 : asked > 10000, n + " Kanäle: " + asked + " Abfragen");
            }
        }

        private static void Others()
        {
            var kb = new KenwoodBackup(new KenwoodCatBridge(new SimulatedKenwoodRadio(), RigProfiles.Ts590s), RigProfiles.Ts590s, s => { });
            var feed = kb.Feed = new BackupFeed();
            Same(kb.Backup(true, true, (a, b) => { }), feed.Take(), "TS-590S");
            using (var radio = new Ft991a(new SimulatedRadio(), s => { }))
            {
                radio.Connect();
                feed = radio.Feed = new BackupFeed();
                Same(radio.Backup(true, true, (a, b) => { }), feed.Take(), "FT-991A");
            }
        }
    }
}
