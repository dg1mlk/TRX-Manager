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

    /// <summary>Fläche im Stil der Reiterzeile. Was darauf selbst zeichnet, malt über <see cref="BarSurface"/> denselben Hintergrund hinter sich.</summary>
    public interface IBarSurface
    {
        /// <summary>Höhe der Zeile ab der Oberkante des Bedienelements.</summary>
        int BarSize { get; }
        /// <summary>Höhe einer zweiten Zeile direkt darunter mit eigenem Verlauf, 0 = keine.</summary>
        int SecondBar { get; }
    }

    /// <summary>Eingelassenes Feld auf der Zeile; was darin liegt, hat dessen Farbe hinter sich statt des Verlaufs.</summary>
    public interface IBarField { }

    /// <summary>Hintergrund der Reiterzeile für Bedienelemente, die auch tiefer verschachtelt darauf liegen.</summary>
    public static class BarSurface
    {
        private static Control Find(Control c, out int top, out int size)
        {
            top = size = 0;
            for (var at = c; at != null; at = at.Parent)
            {
                var bar = at as IBarSurface;
                if (bar != null)
                {
                    size = bar.BarSize;
                    if (top < size) return at;
                    top -= size;
                    size = bar.SecondBar;
                    return top < size ? at : null;
                }
                top += at.Top;
            }
            return null;
        }

        public static bool On(Control c) { int top, size; return Find(c, out top, out size) != null; }

        /// <summary>Hintergrund hinter c malen: Ausschnitt der Zeile, sonst die Farbe des Elternteils.</summary>
        public static void PaintBehind(Graphics g, Control c)
        {
            int top, size;
            if (c.Parent is IBarField) g.Clear(Field);
            else if (Find(c, out top, out size) != null) TabStrip.PaintBar(g, c.Width, top, size);
            else g.Clear(c.Parent != null ? c.Parent.BackColor : Theme.Current.Bg);
        }

        /// <summary>Mittlere Farbe hinter c, zum Abdunkeln gesperrter Tasten.</summary>
        public static Color Behind(Control c) { return c.Parent is IBarField ? Field : On(c) ? Theme.Current.TabBar : c.Parent != null ? c.Parent.BackColor : Theme.Current.Bg; }

        /// <summary>Taste auf der Zeile: etwas kräftiger als sonst, damit sie sich abhebt.</summary>
        public static Color Face(bool hover)
        {
            var t = Theme.Current;
            var face = t.IsDark ? t.Hover : Theme.Mix(t.Hover, Color.Black, 0.07f);
            return hover ? Theme.Mix(face, t.Text, 0.12f) : face;
        }

        /// <summary>Eingabefeld auf der Zeile.</summary>
        public static Color Field { get { var t = Theme.Current; return t.IsDark ? t.Bg : t.Surface; } }
        /// <summary>Beschriftung auf der Zeile.</summary>
        public static Color Caption { get { var t = Theme.Current; return Theme.Mix(t.Muted, t.Text, 0.4f); } }
        /// <summary>Trennstrich und Reglerbahn auf der Zeile.</summary>
        public static Color Line { get { var t = Theme.Current; return Theme.Mix(t.Border, t.Text, 0.13f); } }
    }

    /// <summary>Weicher Schatten unter der Reiterzeile.</summary>
    public sealed class TabShadow : Control
    {
        private Color? back;
        /// <summary>Fläche, auf die der Schatten fällt; sonst der Fensterhintergrund.</summary>
        public Color Back { set { back = value; Invalidate(); } }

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
                using (var p = new Pen(Theme.Mix(back ?? t.Bg, Color.Black, (t.IsDark ? 0.4f : 0.11f) * (Height - y) / (Height + 1))))
                    e.Graphics.DrawLine(p, 0, y, Width, y);
        }
    }
}
