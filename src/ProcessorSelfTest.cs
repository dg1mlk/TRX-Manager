// Selbsttest: Sprachprozessor (Befehle, Betriebsarten) und die Tasten mit Pfeil in der Leiste oben. Nur simulierte Geräte.
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    internal static class ProcessorSelfTest
    {
        internal static bool Run(TextWriter output)
        {
            var rig = RigProfiles.Current;
            var controller = LiveFuncStrip.Controller;
            try
            {
                Commands();
                Modes();
                if (OperatingSystem.IsWindows()) Bar();
                output.WriteLine("Sprachprozessor: Befehle, Betriebsarten, Taste mit Pfeil OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Sprachprozessor: FEHLER " + ex); return false; }
            finally { RigProfiles.Current = rig; LiveFuncStrip.Controller = controller; }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        private static void Commands()
        {
            var level = RigProfiles.Ic7110.LiveFuncs.First(f => f.Key == "PROCL");
            Check(level.Display("000") == "0" && level.Display("128") == "5" && level.Display("255") == "10" && level.Next(128, 1) is var six && level.Display(six.ToString()) == "6", "IC-7110: COMP 0 bis 10");

            var icom = new SimulatedCivRadio(RigProfiles.Ic7110.Address, 4, true);
            using (var r = new Ft991a(new CivCatBridge(icom, RigProfiles.Ic7110), s => { }, RigProfiles.Ic7110))
            {
                r.SendCommand("PR01;"); r.SendCommand("PL255;");
                Check(icom.Written.Contains("16 44 01") && icom.Written.Contains("14 0E 02 55") && r.QueryFast("PR0;", "PR0") == "PR01;" && r.QueryFast("PL;", "PL") == "PL255;", "IC-7110: 16 44 und 14 0E");
            }
            // TS-590S: nur der Eingangspegel ändert sich, der Ausgangspegel bleibt
            var kenwood = new SimulatedKenwoodRadio();
            using (var r = new Ft991a(new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s))
            {
                Check(r.QueryFast("PL;", "PL") == "PL050;", "TS-590S: Pegel lesen");
                r.SendCommand("PR01;"); r.SendCommand("PL080;");
                Check(kenwood.Written.Contains("PR1") && kenwood.Written.Contains("PL080070") && r.QueryFast("PL;", "PL") == "PL080;", "TS-590S: PR und PL");
            }
        }

        private static void Modes()
        {
            RigProfile icom = RigProfiles.Ic7110, yaesu = RigProfiles.Ft991a, kenwood = RigProfiles.Ts590s;
            foreach (var rig in new[] { icom, yaesu, kenwood, RigProfiles.Ic910h })
                Check(rig.ShowsProcessor('1', false) && rig.ShowsProcessor('2', false) && !rig.ShowsProcessor('3', true) && !rig.ShowsProcessor('C', false) && !rig.ShowsProcessor('0', true), rig.Name + ": nur in SSB");
            Check(!icom.ShowsProcessor('C', true) && yaesu.ShowsProcessor('C', true) && kenwood.ShowsProcessor('C', true), "Im Datenmodus nur, wenn er dort an sein kann und an ist");
            Check(kenwood.ShowsProcessor('4', false) && kenwood.ShowsProcessor('5', false) && !icom.ShowsProcessor('4', true), "FM und AM nur beim TS-590S");
        }

        private static void Bar()
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                using var form = new Form { Font = new System.Drawing.Font("Segoe UI", 9.5f), ClientSize = new System.Drawing.Size(1480, 300) };
                using var bar = new ReceiverBar();
                form.Controls.Add(bar);
                form.CreateControl();
                bar.Demo();
                form.PerformLayout();
                var strips = bar.Controls.OfType<LiveFuncStrip>().ToArray();
                var button = strips[1].ControlsOf("PROC").OfType<SplitButton>().SingleOrDefault();
                Check((button != null) == rig.CanTransmit, rig.Name + ": Taste für den Sprachprozessor");
                var noise = strips[0].ControlsOf("NB").Single();
                Check(noise is SplitButton == rig.LiveFuncs.Any(f => f.Key == "NBL"), rig.Name + ": NB mit Pfeil nur, wenn es eine Stufe gibt");
                if (button == null) continue;

                int before = strips[1].Width;
                bar.SetMode('3', false); form.PerformLayout();
                Check(strips[1].Width == before && !bar.ShowsProcessor, rig.Name + ": in CW sichtbar");
                bar.SetMode('2', false); form.PerformLayout();
                Check(bar.ShowsProcessor && button.Right <= strips[1].Width && bar.Height < 50, rig.Name + ": in USB nicht da oder nicht in einer Zeile");
                bar.SetMode('C', true);
                Check(bar.ShowsProcessor, rig.Name + ": Leiste springt beim Senden");

                // Pfeil und Abrutschen schalten nichts, nur ein ganzer Klick links
                int toggled = 0, opened = 0;
                button.Click += (s, e) => toggled++;
                button.ArrowClick += () => opened++;
                int left = 5, arrow = button.Width - 5;
                button.Press(arrow, arrow);
                Check(toggled == 0 && opened == 1 && strips[1].Popup != null, rig.Name + ": Pfeil öffnet nicht oder schaltet um");
                Check(form.ClientRectangle.Contains(strips[1].Popup!.Bounds), rig.Name + ": Regler ragt aus dem Fenster");
                var sent = 0;
                strips[1].Popup!.Slider.Changing += _ => sent++;
                strips[1].Popup!.Slider.StepKey(1);
                var func = rig.LiveFuncs.First(f => f.Key == "PROCL");
                string next = func.Display(func.Next(int.Parse(func.SimDefault), 1).ToString());
                Check(sent == 1 && button.Text == rig.LiveFuncs.First(f => f.Key == "PROC").Label + " " + next, rig.Name + ": Taste zeigt den neuen Pegel nicht: " + button.Text);
                button.Press(arrow, left); button.Press(left, arrow);
                Check(toggled == 0 && opened == 1, rig.Name + ": über die Grenze gerutscht");
                button.Press(arrow, arrow);
                Check(strips[1].Popup == null && opened == 2, rig.Name + ": zweiter Klick schließt nicht");
                button.Press(left, left);
                Check(toggled == 1 && strips[1].Popup == null, rig.Name + ": Klick links schaltet nicht");

                button.Press(arrow, arrow);
                bar.SetMode('3', false);
                Check(!bar.ShowsProcessor && strips[1].Popup == null, rig.Name + ": Regler bleibt in CW offen");
            }
        }
    }
}
