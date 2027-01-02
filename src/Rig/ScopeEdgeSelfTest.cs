#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Feste Bereiche im Band-Scope (IC-7110): Grenzen No.4 nur nach Klick, merken, zurückstellen; Marken und Tasten.</summary>
    public static class ScopeEdgeSelfTest
    {
        private static TextWriter o = TextWriter.Null;
        private static bool ok;

        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Scope-Grenzen FEHLER: " + what); } }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            string file = Path.Combine(Path.GetTempPath(), "trx-grenzen-" + Guid.NewGuid().ToString("N") + ".txt");
            try { RigProfiles.Current = RigProfiles.Ic7110; Table(); Radio(file); Panel(); }
            catch (Exception ex) { ok = false; o.WriteLine("  Scope-Grenzen FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; try { File.Delete(file); } catch (IOException) { } }
            o.WriteLine("Feste Bereiche im Band-Scope: Relais, Breite, Grenzen, Marken, zurückstellen " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Table()
        {
            var rig = RigProfiles.Ic7110;
            var all = ScopeEdges.For(rig);
            Check(all.Count == 17 && all[0].Key == "0209" && all[16] == new ScopeEdgeRange("0273", 400000000, 470000000) && all[15] == new ScopeEdgeRange("0269", 137000000, 200000000), "Bereiche");
            Check(all.All(r => rig.Menus.Find(r.Key) is { Name: "No.4", Kind: "kanten" }), "nicht überall No.4");
            Check(MenuSwitch.Find(rig, "0269")?.Factory == "0000440100204401" && MenuSwitch.Find(rig, "0266") == null, "Werkswert 2 m oder No.1 freigegeben");
            Check(RigProfiles.All.Where(r => r != rig).All(r => ScopeEdges.For(r).Count == 0 && r.MenuSwitches.All(s => s.Factory == null || s.Factory.Length == 2)), "andere Geräte");
            foreach (var r in RelayRange.All) Check(ScopeEdges.Valid(ScopeEdges.At(rig, r.LowHz)!, r.LowHz, r.HighHz), "Relaisbereich ungültig: " + r);
            foreach (var r in all)
                foreach (int w in RelayRange.Widths)
                    foreach (long hz in new[] { r.LowHz, r.HighHz, (r.LowHz + r.HighHz) / 2 + 1230 })
                    {
                        var e = ScopeEdges.Around(r, hz, w);
                        Check(ScopeEdges.Valid(r, e.LowHz, e.HighHz) && hz >= e.LowHz && hz <= e.HighHz, r.Key + " Breite " + w + " um " + hz + ": " + e);
                    }
            Check(ScopeEdges.Around(all[15], 145600000, 200000) == (145500000, 145700000), "runde Grenzen");
            Check(!MenuSwitch.Valid(rig, "0269", ScopeEdges.Raw(144000000, 145001000)) && !MenuSwitch.Valid(rig, "0269", ScopeEdges.Raw(438540000, 439450000)) && !MenuSwitch.Valid(rig, "0269", "04"), "ungültige Grenzen angenommen");
            using var d = new ScopeEdgeDialog(all[15], 145560000, 145800000);
            Check(d.Type("145,2", "145.8") && d.LowHz == 145200000 && d.HighHz == 145800000 && !d.Type("145,8", "145,2") && !d.Type("144", "145,5") && !d.Type("430", "430,5") && !d.Type("", "x"), "Eingabe der Grenzen");
        }

        private static void Radio(string file)
        {
            var rig = RigProfiles.Ic7110;
            var sim = new SimulatedCivRadio(0xBA, 4, true);
            var own = new byte[] { 0x00, 0x20, 0x45, 0x01, 0x00, 0x40, 0x45, 0x01 }; // eigene Grenzen in No.4, nicht Werk
            sim.Menus[269] = own;
            LiveController Live() => new(() => new CivCatBridge(sim, rig), s => { }, rig) { EdgeNumbers = new ScopeEdgeNumbers(file, rig.Id) };
            string[] Sent(string start) => sim.Written.ToArray().Where(w => w.StartsWith(start, StringComparison.Ordinal)).ToArray();
            bool Wait(Func<bool> f) => SpinWait.SpinUntil(f, 5000);
            var range = ScopeEdges.At(rig, 145600000)!;
            var relays = RelayRange.At(145600000)!;
            string wanted = ScopeEdges.Raw(relays.LowHz, relays.HighHz);
            byte[] Civ(params byte[] p) => CivFrame.Build(rig.Address, 0xE0, p);
            Check(!TxGuard.AllowCiv(Civ(new byte[] { 0x1A, 0x05, 0x02, 0x69 }.Concat(own).ToArray())) && !TxGuard.AllowCiv(Civ(new byte[] { 0x27, 0x1E, 0x16, 0x04 }.Concat(new byte[10]).ToArray()))
                && !TxGuard.AllowCiv(Civ(0x27, 0x16, 0x00, 0x05)) && TxGuard.AllowCiv(Civ(0x27, 0x16, 0x00, 0x04)), "Sperre ohne Klick");

            var live = Live();
            var control = new RigControl(() => live);
            live.Start();
            try
            {
                Check(Wait(() => live.AcceptsCommands), "keine Verbindung");
                control.ReadMenus(new[] { "0269" });
                live.Enqueue("ZI2;", "Nummer"); // der Nutzer hat No.2 gewählt
                live.ShowFixed(range, relays.LowHz, relays.HighHz);
                Check(Wait(() => Sent("27 14 00 01").Length == 1), "FIX nicht eingeschaltet");
                Check(Convert.ToHexString(sim.Menus[269]) == wanted && Sent("1A 05").Length == 1 && Sent("27 16 00 04").Length == 1, "No.4 gesetzt und gewählt: " + string.Join(" | ", Sent("1A 05")));
                Check(live.MenuChanges.Entries is [{ Key: "0269" } e] && e.Before == Convert.ToHexString(own) && e.Now == wanted, "vorherige Grenzen nicht gemerkt");
                Check(new ScopeEdgeNumbers(file, rig.Id).Get("0269") == 2 && new ScopeEdgeNumbers(file, "andere").Get("0269") == null, "Nummer nicht dauerhaft gemerkt");
                live.ShowFixed(range, 145000000, 146000000);
                Check(Wait(() => Sent("27 14 00 01").Length == 2) && live.MenuChanges.Entries[0].Before == Convert.ToHexString(own) && live.EdgeNumbers.Get("0269") == 2, "zweiter Ausschnitt verdrängt den ersten Wert");
                live.LeaveFixed(range, false);
                Check(Wait(() => Sent("27 14 00 00").Length == 1) && Sent("27 16 00 02").Length == 2 && live.EdgeNumbers.Get("0269") == null, "CENT: eigene Nummer nicht zurück");
                live.LeaveFixed(range, true);
                Check(Wait(() => Sent("27 14 00 01").Length == 3) && Sent("27 16").Length == 3, "FIX mit eigenen Grenzen ändert die Nummer");
                var changed = Convert.FromHexString(ScopeEdges.Raw(144300000, 144400000)); // inzwischen am Gerät selbst verstellt
                sim.Menus[269] = changed;
                live.ShowFixed(range, relays.LowHz, relays.HighHz);
                Check(Wait(() => Sent("27 14 00 01").Length == 4) && live.MenuChanges.Entries[0].Before == Convert.ToHexString(changed), "am Gerät geänderte Grenzen nicht als Ausgangswert gemerkt");
                own = changed;
                control.SetMenu("0269", live.MenuChanges.Entries[0].Before);
                Check(Wait(() => live.MenuChanges.Entries.Count == 0) && sim.Menus[269].SequenceEqual(own), "Grenzen nicht zurückgestellt");

                int writes = Sent("1A 05").Length, fixes = Sent("27 14").Length;
                sim.Menus.Remove(269); // nicht lesbar: nichts ändern, nichts umschalten
                live.ShowFixed(range, relays.LowHz, relays.HighHz);
                Thread.Sleep(400);
                Check(Sent("1A 05").Length == writes && Sent("27 14").Length == fixes && live.MenuChanges.Entries.Count == 0, "geschrieben, ohne den alten Wert zu kennen");
                sim.Menus[269] = own;
                sim.Transmitting = true;
                live.ShowFixed(range, relays.LowHz, relays.HighHz);
                Thread.Sleep(400);
                Check(Sent("1A 05").Length == writes && Sent("27 14").Length == fixes, "beim Senden geändert");
                sim.Transmitting = false;
            }
            finally { live.Stop(); }
        }

        private static void Panel()
        {
            using var p = new BandScopePanel(() => null, new ScopeReferenceStore(null, "x")) { Width = Px(1100) };
            p.MarkerHz = 145600000;
            p.SetChannels(new[] { new MemItem { Key = "00-01", Label = "00-01", Name = "Relais", FrequencyHz = 145600000 }, new MemItem { Key = "00-02", Label = "00-02", Name = "", FrequencyHz = 145750000 } });
            string? called = null; long tuned = 0;
            p.RecallRequested += k => called = k; p.TuneRequested += hz => tuned = hz;
            Check(p.Visibles() == "CENT|Relais", "Tasten bei CENT: " + p.Visibles());
            p.Show(new ScopeLine { Mode = 1, LowHz = 145560000, HighHz = 145800000, Data = new byte[475] });
            Check(p.Visibles() == "FIX|*Relais|Grenzen", "Tasten im Relaisbereich: " + p.Visibles());
            p.ClickAt(145600000); Check(called == "00-01" && tuned == 0, "Klick auf die Marke");
            called = null; p.ClickAt(145680000); Check(called == null && Math.Abs(tuned - 145680000) < 1000, "Klick neben die Marken: " + tuned);
            p.Show(new ScopeLine { Mode = 1, LowHz = 145500000, HighHz = 145700000, Data = new byte[475] });
            Check(p.Visibles() == "FIX|Relais|Grenzen|*200k", "Breite 200 kHz: " + p.Visibles());
            p.MarkerHz = 14074000;
            Check(p.Visibles() == "FIX|Grenzen|*200k", "Kurzwelle ohne Relais: " + p.Visibles());
            p.Show(new ScopeLine { Mode = 0, LowHz = 14049000, HighHz = 14099000, Data = new byte[475] });
            Check(p.Visibles() == "CENT", "zurück bei CENT: " + p.Visibles());
            called = null; tuned = 0; p.MarkerHz = 145600000; p.Show(new ScopeLine { Mode = 0, LowHz = 145575000, HighHz = 145625000, Data = new byte[475] });
            p.ClickAt(145600000); Check(called == null && tuned > 0, "Marken nur bei FIX");
        }
    }
}
