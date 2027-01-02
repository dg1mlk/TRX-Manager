// Live-Reiter: DTMF-Tastatur neben „Senden“ (Wunsch und Wahl DG1MLK 2027-01-02: Folge eintippen, dann „Senden“).
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>
    /// Eingabefeld, gespeicherte Folgen, „Senden“ und 16 Tasten. Die Tasten füllen das Feld, gesendet wird erst mit „Senden“. Läuft schon PTT, geht jede Taste
    /// sofort hinaus. Steht in der Karte „DTMF“ oder, wenn dafür kein Platz ist, im kleinen Fenster (<see cref="DtmfWindow"/>).
    /// </summary>
    internal sealed class DtmfPad : Panel
    {
        private static readonly int Row = Px(30), Space = Px(6);
        internal readonly TextBox Code = new() { BorderStyle = BorderStyle.None, MaxLength = Dtmf.MaxLength, CharacterCasing = CharacterCasing.Upper, Font = new Font("Segoe UI Semibold", 11f), AccessibleName = L.T("DTMF-Folge") };
        internal readonly MouseButton Erase = new("⌫") { Visible = false, AccessibleName = L.T("Letztes Zeichen löschen") }, More = new("▾") { AccessibleName = L.T("Gespeicherte Folgen") }, Send = new(L.T("Senden")) { Kind = ButtonKind.Primary };
        internal readonly MouseButton[] Keys = Dtmf.Keys.Select(c => new MouseButton(c.ToString()) { Font = new Font("Segoe UI Semibold", 11f) }).ToArray();
        private readonly Panel field = new(); // Grund hinter Feld und Löschtaste
        private readonly string sendText;
        private readonly ContextMenuStrip menu = new() { Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable()), ShowImageMargin = false, ShowCheckMargin = true };
        private readonly ModernTip tip = new();
        private readonly DtmfMemory memory;
        private bool ready, talking, sending;
        private char sounding;

        /// <summary>„Senden“ gedrückt.</summary>
        internal event Action<string>? SendPressed;
        /// <summary>„Stopp“ gedrückt.</summary>
        internal event Action? StopPressed;
        /// <summary>Taste gedrückt, während PTT läuft.</summary>
        internal event Action<char>? KeyWhileTalking;
        internal int ToneMs => memory.ToneMs;

        internal DtmfPad(DtmfMemory memory)
        {
            this.memory = memory;
            DoubleBuffered = true;
            memory.Load();
            sendText = TextRenderer.MeasureText(L.T("Senden"), Send.Font).Width > Px(72) ? "TX" : L.T("Senden"); // „Trasmissione“ nähme dem Feld den Platz
            field.Controls.AddRange(new Control[] { Code, Erase });
            Controls.AddRange(new Control[] { field, More, Send });
            Controls.AddRange(Keys);
            foreach (var key in Keys) key.Click += (s, e) => Press(key.Text[0]);
            Code.KeyPress += (s, e) => e.Handled = !char.IsControl(e.KeyChar) && !Dtmf.Keys.Contains(char.ToUpperInvariant(e.KeyChar)) || e.KeyChar == '\r';
            Code.TextChanged += (s, e) =>
            {
                string clean = Dtmf.Clean(Code.Text); // eingefügter Text
                if (clean != Code.Text) { Code.Text = clean; Code.SelectionStart = clean.Length; }
                Follow();
            };
            Erase.Click += (s, e) => { if (Code.TextLength > 0) { Code.Text = Code.Text[..^1]; Code.SelectionStart = Code.TextLength; } };
            Send.Click += (s, e) => { if (sending) StopPressed?.Invoke(); else if (Code.TextLength > 0) SendPressed?.Invoke(Code.Text); };
            More.Click += (s, e) => { FillMenu(); menu.Show(More, new Point(More.Width, More.Height), ToolStripDropDownDirection.BelowLeft); };
            tip.SetToolTip(Send, L.T("Schaltet auf Senden, gibt die Folge mit gleich langen Tönen und Pausen aus und geht zurück auf Empfang. Ein Mikrofon ist dafür nicht nötig."));
            tip.SetToolTip(More, L.T("Gespeicherte Folgen und Länge der Töne"));
            Follow();
            ApplyTheme();
        }

        private void Press(char key)
        {
            if (talking) { KeyWhileTalking?.Invoke(key); return; }
            if (sending || Code.TextLength >= Dtmf.MaxLength) return;
            Code.AppendText(key.ToString());
        }

        /// <param name="ready">Gerät verbunden und bereit.</param>
        /// <param name="talking">PTT läuft: Tasten senden sofort.</param>
        /// <param name="sending">DTMF geht hinaus.</param>
        /// <param name="own">Eigener Durchgang für die Folge, von Anfang bis Ende.</param>
        internal void Follow(bool ready, bool talking, bool sending, bool own, char sounding)
        {
            (this.ready, this.talking, this.sending) = (ready, talking, sending || own);
            if (this.sounding != sounding)
            {
                this.sounding = sounding;
                foreach (var key in Keys) Set(key, key.Text[0] == sounding ? ButtonKind.Primary : ButtonKind.Normal);
            }
            bool locked = this.sending && !talking;
            foreach (var key in Keys) if (key.Enabled == locked) key.Enabled = !locked;
            if (Code.ReadOnly != this.sending) { Code.ReadOnly = this.sending; Code.BackColor = Theme.Current.Surface2; }
            Follow();
        }
        private void Follow()
        {
            string text = sending ? L.T("Stopp") : sendText;
            if (Send.Text != text) { var at = Send.Bounds; Send.Text = text; Send.Bounds = at; } // die Schrift bestimmt sonst die Breite
            Set(Send, sending ? ButtonKind.Danger : ButtonKind.Primary);
            Send.Enabled = sending || ready && Code.TextLength > 0;
            Erase.Visible = !sending && Code.TextLength > 0; // gesperrt höbe er sich vom Feld ab. Nicht vorher abfragen: unsichtbare Eltern melden immer false
            More.Enabled = !sending && !talking; // „Eingabe speichern“ öffnet ein Fenster, das beendete PTT
        }

        private static void Set(ModernButton b, ButtonKind kind) { if (b.Kind != kind) { b.Kind = kind; b.Invalidate(); } }

        // ------------------------------------------------------------ gespeicherte Folgen

        internal ContextMenuStrip FillMenu()
        {
            memory.Load(); // ein anderes Fenster hat vielleicht etwas gespeichert
            menu.Items.Clear();
            foreach (var (name, code) in memory.Entries)
            {
                var item = new ToolStripMenuItem(name.Replace("&", "&&")) { ShortcutKeyDisplayString = code };
                item.Click += (s, e) => { Code.Text = code; Code.SelectionStart = code.Length; };
                menu.Items.Add(item);
            }
            if (memory.Entries.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("Noch keine Folge gespeichert")) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem(L.T("Eingabe speichern …"), null, (s, e) => Store()) { Enabled = Code.TextLength > 0 });
            var remove = new ToolStripMenuItem(L.T("Folge löschen")) { Enabled = memory.Entries.Count > 0 };
            foreach (var (name, code) in memory.Entries) remove.DropDownItems.Add(new ToolStripMenuItem(name.Replace("&", "&&"), null, (s, e) => Try(() => memory.Remove(name))) { ShortcutKeyDisplayString = code });
            menu.Items.Add(remove);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem(L.F("Töne langsamer ({0} ms)", Dtmf.SlowMs), null, (s, e) => Try(() => memory.SetSlow(memory.ToneMs != Dtmf.SlowMs))) { Checked = memory.ToneMs == Dtmf.SlowMs });
            void Paint(ToolStripItemCollection items) { foreach (ToolStripItem i in items) { i.ForeColor = Theme.Current.Text; if (i is ToolStripMenuItem m) Paint(m.DropDownItems); } }
            Paint(menu.Items);
            menu.BackColor = Theme.Current.Surface;
            return menu;
        }

        private void Store()
        {
            string code = Code.Text;
            using var dialog = new DtmfNameDialog(code, memory.Entries.Where(e => e.Code == code).Select(e => e.Name).FirstOrDefault() ?? "");
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK) Try(() => memory.Add(dialog.EnteredName, code));
        }

        private static void Try(Action save)
        {
            try { save(); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { MessageBox.Show(ex.Message, "TRX-Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ------------------------------------------------------------ Aussehen

        protected override void OnResize(EventArgs e) { base.OnResize(e); Place(); }

        private void Place()
        {
            if (Keys is null || Width <= 0) return; // Aufruf aus dem Konstruktor der Basisklasse
            int key = (Width - 3 * Space) / 4, more = Px(26), send = Math.Max(Px(66), Math.Max(TextRenderer.MeasureText(sendText, Send.Font).Width, TextRenderer.MeasureText(L.T("Stopp"), Send.Font).Width) + Px(10));
            int room = Width - send - more - 2 * Space;
            Send.SetBounds(Width - send, 0, send, Row);
            More.SetBounds(room + Space, 0, more, Row);
            field.SetBounds(Px(6), Px(2), room - Px(8), Row - Px(4));
            Erase.SetBounds(field.Width - Px(24), 0, Px(24), field.Height);
            Code.SetBounds(Px(2), (field.Height - Code.PreferredHeight) / 2, Erase.Left - Px(4), Code.PreferredHeight);
            int top = Row + Px(8), high = Math.Max(Px(20), (Height - top - 3 * Space) / 4);
            for (int i = 0; i < Keys.Length; i++) Keys[i].SetBounds(i % 4 * (key + Space), top + i / 4 * (high + Space), key, high);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            ModernButton.PaintFace(e.Graphics, new Rectangle(0, 0, More.Left - Space, Row), Theme.Current.Surface2, Px(6));
        }

        internal void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            (Code.BackColor, Code.ForeColor) = (t.Surface2, t.Text);
            field.BackColor = t.Surface2;
            Erase.Invalidate();
            foreach (Control c in Controls) { if (c is ModernButton) c.BackColor = t.Surface; c.Invalidate(); }
            Invalidate();
        }

        protected override void Dispose(bool disposing) { if (disposing) { menu.Dispose(); tip.Dispose(); } base.Dispose(disposing); }
    }

    /// <summary>Gespeicherte Folgen und Länge der Töne, für alle Fenster gemeinsam. Zeile 1: Länge in ms, dann je Zeile „Name¦Folge“.</summary>
    internal sealed class DtmfMemory(string? file)
    {
        internal const int NameLength = 30;
        internal List<(string Name, string Code)> Entries { get; private set; } = [];
        internal int ToneMs { get; private set; } = Dtmf.NormalMs;

        internal void Load()
        {
            try
            {
                if (file is null || SafeFile.ReadLinesOrEmpty(file) is not { Length: > 0 } lines) return;
                ToneMs = lines[0].Trim() == Dtmf.SlowMs.ToString(CultureInfo.InvariantCulture) ? Dtmf.SlowMs : Dtmf.NormalMs;
                Entries = lines.Skip(1).Select(l => l.Split('¦')).Where(p => p.Length == 2 && p[0].Trim().Length > 0 && Dtmf.Clean(p[1]).Length > 0).Select(p => (p[0].Trim(), Dtmf.Clean(p[1]))).ToList();
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        internal static string CleanName(string name)
        {
            name = string.Concat(name.Where(c => !char.IsControl(c) && c != '¦')).Trim();
            return name.Length > NameLength ? name[..NameLength].Trim() : name;
        }

        /// <summary>Derselbe Name ersetzt die alte Folge.</summary>
        internal void Add(string name, string code)
        {
            if (CleanName(name) is not { Length: > 0 } clean || Dtmf.Clean(code) is not { Length: > 0 } tones) return;
            Change(() =>
            {
                int at = Entries.FindIndex(e => string.Equals(e.Name, clean, StringComparison.CurrentCultureIgnoreCase));
                if (at < 0) Entries.Add((clean, tones)); else Entries[at] = (clean, tones);
            });
        }

        internal void Remove(string name) => Change(() => Entries.RemoveAll(e => e.Name == name));
        internal void SetSlow(bool slow) => Change(() => ToneMs = slow ? Dtmf.SlowMs : Dtmf.NormalMs);

        private void Change(Action change)
        {
            if (file is null) { change(); return; }
            SafeFile.Exclusive(file, () =>
            {
                Load();
                change();
                SafeFile.WriteAllLines(file, Entries.Select(e => e.Name + "¦" + e.Code).Prepend(ToneMs.ToString(CultureInfo.InvariantCulture)));
                return true;
            });
        }
    }

    /// <summary>Name für eine Folge.</summary>
    internal sealed class DtmfNameDialog : Form
    {
        private readonly TextBox name = new() { MaxLength = DtmfMemory.NameLength, BorderStyle = BorderStyle.FixedSingle };
        internal string EnteredName => name.Text;

        internal DtmfNameDialog(string code, string last)
        {
            var t = Theme.Current;
            Text = L.T("DTMF-Folge speichern");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            (BackColor, ForeColor, Font) = (t.Surface, t.Text, new Font("Segoe UI", 9.5f));
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);
            int edge = Px(20), width = Px(360);
            var title = new Label { Text = L.F("Name für {0}", code), AutoEllipsis = true, UseMnemonic = false };
            title.SetBounds(edge, Px(16), width - 2 * edge, Px(22));
            name.SetBounds(edge, Px(44), width - 2 * edge, name.Height);
            (name.BackColor, name.ForeColor, name.Text, name.AccessibleName) = (t.Surface2, t.Text, last, L.T("Name"));
            var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
            var save = new ModernButton(L.T("Speichern"), ButtonKind.Primary) { DialogResult = DialogResult.OK };
            int y = name.Bottom + Px(18);
            cancel.Location = new Point(width - edge - cancel.Width, y);
            save.Location = new Point(cancel.Left - Px(8) - save.Width, y);
            Controls.AddRange(new Control[] { title, name, save, cancel });
            ClientSize = new Size(width, y + cancel.Height + Px(16));
            (AcceptButton, CancelButton) = (save, cancel);
            void Check() => save.Enabled = DtmfMemory.CleanName(name.Text).Length > 0;
            name.TextChanged += (s, e) => Check();
            Check();
            Shown += (s, e) => { name.Focus(); name.SelectAll(); };
        }
    }

    /// <summary>Kleines Fenster für die Tastatur, wenn im Live-Reiter kein Platz dafür ist. Es wird nur versteckt, nie geschlossen.</summary>
    internal sealed class DtmfWindow : Form
    {
        internal static readonly Size Inside = new(Px(272), Px(232));
        /// <summary>Esc: Senden beenden. false = es lief nichts, dann schließt Esc das Fenster.</summary>
        internal Func<bool>? Stop;

        internal DtmfWindow()
        {
            Text = "DTMF";
            FormBorderStyle = FormBorderStyle.FixedToolWindow; ShowInTaskbar = false; KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = Inside;
            Padding = new Padding(Px(14));
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, Theme.Current.IsDark);
            ApplyTheme();
        }

        internal void ApplyTheme()
        {
            BackColor = Theme.Current.Surface;
            if (IsHandleCreated) Theme.ApplyTitleBar(this, Theme.Current.IsDark);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == System.Windows.Forms.Keys.Escape) { e.Handled = e.SuppressKeyPress = true; if (Stop?.Invoke() != true) Hide(); }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Stop?.Invoke();
            Hide();
        }
    }
}
