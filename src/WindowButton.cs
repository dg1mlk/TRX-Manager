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
            Size = new Size(Px(30), Px(26));
        }

        /// <summary>Höhe des Zeichens; seine Breite steht in <see cref="Ink"/>.</summary>
        internal static readonly int IconHeight = Px(15);
        internal override (int Left, int Right) Ink { get { int x = (Width - Px(17)) / 2; return (x, x + Px(18)); } }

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
                g.DrawLines(p, new[] { new Point(x + Px(7), y + Px(11)), new Point(x, y + Px(11)), new Point(x, y), new Point(x + Px(13), y), new Point(x + Px(13), y + Px(5)) });
                g.DrawLine(p, x, y + Px(3), x + Px(13), y + Px(3));
                g.DrawLine(p, x + Px(9), y + Px(11), x + Px(17), y + Px(11));
                g.DrawLine(p, x + Px(13), y + Px(7), x + Px(13), y + Px(15));
            }
        }
    }
}
