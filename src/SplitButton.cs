// Taste mit Pegel: links ein/aus, der Pfeil rechts öffnet nur den Regler (Leiste oben: NR, NB, COMP).
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Zweigeteilte Taste. Umgeschaltet wird nur, wenn Drücken und Loslassen beide links vom Pfeil liegen; der Pfeil, die rechte Maustaste und
    /// Alt+Pfeil ab öffnen den Regler und schalten nie.
    /// </summary>
    internal sealed class SplitButton : ModernButton
    {
        public static readonly int ArrowWidth = Px(20);
        public event Action? ArrowClick;
        private bool pressedArrow, hoverArrow;

        public SplitButton(string text) : base(text) { }

        protected override Rectangle TextArea => new(0, 0, Width - ArrowWidth, Height);
        internal bool OnArrow(int x) => x >= Width - ArrowWidth;

        protected override void OnMouseDown(MouseEventArgs e) { pressedArrow = OnArrow(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (hoverArrow == OnArrow(e.X)) return;
            hoverArrow = !hoverArrow;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { hoverArrow = false; base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right && ClientRectangle.Contains(e.Location)) ArrowClick?.Invoke();
        }

        protected override void OnClick(EventArgs e)
        {
            if (e is MouseEventArgs m)
            {
                if (pressedArrow != OnArrow(m.X)) return; // über die Grenze gerutscht: nichts tun
                if (pressedArrow) { ArrowClick?.Invoke(); return; }
            }
            base.OnClick(e);
        }

        /// <summary>Für den Selbsttest: links drücken bei downX, loslassen bei upX.</summary>
        internal void Press(int downX, int upX)
        {
            pressedArrow = OnArrow(downX);
            OnClick(new MouseEventArgs(MouseButtons.Left, 1, upX, Height / 2, 0));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != (Keys.Alt | Keys.Down)) return base.ProcessCmdKey(ref msg, keyData);
            ArrowClick?.Invoke();
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var t = Theme.Current;
            var g = e.Graphics;
            bool on = Kind == ButtonKind.Primary;
            var color = !Enabled ? t.Muted : on ? Color.White : hoverArrow ? t.Text : Theme.Mix(t.Muted, t.Text, 0.5f);
            int x = Width - ArrowWidth;
            using (var p = new Pen(Color.FromArgb(on ? 120 : 70, color))) g.DrawLine(p, x, Px(7), x, Height - Px(8));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = x + ArrowWidth / 2f - Px(0.5f), cy = Height / 2f;
            using (var p = new Pen(color, Px(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(cx - Px(4f), cy - Px(2f)), new PointF(cx, cy + Px(2f)), new PointF(cx + Px(4f), cy - Px(2f)) });
        }
    }

    /// <summary>
    /// Regler unter einer Taste mit Pfeil. Bewusst kein Menü und kein eigenes Fenster: Das Hauptfenster bleibt aktiv (PTT läuft weiter), und Esc
    /// schließt ihn, beendet aber wie immer auch das Senden.
    /// </summary>
    internal sealed class LevelPopup : Panel, IMessageFilter
    {
        private readonly LiveFunc func;
        private readonly Control owner;
        private readonly Label caption = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft }, value = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleRight };
        internal readonly MiniSlider Slider;
        public event Action? CloseRequested;

        /// <summary>Zweites Mikrofon (am PC): eigene Zeile, dazu je Zeile eine Taste zum Schalten. Sonst null.</summary>
        internal readonly ModernButton? RadioKey, PcKey;
        internal readonly MiniSlider? PcSlider;
        private readonly Label? pcValue;

        /// <param name="withPc">Die Taste gilt gerade dem Mikrofon am PC: beide Mikrofone zeigen.</param>
        public LevelPopup(LiveFunc func, Control owner, bool withPc = false)
        {
            (this.func, this.owner) = (func, owner);
            var t = Theme.Current;
            DoubleBuffered = true;
            BackColor = t.Surface;
            Font = owner.Font;
            Slider = new MiniSlider { Min = func.Min, Max = func.Max, Step = func.Step, KeyWidth = Px(22), BackColor = t.Surface };
            (caption.Text, caption.ForeColor, value.ForeColor) = (owner.AccessibleName ?? func.Label, t.Muted, t.Text);
            caption.BackColor = value.BackColor = t.Surface;
            Size = new Size(Px(276), Px(44));
            caption.SetBounds(Px(10), Px(8), Px(54), Px(28));
            Slider.SetBounds(Px(64), Px(11), Px(144), Px(22));
            value.SetBounds(Px(212), Px(8), Px(54), Px(28));
            Controls.AddRange(new Control[] { caption, Slider, value });
            if (!withPc) return;
            // oben das Mikrofon, für das die Taste gerade gilt
            int key = Px(124), row = Px(36), shift = key + Px(8) - Px(54);
            Size = new Size(Width + shift, Height + row);
            caption.Visible = false;
            foreach (var c in new Control[] { Slider, value }) c.Location = new Point(c.Left + shift, c.Top + row);
            PcSlider = new MiniSlider { Min = 0, Max = Digital.SpeechCompressor.MaxLevel, KeyWidth = Px(22), BackColor = t.Surface, Value = VoiceProcessor.Level };
            PcSlider.SetBounds(Slider.Left, Slider.Top - row, Slider.Width, Slider.Height);
            pcValue = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleRight, ForeColor = t.Text, BackColor = t.Surface, Bounds = new Rectangle(value.Left, value.Top - row, value.Width, value.Height) };
            PcKey = new ModernButton(L.T("Mikrofon am PC")) { AutoSize = false, Bounds = new Rectangle(Px(10), Px(8), key, Px(28)), BackColor = t.Surface };
            RadioKey = new ModernButton(L.T("Mikrofon am Gerät")) { AutoSize = false, Bounds = new Rectangle(Px(10), Px(8) + row, key, Px(28)), BackColor = t.Surface };
            PcKey.Click += (s, e) => VoiceProcessor.On = !VoiceProcessor.On;
            PcSlider.Changing += v => VoiceProcessor.Level = v;
            PcSlider.Committed += v => VoiceProcessor.Level = v;
            Controls.AddRange(new Control[] { PcKey, PcSlider, pcValue, RadioKey });
            ShowStates(false);
        }

        /// <summary>Welche der beiden Mikrofone verdichtet werden.</summary>
        public void ShowStates(bool radioOn)
        {
            if (PcKey is null || RadioKey is null) return;
            PcKey.Kind = VoiceProcessor.On ? ButtonKind.Primary : ButtonKind.Normal;
            RadioKey.Kind = radioOn ? ButtonKind.Primary : ButtonKind.Normal;
            if (!PcSlider!.Dragging) PcSlider.Value = VoiceProcessor.Level;
            pcValue!.Text = VoiceProcessor.Level.ToString(CultureInfo.CurrentCulture);
            PcKey.Invalidate(); RadioKey.Invalidate();
        }

        /// <summary>Wert vom Gerät oder vom Regler selbst; null oder „?“ = unbekannt.</summary>
        public void ShowValue(string? text)
        {
            bool known = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v);
            if (known && !Slider.Dragging) Slider.Value = v;
            Slider.Known = known;
            value.Text = known ? func.Display(text) : "–";
        }

        /// <summary>Rechtsbündig unter die Taste, immer ganz im Fenster.</summary>
        public void ShowAt(Form form)
        {
            var at = new Point(owner.Width, owner.Height);
            for (Control? c = owner; c != null && c != form; c = c.Parent) at.Offset(c.Location); // ohne Umweg über den Bildschirm: gilt auch, bevor das Fenster zu sehen ist
            Location = new Point(Math.Max(Px(4), Math.Min(at.X - Width, form.ClientSize.Width - Width - Px(4))), at.Y + Px(4));
            form.Controls.Add(this);
            BringToFront();
            form.Resize += OnFormResize;
            form.Deactivate += OnFormResize;
            Application.AddMessageFilter(this);
            Disposed += (s, e) =>
            {
                Application.RemoveMessageFilter(this);
                form.Resize -= OnFormResize;
                form.Deactivate -= OnFormResize;
            };
        }

        private void OnFormResize(object? sender, EventArgs e) => CloseRequested?.Invoke();

        /// <summary>Gerade verstellt und noch nicht bestätigt: jetzt gilt der Wert.</summary>
        public void Commit() { Slider.CommitNow(); PcSlider?.CommitNow(); }

        /// <summary>Klick daneben oder Esc schließt. Die Nachricht geht trotzdem normal weiter; die eigene Taste regelt ihre Klicks selbst.</summary>
        public bool PreFilterMessage(ref Message m)
        {
            const int KeyDown = 0x100, LeftDown = 0x201, RightDown = 0x204, NcLeftDown = 0xA1;
            if (m.Msg == KeyDown ? (Keys)(int)m.WParam == Keys.Escape
                : m.Msg is LeftDown or RightDown or NcLeftDown && !Over(this) && !Over(owner)) CloseRequested?.Invoke();
            return false;
        }

        private static bool Over(Control c) => c.ClientRectangle.Contains(c.PointToClient(MousePosition));

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var p = new Pen(Theme.Current.Border);
            e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }
}
