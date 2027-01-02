#nullable enable
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Zeile über der Bakenliste: ob mitgehört wird, sonst der Grund und eine Schaltfläche, die das Gerät einstellt.</summary>
    internal sealed class BeaconStateBar : Panel
    {
        private bool good;

        public ModernButton Tune { get; } = new ModernButton("", ButtonKind.Primary) { Visible = false };
        public string StateText { get; private set; } = "";

        public BeaconStateBar()
        {
            Dock = DockStyle.Top;
            Height = Px(36);
            DoubleBuffered = true;
            ResizeRedraw = true;
            Tune.Height = Px(28);
            Controls.Add(Tune);
        }

        public void Show(string text, bool isGood, string button)
        {
            if (text == StateText && isGood == good && button == Tune.Text && Tune.Visible == (button.Length > 0)) return;
            StateText = text;
            good = isGood;
            if (button.Length > 0) { Tune.Text = button; Tune.Width = TextRenderer.MeasureText(button, Tune.Font).Width + Px(28); }
            Tune.Visible = button.Length > 0;
            PerformLayout();
            Invalidate();
        }

        public void ApplyTheme() { BackColor = Theme.Current.Surface; Invalidate(true); }

        /// <summary>Die Schaltfläche steht direkt hinter dem Text, im schmalen Fenster am rechten Rand.</summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int text = TextRenderer.MeasureText(StateText, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            Tune.Location = new Point(System.Math.Max(0, System.Math.Min(Px(38) + text, Width - Tune.Width - Px(8))), (Height - Tune.Height) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Surface);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(good ? t.Success : t.Warn)) e.Graphics.FillEllipse(dot, Px(10), Height / 2 - Px(4), Px(8), Px(8));
            int right = Tune.Visible ? Tune.Left - Px(8) : Width - Px(8);
            TextRenderer.DrawText(e.Graphics, StateText, Font, new Rectangle(Px(26), 0, right - Px(26), Height), good ? t.Muted : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}
