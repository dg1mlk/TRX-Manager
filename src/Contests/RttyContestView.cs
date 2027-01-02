// RTTY-Contest-Modus: Empfang, Kontakt, Tasten F1–F8 und Contest-Log (Entwurf DG1MLK 2027-01-02). Gesendet wird nur über die Sendezeile des Reiters „Digital“.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Ft991aBackup.Digital;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Contests
{
    /// <summary>Runde Fläche mit Überschrift.</summary>
    internal class ContestCard : Panel
    {
        internal static readonly int Head = Px(40), Pad = Px(14);
        internal static readonly Font TitleFont = new("Segoe UI Semibold", 10.5f), Small = new("Segoe UI", 9f);
        private readonly string title;
        private string hint = "";

        internal ContestCard(string title)
        {
            this.title = title;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Margin = Padding.Empty;
        }

        /// <summary>Kurzer Text rechts neben der Überschrift.</summary>
        internal string Hint { get => hint; set { if (hint == value) return; hint = value; Invalidate(); } }
        /// <summary>Hier endet der Platz für den Hinweis, 0 = am Rand.</summary>
        internal int HintEnd { get; set; }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Areas.Ground);
            Areas.Fill(e.Graphics, ClientRectangle, Areas.Radius, Areas.Field);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (title.Length == 0) return;
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            var t = Theme.Current;
            int width = TextRenderer.MeasureText(title, TitleFont, Size.Empty, flags & ~TextFormatFlags.EndEllipsis).Width, end = HintEnd > 0 ? HintEnd : Width - Pad;
            TextRenderer.DrawText(e.Graphics, title, TitleFont, new Rectangle(Pad, 0, Math.Max(0, end - Pad), Head), t.Text, flags);
            int left = Pad + width + Px(14);
            // lieber weglassen als abgeschnitten zeigen
            if (hint.Length > 0 && left + TextRenderer.MeasureText(hint, Small, Size.Empty, flags & ~TextFormatFlags.EndEllipsis).Width <= end) TextRenderer.DrawText(e.Graphics, hint, Small, new Rectangle(left, 0, end - left, Head), t.Muted, flags);
        }
    }

    /// <summary>
    /// Empfangener und gesendeter Text. Neue Rufzeichen sind grün, auf diesem Band schon gearbeitete grau durchgestrichen, eigene Sendungen gelb unterlegt.
    /// Ein Klick auf ein Wort meldet es; gesendet wird dadurch nichts.
    /// </summary>
    internal sealed class ContestFeed : ListBox
    {
        private const int MaxLines = 400;
        private sealed class Line(string text, bool own, string time) { internal string Text = text; internal readonly bool Own = own; internal readonly string Time = time; }
        private sealed record Word(string Text, string Call, int At, int X, int Width);
        private sealed record Row(Line Line, bool First, Word[] Words);

        private readonly List<Line> lines = new();
        private bool open; // die letzte Empfangszeile geht weiter
        private static readonly Font TextFont = new("Segoe UI", 11f), Bold = new("Segoe UI Semibold", 11f), Struck = new("Segoe UI", 11f, FontStyle.Strikeout), Mark = new("Segoe UI", 8.5f);
        private static readonly int TextLeft = Px(56), Side = Px(12);
        private const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        /// <summary>Auf dem jetzigen Band schon gearbeitet?</summary>
        internal Func<string, bool> Worked = _ => false;
        /// <summary>Angeklicktes Wort und das Wort davor.</summary>
        internal event Action<string, string>? WordClicked;

        internal ContestFeed()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Px(28);
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            SelectionMode = SelectionMode.None;
            TabStop = false;
            AccessibleName = L.T("Empfang");
            HandleCreated += (_, _) => Theme.ApplyScrollbars(this, Theme.Current.IsDark);
        }

        internal void Receive(string text)
        {
            if (text.Length == 0) return;
            BeginUpdate();
            bool follow = AtEnd;
            foreach (string part in text.Replace("\r", "").Split('\n').Select((s, i) => i == 0 ? s : "\n" + s))
            {
                string s = part;
                if (s.StartsWith('\n')) { open = false; s = s[1..]; }
                if (s.Length == 0) continue;
                if (open && lines.Count > 0)
                {
                    lines[^1].Text += s;
                    while (Items.Count > 0 && ((Row)Items[^1]).Line == lines[^1]) Items.RemoveAt(Items.Count - 1);
                }
                else
                {
                    s = s.TrimStart();
                    if (s.Length == 0) continue;
                    AddLine(new Line(s, false, Now));
                }
                open = true;
                Items.AddRange(Wrap(lines[^1]));
            }
            Finish(follow);
        }

        internal void Sent(string text)
        {
            BeginUpdate();
            AddLine(new Line(text, true, Now));
            open = false;
            Items.AddRange(Wrap(lines[^1]));
            Finish(true);
        }

        internal Func<DateTime> Clock = () => TimeSync.UtcNow.UtcDateTime;
        private string Now => Clock().ToString("HH:mm", CultureInfo.InvariantCulture);

        private void AddLine(Line line)
        {
            lines.Add(line);
            if (lines.Count <= MaxLines) return;
            while (Items.Count > 0 && ((Row)Items[0]).Line == lines[0]) Items.RemoveAt(0);
            lines.RemoveAt(0);
        }

        private bool AtEnd => Items.Count == 0 || TopIndex + Math.Max(1, ClientSize.Height / ItemHeight) >= Items.Count - 1;

        private void Finish(bool follow)
        {
            if (follow && Items.Count > 0) TopIndex = Math.Max(0, Items.Count - Math.Max(1, ClientSize.Height / ItemHeight));
            EndUpdate();
        }

        private static readonly int Space = TextRenderer.MeasureText("a a", TextFont, Size.Empty, Flags).Width - TextRenderer.MeasureText("aa", TextFont, Size.Empty, Flags).Width;

        private Row[] Wrap(Line line)
        {
            var rows = new List<Row>();
            var words = new List<Word>();
            int x = TextLeft, end = Math.Max(TextLeft + Px(80), ClientSize.Width - Side);
            void Close() { if (words.Count > 0 || rows.Count == 0) rows.Add(new Row(line, rows.Count == 0, words.ToArray())); words.Clear(); x = TextLeft; }
            string s = line.Text;
            for (int i = 0; i < s.Length;)
            {
                if (char.IsWhiteSpace(s[i])) { i++; continue; }
                int from = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && i - from < 40) i++;
                string word = s[from..i], call = CallIn(word);
                int width = TextRenderer.MeasureText(word, call.Length > 0 ? Bold : TextFont, Size.Empty, Flags).Width;
                if (x + width > end && words.Count > 0) Close();
                words.Add(new Word(word, call, from, x, width));
                x += width + Space;
            }
            Close();
            return rows.ToArray();
        }

        /// <summary>Rufzeichen in einem Wort, auch mit Zeichen davor oder dahinter; leer = keines oder das eigene.</summary>
        internal static string CallIn(string word)
        {
            int at = 0;
            while (at < word.Length && !char.IsAsciiLetterOrDigit(word[at])) at++;
            string call = QsoFlow.CallAt(word, at);
            return call == TxGuard.Callsign ? "" : call;
        }

        private int wrapped;
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (ClientSize.Width == wrapped || lines.Count == 0 && Items.Count == 0) { wrapped = ClientSize.Width; return; }
            wrapped = ClientSize.Width;
            BeginUpdate();
            Items.Clear();
            foreach (var line in lines) Items.AddRange(Wrap(line));
            Finish(true);
        }

        private Word? WordAt(Point p, out Row? row)
        {
            int i = Items.Count == 0 ? -1 : IndexFromPoint(p);
            row = i >= 0 && i < Items.Count && GetItemRectangle(i).Contains(p) ? (Row)Items[i] : null;
            return row is null || row.Line.Own ? null : row.Words.FirstOrDefault(w => p.X >= w.X - Px(2) && p.X < w.X + w.Width + Px(2));
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = WordAt(e.Location, out _) is { } w && Plain(w.Text).Length > 0 ? Cursors.Hand : Cursors.Default; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && WordAt(e.Location, out var row) is { } word) Choose(row!.Line.Text, word);
        }

        private void Choose(string line, Word word)
        {
            string before = line[..word.At].Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
            WordClicked?.Invoke(word.Call.Length > 0 ? word.Call : Plain(word.Text), Plain(before));
        }

        private static string Plain(string word) => word.Trim().Trim('.', ',', ':', ';', '?', '!', '-', '/', '(', ')', '"', '\'', '=', '+').ToUpperInvariant();

        /// <summary>Für den Selbsttest: Wort anklicken, nth = das wievielte Vorkommen von hinten.</summary>
        internal void TestClick(string word, int nth = 1)
        {
            var (row, found) = Items.Cast<Row>().Where(r => !r.Line.Own).SelectMany(r => r.Words.Select(w => (r, w))).Where(x => x.w.Text == word).Reverse().ElementAt(nth - 1);
            Choose(row.Line.Text, found);
        }
        internal string[] Shown => lines.Select(l => (l.Own ? "TX " : "RX ") + l.Text.Trim()).ToArray();

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var t = Theme.Current;
            var g = e.Graphics;
            var row = (Row)Items[e.Index];
            var own = FtxLook.Own;
            using (var b = new SolidBrush(row.Line.Own ? Theme.Mix(Areas.Field, own, t.IsDark ? 0.16f : 0.14f) : Areas.Field)) g.FillRectangle(b, e.Bounds);
            if (row.First) TextRenderer.DrawText(g, row.Line.Own ? "TX" : row.Line.Time, Mark, new Rectangle(Side, e.Bounds.Y, TextLeft - Side, e.Bounds.Height), row.Line.Own ? own : t.Muted, Flags);
            foreach (var w in row.Words)
            {
                bool call = w.Call.Length > 0 && !row.Line.Own, worked = call && Worked(w.Call);
                TextRenderer.DrawText(g, w.Text, worked ? Struck : w.Call.Length > 0 ? Bold : TextFont, new Rectangle(w.X, e.Bounds.Y, w.Width + Px(6), e.Bounds.Height),
                    row.Line.Own ? own : worked ? t.Muted : call ? t.Success : t.Text, Flags);
            }
        }
    }

    /// <summary>Taste F1 bis F8. Nicht mit der Tastatur erreichbar, damit Enter oder Leertaste nie etwas senden.</summary>
    internal sealed class ContestKeyTile : Control
    {
        private static readonly Font NameFont = new("Segoe UI Semibold", 9.5f), TextFont = new("Segoe UI", 8.5f);
        private ContestKey key = new(0, "", "", false);
        private string text = "";
        private bool hover, on;

        internal ContestKeyTile()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        internal ContestKey Key => key;
        internal string Shown => text;
        /// <summary>Geht gerade hinaus.</summary>
        internal bool On { get => on; set { if (on == value) return; on = value; Invalidate(); } }
        internal void Show(ContestKey now, string filled)
        {
            if (key == now && text == filled) return;
            (key, text) = (now, filled);
            AccessibleName = $"F{now.Number} {now.Title}: {filled}";
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(Areas.Field);
            var face = on ? t.Accent : hover ? t.Hover : Areas.Tile;
            Areas.Fill(g, ClientRectangle, Px(7), face);
            int size = Math.Min(Px(30), Height - Px(8));
            var badge = new Rectangle(Px(8), (Height - size) / 2, Px(32), size);
            Areas.Fill(g, badge, Px(5), on ? Theme.Mix(t.Accent, Color.White, 0.25f) : BarSurface.Field);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, "F" + key.Number, NameFont, badge, on ? Color.White : t.Text, flags | TextFormatFlags.HorizontalCenter);
            int left = badge.Right + Px(10), width = Math.Max(0, Width - left - Px(6)), line = Px(18), top = (Height - 2 * line) / 2;
            string below = text.Length > 0 ? text : key.Logs ? L.T("ohne zu senden") : L.T("leer, selbst belegen");
            TextRenderer.DrawText(g, key.Title, NameFont, new Rectangle(left, top, width, line), on ? Color.White : t.Text, flags);
            TextRenderer.DrawText(g, below, TextFont, new Rectangle(left, top + line, width, line), on ? Color.White : t.Muted, flags);
        }
    }

    /// <summary>Ganze Fläche des Contest-Modus unter der Sendezeile. Das Spektrum leiht sie sich vom Reiter „Digital“.</summary>
    internal sealed class RttyContestView : Panel
    {
        private static readonly int Gap = Px(10), FieldTop = Px(64), FieldHigh = Px(44), ContactHigh = Px(200), KeyLeast = Px(44), LogLeast = Px(190), TextLeast = Px(170), SpectrumLeast = Px(150);
        /// <summary>Ab dieser Breite drei Spalten.</summary>
        private static readonly int WideFrom = Px(1180);
        private static readonly Font FieldFont = new("Segoe UI Semibold", 14f), NumberFont = new("Segoe UI Semibold", 16f);

        internal readonly ContestState State;
        internal readonly ContestSetup Setup;
        private readonly RigControl rig;
        private readonly DigitalTransmitPanel transmit;

        private readonly ContestCard receive = new(L.T("Empfang")) { Hint = L.T("Klick auf Rufzeichen oder Nummer übernimmt sie") }, contact = new(L.T("Kontakt")),
            keys = new(L.T("Texte")) { Hint = L.T("Ein Druck sendet sofort, Esc hält an") }, log = new(L.T("Contest-Log")), scope = new("");
        internal readonly ContestFeed Feed = new();
        private readonly EmptyHint waiting, noContacts;
        private readonly Label legend = Note();
        internal readonly TextBox Call = Box(14), Rst = Box(3), Received = Box(12);
        private readonly TextField callField, rstField, receivedField;
        private readonly Label callCaption = Caption(L.T("Rufzeichen")), rstCaption = Caption("RST"), receivedCaption = Caption(L.T("Erhalten")), givenCaption = Caption(L.T("Gegeben")),
            given = new() { AutoSize = false, Font = NumberFont, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }, about = Note(), expected = Note();
        private readonly SegmentBar way = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        private readonly ModernButton calling = Segment(L.T("Ich rufe CQ")), searching = Segment(L.T("Ich suche"));
        private readonly ModernButton store = new("") { Margin = Padding.Empty }, discard = new(L.T("Verwerfen")) { Margin = Padding.Empty };
        private readonly ContestKeyTile[] tiles = Enumerable.Range(0, 8).Select(_ => new ContestKeyTile()).ToArray();
        private readonly ModernButton editKeys = Link(L.T("Bearbeiten ›")), export = Link(L.T("Cabrillo-Datei ›"));
        private readonly Label[] counts = Enumerable.Range(0, 3).Select(_ => new Label { AutoSize = false, Font = NumberFont, UseMnemonic = false }).ToArray(), countNames = Enumerable.Range(0, 3).Select(_ => Note()).ToArray();
        private readonly Panel head = new() { Height = Px(22) };
        private readonly ListBox list = new() { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(25), BorderStyle = BorderStyle.None, IntegralHeight = false, SelectionMode = SelectionMode.None, TabStop = false };
        private readonly Label where = Note();
        private readonly Timer clock = new() { Interval = 1000 };
        private readonly ToolTip tips = new ModernTip();
        private Control? spectrum;

        /// <summary>Meldung für das Protokoll.</summary>
        internal event Action<string>? Info;
        /// <summary>Kopfzeile neu beschriften: Contest, Zeit, Austausch.</summary>
        internal event Action? HeadChanged;

        internal RttyContestView(RigControl rig, DigitalTransmitPanel transmit, ContestState state, ContestSetup setup)
        {
            (this.rig, this.transmit, State, Setup) = (rig, transmit, state, setup);
            DoubleBuffered = true;
            Margin = new Padding(DigitalPage.Side, 0, DigitalPage.Side, 0);
            Dock = DockStyle.Fill;
            (callField, rstField, receivedField) = (new TextField(Call), new TextField(Rst), new TextField(Received));
            Call.AccessibleName = callCaption.Text; Rst.AccessibleName = "RST"; Received.AccessibleName = receivedCaption.Text;

            waiting = new EmptyHint(L.T("Hier erscheint der empfangene Text. Stell zwei Linien im Spektrum mit einem Klick dazwischen ein."));
            noContacts = new EmptyHint(L.T("Noch kein Kontakt in diesem Contest."));
            receive.Controls.AddRange(new Control[] { waiting, Feed, legend });
            legend.Text = L.T("grün = neu, durchgestrichen = auf diesem Band schon gearbeitet");
            way.Controls.AddRange(new Control[] { calling, searching });
            contact.Controls.AddRange(new Control[] { way, callCaption, rstCaption, receivedCaption, givenCaption, callField, rstField, receivedField, given, about, expected, store, discard });
            expected.TextAlign = ContentAlignment.MiddleRight;
            keys.Controls.AddRange(tiles);
            keys.Controls.Add(editKeys);
            head.Paint += (_, e) => DrawLog(e.Graphics, new Rectangle(0, 0, head.Width, head.Height), null);
            list.DrawItem += DrawContact;
            log.Controls.AddRange(new Control[] { noContacts, list, head, where, export });
            log.Controls.AddRange(counts);
            log.Controls.AddRange(countNames);
            waiting.Dock = noContacts.Dock = DockStyle.None;
            Controls.AddRange(new Control[] { receive, contact, keys, scope, log });
            foreach (var card in new[] { receive, contact, keys, scope, log }) card.Layout += (_, _) => Arrange(card);

            Feed.Worked = call => State.Worked(call, Band) is not null;
            Feed.Clock = () => State.Now();
            Feed.WordClicked += Take;
            Call.TextChanged += (_, _) => ShowContact();
            Received.TextChanged += (_, _) => ShowContact();
            Call.KeyDown += (_, e) => Next(e, Received);
            Received.KeyDown += (_, e) => Next(e, Call);
            Rst.KeyDown += (_, e) => Next(e, Received);
            calling.Click += (_, _) => SetWay(false);
            searching.Click += (_, _) => SetWay(true);
            store.Click += (_, _) => LogNow();
            discard.Click += (_, _) => { Clear(); Call.Focus(); };
            foreach (var (tile, i) in tiles.Select((t, i) => (t, i))) tile.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Press(i + 1); };
            editKeys.Click += (_, _) => EditKeys();
            export.Click += (_, _) => Export();
            tips.SetToolTip(givenCaption, L.T("Das gibst du der Gegenstation. Die Nummer zählt von selbst weiter, sobald der Kontakt im Log steht."));
            tips.SetToolTip(export, L.T("Datei zum Abgeben beim Veranstalter speichern. Hochladen machst du selbst."));
            transmit.Finished += OnFinished;
            transmit.StopPressed += OnStopped;
            clock.Tick += (_, _) => Renew();
            SetWay(false);
            Clear();
        }

        private static TextBox Box(int length) => new() { MaxLength = length, CharacterCasing = CharacterCasing.Upper, Font = FieldFont };
        private static Label Caption(string text) => new() { Text = text, AutoSize = false, Font = ContestCard.Small, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        private static Label Note() => new() { AutoSize = false, Font = ContestCard.Small, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        private static ModernButton Link(string text) => new(text, ButtonKind.Ghost) { Height = Px(28), Margin = Padding.Empty };
        private static ModernButton Segment(string text)
        {
            var b = new ModernButton(text, ButtonKind.Segment) { Margin = Padding.Empty, Height = Px(26) };
            b.Width = TextRenderer.MeasureText(text, b.Font).Width + Px(18);
            return b;
        }

        private static void Next(KeyEventArgs e, Control to)
        {
            if (e.KeyData != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            to.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { transmit.Finished -= OnFinished; transmit.StopPressed -= OnStopped; clock.Dispose(); tips.Dispose(); }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- Ein und aus

        internal bool On { get; private set; }

        internal void Start()
        {
            On = true;
            var now = State.Now();
            var wanted = RttyContest.Suggested(now);
            bool Running(Contest c) => RttyContest.Current(c, now, _ => false).Running(now);
            // Den zuletzt gewählten nur, wenn er läuft oder noch abzugeben ist und gerade kein anderer läuft
            if (RttyContest.All.FirstOrDefault(c => c.Id == Setup.Contest) is { } last && last != wanted)
            {
                State.Choose(last);
                if (Running(last) || State.Real && !Running(wanted)) wanted = last;
            }
            State.Choose(wanted);
            Clear();
            clock.Start();
            Renew(true);
        }

        /// <summary>Eine laufende Sendung bleibt ungestört; gehört ein Kontakt dazu, kommt er danach trotzdem ins Log.</summary>
        internal void Stop()
        {
            On = false;
            clock.Stop();
        }

        internal void Choose(Contest c)
        {
            if (c == State.Contest) return;
            if (pending is not null) { transmit.CheckReady(); HeadChanged?.Invoke(); return; } // der Kontakt gehört noch zum bisherigen
            State.Choose(c);
            Setup.Set(("contest", c.Id));
            Clear();
            Renew(true);
        }

        /// <summary>Log aus einem anderen Fenster, Ende des Contests, Uhrzeit.</summary>
        internal void Renew(bool all = false)
        {
            if (!On) return;
            int before = State.Contacts.Count;
            var last = State.Contacts.LastOrDefault();
            bool real = State.Real;
            State.Refresh();
            HeadChanged?.Invoke();
            if (all || before != State.Contacts.Count || real != State.Real || !ReferenceEquals(last, State.Contacts.LastOrDefault()) || Band != shownBand) ShowLog();
            ShowContact();
        }

        private string shownBand = "";
        internal string Band => Adif.BandOf(rig.CurrentFrequencyHz);

        /// <summary>Kopfzeile: Restzeit bzw. wann es losgeht; true = läuft.</summary>
        internal (string Text, bool Running) When
        {
            get
            {
                var now = State.Now();
                var o = State.Occurrence;
                static string Span(TimeSpan s) => $"{(int)s.TotalHours}:{s.Minutes:00} h";
                if (o.Running(now)) return (L.F("noch {0}", Span(o.Over - now)), true);
                if (o.Over <= now) return (L.T("vorbei"), false);
                return (o.Start - now < TimeSpan.FromHours(48) ? L.F("beginnt in {0}", Span(o.Start - now)) : L.F("ab {0}", o.Start.ToLocalTime().ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture)), false);
            }
        }

        // ---------------------------------------------------------------- Kontakt

        /// <summary>Was ich dieser Station gebe; fest ab der ersten Sendung, damit Nummer und Uhrzeit bei Wiederholungen gleich bleiben.</summary>
        private string? fixedGiven;
        private string Given => fixedGiven ?? RttyContest.Given(State.Contest, State.Next, State.Now(), Setup.Own(State.Contest));
        internal string GivenShown => given.Text;
        internal string AboutShown => about.Text;
        private bool search;

        internal void SetWay(bool searches)
        {
            search = searches;
            (calling.Checked, searching.Checked) = (!searches, searches);
            calling.Invalidate(); searching.Invalidate();
            ShowContact();
        }

        internal void Clear()
        {
            fixedGiven = null;
            Call.Text = Received.Text = "";
            Rst.Text = RttyContest.HasReport(State.Contest) ? RttyContest.Report : "";
            ShowContact();
        }

        /// <summary>Angeklicktes Wort: Rufzeichen oder erhaltener Austausch. Sendet nie.</summary>
        internal void Take(string word, string before)
        {
            if (word.Length == 0 || word == TxGuard.Callsign) return;
            var c = State.Contest;
            if (QsoFlow.CallAt(word, 0) is { Length: > 0 } call)
            {
                if (call != Call.Text) { Clear(); Call.Text = call; }
                Received.Focus();
                return;
            }
            // 599 ist fast immer der Rapport; als Nummer zählt es nur gleich nach einem Rapport
            if (RttyContest.HasReport(c) && word == RttyContest.Report && before != RttyContest.Report) { Rst.Text = word; return; }
            if (RttyContest.Take(c, word, Received.Text.Trim()) is not { } value) { transmit.Say(L.F("„{0}“ passt nicht zum Austausch dieses Contests.", word)); return; }
            Received.Text = value;
            Received.Focus();
            Received.SelectionStart = Received.TextLength;
        }

        private string MyCall => TxGuard.Callsign;
        private string Typed => Call.Text.Trim();

        private void ShowContact()
        {
            if (State.Occurrence is null) return;
            var t = Theme.Current;
            var c = State.Contest;
            string call = Typed, band = Band, air = RttyContest.OnAir(c, Given);
            given.Text = Given.Length > 0 ? Given : "?";
            bool valid = TxGuard.IsValidTxCall(call);
            var worked = valid ? State.Worked(call, band) : null;
            string land = valid ? Countries.Of(call)?.Name ?? "" : "", shown = WorkedShown(band);
            about.Text = call.Length == 0 ? "" : !valid ? L.T("Rufzeichen noch nicht vollständig")
                : worked is not null ? "⚠  " + L.F("Auf {0} schon gearbeitet um {1} UTC", shown, worked.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "?")
                : (land.Length > 0 ? land + "  ·  " : "") + (band.Length > 0 ? L.F("auf {0} noch nicht gearbeitet", shown) : L.T("Band unbekannt, keine Verbindung zum Gerät"));
            about.ForeColor = worked is not null ? t.Warn : valid && band.Length > 0 ? t.Success : t.Muted;
            about.Font = worked is not null ? Strong : ContestCard.Small;
            expected.Text = RttyContest.Expected(c, call);
            store.Text = (worked is null ? L.T("Ins Log") : L.T("Trotzdem ins Log")) + "   " + L.T("(Strg + Enter)");
            rstField.Visible = rstCaption.Visible = RttyContest.HasReport(c);
            for (int i = 0; i < tiles.Length; i++)
            {
                var key = Setup.Key(i + 1, search);
                // Was noch fehlt, bleibt als Lücke sichtbar
                tiles[i].Show(key, RttyContest.Fill(key.Text, MyCall.Length > 0 ? MyCall : "…", call.Length > 0 ? call : "…", air.Length > 0 ? air : "…", out _));
            }
            contact.PerformLayout();
        }
        private static readonly Font Strong = new("Segoe UI Semibold", 9f);
        /// <summary>„20 m“ statt „20m“.</summary>
        private static string WorkedShown(string band) => band.EndsWith("cm", StringComparison.Ordinal) ? band[..^2] + " cm" : band.EndsWith('m') ? band[..^1] + " m" : band;

        /// <summary>Was zum Eintragen fehlt; leer = vollständig.</summary>
        private string Lacking(out QsoRecord? entry)
        {
            entry = null;
            var c = State.Contest;
            if (!TxGuard.IsValidTxCall(Typed)) return Typed.Length == 0 ? L.T("Das Rufzeichen der Gegenstation fehlt.") : L.F("„{0}“ ist kein vollständiges Rufzeichen.", Typed);
            if (Given.Length == 0) return OwnMissing;
            string got = RttyContest.Received(c, Received.Text);
            if (got.Length == 0) return Received.TextLength == 0 ? L.T("Der erhaltene Austausch fehlt.") + " " + RttyContest.Expected(c, Typed) : L.F("„{0}“ passt nicht zum Austausch dieses Contests.", Received.Text) + " " + RttyContest.Expected(c, Typed);
            if (Band.Length == 0) return L.T("Das Band ist unbekannt: Bitte zuerst das Gerät verbinden.");
            var now = State.Now();
            if (State.Worked(Typed, Band) is { Start: { } at } && (now - at).Duration() <= TimeSpan.FromMinutes(10)) return L.F("{0} steht seit {1} UTC schon im Log.", Typed, at.ToString("HH:mm", CultureInfo.InvariantCulture));
            entry = RttyContest.Record(c, State.Counts, Typed, Rst.Text.Trim().Length > 0 ? Rst.Text.Trim() : RttyContest.Report, Given, got, rig.CurrentFrequencyHz, now);
            return "";
        }

        private string OwnMissing => State.Contest.Exchange == Exchange.Dok ? L.T("Dein DOK fehlt. Trag ihn in den Contest-Einstellungen ein, ohne Mitgliedschaft „NM“.") : L.T("Deine CQ-Zone fehlt. Trag sie in den Contest-Einstellungen ein.");

        /// <summary>Eintragen, ohne zu senden.</summary>
        internal void LogNow()
        {
            if (pending?.Entry is not null) { transmit.CheckReady(); return; } // kommt mit dem Ende der Sendung ins Log
            if (Lacking(out var entry) is { Length: > 0 } why) { transmit.Warn(L.F("Nicht ins Log: {0}", why)); return; }
            Store(entry!);
        }

        private void Store(QsoRecord entry)
        {
            bool counts = State.Counts;
            if (On && Typed == entry.Call) Clear(); // inzwischen Neues bleibt stehen
            State.Add(entry);
            if (counts && !State.Contacts.Any(r => r.Call == entry.Call && r.Start == entry.Start))
            {
                transmit.Warn(L.F("{0} steht mit dieser Uhrzeit schon im Logbuch und wurde nicht noch einmal eingetragen.", entry.Call));
                Renew(true);
                return;
            }
            transmit.Say(L.F("{0} im Log, gegeben {1}, erhalten {2}.", entry.Call, RttyContest.Sent(entry), RttyContest.Got(entry))
                + (counts ? "" : " " + (State.Simulation() ? L.T("Simulation: nur zur Übung.") : L.T("Der Contest läuft nicht: zählt nur als normaler Kontakt."))));
            Renew(true);
            if (On) Call.Focus();
        }

        // ---------------------------------------------------------------- Tasten: ein Druck, eine Sendung (Entscheidung DG1MLK 2027-01-02)

        private sealed record Sending(int Number, QsoRecord? Entry);
        private Sending? pending;

        /// <summary>F1 bis F8 gedrückt. Ohne vollständige Angaben oder während einer Sendung geht nichts hinaus.</summary>
        internal void Press(int number)
        {
            if (!On || number < 1 || number > tiles.Length || !transmit.CheckReady()) return;
            var key = Setup.Key(number, search);
            if (key.Text.Length == 0)
            {
                if (key.Logs) LogNow(); else transmit.Say(L.F("F{0} ist leer. Mit „Bearbeiten“ kannst du einen Text eintragen.", number));
                return;
            }
            string now = Given;
            string text = RttyContest.Fill(key.Text, MyCall, Typed, RttyContest.OnAir(State.Contest, now), out var missing);
            if (missing.Contains("{EXCH}")) { transmit.Warn(L.F("Nicht gesendet: {0}", OwnMissing)); return; }
            if (missing.Contains("{CALL}")) { transmit.Warn(L.F("Nicht gesendet: {0}", L.T("Das Rufzeichen der Gegenstation fehlt."))); Call.Focus(); return; }
            if (key.Text.Contains("{CALL}", StringComparison.OrdinalIgnoreCase) && !TxGuard.IsValidTxCall(Typed)) { transmit.Warn(L.F("Nicht gesendet: {0}", L.F("„{0}“ ist kein vollständiges Rufzeichen.", Typed))); return; }
            QsoRecord? entry = null;
            if (key.Logs && Lacking(out entry) is { Length: > 0 } why) { transmit.Warn(L.F("Nicht gesendet: {0}", why)); return; }
            if (key.Text.Contains("{EXCH}", StringComparison.OrdinalIgnoreCase)) fixedGiven = now;
            pending = new Sending(number, entry);
            stopped = false;
            transmit.SetText(text);
            transmit.SendPrepared();
            if (!transmit.Active) { pending = null; transmit.ClearPrepared(); return; } // abgelehnt, der Grund steht in der Statuszeile
            ShowSending(number);
        }

        /// <summary>Von Hand angehalten: Auch wenn schon getastet war, ist die Meldung nicht ganz hinausgegangen.</summary>
        private bool stopped;
        private void OnStopped() => stopped = true;

        private void OnFinished(bool ok)
        {
            ok &= !stopped;
            var done = pending;
            pending = null;
            ShowSending(0);
            if (done is null) return;
            transmit.ClearPrepared();
            if (done.Entry is null) return;
            if (ok) Store(done.Entry);
            else transmit.Warn(L.F("{0} steht nicht im Log, die Sendung ging nicht ganz hinaus. Strg + Enter trägt den Kontakt trotzdem ein.", done.Entry.Call));
        }

        private void ShowSending(int number) { foreach (var tile in tiles) tile.On = tile.Key.Number == number && number > 0; }

        // ---------------------------------------------------------------- Contest-Log

        private static readonly (string Title, int At)[] Columns = { ("Nr.", 0), ("Rufzeichen", 46), ("Band", 142), ("UTC", 186), ("Erhalten", 234), ("Land", 312) };

        private void ShowLog()
        {
            shownBand = Band;
            var all = State.Contacts;
            var hour = State.Now().AddHours(-1);
            string band = WorkedShown(shownBand);
            (string Count, string Name)[] numbers =
            {
                (all.Count.ToString(CultureInfo.CurrentCulture), L.T("Kontakte")),
                (band.Length == 0 ? "–" : all.Count(r => r.Band == shownBand).ToString(CultureInfo.CurrentCulture), band.Length == 0 ? L.T("auf diesem Band") : L.F("auf {0}", band)),
                (all.Count(r => r.Start >= hour).ToString(CultureInfo.CurrentCulture), L.T("letzte Stunde"))
            };
            for (int i = 0; i < 3; i++) (counts[i].Text, countNames[i].Text) = numbers[i];
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(all.AsEnumerable().Reverse().Cast<object>().ToArray());
            list.EndUpdate();
            noContacts.Present = all.Count == 0;
            list.Visible = head.Visible = all.Count > 0;
            where.Text = State.Simulation() ? L.T("Simulation: steht nur hier, nicht im Logbuch") : State.Real ? L.T("Steht auch im normalen Logbuch") : L.T("Übung: Der Contest läuft noch nicht");
            export.Enabled = State.Real && all.Count > 0;
            Feed.Invalidate();
        }

        private void DrawContact(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not QsoRecord r) return;
            using (var b = new SolidBrush(e.Index % 2 == 0 ? Areas.Field : Theme.Mix(Areas.Field, Areas.Tile, 0.5f))) e.Graphics.FillRectangle(b, e.Bounds);
            DrawLog(e.Graphics, e.Bounds, r);
        }

        private static readonly Font Bold = new("Segoe UI Semibold", 9.5f), Plain = new("Segoe UI", 9.5f);

        private static void DrawLog(Graphics g, Rectangle row, QsoRecord? r)
        {
            var t = Theme.Current;
            if (r is null) g.Clear(Areas.Field);
            for (int i = 0; i < Columns.Length; i++)
            {
                int x = Px(6) + Px(Columns[i].At), end = i + 1 < Columns.Length ? Px(6) + Px(Columns[i + 1].At) - Px(4) : row.Width;
                if (x + Px(30) > row.Width) break;
                string value = r is null ? L.T(Columns[i].Title) : i switch
                {
                    0 => int.TryParse(r["STX"], out int n) ? RttyContest.Number(n) : "·",
                    1 => r.Call, 2 => r.Band, 3 => r.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "", 4 => RttyContest.Got(r), _ => Countries.Of(r.Call)?.Name ?? ""
                };
                TextRenderer.DrawText(g, value, r is null ? ContestCard.Small : i == 1 ? Bold : Plain, new Rectangle(row.X + x, row.Y, Math.Min(end, row.Width) - x, row.Height),
                    r is null || i == 0 ? t.Muted : i == 1 ? t.Accent : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
        }

        // ---------------------------------------------------------------- Dialoge

        internal void EditSetup()
        {
            using var d = new ContestSetupDialog(Setup, State.Contest);
            if (d.ShowDialog(this) == DialogResult.OK) Renew(true);
        }

        private void EditKeys()
        {
            using var d = new ContestKeysDialog(Setup, search);
            if (d.ShowDialog(this) == DialogResult.OK) ShowContact();
        }

        private void Export()
        {
            State.Refresh();
            if (!State.Real || State.Contacts.Count == 0) return;
            if (!Setup.ReadyForFile) { EditSetup(); if (!Setup.ReadyForFile) return; }
            string own = string.Concat(MyCall.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
            using var dialog = new SaveFileDialog
            {
                Filter = L.T("Cabrillo-Datei (*.cbr;*.log)|*.cbr;*.log"), InitialDirectory = AppPaths.Documents, DefaultExt = "cbr",
                FileName = $"{own}_{State.Contest.LogName}_{State.Occurrence.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.cbr"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                SafeFile.WriteAllText(dialog.FileName, RttyContest.Cabrillo(State.Contest, Setup, MyCall, ShortwaveInfo.MyLocator, State.Contacts), new UTF8Encoding(false));
                string done = L.F("{0} Kontakte gespeichert: {1}", State.Contacts.Count, dialog.FileName);
                Info?.Invoke(done);
                MessageBox.Show(this, done + "\n\n" + L.T("Lade die Datei selbst beim Veranstalter hoch. Die Abgabefrist ist oft kurz, sie steht in der Ausschreibung.")
                    + (State.Contest.Id == "darc-wae-rtty" ? "\n\n" + L.T("QTC-Verkehr kennt das Programm nicht, er fehlt in der Datei.") : ""), L.T("Cabrillo-Datei"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { MessageBox.Show(this, ex.Message, L.T("Cabrillo-Datei"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ---------------------------------------------------------------- Anordnung

        /// <summary>Spektrum des Reiters übernehmen bzw. freigeben.</summary>
        internal void Borrow(Control? control)
        {
            spectrum = control;
            if (control is not null) { scope.Controls.Add(control); control.BringToFront(); }
            scope.PerformLayout();
        }

        private static int KeysHeight(int keyHeight) => ContestCard.Head + 4 * keyHeight + 3 * Px(6) + Px(12);

        /// <summary>So viel Höhe braucht die Ansicht bei dieser Breite; darunter rollt sie.</summary>
        internal static int LeastHeight(int width) => width - 2 * DigitalPage.Side >= WideFrom ? ContactHigh + Gap + KeysHeight(KeyLeast) + Px(8)
            : Math.Max(ContactHigh + Gap + KeysHeight(KeyLeast), SpectrumLeast + TextLeast + LogLeast + 2 * Gap) + Px(8);

        internal bool Wide => ClientSize.Width >= WideFrom;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int w = ClientSize.Width, h = ClientSize.Height - Px(8);
            if (w < Px(300) || h < Px(200)) return;
            if (Wide)
            {
                int right = Math.Max(Px(350), w * 27 / 100), middle = Math.Max(Px(430), w * 35 / 100), left = w - right - middle - 2 * Gap;
                int top = Math.Clamp(h * 30 / 100, SpectrumLeast, Px(260));
                receive.SetBounds(0, 0, left, h);
                contact.SetBounds(left + Gap, 0, middle, ContactHigh);
                keys.SetBounds(left + Gap, ContactHigh + Gap, middle, h - ContactHigh - Gap);
                scope.SetBounds(w - right, 0, right, top);
                log.SetBounds(w - right, top + Gap, right, h - top - Gap);
            }
            else
            {
                int right = Math.Max(Px(430), w / 2 - Gap / 2), left = w - right - Gap, rest = h - 2 * Gap - SpectrumLeast, low = Math.Max(LogLeast, rest * 45 / 100);
                scope.SetBounds(0, 0, left, SpectrumLeast);
                receive.SetBounds(0, SpectrumLeast + Gap, left, rest - low);
                log.SetBounds(0, h - low, left, low);
                contact.SetBounds(w - right, 0, right, ContactHigh);
                keys.SetBounds(w - right, ContactHigh + Gap, right, h - ContactHigh - Gap);
            }
        }

        private void Arrange(ContestCard card)
        {
            int w = card.Width, h = card.Height, pad = ContestCard.Pad, head = ContestCard.Head, edge = Areas.Edge;
            if (w < Px(100) || h < Px(60)) return;
            if (card == receive)
            {
                int foot = Px(28);
                Feed.SetBounds(edge, head, w - 2 * edge, h - head - foot);
                waiting.Bounds = Feed.Bounds;
                legend.SetBounds(pad, h - foot, w - 2 * pad, foot - edge);
            }
            else if (card == contact)
            {
                var bar = way.GetPreferredSize(Size.Empty);
                way.SetBounds(w - pad - bar.Width, Px(7), bar.Width, bar.Height);
                card.HintEnd = way.Left;
                bool report = RttyContest.HasReport(State.Contest);
                int inner = w - 2 * pad, rst = report ? Px(70) : 0, gap = Px(10), give = Px(108), got = Px(118);
                int call = inner - give - got - (report ? rst + gap : 0) - 2 * gap, x = pad;
                void Column(Label caption, Control field, int width) { caption.SetBounds(x - Px(3), Px(44), width, Px(18)); field.SetBounds(x, FieldTop, width, FieldHigh); x += width + gap; }
                Column(callCaption, callField, call);
                if (report) Column(rstCaption, rstField, rst);
                Column(receivedCaption, receivedField, got);
                Column(givenCaption, given, give);
                int y = FieldTop + FieldHigh + Px(4), half = inner * 55 / 100;
                about.SetBounds(pad - Px(3), y, half, Px(38));
                expected.SetBounds(pad + half, y, inner - half, Px(38));
                int foot = y + Px(40);
                discard.Size = new Size(discard.Width, Px(34));
                discard.Location = new Point(w - pad - discard.Width, foot);
                store.SetBounds(pad, foot, discard.Left - pad - Px(8), Px(34));
            }
            else if (card == keys)
            {
                editKeys.Location = new Point(w - editKeys.Width - Px(4), Px(6));
                card.HintEnd = editKeys.Left;
                int gap = Px(6), width = (w - 2 * pad - gap) / 2, height = Math.Clamp((h - head - Px(12) - 3 * gap) / 4, Px(34), Px(62));
                for (int i = 0; i < tiles.Length; i++) tiles[i].SetBounds(pad + i % 2 * (width + gap), head + i / 2 * (height + gap), width, height);
            }
            else if (card == scope)
            {
                spectrum?.SetBounds(edge, edge, w - 2 * edge, h - 2 * edge);
            }
            else
            {
                export.Location = new Point(w - export.Width - Px(4), Px(6));
                card.HintEnd = export.Left;
                int third = (w - 2 * pad) / 3, foot = Px(26), y = head + Px(50);
                for (int i = 0; i < 3; i++)
                {
                    counts[i].SetBounds(pad - Px(4) + i * third, head - Px(4), third, Px(30));
                    countNames[i].SetBounds(pad - Px(3) + i * third, head + Px(26), third, Px(18));
                }
                this.head.SetBounds(pad - Px(6), y, w - 2 * pad + Px(6), this.head.Height);
                list.SetBounds(pad - Px(6), y + this.head.Height, w - 2 * pad + Px(6), Math.Max(0, h - y - this.head.Height - foot));
                noContacts.SetBounds(pad, y, w - 2 * pad, Math.Max(0, h - y - foot));
                where.SetBounds(pad - Px(3), h - foot, w - 2 * pad, foot - edge);
            }
        }

        internal void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = Areas.Ground;
            foreach (var card in new[] { receive, contact, keys, scope, log })
            {
                card.BackColor = Areas.Field;
                foreach (Control c in card.Controls) if (c is Label) { c.BackColor = Areas.Field; c.ForeColor = t.Muted; }
                card.Invalidate(true);
            }
            foreach (var l in counts) l.ForeColor = t.Text;
            given.ForeColor = FtxLook.Own;
            Feed.BackColor = list.BackColor = head.BackColor = Areas.Field;
            way.BackColor = BarSurface.Field;
            foreach (var f in new[] { callField, rstField, receivedField }) f.ApplyTheme();
            waiting.ApplyTheme(t); noContacts.ApplyTheme(t);
            waiting.BackColor = noContacts.BackColor = Areas.Field;
            editKeys.Tag = export.Tag = t.IsDark ? Theme.Mix(t.Accent, Color.White, 0.35f) : t.Accent;
            Theme.ApplyScrollbars(Feed, t.IsDark); Theme.ApplyScrollbars(list, t.IsDark);
            ShowContact();
        }

        // ---------------------------------------------------------------- Empfang

        internal void Receive(string text) { waiting.Present = false; Feed.Receive(text); }
        internal void Sent(string text) { waiting.Present = false; Feed.Sent(text); }
        internal void ShowWaiting() => waiting.Present = Feed.Items.Count == 0;
        /// <summary>Für den Selbsttest.</summary>
        internal ContestKeyTile Tile(int number) => tiles[number - 1];
        internal void FeedClick(string word, int nth = 1) => Feed.TestClick(word, nth);
        internal int SendingKey => pending?.Number ?? 0;
        internal ListBox Contacts => list;
    }
}
