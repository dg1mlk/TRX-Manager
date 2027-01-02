#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Größe, Lage und Reiter des Fensters vom letzten Mal (fenster.txt, eine Zeile: x;y;Breite;Höhe;maximiert;Reiter), je Programmfenster eigen.
    /// In der Datei stehen die Maße für 100 %: So passt die Lage auch nach einer anderen Skalierung in Windows und nach Versionen ohne scharfe Schrift.
    /// Nur Rechnen und Format, ohne Oberfläche.
    /// </summary>
    internal sealed record WindowPlacement(Rectangle Bounds, bool Maximized, int Page)
    {
        internal static string File => AppPaths.WindowFile("fenster.txt");

        internal string ToLine()
        {
            return string.Join(";", new[] { Unscale(Bounds.X), Unscale(Bounds.Y), Unscale(Bounds.Width), Unscale(Bounds.Height), Maximized ? 1 : 0, Page }.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>null = fehlt oder unlesbar.</summary>
        internal static WindowPlacement? Parse(string? line, int pages)
        {
            var parts = (line ?? "").Split(';');
            var n = new int[6];
            for (int i = 0; i < n.Length; i++)
                if (parts.Length != n.Length || !int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return null;
            if (n[2] <= 0 || n[3] <= 0) return null;
            return new WindowPlacement(new Rectangle(Px(n[0]), Px(n[1]), Px(n[2]), Px(n[3])), n[4] == 1, n[5] >= 0 && n[5] < pages ? n[5] : 0);
        }

        /// <summary>Erster Start: genug Platz für alle Bedienzeilen, soweit der Bildschirm reicht, mittig.</summary>
        internal static Rectangle First(Rectangle area, Size smallest)
        {
            var size = new Size(Math.Max(smallest.Width, Math.Min(Px(1500), area.Width * 94 / 100)), Math.Max(smallest.Height, Math.Min(Px(940), area.Height * 94 / 100)));
            return new Rectangle(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2), size.Width, size.Height);
        }

        /// <summary>
        /// Gemerkte Lage auf die vorhandenen Bildschirme bringen: Fehlt der Bildschirm (abgesteckt, andere Auflösung), kommt das Fenster auf den nächstliegenden,
        /// nie größer als dieser und immer mit erreichbarer Titelleiste.
        /// </summary>
        internal static Rectangle Fit(Rectangle wanted, IReadOnlyList<Rectangle> areas, Size smallest)
        {
            if (areas.Count == 0) return wanted;
            var area = areas.OrderByDescending(a => Overlap(a, wanted)).ThenBy(a => Distance(a, wanted)).First();
            int w = Math.Max(smallest.Width, Math.Min(wanted.Width, area.Width)), h = Math.Max(smallest.Height, Math.Min(wanted.Height, area.Height));
            var r = new Rectangle(wanted.X, wanted.Y, w, h);
            // Titelleiste oben und genug davon seitlich zu sehen: unverändert lassen, auch wenn das Fenster über zwei Bildschirme reicht
            int grip = Px(160);
            bool reachable = areas.Any(a => r.Y >= a.Y - Px(8) && r.Y <= a.Bottom - Px(60) && Math.Min(r.Right, a.Right) - Math.Max(r.X, a.X) >= grip);
            if (reachable) return r;
            return new Rectangle(Math.Max(area.X, Math.Min(r.X, area.Right - w)), Math.Max(area.Y, Math.Min(r.Y, area.Bottom - h)), w, h);
        }

        private static long Overlap(Rectangle a, Rectangle b)
        {
            var c = Rectangle.Intersect(a, b);
            return (long)c.Width * c.Height;
        }

        private static long Distance(Rectangle a, Rectangle b)
        {
            long dx = a.X + a.Width / 2 - (b.X + b.Width / 2), dy = a.Y + a.Height / 2 - (b.Y + b.Height / 2);
            return dx * dx + dy * dy;
        }
    }
}
