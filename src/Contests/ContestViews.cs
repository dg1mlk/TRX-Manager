#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Contests
{
    /// <summary>Gemeinsame Darstellung: Farben der Betriebsarten, Zeiten, Bänder.</summary>
    internal static class ContestText
    {
        internal static readonly Font ChipFont = new("Segoe UI Semibold", 8f), Head = new("Segoe UI Semibold", 10f);
        internal const TextFormatFlags Cell = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        internal static Color Fill(string mode, Theme t) => ColorTranslator.FromHtml(mode switch
        {
            "CW" => t.IsDark ? "#7A6434" : "#F3E2B4",
            "SSB" => t.IsDark ? "#2F6B50" : "#CDEEDA",
            "RTTY" => t.IsDark ? "#2F6478" : "#CBE6F1",
            _ => t.IsDark ? "#5B4A86" : "#E0D6F8"
        });

        internal static Color Ink(Theme t) => t.IsDark ? Color.White : t.Text;

        internal static string Modes(Contest c) => string.Join("/", c.Modes);

        internal static string Bands(Contest c)
        {
            if (c.BandText.Length > 0) return L.T(c.BandText);
            if (c.Bands.Length < 3) return string.Join(", ", c.Bands);
            return c.Bands[0].Replace(" m", "") + "–" + c.Bands[^1]; // mehrere Bänder folgen immer lückenlos aufeinander
        }

        internal static string Day(DateTime at) => at.ToString("ddd dd.MM.", CultureInfo.CurrentCulture);

        /// <summary>„Sa 02.01.  18:00 – So 23:59“, am selben Tag ohne zweiten Wochentag.</summary>
        internal static string Range(DateTime from, DateTime to) => Day(from) + "  " + Clock(from, to);
        internal static string Clock(DateTime from, DateTime to) => from.ToString("HH:mm") + " – " + (to.Date == from.Date ? "" : to.ToString("ddd", CultureInfo.CurrentCulture) + " ") + to.ToString("HH:mm");

        internal static string Until(Occurrence o, DateTime now)
        {
            if (o.Running(now)) return L.T("läuft");
            if (o.Pause(now)) return L.T("Pause");
            var wait = o.Start - now;
            if (wait.TotalHours < 1) return L.F("in {0} min", Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes)));
            int days = (o.Start.ToLocalTime().Date - now.ToLocalTime().Date).Days;
            return days <= 0 ? L.T("heute") : days == 1 ? L.T("morgen") : L.F("in {0} Tagen", days);
        }

        internal static string Span(TimeSpan s)
        {
            s = TimeSpan.FromMinutes(Math.Ceiling(s.TotalMinutes));
            return s.TotalDays >= 3 ? L.F("{0} Tage", (int)s.TotalDays) : s.TotalHours >= 1 ? L.F("{0} h {1} min", (int)s.TotalHours, s.Minutes) : L.F("{0} min", s.Minutes);
        }

        /// <summary>Was man gibt, als Beispiel, und was es bedeutet.</summary>
        internal static (string Sample, string Meaning) Sends(Contest c, string mode, string locator)
        {
            string report = mode switch { "SSB" => "59", "FT4" or "FT8" => "−10", _ => "599" };
            string Loc(int length) => locator.Length >= length ? locator[..length].ToUpperInvariant() : L.T("Locator");
            return c.Exchange switch
            {
                Exchange.Serial => (report + " 001", L.T("Rapport und laufende Nummer, beginnend mit 001")),
                Exchange.Dok => (report + " DOK", L.T("Rapport und DOK, ohne Mitgliedschaft „NM“. Außerhalb von DL: laufende Nummer")),
                Exchange.CqZone => (report + " 14", L.T("Rapport und CQ-Zone, in Deutschland 14")),
                Exchange.ItuZone => (report + " 28", L.T("Rapport und ITU-Zone, in Deutschland 28")),
                Exchange.Power => (report + " 100", L.T("Rapport und Sendeleistung in Watt")),
                Exchange.SerialLocator => (report + " 001 " + Loc(6), L.T("Rapport, laufende Nummer je Band und sechsstelliger Locator")),
                Exchange.SerialTime => (report + " 001 1749", L.T("Rapport, laufende Nummer und Uhrzeit in UTC")),
                Exchange.SerialOnly => ("001", L.T("Nur die laufende Nummer, beginnend mit 001, kein Rapport")),
                Exchange.ReportGrid => (report + " " + Loc(4), L.T("Gemessener Rapport und vierstelliger Locator")),
                _ => (Loc(4), L.T("Vierstelliger Locator"))
            };
        }
    }

    /// <summary>Die Contests eines Wochenendes als Balken in Ortszeit, mit einer roten Linie für jetzt. Klick oder Pfeiltasten wählen.</summary>
    internal sealed class ContestTimeline : Control
    {
        private static readonly int Top0 = Px(8), HeadHeight = Px(24), AxisHeight = Px(24), RowMax = Px(30), RowMin = Px(18), Side = Px(12);
        private static readonly Font Axis = new("Segoe UI", 8.5f), AxisDay = new("Segoe UI Semibold", 8.5f);
        private List<Occurrence> rows = new();
        private Occurrence? selected;
        private DateTime now, from, to;
        private string title = "";
        public event Action<Occurrence>? Picked;

        public ContestTimeline()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Dock = DockStyle.Fill;
            TabStop = true;
            Font = new Font("Segoe UI", 9.5f);
        }

        /// <summary>Höhe, mit der alle Zeilen bequem Platz haben.</summary>
        internal static int Wanted(int rows) => Top0 + HeadHeight + AxisHeight + Math.Max(1, rows) * RowMax + Px(8);
        /// <summary>Kleinste Höhe, bei der noch jede Zeile lesbar ist.</summary>
        internal static int Least(int rows) => Top0 + HeadHeight + AxisHeight + Math.Max(1, rows) * RowMin + Px(4);

        internal IReadOnlyList<Occurrence> Rows => rows;

        /// <summary>from und to in Ortszeit, volle sechs Stunden.</summary>
        public void Show(string title, List<Occurrence> rows, DateTime from, DateTime to)
        {
            (this.title, this.rows, this.from, this.to) = (title, rows, from, to);
            AccessibleName = title + ": " + string.Join(", ", rows.Select(r => r.Contest.Name));
            Invalidate();
        }

        public void ShowNow(DateTime utc, Occurrence? selection) { (now, selected) = (utc, selection); Invalidate(); }

        private int RowHeight => Math.Clamp((Height - Top0 - HeadHeight - AxisHeight - Px(4)) / Math.Max(1, rows.Count), RowMin, RowMax);
        private int RowsTop => Top0 + HeadHeight + AxisHeight;
        private int NameWidth => Math.Min(Width * 2 / 5, rows.Count == 0 ? 0 : rows.Max(r => TextRenderer.MeasureText(r.Contest.Name, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width) + Px(14));
        private Rectangle Plot { get { int left = Side + NameWidth; return Rectangle.FromLTRB(left, RowsTop, Math.Max(left + Px(40), Width - Side), RowsTop + rows.Count * RowHeight); } }
        private int X(DateTime local, Rectangle plot) => plot.X + (int)Math.Round(plot.Width * Math.Clamp((local - from) / (to - from), 0, 1));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (At(e.Y) is { } o) Picked?.Invoke(o);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = At(e.Y) != null ? Cursors.Hand : Cursors.Default; }
        private Occurrence? At(int y) { int i = y < RowsTop ? -1 : (y - RowsTop) / RowHeight; return i >= 0 && i < rows.Count ? rows[i] : null; }

        protected override bool IsInputKey(Keys key) => key is Keys.Up or Keys.Down || base.IsInputKey(key);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is not (Keys.Up or Keys.Down) || rows.Count == 0) return;
            int i = selected == null ? -1 : rows.IndexOf(selected);
            Picked?.Invoke(rows[Math.Clamp(i + (e.KeyCode == Keys.Down ? 1 : -1), 0, rows.Count - 1)]);
            e.Handled = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(t.Surface);
            int zone = TextRenderer.MeasureText(L.T("Ortszeit"), Axis).Width;
            TextRenderer.DrawText(g, title, ContestText.Head, new Rectangle(Side, Top0, Width - 2 * Side - zone, HeadHeight), t.Text, ContestText.Cell);
            TextRenderer.DrawText(g, L.T("Ortszeit"), Axis, new Rectangle(Width - Side - zone, Top0, zone, HeadHeight), t.Muted, ContestText.Cell | TextFormatFlags.Right);
            if (rows.Count == 0)
            {
                TextRenderer.DrawText(g, L.T("An diesem Wochenende ist in dieser Auswahl kein Contest."), Font, new Rectangle(Side, Top0 + HeadHeight, Width - 2 * Side, RowMax), t.Muted, ContestText.Cell);
                return;
            }
            var plot = Plot;
            int rowHeight = RowHeight;
            // Uhrzeit von jetzt; Beschriftungen der Achse, die darunter lägen, entfallen
            var local = now.ToLocalTime();
            bool inside = local > from && local < to;
            int nowX = X(local, plot), flagWidth = TextRenderer.MeasureText("00:00", AxisDay, Size.Empty, TextFormatFlags.NoPadding).Width + Px(12);
            var flag = inside ? new Rectangle(Math.Clamp(nowX - flagWidth / 2, Side, Math.Max(Side, Width - Side - flagWidth)), Top0 + HeadHeight - Px(1), flagWidth, Px(19)) : Rectangle.Empty;
            // Achse: alle 6 Stunden ein Strich, im schmalen Fenster nur jeder zweite oder vierte beschriftet
            int steps = Math.Max(1, (int)Math.Round((to - from).TotalHours / 6)), each = plot.Width / steps >= Px(64) ? 1 : plot.Width / steps >= Px(34) ? 2 : 4;
            using (var line = new Pen(Theme.Mix(t.Surface, t.Muted, 0.25f)))
                for (int i = 0; i <= steps; i++)
                {
                    var at = from.AddHours(6 * i);
                    int x = plot.X + plot.Width * i / steps;
                    bool midnight = at.Hour == 0;
                    if (each < 4 || midnight) g.DrawLine(line, x, plot.Y - Px(4), x, plot.Bottom);
                    if (i == steps || (each == 1 ? false : at.Hour % (6 * each) != 0)) continue;
                    string text = midnight || i == 0 ? at.ToString("ddd", CultureInfo.CurrentCulture) + (each == 1 ? " " + at.ToString("HH:mm") : "") : at.ToString("HH:mm");
                    int textWidth = TextRenderer.MeasureText(text, midnight ? AxisDay : Axis, Size.Empty, TextFormatFlags.NoPadding).Width;
                    if (inside && x + Px(2) < flag.Right + Px(3) && x + textWidth + Px(5) > flag.Left) continue;
                    TextRenderer.DrawText(g, text, midnight ? AxisDay : Axis, new Point(x + Px(2), Top0 + HeadHeight + Px(1)), midnight ? t.Text : t.Muted, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
            for (int i = 0; i < rows.Count; i++)
            {
                var o = rows[i];
                int y = plot.Y + i * rowHeight;
                bool over = o.Over <= now, sel = o == selected;
                if (sel) Areas.Fill(g, new Rectangle(Side - Px(6), y, Width - 2 * Side + Px(12), rowHeight), Px(5), t.Selection);
                TextRenderer.DrawText(g, o.Contest.Name, Font, new Rectangle(Side, y, NameWidth - Px(8), rowHeight), over ? t.Muted : o.Running(now) ? t.Accent : t.Text, ContestText.Cell);
                var color = ContestText.Fill(o.Contest.Modes[0], t);
                foreach (var (a, b, _) in o.Parts)
                {
                    DateTime la = a.ToLocalTime(), lb = b.ToLocalTime();
                    if (lb <= from || la >= to) continue;
                    int x = X(la, plot), w = Math.Max(Px(5), X(lb, plot) - x);
                    var bar = new Rectangle(x, y + Px(2), w, rowHeight - Px(4));
                    Areas.Fill(g, bar, Math.Min(Px(4), w / 2), over ? Theme.Mix(t.Surface, color, 0.5f) : color);
                    string text = ContestText.Modes(o.Contest);
                    if (TextRenderer.MeasureText(text, Axis, Size.Empty, TextFormatFlags.NoPadding).Width + Px(10) < w)
                        TextRenderer.DrawText(g, text, Axis, new Rectangle(bar.X + Px(7), bar.Y, bar.Width - Px(8), bar.Height), over ? t.Muted : ContestText.Ink(t), ContestText.Cell);
                }
            }
            if (inside)
            {
                using (var p = new Pen(t.Danger, Px(2f))) g.DrawLine(p, nowX, plot.Y - Px(4), nowX, plot.Bottom);
                Areas.Fill(g, flag, Px(4), t.Danger);
                TextRenderer.DrawText(g, local.ToString("HH:mm"), AxisDay, flag, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1));
        }
    }

    /// <summary>Rechte Seite: alles zum gewählten Contest, Bandwahl am Gerät, Ausschreibung und Merken.</summary>
    internal sealed class ContestDetail : Panel
    {
        private static readonly int Side = Px(14);
        private static readonly Font Big = new("Segoe UI Semibold", 13f), Sample = new("Bahnschrift", 15f, FontStyle.Bold), Plain = new("Segoe UI", 9.5f), Strong = new("Segoe UI Semibold", 9.5f);
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.Left;

        private readonly Facts facts;
        private readonly SegmentBar modeBar = new() { WrapContents = false };
        private readonly Label bandLabel = Text0(), rangeLabel = Text0();
        private readonly List<(ModernButton Button, ContestSpot Spot)> bands = new();
        private readonly ModernButton open = new(L.T("Ausschreibung öffnen") + " ↗") { Margin = Padding.Empty }, star = new("") { Margin = Padding.Empty };
        private readonly NoteBox note = new();
        private Occurrence? shown;
        private string mode = "", locator = "";
        private DateTime now;
        private long rigHz;
        private bool favorite, arranging;

        public event Action<ContestSpot>? Tune;
        public event Action? StarPressed, OpenPressed;
        internal string Mode => mode;
        internal IEnumerable<string> BandNames => bands.Select(b => b.Spot.Band);
        internal void PressBand(string band) => Tune?.Invoke(bands.First(b => b.Spot.Band == band).Spot);
        internal void PressMode(string m) => Pick(m);

        private static Label Text0() => new() { AutoSize = false, UseMnemonic = false, Font = Plain };

        public ContestDetail()
        {
            facts = new Facts(this);
            Dock = DockStyle.Fill;
            AutoScroll = true;
            DoubleBuffered = true;
            Controls.AddRange(new Control[] { facts, modeBar, bandLabel, rangeLabel, open, star, note });
            open.Click += (_, _) => OpenPressed?.Invoke();
            star.Click += (_, _) => StarPressed?.Invoke();
        }

        /// <summary>Anderer Termin oder andere Angaben; nur die laufende Zeit ändert <see cref="ShowNow"/>.</summary>
        public void Select(Occurrence? o, bool favorite, string locator, string wantedMode)
        {
            bool other = o?.Contest != shown?.Contest;
            (shown, this.favorite, this.locator) = (o, favorite, locator);
            foreach (Control c in Controls) c.Visible = o != null;
            if (o == null) return;
            if (other)
            {
                mode = o.Contest.Modes.Contains(wantedMode) ? wantedMode : o.Contest.Modes[0];
                BuildModes(o.Contest);
                BuildBands(o.Contest);
                AutoScrollPosition = Point.Empty;
            }
            star.Text = favorite ? "★ " + L.T("gemerkt") : "☆ " + L.T("Merken und erinnern");
            Arrange();
        }

        public void ShowNow(DateTime utc, long hz)
        {
            (now, rigHz) = (utc, hz);
            if (shown == null) return;
            foreach (var (b, s) in bands) { bool on = hz > 0 && s.Contains(hz); if (b.Checked != on) { b.Checked = on; b.Kind = on ? ButtonKind.Primary : ButtonKind.Normal; b.Invalidate(); } }
            facts.Invalidate();
        }

        private void BuildModes(Contest c)
        {
            modeBar.SuspendLayout();
            foreach (Control b in modeBar.Controls.Cast<Control>().ToArray()) b.Dispose();
            if (c.Modes.Length > 1)
                foreach (string m in c.Modes)
                {
                    var b = new ModernButton(m, ButtonKind.Segment) { Height = FieldPanel.FieldHeight - Px(6), Margin = Padding.Empty, Checked = m == mode };
                    b.Click += (_, _) => Pick(m);
                    modeBar.Controls.Add(b);
                }
            modeBar.ResumeLayout();
        }

        private void Pick(string m)
        {
            if (shown == null || m == mode) return;
            mode = m;
            foreach (ModernButton b in modeBar.Controls) { b.Checked = b.Text == m; b.Invalidate(); }
            BuildBands(shown.Contest);
            Arrange();
            ShowNow(now, rigHz);
        }

        private void BuildBands(Contest c)
        {
            foreach (var (b, _) in bands) b.Dispose();
            bands.Clear();
            foreach (string band in c.Bands)
            {
                if (ContestSpot.For(c, mode, band) is not { } spot || !RigControl.InRxRange(spot.TuneHz)) continue;
                var b = new ModernButton(band) { Margin = Padding.Empty };
                b.Click += (_, _) => Tune?.Invoke(spot);
                b.MouseEnter += (_, _) => rangeLabel.Text = RangeText(spot);
                bands.Add((b, spot));
                Controls.Add(b);
            }
            var at = bands.FirstOrDefault(b => b.Spot.Contains(rigHz)).Spot ?? bands.FirstOrDefault().Spot;
            bandLabel.Text = bands.Count > 0 ? L.F("Band am {0} einstellen", RigProfiles.Current.Name) : L.F("{0} empfängt diese Bänder nicht.", RigProfiles.Current.Name);
            rangeLabel.Text = at == null ? "" : RangeText(at);
        }

        private static string Mhz(long hz) => (hz / 1e6).ToString("0.000#", CultureInfo.CurrentCulture);
        private static string RangeText(ContestSpot s) => s.Dial ? L.F("{0}: {1} auf {2} MHz", s.Band, s.Mode, Mhz(s.TuneHz)) : L.F("{0}: {1} üblich von {2} bis {3} MHz", s.Band, s.Mode, Mhz(s.LowHz), Mhz(s.HighHz));

        /// <summary>Nicht im Layout: Dort käme die neue Höhe für den Rollbalken erst beim nächsten Mal an.</summary>
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange();
        }

        private void Arrange()
        {
            if (arranging || facts is null || shown is null || Width < Px(120)) return;
            arranging = true;
            try
            {
                // zweimal, falls dabei der Rollbalken kommt oder geht
                for (int pass = 0; pass < 2; pass++)
                {
                    int width = ClientSize.Width - 2 * Side, y = Side + AutoScrollPosition.Y;
                    void Put(Control c, int height, int gap) { c.SetBounds(Side, y, width, height); y += height + gap; }
                    int High(string text) => TextRenderer.MeasureText(text, Plain, new Size(width, 0), Wrap).Height + Px(2);
                    Put(facts, facts.Measure(width), Px(12));
                    bool choice = shown.Contest.Modes.Length > 1;
                    modeBar.Visible = choice;
                    if (choice) { var size = modeBar.GetPreferredSize(Size.Empty); modeBar.SetBounds(Side, y, size.Width, size.Height); y += size.Height + Px(8); }
                    Put(bandLabel, High(bandLabel.Text), Px(6));
                    if (bands.Count > 0)
                    {
                        int gap = Px(6), columns = Math.Clamp((width + gap) / Px(72), 1, 6), w = Math.Min(Px(110), (width - (columns - 1) * gap) / columns);
                        for (int i = 0; i < bands.Count; i++) bands[i].Button.SetBounds(Side + i % columns * (w + gap), y + i / columns * (Px(34) + gap), w, Px(34));
                        y += (bands.Count + columns - 1) / columns * (Px(34) + gap);
                        Put(rangeLabel, bands.Max(b => High(RangeText(b.Spot))), Px(12));
                    }
                    rangeLabel.Visible = bands.Count > 0;
                    open.FitWidth(); star.FitWidth();
                    bool beside = open.Width + star.Width + Px(8) <= width;
                    int each = beside ? 0 : width;
                    open.SetBounds(Side, y, beside ? open.Width : each, Px(34));
                    star.SetBounds(beside ? open.Right + Px(8) : Side, beside ? y : y + Px(40), beside ? star.Width : each, Px(34));
                    y += (beside ? Px(34) : Px(74)) + Px(12);
                    note.Visible = note.Content(shown.Contest);
                    if (note.Visible) Put(note, note.Measure(width), Px(12));
                    int content = y - AutoScrollPosition.Y;
                    if (AutoScrollMinSize.Height != content) AutoScrollMinSize = new Size(0, content);
                }
            }
            finally { arranging = false; }
            facts.Invalidate();
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = facts.BackColor = note.BackColor = bandLabel.BackColor = rangeLabel.BackColor = t.Surface;
            bandLabel.ForeColor = rangeLabel.ForeColor = t.Muted;
            Theme.ApplyScrollbars(this, t.IsDark);
            Invalidate(true);
        }

        /// <summary>Name, Zeiten und „Du gibst“, selbst gezeichnet.</summary>
        private sealed class Facts : Control
        {
            private readonly ContestDetail owner;
            public Facts(ContestDetail owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
            }

            private IEnumerable<(string Name, string Value, bool Strong)> Lines()
            {
                var o = owner.shown!;
                var c = o.Contest;
                DateTime now = owner.now;
                string Both(DateTime utc) { var l = utc.ToLocalTime(); return ContestText.Day(utc) + "  " + utc.ToString("HH:mm") + " UTC  ·  " + (l.Date == utc.Date ? "" : l.ToString("ddd", CultureInfo.CurrentCulture) + " ") + L.F("{0} Uhr", l.ToString("HH:mm")); }
                yield return (L.T("Betriebsart"), ContestText.Modes(c), false);
                yield return (L.T("Bänder"), ContestText.Bands(c), false);
                yield return (L.T("Beginn"), Both(o.Start), false);
                yield return (L.T("Ende"), Both(o.End), false);
                if (c.Sessions.Length > 1)
                    foreach (var s in c.Sessions)
                        yield return (s.Bands, ContestText.Range(o.Day + s.From, o.Day + s.To) + " UTC", false);
                if (now < o.Start) yield return (L.T("Beginnt in"), ContestText.Span(o.Start - now), true);
                else if (now < o.Over) yield return (L.T("Noch"), ContestText.Span(o.Over - now), true);
                if (c.MaxHours > 0) yield return (L.T("Höchstens"), L.F("{0} Stunden Betrieb als Einmannstation", c.MaxHours), false);
                if (c.Note.Length > 0) yield return (L.T("Hinweis"), L.T(c.Note), false);
            }

            internal int Measure(int width) => Lay(null, width);

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Current.Surface);
                if (owner.shown != null) Lay(e.Graphics, Width);
            }

            /// <summary>Zeichnet und misst mit denselben Maßen; g = null misst nur.</summary>
            private int Lay(Graphics? g, int width)
            {
                var t = Theme.Current;
                var o = owner.shown!;
                int Draw(string text, Font font, int x, int y, int w, Color color)
                {
                    int h = TextRenderer.MeasureText(text, font, new Size(w, 0), Wrap).Height;
                    if (g != null) TextRenderer.DrawText(g, text, font, new Rectangle(x, y, w, h + Px(2)), color, Wrap);
                    return h;
                }
                string state = o.Running(owner.now) ? L.T("läuft") : o.Pause(owner.now) ? L.T("Pause") : o.Over <= owner.now ? L.T("vorbei") : "";
                int side = Math.Max(TextRenderer.MeasureText(L.T("läuft"), Strong).Width, TextRenderer.MeasureText(L.T("vorbei"), Strong).Width); // immer gleich viel Platz, damit beim Beginn nichts springt
                int y = Draw(o.Contest.Name, Big, 0, 0, width - side, t.Text);
                if (g != null && state.Length > 0) TextRenderer.DrawText(g, state, Strong, new Rectangle(width - side, Px(3), side, Px(20)), o.Running(owner.now) ? t.Success : t.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                y += Px(8);
                var lines = Lines().ToList();
                int first = Math.Min(width * 2 / 5, lines.Max(l => TextRenderer.MeasureText(l.Name, Plain, Size.Empty, Wrap).Width) + Px(14));
                foreach (var (name, value, strong) in lines)
                {
                    int a = Draw(name, Plain, 0, y, first - Px(8), t.Muted), b = Draw(value, strong ? Strong : Plain, first, y, width - first, t.Text);
                    y += Math.Max(a, b) + Px(5);
                }
                y += Px(6);
                var (sample, meaning) = ContestText.Sends(o.Contest, owner.mode, owner.locator);
                int pad = Px(10), inner = width - 2 * pad;
                int Box(bool paint)
                {
                    var keep = g;
                    if (!paint) g = null;
                    int at = y + pad;
                    at += Draw(L.T("Du gibst"), Plain, pad, at, inner, t.Muted) + Px(2);
                    at += Draw(sample, Sample, pad, at, inner, t.Text) + Px(3);
                    at += Draw(meaning, Plain, pad, at, inner, t.Muted) + pad;
                    g = keep;
                    return at;
                }
                int end = Box(false);
                if (g != null) { Areas.Fill(g, new Rectangle(0, y, width, end - y), Px(6), t.Field); Box(true); }
                return end + Px(1);
            }
        }

        /// <summary>Hinweis für alle, die nicht mitmachen.</summary>
        private sealed class NoteBox : Control
        {
            private string text = "";
            public NoteBox()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
            }

            /// <summary>Nur bei langen Contests auf mehreren Kurzwellenbändern; false = kein Hinweis nötig.</summary>
            internal bool Content(Contest c)
            {
                text = c.Vhf || c.Bands.Length < 3 ? "" : L.F("{0}-Stationen belegen dann viel Platz auf {1}. Contestfrei sind immer 30, 17 und 12 m.", ContestText.Modes(c), ContestText.Bands(c));
                return text.Length > 0;
            }

            internal int Measure(int width) => TextRenderer.MeasureText(L.T("Auch wenn du nicht mitmachst"), Strong, new Size(width - Px(20), 0), Wrap).Height + TextRenderer.MeasureText(text, Plain, new Size(width - Px(20), 0), Wrap).Height + Px(22);

            protected override void OnPaint(PaintEventArgs e)
            {
                var t = Theme.Current;
                e.Graphics.Clear(t.Surface);
                Areas.Fill(e.Graphics, ClientRectangle, Px(6), Theme.Mix(t.Surface, t.Warn, 0.14f));
                string head = L.T("Auch wenn du nicht mitmachst");
                int h = TextRenderer.MeasureText(head, Strong, new Size(Width - Px(20), 0), Wrap).Height;
                TextRenderer.DrawText(e.Graphics, head, Strong, new Rectangle(Px(10), Px(9), Width - Px(20), h + Px(2)), t.Text, Wrap);
                TextRenderer.DrawText(e.Graphics, text, Plain, new Rectangle(Px(10), Px(11) + h, Width - Px(20), Height - h - Px(12)), t.Text, Wrap);
            }
        }
    }
}
