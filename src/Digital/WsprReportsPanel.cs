// WSPR-Rapporte im Reiter „Digital“: Liste der Stationen, die das eigene Signal gehört haben.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>
/// Fragt nach einer eigenen WSPR-Sendung, beim ersten Anzeigen und auf Knopfdruck ab. Fehler stehen nur in der Zeile über der Liste,
/// die letzte Liste bleibt dabei stehen.
/// </summary>
internal sealed class WsprReportsPanel : Panel
{
    private const int MinPauseMs = 15_000, StaleMs = 10 * 60_000;

    private sealed record Column(string Head, int At100, Func<WsprReport, string> Cell, bool Right = false) { internal int Width => Px(At100); }
    /// <summary>In schmalen Fenstern entfallen diese Spalten zuerst, in dieser Reihenfolge.</summary>
    private static readonly string[] Optional = ["Frequenz", "Locator", "Leistung", "Richtung", "Ortszeit", "Land"];
    private readonly Dictionary<WsprReport, (string Country, string Time)> places = [];
    private static readonly Column[] AllColumns =
    [
        new("UTC", 86, r => r.Utc.ToString(r.Utc.Date == TimeSync.UtcNow.UtcDateTime.Date ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture)),
        new("Rufzeichen", 92, r => r.Call),
        new("Land", 160, _ => ""), // Land und Ortszeit kommen aus places
        new("Ortszeit", 96, _ => ""),
        new("Locator", 66, r => r.Locator.Length > 0 ? r.Locator : "–"),
        new("Entfernung", 84, r => r.Path(out var km, out _) ? km.ToString("#,0", CultureInfo.CurrentCulture) + " km" : "–", true),
        new("Richtung", 66, r => r.Path(out _, out var deg) ? deg.ToString("0", CultureInfo.InvariantCulture) + "°" : "–", true),
        new("SNR", 64, r => Signed(r.Snr) + " dB", true),
        new("Drift", 66, r => Signed(r.Drift) + " Hz", true),
        new("Frequenz", 108, r => (r.Hz / 1e6).ToString("0.000000", CultureInfo.CurrentCulture) + " MHz", true),
        new("Leistung", 126, r => WsprSpot.PowerText(r.Dbm), true)
    ];

