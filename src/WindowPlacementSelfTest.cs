#nullable enable
using System;
using System.Drawing;
using System.IO;

namespace Ft991aBackup
{
    /// <summary>Selbsttest: gemerkte Fensterlage, auch mit abgestecktem Bildschirm und kaputter Datei.</summary>
    internal static class WindowPlacementSelfTest
    {
        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        internal static bool Run(TextWriter output)
        {
            try
            {
                var smallest = new Size(900, 600);
                Rectangle main = new(0, 0, 1536, 824), left = new(-1920, 0, 1920, 1040);
                var p = new WindowPlacement(new Rectangle(-1800, 40, 1500, 900), true, 7);
                Check(WindowPlacement.Parse(p.ToLine(), 8) == p, "Lesen und Schreiben ungleich");
                foreach (string? bad in new[] { null, "", "1;2;3", "a;b;c;d;e;f", "0;0;0;600;0;1", "0;0;900;600;0;1;9" }) Check(WindowPlacement.Parse(bad, 8) == null, $"„{bad}“ angenommen");
                Check(WindowPlacement.Parse("0;0;900;600;0;12", 8)!.Page == 0, "unbekannter Reiter");

                Check(WindowPlacement.Fit(p.Bounds, new[] { main, left }, smallest) == p.Bounds, "Lage auf dem zweiten Bildschirm verändert");
                Check(main.Contains(WindowPlacement.Fit(p.Bounds, new[] { main }, smallest)), "zweiter Bildschirm fehlt: Fenster nicht auf dem ersten");
                var across = new Rectangle(-700, 30, 1400, 700);
                Check(WindowPlacement.Fit(across, new[] { main, left }, smallest) == across, "Lage über zwei Bildschirme verändert");
                Check(WindowPlacement.Fit(new Rectangle(100, -500, 1000, 700), new[] { main }, smallest).Y >= 0, "Titelleiste nicht erreichbar");
                Check(WindowPlacement.Fit(new Rectangle(0, 0, 4000, 3000), new[] { main }, smallest).Size == main.Size, "größer als der Bildschirm");

                Check(WindowPlacement.First(new Rectangle(0, 0, 1920, 1040), smallest).Size == new Size(1500, 940), "erster Start: großer Bildschirm");
                Check(main.Contains(WindowPlacement.First(main, smallest)), "erster Start: ragt über den Bildschirm");
                output.WriteLine("Fensterlage: merken, zweiter Bildschirm, erster Start OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Fensterlage: FEHLER " + ex); return false; }
        }
    }
}
