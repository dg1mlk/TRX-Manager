// Selbsttest: Auswahl der Betriebsarten je Gerät, FM-N, DV und WFM, Filter mit Breite. Nur simulierte Geräte.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    internal static class ModesSelfTest
    {
        internal static bool Run(TextWriter output)
        {
            var before = RigProfiles.Current;
            try
            {
                foreach (var rig in RigProfiles.All) Choices(rig);
                Lists();
                IcomFm();
                DvAndWfm();
                Kenwood();
                Live();
                if (OperatingSystem.IsWindows()) Page();
                output.WriteLine("Betriebsarten: Auswahl je Gerät, FM-N, DV, WFM, Filter mit Breite OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Betriebsarten: FEHLER " + ex); return false; }
            finally { RigProfiles.Current = before; }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        /// <summary>Jede angebotene Betriebsart lässt sich einstellen, und das Gerät meldet danach genau diese.</summary>
        private static void Choices(RigProfile rig)
        {
            RigProfiles.Current = rig;
            Check(rig.ModeChoices.Distinct().Count() == rig.ModeChoices.Length && rig.ModeChoices.Select(rig.ModeName).Distinct().Count() == rig.ModeChoices.Length, rig.Id + ": Name doppelt");
            using var radio = new Ft991a(rig.CreateSimulation(), _ => { }, rig);
            radio.Connect();
            foreach (string mode in rig.ModeChoices)
            {
                char code = RigControl.ModeCode(mode, 145000000);
                Check(code != '\0' && rig.MapMode(code) == code && MemoryFields.ModeText(code) == mode, rig.Id + ": " + mode + " nicht im Profil");
                radio.SendCommand("FA" + (mode == "WFM" ? 98500000 : 145500000).ToString("000000000") + ";");
                radio.SendCommand("MD0" + code + ";");
                string? got = radio.QueryFast("MD0;", "MD0");
                Check(got == "MD0" + code + ";", rig.Id + ": " + mode + " eingestellt, gemeldet " + got);
            }
        }

        private static void Lists()
        {
            bool Has(RigProfile rig, params string[] modes) => modes.All(rig.ModeChoices.Contains);
            bool Any(RigProfile rig, params string[] modes) => modes.Any(rig.ModeChoices.Contains);
            foreach (var rig in new RigProfile[] { RigProfiles.Ic7110, RigProfiles.Ic705 })
                Check(Has(rig, "DV", "WFM", "FM-N", "DATA-AM") && !Any(rig, "C4FM", "AM-N"), rig.Id + ": Liste");
            Check(Has(RigProfiles.Ic7300, "FM-N", "DATA-AM") && !Any(RigProfiles.Ic7300, "DV", "WFM", "C4FM", "AM-N"), "IC-7300: Liste");
            Check(Has(RigProfiles.Ts590s, "FM-N") && !Any(RigProfiles.Ts590s, "DV", "WFM", "C4FM", "AM-N", "DATA-AM"), "TS-590S: Liste");
            Check(Has(RigProfiles.Ft991a, "C4FM", "AM-N", "FM-N") && !Any(RigProfiles.Ft991a, "DV", "WFM", "DATA-AM"), "FT-991A: Liste");
        }

        private static (SimulatedCivRadio, Ft991a) Icom()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            var sim = new SimulatedCivRadio(RigProfiles.Ic7110.Address, 4, true);
            var radio = new Ft991a(new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            radio.Connect();
            return (sim, radio);
        }

        /// <summary>FM-N sprang auf FM zurück (DG1MLK, 2027-01-02, 2 m und 70 cm).</summary>
        private static void IcomFm()
        {
            var (sim, radio) = Icom();
            using (radio)
            {
                sim.Mode = CivMode.Usb; sim.Data = false; sim.Filter = 3;
                foreach (string fa in new[] { "FA145500000;", "FA433500000;" })
                {
                    radio.SendCommand(fa);
                    radio.SendCommand("MD0B;");
                    Check(sim.Mode == CivMode.Fm && sim.Filter == 2 && radio.ReadIf().Mode == 'B', "FM-N bleibt: " + fa);
                    radio.SendCommand("MD04;");
                    Check(sim.Filter == 1 && radio.ReadIf().Mode == '4', "FM wieder breit: " + fa);
                }
                sim.Filter = 3;
                radio.SendCommand("MD0B;");
                Check(sim.Filter == 3, "FIL3 ist schon schmal und bleibt");
                radio.SendCommand("MD02;");
                Check(sim.Mode == CivMode.Usb && sim.Filter == 3, "nach FM gilt wieder der Filter von vorher");
                sim.Filter = 2; sim.Data = true;
                radio.SendCommand("MD02;");
                Check(!sim.Data && sim.Filter == 2, "Datenmodus aus: Filter bleibt");
            }
        }

        private static void DvAndWfm()
        {
            var (sim, radio) = Icom();
            using (radio)
            {
                sim.Mode = CivMode.Usb; sim.Data = false; sim.Filter = 2; sim.WfmBandOnly = true;
                radio.SendCommand("FA145500000;");
                radio.SendCommand("MD0V;");
                Check(sim.Mode == CivMode.Dv && radio.ReadIf().Mode == 'V' && sim.Written.Contains("06 17"), "DV ohne Filterangabe");
                radio.SendCommand("MD02;");
                Check(sim.Mode == CivMode.Usb && sim.Filter == 2, "Filter nach DV");
                radio.SendCommand("MD0W;");
                Check(sim.Mode == CivMode.Usb, "WFM auf 2 m lehnt das Gerät ab");
                radio.SendCommand("FA098500000;");
                Check(sim.Mode == CivMode.Wfm && radio.ReadIf().Mode == 'W', "WFM mit der neuen Frequenz");
                radio.SendCommand("MD02;"); radio.SendCommand("FA145500000;");
                Check(sim.Mode == CivMode.Usb, "zurück auf 2 m");
                radio.SendCommand("FA098500000;");
                Check(sim.Mode == CivMode.Usb, "WFM wird nicht später von selbst eingestellt");
            }
            // Sendeplan: DV und FM-N brauchen Platz, in WFM wird nicht gesendet, PC-Mikrofon nicht in DV
            TxPlan Plan(char mode, TxJob job) => TxPlan.For(new RadioStatus { Valid = true, Mode = mode, FrequencyHz = 145500000 }, job);
            Check(Plan('V', new TxJob { Name = "TX", Manual = true }).Error == null, "TX in DV");
            Check(Plan('W', new TxJob { Name = "TX", Manual = true }).Error != null, "kein TX in WFM");
            Check(Plan('V', TxJob.PcVoice()).Error != null && Plan('B', TxJob.PcVoice()) is { Error: null, Mode: 'A' }, "PC-Mikrofon: nicht in DV, aus FM-N mit FM-D");
        }

        private static void Kenwood()
        {
            RigProfiles.Current = RigProfiles.Ts590s;
            var sim = new SimulatedKenwoodRadio();
            using var radio = new Ft991a(new KenwoodCatBridge(sim, RigProfiles.Ts590s), _ => { }, RigProfiles.Ts590s);
            radio.Connect();
            radio.SendCommand("FA029600000;"); radio.SendCommand("MD0B;");
            Check(sim.Mode == '4' && sim.FmNarrow && radio.QueryFast("MD0;", "MD0") == "MD0B;", "TS-590S FM-NAR");
            radio.SendCommand("MD04;");
            Check(!sim.FmNarrow && radio.QueryFast("MD0;", "MD0") == "MD04;", "TS-590S FM");
        }

        /// <summary>Filter und Breite stehen im Status, auch wenn sie am Gerät geändert werden.</summary>
        private static void Live()
        {
            var rig = RigProfiles.Ic7110;
            RigProfiles.Current = rig;
            var sim = new SimulatedCivRadio(rig.Address, 4, true) { Mode = CivMode.Usb, Data = false, Filter = 2, Width = 28 };
            RadioStatus? last = null;
            var live = new LiveController(() => new CivCatBridge(sim, rig), _ => { }, rig);
            var control = new RigControl(() => live);
            live.StatusChanged += s => { control.OnStatus(s); Volatile.Write(ref last, s); };
            bool Wait(Func<RadioStatus, bool> ok) => SpinWait.SpinUntil(() => Volatile.Read(ref last) is { Valid: true } s && ok(s), 8000);
            live.Start();
            try
            {
                Check(Wait(s => s.Filter == "2" && s.FilterHz == 2400), "USB FIL2 2,4 kHz: " + last?.Filter + " " + last?.FilterHz);
                sim.Filter = 3; sim.Width = 9;
                Check(Wait(s => s.Filter == "3" && s.FilterHz == 500), "am Gerät auf FIL3 gestellt");
                Check(control.SetMode("FM-N"), "FM-N angenommen");
                Check(Wait(s => s.Mode == 'B' && s.Filter == "2" && s.FilterHz == 0), "FM-N mit FIL2");
                Thread.Sleep(700);
                Check(last is { Mode: 'B' }, "FM-N bleibt im laufenden Betrieb");
            }
            finally { live.Stop(); }
        }

        private static void Page()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            string km = 2.4.ToString("0.#") + " kHz"; // Dezimalzeichen wie eingestellt
            using var page = new LivePage();
            page.ShowStatus(new RadioStatus { Valid = true, Mode = '2', FrequencyHz = 14200000, Filter = "2", FilterHz = 2400 });
            Check(FilterWidth.FilterText('B', "2") == "FIL2 · 10 kHz" && FilterWidth.FilterText('V', "3") == "FIL3 · 7 kHz" && FilterWidth.FilterText('W', "1") == "FIL1 · 200 kHz", "feste Breiten");
            FilterWidth.Remember(new RadioStatus { Valid = true, Mode = '2', Filter = "2", FilterHz = 2400 });
            page.ShowStatus(new RadioStatus { Valid = true, Mode = '2', FrequencyHz = 14200000, Filter = "2", FilterHz = 2400 });
            Check(page.FilterKeys() is [("FIL1", false, true), (var two, true, true), ("FIL3", false, true)] && two == "FIL2 · " + km, "SSB: " + string.Join(", ", page.FilterKeys()));
            page.ShowStatus(new RadioStatus { Valid = true, Mode = 'B', FrequencyHz = 145500000, Filter = "2" });
            Check(page.FilterKeys() is [("FIL1 · 15 kHz", false, true), ("FIL2 · 10 kHz", true, true), ("FIL3 · 7 kHz", false, true)], "FM-N: " + string.Join(", ", page.FilterKeys()));
            page.ShowStatus(new RadioStatus { Valid = true, Mode = 'W', FrequencyHz = 98500000, Filter = "1" });
            Check(page.FilterKeys() is [("FIL1 · 200 kHz", true, true), (_, false, false), (_, false, false)], "WFM: " + string.Join(", ", page.FilterKeys()));
        }
    }
}
