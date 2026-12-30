#nullable enable
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Knopf rechts vom Gerätenamen, über dem ⚙: kleines Fenster mit Pluszeichen (weiteres Gerät in neuem Fenster öffnen).</summary>
    public sealed class WindowButton : ModernButton
    {
        public WindowButton() : base("", ButtonKind.Ghost)
        {
            Size = new Size(30, 26);
        }

        /// <summary>Höhe des Zeichens; seine Breite steht in <see cref="Ink"/>.</summary>
        internal const int IconHeight = 15;
        internal override (int Left, int Right) Ink { get { int x = (Width - 17) / 2; return (x, x + 18); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None; // gerade Linien, scharf
            int x = Ink.Left, y = (Height - IconHeight) / 2;
            using (var p = new Pen(Enabled ? t.Text : t.Muted))
            {
                // Fensterrahmen mit Titelleiste, unten rechts offen für das Plus
                g.DrawLines(p, new[] { new Point(x + 7, y + 11), new Point(x, y + 11), new Point(x, y), new Point(x + 13, y), new Point(x + 13, y + 5) });
                g.DrawLine(p, x, y + 3, x + 13, y + 3);
                g.DrawLine(p, x + 9, y + 11, x + 17, y + 11);
                g.DrawLine(p, x + 13, y + 7, x + 13, y + 15);
            }
        }
    }
}