    private readonly Label title = new() { Dock = DockStyle.Left, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 9.5f) };
    private readonly Label state = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ModernButton refresh = new(L.T("Aktualisieren")) { Dock = DockStyle.Right, Margin = Padding.Empty };
    private readonly ModernButton enlarge = new(L.T("Karte vergrößern")) { Dock = DockStyle.Right, Margin = Padding.Empty };
    private readonly Panel buttonGap = new() { Dock = DockStyle.Right, Width = Px(8) };
    private readonly WsprMapView map = new(large: false) { Dock = DockStyle.Fill };
    /// <summary>Karte rechts neben der Liste; der Rand links hält Abstand.</summary>
    private readonly Panel mapSide = new() { Dock = DockStyle.Right, Visible = false, Padding = new Padding(Px(12), 0, 0, 0) };
    private WsprMapWindow? mapWindow;
    /// <summary>Gewählte Station (Liste oder Karte) und Stationen unter dem Mauszeiger.</summary>
    private string? chosen;
    private string[] hover = [];
    private bool filling;
    private readonly Panel top = new() { Dock = DockStyle.Top, Height = Px(30), Padding = new Padding(Px(4), 1, 0, Px(3)) };
    private readonly Panel head = new() { Dock = DockStyle.Top, Height = Px(22) };
    private readonly Label empty = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(Px(16)) };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(22), BorderStyle = BorderStyle.None, IntegralHeight = false, Visible = false };
    private readonly Font bold = new("Segoe UI Semibold", 9f), small = new("Segoe UI", 8.5f);
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly CancellationTokenSource stop = new();
    private readonly WsprReportPlan plan = new();
    private readonly Func<Uri, CancellationToken, Task<string>> download;
    /// <summary>Alles Geladene und davon, was der Filter zeigt.</summary>
    private List<WsprReport> all = [], reports = [];
    /// <summary>Die Antwort war voll, ältere Rapporte können fehlen.</summary>
    private bool cut;
    private WsprFilter filter = WsprFilter.Default;
    private bool restored;
    private long filteredAt;
    private readonly WsprFilterBar filters = new(19) { Dock = DockStyle.Left };
    private string shownCall = "", problem = "";
    private DateTimeOffset? loadedAt;
    private long lastTry = long.MinValue / 2;
    private bool busy;

    /// <summary>Von selbst abfragen; aus bei Bildvorschau und Selbsttest.</summary>
    private readonly Func<bool> automatic;

    internal WsprReportsPanel(Func<bool> automatic, Func<Uri, CancellationToken, Task<string>>? download = null)
    {
        this.automatic = automatic;
        this.download = download ?? WsprLive.Download;
        title.Text = L.T("Rapporte: Wer hat mich gehört?");
        filters.Changed += SetFilter;
        filters.Set(filter, []);
        top.Controls.AddRange([state, enlarge, buttonGap, refresh, filters, title]);
        mapSide.Controls.Add(map);
        Controls.AddRange([list, empty, head, mapSide, top]);
        empty.Click += (_, _) => { if (noCall) OwnStation.Edit(); else if (FilteredOut) SetFilter(WsprFilter.Default); };
        list.AccessibleName = title.Text;
        var tips = new ModernTip { AutoPopDelay = 20000 };
        tips.SetToolTip(refresh, L.T("Fragt wspr.live nach den Meldungen der letzten 24 Stunden. Übertragen wird nur das eigene Rufzeichen."));
        tips.SetToolTip(head, L.T("Land nach dem Rufzeichen. Ortszeit der Station zum Zeitpunkt der Sendung, mit Sommerzeit; „ca.“ nahe einer Zeitzonengrenze, (+1) am nächsten Tag.\nEntfernung und Richtung gelten vom gesendeten Locator aus.\nSNR: Signal-Rausch-Abstand beim Empfänger, bezogen auf 2500 Hz.\nDrift: Frequenzänderung in Hz vom Anfang bis zum Ende der Sendung (knapp 2 Minuten), + steigend, - fallend. Mehr als ±1 kommt meist vom Sender.\nDie Empfänger melden ganze Zahlen. 0 heißt meist weniger als 1 Hz, kann aber auch „nicht gemessen“ bedeuten."));
        tips.SetToolTip(state, L.T("Drift: Median aller Rapporte, damit einzelne driftende Empfänger nicht stören. Dahinter steht, wie viele Rapporte überhaupt eine Drift nennen.\nDie übrigen melden 0: meist weniger als 1 Hz, vielleicht auch nicht gemessen."));
        tips.SetToolTip(enlarge, L.T("Die Weltkarte in einem eigenen Fenster, mit Rufzeichen an den Stationen.\nKleine Karte: Mausrad vergrößert, Ziehen verschiebt, Doppelklick öffnet das Fenster."));
        enlarge.Click += (_, _) => OpenMap();
        map.OpenRequested += () => OpenMap();
        Connect(map);
        list.SelectedIndexChanged += (_, _) => { if (!filling) Choose((list.SelectedItem as WsprReport)?.Call, fromList: true); };
        list.MouseMove += (_, e) => { int i = list.IndexFromPoint(e.Location); Hover(i >= 0 && i < list.Items.Count && list.Items[i] is WsprReport r ? [r.Call] : []); };
        list.MouseLeave += (_, _) => Hover([]);
        refresh.Click += async (_, _) => await Load();
        head.Paint += (_, e) => DrawHead(e.Graphics);
        head.SizeChanged += (_, _) => { head.Invalidate(); list.Invalidate(); };
        list.DrawItem += DrawReport;
        list.HandleCreated += (_, _) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        timer.Tick += async (_, _) => await Tick();
        VisibleChanged += async (_, _) => { if (Visible) { timer.Start(); await Tick(); } };
        ShowState();
        ApplyTheme();
        SizeChanged += (_, _) => { FitMap(); FitTop(); Invalidate(); };
    }

    // ------------------------------------------------------------ Karte

    /// <summary>Breite der Liste mit allen Spalten.</summary>
    internal static int FullListWidth => AllColumns.Sum(c => c.Width) + Px(12) + SystemInformation.VerticalScrollBarWidth;

    /// <summary>Breite der Karte neben der Liste; 0 = kein Platz. Die Liste behält immer alle Spalten, dann bleibt nur die Großansicht.</summary>
    internal static int MapWidth(int width, int height)
    {
        int room = width - FullListWidth, wanted = Math.Min(room, height * 21 / 10 + Px(12));
        return room >= Px(300) && height >= Px(110) ? wanted : 0;
    }

    private void FitMap()
    {
        int room = MapWidth(DisplayRectangle.Width, DisplayRectangle.Height - top.Height), width = reports.Count > 0 ? room : 0;
        MapWidthNow = width;
        if (width > 0) mapSide.Width = width;
        mapSide.Visible = width > 0;
        // ohne Karte ist es eng: kurze Aufschrift, damit die Zusammenfassung daneben lesbar bleibt
        string text = room > 0 ? L.T("Karte vergrößern") : L.T("Karte");
        if (enlarge.Text == text) return;
        enlarge.Text = text;
        enlarge.FitWidth();
    }

    /// <summary>Im schmalen Bereich kürzere Aufschriften: Filter und Tasten müssen immer ganz zu sehen sein.</summary>
    private void FitTop()
    {
        static int Wide(string text, Font font) => TextRenderer.MeasureText(text, font).Width;
        string longTitle = L.T("Rapporte: Wer hat mich gehört?"), longRefresh = L.T("Aktualisieren");
        int room = top.ClientSize.Width - top.Padding.Horizontal - filters.Width - (all.Count > 0 ? enlarge.Width + buttonGap.Width : 0);
        int titleWidth = Wide(longTitle, title.Font) + Px(12), refreshWidth = Wide(longRefresh, refresh.Font) + Px(30);
        title.Text = room >= titleWidth + refreshWidth + Px(200) ? longTitle : L.T("Rapporte");
        title.Width = Wide(title.Text, title.Font) + Px(12);
        string text = room >= title.Width + refreshWidth ? longRefresh : "⟳";
        ShowTitle = room >= title.Width + Wide(text, refresh.Font) + Px(30);
        title.Visible = ShowTitle;
        if (refresh.Text == text) return;
        refresh.Text = text;
        refresh.AccessibleName = longRefresh;
        refresh.FitWidth();
    }

    private bool ShowTitle { get; set; } = true;
    /// <summary>Titel, Filter und Tasten passen nebeneinander.</summary>
    internal bool TopFits => (ShowTitle ? title.Width : 0) + filters.Width + refresh.Width + (all.Count > 0 ? enlarge.Width + buttonGap.Width : 0) <= top.ClientSize.Width - top.Padding.Horizontal;

    // ------------------------------------------------------------ Filter

    private static string FilterFile => AppPaths.WindowFile("wspr-filter.txt");
    internal WsprFilter Filter => filter;
    internal WsprFilterBar FilterBar => filters;
    /// <summary>Es gibt Rapporte, aber keinen mit diesem Filter; ein Klick auf den Hinweis zeigt wieder alle.</summary>
    private bool FilteredOut => all.Count > 0 && reports.Count == 0;

    internal void SetFilter(WsprFilter wanted)
    {
        if (wanted == filter) return;
        filter = wanted;
        if (automatic())
            try { SafeFile.WriteAllLines(FilterFile, [filter.ToLine()]); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Fill();
        ShowState();
    }

    private void Restore()
    {
        restored = true;
        if (WsprFilter.Parse(SafeFile.ReadLinesOrEmpty(FilterFile).FirstOrDefault()) is not { } last) return;
        filter = last;
        Fill();
    }

    private void Connect(WsprMapView view)
    {
        view.CountryOf = r => places.GetValueOrDefault(r).Country ?? "";
        view.Chosen += call => Choose(call, fromList: false);
        view.Hovered += Hover;
        view.LocatorRequested += () => { if (OwnStation.Edit()) ShowMaps(); };
    }

    internal string? ChosenCall => chosen;
    internal WsprMapView MapView => map;
    internal string? SelectedCall => (list.SelectedItem as WsprReport)?.Call;
    /// <summary>0 = ausgeblendet.</summary>
    internal int MapWidthNow { get; private set; }
    internal int ListWidthNow => DisplayRectangle.Width - MapWidthNow;

    internal void Choose(string? call, bool fromList)
    {
        chosen = call;
        if (!fromList)
        {
            filling = true;
            // die neueste Zeile der Station; ist schon eine von ihr gewählt, bleibt sie
            if ((list.SelectedItem as WsprReport)?.Call != call) list.SelectedIndex = call is null ? -1 : reports.FindIndex(r => r.Call == call);
            filling = false;
        }
        Mark();
    }

    private void Hover(string[] calls)
    {
        if (hover.SequenceEqual(calls)) return;
        hover = calls;
        Mark();
    }

    /// <summary>Gewählte und überfahrene Station in Liste und Karten hervorheben.</summary>
    private void Mark()
    {
        list.Invalidate();
        map.Mark(chosen, hover);
        mapWindow?.View.Mark(chosen, hover);
    }

    /// <summary>Eigener Standort, auch wenn der Filter gerade keinen Rapport zeigt.</summary>
    private string MapLocator => ShortwaveInfo.MyLocator is { Length: > 0 } own ? own : all.Find(r => r.SentLocator.Length > 0)?.SentLocator ?? "";

    private void ShowMaps()
    {
        string locator = MapLocator;
        map.SetData(reports, locator, "");
        if (mapWindow is { } open) ShowWindow(open, locator);
        Mark();
    }

    private void ShowWindow(WsprMapWindow open, string locator)
    {
        open.View.SetData(reports, locator, MapMessage);
        open.Filters.Set(filter, WsprFilter.BandsOf(all));
        open.Text = L.T("Rapporte: Wer hat mich gehört?") + (shownCall.Length > 0 ? "  " + shownCall : "") + " – TRX-Manager";
        open.StateText = state.Text;
    }

    /// <summary>Karte im eigenen Fenster; ist sie schon offen, nach vorn holen.</summary>
    internal WsprMapWindow OpenMap(bool remember = true)
    {
        if (mapWindow is { } open)
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return open;
        }
        var window = new WsprMapWindow(remember);
        mapWindow = window;
        Connect(window.View);
        window.Filters.Changed += SetFilter;
        window.View.Now = map.Now;
        window.FormClosed += (_, _) => { if (mapWindow == window) mapWindow = null; };
        ShowWindow(window, MapLocator);
        Mark();
        window.Show();
        return window;
    }

    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Areas.Paint(e.Graphics, DisplayRectangle); }

    internal IReadOnlyList<WsprReport> Reports => reports;
    internal string StateText => state.Text;
    internal string EmptyText => empty.Text;
    /// <summary>Es fehlt das eigene Rufzeichen; ein Klick auf den Hinweis fragt danach.</summary>
    private bool noCall;
    internal WsprReportPlan Plan => plan;

    /// <summary>Eine eigene WSPR-Sendung ist vollständig hinausgegangen.</summary>
    internal void Sent(DateTimeOffset end)
    {
        plan.Sent(end);
        timer.Start();
        ShowState();
    }

    private async Task Tick()
    {
        if (!automatic() || busy) return;
        if (!restored) Restore();
        // kurze Zeiträume wandern mit der Uhr
        if (Environment.TickCount64 - filteredAt > 10_000 && !filter.Apply(all, map.Now()).SequenceEqual(reports)) { Fill(); ShowState(); }
        long now = Environment.TickCount64;
        bool newCall = shownCall != TxGuard.Callsign, firstLook = loadedAt is null && TxGuard.TxEnabled && now - lastTry > StaleMs;
        if (Visible && FindForm() is not null && (newCall || firstLook) || now - lastTry > MinPauseMs && plan.Take(TimeSync.UtcNow)) await Load();
        else if (!Visible && mapWindow is null && plan.Next is null) timer.Stop();
    }

    internal async Task Load()
    {
        if (busy || stop.IsCancellationRequested) return;
        string call = TxGuard.Callsign;
        if (call != shownCall) { all = []; loadedAt = null; cut = false; shownCall = call; Fill(); }
        problem = "";
        var address = WsprLive.Query(call);
        if (address is null) { ShowState(); return; }
        busy = true;
        lastTry = Environment.TickCount64;
        ShowState();
        try
        {
            var found = WsprLive.Parse(await download(address, stop.Token), out int rows);
            if (IsDisposed || stop.IsCancellationRequested) return;
            loadedAt = TimeSync.UtcNow;
            if (call == TxGuard.Callsign)
            {
                cut = rows >= WsprLive.MaxRows;
                bool news = !found.SequenceEqual(all);
                all = found;
                if (news || !filter.Apply(all, map.Now()).SequenceEqual(reports)) Fill();
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests) { problem = L.T("wspr.live bittet um eine Pause (zu viele Abfragen). Bitte in einigen Minuten wieder versuchen."); }
        catch (HttpRequestException ex) when (ex.StatusCode is { } code) { problem = L.F("wspr.live meldet einen Fehler ({0}). Bitte später wieder versuchen.", (int)code); }
        catch (HttpRequestException) { problem = L.T("wspr.live ist nicht erreichbar. Besteht eine Internetverbindung?"); }
        catch (OperationCanceledException) { problem = L.T("wspr.live antwortet nicht. Bitte später wieder versuchen."); }
        catch (FormatException) { problem = L.T("Die Antwort von wspr.live war nicht lesbar. Bitte später wieder versuchen."); }
        finally
        {
            busy = false;
            if (!IsDisposed && !stop.IsCancellationRequested) ShowState();
        }
    }

    private void Fill()
    {
        reports = filter.Apply(all, map.Now());
        filteredAt = Environment.TickCount64;
        filters.Set(filter, WsprFilter.BandsOf(all));
        places.Clear();
        foreach (var r in reports)
        {
            var country = r.Call.Equals(r.Locator, StringComparison.OrdinalIgnoreCase) ? null : Countries.Of(r.Call);
            places[r] = (country?.Name ?? "", Countries.LocalTimeText(country, r.Locator, r.Utc));
        }
        var kept = list.SelectedItem as WsprReport;
        int first = list.TopIndex;
        filling = true;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange([.. reports]);
        // die gewählte Station bleibt auch nach einer neuen Abfrage gewählt
        int again = kept is null ? -1 : reports.IndexOf(kept) is >= 0 and var same ? same : reports.FindIndex(r => r.Call == kept.Call);
        if (again >= 0) { list.SelectedIndex = again; list.TopIndex = Math.Min(first, list.Items.Count - 1); }
        list.EndUpdate();
        filling = false;
        chosen = again >= 0 ? reports[again].Call : null;
        hover = [];
        ShowMaps();
    }

    /// <summary>Zeile über der Liste; ohne Rapporte steht der Grund groß an ihrer Stelle.</summary>
    private void ShowState()
    {
        noCall = WsprLive.Query(TxGuard.Callsign) is null;
        string next = plan.Next is { } due ? L.F("Nächste Abfrage um {0:HH:mm} UTC.", due.UtcDateTime.AddSeconds(59)) : "";
        string text;
        if (noCall) text = L.T("Hier klicken und das eigene Rufzeichen eintragen.");
        else if (busy) text = L.T("Rapporte werden abgefragt …");
        else if (problem.Length > 0) text = Join(problem, next);
        else if (loadedAt is null) text = Join(plan.Next is null ? L.T("Noch nicht abgefragt.") : L.T("Sendung beendet, die Empfänger melden erst nach einigen Minuten."), next);
        else if (all.Count == 0) text = Join(L.F("In den letzten 24 Stunden hat niemand {0} gemeldet (Stand {1:HH:mm} UTC).", shownCall, loadedAt.Value.UtcDateTime), next);
        else if (reports.Count == 0) text = Join(FilterReason + " " + L.T("Hier klicken, um alle Rapporte der letzten 24 Stunden zu zeigen."), next);
        else text = Join(Summary(), next);
        state.Text = reports.Count > 0 ? text : "";
        state.ForeColor = problem.Length > 0 ? Theme.Current.Warn : Theme.Current.Muted;
        empty.Text = text;
        list.Visible = head.Visible = reports.Count > 0;
        empty.Visible = reports.Count == 0;
        empty.Cursor = noCall || FilteredOut ? Cursors.Hand : Cursors.Default;
        refresh.Enabled = !busy && !noCall;
        enlarge.Visible = buttonGap.Visible = all.Count > 0;
        filters.Visible = !noCall;
        FitMap();
        FitTop();
        if (mapWindow is { } open) { open.StateText = state.Text; open.View.SetMessage(MapMessage); }
    }

    /// <summary>Warum die Auswahl leer ist, mit dem letzten Rapport auf diesem Band, sonst dem letzten überhaupt.</summary>
    private string FilterReason
    {
        get
        {
            var last = all.Where(r => WsprFilter.BandOf(r.Hz) == filter.Band).MaxBy(r => r.Utc) ?? all.MaxBy(r => r.Utc)!;
            string time = last.Utc.ToString(last.Utc.Date == map.Now().Date ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture);
            return L.F("Keine Rapporte für die Auswahl „{0}“.", filter.Name) + " " + L.F("Die letzte gehörte Sendung begann um {0} UTC auf {1}.", time, WsprFilter.BandOf(last.Hz));
        }
    }
    /// <summary>In der Großansicht gibt es nichts zum Anklicken, die Filter stehen dort darüber.</summary>
    private string MapMessage => FilteredOut && !busy && problem.Length == 0 ? FilterReason : empty.Text;

    private static string Join(string a, string b) => b.Length > 0 ? a + " " + b : a;

    private string Summary()
    {
        string text = L.F("{0} Rapporte von {1} Stationen, Stand {2:HH:mm} UTC.", reports.Count, reports.Select(r => r.Call).Distinct().Count(), loadedAt!.Value.UtcDateTime);
        if (cut) text += " " + L.F("Nur die neuesten {0} geladen.", WsprLive.MaxRows);
        var far = reports.Where(r => r.Path(out _, out _)).MaxBy(r => { r.Path(out var km, out _); return km; });
        if (far is not null) text += " " + L.F("Am weitesten: {0}, {1:#,0} km.", far.Call, far.Path(out var most, out _) ? most : 0);
        return text + " " + DriftText(reports);
    }

    /// <summary>Drift des eigenen Signals aus allen Rapporten. Die Anzahl zeigt, wie weit hinter einer 0 auch „nicht gemessen“ stehen kann.</summary>
    internal static string DriftText(IReadOnlyCollection<WsprReport> all)
    {
        double hz = WsprReport.MedianDrift(all);
        int with = all.Count(r => r.Drift != 0);
        return hz == 0 ? L.F("Drift: 0 Hz je Sendung ({0} von {1} melden eine).", with, all.Count)
            : L.F("Drift: {0:+0.#;-0.#} Hz je Sendung, {1:+0.0;-0.0} Hz/min ({2} von {3} melden eine).", hz, hz * 60 / WsprReport.Seconds, with, all.Count);
    }

    private static string Signed(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    /// <summary>Spalten, die in die Breite passen.</summary>
    internal static List<string> ColumnsFor(int width)
    {
        var shown = AllColumns.ToList();
        foreach (var name in Optional)
        {
            if (shown.Sum(c => c.Width) + Px(12) <= width) break;
            shown.RemoveAll(c => c.Head == name);
        }
        return shown.ConvertAll(c => c.Head);
    }

    private IEnumerable<(Column Column, Rectangle Area)> Cells(Rectangle row)
    {
        // Breite des Kopfs samt Rollbalken, damit Kopf und Zeilen gleich stehen
        var names = ColumnsFor(head.Width - SystemInformation.VerticalScrollBarWidth);
        int x = row.X + Px(6);
        foreach (var c in AllColumns)
        {
            if (!names.Contains(c.Head)) continue;
            yield return (c, new Rectangle(x, row.Y, c.Width - Px(10), row.Height));
            x += c.Width;
        }
    }

    private const TextFormatFlags Flat = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private void DrawHead(Graphics g)
    {
        g.Clear(Areas.Field);
        foreach (var (c, area) in Cells(new Rectangle(0, 0, head.Width, head.Height)))
            TextRenderer.DrawText(g, L.T(c.Head), small, area, Theme.Current.Muted, Flat | (c.Right ? TextFormatFlags.Right : 0));
    }

    private void DrawReport(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not WsprReport r) return;
        var t = Theme.Current;
        using (var back = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? t.Selection : r.Call == chosen || Array.IndexOf(hover, r.Call) >= 0 ? Theme.Mix(t.Surface, t.Selection, 0.5f) : t.Surface)) e.Graphics.FillRectangle(back, e.Bounds);
        if (e.Index > 0 && list.Items[e.Index - 1] is WsprReport above && above.Utc != r.Utc) // nächste Sendung
            using (var pen = new Pen(Theme.Mix(t.Border, t.Muted, 0.4f))) e.Graphics.DrawLine(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Right, e.Bounds.Y);
        foreach (var (c, area) in Cells(e.Bounds))
            TextRenderer.DrawText(e.Graphics, Cell(c, r), c.Head == "Rufzeichen" ? bold : list.Font, area, c.Head == "Rufzeichen" ? t.Accent : t.Text, Flat | (c.Right ? TextFormatFlags.Right : 0));
    }

    private string Cell(Column c, WsprReport r)
    {
        if (c.Head is not ("Land" or "Ortszeit")) return c.Cell(r);
        var place = places.GetValueOrDefault(r);
        string text = c.Head == "Land" ? place.Country : place.Time;
        return string.IsNullOrEmpty(text) ? "–" : text;
    }

    internal string PlaceText(WsprReport r) => places.TryGetValue(r, out var p) ? p.Country + "|" + p.Time : "";

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = Areas.Ground;
        Padding = Areas.Around;
        top.BackColor = mapSide.BackColor = buttonGap.BackColor = Areas.Field;
        title.BackColor = state.BackColor = Areas.Field;
        title.ForeColor = t.Text;
        list.BackColor = empty.BackColor = Areas.Field;
        list.ForeColor = t.Text;
        empty.ForeColor = problem.Length > 0 ? t.Text : t.Muted;
        state.ForeColor = problem.Length > 0 ? t.Warn : t.Muted;
        Theme.ApplyScrollbars(list, t.IsDark);
        filters.BackColor = Areas.Field;
        mapWindow?.ApplyTheme();
        Invalidate(true);
    }

    /// <summary>Für Bildschirmfotos: erfundene Rapporte, keine Abfrage.</summary>
    internal void Demo()
    {
        shownCall = TxGuard.Callsign;
        loadedAt = new DateTimeOffset(TimeSync.UtcNow.Date.AddHours(19).AddMinutes(8), TimeSpan.Zero);
        var sent = TimeSync.UtcNow.UtcDateTime.Date.AddHours(19).AddMinutes(2);
        all = new (int Back, string Call, string Grid, int Snr, int Drift)[]
        {
            (0, "VK7XYZ", "QE37pc", -14, 0), (0, "VK3XYZ", "QF22ma", -22, 0), (0, "ZL2XYZ", "RE78jt", -25, 0), (0, "VK6XYZ", "OF78wb", -21, 0), (0, "ZS6XYZ", "KG43ax", -19, 0), (0, "PY2XYZ", "GG66rk", -23, 0),
            (0, "JA1XYZ", "PM95uq", -20, 0), (0, "K6XYZ", "CM87wj", -26, 0), (0, "K9XYZ", "EN52ta", -18, 0), (0, "K1ABC", "FN42aa", -24, 0), (0, "VE3XYZ", "FN03hr", -16, 0), (0, "TF3XYZ", "HP94ad", -8, 0),
            (0, "EA8XYZ", "IL18rj", -17, 0), (0, "4X1XYZ", "KM72jb", -13, 0), (0, "OH8XYZ", "KP34ra", -19, -1), (0, "SV1XYZ", "KM17ux", -11, 0), (0, "EA3XYZ", "JN11bj", -7, 0), (0, "I0XYZ", "JN61fv", -9, 0),
            (0, "LZ1XYZ", "KN12qq", -12, 0), (0, "SP5XYZ", "KO02md", -6, 0), (0, "OK1XYZ", "JO70eb", -3, 0), (0, "GM4XYZ", "IO85jw", -10, 0), (0, "G4ABC", "IO91wm", -9, 0), (0, "G8XYZ", "IO91wm", -15, 0), (0, "F5XYZ", "JN18eu", -2, 0),
            (10, "EA8XYZ", "IL18rj", -20, 0), (10, "SM0XYZ", "JO89wi", -14, 1), (10, "G4ABC", "IO91wm", -11, 0), (10, "VK7XYZ", "QE37pc", -18, 0), (24, "VK2XYZ", "QF56od", -27, -2), (24, "G4ABC", "IO91wm", -8, 0)
        }.Select(p => new WsprReport(sent.AddMinutes(-p.Back), p.Call, p.Grid, "JO31", (p.Back < 24 ? 14097100 : 7040100) + p.Back, 23, p.Snr, p.Drift)).ToList();
        map.Now = () => sent;
        Fill();
        ShowState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            stop.Cancel();
            timer.Dispose();
            mapWindow?.Remember();
            mapWindow?.Dispose();
            mapWindow = null;
            bold.Dispose(); small.Dispose();
        }
        base.Dispose(disposing);
    }
}
