#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Reiter „Satelliten“: Überflüge der nächsten 24 Stunden am eigenen Locator, rechts der gewählte mit Himmelskarte. „Einstellen“ setzt Empfangsfrequenz und
    /// Betriebsart und führt die Frequenz dem Doppler nach. Gesendet wird nur mit PTT, nachdem „Senden vorbereiten“ den Sendeweg auf dem anderen VFO mit Split
    /// eingerichtet hat; mit dem Ende der Korrektur kommt dort alles zurück.
    /// </summary>
    public sealed class SatellitePage : Panel
    {
        private sealed record Row(Satellite Satellite, Pass Pass);

        private static readonly int[] Elevations = { 0, 5, 10, 20, 30 };
        private static readonly TimeSpan Ahead = TimeSpan.FromHours(24), Again = TimeSpan.FromMinutes(20), Old = TimeSpan.FromDays(10);
        private const string SettingsName = "satelliten.txt";

        private readonly RigControl rig;
        private readonly SatelliteFeed feed = new(AppPaths.DataFile(""));
        private readonly ModernButton[] views =
        {
            View(L.T("Alle")), View("FM"), View("SSB/CW"), View(L.T("Merkliste"))
        };
        private readonly ModernButton refresh = new("⟳", ButtonKind.Ghost) { Width = Px(36) };
        private readonly KwViewRow viewRow;
        private readonly ModernCombo elevation = new() { Width = Px(76) };
        private readonly TextBox locator = new() { Width = Px(76), BorderStyle = BorderStyle.FixedSingle, CharacterCasing = CharacterCasing.Upper, MaxLength = 6 };
        private readonly Panel header = new() { Dock = DockStyle.Top, Height = Px(26) };
        private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(28), BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly HintLabel hint = new();
        private readonly PassDetail detail = new();
        private readonly CardPanel card = new();
        private readonly EmptyHint noLocator, noOrbits, noPasses;
        private readonly ToolTip tip = new ModernTip { InitialDelay = 500 };
        private readonly Timer tick = new() { Interval = 500 };

        private List<Row> passes = new();
        private readonly Dictionary<int, Sgp4> orbits = new();
        private readonly Dictionary<int, SatChannel> chosen = new();
        private readonly Dictionary<SatChannel, double> places = new();
        private readonly HashSet<int> favorites = new();
        private Observer? observer;
        private string observerLocator = "";
        private int view, minElevation = 10, tipRow = -1;
        private DateTime computedAt = DateTime.MinValue, lastSecond, nextFeed;
        private bool computing, again, autoUpdate = true, filling;
        private DopplerTracker? tracker;
        private bool own;
        private (SatTxState, bool) shownTx;
        private (SatTxState, bool) TxNow => (rig.SatTx, transmit.Sending || rig.LastStatus is { Transmitting: true });
        /// <summary>Für den Selbsttest.</summary>
        internal PassDetail Detail => detail;
        internal bool TransmitActive => transmit.Active;
        private readonly SatTransmit transmit;
        private readonly Dictionary<string, int> trims = new();
        /// <summary>Abgleich der laufenden Korrektur; liest auch der Thread der Verbindung.</summary>
        private volatile int trim;
        private Form? form;
        private DateTime? fixedTime;
        private string? demoLocator;
        /// <summary>Uhr für den Selbsttest stellen.</summary>
        internal DateTime Clock { set => fixedTime = value; }
        internal DateTime Time => Now;
        internal DopplerTracker? Tracker => tracker;
        internal int RowCount => list.Items.Count;
        /// <summary>Ersten Überflug dieses Satelliten wählen und einstellen wie mit dem Knopf.</summary>
        internal void Press(string satellite)
        {
            list.SelectedIndex = list.Items.Cast<Row>().ToList().FindIndex(r => r.Satellite.Name == satellite);
            StartTracking();
        }

        /// <summary>Meldung fürs Protokoll; true = auch oben als Hinweis zeigen.</summary>
        public event Action<string, bool>? Info;

        private DateTime Now => fixedTime ?? Digital.TimeSync.UtcNow.UtcDateTime;
        private string MyLocator => demoLocator ?? ShortwaveInfo.MyLocator;

        // Spalten: Stern, Satellit, Betriebsart, Beginn, Ende, Höhe, Richtung, Empfang, Senden, Gehört
        private static readonly int[] ColWidth = { Px(30), Px(86), Px(86), Px(92), Px(62), Px(104), 0, Px(92), Px(176), Px(96) };
        private static readonly ListColumns.Optional[] Drop = { new(8), new(2), new(9), new(5, 62) };
        internal static int[] Columns(int width) => ListColumns.Fit(width, 8, ColWidth, 6, 112, Drop);

        private static ModernButton View(string text) => new(text, ButtonKind.Segment) { Height = FieldPanel.FieldHeight - Px(6), Margin = Padding.Empty };

        public SatellitePage(RigControl rigControl) : this(rigControl, null) { }

        internal SatellitePage(RigControl rigControl, SatTransmit? transmitter)
        {
            rig = rigControl;
            transmit = transmitter ?? new SatTransmit(rig);
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = Padding.Empty; // Abstand zum Rand hält das Hauptfenster
            LoadSettings();

            var bar = new SegmentBar { WrapContents = false, AccessibleName = L.T("Satelliten") };
            bar.Controls.AddRange(views);
            viewRow = new KwViewRow(bar, refresh);
            for (int i = 0; i < views.Length; i++) { int k = i; views[i].Click += (_, _) => { view = k; SaveSettings(); FillList(); }; }
            refresh.Click += async (_, _) => await Refresh(true);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), WrapContents = false };
            top.Controls.Add(Muted(L.T("Überflüge ab Höhe")));
            foreach (int e in Elevations) elevation.Items.Add(e + "°");
            elevation.SelectedIndex = Array.IndexOf(Elevations, minElevation);
            top.Controls.Add(elevation);
            top.Controls.Add(Muted(L.T("Mein Locator")));
            locator.Text = MyLocator;
            locator.Margin = new Padding(0, Px(8), 0, 0);
            top.Controls.Add(locator);

            noLocator = new EmptyHint(L.T("Hier stehen die Überflüge der Amateurfunksatelliten an deinem Standort. Dafür fehlt noch dein Locator."), (L.T("Locator eintragen"), () => { OwnStation.Edit(); TakeLocator(); }));
            noOrbits = new EmptyHint("", (L.T("Jetzt laden"), async () => await Refresh(true)));
            noPasses = new EmptyHint("");

            var listSide = new Panel { Dock = DockStyle.Fill };
            listSide.Controls.Add(list);
            listSide.Controls.Add(header);
            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(listSide);
            inner.Controls.Add(detail);
            inner.Controls.Add(hint);
            foreach (var h in new[] { noLocator, noOrbits, noPasses }) { (h == noPasses ? listSide : inner).Controls.Add(h); h.BringToFront(); }
            card.Controls.Add(inner);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Px(6), 0, 0) };
            body.Controls.Add(card);
            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(viewRow);

            hint.Text = "  " + L.T("Zeiten in Ortszeit") + "   ·   " + L.T("Doppelklick = einstellen, Stern = Merkliste") + "   ·   " + L.T("Gesendet wird nur mit PTT") + "   ·   " + L.T("Gehört: Meldungen der letzten 24 Stunden, AMSAT, status.amsat.org (CC BY 4.0)");

            elevation.SelectedIndexChanged += (_, _) => { minElevation = Elevations[elevation.SelectedIndex]; SaveSettings(); Compute(); };
            locator.TextChanged += (_, _) =>
            {
                if (filling) return;
                bool good = locator.Text.Length == 0 || OwnStation.IsLocator(locator.Text);
                locator.ForeColor = good ? Theme.Current.Text : Theme.Current.Danger;
                if (good && demoLocator == null) { ShortwaveInfo.MyLocator = locator.Text; TakeLocator(); }
            };
            header.Paint += PaintHeader;
            list.DrawItem += DrawRow;
            list.Resize += (_, _) => { header.Invalidate(); list.Invalidate(); };
            list.SelectedIndexChanged += (_, _) => { if (!filling) ShowSelected(); };
            list.MouseDown += (_, e) => { if (RowAt(e.Location) is { } r && e.X < Columns(list.ClientSize.Width)[1]) ToggleFavorite(r.Satellite); };
            list.MouseDoubleClick += (_, e) => { if (RowAt(e.Location) != null && e.X >= Columns(list.ClientSize.Width)[1]) StartTracking(); };
            list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && Selected != null) { e.Handled = true; StartTracking(); } };
            list.MouseMove += (_, e) => ShowTip(e.Location);
            detail.ChannelPicked += c => { chosen[Selected!.Satellite.Norad] = c; StopTracking(TrackEnd.User); ShowSelected(); list.Invalidate(); };
            detail.Moved += hz => { places[Channel(Selected!.Satellite)] = hz; if (TracksSelected) tracker!.MoveTo(hz); ShowNow(); };
            detail.TunePressed += () => { if (TracksSelected) StopTracking(TrackEnd.User); else StartTracking(); };
            detail.ArmPressed += ToggleSending;
            detail.PttPressed += () => { if (transmit.Active) transmit.Finish(); else Send(0); };
            detail.PttReleased += transmit.Finish;
            detail.WakePressed += () => Send(tracker?.Channel.Up?.ArmTone ?? 0);
            detail.Trimmed += hz => { trim = hz; if (tracker != null) { if (hz == 0) trims.Remove(tracker.Channel.Report); else trims[tracker.Channel.Report] = hz; SaveSettings(); } ShowNow(); };
            rig.SatTxFailed += text => { transmit.Abort(); Info?.Invoke(text, true); ShowNow(); };
            detail.Map.Swapped += SaveSettings;
            tip.SetToolTip(detail.Map, L.T("Erdkugel: ziehen dreht, Mausrad vergrößert, Doppelklick stellt zurück. Ein Klick auf die kleine Karte tauscht Erde und Himmel."));
            inner.Resize += (_, _) => detail.Width = Math.Clamp(inner.Width * 28 / 100, Px(312), Px(460));
            tick.Tick += (_, _) => Tick();
            rig.Commanded += hz =>
            {
                if (own || tracker is not { } t) return;
                t.OtherSet(Now, hz);
                if (!t.Active) StopTracking(t.End);
            };
            VisibleChanged += (_, _) =>
            {
                tick.Enabled = Visible || tracker != null;
                if (!Visible) { transmit.Abort(); transmit.Listen(false); return; }
                TakeLocator();
                Tick();
            };
            Disposed += (_, _) => { tick.Dispose(); transmit.Dispose(); Attach(null); };
            HandleCreated += (_, _) => Attach(FindForm());
            MarkView();
        }

        private static Label Muted(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, Px(11), Px(6), 0), Tag = "muted" };

        // ------------------------------------------------------------ Einstellungen

        private void LoadSettings()
        {
            foreach (string line in SafeFile.ReadLinesOrEmpty(AppPaths.DataFile(SettingsName)))
            {
                var p = line.Split('=');
                if (p.Length != 2) continue;
                if (p[0] == "ansicht" && int.TryParse(p[1], out int v) && v >= 0 && v < views.Length) view = v;
                if (p[0] == "hoehe" && int.TryParse(p[1], out int h) && Elevations.Contains(h)) minElevation = h;
                if (p[0] == "abgleich")
                    foreach (string one in p[1].Split(','))
                        if (one.LastIndexOf(':') is > 0 and var at && int.TryParse(one[(at + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int off) && Math.Abs(off) <= SatLink.MaxTrim) trims[one[..at]] = off;
                if (p[0] == "karte") detail.Map.SkyLarge = p[1] == "himmel";
                if (p[0] == "merkliste") foreach (string s in p[1].Split(',')) if (int.TryParse(s, out int n) && SatelliteList.ByNorad.ContainsKey(n)) favorites.Add(n);
            }
        }

        private void SaveSettings()
        {
            if (demoLocator != null) return;
            try { SafeFile.WriteAllLines(AppPaths.DataFile(SettingsName), new[] { "ansicht=" + view, "hoehe=" + minElevation, "merkliste=" + string.Join(",", favorites.OrderBy(n => n)), "karte=" + (detail.Map.SkyLarge ? "himmel" : "erde"), "abgleich=" + string.Join(",", trims.Select(t => t.Key + ":" + t.Value.ToString(CultureInfo.InvariantCulture))) }); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        private void ToggleFavorite(Satellite s)
        {
            if (!favorites.Remove(s.Norad)) favorites.Add(s.Norad);
            SaveSettings();
            if (view == 3) FillList(); else list.Invalidate();
        }

        // ------------------------------------------------------------ Daten und Überflüge

        private void TakeLocator()
        {
            string loc = MyLocator;
            if (loc != locator.Text && !locator.Focused) { filling = true; locator.Text = loc; filling = false; }
            if (loc != observerLocator)
            {
                observerLocator = loc;
                observer = ShortwaveInfo.LocatorToLatLon(loc, out double la, out double lo) ? new Observer(la, lo) : null;
                StopTracking(TrackEnd.User);
                Compute();
            }
            ShowState();
        }

        private async Task Refresh(bool manual)
        {
            if (!autoUpdate) return;
            refresh.Enabled = false;
            try
            {
                bool news = await feed.RefreshAsync(DateTime.UtcNow, manual);
                if (IsDisposed) return;
                if (news) TakeOrbits();
                if (manual && feed.Failed) Info?.Invoke(L.T("Die Bahndaten ließen sich nicht laden. Bitte später noch einmal versuchen."), true);
            }
            finally { if (!IsDisposed) refresh.Enabled = true; }
        }

        private void TakeOrbits()
        {
            orbits.Clear();
            foreach (var e in feed.Orbits.Values) orbits[e.Norad] = new Sgp4(e);
            Compute();
            ShowState();
            list.Invalidate();
        }

        /// <summary>Überflüge im Hintergrund rechnen, die Liste danach austauschen.</summary>
        private async void Compute()
        {
            if (computing) { again = true; return; }
            computing = true;
            try
            {
                do
                {
                    again = false;
                    var place = observer;
                    var now = Now;
                    int min = minElevation;
                    var known = orbits.ToArray();
                    List<Row> Find() => place == null ? new() : known.SelectMany(o => PassFinder.Find(o.Value, place, now, now + Ahead, min).Select(p => new Row(SatelliteList.ByNorad[o.Key], p))).OrderBy(r => r.Pass.Rise).ToList();
                    passes = fixedTime != null ? Find() : await Task.Run(Find);
                    computedAt = now;
                }
                while (again && !IsDisposed);
            }
            finally { computing = false; }
            if (!IsDisposed) FillList();
        }

        private bool InView(Satellite s) => view switch { 1 => s.Fm, 2 => s.Ssb, 3 => favorites.Contains(s.Norad), _ => true };

        private void MarkView() { for (int i = 0; i < views.Length; i++) { views[i].Checked = i == view; views[i].Invalidate(); } }

        private void FillList()
        {
            MarkView();
            var old = Selected;
            var now = Now;
            var rows = passes.Where(r => r.Pass.Set > now && InView(r.Satellite)).ToList();
            filling = true;
            int topIndex = list.TopIndex;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var r in rows) list.Items.Add(r);
            int keep = old == null ? -1 : rows.FindIndex(r => r.Satellite == old.Satellite && Math.Abs((r.Pass.Top - old.Pass.Top).TotalMinutes) < 5);
            if (rows.Count > 0) { list.SelectedIndex = Math.Max(0, keep); if (keep >= 0) list.TopIndex = Math.Min(topIndex, rows.Count - 1); }
            list.EndUpdate();
            filling = false;
            ShowState();
            ShowSelected();
        }

        private void ShowState()
        {
            bool place = observer != null, data = orbits.Count > 0;
            noLocator.Present = !place;
            noOrbits.Message = feed.Failed ? L.T("Die Bahndaten von AMSAT ließen sich nicht laden. Der nächste Versuch folgt von selbst in 15 Minuten.") : L.T("Die Bahndaten von AMSAT werden geladen …");
            noOrbits.Offer = feed.Failed;
            noOrbits.Present = place && !data;
            noPasses.Message = view == 3 && favorites.Count == 0 ? L.T("Noch kein Satellit auf der Merkliste. Ein Klick auf den Stern vor dem Namen setzt ihn darauf.")
                : computing || computedAt == DateTime.MinValue ? L.T("Überflüge werden berechnet …") : L.T("In den nächsten 24 Stunden kein Überflug mit dieser Auswahl.");
            noPasses.Present = place && data && list.Items.Count == 0;
            foreach (var h in new[] { noLocator, noOrbits, noPasses }) if (h.Present) h.BringToFront();
            hint.Visible = detail.Visible = place && data;

            if (!data) { viewRow.Show(""); return; }
            var newest = feed.Orbits.Values.Max(e => e.Epoch);
            bool stale = fixedTime == null && Now - newest > Old;
            viewRow.Show(stale ? L.F("Bahndaten veraltet ({0}), Zeiten ungenau", newest.ToLocalTime().ToString("dd.MM.yyyy")) : L.F("Bahndaten: AMSAT, {0}", feed.OrbitTime.ToLocalTime().ToString("dd.MM. HH:mm")), "", stale);
        }

        // ------------------------------------------------------------ Auswahl

        private Row? Selected => list.SelectedItem as Row;
        private Row? RowAt(Point p) { int i = list.IndexFromPoint(p); return i >= 0 && list.GetItemRectangle(i).Contains(p) ? (Row)list.Items[i] : null; }

        /// <summary>Gewählte Aussendung; ohne Wahl die, die das Gerät empfängt und die zuletzt am öftesten gehört wurde.</summary>
        private SatChannel Channel(Satellite s) => chosen.TryGetValue(s.Norad, out var c) ? c
            : s.Channels.OrderByDescending(x => x.Receivable).ThenByDescending(x => feed.Reports.TryGetValue(x.Report, out var h) ? h.Yes : 0).First();

        private double Place(SatChannel c) => places.TryGetValue(c, out double hz) ? hz : c.Middle;

        private bool TracksSelected => tracker != null && Selected is { } r && Tracks(r);
        private bool Tracks(Row r) => tracker != null && tracker.Satellite == r.Satellite && r.Pass.Rise < tracker.Pass.Set && tracker.Pass.Rise < r.Pass.Set;

        private void ShowSelected()
        {
            if (Selected is not { } r || observer == null || !orbits.TryGetValue(r.Satellite.Norad, out var orbit)) { detail.Select(null, null, null); return; }
            const int n = 60;
            var track = new List<(double, double)>();
            for (int i = 0; i <= n; i++)
                if (orbit.At(r.Pass.Rise + r.Pass.Duration * i / n, observer) is { } l) track.Add((l.Azimuth, l.Elevation));
            detail.Select(r.Satellite, r.Pass, Channel(r.Satellite));
            GeoPoint[] Ground(DateTime from, DateTime to)
            {
                var all = new List<GeoPoint>();
                for (var at = from; at <= to; at = at.AddSeconds(20)) if (orbit.Below(at) is { } p) all.Add(p);
                return all.ToArray();
            }
            ShortwaveInfo.LocatorToLatLon(observerLocator, out double lat, out double lon);
            detail.Map.Select(new GeoPoint(lat, lon), track.ToArray(), Ground(r.Pass.Rise, r.Pass.Set), Ground(r.Pass.Rise.AddMinutes(-50), r.Pass.Set.AddMinutes(30)));
            ShowNow();
        }

        private void ShowNow()
        {
            shownTx = TxNow;
            if (Selected is not { } r || observer == null || !orbits.TryGetValue(r.Satellite.Norad, out var orbit)) return;
            var now = Now;
            var c = Channel(r.Satellite);
            var look = orbit.At(now, observer);
            var at = now < r.Pass.Rise ? orbit.At(r.Pass.Rise, observer) : look;
            bool tracks = TracksSelected;
            detail.Map.Show(now, look, orbit.Below(now), r.Pass.Running(now));
            detail.Show(now, look, tracks ? tracker!.AtSatellite : Place(c), at?.RateKmS ?? 0, tracks, c.Receivable ? null : L.F("{0} empfängt hier nicht", RigProfiles.Current.Name), tracks && at is { } a ? TxView(c, a) : null);
        }

        /// <summary>Anzeige zum Senden; null = dieses Gerät oder dieser Satellit kann es nicht.</summary>
        private SatTxView? TxView(SatChannel c, Look at)
        {
            if (c.Up is not { } up || !RigProfiles.Current.CanTransmit || tracker is not { } t) return null;
            int off = demoTx?.Trim ?? trim;
            double want = SatLink.AtSatellite(c, t.AtSatellite, off);
            long hz = SatLink.Transmit(want, at.RateKmS);
            string why = SatLink.Refuse(c, t.AtSatellite, off, at.Elevation, at.RateKmS) ?? "";
            if (demoTx != null) return demoTx with { Hz = hz, Shift = hz - want, Why = why };
            var state = rig.SatTx;
            if (!rig.Transmitting && Now < t.Pass.Rise) why = L.T("Der Satellit steht unter dem Horizont.");
            return new SatTxView(state == SatTxState.Ready, state == SatTxState.Ready && (transmit.Sending || rig.LastStatus is { Transmitting: true }), state == SatTxState.Busy, hz, hz - want, off, transmit.Since, why, !RigProfiles.Current.HasSplitVfo, transmit.PcMicrophone);
        }
        private SatTxView? demoTx;

        // ------------------------------------------------------------ Senden

        /// <summary>„Senden vorbereiten“ bzw. „Senden aus“: Sendeweg mit Split einrichten oder zurückstellen. Gesendet wird dadurch nicht.</summary>
        private void ToggleSending()
        {
            if (tracker is not { } t || t.Channel.Up is not { } up || observer is not { } place || !orbits.TryGetValue(t.Satellite.Norad, out var orbit)) return;
            if (rig.SatTx != SatTxState.Off) { EndSending(); ShowNow(); return; }
            if (!TxGuard.TxEnabled && (!OwnStation.Edit() || !TxGuard.TxEnabled)) { Info?.Invoke(ReceiverBar.LockedText, true); return; }
            var c = t.Channel;
            // Läuft auf dem Thread der Verbindung: nur rechnen
            (long, string?) Link()
            {
                var now = Now;
                var look = orbit.At(now < t.Pass.Rise ? t.Pass.Rise : now, place);
                string? refuse = !t.Active || now < t.Pass.Rise ? L.T("Der Satellit steht unter dem Horizont.") : SatLink.Refuse(c, t.AtSatellite, trim, look?.Elevation, look?.RateKmS);
                return (SatLink.Transmit(c, t.AtSatellite, trim, look?.RateKmS ?? 0), refuse);
            }
            if (!rig.SetSatTx(new SatTxLink(t.Satellite.Name, up.Mode, up.Tone, Link))) Info?.Invoke(L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken."), true);
            ShowNow();
        }

        private void EndSending() { transmit.Abort(); transmit.Listen(false); rig.SetSatTx(null); }

        private async void Send(int armTone)
        {
            if (transmit.Active || rig.SatTx != SatTxState.Ready) return;
            var sending = transmit.Begin(armTone);
            ShowNow();
            var r = await sending;
            if (IsDisposed) return;
            string? text = r.MayStillTransmit ? L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!") : r.Error ?? (r.TimedOut ? L.T("Senden durch die Zeitbegrenzung beendet.") : null);
            if (text != null) Info?.Invoke(text, true);
            ShowNow();
        }

        /// <summary>Senden mit PTT sofort beenden (Esc). true = es gab etwas zu beenden.</summary>
        public bool StopTransmission() => transmit.Abort();

        private void Attach(Form? next)
        {
            if (form == next) return;
            if (form != null) form.Deactivate -= LeaveWindow;
            form = next;
            if (form != null) form.Deactivate += LeaveWindow;
        }
        private void LeaveWindow(object? sender, EventArgs e) { transmit.Abort(); detail.Ptt.Release(); }

        // ------------------------------------------------------------ Einstellen und Doppler

        private void StartTracking()
        {
            if (Selected is not { } r || observer is not { } place || !orbits.TryGetValue(r.Satellite.Norad, out var orbit)) return;
            var c = Channel(r.Satellite);
            StopTracking(TrackEnd.User);
            var t = new DopplerTracker(r.Satellite, c, r.Pass, Place(c), utc => orbit.At(utc, place)?.RateKmS);
            if (!rig.Tune(t.Start(Now), c.Mode, r.Satellite.Name)) return; // Grund steht schon in der Meldung
            tracker = t; // erst jetzt: Commanded kam schon
            trim = trims.TryGetValue(c.Report, out int off) ? off : 0;
            tick.Enabled = true;
            Info?.Invoke(L.F("{0}: Empfang eingestellt, die Frequenz folgt dem Doppler bis {1}.", r.Satellite.Name, r.Pass.Set.ToLocalTime().ToString("HH:mm")), false);
            ShowNow();
            list.Invalidate();
        }

        private void StopTracking(TrackEnd why)
        {
            if (tracker is not { } t) return;
            t.Stop(why);
            EndSending();
            tracker = null;
            tick.Enabled = Visible;
            places[t.Channel] = Math.Clamp(t.AtSatellite, t.Channel.Low, t.Channel.High);
            string? text = t.End switch
            {
                TrackEnd.PassOver => L.F("{0} ist untergegangen, die Dopplerkorrektur ist beendet.", t.Satellite.Name),
                TrackEnd.Retuned => L.F("{0}: Das Gerät steht auf einer anderen Frequenz, die Dopplerkorrektur ist beendet.", t.Satellite.Name),
                TrackEnd.Memory => L.F("{0}: Das Gerät steht auf einem Speicherkanal, die Dopplerkorrektur ist beendet.", t.Satellite.Name),
                TrackEnd.Lost => L.F("{0}: keine Verbindung zum Gerät, die Dopplerkorrektur ist beendet.", t.Satellite.Name),
                TrackEnd.Refused => L.F("{0}: Das Gerät nimmt die Frequenz nicht an, die Dopplerkorrektur ist beendet.", t.Satellite.Name),
                _ => L.F("{0}: Dopplerkorrektur angehalten.", t.Satellite.Name)
            };
            Info?.Invoke(text, t.End is TrackEnd.Memory or TrackEnd.Lost or TrackEnd.Refused or TrackEnd.Retuned);
            ShowNow();
            list.Invalidate();
        }

        private void Track(DateTime now)
        {
            if (tracker is not { } t) return;
            var st = rig.LastStatus;
            long hz = t.Step(now, new RadioNow(rig.Connected && st is { Valid: true }, rig.Transmitting || st is { Transmitting: true }, st?.State == '0', st?.FrequencyHz ?? 0));
            if (!t.Active) StopTracking(t.End);
            else if (hz > 0)
            {
                own = true;
                try { rig.SetFrequencyQuick(hz); }
                finally { own = false; }
            }
        }

        private async void Tick()
        {
            var now = Now;
            Track(now);
            if (Visible && shownTx != TxNow) ShowNow(); // auch wenn am Gerät getastet wurde
            if (Visible && rig.SatTx == SatTxState.Ready) { transmit.Listen(true); detail.Ptt.Set(transmit.Sending ? PttKey.State.Sending : transmit.Active ? PttKey.State.Waiting : PttKey.State.Ready, (int)transmit.Since.TotalSeconds); }
            var second = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            if (!Visible || second == lastSecond) return;
            lastSecond = second;
            if (MyLocator != observerLocator) TakeLocator();
            if (list.Items.Count > 0 && ((Row)list.Items[0]).Pass.Set <= now || list.Items.Cast<Row>().Any(r => r.Pass.Set <= now)) FillList();
            else if (now - computedAt > Again && !computing && orbits.Count > 0) Compute();
            ShowNow();
            InvalidateTimes(now);
            if (now < nextFeed || !autoUpdate || observer == null) return;
            nextFeed = now.AddMinutes(1);
            await Refresh(false);
        }

        /// <summary>Jede Sekunde nur die Zeilen neu, deren Anzeige läuft.</summary>
        private void InvalidateTimes(DateTime now)
        {
            for (int i = list.TopIndex; i >= 0 && i < list.Items.Count; i++)
            {
                var r = list.GetItemRectangle(i);
                if (r.Top > list.ClientSize.Height) break;
                var pass = ((Row)list.Items[i]).Pass;
                if (pass.Rise - now < TimeSpan.FromHours(1) || now.Second == 0) list.Invalidate(r);
            }
        }

        // ------------------------------------------------------------ Darstellung

        private static readonly Font NameFont = new("Bahnschrift", 10.5f, FontStyle.Bold), HeadFont = new("Segoe UI Semibold", 9f), StarFont = new("Segoe UI Symbol", 11f);
        private const TextFormatFlags Cell = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        private void PaintHeader(object? sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(Theme.Mix(t.Surface, t.Surface2, 0.6f));
            var x = Columns(list.ClientSize.Width);
            string[] titles = { "", L.T("Satellit"), L.T("Betriebsart"), L.T("Beginn"), L.T("Ende"), L.T("Höhe"), L.T("Verlauf"), L.T("Empfang MHz"), L.T("Sendeweg"), L.T("Gehört") };
            for (int i = 1; i < titles.Length; i++)
            {
                int width = (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i] - Px(6);
                if (width > Px(24)) TextRenderer.DrawText(e.Graphics, titles[i], HeadFont, new Rectangle(x[i], 0, width, Px(26)), t.Muted, Cell);
            }
        }

        private void DrawRow(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var t = Theme.Current;
            var g = e.Graphics;
            var row = (Row)list.Items[e.Index];
            var (s, p) = row;
            var now = Now;
            bool runs = p.Running(now), sel = (e.State & DrawItemState.Selected) != 0;
            var c = Channel(s);
            var r = e.Bounds;
            using (var b = new SolidBrush(sel ? t.Selection : runs ? Theme.Mix(t.Surface, t.Success, 0.16f) : e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f))) g.FillRectangle(b, r);
            var x = Columns(r.Width);
            var text = c.Receivable ? t.Text : t.Muted;
            void Put(int i, string what, Color color, Font? font = null)
            {
                int width = (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - Px(6);
                if (width > Px(20)) TextRenderer.DrawText(g, what, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, width, r.Height), color, Cell);
            }
            bool star = favorites.Contains(s.Norad);
            Put(0, star ? "★" : "☆", star ? t.Warn : Theme.Mix(t.Surface, t.Muted, 0.6f), StarFont);
            Put(1, s.Name, c.Receivable ? t.Accent : t.Muted, NameFont);
            Put(2, c.Linear ? "SSB/CW" : "FM", t.Muted);
            var wait = p.Rise - now;
            Put(3, Tracks(row) && !runs ? L.T("eingestellt") : runs ? L.T("läuft") : wait.TotalHours < 1 ? L.F("in {0}", PassDetail.Span(wait)) : p.Rise.ToLocalTime().ToString("HH:mm"), runs || Tracks(row) ? t.Success : wait.TotalHours < 1 ? t.Accent : text);
            Put(4, p.Set.ToLocalTime().ToString("HH:mm"), text);
            Put(5, PassDetail.Degrees(p.Elevation), text);
            if (x[6] - x[5] > Px(90))
            {
                // Balken: je höher der Überflug, desto stärker und länger das Signal
                var track = new Rectangle(r.X + x[5] + Px(34), r.Y + r.Height / 2 - Px(2), x[6] - x[5] - Px(52), Px(5));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Areas.Fill(g, track, Px(2), Theme.Mix(t.Surface, t.Muted, 0.25f));
                int w = Math.Max(Px(5), (int)(track.Width * Math.Min(1, p.Elevation / 90)));
                Areas.Fill(g, new Rectangle(track.X, track.Y, w, track.Height), Px(2), p.Elevation >= 40 ? t.Success : p.Elevation >= 20 ? t.Accent : t.Muted);
                g.SmoothingMode = SmoothingMode.None;
            }
            Put(6, L.F("{0} über {1} nach {2}", L.T(PassDetail.Compass(p.RiseAzimuth)), L.T(PassDetail.Compass(p.TopAzimuth)), L.T(PassDetail.Compass(p.SetAzimuth))), text);
            Put(7, (c.Middle / 1e6).ToString("0.000", CultureInfo.CurrentCulture), text);
            Put(8, PassDetail.UplinkText(c), t.Muted);
            var (heard, color) = HeardText(c);
            Put(9, heard, color);
        }

        private (string, Color) HeardText(SatChannel c)
        {
            var t = Theme.Current;
            if (!feed.Reports.TryGetValue(c.Report, out var h)) return ("–", t.Muted);
            if (h.Asked == 0) return (L.T("nur Telemetrie"), t.Muted);
            return (L.F("{0} von {1}", h.Yes, h.Asked), h.Yes * 2 >= h.Asked ? t.Success : h.Yes > 0 ? t.Warn : t.Danger);
        }

        private void ShowTip(Point p)
        {
            int i = list.IndexFromPoint(p);
            bool star = i >= 0 && p.X < Columns(list.ClientSize.Width)[1];
            list.Cursor = star ? Cursors.Hand : Cursors.Default;
            if (i == tipRow) return;
            tipRow = i;
            string text = "";
            if (i >= 0 && i < list.Items.Count)
            {
                var (s, pass) = (Row)list.Items[i];
                var c = Channel(s);
                text = s.Name + "  ·  " + pass.Rise.ToLocalTime().ToString("ddd HH:mm") + "–" + pass.Set.ToLocalTime().ToString("HH:mm") + "  ·  " + L.T(c.Name) + (s.Note.Length > 0 ? "\n" + L.T(s.Note) : "")
                    + (feed.Reports.TryGetValue(c.Report, out var h) ? "\n" + L.F("Meldungen in 24 Stunden: {0} gehört, {1} nicht gehört, {2} nur Telemetrie", h.Yes, h.No, h.Telemetry) : "");
            }
            tip.SetToolTip(list, text);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg; ForeColor = t.Text;
            foreach (Control inner in card.Controls) inner.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            locator.BackColor = t.Surface; locator.ForeColor = t.Text;
            elevation.BackColor = t.Surface2; elevation.ForeColor = t.Text;
            foreach (Control c in elevation.Parent!.Controls) if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (var h in new[] { noLocator, noOrbits, noPasses }) h.ApplyTheme(t);
            viewRow.ApplyTheme();
            detail.ApplyTheme();
            Theme.ApplyScrollbars(list, t.IsDark);
            header.Invalidate(); list.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: feste Bahndaten und Uhrzeit, nichts aus dem Internet. Mit FT991A_SNAPSHOT_SATELLIT=LAUF steht die Uhr mitten im Überflug, mit LEER fehlt der Locator.</summary>
        public void Demo()
        {
            autoUpdate = false;
            detail.Map.SkyLarge = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_KARTE") == "HIMMEL";
            demoLocator = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_SATELLIT") == "LEER" ? "" : "JO50";
            (view, minElevation) = (0, 10);
            favorites.Clear(); favorites.UnionWith(new[] { 44909, 27607 });
            string shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_SATELLIT") ?? "";
            // LAUF: Korrektur läuft · VORHER, BEREIT, SENDET: dazu das Senden über RS-44, SO50: über SO-50
            bool fm = shot == "SO50", running = fm || shot is "LAUF" or "VORHER" or "BEREIT" or "SENDET";
            fixedTime = fm ? new DateTime(2026, 12, 31, 19, 7, 30, DateTimeKind.Utc) : running ? new DateTime(2026, 12, 31, 17, 56, 0, DateTimeKind.Utc) : new DateTime(2026, 12, 31, 16, 40, 0, DateTimeKind.Utc);
            feed.Use(SatelliteSelfTest.Samples, SatelliteSelfTest.SampleReports, new DateTime(2026, 12, 31, 12, 9, 0, DateTimeKind.Utc));
            TakeLocator();
            TakeOrbits();
            if (!running) return;
            int i = list.Items.Cast<Row>().ToList().FindIndex(r => r.Satellite.Name == (fm ? "SO-50" : "RS-44"));
            if (i < 0) return;
            list.SelectedIndex = i;
            var (s, pass) = (Row)list.Items[i];
            var c = Channel(s);
            tracker = new DopplerTracker(s, c, pass, c.Linear ? c.Middle + 4200 : c.Middle, utc => orbits[s.Norad].At(utc, observer!)?.RateKmS);
            if (shot != "LAUF") demoTx = new SatTxView(shot != "VORHER", shot == "SENDET", false, 0, 0, c.Linear && shot != "VORHER" ? 130 : 0, TimeSpan.FromSeconds(9), "", false);
            ShowNow();
        }
    }
}
