// Bedienelemente für die Bedienzeilen im Reiter „Digital“ (Entwurf A, Auswahl DG1MLK 2026-12-29): alle gleich hoch, runde Ecken, eigene Farben.
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Eingelassenes Feld mit runden Ecken; Rahmen für Textfeld, Zahlenfeld und Umschaltleiste.</summary>
    public class FieldPanel : Panel, IBarField
    {
        /// <summary>Einheitliche Höhe der Bedienelemente auf der Zeile.</summary>
        public static readonly int FieldHeight = Px(34);
        internal static readonly int Radius = Px(6);

        public FieldPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Height = FieldHeight;
            Margin = Padding.Empty;
        }

        /// <summary>Rahmen hervorheben: Eingabe im Feld.</summary>
        protected bool Active { get; private set; }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); Active = true; Invalidate(); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); Active = false; Invalidate(); }

        public virtual void ApplyTheme()
        {
            BackColor = BarSurface.Field;
            ForeColor = Theme.Current.Text;
            Invalidate(true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            BarSurface.PaintBehind(e.Graphics, this);
            using (var path = Outline(Size))
            using (var fill = new SolidBrush(BarSurface.Field))
            {
                var keep = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(fill, path);
                e.Graphics.SmoothingMode = keep;
            }
            Border(e.Graphics, Size, Active);
        }

        internal static GraphicsPath Outline(Size size) => Theme.RoundRect(new RectangleF(0.5f, 0.5f, size.Width - 1.5f, size.Height - 1.5f), Radius);

        internal static void Border(Graphics g, Size size, bool active)
        {
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Outline(size))
            using (var pen = new Pen(active ? Theme.Current.Accent : BarSurface.Line)) g.DrawPath(pen, path);
            g.SmoothingMode = keep;
        }
    }

    /// <summary>Textfeld im Programmdesign, wahlweise mit einem Knopf am rechten Ende.</summary>
    internal sealed class TextField : FieldPanel
    {
        private readonly TextBox box;
        private readonly Control? button;
        private string note = "";

        /// <summary>Kurze Angabe rechts im Feld vor dem Knopf, z. B. „4 Teile · 1:00“.</summary>
        public string Note { get => note; set { if (note == value) return; note = value; PerformLayout(); Invalidate(); } }
        private int NoteWidth => note.Length == 0 ? 0 : TextRenderer.MeasureText(note, NoteFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(14);
        private static readonly Font NoteFont = new("Segoe UI", 9f);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (note.Length > 0) TextRenderer.DrawText(e.Graphics, note, NoteFont, new Rectangle(End - NoteWidth, 0, NoteWidth - Px(7), Height), BarSurface.Caption,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        /// <summary>Hier endet der Platz für Schrift und Angabe.</summary>
        private int End => button?.Left ?? Width;

        public TextField(TextBox box, Control? button = null)
        {
            (this.box, this.button) = (box, button);
            box.BorderStyle = BorderStyle.None;
            Controls.Add(box);
            box.FontChanged += (s, e) => PerformLayout();
            if (button is null) return;
            Controls.Add(button);
            button.SizeChanged += (s, e) => PerformLayout();
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (box.Enabled) box.Focus(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (box is null) return;
            button?.SetBounds(Math.Max(0, Width - button.Width - Px(4)), Px(4), button.Width, Height - Px(8));
            box.SetBounds(Px(9), (Height - box.Height) / 2, Math.Max(Px(10), End - Px(15) - NoteWidth), box.Height);
        }

        public override void ApplyTheme()
        {
            base.ApplyTheme();
            box.BackColor = BarSurface.Field;
            box.ForeColor = Theme.Current.Text;
        }
    }

    /// <summary>Zahlenfeld mit den Tasten − und + an den Enden, statt des hellen Windows-Zahlenfelds.</summary>
    internal sealed class NumberBox : FieldPanel
    {
        private const int FirstDelay = 400, RepeatDelay = 80;
        private static readonly int KeyWidth = Px(24);
        private readonly TextBox box = new() { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Right, MaxLength = 6, Font = new Font("Segoe UI", 9.5f) };
        private readonly Timer repeat = new();
        private decimal value;
        private int pressed, hover; // −1 = Taste −, +1 = Taste +, 0 = keine

        public decimal Minimum { get; set; }
        public decimal Maximum { get; init; } = 100;
        public decimal Increment { get; init; } = 1;
        /// <summary>Einheit hinter der Zahl, z. B. „Hz“.</summary>
        public string Unit { get; init; } = "";
        public event EventHandler? ValueChanged;

        private int DigitsWidth => TextRenderer.MeasureText(Maximum.ToString("0", CultureInfo.InvariantCulture), box.Font).Width;
        private int UnitWidth => Unit.Length == 0 ? 0 : TextRenderer.MeasureText(Unit, box.Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(3);
        /// <summary>Breite, bei der Zahl und Einheit zwischen die Tasten passen.</summary>
        public void FitWidth() => Width = 2 * KeyWidth + DigitsWidth + UnitWidth + Px(10);

        public NumberBox()
        {
            Controls.Add(box);
            box.Leave += (s, e) => Commit();
            box.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true; };
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode is Keys.Up or Keys.Down) { Step(e.KeyCode == Keys.Up ? 1 : -1); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { Commit(); box.SelectAll(); e.SuppressKeyPress = true; }
            };
            box.MouseWheel += (s, e) => { Wheel(e.Delta); if (e is HandledMouseEventArgs h) h.Handled = true; };
            repeat.Tick += (s, e) => { repeat.Interval = RepeatDelay; Step(pressed); };
        }

        /// <summary>Auch eine noch nicht bestätigte Eingabe zählt, so wie sie nach dem Verlassen des Feldes gälte.</summary>
        public decimal Value
        {
            get => decimal.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) ? Math.Clamp(typed, Minimum, Maximum) : value;
            set
            {
                value = Math.Clamp(value, Minimum, Maximum);
                bool changed = this.value != value;
                this.value = value;
                string shown = this.value.ToString("0", CultureInfo.InvariantCulture);
                if (box.Text != shown) box.Text = shown;
                if (changed) ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void Commit() => Value = Value;

        /// <summary>Ein Schritt wie mit den Tasten, auf glatte Schritte.</summary>
        internal void Step(int direction)
        {
            if (!Enabled || direction == 0) { Release(); return; }
            Value = Math.Clamp(Value + direction * Increment, Minimum, Maximum);
        }

        private void Wheel(int delta) { if (delta != 0) Step(Math.Sign(delta)); }
        private int KeyAt(int x) => x < KeyWidth ? -1 : x >= Width - KeyWidth ? 1 : 0;
        private void Release() { repeat.Stop(); if (pressed == 0) return; pressed = 0; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (KeyAt(e.X) is not (not 0 and var key)) { box.Focus(); return; }
            pressed = key;
            Invalidate();
            Step(key);
            repeat.Interval = FirstDelay;
            repeat.Start();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int key = ClientRectangle.Contains(e.Location) ? KeyAt(e.X) : 0;
            if (pressed != 0 && key != pressed) Release();
            if (hover == key) return;
            hover = key;
            Cursor = key != 0 ? Cursors.Hand : Cursors.IBeam;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e) { Release(); base.OnMouseUp(e); }
        protected override void OnMouseLeave(EventArgs e) { Release(); hover = 0; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); if (e is HandledMouseEventArgs h) h.Handled = true; }
        protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) Release(); base.OnMouseCaptureChanged(e); }
        protected override void OnVisibleChanged(EventArgs e) { if (!Visible) Release(); base.OnVisibleChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Release(); Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (box is null) return;
            int digits = DigitsWidth, x = (Width - digits - UnitWidth) / 2;
            box.SetBounds(x, (Height - box.Height) / 2, digits, box.Height);
        }

        public override void ApplyTheme()
        {
            base.ApplyTheme();
            box.BackColor = BarSurface.Field;
            box.ForeColor = Theme.Current.Text;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var t = Theme.Current;
            var g = e.Graphics;
            var keep = g.Save();
            using (var path = Outline(Size))
            {
                g.SetClip(path);
                foreach (int key in new[] { -1, 1 })
                {
                    var r = new Rectangle(key < 0 ? 0 : Width - KeyWidth, 0, KeyWidth, Height);
                    if (Enabled && (hover == key || pressed == key))
                        using (var b = new SolidBrush(BarSurface.Face(pressed == key))) g.FillRectangle(b, r);
                    int cx = r.Left + r.Width / 2, cy = Height / 2;
                    using (var b = new SolidBrush(Enabled ? t.Text : t.Muted))
                    {
                        g.FillRectangle(b, cx - Px(4), cy, Px(9), 1);
                        if (key > 0) g.FillRectangle(b, cx, cy - Px(4), 1, Px(9));
                    }
                }
            }
            g.Restore(keep);
            if (Unit.Length > 0)
                TextRenderer.DrawText(g, Unit, box.Font, new Rectangle(box.Right + Px(3), 0, Width - KeyWidth - box.Right - Px(3), Height), Enabled ? BarSurface.Caption : t.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            Border(g, Size, Active);
        }

        protected override void Dispose(bool disposing) { if (disposing) repeat.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Umschaltleiste: Knöpfe der Art <see cref="ButtonKind.Segment"/> in einem gemeinsamen Feld. In schmalen Fenstern bricht sie um.</summary>
    internal sealed class SegmentBar : FlowLayoutPanel, IBarField
    {
        public SegmentBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            WrapContents = true;
            Padding = new Padding(Px(3));
            Margin = Padding.Empty;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            BarSurface.PaintBehind(e.Graphics, this);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = FieldPanel.Outline(Size))
            using (var fill = new SolidBrush(BarSurface.Field)) e.Graphics.FillPath(fill, path);
            FieldPanel.Border(e.Graphics, Size, false);
        }
    }

    /// <summary>Obere Zeile: Umschaltleiste links, daneben wahlweise ein Zusatz, eine Gruppe rechts; passt beides nicht nebeneinander, steht die Gruppe darunter.</summary>
    internal sealed class ModeRow : Panel, IBarSurface
    {
        private static readonly int PadX = Digital.DigitalPage.BarSide, PadY = Px(6), Gap = Px(16);
        /// <summary>Abstand zur nächsten Fläche.</summary>
        private static readonly int Below = Px(8);
        private readonly SegmentBar left;
        private readonly Control right;
        /// <summary>Zusätze direkt neben der Umschaltleiste (FT8: „DXpedition“, JS8: Geschwindigkeit), höchstens einer ist zu sehen.</summary>
        private readonly Control[] extras;

        public ModeRow(SegmentBar left, Control right, params Control[] extras)
        {
            (this.left, this.right, this.extras) = (left, right, extras);
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Top;
            Height = FieldPanel.FieldHeight + 2 * PadY;
            Controls.Add(left);
            Controls.Add(right);
            foreach (var c in extras) { c.Visible = false; Controls.Add(c); }
        }

        public int BarSize => Height;
        private static readonly int ExtraGap = Px(10);
        /// <summary>Gezeigter Zusatz, null = keiner. Gilt auch, bevor das Fenster zu sehen ist (Visible wäre dann noch falsch).</summary>
        internal Control? Extra
        {
            get => extra;
            set
            {
                if (extra == value) return;
                extra = value;
                foreach (var c in extras) c.Visible = c == value;
                PerformLayout();
            }
        }
        private Control? extra;
        /// <summary>Gruppe rechts weglassen: Im Contest-Modus gibt es keine Frequenztabelle, die sie filtern könnte.</summary>
        internal bool WithoutRight { get => withoutRight; set { if (withoutRight == value) return; withoutRight = value; right.Visible = !value; PerformLayout(); } }
        private bool withoutRight;
        /// <summary>Platz für diesen Zusatz freihalten, solange keiner gezeigt wird: FT4 bricht dann genauso um wie FT8.</summary>
        internal Control? Reserved { get => reserved; set { if (reserved == value) return; reserved = value; PerformLayout(); } }
        private Control? reserved;
        /// <summary>Darunter folgt keine weitere Bedienzeile, die Fläche endet hier.</summary>
        public bool Last { get => last; set { if (last == value) return; last = value; PerformLayout(); Invalidate(); } }
        private bool last;

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Areas.Ground);
            Areas.PaintBar(e.Graphics, Width, 0, Height - (last ? Below : 0), true, last);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (left is null || right is null || Width <= 2 * PadX) return;
            int inner = Width - 2 * PadX;
            var group = right.GetPreferredSize(Size.Empty);
            var bar = left.GetPreferredSize(Size.Empty);
            if (bar.Width > inner) bar = left.GetPreferredSize(new Size(inner, 0));
            left.SetBounds(PadX, PadY, bar.Width, bar.Height);
            int used = bar.Width, bottom = left.Bottom;
            var beyond = extra ?? reserved;
            if (beyond is not null)
            {
                var size = beyond.GetPreferredSize(Size.Empty);
                bool next = used + ExtraGap + size.Width <= inner;
                beyond.SetBounds(next ? left.Right + ExtraGap : PadX, next ? PadY : bottom + PadY, size.Width, size.Height);
                used = next ? used + ExtraGap + size.Width : size.Width;
                bottom = Math.Max(bottom, beyond.Bottom);
            }
            if (withoutRight)
            {
                int only = bottom + PadY + (last ? Below : 0);
                if (Height != only) Height = only;
                return;
            }
            bool beside = used + Gap + group.Width <= inner;
            int top = beside ? beyond?.Top ?? PadY : bottom + PadY;
            right.SetBounds(beside ? Width - PadX - group.Width : PadX, top, group.Width, group.Height);
            int height = Math.Max(bottom, right.Bottom) + PadY + (last ? Below : 0);
            if (Height != height) Height = height;
        }
    }

    /// <summary>Haken im Programmdesign.</summary>
    internal sealed class ModernCheck : CheckBox
    {
        private static readonly int BoxSize = Px(17);
        private bool hover;

        public ModernCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = true;
            Font = new Font("Segoe UI", 9.5f);
            Cursor = Cursors.Hand;
        }

        public override Size GetPreferredSize(Size proposed) =>
            new(BoxSize + Px(7) + TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + Px(3), FieldPanel.FieldHeight);

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            BarSurface.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, (Height - BoxSize) / 2 + 0.5f, BoxSize - 1, BoxSize - 1);
            var fill = !Checked ? BarSurface.Field : !Enabled ? t.Muted : hover ? t.AccentHover : t.Accent;
            using (var path = Theme.RoundRect(r, Px(4)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(Checked ? fill : hover && Enabled || Focused && ShowFocusCues ? t.Accent : BarSurface.Line)) g.DrawPath(p, path);
            }
            if (Checked)
                using (var p = new Pen(Color.White, Px(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(r.X + Px(4), r.Y + Px(8.2f)), new PointF(r.X + Px(7), r.Y + Px(11.2f)), new PointF(r.X + Px(12), r.Y + Px(5)) });
            if (Focused && ShowFocusCues)
                using (var p = new Pen(t.Accent) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, BoxSize + Px(4), Px(5), Width - BoxSize - Px(6), Height - Px(11));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(BoxSize + Px(7), 0, Width - BoxSize - Px(7), Height), Enabled ? t.Text : t.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Hinweis beim Darüberfahren in den Farben des Programms statt weiß; lange Texte brechen um.</summary>
    public sealed class ModernTip : ToolTip
    {
        private static readonly int MaxWidth = Px(460), PadX = Px(10), PadY = Px(7);
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
        private static readonly Font Shown = new Font("Segoe UI", 9f);

        public ModernTip()
        {
            OwnerDraw = true;
            AutoPopDelay = 15000;
            Popup += (s, e) => { if (e.AssociatedControl != null && GetToolTip(e.AssociatedControl) is { Length: > 0 } text) e.ToolTipSize = SizeOf(text); };
            Draw += (s, e) => Paint(e.Graphics, e.Bounds, e.ToolTipText);
        }

        internal static Size SizeOf(string text)
        {
            var size = TextRenderer.MeasureText(text, Shown, new Size(MaxWidth, 0), Flags);
            return new Size(size.Width + 2 * PadX, size.Height + 2 * PadY);
        }

        internal static void Paint(Graphics g, Rectangle r, string? text)
        {
            var t = Theme.Current;
            using (var b = new SolidBrush(t.IsDark ? t.Surface2 : t.Surface)) g.FillRectangle(b, r);
            using (var p = new Pen(BarSurface.Line)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            TextRenderer.DrawText(g, text, Shown, Rectangle.Inflate(r, -PadX, -PadY), t.Text, Flags);
        }
    }
}
