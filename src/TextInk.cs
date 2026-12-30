#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Sichtbarer linker und rechter Rand einer Schrift. Die gemessene Breite enthält Leerraum, der je Zeichen verschieden ist
    /// (⚙, 🌐, „I“, „W“); zum bündigen Ausrichten zählt, was man sieht.
    /// </summary>
    internal static class TextInk
    {
        private static readonly Dictionary<(string, Font, Size, TextFormatFlags), (int Left, int Right)> known = new();

        /// <summary>Erste sichtbare Spalte und die Spalte hinter der letzten, wenn der Text so in ein Feld dieser Größe gezeichnet wird.</summary>
        public static (int Left, int Right) Measure(string text, Font font, Size size, TextFormatFlags flags)
        {
            if (size.Width <= 0 || size.Height <= 0) return (0, Math.Max(0, size.Width));
            var key = (text, font, size, flags);
            if (known.TryGetValue(key, out var ink)) return ink;
            using var bmp = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                TextRenderer.DrawText(g, text, font, new Rectangle(Point.Empty, size), Color.White, Color.Black, flags);
            }
            int left = 0, right = size.Width - 1;
            while (left <= right && !Visible(bmp, left)) left++;
            while (right > left && !Visible(bmp, right)) right--;
            ink = left > right ? (0, size.Width) : (left, right + 1); // nichts zu sehen: das ganze Feld
            if (known.Count >= 100) known.Clear();
            return known[key] = ink;
        }

        private static bool Visible(Bitmap bmp, int x)
        {
            for (int y = 0; y < bmp.Height; y++)
            {
                var c = bmp.GetPixel(x, y);
                if (Math.Max(c.R, Math.Max(c.G, c.B)) > 80) return true; // schwache Kantenglättung zählt nicht
            }
            return false;
        }
    }
}
