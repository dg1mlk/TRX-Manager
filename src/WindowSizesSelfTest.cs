#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Ganzes Fenster in den üblichen Größen, alle Reiter, alle Sprachen: Kein Bedienelement ragt aus seiner Fläche.
    /// Die Größen sind die von Windows gemeldeten abzüglich Taskleiste, also nach der eingestellten Skalierung.
    /// </summary>
    internal static class WindowSizesSelfTest
    {
        private static readonly Size[] Sizes =
        {
            new(900, 600),   // kleinstes Fenster
            new(960, 1040),  // halber Bildschirm, 1920 × 1080
            new(1280, 680),  // 1920 × 1080 bei 150 %
            new(1536, 920),  // 1920 × 1200 bei 125 %
            new(1920, 1040), // 1920 × 1080, 3840 × 2160 bei 200 %
            new(2560, 1400)  // 2560 × 1440, 3840 × 2160 bei 150 %
        };
        private const int Pages = 10, Tolerance = 2;

        internal static bool Run(TextWriter output)
        {
            string language = L.Code;
            var (current, selected) = (RigProfiles.Current, RigProfiles.Selected);
            bool noConnect = MainForm.NoAutoConnect, network = IcomNetAudio.Selected;
            var theme = Theme.Current;
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    MainForm.NoAutoConnect = true;
                    var found = new SortedSet<string>();
                    foreach (string code in L.Codes) Look(code, "IC-7110", found, full: code == "de");
                    Look("de", "FT-991A", found);
                    Look("de", "TS-590S", found);
                    if (found.Count > 0) throw new InvalidOperationException("abgeschnitten:\n" + string.Join("\n", found));
                }
                output.WriteLine("Fenstergrößen: nichts abgeschnitten, alle Reiter und Sprachen OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Fenstergrößen: FEHLER " + ex); return false; }
            finally
            {
                L.Set(language);
                (RigProfiles.Current, RigProfiles.Selected) = (current, selected);
                MainForm.NoAutoConnect = noConnect;
                IcomNetAudio.Selected = network; // stellt das Hauptfenster nach seinem Anschluss
                Theme.Current = theme;
            }
        }

        private static void Look(string language, string rig, SortedSet<string> found, bool full = false)
        {
            L.Set(language);
            RigProfiles.Current = RigProfiles.Selected = RigProfiles.ById(rig);
            // Ein Fenster wird nie größer als der Bildschirm (GitHub: 1024 × 768), eine Fläche darin schon: Inhalt des Fensters dorthin umziehen
            using var form = new MainForm("") { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Size = new Size(1000, 700) };
            var area = new Panel { Font = form.Font, Padding = form.Padding };
            foreach (Control c in form.Controls.Cast<Control>().ToArray()) area.Controls.Add(c);
            form.Controls.Add(area);
            form.Show();
            form.DemoLive();
            // full: erst kleiner, dann wieder größer. Auch beim Verkleinern und Vergrößern bleibt nichts stehen
            foreach (var size in full ? Sizes.Reverse().Concat(Sizes) : Sizes.Where((_, i) => i % 2 == 0))
            {
                area.Size = size;
                for (int page = 0; page < Pages; page++)
                {
                    form.SelectTab(page);
                    Application.DoEvents();
                    if (area.Size != size) throw new InvalidOperationException("Fläche ist " + area.Size + " statt " + size);
                    foreach (string what in Cut(area)) found.Add($"{language}, {rig}, {size.Width} × {size.Height}, Reiter {page}: {what}");
                }
            }
            form.ForceClose();
        }

        /// <summary>Was über den Rand seiner Fläche hinausreicht. Flächen mit Bildlauf dürfen das.</summary>
        private static IEnumerable<string> Cut(Control box)
        {
            bool scrolls = box is ScrollableControl { AutoScroll: true };
            foreach (Control c in box.Controls)
            {
                if (!c.Visible || c.Width == 0 || c.Height == 0) continue;
                int right = Math.Max(c.Right - box.ClientSize.Width, -c.Left), down = Math.Max(c.Bottom - box.ClientSize.Height, -c.Top);
                if (!scrolls && (right > Tolerance || down > Tolerance)) yield return $"{c.GetType().Name} „{c.Text}“ in {box.GetType().Name}, rechts {right}, unten {down}";
                if (c is DataGridView or ComboBox or UpDownBase) continue;
                foreach (string inner in Cut(c)) yield return inner;
            }
        }
    }
}
