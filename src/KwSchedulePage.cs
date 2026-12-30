using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Reiter „KW-Hörplan“: Kurzwellensendungen nach Sprache, Zahlensender (beides EiBi) oder Normalfrequenzsender mit Frequenzkontrolle, Klick stellt Frequenz und Betriebsart ein.</summary>
    public sealed class KwSchedulePage : Panel
    {
        private readonly RigControl rig;
        private List<Broadcast> all = new List<Broadcast>(), numbers = new List<Broadcast>();
        /// <summary>Umschalter über der Liste.</summary>
        private enum View { Broadcast, Numbers, Standard }
        private readonly ModernButton viewBroadcast = new ModernButton(L.T("Rundfunk"), ButtonKind.Tab) { Height = 32, Checked = true, Margin = Padding.Empty };
        private readonly ModernButton viewNumbers = new ModernButton(L.T("Zahlensender"), ButtonKind.Tab) { Height = 32, Margin = Padding.Empty };
        private readonly ModernButton viewStandard = new ModernButton(L.T("Normalfrequenz"), ButtonKind.Tab) { Height = 32, Margin = Padding.Empty };
        private readonly List<Control> broadcastFilters = new List<Control>();
        private View view;
        private bool showNumbers { get { return view == View.Numbers; } }
        private bool showStandard { get { return view == View.Standard; } }
        /// <summary>Frequenzkontrolle unter der Liste, nur in der Ansicht „Normalfrequenz“.</summary>
        private readonly FrequencyCheckPanel check;
        private string source = "";
        private bool downloading, autoChecked;

        /// <summary>Beim ersten Öffnen veralteten Plan selbst nachladen (aus im Demo-/Bildschirmfoto-Modus).</summary>
        public bool AutoUpdate = true;

        private readonly ModernCombo bandFilter = new ModernCombo { Width = 118 };
        private readonly ModernCombo langFilter = new ModernCombo { Width = 150, MaxDropDownItems = 24 };
        /// <summary>Land des Senderstandorts (aus der EiBi-Standortliste, sonst Land der Station).</summary>
        private readonly ModernCombo countryFilter = new ModernCombo { Width = 170, MaxDropDownItems = 24 };
        private readonly List<string> countryCodes = new List<string>();
        private readonly Dictionary<Broadcast, string> txCountry = new Dictionary<Broadcast, string>();
        private readonly Dictionary<Broadcast, string> siteNames = new Dictionary<Broadcast, string>();
        private bool fillingCountries;
        private readonly TextBox search = new TextBox { Width = 130, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f) };
        private readonly CheckBox onlyNow = new CheckBox { Text = L.T("auf Sendung"), Checked = true, AutoSize = true, Margin = new Padding(8, 8, 0, 0), FlatStyle = FlatStyle.Flat };
        private readonly ModernButton refresh = new ModernButton(L.T("Aktualisieren"));
        private readonly Label state = new Label { AutoSize = true, Margin = new Padding(12, 9, 0, 0) };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 26 };
        private readonly Label hint = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly CardPanel card = new CardPanel();
        /// <summary>Angaben zur gewählten Sendung: Standort, Leistung, Entfernung/Richtung, Sprachen, Ziel, Gültigkeit.</summary>
        private readonly Panel detail = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12, 6, 12, 4) };
        private readonly Label detailTitle = new Label { Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI Semibold", 9.5f), AutoEllipsis = true };
        private readonly Label detailText = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        private readonly FlowLayoutPanel locatorBox = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 190, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        private readonly TextBox locator = new TextBox { Width = 76, BorderStyle = BorderStyle.FixedSingle, CharacterCasing = CharacterCasing.Upper, MaxLength = 6 };
        private readonly ToolTip rowTip = new ModernTip { InitialDelay = 600, AutoPopDelay = 15000 };
        private int tipIndex = -1;
        private readonly Timer minuteTimer = new Timer { Interval = 30000 };
        private readonly FlowLayoutPanel stateRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        private string tunedKey = "";
        private long shownFrequency = -1;

        private const int ColWebSdr = 12;

        /// <summary>Toneingang für die Frequenzkontrolle, siehe FrequencyCheckPanel.AudioInput.</summary>
        internal Func<Digital.AudioInputDevice> AudioInput { set { check.AudioInput = value; } }

        public KwSchedulePage(RigControl rigControl)
        {
            rig = rigControl;
            check = new FrequencyCheckPanel(rig) { Visible = false };
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = Padding.Empty; // Abstand zum Rand hält das Hauptfenster

            bandFilter.Items.Add(L.T("Alle Bänder"));
            bandFilter.Items.AddRange(ShortwaveSchedule.BandNames);
            bandFilter.SelectedIndex = 0;
            langFilter.Items.Add(L.T("Alle Sprachen"));
            foreach (var l in ShortwaveSchedule.LanguageChoices) langFilter.Items.Add(L.T(l[1]));
            int li = Array.FindIndex(ShortwaveSchedule.LanguageChoices, l => l[0] == ShortwaveSchedule.DefaultLanguage());
            langFilter.SelectedIndex = li + 1;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
            top.Controls.Add(MutedLabel(L.T("Sprache")));
            langFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(langFilter);
            top.Controls.Add(MutedLabel(L.T("Land")));
            countryFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(countryFilter);
            top.Controls.Add(MutedLabel("Band"));
            bandFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(bandFilter);
            broadcastFilters.AddRange(top.Controls.Cast<Control>()); // Sprache, Land und Band gelten nur für Rundfunk
            search.PlaceholderText = L.T("Sender, Land, kHz");
            top.Controls.Add(MutedLabel(L.T("Suchen")));
            search.Margin = new Padding(0, 6, 8, 0); top.Controls.Add(search);
            rowTip.SetToolTip(onlyNow, L.T("nur jetzt auf Sendung"));
            top.Controls.Add(onlyNow);
            // Schmales Fenster: Auswahlfelder kürzen, damit „auf Sendung“ nicht abgeschnitten wird
            var filterWidths = new Dictionary<Control, int> { { langFilter, langFilter.Width }, { countryFilter, countryFilter.Width }, { bandFilter, bandFilter.Width } };
            Action fitFilters = () =>
            {
                int missing = top.Controls.Cast<Control>().Where(c => c.Visible).Sum(c => c.Margin.Horizontal + (filterWidths.ContainsKey(c) ? filterWidths[c] : c.Width)) - top.ClientSize.Width;
                foreach (var f in filterWidths) f.Key.Width = f.Value - Math.Max(0, Math.Min(f.Value - 90, (missing + 2) / 3));
            };
            top.SizeChanged += (s, e) => fitFilters();
            refresh.Margin = new Padding(16, 0, 0, 0);
            state.Margin = new Padding(12, 8, 0, 0);
            stateRow.Controls.Add(viewBroadcast);
            stateRow.Controls.Add(viewNumbers);
            stateRow.Controls.Add(viewStandard);
            stateRow.Controls.Add(refresh);
            stateRow.Controls.Add(state); // eigene Zeile: oben wäre der Text abgeschnitten

            var inner = new Panel { Dock = DockStyle.Fill };
            locator.Text = ShortwaveInfo.MyLocator;
            locator.Margin = new Padding(0, 4, 0, 0);
            locatorBox.Controls.Add(locator);
            locatorBox.Controls.Add(new Label { Text = L.T("Mein Locator"), AutoSize = true, Margin = new Padding(0, 7, 6, 0), Tag = "muted" });
            detail.Controls.Add(detailText);
            detail.Controls.Add(detailTitle);
            detail.Controls.Add(locatorBox);
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            inner.Controls.Add(check);
            inner.Controls.Add(detail);
            inner.Controls.Add(hint);
            card.Controls.Add(inner);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            body.Controls.Add(card);
            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(stateRow); // ganz oben: erst die Ansicht wählen, dann filtern

            ShowHint();

            header.Paint += PaintHeader;
            list.SelectedIndexChanged += (s, e) => ShowDetail(list.SelectedItem as Broadcast);
            list.MouseMove += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                list.Cursor = i >= 0 && OnWebSdr(e.X) ? Cursors.Hand : Cursors.Default;
                if (i == tipIndex) return;
                tipIndex = i;
                if (i < 0) { rowTip.SetToolTip(list, ""); return; }
                string title;
                string text = DetailText((Broadcast)list.Items[i], out title);
                rowTip.SetToolTip(list, title + "\n" + text.Replace("   ·   ", "\n"));
            };
            list.MouseLeave += (s, e) => { tipIndex = -1; rowTip.SetToolTip(list, ""); };
            locator.TextChanged += (s, e) =>
            {
                double la, lo;
                bool okLoc = locator.Text.Length == 0 || ShortwaveInfo.LocatorToLatLon(locator.Text, out la, out lo);
                locator.ForeColor = okLoc ? Theme.Current.Text : Theme.Current.Danger;
                if (okLoc) { ShortwaveInfo.MyLocator = locator.Text; ShowDetail(list.SelectedItem as Broadcast); }
            };
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                if (i < 0) return;
                if (OnWebSdr(e.X)) Shell.Open(WebSdrUrl((Broadcast)list.Items[i])); else TuneTo((Broadcast)list.Items[i]);
            };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && list.SelectedItem is Broadcast b) TuneTo(b); };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            bandFilter.SelectedIndexChanged += (s, e) => ApplyFilter();
            langFilter.SelectedIndexChanged += (s, e) => { FillCountries(); ApplyFilter(); };
            countryFilter.SelectedIndexChanged += (s, e) => { if (!fillingCountries) ApplyFilter(); };
            search.TextChanged += (s, e) => ApplyFilter();
            onlyNow.CheckedChanged += (s, e) => ApplyFilter();
            viewBroadcast.Click += (s, e) => ShowView(View.Broadcast);
            viewNumbers.Click += (s, e) => ShowView(View.Numbers);
            viewStandard.Click += (s, e) => ShowView(View.Standard);
            refresh.Click += (s, e) => Download();
            minuteTimer.Tick += (s, e) => { if (onlyNow.Checked) ApplyFilter(true); else list.Invalidate(); };
            minuteTimer.Start();
            // Nur neu zeichnen, wenn sich die Gerätefrequenz geändert hat (Status kommt mehrmals pro Sekunde – sonst flimmert die Liste)
            rig.StatusChanged += st =>
            {
                long f = st != null && st.Valid ? st.FrequencyHz : 0;
                if (f == shownFrequency) return;
                shownFrequency = f;
                BeginInvokeSafe(() => list.Invalidate());
            };
            VisibleChanged += (s, e) =>
            {
                if (!Visible) check.Stop(); // nur messen, solange man es sieht
                else
                {
                    if (!locator.Focused && locator.Text != ShortwaveInfo.MyLocator) locator.Text = ShortwaveInfo.MyLocator; // im Reiter Baken oder in einem anderen Fenster geändert
                    if (!loaded) Reload();
                }
                if (!Visible || autoChecked) return;
                autoChecked = true;
                if (AutoUpdate && ShortwaveSchedule.CacheOutdated()) Download();
            };

            ShowDetail(null);
        }

        /// <summary>Der Plan wird erst beim ersten Öffnen des Reiters gelesen, damit das Programm schneller startet.</summary>
        private bool loaded;

        /// <summary>Gespeicherten bzw. mitgelieferten Plan anzeigen.</summary>
        private void Reload()
        {
            loaded = true;
            all = ShortwaveSchedule.Load(out source, out numbers);
            txCountry.Clear();
            siteNames.Clear();
            FillCountries();
            ApplyFilter();
        }

        internal TextBox Search { get { return search; } }

        private async void Download()
        {
            if (downloading) return;
            downloading = true;
            refresh.Enabled = false;
            ShowState(L.T("Sendeplan wird geladen …"), Theme.Current.Muted);
            try
            {
                int n = await ShortwaveSchedule.DownloadAsync();
                if (IsDisposed) return;
                downloading = false; // vor Reload, sonst bleibt „Sendeplan wird geladen …“ stehen
                Reload();
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                ShowState(L.T("Laden fehlgeschlagen") + ": " + ex.Message, Theme.Current.Danger);
                downloading = false; refresh.Enabled = true;
                return;
            }
            downloading = false; refresh.Enabled = true;
        }

        /// <summary>Land, von dem aus gesendet wird: Standortland laut EiBi, sonst Land der Station.</summary>
        private string TxCountry(Broadcast b)
        {
            string c;
            if (txCountry.TryGetValue(b, out c)) return c;
            var site = ShortwaveInfo.SiteOf(b);
            c = site != null ? site.Country : b.Itu;
            txCountry[b] = c;
            return c;
        }

        /// <summary>Länderauswahl passend zur Sprache füllen (mit Anzahl der Sendungen), Auswahl behalten.</summary>
        private void FillCountries()
        {
            var now = DateTime.UtcNow;
            string keep = countryFilter.SelectedIndex > 0 && countryFilter.SelectedIndex <= countryCodes.Count ? countryCodes[countryFilter.SelectedIndex - 1] : null;
            string lang = SelectedLanguage;
            var groups = all.Where(b => b.ActiveInSeason(now) && !b.Expired(now) && b.HasLanguage(lang))
                .GroupBy(TxCountry).Select(g => new { Code = g.Key, Name = ShortwaveInfo.CountryName(g.Key), Count = g.Count() })
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            fillingCountries = true;
            countryFilter.BeginUpdate();
            countryFilter.Items.Clear();
            countryCodes.Clear();
            countryFilter.Items.Add(L.T("Alle Länder"));
            foreach (var g in groups) { countryCodes.Add(g.Code); countryFilter.Items.Add(g.Name + "  (" + g.Count + ")"); }
            int i = keep != null ? countryCodes.IndexOf(keep) : -1;
            countryFilter.SelectedIndex = i >= 0 ? i + 1 : 0;
            countryFilter.EndUpdate();
            fillingCountries = false;
        }

        /// <summary>Zwischen Rundfunk, Zahlensendern und Normalfrequenzsendern umschalten.</summary>
        private void ShowView(View wanted)
        {
            if (view == wanted) return;
            view = wanted;
            viewBroadcast.Checked = view == View.Broadcast; viewNumbers.Checked = showNumbers; viewStandard.Checked = showStandard;
            viewBroadcast.Invalidate(); viewNumbers.Invalidate(); viewStandard.Invalidate();
            foreach (var c in broadcastFilters) c.Visible = view == View.Broadcast;
            refresh.Visible = !showStandard; // diese Liste kommt nicht aus dem Internet
            if (!showStandard) check.Stop();
            check.Visible = showStandard;
            search.PlaceholderText = view != View.Broadcast ? L.T("Sender, kHz") : L.T("Sender, Land, kHz");
            ShowHint();
            ApplyFilter();
            ShowDetail(list.SelectedItem as Broadcast);
            header.Invalidate();
        }

        private void ShowHint()
        {
            if (showStandard)
            {
                hint.Text = "  " + L.T("Klick auf einen Sender = 1 kHz darunter in USB einstellen und messen") + "   ·   " + L.T("Zeiten in UTC und Ortszeit") + "   ·   " + L.T("Daten: BIPM (www.bipm.org)");
                return;
            }
            hint.Text = "  " + RigProfiles.Brand(showNumbers ? L.T("Klick auf eine Sendung = Frequenz und Betriebsart am FT-991A einstellen") : L.T("Klick auf eine Sendung = Frequenz in AM am FT-991A einstellen"))
                + "   ·   " + L.T("Zeiten in UTC und Ortszeit") + "   ·   " + L.T("Daten: EiBi (www.eibispace.de)");
        }

        /// <summary>Zahlensender dieses Monats, in den letzten zwei Jahren gehört, passend zur Suche.</summary>
        private List<Broadcast> MatchingNumbers(DateTime now, string q)
        {
            return numbers.Where(b => b.ActiveInSeason(now) && b.DateMatches(now.Date) && b.HeardRecently(now)
                && (q.Length == 0 || StationText(b).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || b.Station.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || b.KhzStartsWith(q) || (q.Length >= 3 && SiteName(b).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
        }

        /// <summary>Normalfrequenzsender passend zur Suche.</summary>
        private static List<Broadcast> MatchingStandard(string q)
        {
            return StandardStations.All.Where(b => q.Length == 0 || b.Station.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || b.KhzStartsWith(q)
                || (q.Length >= 3 && (b.FixedSite.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || ShortwaveInfo.CountryName(b.Itu).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
        }

        /// <summary>Steht der Träger gerade so, dass man messen kann? „jetzt“, „noch 5 min“, „in 12 min“, leer = nicht auf Sendung.</summary>
        public static string SteadyText(Broadcast b, DateTime utc)
        {
            if (!b.OnAir(utc)) return "";
            int s = StandardStations.SteadySeconds(b, utc);
            return s == int.MaxValue ? L.T("jetzt") : s > 0 ? L.F("noch {0}", Duration((s + 59) / 60)) : L.F("in {0}", Duration(StandardStations.MinutesToSteady(b, utc)));
        }

        /// <summary>Nächste Zahlensendung nach jetzt: „Nächste: 21:10 UTC, E11 …, 5815 kHz (in 12 min)“.</summary>
        public static string NextText(IEnumerable<Broadcast> items, DateTime utc)
        {
            var next = items.Where(b => !b.OnAir(utc)).Select(b => new { Item = b, Minutes = b.MinutesUntilStart(utc) }).Where(x => x.Minutes != null)
                .OrderBy(x => x.Minutes).ThenBy(x => x.Item.Khz).FirstOrDefault();
            return next == null ? "" : L.F("Nächste: {0} UTC, {1}, {2} kHz ({3})", Broadcast.Hhmm(next.Item.StartMin), next.Item.Station.Split(' ')[0] == "The" ? next.Item.Station : next.Item.Station.Split(' ')[0],
                next.Item.Khz.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")), RemainText(next.Item, utc));
        }

        /// <summary>Sendername in der Liste: „E11 Polish Spy Numbers“ → „E11 (polnischer Zahlensender)“, sonst unverändert.</summary>
        public static string StationText(Broadcast b)
        {
            if (!b.IsNumbers) return b.Station;
            return b.Station.EndsWith(" Polish Spy Numbers", StringComparison.Ordinal) ? L.F("{0} (polnischer Zahlensender)", b.Station.Substring(0, b.Station.Length - 19))
                : b.Station.EndsWith(" Russian Spy Numbers", StringComparison.Ordinal) ? L.F("{0} (russischer Zahlensender)", b.Station.Substring(0, b.Station.Length - 20)) : b.Station;
        }

        /// <summary>Sprache einer Zahlensendung; Buzzer und Pip senden nur Töne.</summary>
        private static string NumbersLanguage(Broadcast b)
        {
            string code = b.Languages.Trim();
            return code == "-CW" ? "CW" : code.Length == 0 || code[0] == '-' ? L.T("Töne / Summer") : ShortwaveInfo.LanguageNames(code);
        }

        /// <param name="keepPosition">Aufruf durch den Zeitgeber: Liste nicht an den Anfang springen lassen.</param>
        private void ApplyFilter(bool keepPosition = false)
        {
            var now = DateTime.UtcNow;
            string band = bandFilter.SelectedIndex > 0 ? Convert.ToString(bandFilter.SelectedItem) : null;
            string lang = SelectedLanguage;
            string country = countryFilter.SelectedIndex > 0 && countryFilter.SelectedIndex <= countryCodes.Count ? countryCodes[countryFilter.SelectedIndex - 1] : null;
            string q = search.Text.Trim();
            var matching = showStandard ? MatchingStandard(q) : showNumbers ? MatchingNumbers(now, q) : all.Where(b => b.ActiveInSeason(now) && !b.Expired(now)
                                   && b.HasLanguage(lang)
                                   && (country == null || TxCountry(b) == country)
                                   && (band == null || b.Band == band)
                                   && (q.Length == 0 || b.Station.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || b.KhzStartsWith(q)
                                       || string.Equals(b.Itu, q, StringComparison.OrdinalIgnoreCase) || b.Target.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                                       || (q.Length >= 3 && ShortwaveInfo.CountryName(b.Itu).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                                       || (q.Length >= 3 && SiteName(b).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
            var wanted = onlyNow.Checked ? matching.Where(b => b.OnAir(now)).ToList() : matching;
            if (keepPosition && wanted.SequenceEqual(list.Items.Cast<Broadcast>())) { list.Invalidate(); return; }
            int top = keepPosition ? list.TopIndex : 0;
            var topItem = top > 0 && top < list.Items.Count ? (Broadcast)list.Items[top] : null;
            var selected = list.SelectedItem as Broadcast;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(wanted.Cast<object>().ToArray());
            if (selected != null) { int i = wanted.FindIndex(b => b.Key == selected.Key); if (i >= 0) list.SelectedIndex = i; }
            if (keepPosition && wanted.Count > 0)
            {
                int i = topItem != null ? wanted.IndexOf(topItem) : -1;
                list.TopIndex = i >= 0 ? i : Math.Min(top, wanted.Count - 1);
            }
            list.EndUpdate();
            if (!downloading)
            {
                int live = wanted.Count(b => b.OnAir(now));
                string text = wanted.Count == 0 && matching.Count > 0
                    ? L.F("Gerade nichts auf Sendung. Ohne Haken bei „auf Sendung“: {0} Sendungen", matching.Count)
                    : L.F("{0} Sendungen, {1} jetzt auf Sendung", wanted.Count, live);
                string next = showNumbers ? NextText(matching, now) : "";
                ShowState(text + (next.Length > 0 ? "   ·   " + next : "") + "   ·   " + (showStandard ? StandardStations.Source : source), Theme.Current.Muted);
            }
        }

        private void TuneTo(Broadcast b)
        {
            if (rig.Tune(b.DialHz, b.Mode, b.Station))
            {
                tunedKey = b.Key;
                list.Invalidate();
                if (b.IsStandard) check.Start(b);
            }
        }

        private void ShowState(string text, Color color)
        {
            state.Text = text;
            state.ForeColor = color;
        }

        // ------------------------------------------------------------ Angaben zur Sendung

        private void ShowDetail(Broadcast b)
        {
            if (b == null) { detailTitle.Text = L.T("Sendung anklicken – hier stehen Standort, Leistung und Entfernung."); detailText.Text = ""; return; }
            string title;
            detailText.Text = DetailText(b, out title);
            detailTitle.Text = title;
        }

        /// <summary>Zeile mit Standort, Leistung, Entfernung/Richtung, Sprachen, Ziel und Gültigkeit (Detailzeile und Tooltip).</summary>
        public static string DetailText(Broadcast b, out string title)
        {
            title = StationText(b) + "   ·   " + b.Khz.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) + " kHz   ·   " + (b.IsNumbers ? b.Mode + "   ·   " : b.IsStandard ? L.F("Anzeige {0} kHz USB", (b.DialHz / 1000.0).ToString("0.##", CultureInfo.GetCultureInfo("de-DE"))) + "   ·   " : "") + b.TimeText + " UTC   ·   " + DaysText(b.Days);
            var parts = new List<string>();
            var site = ShortwaveInfo.SiteOf(b);
            string country = site != null ? ShortwaveInfo.CountryName(site.Country) : ShortwaveInfo.CountryName(b.Itu);
            parts.Add(L.T("Standort") + ": " + (site != null ? site.Name + ", " + country : L.F("unbekannt ({0})", country)));
            parts.Add(L.T("Leistung") + ": " + (site != null && site.Power.Length > 0 ? site.Power : L.T("nicht angegeben")));
            double la, lo;
            if (site != null && site.HasPosition && ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo))
            {
                double km, deg;
                ShortwaveInfo.DistanceBearing(la, lo, site.Lat, site.Lon, out km, out deg);
                parts.Add(L.F("{0} km, Richtung {1}°", Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture), Math.Round(deg)));
                parts.Add(L.F("Empfang (geschätzt): {0}", Propagation.ScoreText(Propagation.Score(b.Khz / 1000.0, la, lo, site.Lat, site.Lon, DateTime.UtcNow, Propagation.Kilowatt(site.Power)))));
            }
            if (b.IsStandard)
            {
                if (b.Station == "RWM") parts.Add(L.T("Dauerträger zum Messen: Minute 0 bis 8 und 30 bis 38"));
                if (b.Station == "LOL") parts.Add(L.T("nicht an Feiertagen"));
                var others = StandardStations.SameFrequency(b, DateTime.UtcNow);
                if (others.Count > 0) parts.Add(L.F("auf derselben Frequenz: {0} (stört die Messung kaum, alle sind genau)", string.Join(", ", others)));
                return string.Join("   ·   ", parts);
            }
            parts.Add(L.T("Sprache") + ": " + (b.IsNumbers ? NumbersLanguage(b) : ShortwaveInfo.LanguageNames(b.Languages)));
            if (b.Heard.Length > 0) parts.Add(L.F("zuletzt gehört {0}", b.Heard));
            if (b.Target.Length > 0) parts.Add(L.T("Ziel") + ": " + ShortwaveInfo.TargetName(b.Target));
            if (b.StartDate.Length == 4 && b.StopDate.Length == 4)
                parts.Add(L.F("gültig {0} bis {1}", b.StartDate.Substring(0, 2) + "." + b.StartDate.Substring(2) + ".", b.StopDate.Substring(0, 2) + "." + b.StopDate.Substring(2) + "."));
            else if (b.StopDate.Length == 4) parts.Add(L.F("gültig bis {0}", b.StopDate.Substring(0, 2) + "." + b.StopDate.Substring(2) + "."));
            return string.Join("   ·   ", parts);
        }

        // ------------------------------------------------------------ Darstellung

        /// <summary>Geschätzte Empfangsqualität 0–4 (Ausbreitung), -1 ohne eigenen Locator oder Senderstandort.</summary>
        private static int QualityOf(Broadcast b, DateTime utc)
        {
            double lat, lon;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator ?? "", out lat, out lon)) return -1;
            var site = ShortwaveInfo.SiteOf(b);
            if (site == null || !site.HasPosition) return -1;
            return Propagation.Score(b.Khz / 1000.0, lat, lon, site.Lat, site.Lon, utc, Propagation.Kilowatt(site.Power));
        }

        /// <summary>WebSDR der Universität Twente (0–29 MHz), direkt auf Frequenz und Betriebsart der Sendung.</summary>
        public static string WebSdrUrl(Broadcast b)
        {
            return "http://websdr.ewi.utwente.nl:8901/?tune=" + (b.DialHz / 1000.0).ToString("0.##", CultureInfo.InvariantCulture) + b.Mode.ToLowerInvariant();
        }

        private bool OnWebSdr(int mouseX)
        {
            return mouseX >= Columns(list.ClientSize.Width)[ColWebSdr];
        }

        private int[] Columns(int width) { return Columns(width, view == View.Broadcast); }

        // Breiten: Status, UTC, Ortszeit, kHz, Band, Sender (bekommt den Rest), Standort, Restzeit, Tage, Land, Ziel, Empfang, WebSDR
        private static readonly int[] ColWidth = { 20, 102, 126, 78, 60, 0, 130, 100, 80, 130, 150, 66, 90 };
        /// <summary>Was im schmalen Fenster zuerst entfällt; alles davon steht auch in der Zeile unter der Liste. Bei Zahlensendern und Normalfrequenzen steht unter 10 etwas Eigenes, das bleibt.</summary>
        private static readonly ListColumns.Optional[] DropBroadcast = { new(6, 70), new(9), new(10), new(2), new(8) }, DropOther = { new(6, 70), new(9), new(2), new(8) };

        internal static int[] Columns(int width, bool broadcast)
        {
            return ListColumns.Fit(width, 10, ColWidth, 5, 220, broadcast ? DropBroadcast : DropOther);
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Header);
            string[] titles = { "", "UTC", L.T("Ortszeit"), "kHz", "Band", L.T("Sender"), L.T("Standort"), L.T("Restzeit"), L.T("Tage"), L.T("Land"), L.T("Ziel"), L.T("Empfang"), "WebSDR" };
            if (showNumbers) { titles[4] = L.T("Modus"); titles[10] = L.T("Sprache"); }
            if (showStandard) { titles[4] = L.T("Modus"); titles[10] = L.T("messbar"); }
            var x = Columns(list.ClientSize.Width);
            using (var f = new Font("Segoe UI Semibold", 8.5f))
                for (int i = 0; i < titles.Length; i++)
                    if (i + 1 >= x.Length || x[i + 1] > x[i])
                        TextRenderer.DrawText(e.Graphics, titles[i], f, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i], 26), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        // einmal für alle Zeilen statt je Zeile neu (gemessen 10 bis 15 % schneller)
        private static readonly Font FrequencyFont = new Font("Bahnschrift", 10f), StationFont = new Font("Segoe UI Semibold", 10f);

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var b = (Broadcast)list.Items[e.Index];
            var now = DateTime.UtcNow;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            bool onAir = b.OnAir(now);
            long rf = rig.CurrentFrequencyHz;
            bool onFreq = rf > 0 && Math.Abs(b.DialHz - rf) < 600;
            var bg = sel ? t.Selection : onFreq ? Theme.Mix(t.Surface, t.Accent, 0.18f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            if (b.Key == tunedKey) using (var br = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(br, e.Bounds.X, e.Bounds.Y + 3, 3, e.Bounds.Height - 6);

            var x = Columns(e.Bounds.Width);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
            {
                int w = (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - 8;
                if (w > 0) TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, w, r.Height), color, flags);
            };

            if (onAir)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(t.Success)) e.Graphics.FillEllipse(br, r.X + x[0], r.Y + r.Height / 2 - 4, 8, 8);
            }
            var timeColor = onAir ? t.Success : t.Text;
            cell(1, b.TimeText, timeColor, null);
            cell(2, LocalText(b, now), t.Muted, null);
            cell(3, b.Khz.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")), t.Text, FrequencyFont);
            cell(4, b.IsNumbers || b.IsStandard ? b.Mode : b.Band, t.Muted, null);
            cell(5, StationText(b) + (!b.IsNumbers && !b.IsStandard && b.Languages != SelectedLanguage ? "  (" + b.Languages.Replace(",", ", ") + ")" : ""), onAir ? t.Accent : t.Text, StationFont);
            cell(6, SiteName(b), t.Muted, null);
            int? left = b.MinutesLeft(now), until = left == null ? b.MinutesUntilStart(now) : null;
            cell(7, RemainText(b, now), left != null ? t.Success : until != null && until <= 60 ? t.Text : t.Muted, null);
            cell(8, DaysText(b.Days), t.Muted, null);
            cell(9, ShortwaveInfo.CountryName(b.Itu), t.Muted, null);
            cell(10, b.IsStandard ? SteadyText(b, now) : b.IsNumbers ? NumbersLanguage(b) : ShortwaveInfo.TargetName(b.Target), b.IsStandard && onAir && StandardStations.SteadySeconds(b, now) > 0 ? t.Success : t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[11], r.Y, 40, r.Height), QualityOf(b, now), t.Muted);
            cell(ColWebSdr, "Twente ↗", t.Accent, null);
        }

        /// <summary>Name des Senderstandorts (z. B. „Nauen“), leer wenn unbekannt. Zwischengespeichert, weil auch die Suche ihn braucht.</summary>
        private string SiteName(Broadcast b)
        {
            string name;
            if (siteNames.TryGetValue(b, out name)) return name;
            var site = ShortwaveInfo.SiteOf(b);
            name = site != null ? site.Name : "";
            siteNames[b] = name;
            return name;
        }

        /// <summary>Restzeit: „noch 2:15 h“ bei laufender Sendung, „in 40 min“ / „in 3 Tagen“ bis zum nächsten Beginn, leer rund um die Uhr.</summary>
        public static string RemainText(Broadcast b, DateTime utc)
        {
            int? left = b.MinutesLeft(utc);
            if (left != null) return L.F("noch {0}", Duration(left.Value));
            int? until = b.MinutesUntilStart(utc);
            if (until == null) return "";
            if (until < 1440) return L.F("in {0}", Duration(until.Value));
            int days = (until.Value + 720) / 1440;
            return days <= 1 ? L.T("in 1 Tag") : L.F("in {0} Tagen", days);
        }

        /// <summary>Dauer: „45 min“ bzw. „2:15 h“.</summary>
        private static string Duration(int min)
        {
            return min < 60 ? min + " min" : (min / 60) + ":" + (min % 60).ToString("00") + " h";
        }

        private static string LocalText(Broadcast b, DateTime utc)
        {
            Func<int, string> local = m =>
            {
                var lt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Date.AddMinutes(m % 1440), DateTimeKind.Utc), TimeZoneInfo.Local);
                return lt.ToString("HH:mm", CultureInfo.InvariantCulture);
            };
            if (b.StartMin == b.EndMin || (b.StartMin == 0 && b.EndMin >= 1440)) return L.T("rund um die Uhr");
            string end = b.EndMin >= 1440 ? local(0) : local(b.EndMin);
            return local(b.StartMin) + "–" + end;
        }

        /// <summary>EiBi-Tagesangaben lesbar: „1234567“ → „Mo–So“, „SaSu“ → „Sa, So“, leer = täglich.</summary>
        public static string DaysText(string d)
        {
            if (string.IsNullOrEmpty(d)) return L.T("täglich");
            d = d.Replace(",", ""); // „Mo,We“ = „MoWe“
            string[] names = { L.T("Mo"), L.T("Di"), L.T("Mi"), L.T("Do"), L.T("Fr"), L.T("Sa"), L.T("So") };
            string[] en = { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" };
            if (System.Text.RegularExpressions.Regex.IsMatch(d, "^[1-7]+$"))
                return string.Join(", ", d.Select(ch => names[ch - '1']));
            if (d == "irr") return L.T("unregelmäßig");
            var date = System.Text.RegularExpressions.Regex.Match(d, "^(\\d{1,2})(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)$");
            if (date.Success) return date.Groups[1].Value + "." + (Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, date.Groups[2].Value) + 1) + ".";
            string s = d;
            for (int i = 0; i < 7; i++) s = s.Replace(en[i], names[i] + " ");
            s = s.Trim().Replace(" -", "–").Replace("- ", "–").Replace(" ", ", ").Replace(".,", ".");
            return s;
        }

        private static Label MutedLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 9, 8, 0), Tag = "muted" };
        }

        private void BeginInvokeSafe(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        /// <summary>Gewählte Sprache als EiBi-Code, null = alle.</summary>
        private string SelectedLanguage { get { return langFilter.SelectedIndex > 0 ? ShortwaveSchedule.LanguageChoices[langFilter.SelectedIndex - 1][0] : null; } }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            stateRow.BackColor = Theme.Current.Bg;
            BackColor = t.Bg; ForeColor = t.Text;
            foreach (Control inner in card.Controls) inner.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            check.ApplyTheme();
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            detail.BackColor = locatorBox.BackColor = t.Surface2; detailTitle.ForeColor = t.Text; detailText.ForeColor = t.Muted;
            locator.BackColor = t.Surface; locator.ForeColor = t.Text;
            search.BackColor = t.Surface2; search.ForeColor = t.Text;
            bandFilter.BackColor = t.Surface2; bandFilter.ForeColor = t.Text;
            langFilter.BackColor = t.Surface2; langFilter.ForeColor = t.Text;
            countryFilter.BackColor = t.Surface2; countryFilter.ForeColor = t.Text;
            onlyNow.ForeColor = t.Text;
            if (state.ForeColor != t.Danger) state.ForeColor = t.Muted;
            foreach (Control c in Controls) ColorMuted(c, t);
            Theme.ApplyScrollbars(list, t.IsDark);
            header.Invalidate(); list.Invalidate();
        }

        private static void ColorMuted(Control c, Theme t)
        {
            if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (Control ch in c.Controls) ColorMuted(ch, t);
        }

        /// <summary>Für Bildschirmfotos: nichts aus dem Internet laden, eine Sendung als eingestellt markieren.</summary>
        public void Demo()
        {
            AutoUpdate = false;
            loaded = true;
            all = ShortwaveSchedule.Parse(ShortwaveSchedule.BuiltIn());
            numbers = ShortwaveSchedule.ParseNumbers(ShortwaveSchedule.BuiltIn());
            txCountry.Clear();
            siteNames.Clear();
            FillCountries();
            source = "EiBi B26";
            ApplyFilter();
            var first = list.Items.Cast<Broadcast>().FirstOrDefault(b => b.OnAir(DateTime.UtcNow)) ?? list.Items.Cast<Broadcast>().FirstOrDefault();
            if (first != null) tunedKey = first.Key;
            // Detailzeile zeigen: eine Sendung mit bekanntem Standort wählen
            var withSite = list.Items.Cast<Broadcast>().FirstOrDefault(b => b.OnAir(DateTime.UtcNow) && ShortwaveInfo.SiteOf(b) != null && ShortwaveInfo.SiteOf(b).HasPosition);
            if (withSite != null) list.SelectedItem = withSite;
            string shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_KW"); // ZAHLEN = auf Sendung, ZAHLENALLE = ganzer Monat, NORMAL = Normalfrequenz mit Messwert, NORMALLEER = ohne
            if (shot == "ZAHLEN" || shot == "ZAHLENALLE")
            {
                if (shot == "ZAHLENALLE") onlyNow.Checked = false;
                ShowView(View.Numbers);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }
            if (shot == "NORMAL" || shot == "NORMALLEER")
            {
                ShowView(View.Standard);
                var b = StandardStations.All.First(x => x.Station == "RWM" && x.Khz == 9996);
                list.SelectedItem = b;
                if (shot == "NORMAL") { tunedKey = b.Key; check.Demo(b); }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) minuteTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
