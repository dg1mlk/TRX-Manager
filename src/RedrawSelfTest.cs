// Selbsttest: Zwischenstände werden nicht gezeichnet (Flackern im Reiter Digital, beim Auf- und Zuklappen des Protokolls).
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

        /// <summary>Ein gesperrtes Auswahlfeld mit Eingabe („Cluster“) behält die Farbe des Designs, statt weiß zu werden.</summary>
        private static void LockedCombo()
        {
            var keep = Theme.Current;
            Theme.Current = Theme.ByName("dark", 0);
            try
            {
                using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), Size = new Size(300, 120) };
                var box = new ComboBox { Width = 200, DropDownStyle = ComboBoxStyle.DropDown, Text = "a", Enabled = false };
                form.Controls.Add(box);
                ThemeControls.Apply(form);
                form.Show();
                using var g = Graphics.FromHwnd(box.Handle);
                IntPtr dc = g.GetHdc();
                try
                {
                    IntPtr brush = SendMessage(box.Handle, 0x0138, dc, IntPtr.Zero);
                    if (brush == IntPtr.Zero || GetBkColor(dc) != ColorTranslator.ToWin32(Theme.Current.Surface2)) throw new InvalidOperationException("gesperrtes Auswahlfeld hat nicht die Farbe des Designs");
                }
                finally { g.ReleaseHdc(dc); }
            }
            finally { Theme.Current = keep; }
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("gdi32.dll")] private static extern int GetBkColor(IntPtr dc);

        internal static bool Run(TextWriter output)
        {
            try
            {
                Pause();
                DigitalModes();
                LockedCombo();
                LogToggle();
                DigitalResize();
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
            var bar = Find<Digital.DigitalTransmitPanel>(page);
            var picture = Find<Digital.SstvSendPanel>(page);
            var traffic = Find<Digital.QsoPanel>(page);
            Check(bar != null && picture != null && traffic != null, "Bedienzeile, Sendebild oder Funkverkehr nicht gefunden");
            int painted = 0, top = 0;
            bar!.Paint += (_, _) => painted++;
            page.TopRow.Paint += (_, _) => top++;
            foreach (string mode in new[] { "WSPR", "FT8", "CW", "FAX", "SSTV", "FT8", "JS8", "SSTV", "JS8", "MFSK", "OLIVIA", "FT4", "JS8", "WSPR", "AUTO" })
            {
                painted = 0;
                page.TestSelect(mode);
                Check(painted == 1, $"Wechsel auf {mode}: {painted}-mal gezeichnet statt einmal");
                Check(page.StatusText.StartsWith("JS8", StringComparison.Ordinal) == (mode == "JS8"), $"{mode}: Statuszeile „{page.StatusText}“");
                Check(picture!.Visible == (mode == "SSTV"), $"{mode}: Sendebild falsch gezeigt");
                Check(!traffic!.Visible || mode is not ("SSTV" or "JS8"), $"{mode}: Funkverkehr liegt über dem Sendebild bzw. dem Gespräch");
            }
            // Mit den Knöpfen: Bei FT8 und JS8 kommt neben den Betriebsarten ein Zusatz hinzu, die obere Zeile bricht dabei um
            foreach (string mode in new[] { "JS8", "CW", "FT8", "JS8", "OLIVIA", "FT8", "WSPR" })
            {
                painted = top = 0;
                page.TopRow.Controls[0].Controls.OfType<Button>().First(b => (string?)b.Tag == mode).PerformClick();
                Check(painted == 1 && top == 1, $"Klick auf {mode}: Bedienzeile {painted}-mal, obere Zeile {top}-mal gezeichnet statt einmal");
            }
        }

        /// <summary>Protokoll auf- und zuklappen ordnet die Seite darüber genau einmal neu an.</summary>
        private static void LogToggle()
        {
            using var page = new Panel { Dock = DockStyle.Fill };
            using var header = new LogHeader { Dock = DockStyle.Top, Height = 26 };
            using var log = new Panel { Dock = DockStyle.Fill };
            using var body = new PageWithLog(page, header, log);
            using var form = Window(body, 800, 600);
            Check(page.Height == 574 && !log.Visible, $"zugeklappt: Seite {page.Height} hoch");
            int sized = 0;
            page.SizeChanged += (_, _) => sized++;
            for (int i = 0; i < 2; i++)
            {
                sized = 0;
                body.LogOpen = true;
                Check(sized == 1, $"Protokoll auf: Seite {sized}-mal angeordnet statt einmal");
                Check(page.Height == 600 - 130 - 5 && log.Visible && log.Width == 800 - 2 * Areas.Side && log.Height == 130 - 26 - 8, $"aufgeklappt: Seite {page.Height} hoch, Protokoll {log.Size}");
                sized = 0;
                body.LogOpen = false;
                Check(sized == 1, $"Protokoll zu: Seite {sized}-mal angeordnet statt einmal");
                Check(page.Height == 574 && !log.Visible, $"zugeklappt: Seite {page.Height} hoch");
            }
        }

        /// <summary>
        /// Wird der Reiter Digital niedriger, erscheint zwischendurch kein Rollbalken, der alles schmaler macht. Gezeichnet wird einmal.
        /// Passt der Inhalt wirklich nicht mehr, rollt er.
        /// </summary>
        private static void DigitalResize()
        {
            using var page = new Digital.DigitalPage(new RigControl(() => null)) { Automatic = false, Visible = true };
            // feste Größe unabhängig vom Bildschirm: Windows begrenzt Fenster auf ihn, Behälter darin nicht
            using var area = new Panel { Size = new Size(1480, 760) };
            area.Controls.Add(page);
            using var form = Window(area, 900, 700);
            var bar = Find<Digital.DigitalTransmitPanel>(page)!;
            var viewport = page.Controls.OfType<Panel>().First(p => p.AutoScroll);
            int painted = 0, narrow = 0;
            bar.Paint += (_, _) => painted++;
            foreach (string mode in new[] { "WSPR", "FT8", "CW" })
            {
                area.Height = 760;
                page.TestSelect(mode);
                form.Update();
                int width = viewport.Controls[0].Width;
                EventHandler sized = (_, _) => { if (viewport.Controls[0].Width != width) narrow++; };
                viewport.Controls[0].SizeChanged += sized;
                foreach (int height in new[] { 660, 760 })
                {
                    painted = narrow = 0;
                    area.Height = height;
                    Check(narrow == 0 && !viewport.VerticalScroll.Visible, $"{mode}, Höhe {height}: Rollbalken erschien");
                    Check(painted == 1, $"{mode}, Höhe {height}: {painted}-mal gezeichnet statt einmal");
                }
                viewport.Controls[0].SizeChanged -= sized;
                area.Height = 300;
                Check(viewport.VerticalScroll.Visible, $"{mode}: Rollbalken fehlt im niedrigen Fenster");
                area.Height = 400;
                Check(viewport.VerticalScroll.Visible == viewport.Controls[0].Height > viewport.Height, $"{mode}: Rollbalken falsch nach dem Vergrößern");
            }
        }

        private static T? Find<T>(Control root) where T : Control =>
            root as T ?? root.Controls.Cast<Control>().Select(Find<T>).FirstOrDefault(c => c != null);
    }
}
