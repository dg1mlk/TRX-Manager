// Selbsttest: Zwischenstände werden nicht gezeichnet (Flackern im Reiter Digital).
#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup
{
    internal static class RedrawSelfTest
    {
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

        internal static bool Run(TextWriter output)
        {
            try
            {
                Pause();
                DigitalModes();
                output.WriteLine("Zeichnen: Zwischenstände übersprungen OK");
                return true;
            }
            catch (Exception ex)
            {
                output.WriteLine("Zeichnen: FEHLER " + ex);
                return false;
            }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        private static Form Window(Control content, int width, int height)
        {
            var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = Point.Empty, Size = new Size(width, height) };
            form.Controls.Add(content);
            form.Show();
            form.Update();
            return form;
        }

        private static void Pause()
        {
            var child = new Panel { Size = new Size(40, 40) };
            var area = new Panel { Dock = DockStyle.Fill };
            area.Controls.Add(child);
            using var form = Window(area, 200, 100);
            int painted = 0;
            child.Paint += (_, _) => painted++;
            using (new RedrawPause(area))
            {
                using (new RedrawPause(area)) child.Left = 20;
                child.Left = 40; child.Invalidate(); child.Update();
                using (new RedrawPause(child)) child.Left = 60;
                child.Invalidate(); child.Update();
                Check(painted == 0, "während der Pause gezeichnet");
            }
            Check(painted == 1, $"nach der Pause {painted}-mal gezeichnet statt einmal");
            Check(IsWindowVisible(area.Handle) && IsWindowVisible(child.Handle), "nach der Pause unsichtbar");
            // Was nicht sichtbar ist, darf durch die Pause nicht erscheinen
            area.Visible = false;
            using (new RedrawPause(area)) { }
            Check(!IsWindowVisible(area.Handle), "verborgener Behälter erscheint");
        }

        /// <summary>Jeder Wechsel der Betriebsart ordnet den Reiter Digital in mehreren Schritten um, gezeichnet wird nur der letzte.</summary>
        private static void DigitalModes()
        {
            using var page = new Digital.DigitalPage(new RigControl(() => null)) { Automatic = false, Visible = true };
            using var form = Window(page, 1200, 760);
            var bar = Find(page);
            Check(bar != null, "Bedienzeile nicht gefunden");
            int painted = 0;
            bar!.Paint += (_, _) => painted++;
            foreach (string mode in new[] { "WSPR", "FT8", "CW", "FAX", "WSPR", "AUTO" })
            {
                painted = 0;
                page.TestSelect(mode);
                Check(painted == 1, $"Wechsel auf {mode}: {painted}-mal gezeichnet statt einmal");
            }
        }

        private static Digital.DigitalTransmitPanel? Find(Control root) =>
            root as Digital.DigitalTransmitPanel ?? root.Controls.Cast<Control>().Select(Find).FirstOrDefault(c => c != null);
    }
}
