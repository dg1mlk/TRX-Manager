using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Ft991aBackup
{
    public sealed class Theme
    {
        public bool IsDark;
        public Color Bg, Surface, Surface2, Hover, Border, Text, Muted, Accent, AccentHover, Warn, WarnHover,
                     Changed, Error, Selection, GridLine, Header, LogBg, Success, Danger;
        /// <summary>Eingabefeld auf einer Fläche.</summary>
        public Color Field;

        public static readonly Theme Dark = new Theme
        {
            IsDark = true,
            Bg = Hex("#121417"), Surface = Hex("#1C1F24"), Surface2 = Hex("#2A2E35"), Hover = Hex("#383D46"), Field = Hex("#121417"),
            Border = Hex("#30353D"), Text = Hex("#E8EAEE"), Muted = Hex("#959CA7"),
            Accent = Hex("#4C8DF6"), AccentHover = Hex("#6AA1F8"), Warn = Hex("#E0892B"), WarnHover = Hex("#EBA052"),
            Changed = Hex("#4A4120"), Error = Hex("#5C2B2B"), Selection = Hex("#253A5C"), GridLine = Hex("#282C33"),
            Header = Hex("#1C1F24"), LogBg = Hex("#1C1F24"), Success = Hex("#4CC38A"), Danger = Hex("#F0564D")
        };

        public static readonly Theme Light = new Theme
        {
            IsDark = false,
            Bg = Hex("#ECEEF2"), Surface = Hex("#FFFFFF"), Surface2 = Hex("#DFE4EB"), Hover = Hex("#D0D7E0"), Field = Hex("#F3F5F8"),
            Border = Hex("#D3D9E1"), Text = Hex("#1D2127"), Muted = Hex("#626A76"),
            Accent = Hex("#2563EB"), AccentHover = Hex("#1D4ED8"), Warn = Hex("#D97706"), WarnHover = Hex("#B45309"),
            Changed = Hex("#FFF4C2"), Error = Hex("#FFD9D9"), Selection = Hex("#D3E2FC"), GridLine = Hex("#ECEEF2"),
            Header = Hex("#FFFFFF"), LogBg = Hex("#FFFFFF"), Success = Hex("#187A43"), Danger = Hex("#CF222E")
        };

        public static Theme Current = Dark;

        /// <summary>"dark", "light" oder "radio".</summary>
        public string Name = "dark";
        /// <summary>FT-991A-Stil: Schrift und Akzentfarbe wie am Gerät, sonst wie das dunkle Design.</summary>
        public bool RadioStyle;
        /// <summary>Anzeigen im Kopf, in jedem Design dunkel.</summary>
        public static readonly Color Display = Hex("#0B0E12");

        /// <summary>Farben laut Menü 006 DISPLAY COLOR: 0 BLUE … 6 SKY BLUE.</summary>
        public static readonly string[] DisplayColorNames = { "Blau", "Grau", "Grün", "Orange", "Lila", "Rot", "Himmelblau" };
        private static readonly string[] DisplayColorHex = { "#2F8CFF", "#AEB8C6", "#3DDC84", "#FF9A2E", "#B07CFF", "#FF5A52", "#4FD1FF" };

        static Theme() { Dark.Name = "dark"; Light.Name = "light"; }

        /// <summary>Design im Stil des FT-991A: wie das dunkle Design, Akzent in der Display-Farbe.</summary>
        public static Theme Radio(int displayColor)
        {
            if (displayColor < 0 || displayColor >= DisplayColorHex.Length) displayColor = 0;
            var acc = Hex(DisplayColorHex[displayColor]);
            return new Theme
            {
                Name = "radio", IsDark = true, RadioStyle = true,
                Bg = Dark.Bg, Surface = Dark.Surface, Surface2 = Dark.Surface2, Hover = Dark.Hover, Field = Dark.Field,
                Border = Dark.Border, Text = Dark.Text, Muted = Dark.Muted,
                Accent = acc, AccentHover = Mix(acc, Color.White, 0.2f),
                Warn = Hex("#C8372D"), WarnHover = Hex("#DE4C41"),
                Changed = Dark.Changed, Error = Dark.Error, Selection = Mix(Dark.Surface, acc, 0.26f), GridLine = Dark.GridLine,
                Header = Dark.Header, LogBg = Dark.LogBg, Success = Dark.Success, Danger = Dark.Danger
            };
        }

        public static Theme ByName(string name, int displayColor)
        {
            if (name == "light") return Light;
            if (name == "radio") return Radio(displayColor);
            return Dark;
        }

        public static Color Mix(Color a, Color b, float amount)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }

        internal static Color Hex(string h) { return ColorTranslator.FromHtml(h); }

        /// <summary>Windows-Einstellung „App-Modus dunkel“?</summary>
        public static bool WindowsUsesDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return true; }
        }

        // ------------------------------------------------------------ Windows-Integration

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dunkle Titelleiste (Windows 10 1809+ / 11).</summary>
        public static void ApplyTitleBar(Form f, bool dark)
        {
            if (!f.IsHandleCreated) return;
            int v = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
            }
            catch { }
        }

        /// <summary>Dunkle Bildlaufleisten für ein Steuerelement und seine Kinder.</summary>
        public static void ApplyScrollbars(Control c, bool dark)
        {
            try
            {
                if (c.IsHandleCreated) SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                foreach (Control ch in c.Controls)
                    if (ch is ScrollBar && ch.IsHandleCreated) SetWindowTheme(ch.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Farben für Kontextmenüs.</summary>
    public sealed class ThemedColorTable : ProfessionalColorTable
    {
        private Theme T { get { return Theme.Current; } }
        public override Color ToolStripDropDownBackground { get { return T.Surface; } }
        public override Color MenuBorder { get { return T.Border; } }
        public override Color MenuItemBorder { get { return T.Selection; } }
        public override Color MenuItemSelected { get { return T.Selection; } }
        public override Color ImageMarginGradientBegin { get { return T.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return T.Surface; } }
        public override Color ImageMarginGradientEnd { get { return T.Surface; } }
        public override Color SeparatorDark { get { return T.Border; } }
        public override Color SeparatorLight { get { return T.Border; } }
    }

    /// <summary>Start, Running und Silent: Taste „Live“ (startet, verbunden, keine Antwort), Farben in jedem Design gleich und gut lesbar.</summary>
    public enum ButtonKind { Normal, Primary, Warn, Tab, Ghost, Segment, Danger, Start, Running, Silent }

    /// <summary>Flache Schaltfläche mit abgerundeten Ecken.</summary>
    public class ModernButton : Button
    {
        public ButtonKind Kind = ButtonKind.Normal;
        public bool Checked; // für Tab-Schaltflächen und Umschaltleisten
        private bool hover, down;
        /// <summary>Mit der Taste links bzw. rechts daneben zu einer Gruppe verbunden: dort keine runden Ecken.</summary>
        public bool JoinLeft, JoinRight;

        public ModernButton(string text, ButtonKind kind = ButtonKind.Normal)
        {
            Text = text;
            Kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Font = kind == ButtonKind.Primary || kind == ButtonKind.Warn ? new Font("Segoe UI Semibold", 9.5f) : new Font("Segoe UI", 9.5f);
            Height = kind == ButtonKind.Tab ? Px(38) : Px(34);
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, Px(8), 0);
            FitWidth();
        }

        /// <summary>Platz links und rechts neben der Schrift eines Reiters, zusammen.</summary>
        public static readonly int TabPadding = Px(24);
        /// <summary>Breite der Zahl rechts neben der Schrift eines Reiters, samt Abstand.</summary>
        internal static readonly int BadgeWidth = Px(24);
        /// <summary>Zahl auf grünem Grund im Reiter, 0 = keine. Den Platz dafür gibt das Hauptfenster.</summary>
        internal int Badge { get => badge; set { if (badge != value) { badge = value; Invalidate(); } } }
        private int badge;
        private static readonly int TabInset = Px(4);

        public void FitWidth()
        {
            Width = TextRenderer.MeasureText(Text, Font).Width + (Kind == ButtonKind.Tab ? TabPadding : Px(30));
        }

        private static readonly Color RunningFace = Theme.Hex("#187A43"), RunningHover = Theme.Hex("#1E8A4D"), SilentText = Theme.Hex("#121417");

        private const TextFormatFlags TextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

        /// <summary>Sichtbarer Rand der Schrift im Knopf, von dessen linker Kante aus (Right = Spalte hinter dem letzten Bildpunkt).</summary>
        internal virtual (int Left, int Right) Ink { get { return TextInk.Measure(Text, Font, Size, TextFlags); } }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitWidth(); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            BarSurface.PaintBehind(g, this);

            Color bg, fg;
            switch (Kind)
            {
                case ButtonKind.Primary: bg = hover ? t.AccentHover : t.Accent; fg = Color.White; break;
                case ButtonKind.Warn: bg = hover ? t.WarnHover : t.Warn; fg = Color.White; break;
                // im Gerätedesign kann der Akzent grün oder orange sein: „Start“ bleibt dort blau
                case ButtonKind.Start: bg = t.RadioStyle ? (hover ? Theme.Dark.AccentHover : Theme.Dark.Accent) : hover ? t.AccentHover : t.Accent; fg = Color.White; break;
                case ButtonKind.Running: bg = hover ? RunningHover : RunningFace; fg = Color.White; break;
                case ButtonKind.Silent: bg = hover ? Theme.Dark.WarnHover : Theme.Dark.Warn; fg = SilentText; break;
                case ButtonKind.Danger: bg = t.Danger; fg = Color.White; break;
                case ButtonKind.Tab: bg = Checked ? t.Selection : hover ? t.Surface2 : Color.Transparent; fg = Checked ? (t.IsDark ? Theme.Mix(t.Accent, Color.White, 0.55f) : t.Accent) : hover ? t.Text : t.Muted; break;
                case ButtonKind.Ghost: bg = hover ? t.Surface2 : Color.Transparent; fg = Tag is Color tagColor ? tagColor : t.Text; break; // Tag = eigene Schriftfarbe (z. B. ⏻)
                case ButtonKind.Segment: bg = Checked ? (hover ? t.AccentHover : t.Accent) : hover ? t.Surface2 : Color.Transparent; fg = Checked ? Color.White : Theme.Mix(t.Muted, t.Text, 0.75f); break;
                default: bg = hover ? t.Hover : t.Surface2; fg = t.Text; break;
            }
            if (!Enabled) { fg = t.Muted; if (Kind != ButtonKind.Tab && Kind != ButtonKind.Ghost && bg.A > 0) bg = Blend(bg, BarSurface.Behind(this), 0.55f); }
            if (down && Enabled && bg.A > 0) bg = Blend(bg, Color.Black, 0.15f);

            // Der gewählte Reiter ist eine Pille, etwas niedriger als die Zeile
            var face = Kind == ButtonKind.Tab ? Rectangle.Inflate(ClientRectangle, 0, -TabInset) : Rectangle.FromLTRB(JoinLeft ? -Px(8) : 0, 0, Width + (JoinRight ? Px(8) : 0), Height);
            if (bg.A > 0) PaintFace(g, face, bg, Kind == ButtonKind.Tab ? face.Height / 2 : Px(6));

            if (JoinLeft) using (var p = new Pen(BarSurface.Behind(this))) g.DrawLine(p, 0, 0, 0, Height);
            var textRect = ClientRectangle;
            if (badge > 0)
            {
                textRect.Width -= BadgeWidth;
                int size = Px(18), textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags | TextFormatFlags.NoPadding).Width;
                var round = new Rectangle((textRect.Width + textWidth) / 2 + Px(6), (Height - size) / 2, size, size);
                using (var b = new SolidBrush(t.Success)) g.FillEllipse(b, round);
                using (var f = new Font("Segoe UI Semibold", 8.25f)) TextRenderer.DrawText(g, badge.ToString(), f, round, t.IsDark ? Color.Black : Color.White, TextFlags | TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(g, Text, Font, textRect, fg, TextFlags);

            if (Focused && ShowFocusCues && Kind != ButtonKind.Tab)
                using (var p = new Pen(t.Accent, Px(1.5f)))
                using (var path = Theme.RoundRect(new RectangleF(1.5f, 1.5f, Width - Px(3.5f), Height - Px(3.5f)), Px(5))) g.DrawPath(p, path);
        }

        /// <summary>Fläche einer Taste malen (auch für die Tasten − und + der Regler).</summary>
        internal static void PaintFace(Graphics g, Rectangle area, Color face, int radius)
        {
            var r = new RectangleF(area.X + 0.5f, area.Y + 0.5f, area.Width - 1.5f, area.Height - 1.5f);
            using (var path = Theme.RoundRect(r, radius))
            using (var b = new SolidBrush(face)) g.FillPath(b, path);
        }

        private static Color Blend(Color a, Color b, float amount)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }
    }

    /// <summary>Auswahlliste, die den Farben des Themes folgt.</summary>
    public class ModernCombo : ComboBox
    {
        public ModernCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = Px(24);
            Font = new Font("Segoe UI", 9.5f);
            Margin = new Padding(0, Px(4), Px(14), 0);
        }

        /// <summary>Gesperrt malt Windows innen einen hellen Rahmen in der Systemfarbe; der passt nicht zum dunklen Thema.</summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000F || Enabled) return; // WM_PAINT
            using (var g = Graphics.FromHwnd(Handle))
            using (var p = new Pen(BackColor))
            {
                var inner = new Rectangle(1, 1, Width - 3 - SystemInformation.HorizontalScrollBarArrowWidth, Height - 3);
                g.DrawRectangle(p, inner);
                inner.Inflate(-1, -1);
                g.DrawRectangle(p, inner);
            }
        }

        /// <summary>Lautsprecher vor dem gewählten Eintrag, statt einer Beschriftung daneben.</summary>
        public bool SpeakerIcon;

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var t = Theme.Current;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool sel = (e.State & DrawItemState.Selected) != 0 && !edit;
            using (var b = new SolidBrush(sel ? t.Selection : BarSurface.On(this) ? BarSurface.Field : t.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
            int left = Px(4);
            if (edit && SpeakerIcon)
            {
                left = Px(27);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float x = e.Bounds.X + Px(6), y = e.Bounds.Y + e.Bounds.Height / 2f;
                var color = Enabled ? BarSurface.Caption : t.Muted;
                using (var b = new SolidBrush(color))
                    e.Graphics.FillPolygon(b, new[] { new PointF(x, y - Px(2.5f)), new PointF(x + Px(3), y - Px(2.5f)), new PointF(x + Px(7.5f), y - Px(6)), new PointF(x + Px(7.5f), y + Px(6)), new PointF(x + Px(3), y + Px(2.5f)), new PointF(x, y + Px(2.5f)) });
                using (var p = new Pen(color, Px(1.4f))) { e.Graphics.DrawArc(p, x + Px(5), y - Px(3.5f), Px(6), Px(7), -55, 110); e.Graphics.DrawArc(p, x + Px(4), y - Px(6.5f), Px(11), Px(13), -55, 110); }
                e.Graphics.SmoothingMode = SmoothingMode.None;
            }
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, Convert.ToString(Items[e.Index]), Font,
                    new Rectangle(e.Bounds.X + left, e.Bounds.Y, e.Bounds.Width - left, e.Bounds.Height),
                    Enabled ? t.Text : t.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Anzeige im Stil des FT-991A-Displays: Betriebsart, Kanal, Frequenz, Mode.</summary>
    public class RadioDisplay : Control
    {
        /// <summary>Gemeinsame Höhe aller Anzeigen im Kopfbereich (Display, S-Meter, Balken, Wasserfall).</summary>
        public static readonly int HeaderBoxHeight = Px(68);
        /// <summary>Platz für VFO/MEM und Kanal links, für Betriebsart und Leistung rechts.</summary>
        private static readonly int LeftPart = Px(62), RightPart = Px(62);
        private RadioStatus status;
        private string modeText = "", filter = "";
        private readonly Font big = new Font("Bahnschrift SemiBold", 22f);
        private readonly Font small = new Font("Bahnschrift", 9f);
        private readonly Font tag = new Font("Bahnschrift SemiBold", 8.5f);
        /// <summary>Für lange Betriebsarten wie „DATA-USB“, die sonst am Rand abgeschnitten wären.</summary>
        private readonly Font tagNarrow = new Font("Bahnschrift SemiBold Condensed", 8.5f);

        public RadioDisplay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            staleTx.Tick += (s, e) => TxOff();
            Disposed += (s, e) => staleTx.Dispose();
            // so schmal wie möglich: links VFO/MEM, rechts Betriebsart, dazwischen die längste Frequenz des Geräts
            var rig = RigProfiles.Current;
            string longest = rig.InRxRange(1296000000) ? "0000.000.00" : rig.InRxRange(145000000) ? "000.000.00" : "00.000.00";
            Size = new Size(LeftPart + "0123456789".Max(d => TextRenderer.MeasureText(longest.Replace('0', d), big, Size.Empty, TextFormatFlags.NoPadding).Width) + RightPart, HeaderBoxHeight);
        }

        public void SetStatus(RadioStatus s, string mode)
        {
            // Beim Senden wird der Filter nicht gelesen: In derselben Betriebsart gilt der letzte weiter
            string keep = s != null && s.Valid && status != null && status.Mode == s.Mode ? filter : "";
            status = s; modeText = mode ?? "";
            filter = s != null && s.Valid ? s.Filter ?? keep : "";
            staleTx.Stop();
            TxLit = s != null && s.Valid && s.Transmitting;
            txUnconfirmed = TxLit && s.TxUnconfirmed;
            if (TxLit && !txUnconfirmed) staleTx.Start();
            if (PreviewHz > 0 && s != null && s.Valid && s.FrequencyHz == PreviewHz) PreviewHz = 0;
            Invalidate();
        }

        /// <summary>Rote Anzeige „TX“ leuchtet: Das Gerät hat zuletzt gemeldet, dass es sendet.</summary>
        internal bool TxLit { get; private set; }
        private bool txUnconfirmed;
        /// <summary>Kommt nichts Neues mehr vom Gerät (z. B. während „Aus Gerät lesen“), gilt „sendet“ nicht weiter.</summary>
        private readonly Timer staleTx = new Timer { Interval = 5000 };

        /// <summary>
        /// Verbindung weg oder keine neuen Meldungen: „TX“ löschen, der Zustand ist unbekannt. Ausnahme: Das Ende eines Sendens
        /// wurde nicht bestätigt, dann bleibt die Warnung stehen, bis das Gerät wieder etwas meldet.
        /// </summary>
        public void TxOff()
        {
            staleTx.Stop();
            if (!TxLit || txUnconfirmed) return;
            TxLit = false;
            Invalidate();
        }

        // ------------------------------------------------------------ Bedienung: Frequenz eingeben, mit dem Mausrad abstimmen, Betriebsart wählen

        /// <summary>Beim schnellen Abstimmen das Ziel anzeigen, bis das Gerät es meldet; 0 = Gerätestand.</summary>
        public long PreviewHz;
        /// <summary>Eingegebene Frequenz (Hz) – Enter im Eingabefeld.</summary>
        public event Action<long> FrequencyEntered;
        /// <summary>Mausrad über einer Ziffer: neue Frequenz (Hz).</summary>
        public event Action<long> FrequencyStepped;
        /// <summary>Betriebsart aus dem Menü gewählt (z. B. "USB", "DATA-USB").</summary>
        public event Action<string> ModeSelected;
        /// <summary>Filter aus dem Menü gewählt (Wert von RigProfile.FilterFunc).</summary>
        public event Action<string> FilterSelected;
        /// <summary>Ungültige Eingabe oder Hinweis für das Protokoll.</summary>
        public event Action<string> Info;

        private string shownFreq = "";
        private int freqX, freqY;
        private TextBox editor;
        private readonly ContextMenuStrip modeMenu = new ContextMenuStrip();
        private readonly ToolTip tip = new ModernTip();

        private bool On { get { return status != null && status.Valid; } }
        private long ShownHz { get { return PreviewHz > 0 ? PreviewHz : On ? status.FrequencyHz : 0; } }
        private Rectangle ModeRect { get { return new Rectangle(Width - Px(58), 0, Px(58), Height); } }
        /// <summary>Zeile mit dem Filter unter der Betriebsart (eigenes Menü); leer = kein Filter gemeldet.</summary>
        private Rectangle FilterRect { get { return FilterText.Length > 0 ? new Rectangle(Width - Px(60), Px(25), Px(60), Px(18)) : Rectangle.Empty; } }
        /// <summary>Gezeigter Filter, z. B. „FIL2 10k“; "" = keiner.</summary>
        internal string FilterText
        {
            get
            {
                if (!On || filter.Length == 0) return "";
                string name = RigProfiles.Current.FilterName(filter);
                int hz = FilterWidth.FilterHz(status.Mode, filter);
                return name.Length == 0 || hz <= 0 ? name : name + " " + (hz < 1000 ? hz.ToString(System.Globalization.CultureInfo.InvariantCulture) : (hz / 1000.0).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + "k");
            }
        }
        private Rectangle FreqRect { get { return new Rectangle(Px(60), 0, Width - Px(60) - Px(58), Height); } }

        /// <summary>Schrittweite (Hz) der Ziffer unter x im Frequenztext „145.600.00“; 0 = keine Ziffer.</summary>
        private long StepAt(int x)
        {
            if (shownFreq.Length == 0) return 0;
            using (var g = CreateGraphics())
            {
                int digitsRight = shownFreq.Count(char.IsDigit);
                for (int i = 0; i < shownFreq.Length; i++)
                {
                    if (!char.IsDigit(shownFreq[i])) continue;
                    digitsRight--;
                    int x0 = freqX + (i == 0 ? 0 : TextRenderer.MeasureText(g, shownFreq.Substring(0, i), big, Size.Empty, TextFormatFlags.NoPadding).Width);
                    int x1 = freqX + TextRenderer.MeasureText(g, shownFreq.Substring(0, i + 1), big, Size.Empty, TextFormatFlags.NoPadding).Width;
                    if (x >= x0 - Px(2) && x < x1 + Px(2)) return (long)Math.Pow(10, digitsRight + 1); // letzte Ziffer = 10 Hz
                }
            }
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = On && (ModeRect.Contains(e.Location) || FreqRect.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            tip.SetToolTip(this, L.T("Klick auf die Frequenz: eingeben  ·  Mausrad über einer Ziffer: abstimmen  ·  Klick auf die Betriebsart: wählen") + (FilterText.Length > 0 ? "  ·  " + L.T("Klick auf den Filter: wählen") : ""));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!On || editor != null) return;
            long step = StepAt(e.X);
            if (step == 0) step = 1000;
            long f = ShownHz + Math.Sign(e.Delta) * step;
            if (!RigControl.InRxRange(f)) return;
            PreviewHz = f; Invalidate();
            var h = FrequencyStepped; if (h != null) h(f);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!On || e.Button != MouseButtons.Left) return;
            if (FilterRect.Contains(e.Location)) ShowFilterMenu();
            else if (ModeRect.Contains(e.Location)) ShowModeMenu();
            else if (FreqRect.Contains(e.Location)) BeginEdit();
        }

        private void ShowFilterMenu()
        {
            var rig = RigProfiles.Current;
            modeMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            modeMenu.Items.Clear();
            modeMenu.BackColor = Theme.Current.Surface;
            foreach (var v in rig.FilterChoices(status.Mode))
            {
                bool cur = v == filter;
                string value = v;
                var it = new ToolStripMenuItem(FilterWidth.FilterText(status.Mode, v)) { Checked = cur, ForeColor = cur ? Theme.Current.Accent : Theme.Current.Text };
                if (cur) it.Font = new Font(modeMenu.Font, FontStyle.Bold);
                it.Click += (s, e) => FilterSelected?.Invoke(value);
                modeMenu.Items.Add(it);
            }
            if (modeMenu.Items.Count > 0) modeMenu.Show(this, new Point(Width - Px(58), Height));
        }

        private void ShowModeMenu()
        {
            modeMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            modeMenu.Items.Clear();
            modeMenu.BackColor = Theme.Current.Surface;
            foreach (var m in RigProfiles.Current.ModeChoices)
            {
                bool cur = m == modeText;
                var it = new ToolStripMenuItem(RigProfiles.ModeName(m)) { Checked = cur, ForeColor = cur ? Theme.Current.Accent : Theme.Current.Text };
                if (cur) it.Font = new Font(modeMenu.Font, FontStyle.Bold);
                string mode = m;
                it.Click += (s, e) => { var h = ModeSelected; if (h != null) h(mode); };
                modeMenu.Items.Add(it);
            }
            modeMenu.Show(this, new Point(Width - Px(58), Height));
        }

        /// <summary>Eingabefeld über der Frequenz öffnen (auch per Tastenkürzel aus dem Hauptfenster).</summary>
        public void BeginEdit()
        {
            if (!On || editor != null) return;
            var t = Theme.Current;
            editor = new TextBox
            {
                Font = new Font("Bahnschrift SemiBold", 16f), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right,
                BackColor = Color.FromArgb(20, 24, 30), ForeColor = Color.White, Text = RigControl.FormatMHz(ShownHz)
            };
            editor.SetBounds(Px(64), (Height - Px(34)) / 2, Width - Px(64) - Px(62), Px(34));
            editor.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndEdit(); }
            };
            editor.LostFocus += (s, e) => BeginInvoke(new Action(EndEdit));
            Controls.Add(editor);
            editor.Focus(); editor.SelectAll();
        }

        private void CommitEdit()
        {
            if (editor == null) return;
            long hz = RigControl.ParseFrequency(editor.Text);
            if (hz == 0 || !RigControl.InRxRange(hz))
            {
                editor.BackColor = Color.FromArgb(90, 24, 24);
                var i = Info; if (i != null) i(RigProfiles.Current == RigProfiles.IcR8500 ? L.F("Ungültige Frequenz: „{0}“ – Empfangsbereich 0,1–2000 MHz; ab 1000 MHz mit Einheit eingeben (z. B. „1296 MHz“).", editor.Text)
                    : RigProfiles.Current == RigProfiles.Ic910h ? L.F("Ungültige Frequenz: „{0}“ – Empfangsbereich 136–174 MHz, 420–480 MHz und mit der Einheit UX-910 1240–1320 MHz.", editor.Text)
                    : L.F("Ungültige Frequenz: „{0}“ – Empfangsbereich 0,03–56 MHz, 118–164 MHz, 420–470 MHz.", editor.Text));
                return;
            }
            EndEdit();
            var h = FrequencyEntered; if (h != null) h(hz);
        }

        private void EndEdit()
        {
            if (editor == null) return;
            var ed = editor; editor = null;
            Controls.Remove(ed); ed.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color panel = Theme.Display;
            using (var path = Theme.RoundRect(r, Px(8)))
            using (var b = new SolidBrush(panel)) g.FillPath(b, path);
            bool on = status != null && status.Valid;
            Color fg = on ? Color.FromArgb(235, 242, 250) : Color.FromArgb(90, 96, 104);
            Color acc = on ? t.Accent : Color.FromArgb(70, 76, 84);

            // links: Betriebsart (VFO/MEM/MT) und Kanal
            string st = on ? status.StateText : "– –";
            int dy = (Height - Px(52)) / 2; // Inhalt ist für 52 px ausgelegt und wird mittig gesetzt
            var tagRect = new RectangleF(Px(10), Px(9) + dy, Px(44), Px(15));
            using (var path = Theme.RoundRect(tagRect, Px(3)))
            using (var b = new SolidBrush(acc)) g.FillPath(b, path);
            TextRenderer.DrawText(g, st, tag, Rectangle.Round(tagRect), on ? Color.Black : panel,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string ch = on && status.State != '0' ? "CH " + (status.MemoryKey != null && status.MemoryKey.Contains("-") ? status.MemoryKey : Ft991a.ChannelLabel(int.Parse(status.Channel))) : on ? "VFO-A" : "";
            TextRenderer.DrawText(g, ch, small, new Point(Px(10), Px(27) + dy), acc, TextFormatFlags.NoPadding);

            // darunter: rot „TX“, nur beim Senden. Der Platz ist immer frei, beim Umschalten verschiebt sich nichts
            if (TxLit)
            {
                var txRect = new RectangleF(Px(10), Px(42) + dy, Px(44), Px(14));
                using (var path = Theme.RoundRect(txRect, Px(3)))
                using (var b = new SolidBrush(Color.FromArgb(225, 30, 38))) g.FillPath(b, path);
                TextRenderer.DrawText(g, "TX", tag, Rectangle.Round(txRect), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            // Mitte: Frequenz im Gerätestil 145.600.00
            string f = on ? FormatFreq(SendsShifted ? status.Shift.TxHz : ShownHz) : "---.---.--";
            var sz = TextRenderer.MeasureText(g, f, big, Size.Empty, TextFormatFlags.NoPadding);
            int fx = Width - RightPart - sz.Width;
            shownFreq = on ? f : ""; freqX = fx; freqY = (Height - sz.Height) / 2;
            TextRenderer.DrawText(g, f, big, new Point(fx, (Height - sz.Height) / 2), fg, TextFormatFlags.NoPadding);

            // klein darüber: Ablage oder Split mit der Sendefrequenz (Wunsch DG1MLK 2026-12-30). Beim Abstimmen gilt die alte Sendefrequenz nicht mehr
            ShiftText = ShiftLine();
            if (ShiftText.Length > 0)
            {
                int cut = ShiftText.IndexOf(' '), y = Math.Max(Px(2), freqY - Px(9));
                string sign = cut > 0 ? ShiftText.Substring(0, cut) : ShiftText;
                TextRenderer.DrawText(g, sign, tag, new Point(fx + Px(2), y), Color.FromArgb(255, 178, 46), TextFormatFlags.NoPadding);
                if (cut > 0)
                    TextRenderer.DrawText(g, ShiftText.Substring(cut + 1), small, new Point(fx + Px(10) + TextRenderer.MeasureText(g, sign, tag, Size.Empty, TextFormatFlags.NoPadding).Width, y),
                        Color.FromArgb(200, 206, 214), TextFormatFlags.NoPadding);
            }

            // rechts: Mode
            bool meter = on && status.SMeter >= 0;
            string filterShown = FilterText;
            bool three = filterShown.Length > 0; // Betriebsart, Filter, Leistung untereinander
            string modeShown = on ? RigProfiles.ModeName(modeText) + " ▾" : "";
            bool narrow = TextRenderer.MeasureText(g, modeShown, tag, Size.Empty, TextFormatFlags.NoPadding).Width > Px(58);
            TextRenderer.DrawText(g, modeShown, narrow ? tagNarrow : tag, three ? new Rectangle(Width - Px(60), Px(6), Px(58), Px(18)) : new Rectangle(Width - Px(60), meter ? Px(10) + dy : 0, Px(58), meter ? Px(18) : Height), acc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (three)
            {
                bool tight = TextRenderer.MeasureText(g, filterShown, small, Size.Empty, TextFormatFlags.NoPadding).Width > Px(56);
                TextRenderer.DrawText(g, filterShown, tight ? tagNarrow : small, FilterRect, Color.FromArgb(200, 206, 214),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            // unter der Betriebsart die Sendeleistung (Signalstärke zeigt das S-Meter im Kopfbereich)
            if (meter && status.PowerW > 0)
                TextRenderer.DrawText(g, status.PowerW + " W", small, new Rectangle(Width - Px(60), three ? Px(45) : Px(31) + dy, Px(58), Px(14)), Color.FromArgb(150, 158, 168),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }

        /// <summary>Gezeigter Hinweis über der Frequenz, z. B. „DUP− TX 6.574.00“; "" = keiner.</summary>
        internal string ShiftText { get; private set; } = "";
        /// <summary>Gezeigte Frequenz als Text, für den Selbsttest.</summary>
        internal string FrequencyText { get { return shownFreq; } }

        /// <summary>Gerade wird mit Ablage oder Split gesendet: Groß steht dann wie im Display des Geräts die Sendefrequenz.</summary>
        private bool SendsShifted { get { return TxLit && PreviewHz == 0 && status.Shift is { Active: true, TxHz: > 0 }; } }

        private string ShiftLine()
        {
            var s = On ? status.Shift : null;
            return s == null || !s.Active ? "" : s.TxHz > 0 && PreviewHz == 0 && !SendsShifted ? s.Sign + " TX " + FormatFreq(s.TxHz) : s.Sign;
        }

        private static string FormatFreq(long hz)
        {
            long mhz = hz / 1000000, khz = hz / 1000 % 1000, rest = hz % 1000 / 10;
            return mhz + "." + khz.ToString("000") + "." + rest.ToString("00");
        }
    }

    /// <summary>Schmaler Fortschrittsbalken.</summary>
    public class ProgressLine : Control
    {
        private int value, maximum = 100;
        public ProgressLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Px(4);
        }
        public int Value { get { return value; } set { this.value = Math.Max(0, Math.Min(value, maximum)); Invalidate(); } }
        public int Maximum { get { return maximum; } set { maximum = Math.Max(1, value); Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(Value > 0 ? t.Surface2 : (Parent != null ? Parent.BackColor : t.Bg));
            if (Value > 0)
                using (var b = new SolidBrush(t.Accent))
                    e.Graphics.FillRectangle(b, 0, 0, (int)(Width * (Value / (double)Maximum)), Height);
        }
    }
}
