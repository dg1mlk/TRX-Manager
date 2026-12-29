#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Filterbandbreite zur digitalen Betriebsart: setzen, zurücklesen, vorherige Werte merken und wieder einstellen.</summary>
    public static class DigitalFilterSelfTest
    {
        private static TextWriter o = TextWriter.Null;
        private static bool ok;

        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Filter digital FEHLER: " + what); } }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            string file = Path.Combine(Path.GetTempPath(), "trx-filter-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                Store(file);
                Icom(RigProfiles.Ic7110, new SimulatedCivRadio(0xBA, 4, true), file);
                Icom(RigProfiles.Ic705, new SimulatedCivRadio(0xA4, 4), file);
                Icom(RigProfiles.Ic7300, new SimulatedCivRadio(0x94), file);
                Yaesu(file);
                Kenwood(file);
                foreach (var rig in RigProfiles.All.Where(r => !(r.Filters is FixedFilters)))
                    foreach (char mode in "123678C")
                        foreach (var decoder in DigitalPresets.Modes.Select(m => m[0]))
                        {
                            int hz = DigitalFilter.WantedHz(decoder, mode), step = hz > 0 && rig.Filters.Group(mode) != null ? DigitalFilter.Step(rig, mode, hz) : 0;
                            Check(step >= 0 && (step == 0 || rig.Filters.Hz(mode, false, step) > 0), rig.Id + " " + decoder + " " + mode + ": Stufe " + step);
                        }
                Check(RigProfiles.IcR8500.Filters is FixedFilters, "IC-R8500: Bandbreite per Befehl");
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Filter digital FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; try { File.Delete(file); } catch (IOException) { } }
            o.WriteLine("Filterbandbreite digital: anpassen, zurücklesen, vorherige Werte zurück " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Store(string file)
        {
            var a = new FilterMemory(file, "A"); var b = new FilterMemory(file, "B");
            Check(a.Auto && !a.Any, "Anfang");
            a.Put("C/1", new FilterMemory.Entry { Restore = "SH011;ZB128128;", Applied = "/34/128128", Hz = 1200 });
            b.Auto = false;
            var again = new FilterMemory(file, "A");
            Check(again.Auto && again.Get("C/1")?.Restore == "SH011;ZB128128;" && again.Get("C/1")!.Hz == 1200 && !new FilterMemory(file, "B").Auto, "nach Neustart, je Gerät");
            a.Remove("C/1");
            Check(!new FilterMemory(file, "A").Any && !new FilterMemory(file, "B").Auto, "Eintrag entfernen");
        }

        /// <summary>Startet den Live-Betrieb; ask(Decoder) wartet auf das Ergebnis, "" = zurück.</summary>
        private static void Live(RigProfile rig, Func<ICatTransport> open, FilterMemory memory, Action<Func<string, FilterOutcome>, LiveController> work)
        {
            RigProfiles.Current = rig;
            using var done = new AutoResetEvent(false);
            FilterResult? last = null;
            bool ready = false;
            var live = new LiveController(open, s => { }, rig) { Filters = memory };
            live.FilterChanged += r => { last = r; done.Set(); };
            live.StatusChanged += s => { if (s.Valid) Volatile.Write(ref ready, true); };
            var control = new RigControl(() => live);
            live.Start();
            try
            {
                Check(SpinWait.SpinUntil(() => Volatile.Read(ref ready), 8000), rig.Id + ": keine Verbindung");
                work(decoder =>
                {
                    Check(control.FitFilter(decoder), rig.Id + ": Auftrag abgelehnt");
                    Check(done.WaitOne(8000), rig.Id + " " + decoder + ": kein Ergebnis");
                    return last?.Outcome ?? FilterOutcome.Failed;
                }, live);
            }
            finally { live.Stop(); }
        }

        private static void Icom(IcomProfile rig, SimulatedCivRadio sim, string file)
        {
            sim.Mode = CivMode.Usb; sim.Data = true; sim.Filter = 1; sim.Width = 16; // 1200 Hz wie beim Gerätetest von DG1MLK
            var memory = new FilterMemory(file, rig.Id);
            string shift = "";
            Live(rig, () => new CivCatBridge(sim, rig), memory, (ask, live) =>
            {
                Func<string> pbt = () => DigitalFilter.Pbt + Bcd.FromBcd(sim.Value("14 07"), 0, 2).ToString("000") + Bcd.FromBcd(sim.Value("14 08"), 0, 2).ToString("000") + ";";
                live.ValueChanged += (k, v) => { if (k == "WIDTH") shift = v; };
                Check(ask("CW") == FilterOutcome.WrongMode && sim.Width == 16 && !memory.Any, rig.Id + ": CW-Filter in USB-D verstellt");
                live.Enqueue(DigitalFilter.Pbt + "150100;", "Test"); // im CAT-Thread wie jeder Befehl
                ask("CW");
                Check(pbt() == DigitalFilter.Pbt + "150100;", rig.Id + ": Twin PBT einzeln: " + pbt());
                Check(ask("FT8") == FilterOutcome.Set && sim.Width == 34 && pbt() == DigitalFilter.Pbt + "128128;" && shift == "34", rig.Id + ": FT8: " + sim.Width + " " + pbt() + " " + shift);
                Check(ask("FT4") == FilterOutcome.Unchanged && ask("WSPR") == FilterOutcome.Set && sim.Width == 28, rig.Id + ": WSPR: " + sim.Width);
                Check(new FilterMemory(file, rig.Id).Any, rig.Id + ": nicht dauerhaft gemerkt");
                var back = ask("");
                Check(back == FilterOutcome.Restored && sim.Width == 16 && pbt() == DigitalFilter.Pbt + "150100;" && !memory.Any, rig.Id + ": zurück: " + back + " " + memory.Any + " " + sim.Width + " " + pbt());
                Check(ask("") == FilterOutcome.NothingStored && sim.Width == 16, rig.Id + ": nichts gemerkt");
                ask("FT8"); sim.Width = 20; ask("FT8"); // von Hand geändert: das ist jetzt der Stand davor
                Check(sim.Width == 34 && ask("") == FilterOutcome.Restored && sim.Width == 20, rig.Id + ": von Hand geändert: " + sim.Width);
                sim.Mode = CivMode.Cw; sim.Data = false; sim.Width = 40;
                Check(ask("CW") == FilterOutcome.Set && sim.Width == 9 && ask("") == FilterOutcome.Restored && sim.Width == 40, rig.Id + ": CW: " + sim.Width);
                sim.Mode = CivMode.Fm;
                Check(ask("AUTO") == FilterOutcome.WrongMode && sim.Width == 40, rig.Id + ": FM");
            });
        }

        private static void Yaesu(string file)
        {
            var sim = new SimulatedRadio { SimMode = 'C' };
            var memory = new FilterMemory(file, "FT991A");
            Live(RigProfiles.Ft991a, () => sim, memory, (ask, live) =>
            {
                Func<string> state = () => "NA0" + sim.LiveValue("NAR") + ";SH0" + sim.LiveValue("WIDTH") + ";IS0" + sim.LiveValue("SHIFT") + ";";
                live.Enqueue("NA01;SH005;IS0+0200;", "Test");
                Check(ask("CW") == FilterOutcome.WrongMode, "FT-991A: CW-Filter in DATA");
                string before = state();
                Check(ask("FT8") == FilterOutcome.Set && state() == "NA00;SH017;IS0+0000;", "FT-991A: FT8: " + state());
                Check(ask("FT8") == FilterOutcome.Unchanged, "FT-991A: schon passend");
                Check(ask("") == FilterOutcome.Restored && state() == before, "FT-991A: zurück: " + state() + " statt " + before);
            });
        }

        private static void Kenwood(string file)
        {
            var sim = new SimulatedKenwoodRadio { Data = false, Sh = 5, Sl = 6 };
            var rig = RigProfiles.Ts590s;
            Live(rig, () => new KenwoodCatBridge(sim, rig), new FilterMemory(file, rig.Id), (ask, live) =>
            {
                Check(ask("FT8") == FilterOutcome.Set && sim.Sl == 3 && sim.Sh > 7, rig.Id + ": FT8 in USB: SH " + sim.Sh + " SL " + sim.Sl);
                Check(ask("") == FilterOutcome.Restored && sim.Sh == 5 && sim.Sl == 6, rig.Id + ": zurück: SH " + sim.Sh + " SL " + sim.Sl);
                sim.Mode = '3'; sim.Fw = 1000; int center = sim.Is;
                Check(ask("CW") == FilterOutcome.Set && sim.Fw == 500 && sim.Is == center, rig.Id + ": CW: " + sim.Fw);
                Check(ask("") == FilterOutcome.Restored && sim.Fw == 1000, rig.Id + ": CW zurück: " + sim.Fw);
            });
        }
    }
}
