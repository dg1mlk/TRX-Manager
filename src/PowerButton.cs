using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Ein/Aus-Schalter oben rechts: zeigt den Zustand des Geräts deutlich (⏻ EIN grün, ⏻ AUS rot).
    /// Klick schaltet um (Ausschalten mit Rückfrage, siehe MainForm.TogglePower).
    /// </summary>
    public sealed class PowerButton : Control
    {
        private bool on, hover, down;
        private readonly Font symbol = new Font("Segoe UI Symbol", 10f);
        private readonly Font label = new Font("Segoe UI Semibold", 9f);

        public PowerButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(84, 34);
            Cursor = Cursors.Hand;
        }

        /// <summary>true = Gerät ist eingeschaltet.</summary>
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = Theme.Current;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fg = !Enabled ? t.Muted : on ? t.Success : t.Danger; // ausgegraut ohne Live-Betrieb
            Color back = Theme.Mix(Parent != null ? Parent.BackColor : t.Bg, fg, hover ? 0.26f : 0.16f);
            if (down) back = Theme.Mix(back, Color.Black, 0.15f);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = new GraphicsPath())
            {
                float d = 10;
                path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
                using (var b = new SolidBrush(back)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Mix(back, fg, 0.6f), 1f)) g.DrawPath(p, path);
            }
            string text = !Enabled ? L.T("AUS") : on ? L.T("EIN") : L.T("AUS");
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var sym = g.MeasureString("⏻", symbol);
            var lab = g.MeasureString(text, label);
            float x = (Width - sym.Width - lab.Width + 4) / 2f;
            using (var b = new SolidBrush(fg))
            {
                g.DrawString("⏻", symbol, b, x, (Height - sym.Height) / 2f);
                g.DrawString(text, label, b, x + sym.Width - 4, (Height - lab.Height) / 2f);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { symbol.Dispose(); label.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
