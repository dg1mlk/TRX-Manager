// Aussehen des Fensters „Ruhige Flächen“ (Auswahl DG1MLK 2026-12-30): Bereiche sind leicht hellere, runde Flächen auf einem Grundton, ohne
// Verläufe, Schatten und Rahmen.
#nullable enable
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Runde Fläche unter einem Bereich. Gezeichnet wird sie vom Behälter; der Inhalt bleibt rechteckig, hat dieselbe Farbe und hält
    /// <see cref="Edge"/> als Abstand ein, damit er nicht über die runden Ecken reicht.
    /// </summary>
    internal static class Areas
    {
        internal static readonly int Radius = Px(10), Edge = Px(3);
        /// <summary>Abstand der Flächen zum Fensterrand.</summary>
        internal static readonly int Side = Px(12);
        internal static Padding Around => new(Edge);

        /// <summary>Grundton zwischen den Flächen.</summary>
        internal static Color Ground => Theme.Current.Bg;
        /// <summary>Die Fläche selbst und alles, was darauf liegt.</summary>
        internal static Color Field => Theme.Current.Surface;
        /// <summary>Kacheln auf einer Fläche.</summary>
        internal static Color Tile => Theme.Mix(Theme.Current.Surface, Theme.Current.Surface2, Theme.Current.IsDark ? 0.7f : 0.35f);

        /// <summary>Fläche um content zeichnen.</summary>
        internal static void Paint(Graphics g, Rectangle content) => Paint(g, content, Field);

        internal static void Paint(Graphics g, Rectangle content, Color color)
        {
            if (content.Width <= 0 || content.Height <= 0) return;
            Fill(g, Rectangle.Inflate(content, Edge, Edge), Radius, color);
        }

        internal static void Fill(Graphics g, Rectangle r, int radius, Color color)
        {
            if (r.Width < 2 * radius || r.Height < 2 * radius) return;
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.RoundRect(new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width, r.Height), radius))
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
            g.SmoothingMode = keep;
        }

        /// <summary>Teil der Bedienfläche: oben rund, unten rund oder beides; so ergeben zwei Zeilen untereinander eine Fläche.</summary>
        internal static void PaintBar(Graphics g, int width, int top, int bottom, bool roundTop, bool roundBottom)
        {
            var clip = g.Clip;
            g.SetClip(new Rectangle(0, top, width, bottom - top), CombineMode.Intersect);
            int y = roundTop ? top : top - 2 * Radius, end = roundBottom ? bottom : bottom + 2 * Radius;
            Fill(g, new Rectangle(Side, y, width - 2 * Side, end - y), Radius, Field);
            g.Clip = clip;
            clip.Dispose();
        }
    }

    /// <summary>Runde Fläche für Tabellen und Listen.</summary>
    internal sealed class CardPanel : Panel
    {
        public CardPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            Padding = Areas.Around;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? Areas.Ground);
            Areas.Paint(e.Graphics, Rectangle.Inflate(ClientRectangle, -Areas.Edge, -Areas.Edge));
        }
    }
}
