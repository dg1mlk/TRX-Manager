using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Reiterzeile des Hauptfensters: leicht gewölbter Hintergrund mit Lichtkante oben und dunkler Kante unten (Auswahl DG1MLK 2026-12-29).
    /// Die Knöpfe darin (<see cref="ModernButton"/>) zeichnen denselben Hintergrund hinter ihrer Schrift.
    /// </summary>
    public sealed class TabStrip : FlowLayoutPanel
    {
        public const int BarHeight = 36;

        public TabStrip()
        {
            WrapContents = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { PaintBar(e.Graphics, Width, 0, Height); }

        /// <summary>Ausschnitt der Zeile malen. top = Abstand des Ausschnitts von der Oberkante, height = Höhe der ganzen Zeile.</summary>
        public static void PaintBar(Graphics g, int width, int top, int height)
        {
            if (width <= 0 || height <= 0) return;
            var t = Theme.Current;
            // Mit Kantenglättung bliebe die erste Spalte halb durchsichtig, dann schimmert alter Inhalt des Zeichenpuffers als Strich durch
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            Color light = Theme.Mix(t.TabBar, Color.White, t.IsDark ? 0.09f : 0.29f), dark = Theme.Mix(t.TabBar, Color.Black, t.IsDark ? 0.17f : 0.07f);
            // Verlauf einen Punkt größer als die Fläche, sonst wiederholt er sich am Rand
            using (var b = new LinearGradientBrush(new Rectangle(0, -top - 1, width, height + 2), light, dark, LinearGradientMode.Vertical))
                g.FillRectangle(b, 0, -top, width, height);
            using (var p = new Pen(Theme.Mix(light, Color.White, t.IsDark ? 0.13f : 0.75f))) g.DrawLine(p, 0, -top, width, -top);
            using (var p = new Pen(Theme.Mix(dark, Color.Black, t.IsDark ? 0.43f : 0.14f))) g.DrawLine(p, 0, height - 1 - top, width, height - 1 - top);
            g.SmoothingMode = smoothing;
        }
    }

    /// <summary>Weicher Schatten unter der Reiterzeile.</summary>
    public sealed class TabShadow : Control
    {
        public TabShadow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Height = 3;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            for (int y = 0; y < Height; y++)
                using (var p = new Pen(Theme.Mix(t.Bg, Color.Black, (t.IsDark ? 0.4f : 0.11f) * (Height - y) / (Height + 1))))
                    e.Graphics.DrawLine(p, 0, y, Width, y);
        }
    }
}
