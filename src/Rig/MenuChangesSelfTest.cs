#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Menüeinstellungen per Knopf (Averaging, DATA MOD): schreiben nur auf Befehl, vorherigen Wert dauerhaft merken, zurücksetzen.</summary>
    public static class MenuChangesSelfTest
    {
        private static TextWriter o = TextWriter.Null;
        private static bool ok;

        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Menüänderungen FEHLER: " + what); } }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            string file = Path.Combine(Path.GetTempPath(), "trx-menue-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                Store(file);
                Radio(RigProfiles.Ic7110, new SimulatedCivRadio(0xBA, 4, true), 196, file);
                Radio(RigProfiles.Ic705, new SimulatedCivRadio(0xA4, 4), 178, file);
                Radio(RigProfiles.Ic7300, new SimulatedCivRadio(0x94), 102, file);
                foreach (var rig in RigProfiles.All)
                    foreach (var s in rig.MenuSwitches)
                        Check(rig.Menus.Find(s.Key)?.Kind == "wahl" && (s.Factory == null || MenuSwitch.Valid(rig, s.Key, s.Factory)), rig.Id + " " + s.Key + ": nicht in der Menüliste oder Werkswert ungültig");
                Check(RigProfiles.Ic7110.Menus.Find("0196")?.Name == "Averaging" && RigProfiles.Ic705.Menus.Find("0178")?.Name == "Averaging" && RigProfiles.Ic7300.Menus.Find("0102")!.Name.StartsWith("Averaging"), "Menünummer Averaging");
                Check(RigProfiles.Ft991a.MenuSwitches.Count == 0 && RigProfiles.IcR8500.MenuSwitches.Count == 0 && RigProfiles.IcR8500.LiveFuncs.All(f => f.Key != "SAVG"), "Geräte ohne belegte Menünummer");
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Menüänderungen FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; try { File.Delete(file); } catch (IOException) { } }
            o.WriteLine("Menüänderungen per Knopf: merken, zurücklesen, zurücksetzen (vorher, Werk) " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static string State(MenuChanges c) { return string.Join(" ", c.Entries.Select(e => e.Key + ":" + e.Before + ">" + e.Now)); }

        private static void Store(string file)
        {
            var a = new MenuChanges(file, "A"); var b = new MenuChanges(file, "B");
            a.Observe("0196", "02"); // am Gerät selbst geändert: nicht unsere Änderung
            Check(State(a) == "", "Lesen legt einen Eintrag an");
            a.Record("0196", "00", "01"); b.Record("0196", "03", "02"); a.Record("0196", "01", "02"); a.Record("0128", "01", "05");
            Check(State(a) == "0128:01>05 0196:00>02", "erster Wert bleibt: " + State(a));
            Check(State(new MenuChanges(file, "A")) == State(a) && State(new MenuChanges(file, "B")) == "0196:03>02", "nach Neustart, je Gerät");
            a.Observe("0196", "00");
            Check(State(new MenuChanges(file, "A")) == "0128:01>05" && State(new MenuChanges(file, "B")) == "0196:03>02", "wie vorher: Eintrag entfällt");
        }

        private static void Radio(IcomProfile rig, SimulatedCivRadio sim, int menu, string file)
        {
            string key = menu.ToString("0000"), averaging = "";
            RigProfiles.Current = rig;
            sim.Menus[menu] = new byte[] { 0x02 }; // nicht Werk, damit „vorher“ und „Werk“ verschieden sind
            var live = new LiveController(() => new CivCatBridge(sim, rig), s => { }, rig) { MenuChanges = new MenuChanges(file, rig.Id) };
            live.ValueChanged += (k, v) => { if (k == "SAVG") averaging = v; };
            var control = new RigControl(() => live);
            Func<int> writes = () => sim.Written.ToArray().Count(w => w.StartsWith("1A 05", StringComparison.Ordinal));
            Func<Func<bool>, bool> wait = f => SpinWait.SpinUntil(f, 5000);
            live.Start();
            try
            {
                Check(wait(() => averaging == "02") && writes() == 0 && live.MenuChanges.Entries.Count == 0, rig.Id + ": Averaging lesen, ohne zu schreiben");
                Check(!TxGuard.AllowCiv(CivFrame.Build(rig.Address, 0xE0, new byte[] { 0x1A, 0x05 }.Concat(Bcd.ToBcd(menu, 2)).Concat(new byte[] { 0x01 }).ToArray())), rig.Id + ": Menü ohne Knopf nicht gesperrt");
                Check(!control.SetMenu(key, "04") && !control.SetMenu("0001", "01"), rig.Id + ": unbekannter Wert oder nicht freigegebener Menüpunkt");
                live.Set(rig.LiveFuncs.First(f => f.Key == "SAVG"), "03");
                Check(wait(() => sim.Menus[menu][0] == 3 && State(live.MenuChanges) == key + ":02>03"), rig.Id + ": Knopf: " + State(live.MenuChanges));
                Check(State(new MenuChanges(file, rig.Id)) == key + ":02>03", rig.Id + ": nicht dauerhaft gemerkt");
                string? factory = MenuSwitch.Find(rig, key)!.Factory;
                if (factory != null)
                {
                    control.SetMenu(key, factory);
                    Check(wait(() => sim.Menus[menu][0] == 0 && State(live.MenuChanges) == key + ":02>00"), rig.Id + ": Werkseinstellung");
                }
                control.SetMenu(key, live.MenuChanges.Entries[0].Before);
                Check(wait(() => sim.Menus[menu][0] == 2 && live.MenuChanges.Entries.Count == 0 && averaging == "02"), rig.Id + ": zurück auf vorher");
                Check(writes() == (factory != null ? 3 : 2), rig.Id + ": Schreibbefehle " + writes());
                sim.Menus.Remove(menu); // Gerät antwortet auf diesen Punkt nicht: nichts ändern, nichts merken
                live.Enqueue(MenuSwitch.SetCommand(key, "01"), "Test");
                Thread.Sleep(300);
                Check(writes() == (factory != null ? 3 : 2) && live.MenuChanges.Entries.Count == 0, rig.Id + ": geschrieben, ohne den alten Wert zu kennen");
            }
            finally { live.Stop(); }
        }
    }
}
