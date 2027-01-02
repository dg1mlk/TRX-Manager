#nullable enable
global using static Ft991aBackup.Dpi;
using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Ft991aBackup
{
    /// <summary>
    /// Bildschirmskalierung: Das Programm zeichnet selbst in der Größe, die in Windows eingestellt ist (125 %, 150 % …), dadurch bleibt die Schrift scharf.
    /// Alle Maße im Quelltext gelten für 100 % und gehen durch <see cref="Px(int)"/>. Schriften in Punkt vergrößert Windows von selbst.
    /// Es gilt die Skalierung des Hauptbildschirms beim Start; auf einem Bildschirm mit anderer Skalierung passt Windows das fertige Bild an.
    /// </summary>
    internal static class Dpi
    {
        /// <summary>1 = 100 %, 1,25 = 125 %.</summary>
        internal static readonly float ScreenScale = SystemScale();

        /// <summary>Maß für 100 % in Bildpunkte umrechnen.</summary>
        internal static int Px(int size) { return ScreenScale == 1 ? size : (int)Math.Round(size * ScreenScale, MidpointRounding.AwayFromZero); }
        internal static float Px(float size) { return size * ScreenScale; }

        /// <summary>Bildpunkte zurück in das Maß für 100 %, zum Speichern.</summary>
        internal static int Unscale(int pixels) { return ScreenScale == 1 ? pixels : (int)Math.Round(pixels / ScreenScale, MidpointRounding.AwayFromZero); }

        /// <summary>Schrift in Bildpunkten (Anzeigen im Kopf).</summary>
        internal static Font PixelFont(string family, float size) { return new Font(family, Px(size), GraphicsUnit.Pixel); }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        private static float SystemScale()
        {
            if (!OperatingSystem.IsWindows()) return 1;
            try { uint dpi = GetDpiForSystem(); return dpi >= 96 ? dpi / 96f : 1; }
            catch (EntryPointNotFoundException) { return 1; } // Windows vor 10 (1607)
        }
    }
}
