using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Reiterzeile des Hauptfensters, auf dem Grundton des Fensters.</summary>
    public sealed class TabStrip : FlowLayoutPanel
    {
        public static readonly int BarHeight = Px(36);

        public TabStrip()
        {
            WrapContents = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    /// <summary>Bedienfläche. Was darauf selbst zeichnet, malt über <see cref="BarSurface"/> deren Farbe hinter sich.</summary>
    public interface IBarSurface
    {
        /// <summary>Höhe der Fläche ab der Oberkante des Bedienelements.</summary>
        int BarSize { get; }
    }

    /// <summary>Eingelassenes Feld auf der Fläche; was darin liegt, hat dessen Farbe hinter sich.</summary>
    public interface IBarField { }

    /// <summary>Farben für Bedienelemente, die auch tiefer verschachtelt auf der Bedienfläche liegen.</summary>
    public static class BarSurface
    {
        public static bool On(Control c)
        {
            int top = 0;
            for (var at = c; at != null; at = at.Parent)
            {
                var bar = at as IBarSurface;
                if (bar != null) return top < bar.BarSize;
                top += at.Top;
            }
            return false;
        }

        /// <summary>Hintergrund hinter c malen.</summary>
        public static void PaintBehind(Graphics g, Control c) { g.Clear(Behind(c)); }

        /// <summary>Farbe hinter c, auch zum Abdunkeln gesperrter Tasten.</summary>
        public static Color Behind(Control c) { return c.Parent is IBarField ? Field : On(c) ? Theme.Current.Surface : c.Parent != null ? c.Parent.BackColor : Theme.Current.Bg; }

        /// <summary>Taste auf der Fläche.</summary>
        public static Color Face(bool hover) { return hover ? Theme.Current.Hover : Theme.Current.Surface2; }

        /// <summary>Eingabefeld auf der Fläche.</summary>
        public static Color Field { get { return Theme.Current.Field; } }
        /// <summary>Beschriftung auf der Fläche.</summary>
        public static Color Caption { get { var t = Theme.Current; return Theme.Mix(t.Muted, t.Text, 0.15f); } }
        /// <summary>Trennstrich, Reglerbahn und feiner Rand der Eingabefelder.</summary>
        public static Color Line { get { return Theme.Current.Border; } }
    }
}
