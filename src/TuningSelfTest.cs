#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Abstimmzeile im Live-Reiter: Band und Betriebsart mit echten Mausklicks in der aufgeklappten Liste wählen, simulierter IC-7110.</summary>
    public static class TuningSelfTest
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ComboInfo { public int Size, L1, T1, R1, B1, L2, T2, R2, B2, State; public IntPtr Combo, Item, List; }
        [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr combo, ref ComboInfo info);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        private static TextWriter o = TextWriter.Null;
        private static bool ok;
        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Abstimmzeile FEHLER: " + what); } }

        private static bool Wait(Func<bool> done, int ms = 8000)
        {
            var d = Deadline.After(ms);
            while (!done() && !d.Passed) { Application.DoEvents(); Thread.Sleep(5); }
            return done();
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keep = RigProfiles.Current;
            bool save = TuningPanel.NoSave;
            try
            {
                TuningPanel.NoSave = true;
                if (OperatingSystem.IsWindows()) { Bands(); Pick(); }
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Abstimmzeile FEHLER: " + ex); }
            finally { RigProfiles.Current = keep; TuningPanel.NoSave = save; }
            o.WriteLine("Abstimmzeile im Live-Reiter " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        /// <summary>Zur Wahl stehen nur Bänder, die das Gerät empfängt.</summary>
        private static void Bands()
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                using var panel = new TuningPanel(new RigControl(() => null));
                Check(panel.BandPick.Items.Count > 0 && panel.BandPick.Items.Cast<string>().All(n => rig.InRxRange(HamBand.All.First(b => b.Name == n).DefaultHz)), rig.Id + ": Bänder " + string.Join(", ", panel.BandPick.Items.Cast<string>()));
            }
        }

        /// <summary>Aufklappen, mit der Maus auf den Eintrag zeigen und klicken; zwischen Drücken und Loslassen und danach meldet sich das Gerät noch mit dem alten Stand.</summary>
        private static void Click(ModernCombo box, string text, Action status)
        {
            box.DroppedDown = true;
            var info = new ComboInfo { Size = Marshal.SizeOf<ComboInfo>() };
            Check(GetComboBoxInfo(box.Handle, ref info), "Liste nicht gefunden");
            int i = box.Items.IndexOf(text);
            var at = (IntPtr)((i * box.ItemHeight + box.ItemHeight / 2) << 16 | 20);
            SendMessage(info.List, 0x200, IntPtr.Zero, at);
            int seen = (int)SendMessage(info.List, 0x188, IntPtr.Zero, IntPtr.Zero); // LB_GETCURSEL: hervorgehobener Eintrag
            status();
            Check((int)SendMessage(info.List, 0x188, IntPtr.Zero, IntPtr.Zero) == seen, text + ": Die Anzeige springt in der offenen Liste zurück");
            SendMessage(info.List, 0x201, (IntPtr)1, at);
            status();
            SendMessage(info.List, 0x202, IntPtr.Zero, at);
            status();
        }

        private static void Pick()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 433500000, Mode = CivMode.Fm, Data = false };
            var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            var rig = new RigControl(() => live);
            using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(20, 20), Width = 1200, Height = 200 };
            using var panel = new TuningPanel(rig);
            form.Controls.Add(panel);
            form.Show();
            var gate = new object();
            RadioStatus? next = null;
            live.StatusChanged += st => { lock (gate) next = st; };
            RadioStatus? shown = null;
            void Show(RadioStatus st) { shown = st; rig.OnStatus(st); panel.ShowStatus(st); }
            bool Until(Func<bool> done) => Wait(() => { RadioStatus? st; lock (gate) { st = next; next = null; } if (st != null) Show(st); return done(); });
            try
            {
                live.Start();
                Check(Until(() => shown is { Valid: true }) && panel.BandPick.Text == "70 cm", "Band am Anfang: " + panel.BandPick.Text);
                void Again() { Show(shown!); }

                foreach (bool memory in new[] { false, true })
                {
                    if (memory)
                    {
                        live.Enqueue("MC000001;", "Kanal");
                        Check(Until(() => shown!.State != '0' && sim.MemoryMode), "Speicherbetrieb nicht erreicht");
                    }
                    string from = memory ? " aus dem Speicherbetrieb" : "";
                    foreach (string band in new[] { "2 m", "20 m", "70 cm" })
                    {
                        if (panel.BandPick.Text == band) continue;
                        Click(panel.BandPick, band, Again);
                        Check(panel.BandPick.Text == band, band + from + ": Auswahl springt zurück auf " + panel.BandPick.Text);
                        var want = HamBand.All.First(b => b.Name == band);
                        Check(Until(() => want.Contains(sim.FrequencyHz) && want.Contains(shown!.FrequencyHz)) && !sim.MemoryMode, band + from + " nicht eingestellt, Gerät auf " + sim.FrequencyHz);
                        Check(panel.BandPick.Text == band, band + from + ": Anzeige danach " + panel.BandPick.Text);
                    }
                }

                string usb = RigProfiles.ModeName("USB");
                Click(panel.ModePick, usb, Again);
                Check(panel.ModePick.Text == usb && Until(() => sim.Mode == CivMode.Usb && shown!.Mode == '2'), "Betriebsart " + panel.ModePick.Text + ", Gerät " + sim.Mode);

                // Übernimmt das Gerät die Wahl nicht, zeigt die Auswahl wieder den wirklichen Stand, und es gibt eine Meldung
                string said = "";
                rig.Info += s => said = s;
                var before = shown!;
                Click(panel.BandPick, "2 m", () => Show(before));
                Wait(() => { Show(before); return said.Length > 0; });
                Check(said.Contains("2 m") && panel.BandPick.Text == HamBand.Of(before.FrequencyHz).Name, "Abgelehnter Wechsel: „" + said + "“, Auswahl " + panel.BandPick.Text);
            }
            finally { live.Stop(); Wait(() => !live.Running); }
        }
    }
}
