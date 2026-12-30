using System;
using System.Drawing;

namespace Ft991aBackup
{
    /// <summary>
    /// Gemeinsame Farben aller Spektrum-Anzeigen (NF-Spektrum und NF-Kurve im Kopf, Reiter Digital, Band-Scope).
    /// Wunsch DG1MLK 2026-12-30: Linie überall grün und ohne Füllung, Wasserfall überall farbig wie im Kopf.
    /// Die Flächen sind in beiden Farbschemas dunkel, deshalb gelten die Farben für hell und dunkel.
    /// </summary>
    internal static class SpectrumColors
    {
        /// <summary>Spektrumlinie beim Empfang; der eigene Sendeton im Reiter Digital bleibt rot.</summary>
        internal static readonly Color Line = Color.FromArgb(70, 230, 95);

        // Farbverlauf wie bei üblichen Bandskopen (z. B. IC-7300): Dunkelblau → Blau → Cyan → Gelb → Rot
        private static readonly int[][] Palette = { new[] { 0, 0, 48 }, new[] { 0, 40, 210 }, new[] { 0, 210, 255 }, new[] { 255, 235, 0 }, new[] { 255, 40, 0 } };

        /// <summary>Farbe im Wasserfall als ARGB, 0 = kein Signal, 1 = stärkstes Signal.</summary>
        internal static int Waterfall(double v)
        {
            v = Math.Max(0, Math.Min(1, v)) * (Palette.Length - 1);
            int i = Math.Min(Palette.Length - 2, (int)v);
            double t = v - i;
            int r = (int)(Palette[i][0] + (Palette[i + 1][0] - Palette[i][0]) * t);
            int g = (int)(Palette[i][1] + (Palette[i + 1][1] - Palette[i][1]) * t);
            int b = (int)(Palette[i][2] + (Palette[i + 1][2] - Palette[i][2]) * t);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }
    }
}
