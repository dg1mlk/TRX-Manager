#nullable enable
using System;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Spalten selbst gezeichneter Listen (KW-Hörplan, Baken) auf die Fensterbreite verteilen: Eine Spalte bekommt den Rest und behält
    /// ihre Mindestbreite. Reicht der Platz nicht, entfallen weniger wichtige Spalten der Reihe nach, statt übereinander oder außerhalb zu liegen.
    /// </summary>
    internal static class ListColumns
    {
        /// <summary>Entbehrliche Spalte; mit Min &gt; 0 wird sie erst schmaler und entfällt unter dieser Breite.</summary>
        internal readonly record struct Optional(int Column, int Min = 0);

        /// <summary>Linker Rand jeder Spalte. Entfallene Spalten haben die Breite 0, ihr Rand ist der der nächsten. Breiten in Bildpunkten, Ränder und Mindestbreiten für 100 %.</summary>
        internal static int[] Fit(int width, int left, int[] widths, int stretch, int minStretch, Optional[] drop)
        {
            (left, minStretch) = (Px(left), Px(minStretch));
            var w = (int[])widths.Clone();
            w[stretch] = 0;
            int room = width - left - w.Sum();
            foreach (var o in drop)
            {
                if (room >= minStretch) break;
                int keep = w[o.Column] + room - minStretch;
                if (o.Min == 0 || keep < Px(o.Min)) keep = 0;
                room += w[o.Column] - keep;
                w[o.Column] = keep;
            }
            w[stretch] = Math.Max(room, Px(60));
            var x = new int[w.Length];
            x[0] = left;
            for (int i = 1; i < x.Length; i++) x[i] = x[i - 1] + w[i - 1];
            return x;
        }
    }
}
