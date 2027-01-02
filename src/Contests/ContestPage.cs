#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Contests
{
    /// <summary>
    /// Reiter „Conteste“ (Entwurf B, Wahl DG1MLK 2027-01-02): oben das Wochenende als Zeitstrahl, darunter die nächsten Termine, rechts der gewählte Contest.
    /// Die Termine rechnet <see cref="ContestList"/>, geladen wird nichts. Ein Klick auf ein Band stellt Betriebsart und Frequenz ein; gesendet wird nie.
    /// </summary>
    public sealed class ContestPage : Panel
    {
        private const string SettingsName = "conteste.txt";
        private static readonly TimeSpan Ahead = TimeSpan.FromDays(365);
        internal static readonly TimeSpan RemindBefore = TimeSpan.FromMinutes(15);

        private readonly RigControl rig;
        private readonly ModernButton[] views = { View(L.T("Alle")), View(L.T("Kurzwelle")), View(L.T("UKW")), View("DARC"), View(L.T("Merkliste")) };
        private readonly KwViewRow viewRow;
        private readonly ModernCombo mode = new() { Width = Px(110) }, band = new() { Width = Px(150) };
        private readonly ContestTimeline timeline = new();
        private readonly Panel header = new() { Dock = DockStyle.Top, Height = Px(54) };
        private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(30), BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly HintLabel hint = new();
        private readonly ContestDetail detail = new();
        private readonly EmptyHint nothing;
        private readonly CardPanel weekendCard = new() { Dock = DockStyle.Top }, listCard = new(), detailCard = new() { Dock = DockStyle.Right }, emptyCard = new() { Visible = false };
        private readonly Panel left = new() { Dock = DockStyle.Fill };
        private readonly Timer tick = new() { Interval = 1000 };

        private readonly HashSet<string> favorites = new();
        private readonly HashSet<(string, DateTime)> reminded = new();
        private List<Occurrence> all = new();
        private Occurrence? selected;
        private int view;
        private bool filling, demo, compact;
        private string wantedMode = "";
        private DateTime lastMinute, filledAt;
        private DateTime? fixedTime;

        /// <summary>Erinnerung an einen gemerkten Contest, für Protokoll und Hinweis.</summary>
        public event Action<string>? Remind;
        /// <summary>So viele Conteste laufen gerade (Zahl am Reiter).</summary>
        public int Running { get; private set; }
        public event Action? RunningChanged;

        internal DateTime Clock { set { fixedTime = value; Minute(); } }
        internal IReadOnlyList<Occurrence> Weekend => timeline.Rows;
        internal IReadOnlyList<Occurrence> Later => list.Items.Cast<Occurrence>().ToList();
        internal Occurrence? Selected => selected;
        internal ContestDetail Detail => detail;
        internal void Filter(int view, int mode = 0, int band = 0) { this.view = view; this.mode.SelectedIndex = mode; this.band.SelectedIndex = band; FillList(); }
        internal void Pick(string id) { var o = Weekend.Concat(Later).First(x => x.Contest.Id == id); Select(o); }

        private DateTime Now => fixedTime ?? Digital.TimeSync.UtcNow.UtcDateTime;

        // Spalten: Stern, Contest, Betriebsart, Bänder, UTC, Ortszeit, Beginn
        private static readonly int[] ColWidth = { Px(30), 0, Px(92), Px(96), Px(198), Px(134), Px(90) };
        private static readonly ListColumns.Optional[] Drop = { new(3), new(5), new(2) };
        internal static int[] Columns(int width) => ListColumns.Fit(width, 8, ColWidth, 1, 190, Drop);

        private static ModernButton View(string text) => new(text, ButtonKind.Segment) { Height = FieldPanel.FieldHeight - Px(6), Margin = Padding.Empty };
        private static Label Muted(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, Px(11), Px(6), 0), Tag = "muted" };

        public ContestPage(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Fill;
            Visible = false;
            LoadSettings();

            var bar = new SegmentBar { WrapContents = false, AccessibleName = L.T("Conteste") };
            bar.Controls.AddRange(views);
            viewRow = new KwViewRow(bar, new ModernButton("⟳", ButtonKind.Ghost) { Width = Px(36) }) { ShowRefresh = false };
            for (int i = 0; i < views.Length; i++) { int k = i; views[i].Click += (_, _) => { view = k; SaveSettings(); FillList(); }; }

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), WrapContents = false };
            mode.Items.AddRange(new object[] { L.T("Alle"), "CW", "SSB", "RTTY", "Digital" });
            band.Items.Add(L.T("Alle Bänder"));
            band.Items.AddRange(ContestList.HfBands.Concat(ContestList.VhfBands).ToArray<object>());
            mode.SelectedIndex = band.SelectedIndex = 0;
            foreach (var c in new Control[] { Muted(L.T("Betriebsart")), mode, Muted(L.T("Band")), band }) top.Controls.Add(c);

            nothing = new EmptyHint("", (L.T("Alle Conteste zeigen"), () => Filter(0)));
            hint.Text = L.T("Klick = Einzelheiten, Stern = Merkliste") + "   ·   " + L.T("Maßgebend ist die Ausschreibung des Veranstalters");

            var listSide = new Panel { Dock = DockStyle.Fill };
            listSide.Controls.Add(list);
            listSide.Controls.Add(header);
            listSide.Controls.Add(hint);
            emptyCard.Controls.Add(nothing);
            listCard.Controls.Add(listSide);
            weekendCard.Controls.Add(timeline);
            detailCard.Controls.Add(detail);
            left.Controls.Add(listCard);
            var gap = new Panel { Dock = DockStyle.Top, Height = Px(8) };
            left.Controls.Add(gap);
            left.Controls.Add(weekendCard);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Px(6), 0, 0) };
            body.Controls.Add(emptyCard);
            body.Controls.Add(left);
            body.Controls.Add(new Panel { Dock = DockStyle.Right, Width = Px(8) });
            body.Controls.Add(detailCard);
            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(viewRow);
            body.Resize += (_, _) => detailCard.Width = Math.Clamp(body.Width * 37 / 100, Px(300), Px(560));
            left.Resize += (_, _) =>
            {
                // sehr niedriges Fenster: statt Zeitstrahl und einer Liste ohne Zeilen nur die Liste, dann mit dem Wochenende
                if (left.Height > 0 && compact != left.Height < Px(260)) { compact = !compact; weekendCard.Visible = gap.Visible = hint.Visible = !compact; if (all.Count > 0) FillList(); }
                FitWeekend();
            };

            viewRow.Show(L.F("Termine berechnet nach den Ausschreibungen, Stand {0}", ContestList.Checked));
            mode.SelectedIndexChanged += (_, _) => { if (!filling) FillList(); };
            band.SelectedIndexChanged += (_, _) => { if (!filling) FillList(); };
            header.Paint += PaintHeader;
            list.DrawItem += DrawRow;
            list.Resize += (_, _) => { header.Invalidate(); list.Invalidate(); };
            list.SelectedIndexChanged += (_, _) => { if (!filling && list.SelectedItem is Occurrence o) Select(o); };
            list.MouseDown += (_, e) => { if (RowAt(e.Location) is { } o && e.X < Columns(list.ClientSize.Width)[1]) ToggleFavorite(o.Contest); };
            list.MouseMove += (_, e) => list.Cursor = RowAt(e.Location) != null && e.X < Columns(list.ClientSize.Width)[1] ? Cursors.Hand : Cursors.Default;
            timeline.Picked += Select;
            detail.StarPressed += () => { if (selected != null) ToggleFavorite(selected.Contest); };
            detail.OpenPressed += () => { if (selected != null) Shell.Open(selected.Contest.Url); };
            detail.Tune += Tune;
            tick.Tick += (_, _) => Tick();
            tick.Start(); // auch bei anderem Reiter: Zahl am Reiter und Erinnerung
            VisibleChanged += (_, _) => { if (Visible) { Minute(); ShowNow(); } };
            Disposed += (_, _) => tick.Dispose();
        }

        // ------------------------------------------------------------ Einstellungen

        private void LoadSettings()
        {
            foreach (string line in SafeFile.ReadLinesOrEmpty(AppPaths.DataFile(SettingsName)))
            {
                var p = line.Split('=');
                if (p.Length != 2) continue;
                if (p[0] == "ansicht" && int.TryParse(p[1], out int v) && v >= 0 && v < views.Length) view = v;
                if (p[0] == "merkliste") favorites.UnionWith(p[1].Split(',').Where(id => ContestList.All.Any(c => c.Id == id)));
            }
        }

        private void SaveSettings()
        {
            if (demo) return;
            try { SafeFile.WriteAllLines(AppPaths.DataFile(SettingsName), new[] { "ansicht=" + view, "merkliste=" + string.Join(",", favorites.OrderBy(f => f, StringComparer.Ordinal)) }); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        internal void ToggleFavorite(Contest c)
        {
            if (!favorites.Remove(c.Id)) favorites.Add(c.Id);
            SaveSettings();
            if (view == 4) FillList();
            else { list.Invalidate(); ShowSelected(); }
        }

        // ------------------------------------------------------------ Liste

        private bool InView(Contest c) =>
            view switch { 1 => !c.Vhf, 2 => c.Vhf, 3 => c.Darc, 4 => favorites.Contains(c.Id), _ => true }
            && (mode.SelectedIndex switch { 0 => true, 4 => c.Digital, _ => c.Modes.Contains((string)mode.SelectedItem!) })
            && (band.SelectedIndex == 0 || c.Bands.Contains((string)band.SelectedItem!));

        /// <summary>Wochenende in Ortszeit: bis Montag früh das laufende, danach das nächste. Es beginnt am Freitagmittag.</summary>
        internal static (DateTime From, DateTime To) WeekendOf(DateTime local)
        {
            var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7));
            if (local < monday.AddHours(6)) monday = monday.AddDays(-7);
            return (monday.AddDays(4).AddHours(12), monday.AddDays(7).AddHours(6));
        }

        private void FillList()
        {
            for (int i = 0; i < views.Length; i++) { views[i].Checked = i == view; views[i].Invalidate(); }
            var now = Now;
            var (from, to) = WeekendOf(now.ToLocalTime());
            DateTime fromUtc = from.ToUniversalTime(), toUtc = to.ToUniversalTime();
            all = ContestList.Between(fromUtc < now ? fromUtc : now, now + Ahead);
            filledAt = now;
            var fits = all.Where(o => InView(o.Contest)).ToList();
            // Der Zeitstrahl zeigt auch, was an diesem Wochenende schon vorbei ist
            var weekend = fits.Where(o => o.Over > fromUtc && o.Start < toUtc).ToList();
            var later = fits.Where(o => o.Over > now && (compact || !weekend.Contains(o))).ToList();

            // Zeitstrahl nur so breit wie nötig, auf volle sechs Stunden
            DateTime a = from, b = to;
            if (weekend.Count > 0)
            {
                DateTime first = weekend.Min(o => o.Start).ToLocalTime(), last = weekend.Max(o => o.Over).ToLocalTime();
                if (first > a) a = first.Date.AddHours(first.Hour / 6 * 6);
                if (last < b) b = last.Date.AddHours((int)Math.Ceiling(last.TimeOfDay.TotalHours / 6) * 6);
            }
            if ((b - a).TotalHours < 24) (a, b) = (a.Date, a.Date.AddDays(1)); // ein kurzer Contest: der ganze Tag als Maßstab
            var saturday = from.Date.AddDays(1);
            timeline.Show(L.T("Dieses Wochenende") + "  ·  " + ContestText.Day(saturday) + " – " + ContestText.Day(saturday.AddDays(1)), weekend, a, b);
            FitWeekend();

            filling = true;
            int keepTop = list.TopIndex;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var o in later) list.Items.Add(o);
            if (later.Count > 0 && keepTop > 0) list.TopIndex = Math.Min(keepTop, later.Count - 1);
            list.EndUpdate();
            filling = false;
            nothing.Message = view == 4 && favorites.Count == 0 ? L.T("Noch kein Contest auf der Merkliste. Ein Klick auf den Stern vor dem Namen setzt ihn darauf, das Programm erinnert dich dann 15 Minuten vor Beginn.")
                : L.T("In den nächsten zwölf Monaten ist in dieser Auswahl kein Contest.");
            nothing.Present = fits.Count == 0 || later.Count == 0 && weekend.Count == 0;
            emptyCard.Visible = nothing.Present;
            left.Visible = detailCard.Visible = !nothing.Present;
            Select(selected != null && (weekend.Contains(selected) || later.Contains(selected)) ? selected
                : weekend.FirstOrDefault(o => o.Running(now)) ?? weekend.FirstOrDefault(o => o.Over > now) ?? later.FirstOrDefault() ?? weekend.FirstOrDefault());
        }

        /// <summary>Alle Zeilen des Wochenendes bequem, in niedrigen Fenstern enger, damit darunter noch die Liste bleibt.</summary>
        private void FitWeekend()
        {
            int n = timeline.Rows.Count, edge = weekendCard.Padding.Vertical;
            int height = Math.Max(ContestTimeline.Least(n), Math.Min(ContestTimeline.Wanted(n), left.Height / 2)) + edge;
            if (weekendCard.Height != height) weekendCard.Height = height;
        }

        private Occurrence? RowAt(Point p) { int i = list.IndexFromPoint(p); return i >= 0 && list.GetItemRectangle(i).Contains(p) ? (Occurrence)list.Items[i] : null; }

        private void Select(Occurrence? o)
        {
            selected = o;
            filling = true;
            list.SelectedIndex = o == null ? -1 : list.Items.IndexOf(o);
            filling = false;
            ShowSelected();
        }

        private void ShowSelected()
        {
            if (rig.LastStatus is { Valid: true } st && wantedMode.Length == 0) wantedMode = st.Mode is '3' or '7' ? "CW" : "SSB";
            detail.Select(selected, selected != null && favorites.Contains(selected.Contest.Id), demo ? "JO50AA" : ShortwaveInfo.MyLocator, wantedMode);
            ShowNow();
        }

        private void ShowNow()
        {
            timeline.ShowNow(Now, selected);
            detail.ShowNow(Now, rig.Connected && rig.LastStatus is { Valid: true } s ? s.FrequencyHz : 0);
        }

        private void Tune(ContestSpot spot)
        {
            wantedMode = spot.Mode;
            if (selected != null) rig.Tune(spot.TuneHz, spot.RigMode, selected.Contest.Name, digital: spot.Dial || spot.Mode == "HELL"); // ohne Verbindung steht der Grund in der Meldung
        }

        // ------------------------------------------------------------ Zeit

        private void Tick()
        {
            var now = Now;
            if (now.Minute != lastMinute.Minute || Math.Abs((now - lastMinute).TotalMinutes) >= 1) Minute();
            else if (Visible) detail.ShowNow(now, rig.Connected && rig.LastStatus is { Valid: true } s ? s.FrequencyHz : 0);
        }

        /// <summary>Jede Minute: Zahl am Reiter, Erinnerungen und, solange die Seite offen ist, die Anzeige.</summary>
        private void Minute()
        {
            var now = lastMinute = Now;
            var near = ContestList.Between(now, now + RemindBefore + TimeSpan.FromSeconds(1));
            int running = near.Count(o => o.Running(now));
            if (running != Running) { Running = running; RunningChanged?.Invoke(); }
            foreach (var o in near.Where(o => o.Start > now && favorites.Contains(o.Contest.Id)))
                if (reminded.Add((o.Contest.Id, o.Start))) Remind?.Invoke(L.F("{0} beginnt um {1} Uhr.", o.Contest.Name, o.Start.ToLocalTime().ToString("HH:mm")));
            if (!Visible && fixedTime == null) return;
            // neu aufbauen, sobald ein Termin vorbei ist, ein anderer Tag beginnt oder das Wochenende wechselt
            if (all.Count == 0 || filledAt.ToLocalTime().Date != now.ToLocalTime().Date || WeekendOf(filledAt.ToLocalTime()) != WeekendOf(now.ToLocalTime())
                || all.Any(o => o.Over > filledAt && o.Over <= now)) FillList();
            else { ShowNow(); list.Invalidate(); }
        }

        // ------------------------------------------------------------ Darstellung

        private static readonly Font NameFont = new("Segoe UI Semibold", 9.5f), HeadFont = new("Segoe UI Semibold", 9f), StarFont = new("Segoe UI Symbol", 11f);

        private void PaintHeader(object? sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Surface);
            TextRenderer.DrawText(e.Graphics, compact ? L.T("Conteste") : L.T("Nächste Wochen"), ContestText.Head, new Rectangle(Px(12), 0, header.Width - Px(24), Px(28)), t.Text, ContestText.Cell);
            var x = Columns(list.ClientSize.Width);
            string[] titles = { "", L.T("Contest"), L.T("Betriebsart"), L.T("Bänder"), "UTC", L.T("Ortszeit"), L.T("Beginn") };
            for (int i = 1; i < titles.Length; i++)
            {
                int width = (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i] - Px(6);
                if (width > Px(24)) TextRenderer.DrawText(e.Graphics, titles[i], HeadFont, new Rectangle(x[i], Px(28), width, Px(26)), t.Muted, ContestText.Cell);
            }
        }

        private void DrawRow(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var t = Theme.Current;
            var g = e.Graphics;
            var o = (Occurrence)list.Items[e.Index];
            var c = o.Contest;
            var now = Now;
            bool runs = o.Running(now), sel = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            using (var b = new SolidBrush(sel ? t.Selection : runs ? Theme.Mix(t.Surface, t.Success, 0.16f) : e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f))) g.FillRectangle(b, r);
            var x = Columns(r.Width);
            void Put(int i, string what, Color color, Font? font = null)
            {
                int width = (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - Px(6);
                if (width > Px(20)) TextRenderer.DrawText(g, what, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, width, r.Height), color, ContestText.Cell);
            }
            bool star = favorites.Contains(c.Id);
            Put(0, star ? "★" : "☆", star ? t.Warn : Theme.Mix(t.Surface, t.Muted, 0.6f), StarFont);
            Put(1, c.Name, t.Accent, NameFont);
            if (x[3] > x[2])
            {
                int at = r.X + x[2];
                foreach (string m in c.Modes)
                {
                    int w = TextRenderer.MeasureText(m, ContestText.ChipFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(12);
                    var chip = new Rectangle(at, r.Y + (r.Height - Px(18)) / 2, w, Px(18));
                    Areas.Fill(g, chip, Px(4), ContestText.Fill(m, t));
                    TextRenderer.DrawText(g, m, ContestText.ChipFont, chip, ContestText.Ink(t), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    at += w + Px(4);
                }
            }
            Put(3, ContestText.Bands(c), t.Text);
            Put(4, ContestText.Range(o.Start, o.End), t.Text);
            DateTime ls = o.Start.ToLocalTime(), le = o.End.ToLocalTime();
            Put(5, (ls.Date != o.Start.Date ? ls.ToString("ddd", System.Globalization.CultureInfo.CurrentCulture) + " " : "") + ContestText.Clock(ls, le), t.Muted);
            Put(6, ContestText.Until(o, now), runs ? t.Success : o.Start - now < TimeSpan.FromHours(1) ? t.Accent : t.Muted);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg; ForeColor = t.Text;
            listCard.Controls[0].BackColor = list.BackColor = hint.BackColor = t.Surface;
            list.ForeColor = t.Text; hint.ForeColor = t.Muted;
            foreach (var c in new[] { mode, band }) { c.BackColor = t.Surface2; c.ForeColor = t.Text; }
            foreach (Control c in mode.Parent!.Controls) if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            nothing.ApplyTheme(t);
            viewRow.ApplyTheme();
            detail.ApplyTheme();
            Theme.ApplyScrollbars(list, t.IsDark);
            header.Invalidate(); list.Invalidate(); timeline.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: feste Uhrzeit und Merkliste. Mit FT991A_SNAPSHOT_CONTEST ein anderer Zeitpunkt (UTC, zum Beispiel 2027-09-04T10:00), mit „LEER“ die leere Merkliste.</summary>
        public void Demo()
        {
            demo = true;
            string wish = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_CONTEST") ?? "";
            favorites.Clear();
            if (wish != "LEER") favorites.UnionWith(new[] { "darc-10m", "darc-rtty" });
            view = wish == "LEER" ? 4 : 0;
            fixedTime = DateTime.TryParse(wish, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : new DateTime(2027, 1, 2, 18, 20, 0, DateTimeKind.Utc);
            Minute();
            FillList();
        }
    }
}
