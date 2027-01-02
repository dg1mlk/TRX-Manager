using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    public sealed class MainForm : Form
    {
        // ================================================================ Steuerelemente
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = Px(84), Padding = new Padding(Px(20), Px(10), Px(20), 0) };
        private readonly Label lblTitle = new Label { Text = RigProfiles.Brand("FT-991A"), AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), Location = new Point(Px(18), Px(22)) };
        private readonly Label lblSubtitle = new Label { Text = "Manager", UseMnemonic = false, AutoSize = true, Padding = Padding.Empty, Margin = Padding.Empty };
        /// <summary>Herkunft unter „Manager“, Klick öffnet die Programmseite auf dg1mlk.de.</summary>
        private readonly Label lblBy = new Label { Text = "by dg1mlk.de", UseMnemonic = false, AutoSize = true, Cursor = Cursors.Hand, Padding = Padding.Empty, Margin = Padding.Empty };
        private readonly ModernButton btnTheme = new ModernButton("☾  Dunkel", ButtonKind.Ghost);
        /// <summary>Gerät ein-/ausschalten (PS-Befehl über den Live-Betrieb), nur sichtbar solange der Live-Betrieb den Port hält.</summary>
        private readonly PowerButton btnPower = new PowerButton();
        /// <summary>Zahnrad oben rechts neben der Verbindungsanzeige: Verbindungseinstellungen (Gerät, Port, WLAN).</summary>
        private readonly ModernButton btnGear = new ModernButton("⚙", ButtonKind.Ghost);
        /// <summary>Gespeichertes Gerät wählen (auch im laufenden Betrieb), oben rechts neben der Verbindungsanzeige.</summary>
        private readonly ModernButton btnStation = new ModernButton("", ButtonKind.Ghost);
        /// <summary>Rechts vom Gerätenamen, über dem ⚙: weiteres Gerät in einem neuen Fenster öffnen.</summary>
        private readonly WindowButton btnNewWindow = new WindowButton();
        /// <summary>Live-Betrieb starten/pausieren, oben rechts neben ⏻ (früher im Live-Reiter).</summary>
        private readonly ModernButton btnLive = new ModernButton("");
        private readonly ContextMenuStrip stationMenu = new ContextMenuStrip();
        /// <summary>Wechsel auf ein anderes Modell: Neustart läuft, Einstellungen sind schon geschrieben.</summary>
        private bool switchingRig;
        /// <summary>Erst nach LoadSettings das aktive Gerät aus der Oberfläche nachführen.</summary>
        private bool stationSync;
        private readonly ToolTip powerTip = new ModernTip();
        private string liveConnText;
        private readonly RadioDisplay display = new RadioDisplay { Anchor = AnchorStyles.Top | AnchorStyles.Right };
        private readonly SMeterControl meter = new SMeterControl();
        private readonly MeterBarsControl meterBars = new MeterBarsControl();
        private readonly LiveWaterfall waterfall = new LiveWaterfall();
        private readonly AudioScope scope = new AudioScope();
        private string themeName = "radio"; // einziges Design: FT-991A
        private int displayColor = 0;

        // Reiterzeile: links die Reiter, rechts Verbindung/Sprache/Info (die Dateiknöpfe stehen in den Reitern Speicherkanäle und Menü)
        private readonly ReceiverBar receiverBar = new ReceiverBar();
        private readonly Panel actionsRow = new Panel { Dock = DockStyle.Top, Height = TabStrip.BarHeight };
        // Datei- und Geräteknöpfe: nur in den Reitern Speicherkanäle und Menü-Einstellungen (wandert beim Reiterwechsel mit)
        private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(50), Padding = new Padding(0, Px(2), 0, Px(10)), WrapContents = false };
        private readonly TabStrip actionsRight = new TabStrip { Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(0, Px(4), Px(12), 0) };
        private readonly ModernButton btnConn = new ModernButton(L.T("⚙  Verbindung"), ButtonKind.Ghost);
        private readonly ModernButton btnHelp = new ModernButton(L.T("❔  Hilfe"), ButtonKind.Ghost);
        private int currentPage;
        private const int PageCount = 10;
        private TuningPanel tuning;
        /// <summary>Band-Scope des Geräts (nur Icom, CI-V 27 00); null bei FT-991A und Kenwood.</summary>
        private BandScopePanel bandScope;
        /// <summary>Ton am PC und PTT im Live-Reiter; nur Geräte mit WLAN-Ton (IC-705, IC-7110).</summary>
        private LiveAudioPanel liveAudio;
        private bool scopeConnected;
        private FilterPanel filter;
        private readonly ModernButton btnInfo = new ModernButton(L.T("ⓘ  Info"), ButtonKind.Ghost);
        private readonly ModernButton btnLang = new ModernButton("🌐  " + L.Code.ToUpperInvariant(), ButtonKind.Ghost);
        private readonly ModernButton btnUpdate = new ModernButton(L.T("⬆  Update"), ButtonKind.Primary) { Visible = false };
        private ReleaseInfo pendingUpdate;
        private readonly ModernButton btnOpen = new ModernButton(L.T("Öffnen …"));
        private readonly ModernButton btnSave = new ModernButton(L.T("Speichern"));
        private readonly ModernButton btnSaveAs = new ModernButton(L.T("Speichern unter …"));
        private readonly ModernButton btnRead = new ModernButton(L.T("⬇  Aus Gerät lesen"), ButtonKind.Primary);
        private readonly ModernButton btnWrite = new ModernButton(L.T("⬆  Ins Gerät schreiben"), ButtonKind.Warn);
        private readonly ModernButton btnCsv = new ModernButton(L.T("CSV-Export …"));
        private readonly ModernButton btnCancel = new ModernButton(L.T("✕  Abbrechen")) { Visible = false };

        private readonly FlowLayoutPanel connBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(46), Padding = new Padding(Px(20), Px(6), Px(20), Px(6)), WrapContents = false };
        private readonly ModernCombo cbRig = new ModernCombo { Width = Px(96) };
        private readonly TextBox txtCiv = new TextBox { Width = Px(38), Margin = new Padding(0, Px(9), Px(12), 0), BorderStyle = BorderStyle.FixedSingle, MaxLength = 3 };
        private readonly Label lblCiv = new Label { Text = "CI-V", AutoSize = true, Margin = new Padding(0, Px(11), Px(6), 0) };
        private readonly ModernCombo cbPort = new ModernCombo { Width = Px(250) };
        private readonly ModernCombo cbBaud = new ModernCombo { Width = Px(80) };
        private readonly ModernCombo cbStop = new ModernCombo { Width = Px(50) };
        private readonly ModernButton btnRefresh = new ModernButton("↻", ButtonKind.Ghost) { Width = Px(34) };
        /// <summary>WLAN-Zugang (IC-705/IC-7110) einrichten.</summary>
        private readonly ModernButton btnNet = new ModernButton(L.T("WLAN …"), ButtonKind.Ghost) { Width = Px(76) };
        private readonly CheckBox chkSim = new CheckBox { Text = "Simulation", AutoSize = true, Margin = new Padding(Px(4), Px(9), Px(14), 0), FlatStyle = FlatStyle.Flat };
        private readonly ModernButton btnTest = new ModernButton(L.T("Verbindung prüfen"));
        private readonly Label lblConn = new Label { AutoSize = true, Margin = new Padding(Px(10), Px(9), 0, 0), Text = L.T("○  nicht geprüft") };

        private readonly TabStrip tabBar = new TabStrip { Dock = DockStyle.Fill, Padding = new Padding(Px(16), Px(2), Px(20), 0) };
        private readonly ModernButton tabLive = new ModernButton(L.T("Live-Betrieb"), ButtonKind.Tab) { Checked = true };
        private readonly ModernButton tabDx = new ModernButton("DX-Cluster", ButtonKind.Tab);
        private readonly ModernButton tabDigital = new ModernButton("Digital", ButtonKind.Tab);
        private readonly ModernButton tabKw = new ModernButton(L.T("KW-Hörplan"), ButtonKind.Tab);
        private readonly ModernButton tabBeacon = new ModernButton(L.T("Baken"), ButtonKind.Tab);
        private readonly ModernButton tabSat = new ModernButton(L.T("Satelliten"), ButtonKind.Tab);
        private readonly ModernButton tabContest = new ModernButton(L.T("Conteste"), ButtonKind.Tab);
        private readonly ModernButton tabMem = new ModernButton(L.T("Speicherkanäle"), ButtonKind.Tab);
        private readonly ModernButton tabMenu = new ModernButton(L.T("Menü-Einstellungen"), ButtonKind.Tab);

        private readonly Panel content = new Panel { Dock = DockStyle.Fill, Padding = PagePadding };
        private PageWithLog body;
        private static readonly Padding PagePadding = new Padding(Areas.Side, Px(8), Areas.Side, Px(8));
        private readonly LivePage livePage = new LivePage();
        private LiveController live;
        /// <summary>Gemeinsame Gerätesteuerung für DX-Cluster und Digital (Befehle laufen über den LiveController).</summary>
        private readonly RigControl rig;
        private readonly ModernButton tabLog = new ModernButton(L.T("Logbuch"), ButtonKind.Tab);
        private readonly DxClusterPage dxPage;
        /// <summary>Digital-Reiter (Decoder aus dem Shortwave Decoder, Codex).</summary>
        private readonly Digital.DigitalPage digitalPage;
        private readonly KwSchedulePage kwPage;
        private readonly BeaconPage beaconPage;
        private readonly Satellites.SatellitePage satPage;
        private readonly Contests.ContestPage contestPage;
        private readonly Logbook.LogbookPage logbookPage;
        private readonly Panel memPage = new Panel { Dock = DockStyle.Fill, Visible = false };
        private readonly Panel menuPage = new Panel { Dock = DockStyle.Fill, Visible = false };
        private readonly DataGridView gridMem = NewGrid();
        private readonly DataGridView gridMenu = NewGrid();
        /// <summary>Alle Geräte außer dem FT-991A: Anzeige der gelesenen Menüs und Kanäle in denselben Reitern (null beim FT-991A).</summary>
        private readonly RigDataView rigView = RigProfiles.Current.Protocol == RigProtocol.YaesuCat ? null : new RigDataView(RigProfiles.Current, NewGrid(), NewGrid());
        private readonly TextBox txtMemSearch = NewSearchBox();
        /// <summary>Speicherkanäle zwischen Geräten übertragen (nur bei IC-705 und IC-7110 sichtbar).</summary>
        private readonly ModernButton btnTransfer = new ModernButton("") { Height = Px(30), Margin = new Padding(Px(20), 1, 0, 0) };
        private readonly CheckBox chkOnlyUsed = new CheckBox { Text = L.T("Nur belegte Kanäle"), AutoSize = true, Margin = new Padding(Px(16), Px(6), Px(3), Px(3)), FlatStyle = FlatStyle.Flat };
        private readonly TextBox txtMenuSearch = NewSearchBox();
        private readonly CheckBox chkOnlyChanged = new CheckBox { Text = L.T("Nur geänderte"), AutoSize = true, Margin = new Padding(Px(16), Px(6), Px(3), Px(3)), FlatStyle = FlatStyle.Flat };

        private readonly LogHeader logHeader = new LogHeader { Dock = DockStyle.Top, Height = Px(26) };
        private readonly TextBox txtLog = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, WordWrap = false,
            BorderStyle = BorderStyle.None, Font = new Font("Cascadia Mono", 9f)
        };

        private readonly Panel statusBar = new Panel { Dock = DockStyle.Bottom, Height = Px(30), Padding = new Padding(Px(20), 0, Px(20), 0) };
        private readonly Label lblStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Label lblChanges = new Label { Dock = DockStyle.Right, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, Px(7), 0, 0) };
        private readonly ProgressLine progress = new ProgressLine { Dock = DockStyle.Bottom };

        private readonly ContextMenuStrip memMenu = new ContextMenuStrip();
        private readonly List<Label> mutedLabels = new List<Label>();

        // Spalten Speicherkanäle
        private DataGridViewTextBoxColumn cCh, cFreq, cName, cClar;
        private DataGridViewComboBoxColumn cMode, cShift, cTone;
        private DataGridViewCheckBoxColumn cRxClar, cTxClar;
        // Spalten Menü
        private DataGridViewTextBoxColumn mNr, mName, mHelp, mValue, mMeaning, mFactory, mOrig;
        /// <summary>FT-991A: Menütabelle mit dem Feld für die Einzelheiten.</summary>
        private MenuDetailPanel menuPanel;
        /// <summary>Tabs über der Menütabelle.</summary>
        private MenuGroupBar menuGroups;

        // ================================================================ Zustand
        private class MemRowInfo { public string BaseRaw; public char VfoMem = '1'; public string Reserved = "00"; public char Fixed = '0'; public string Error; }
        private class MenuRowInfo { public string Key; public string BaseValue; public string Error; }

        private string currentFile;
        private string sourceText = "";
        private string createdText;
        private bool dirty, loading, busy;
        private SimulatedRadio sim;
        /// <summary>Simuliertes Icom-/Kenwood-Gerät, bleibt wie sim über mehrere Live-Sitzungen erhalten.</summary>
        private ICatTransport civSim;

        /// <summary>Übertragungsweg der Simulation für das Gerät (FT-991A: wie bisher SimulatedRadio). Bleibt über Sitzungen erhalten.</summary>
        private ICatTransport SimTransport(RigProfile rp)
        {
            if (rp.Protocol == RigProtocol.YaesuCat) { if (sim == null) sim = new SimulatedRadio(); return sim; }
            if (civSim == null) civSim = rp.CreateSimulation();
            return civSim;
        }

        /// <summary>Verbindungsaufbau (USB, WLAN, Simulation) ohne Fenster – siehe <see cref="RadioConnectionFactory"/>.</summary>
        private readonly RadioConnectionFactory connections;

        /// <summary>Verbindungseinstellungen der Oberfläche als Schnappschuss (im UI-Thread aufrufen).</summary>
        private ConnectionOptions ConnectionSnapshot()
        {
            var pi = cbPort.SelectedItem as PortItem;
            int baud;
            if (!int.TryParse((string)cbBaud.SelectedItem, out baud)) baud = 4800;
            var stop = (string)cbStop.SelectedItem == "2" ? StopBits.Two : StopBits.One;
            bool net = pi != null && pi.IsNetwork;
            return new ConnectionOptions(RigProfiles.Current, pi == null ? null : pi.Name, baud, stop, chkSim.Checked, net ? IcomNetSettings.Load() : null);
        }
        private MemoryFields copied;

        private readonly Timer deviceTimer = new Timer { Interval = 900 };

        public MainForm(string fileToOpen)
        {
            ui = new UiDispatcher(this);
            Text = RigProfiles.Brand(L.T("FT-991A Backup & Editor"));
            Width = Px(1180); Height = Px(820); MinimumSize = new Size(Px(900), Px(600));
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            KeyPreview = true;
            AllowDrop = true;
            DoubleBuffered = true;
            Icon = AppIcon.Shared;

            themeName = "radio";
            ReadSettingsTheme();
            Theme.Current = Theme.ByName(themeName, displayColor);

            connections = new RadioConnectionFactory(SimTransport, Log);
            rig = new RigControl(() => live);
            rig.SavedMenuChanges = OpenMenuChanges;
            rig.SavedFilters = OpenFilters();
            LiveFuncStrip.Controller = () => live;
            tuning = new TuningPanel(rig);
            filter = new FilterPanel();
            livePage.SetFilter(filter); // in der Spalte „Filter“
            livePage.StateChanged += ShowLive;
            livePage.SetLive(false, null);
            livePage.AddTuning(tuning);
            if (RigProfiles.Current is IcomProfile && ((IcomProfile)RigProfiles.Current).HasScope)
            {
                bandScope = new BandScopePanel(() => live);
                bandScope.TuneRequested += hz => rig.Tune(hz, null, L.T("Band-Scope"));
                bandScope.MenuChangesRequested += () => MenuChangesDialog.Open(this, rig);
                bandScope.RecallRequested += livePage.RecallChannel;
                livePage.ChannelsChanged += () => bandScope.SetChannels(livePage.Channels);
                livePage.AddScope(bandScope); // rechts neben dem Speicher über den Funktionen
                bandScope.SetConnected(false);
            }
            if (LiveAudioPanel.Fits(RigProfiles.Current))
            {
                liveAudio = new LiveAudioPanel();
                liveAudio.Info += s => Log(s);
                livePage.AddAudio(liveAudio);
            }
            rig.FrequencyPreview += hz => { display.PreviewHz = hz; display.Invalidate(); };
            display.FrequencyEntered += hz => rig.Tune(hz, null, L.T("Eingabe"));
            display.FrequencyStepped += hz => rig.SetFrequencyQuick(hz);
            display.ModeSelected += m => rig.SetMode(m);
            display.FilterSelected += v =>
            {
                var f = RigProfiles.Current.FilterFunc;
                if (f == null || live == null || !live.Running) return;
                live.Set(f, v);
                LiveFuncStrip.Publish(f.Key, v);
            };
            display.Info += s => Log(s);
            rig.Info += s => Log(s);
            receiverBar.Info += s => Log(s);
            // statische Ereignisse: benannte Handler, beim Schließen wieder lösen (sonst hält TxGuard alte Fenster fest)
            txBlocked = s => { Log(s); Refused(s); };
            txEnabledChanged = (on, call) => Log(on ? L.F("Senden freigegeben für {0} (Rufzeichen eingegeben).", call)
                                                    : L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben."));
            TxGuard.Blocked += txBlocked;
            TxGuard.TxEnabledChanged += txEnabledChanged;
            FormClosed += (s, e) =>
            {
                ui.Close();
                TxGuard.Blocked -= txBlocked;
                TxGuard.TxEnabledChanged -= txEnabledChanged;
                OwnStation.Ask = null;
                digitalPage.StoreImages(); // auch beim Abmelden von Windows, dort folgt kein Dispose
                if (liveSubscription != null) { liveSubscription.Dispose(); liveSubscription = null; }
            };
            dxPage = new DxClusterPage(rig);
            digitalPage = new Digital.DigitalPage(rig);
            kwPage = new KwSchedulePage(rig) { AudioInput = () => digitalPage.CurrentInput };
            beaconPage = new BeaconPage(rig) { AudioInput = () => digitalPage.CurrentInput };
            tuning.Relay.AudioInput = () => digitalPage.CurrentInput;
            tuning.Relay.Real = () => !chkSim.Checked;
            if (liveAudio != null) liveAudio.RepeaterCall += tuning.Relay.RepeaterCall;
            satPage = new Satellites.SatellitePage(rig);
            satPage.Info += (text, problem) => { Log(text); if (problem) Refused(text); };
            contestPage = new Contests.ContestPage(rig);
            contestPage.Remind += text => { Log(text); Refused(text); };
            contestPage.RunningChanged += ShowContests;
            logbookPage = new Logbook.LogbookPage(rig, () => chkSim.Checked);
            logbookPage.Info += (text, problem) => { Log(text); if (problem) Refused(text); };
            digitalPage.Contacts.Completed += logbookPage.Record;
            digitalPage.ImageInfo += (text, problem) => { Log(text); if (problem) Refused(text); };
            digitalPage.WorkedBefore = logbookPage.WorkedBefore;
            digitalPage.Contest.Logbook = logbookPage.Since;
            digitalPage.Contest.Save = logbookPage.Record;
            digitalPage.Contest.Simulation = () => chkSim.Checked;
            if (!NoAutoConnect) OwnStation.Ask = EditOwnStation; // nicht bei Bildschirmfotos

            BuildHeader();
            BuildBars();
            BuildMemoryGrid();
            BuildMenuGrid();
            BuildLayout();
            WireEvents();

            FillEmptyMemoryRows();
            ApplyTheme();
            ThemeControls.Apply(this); // Auswahlfelder, Bildlaufleisten, Unterreiter überall im Programmdesign
            UpdateUi();
            if (ErrorReport.TakeCrash()) Log(L.F("Der TRX Manager wurde beim letzten Mal durch einen Fehler beendet. Einzelheiten stehen in {0}", ErrorReport.FilePath));
            UpdatePowerButton(); // Hinweise für „Live“ und ⏻ schon vor der ersten Verbindung
            Log(L.T("Willkommen! Daten mit „Aus Gerät lesen“ holen oder eine Sicherung öffnen."));

            Load += (s, e) =>
            {
                LoadSettings();
                if (!NoAutoConnect) RestorePlacement();
            };
            Shown += (s, e) =>
            {
                ShowLastChannels();
                if (!string.IsNullOrEmpty(fileToOpen) && File.Exists(fileToOpen)) OpenFile(fileToOpen);
                var p = cbPort.SelectedItem as PortItem;
                Updater.LoadState();
                bool main = AppPaths.WindowId == null; // Versionshinweise und Update-Suche nur im ersten Fenster
                if (!NoAutoConnect && main && Updater.JustUpdated())
                {
                    var notes = Updater.ChangelogSection(AppInfo.Version);
                    if (notes != null) using (var d = new WhatsNewDialog(notes)) d.ShowDialog(this);
                }
                if (main && Updater.DueForAutoCheck && !NoAutoConnect) Updater.CheckAsync(this, false, OnUpdateFound);
                if (!NoAutoConnect) _ = Propagation.RefreshAsync(); // Sonnenfluss und K-Index für die Empfangsschätzung (NOAA)
                // Bei laufendem Programm regelmäßig nachsehen (alle 3 Stunden, prüft jede Viertelstunde, ob es Zeit ist)
                if (!NoAutoConnect)
                {
                    updateTimer.Tick += (s2, e2) =>
                    {
                        if (announceWhenIdle != null && !busy && ContainsFocus) { var r = announceWhenIdle; announceWhenIdle = null; ShowUpdate(r); return; }
                        if (main && Updater.DueWhileRunning) Updater.CheckAsync(this, false, OnUpdateFound);
                        _ = Propagation.RefreshAsync();
                    };
                    updateTimer.Start();
                }
                if (p != null && !chkSim.Checked && !NoAutoConnect && AutoConnectPossible(p)) RunRadio("Verbindungsprüfung", r => { }, () => { StartLive(); BeginInvoke(new Action(ResumeTransfer)); }, true);
                else if (!NoAutoConnect) ResumeTransfer();
            };
        }

        // ================================================================ Aufbau

        internal static DataGridView NewGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                BorderStyle = BorderStyle.None, AutoGenerateColumns = false,
                EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = Px(38),
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                EnableHeadersVisualStyles = false
            };
            g.RowTemplate.Height = Px(30);
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(Px(6), 0, Px(6), 0);
            g.DefaultCellStyle.Padding = new Padding(Px(6), 0, Px(6), 0);
            g.DataError += (s, e) => { e.ThrowException = false; };
            typeof(DataGridView).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(g, true, null);
            return g;
        }

        private static TextBox NewSearchBox()
        {
            return new TextBox { Width = Px(220), BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Px(3), Px(3), Px(3)), Font = new Font("Segoe UI", 10f) };
        }

        private Label Muted(string text, Padding margin)
        {
            var l = new Label { Text = text, AutoSize = true, Margin = margin };
            mutedLabels.Add(l);
            return l;
        }

        private void BuildHeader()
        {
            mutedLabels.Add(lblSubtitle);
            lblBy.Click += (s, e) => Shell.Open(AppInfo.WebUrl);
            lblBy.MouseEnter += (s, e) => lblBy.Font = new Font(lblBy.Font, FontStyle.Underline);
            lblBy.MouseLeave += (s, e) => lblBy.Font = new Font(lblBy.Font, FontStyle.Regular);
            new ModernTip().SetToolTip(lblBy, L.T("Programmseite auf dg1mlk.de öffnen"));
            btnTheme.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSubtitle);
            header.Controls.Add(lblBy);
            header.Controls.Add(lblConn);
            header.Controls.Add(btnPower);
            btnPower.Click += (s, e) => TogglePower();
            header.Controls.Add(btnGear);
            header.Controls.Add(btnStation);
            header.Controls.Add(btnLive);
            btnLive.Height = Px(28);
            btnLive.Font = new Font("Segoe UI Semibold", 9f);
            liveWidth = LiveKeyWidth(btnLive.Font);
            btnLive.Click += async (s, e) => { if (liveStopping) return; if (live != null && live.Running) await StopLiveAsync(); else StartLive(); };
            btnStation.Height = Px(34);
            btnStation.Font = new Font("Segoe UI Semibold", 9.5f);
            btnStation.Click += (s, e) => ShowStationMenu();
            header.Controls.Add(btnNewWindow);
            btnNewWindow.Click += (s, e) => ShowNewWindowMenu();
            powerTip.SetToolTip(btnNewWindow, L.T("Weiteres Gerät in neuem Fenster öffnen"));
            UpdateStationButton();
            btnGear.Font = new Font("Segoe UI Symbol", 18f);
            btnGear.Size = new Size(Px(44), Px(32)); // so hoch wie das Symbol, damit es unten bündig wirkt
            powerTip.SetToolTip(btnGear, L.T("Geräte und Verbindungen verwalten"));
            header.Controls.Add(display);
            header.Controls.Add(receiverBar.HeadButtons);
            receiverBar.HeadButtons.SizeChanged += (s, e) => PlaceHeader();
            header.Controls.Add(meter);
            header.Controls.Add(meterBars);
            header.Controls.Add(waterfall);
            header.Controls.Add(scope);
            waterfall.Scope = scope;
            scope.ModeChanged += SaveSettings;
            scope.TimeBaseChanged += SaveSettings;
            meter.MeterStyleChanged += () => { PlaceHeader(); SaveSettings(); };
            waterfall.UserOffChanged += SaveSettings;
            lblConn.AutoSize = true;
            lblConn.Font = new Font("Segoe UI Semibold", 9.5f);
            header.Resize += (s, e) => PlaceHeader();
        }

        private void BuildBars()
        {
            actions.Controls.AddRange(new Control[] { btnOpen, btnSave, btnSaveAs, Spacer(), btnRead, btnWrite, Spacer(), btnCsv });
            actionsRight.Controls.Add(btnCancel); // Abbrechen muss in jedem Reiter sichtbar sein (auch bei der Verbindungsprüfung)
            actionsRight.Controls.Add(btnUpdate);

            // Sprache, Info, Hilfe: klein oben rechts im Kopfbereich, über Gerät und Verbindungsanzeige
            foreach (var b in new[] { btnLang, btnInfo, btnHelp }) { b.Font = new Font("Segoe UI", 9f); b.Height = Px(20); header.Controls.Add(b); }
            btnTheme.Kind = ButtonKind.Ghost;
            actionsRow.Controls.Add(tabBar);       // füllt den Rest
            actionsRow.Controls.Add(actionsRight); // zuletzt hinzugefügt = zuerst angedockt -> rechts

            cbBaud.Items.AddRange(RigProfiles.Current.Bauds); // FT-991A: 4800, 9600, 19200, 38400 wie bisher
            cbStop.Items.AddRange(new object[] { "1", "2" });
            foreach (var rp in RigProfiles.All) cbRig.Items.Add(rp);
            cbRig.SelectedItem = RigProfiles.Selected;
            var icomNow = RigProfiles.Current as IcomProfile;
            txtCiv.Text = icomNow != null ? icomNow.Address.ToString("X2") : "";
            lblCiv.Visible = txtCiv.Visible = icomNow != null;
            connBar.Controls.AddRange(new Control[]
            {
                Muted(L.T("Gerät"), new Padding(0, Px(9), Px(8), 0)), cbRig, lblCiv, txtCiv, Spacer(10),
                Muted("Port", new Padding(0, Px(9), Px(8), 0)), cbPort, btnRefresh, btnNet, Spacer(10),
                Muted("Baud", new Padding(0, Px(9), Px(8), 0)), cbBaud,
                Muted(L.T("Stoppbits"), new Padding(0, Px(9), Px(8), 0)), cbStop, chkSim, btnTest
            });
            btnRefresh.Margin = new Padding(0, Px(2), 0, 0);
            btnRefresh.Height = Px(30);
            btnNet.Margin = new Padding(Px(4), Px(2), 0, 0);
            btnNet.Height = Px(30);
            var icomNet = RigProfiles.Current as IcomProfile;
            btnNet.Visible = icomNet != null && icomNet.SupportsNetwork;
            btnTest.Margin = new Padding(0, 1, 0, 0);
            btnTest.Height = Px(32);

            tabBar.Controls.Add(tabLive);
            tabBar.Controls.Add(tabDx);
            tabBar.Controls.Add(tabDigital);
            tabBar.Controls.Add(tabLog);
            tabBar.Controls.Add(tabKw);
            tabBar.Controls.Add(tabBeacon);
            tabBar.Controls.Add(tabSat);
            tabBar.Controls.Add(tabContest);
            tabBar.Controls.Add(tabMem);
            tabBar.Controls.Add(tabMenu);
            foreach (ModernButton b in tabBar.Controls)
            {
                b.Height = TabStrip.BarHeight - Px(4);
                powerTip.SetToolTip(b, L.F("Strg+{0}", (tabBar.Controls.IndexOf(b) + 1) % 10));
            }
            btnCancel.Height = btnUpdate.Height = TabStrip.BarHeight - Px(8);
            tabBar.SizeChanged += (s, e) => FitTabs();
            tabLive.Margin = tabDx.Margin = tabDigital.Margin = tabLog.Margin = tabKw.Margin = tabBeacon.Margin = tabSat.Margin = tabContest.Margin = tabMem.Margin = tabMenu.Margin = new Padding(0, 0, Px(4), 0);
        }

        private static Control Spacer(int w = 16)
        {
            return new Panel { Width = Px(w), Height = Px(10), Margin = new Padding(0) };
        }

        private void BuildMemoryGrid()
        {
            cCh = new DataGridViewTextBoxColumn { HeaderText = L.T("KANAL"), ReadOnly = true, Width = Px(70) };
            cCh.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            cFreq = new DataGridViewTextBoxColumn { HeaderText = L.T("FREQUENZ (MHz)"), Width = Px(140), ToolTipText = L.T("z. B. 145,500 oder 7.074") };
            cFreq.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            cFreq.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            cMode = new DataGridViewComboBoxColumn { HeaderText = "MODE", Width = Px(110), FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cMode.Items.AddRange(MemoryFields.ModeTexts);
            cName = new DataGridViewTextBoxColumn { HeaderText = L.T("NAME (MAX. 12)"), Width = Px(160), MaxInputLength = 12 };
            cName.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            cShift = new DataGridViewComboBoxColumn { HeaderText = L.T("RELAIS-ABLAGE"), Width = Px(130), FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cShift.Items.AddRange(MemoryFields.ShiftTexts);
            cTone = new DataGridViewComboBoxColumn { HeaderText = L.T("TON-MODUS"), Width = Px(170), FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cTone.Items.AddRange(MemoryFields.ToneTexts);
            cClar = new DataGridViewTextBoxColumn { HeaderText = "CLARIFIER (Hz)", Width = Px(115), ToolTipText = "−9999 … +9999" };
            cClar.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            cRxClar = new DataGridViewCheckBoxColumn { HeaderText = "RX-CLAR", Width = Px(75), FlatStyle = FlatStyle.Flat };
            cTxClar = new DataGridViewCheckBoxColumn { HeaderText = "TX-CLAR", Width = Px(75), FlatStyle = FlatStyle.Flat };
            gridMem.Columns.AddRange(new DataGridViewColumn[] { cCh, cFreq, cMode, cName, cShift, cTone, cClar, cRxClar, cTxClar });
            cName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            cName.MinimumWidth = Px(140);

            memMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            memMenu.Items.Add(L.T("Kanal kopieren"), null, (s, e) => CopyChannel());
            memMenu.Items.Add(L.T("In markierte Kanäle einfügen"), null, (s, e) => PasteChannel());
            memMenu.Items.Add(new ToolStripSeparator());
            memMenu.Items.Add(L.T("Markierte Kanäle leeren"), null, (s, e) => ClearChannels());
            memMenu.Items.Add(L.T("Änderungen verwerfen"), null, (s, e) => RevertMemRows());
            gridMem.ContextMenuStrip = memMenu;
        }

        private void BuildMenuGrid()
        {
            mNr = new DataGridViewTextBoxColumn { HeaderText = L.T("NR."), ReadOnly = true, Width = Px(65) };
            mNr.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            mName = MenuDetailPanel.Column(L.T("MENÜPUNKT"), 250);
            mName.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            mHelp = MenuDetailPanel.Column(L.T("BESCHREIBUNG"), 400, true);
            mValue = new DataGridViewTextBoxColumn { HeaderText = L.T("WERT"), Width = Px(100) };
            mValue.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            mMeaning = MenuDetailPanel.Column(L.T("BEDEUTUNG"), 140);
            mFactory = MenuDetailPanel.Column(L.T("WERKSEINSTELLUNG"), 150);
            mOrig = new DataGridViewTextBoxColumn { HeaderText = L.T("URSPRÜNGLICH"), ReadOnly = true, Width = Px(120) };
            mOrig.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            gridMenu.Columns.AddRange(new DataGridViewColumn[] { mNr, mName, mHelp, mValue, mMeaning, mFactory, mOrig });
            menuPanel = new MenuDetailPanel(gridMenu);
            gridMenu.SelectionChanged += (s, e) => ShowMenuDetail();
        }

        /// <summary>FT-991A: ganze Erklärung und Wertebereich zum gewählten Menüpunkt.</summary>
        private void ShowMenuDetail()
        {
            var r = gridMenu.SelectedRows.Count > 0 ? gridMenu.SelectedRows[0] : null; // zuletzt gewählte zuerst
            var info = r != null && r.Visible ? r.Tag as MenuRowInfo : null;
            if (info == null) { menuPanel.Clear(); return; }
            string range = MenuNames.Range(info.Key);
            menuPanel.Show(info.Key + "   " + MenuNames.Get(info.Key),
                MenuHelp.Get(info.Key) + (range.Length > 0 ? "\n" + L.F("CAT-Werte: {0}", range) : ""));
        }

        private static CardPanel Card(Control inner)
        {
            var card = new CardPanel();
            card.Controls.Add(inner);
            return card;
        }

        /// <summary>Hinweise in den leeren Tabellen für Speicher und Menü.</summary>
        private readonly List<EmptyHint> emptyHints = new List<EmptyHint>();

        private EmptyHint ReadHint(string text, DataGridView grid)
        {
            return new EmptyHint(text, (L.T("Aus Gerät lesen …"), ReadFromRadio), (L.T("Sicherung öffnen …"), OpenFileDialogAndLoad)).Over(grid);
        }

        private void BuildLayout()
        {
            // Seite Speicherkanäle
            var memTop = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MinimumSize = new Size(0, Px(42)), Padding = new Padding(0, Px(2), 0, Px(6)) };
            memTop.Controls.Add(Muted(L.T("Suchen"), new Padding(0, Px(7), Px(8), 0)));
            memTop.Controls.Add(txtMemSearch);
            if (rigView == null) memTop.Controls.Add(chkOnlyUsed);
            lblMemHint = Muted(rigView != null ? L.T("Nur Anzeige   ·   Zurückschreiben über eine gespeicherte Sicherung") : L.T("Gelb = geändert   ·   Rot = ungültig   ·   Rechtsklick für Kopieren/Einfügen/Leeren"),
                new Padding(Px(20), Px(7), 0, 0));
            memTop.Controls.Add(lblMemHint);
            if (MemoryTransfer.IsTarget(RigProfiles.Current) || MemoryTransfer.IsSource(RigProfiles.Current))
            {
                bool to = MemoryTransfer.IsTarget(RigProfiles.Current);
                btnTransfer.Text = to ? L.T("Von anderem Gerät übernehmen …") : L.T("Auf den IC-7110 übertragen …");
                btnTransfer.Click += (s, e) => { if (to) TransferFromFile(null); else TransferToOtherRig(); };
                memTop.Controls.Add(btnTransfer);
            }
            bool noMemories = rigView != null && rigView.MemoriesUnavailable != null;
            memPage.Controls.Add(Card(noMemories ? rigView.MemoriesUnavailable : rigView != null ? rigView.Memories : gridMem));
            if (!noMemories) memPage.Controls.Add(memTop);
            if (rigView != null && !noMemories) emptyHints.Add(ReadHint(L.T("Hier stehen die Speicherkanäle des Geräts."), rigView.Memories)); // FT-991A: leere Zeilen zum Ausfüllen

            // Seite Menü
            var menuTop = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MinimumSize = new Size(0, Px(42)), Padding = new Padding(0, Px(2), 0, Px(6)) };
            menuTop.Controls.Add(Muted(L.T("Suchen"), new Padding(0, Px(7), Px(8), 0)));
            menuTop.Controls.Add(txtMenuSearch);
            if (rigView != null) chkOnlyChanged.Text = L.T("Nur vom Werk abweichende");
            menuTop.Controls.Add(chkOnlyChanged);
            lblMenuHint = Muted(rigView != null ? L.T("Nur Anzeige   ·   Zurückschreiben über eine gespeicherte Sicherung") : L.T("Werte im CAT-Format (Befehl EX)   ·   Länge bleibt gleich   ·   031–033 werden nie geschrieben"),
                new Padding(Px(20), Px(7), 0, 0));
            menuTop.Controls.Add(lblMenuHint);
            memHint = lblMemHint.Text; menuHint = lblMenuHint.Text;
            if (RigProfiles.Current.MenuSwitches.Count > 0)
            {
                var reset = new ModernButton(L.T("Änderungen zurücksetzen …")) { Height = Px(30), Margin = new Padding(Px(20), 1, 0, 0) };
                reset.Click += (s, e) => MenuChangesDialog.Open(this, rig);
                menuTop.Controls.Add(reset);
            }
            bool noMenus = rigView != null && rigView.MenusUnavailable != null;
            menuPage.Controls.Add(Card(noMenus ? rigView.MenusUnavailable : rigView != null ? rigView.MenuPanel : menuPanel));
            if (!noMenus)
            {
                menuGroups = rigView != null ? rigView.Groups : new MenuGroupBar(RigProfiles.Current.Id);
                if (rigView == null) menuGroups.SelectionChanged += ApplyMenuFilter;
                menuPage.Controls.Add(menuGroups);
                menuPage.Controls.Add(menuTop);
                emptyHints.Add(ReadHint(L.T("Hier stehen die Menü-Einstellungen des Geräts mit Erklärung und Werkseinstellung."), rigView != null ? rigView.Menus : gridMenu));
            }

            content.Controls.Add(livePage);
            content.Controls.Add(dxPage);
            content.Controls.Add(digitalPage);
            content.Controls.Add(kwPage);
            content.Controls.Add(beaconPage);
            content.Controls.Add(satPage);
            content.Controls.Add(contestPage);
            content.Controls.Add(logbookPage);
            content.Controls.Add(memPage);
            content.Controls.Add(menuPage);

            body = new PageWithLog(content, logHeader, Card(txtLog));

            statusBar.Controls.Add(lblStatus);
            statusBar.Controls.Add(lblChanges);

            // Reihenfolge: zuletzt hinzugefügt = zuerst angedockt
            Controls.Add(body);
            Controls.Add(progress);
            Controls.Add(statusBar);
            Controls.Add(actionsRow);
            Controls.Add(receiverBar);
            Controls.Add(header);
        }

        private void WireEvents()
        {
            // diese Meldungen sind immer Ablehnungen (z. B. „Gerät nicht verbunden“, ungültige Frequenz)
            display.Info += Refused; rig.Info += Refused; livePage.Info += Refused; receiverBar.Info += Refused;
            logHeader.Click += (s, e) => { SetLogOpen(!logHeader.Open); SaveSettings(); };
            btnOpen.Click += (s, e) => OpenFileDialogAndLoad();
            btnSave.Click += (s, e) => Save(false);
            btnSaveAs.Click += (s, e) => Save(true);
            btnCsv.Click += (s, e) => ExportCsv();
            foreach (var b in new[] { btnRead, btnWrite, btnOpen, btnSave, btnSaveAs, btnCsv }) b.Visible = RigProfiles.Current.SupportsBackup;
            btnRead.Click += (s, e) => ReadFromRadio();
            btnWrite.Click += (s, e) => WriteToRadio();
            btnCancel.Click += (s, e) => { updateCancel?.Cancel(); var c = opController; if (c != null) { c.CancelExclusive(); Log(L.T("Abbruch angefordert …")); } };
            btnRefresh.Click += (s, e) => RefreshPorts(true);
            btnNet.Click += (s, e) => EditNetwork();
            cbPort.SelectedIndexChanged += (s, e) => UpdatePortFields();
            btnTest.Click += (s, e) => RunRadio("Verbindungsprüfung", r => { }, null, true);
            btnTheme.Click += (s, e) =>
            {
                themeName = themeName == "dark" ? "light" : themeName == "light" ? "radio" : "dark";
                Theme.Current = Theme.ByName(themeName, displayColor);
                ApplyTheme(); SaveSettings();
                if (themeName == "radio") Log(L.T("Design „FT-991A“ – Display-Farbe ") + Theme.DisplayColorNames[displayColor] + L.T(" (wie Menü 006 DISPLAY COLOR am Gerät)."));
            };
            cbRig.SelectionChangeCommitted += (s, e) => OnRigSelected();
            txtCiv.Leave += (s, e) => OnCivAddressEntered();
            txtCiv.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OnCivAddressEntered(); } };
            chkSim.CheckedChanged += (s, e) => { cbPort.Enabled = cbBaud.Enabled = cbStop.Enabled = !chkSim.Checked; UpdatePortFields(); SetConn(null, null); };
            tabLive.Click += (s, e) => ShowPage(0);
            tabDx.Click += (s, e) => ShowPage(1);
            tabDigital.Click += (s, e) => ShowPage(2);
            tabMem.Click += (s, e) => ShowPage(3);
            tabMenu.Click += (s, e) => ShowPage(4);
            tabKw.Click += (s, e) => ShowPage(5);
            tabBeacon.Click += (s, e) => ShowPage(6);
            tabLog.Click += (s, e) => ShowPage(7);
            tabSat.Click += (s, e) => ShowPage(8);
            tabContest.Click += (s, e) => ShowPage(9);
            btnConn.Click += (s, e) => ShowConnectionDialog();
            livePage.SetupPressed += ManageStations;
            livePage.SimulationPressed += () => { chkSim.Checked = true; StartLive(); };
            livePage.ReadPressed += ReadFromRadio;
            btnGear.Click += (s, e) => ManageStations();
            btnLang.Click += (s, e) => ShowLanguageMenu();
            btnHelp.Click += (s, e) => HelpDialog.ShowAt(this, HelpDialog.ChapterForTab[currentPage]);
            btnInfo.Click += (s, e) =>
            {
                bool check;
                using (var d = new AboutDialog()) { d.ShowDialog(this); check = d.CheckNow; }
                if (check) Updater.CheckAsync(this, true, ShowUpdate);
            };
            btnUpdate.Click += (s, e) => { if (pendingUpdate != null) ShowUpdate(pendingUpdate); };
            livePage.Info += s => Log(s);
            livePage.ScanStarting += hz => rig.ScanStarting(hz);

            feedTimer.Tick += (s, e) => PumpFeed();
            gridMem.CellValueChanged += MemCellChanged;
            gridMenu.CellValueChanged += MenuCellChanged;
            foreach (var g in new[] { gridMem, gridMenu })
            {
                var grid = g;
                grid.CurrentCellDirtyStateChanged += (s, e) =>
                {
                    if (grid.IsCurrentCellDirty && !(grid.CurrentCell is DataGridViewTextBoxCell))
                        grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                };
                grid.EditingControlShowing += (s, e) =>
                {
                    e.Control.BackColor = Theme.Current.Surface2;
                    e.Control.ForeColor = Theme.Current.Text;
                };
            }
            gridMem.CellClick += (s, e) =>
            {
                if (e.RowIndex < 0 || busy) return;
                if (gridMem.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn)
                {
                    gridMem.BeginEdit(true);
                    var cb = gridMem.EditingControl as ComboBox;
                    if (cb != null) cb.DroppedDown = true;
                }
            };
            gridMem.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !gridMem.Rows[e.RowIndex].Selected)
                {
                    gridMem.ClearSelection();
                    gridMem.Rows[e.RowIndex].Selected = true;
                }
            };
            gridMem.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var info = gridMem.Rows[e.RowIndex].Tag as MemRowInfo;
                if (info != null && info.Error != null) e.ToolTipText = info.Error;
            };
            gridMenu.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var info = gridMenu.Rows[e.RowIndex].Tag as MenuRowInfo;
                if (info != null && info.Error != null) e.ToolTipText = info.Error; // Erklärung: Spalte und Feld unter der Tabelle
            };

            txtMemSearch.TextChanged += (s, e) => ApplyMemFilter();
            chkOnlyUsed.CheckedChanged += (s, e) => ApplyMemFilter();
            txtMenuSearch.TextChanged += (s, e) => ApplyMenuFilter();
            chkOnlyChanged.CheckedChanged += (s, e) => ApplyMenuFilter();

            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S) { Save(false); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.O) { OpenFileDialogAndLoad(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape && (livePage.StopScan() | digitalPage.StopTransmission() | satPage.StopTransmission() | receiverBar.StopTransmission() | (liveAudio != null && liveAudio.StopTransmission()))) { e.Handled = e.SuppressKeyPress = true; }
                else if (e.Modifiers == Keys.Control && TabForKey(e.KeyCode) is { } tab) { tab.PerformClick(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.Modifiers == Keys.Control && e.KeyCode == Keys.F && SearchField() is { } field) { field.Focus(); field.SelectAll(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.Modifiers == Keys.Control && e.KeyCode == Keys.L) { display.BeginEdit(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.F1) { HelpDialog.ShowAt(this, HelpDialog.ChapterForTab[currentPage]); e.Handled = true; }
            };
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && ConfirmDiscard()) OpenFile(files[0]);
            };
            // Schließen: erst nach Freigabe der Verbindung (asynchron gewartet, Fenster bleibt bedienbar; Zeitüberschreitung → bleibt offen)
            closeGuard = new AsyncCloseGuard(this, () => live != null && live.Running, WaitLiveStoppedAsync,
                () => Log(L.T("Der Live-Betrieb beendet sich noch (Verbindung antwortet nicht) – bitte einen Moment warten und dann erneut versuchen.")));
            FormClosing += (s, e) =>
            {
                if (!closeGuard.Confirmed && !closeGuard.Waiting)
                {
                    if (busy) { MessageBox.Show(this, L.T("Bitte warten, bis der laufende Vorgang beendet ist (oder Abbrechen).")); e.Cancel = true; return; }
                    if (!switchingRig && !ConfirmDiscard()) { e.Cancel = true; return; } // beim Gerätewechsel wurde schon gefragt
                    if (!switchingRig) SaveSettings();
                    SavePlacement(); // auch beim Gerätewechsel: Das neu gestartete Programm öffnet an derselben Stelle
                    if (liveSubscription != null && live != null && live.Running) liveSubscription.EndUpdates();
                }
                if (!closeGuard.Handle(e)) return;
                dxPage.Shutdown();
            };
            deviceTimer.Tick += (s, e) =>
            {
                deviceTimer.Stop();
                if (!busy) RefreshPorts(true);
            };
        }

        /// <summary>Strg+1 bis Strg+9, Strg+0 für den zehnten: Reiter in der Reihenfolge der Leiste; null = andere Taste.</summary>
        private ModernButton TabForKey(Keys key)
        {
            int i = key is Keys.D0 or Keys.NumPad0 ? 9 : key >= Keys.D1 && key <= Keys.D9 ? key - Keys.D1 : key >= Keys.NumPad1 && key <= Keys.NumPad9 ? key - Keys.NumPad1 : -1;
            return i >= 0 && i < tabBar.Controls.Count ? tabBar.Controls[i] as ModernButton : null;
        }

        /// <summary>Suchfeld des offenen Reiters (Strg+F); null = der Reiter hat keines.</summary>
        private TextBox SearchField()
        {
            return currentPage switch { 1 => dxPage.Search, 3 => txtMemSearch, 4 => txtMenuSearch, 5 => kwPage.Search, 7 => logbookPage.Search, _ => null };
        }

        /// <summary>Fenster wie beim letzten Mal: Größe, Lage, maximiert und Reiter.</summary>
        private void RestorePlacement()
        {
            var areas = Screen.AllScreens.Select(x => x.WorkingArea).ToArray();
            var last = WindowPlacement.Parse(SafeFile.ReadLinesOrEmpty(WindowPlacement.File).FirstOrDefault(), PageCount);
            if (last != null) Bounds = WindowPlacement.Fit(last.Bounds, areas, MinimumSize);
            else
            {
                Bounds = WindowPlacement.First(Screen.FromControl(this).WorkingArea, MinimumSize);
                if (AppPaths.WindowId != null) Location = new Point(Left + Px(48), Top + Px(48)); // weiteres Fenster nicht genau über das erste legen
            }
            if (last == null) return;
            if (last.Maximized) WindowState = FormWindowState.Maximized;
            if (last.Page != currentPage) ShowPage(last.Page);
        }

        private void SavePlacement()
        {
            if (NoAutoConnect) return;
            var normal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            try { SafeFile.WriteAllLines(WindowPlacement.File, new[] { new WindowPlacement(normal, WindowState == FormWindowState.Maximized, currentPage).ToLine() }); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>USB-Geräte an-/abgesteckt: Portliste neu einlesen.</summary>
        protected override void WndProc(ref Message m)
        {
            const int WM_DEVICECHANGE = 0x0219;
            if (m.Msg == WM_DEVICECHANGE) { deviceTimer.Stop(); deviceTimer.Start(); }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(this, Theme.Current.IsDark);
        }

        /// <summary>Sprachauswahl: speichert die Sprache und startet das Programm auf Wunsch neu.</summary>
        private void ShowLanguageMenu()
        {
            var t = Theme.Current;
            var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = t.Surface2, ForeColor = t.Text, Font = Font };
            for (int i = 0; i < L.Codes.Length; i++)
            {
                string code = L.Codes[i];
                var item = new ToolStripMenuItem(L.Names[i]) { Checked = code == L.Code, ForeColor = t.Text };
                if (code == L.Code) item.Font = new Font(Font, FontStyle.Bold);
                item.Click += (s, e) => ChangeLanguage(code);
                menu.Items.Add(item);
            }
            menu.Show(btnLang, new Point(0, btnLang.Height));
        }

        private async void ChangeLanguage(string code)
        {
            if (code == L.Code) return;
            L.Save(code);
            L.Set(code); // Rückfrage schon in der neuen Sprache
            var answer = MessageBox.Show(this, L.T("Die Sprache wird nach einem Neustart des Programms übernommen. Jetzt neu starten?"),
                L.T("Sprache"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            if (busy || !ConfirmDiscard()) return;
            dirty = false;
            SaveSettings();
            // neue Instanz erst starten, wenn die Verbindung frei ist (sonst ist der COM-Port noch belegt)
            if (live != null && live.Running && !await StopLiveAsync()) return;
            RadioLock.Own.ReleaseAll(); // der Nachfolger übernimmt das Gerät
            try
            {
                if (AppPaths.WindowId != null) Program.StartWindow(AppPaths.WindowId);
                else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false });
            }
            catch { }
            Close();
        }

        /// <summary>Reiter: 0 Live-Betrieb, 1 DX-Cluster, 2 Digital, 3 Speicherkanäle, 4 Menü-Einstellungen, 5 KW-Hörplan, 6 Baken, 7 Logbuch (steht in der Leiste hinter Digital), 8 Satelliten (hinter Baken), 9 Conteste (hinter Satelliten).</summary>
        private void ShowPage(int i)
        {
            gridMem.EndEdit(); gridMenu.EndEdit();
            currentPage = i;
            Control[] pages = { livePage, dxPage, digitalPage, memPage, menuPage, kwPage, beaconPage, logbookPage, satPage, contestPage };
            ModernButton[] tabs = { tabLive, tabDx, tabDigital, tabMem, tabMenu, tabKw, tabBeacon, tabLog, tabSat, tabContest };
            // Knopfleiste (Öffnen … CSV-Export) gehört zu Speicherkanälen und Menü – oben in die gerade sichtbare der beiden Seiten
            var host = i == 3 ? memPage : i == 4 ? menuPage : null;
            if (host != null && actions.Parent != host)
            {
                host.SuspendLayout();
                host.Controls.Add(actions); // zuletzt hinzugefügt = zuerst angedockt -> ganz oben
                host.ResumeLayout();
            }
            for (int k = 0; k < pages.Length; k++)
            {
                tabs[k].Checked = k == i;
                tabs[k].Invalidate();
            }
            // Eine neue Seite richtet sich in mehreren Schritten ein (Größe, Rollbalken, Bedienzeilen); jeder davon war als Flackern zu sehen.
            // Deshalb alles auf einmal anordnen und erst den fertigen Stand zeigen.
            using (new RedrawPause(content))
            {
                content.SuspendLayout();
                // Digital reicht bis an den Fensterrand wie Kopf und Reiterzeile und hält seine Abstände selbst (Wunsch DG1MLK 2026-12-29)
                content.Padding = i == 2 ? Padding.Empty : PagePadding;
                for (int k = 0; k < pages.Length; k++) pages[k].Visible = k == i;
                content.ResumeLayout(true);
            }
        }

        // ================================================================ Theme

        private void ApplyTheme()
        {
            var t = Theme.Current;
            SuspendLayout();
            BackColor = t.Bg;
            ForeColor = t.Text;
            header.BackColor = t.Bg;
            receiverBar.ApplyTheme(header.BackColor);
            actionsRight.BackColor = actionsRow.BackColor = tabBar.BackColor = t.Bg;
            actions.BackColor = t.Bg;
            connBar.BackColor = t.Bg;
            tabBar.Invalidate(); actionsRight.Invalidate();
            content.BackColor = t.Bg;
            body.ApplyTheme(t.Bg);
            memPage.BackColor = menuPage.BackColor = t.Bg;
            statusBar.BackColor = t.Bg;
            progress.BackColor = t.Bg;
            lblTitle.ForeColor = t.Text;
            lblStatus.ForeColor = t.Muted;
            foreach (var h in emptyHints) h.ApplyTheme(t);
            lblChanges.ForeColor = t.Warn;
            foreach (var l in mutedLabels) l.ForeColor = t.Muted;
            UpdateHints();
            lblBy.ForeColor = t.Accent;
            txtLog.BackColor = t.LogBg;
            txtLog.ForeColor = t.IsDark ? Color.FromArgb(200, 205, 212) : Color.FromArgb(55, 60, 68);
            foreach (var tb in new[] { txtMemSearch, txtMenuSearch }) { tb.BackColor = t.Surface2; tb.ForeColor = t.Text; }
            foreach (var cb in new[] { chkSim, chkOnlyUsed, chkOnlyChanged })
            {
                cb.ForeColor = t.Text;
                cb.FlatAppearance.BorderColor = t.Border;
                cb.FlatAppearance.CheckedBackColor = t.Accent;
            }
            foreach (var c in new[] { cbRig, cbPort, cbBaud, cbStop }) { c.BackColor = t.Surface2; c.ForeColor = t.Text; c.Invalidate(); }
            txtCiv.BackColor = t.Surface2; txtCiv.ForeColor = t.Text; lblCiv.ForeColor = t.Muted;
            foreach (var b in Descendants(this).OfType<ModernButton>()) b.Invalidate();
            btnTheme.Text = t.Name == "dark" ? "☀  Design: Dunkel" : t.Name == "light" ? "◐  Design: Hell" : "▣  Design: FT-991A";
            lblTitle.Font = new Font(t.RadioStyle ? "Bahnschrift SemiBold" : "Segoe UI Semibold", 17f);
            PlaceHeader();
            display.Invalidate();

            foreach (var g in new[] { gridMem, gridMenu }) StyleGrid(g, t);
            if (rigView != null) { StyleGrid(rigView.Menus, t); StyleGrid(rigView.Memories, t); rigView.ApplyTheme(t); }
            livePage.ApplyTheme();
            if (bandScope != null) bandScope.ApplyTheme();
            if (liveAudio != null) liveAudio.ApplyTheme();
            tuning.ApplyTheme();
            filter.ApplyTheme();
            dxPage.ApplyTheme();
            digitalPage.ApplyTheme();
            kwPage.ApplyTheme();
            beaconPage.ApplyTheme();
            satPage.ApplyTheme();
            contestPage.ApplyTheme();
            logbookPage.ApplyTheme();
            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
            mOrig.DefaultCellStyle.ForeColor = t.Muted;
            mFactory.DefaultCellStyle.ForeColor = mOrig.DefaultCellStyle.ForeColor = t.Muted;
            menuPanel.ApplyTheme(t);
            mMeaning.DefaultCellStyle.ForeColor = t.Accent;
            foreach (ToolStripItem i in memMenu.Items) i.ForeColor = t.Text;
            memMenu.BackColor = t.Surface;
            SetConn(lastConnOk, lastConnText);

            Theme.ApplyTitleBar(this, t.IsDark);
            Theme.ApplyScrollbars(gridMem, t.IsDark);
            Theme.ApplyScrollbars(gridMenu, t.IsDark);
            Theme.ApplyScrollbars(txtLog, t.IsDark);
            ResumeLayout(true);
            Invalidate(true);
        }

        internal static void StyleGrid(DataGridView g, Theme t)
        {
            g.BackgroundColor = t.Surface;
            g.GridColor = t.GridLine;
            g.DefaultCellStyle.BackColor = t.Surface;
            g.DefaultCellStyle.ForeColor = t.Text;
            g.DefaultCellStyle.SelectionBackColor = t.Selection;
            g.DefaultCellStyle.SelectionForeColor = t.Text;
            g.ColumnHeadersDefaultCellStyle.BackColor = t.Header;
            g.ColumnHeadersDefaultCellStyle.ForeColor = t.Muted;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Header;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = t.Muted;
        }

        private static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control c in root.Controls)
            {
                yield return c;
                foreach (var d in Descendants(c)) yield return d;
            }
        }

        /// <summary>
        /// Titel zweizeilig: „FT-991A“ groß, darunter „Manager by dg1mlk.de“ klein und genau so breit
        /// (Schriftgröße der zweiten Zeile wird passend gewählt, „by dg1mlk.de“ endet bündig mit dem Titel).
        /// </summary>
        private void PlaceTitle()
        {
            // zweite Zeile in fester, gut lesbarer Größe; „FT-991A“ wird so groß gewählt, dass es genau so breit ist
            if (lblSubtitle.Font.Size != 9f) { lblSubtitle.Font = new Font("Segoe UI", 9f); lblBy.Font = new Font("Segoe UI", 9f, lblBy.Font.Style); }
            int gap = TextRenderer.MeasureText(" ", lblSubtitle.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int lineW = Ink(lblSubtitle) + gap + Ink(lblBy);
            string family = lblTitle.Font.FontFamily.Name;
            float size = 14f;
            for (float s = 14f; s <= 30f; s += 0.5f)
            {
                using (var f = new Font(family, s))
                    if (TextRenderer.MeasureText(lblTitle.Text, f, Size.Empty, TextFormatFlags.NoPadding).Width > lineW) break;
                size = s;
            }
            if (lblTitle.Font.Size != size) lblTitle.Font = new Font(family, size);
            int titleH = TextRenderer.MeasureText(lblTitle.Text, lblTitle.Font, Size.Empty, TextFormatFlags.NoPadding).Height;
            int subH = lblSubtitle.PreferredSize.Height;
            int top = Math.Max(0, (header.Height - titleH - subH) / 2);
            int left = Px(20);
            // Labels zeichnen mit etwas Innenabstand: Position so verschieben, dass die Schrift selbst bündig sitzt
            int padT = (lblTitle.PreferredSize.Width - Ink(lblTitle)) / 2, padS = (lblSubtitle.PreferredSize.Width - Ink(lblSubtitle)) / 2;
            int padB = (lblBy.PreferredSize.Width - Ink(lblBy)) / 2;
            lblTitle.Location = new Point(left - padT, top - (lblTitle.PreferredSize.Height - titleH) / 2);
            lblSubtitle.Location = new Point(left - padS, top + titleH);
            lblBy.Location = new Point(left + lineW - Ink(lblBy) - padB, top + titleH);
        }

        private static int Ink(Label l)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        }

        private static readonly int TabGap = Px(4);

        /// <summary>
        /// Schriftgröße der Reiter (10,25 bis 9,5 Punkt, Wunsch DG1MLK 2026-12-29) und Platz neben der Schrift, sodass alle in eine Zeile passen.
        /// Im schmalen Fenster rücken sie zuerst zusammen, erst dann wird die Schrift kleiner.
        /// </summary>
        internal static (float Size, int Padding) TabFit(IEnumerable<string> texts, int room)
        {
            for (float size = 10.25f; size > 9.5f; size -= 0.25f)
                using (var f = new Font("Segoe UI", size))
                {
                    int count = texts.Count(), spare = room - texts.Sum(s => TextRenderer.MeasureText(s, f).Width + TabGap);
                    if (spare >= count * Px(8)) return (size, Math.Min(ModernButton.TabPadding, spare / count));
                }
            using (var f = new Font("Segoe UI", 9.5f))
                if (texts.Sum(s => TextRenderer.MeasureText(s, f).Width + Px(8) + TabGap) <= room) return (9.5f, Px(8));
            return (9f, Px(3)); // kleinstes Fenster mit langen Wörtern (Spanisch, Italienisch): enger, statt den letzten Reiter abzuschneiden
        }

        /// <summary>
        /// Lücke vor „Speicherkanäle“: Speicher und Einstellungen stehen ganz rechts (Wunsch DG1MLK 2027-01-02).
        /// Bleibt kaum Platz, keine: eine schmale Lücke sähe nach einem Versehen aus.
        /// </summary>
        internal static int TabPush(IEnumerable<int> widths, int room)
        {
            int spare = room - widths.Sum(w => w + TabGap);
            return spare >= Px(24) ? spare : 0;
        }

        private void FitTabs()
        {
            var tabs = tabBar.Controls.OfType<ModernButton>().ToList();
            int room = tabBar.ClientSize.Width - tabBar.Padding.Horizontal;
            if (tabs.Count == 0 || room <= 0) return;
            var (size, padding) = TabFit(tabs.Select(b => b.Text), room);
            var font = tabs[0].Font.Size == size ? tabs[0].Font : new Font("Segoe UI", size);
            tabBar.SuspendLayout();
            foreach (var b in tabs) { b.Font = font; b.Width = TextRenderer.MeasureText(b.Text, font).Width + padding; }
            // Zahl der laufenden Conteste nur, wenn danach noch alle Reiter in die Zeile passen
            bool count = RunningContests > 0 && tabs.Sum(b => b.Width + TabGap) + ModernButton.BadgeWidth <= room;
            tabContest.Badge = count ? RunningContests : 0;
            if (count) tabContest.Width += ModernButton.BadgeWidth;
            var margin = new Padding(TabPush(tabs.Select(b => b.Width), room), 0, TabGap, 0);
            if (tabMem.Margin != margin) tabMem.Margin = margin;
            tabBar.ResumeLayout(true);
        }

        private int RunningContests => contestPage?.Running ?? 0; // die Zeile wird schon angeordnet, bevor es die Seite gibt

        /// <summary>Zahl der laufenden Conteste am Reiter.</summary>
        private void ShowContests()
        {
            FitTabs();
            string key = L.F("Strg+{0}", (tabBar.Controls.IndexOf(tabContest) + 1) % 10);
            powerTip.SetToolTip(tabContest, contestPage.Running == 0 ? key : key + "\n" + L.F("Gerade laufende Conteste: {0}", contestPage.Running));
        }

        private int gearCut;

        /// <summary>Das leere obere Stück des ⚙-Knopfs dem Fensterknopf darüber überlassen, sonst überdecken sie sich.</summary>
        private void CutGear(int rows)
        {
            if (rows == gearCut) return;
            gearCut = rows;
            var old = btnGear.Region;
            btnGear.Region = new Region(new Rectangle(0, rows, btnGear.Width, btnGear.Height - rows));
            old?.Dispose();
        }

        private void PlaceHeader()
        {
            // Raster im Kopf: Mitte der oberen und der unteren Tastenreihe, beide zusammen so hoch wie das Frequenzfeld
            int top = (header.Height - display.Height) / 2, btnH = ReceiverBar.HeadKeyHeight;
            int upperMid = top + btnH / 2, lowerMid = top + btnH + ReceiverBar.HeadRowGap + btnH / 2;
            PlaceTitle();
            // rechts oben, mittig zur oberen Tastenreihe: Sprache · Info · Hilfe
            int topX = header.Width - Px(12);
            foreach (var b in new[] { btnHelp, btnInfo, btnLang })
            {
                b.Width = TextRenderer.MeasureText(b.Text, b.Font).Width + Px(18);
                topX -= b.Width;
                b.Location = new Point(topX, upperMid - b.Height / 2);
                topX -= Px(2);
            }
            // ⚙ etwas größer, unten rechts (auf Höhe der Verbindungszeile)
            btnGear.Location = new Point(header.Width - btnGear.Width - Px(12), lowerMid - btnGear.Height / 2);
            int connRight = btnGear.Left - Px(8);
            int connLeft;
            if (btnStation.Visible)
            {
                // Drei Zeilen als Block: links beginnen Sprache, Gerät und Verbindung an derselben Kante, rechts enden Hilfe, Fensterknopf und ⚙ gemeinsam.
                // Es zählt der sichtbare Rand der Zeichen, nicht der des Knopfs. Die breiteste Zeile bestimmt die linke Kante.
                btnStation.Height = Px(20);
                btnNewWindow.Height = WindowButton.IconHeight + Px(3); // niedrig, damit er das ⚙ darunter nicht verdeckt
                int right = btnGear.Left + btnGear.Ink.Right;
                btnHelp.Left = right - btnHelp.Ink.Right;
                btnNewWindow.Left = right - btnNewWindow.Ink.Right;
                int langInk = btnLang.Ink.Left, stationInk = btnStation.Ink.Left, connInk = TextInk.Measure(lblConn.Text, lblConn.Font, lblConn.Size, TextFormatFlags.Default).Left;
                connLeft = Math.Min(btnHelp.Left - 2 - btnInfo.Width - 2 - btnLang.Width + langInk,
                    Math.Min(btnNewWindow.Left - btnStation.Width + stationInk, connRight - lblConn.Width + connInk));
                btnLang.Left = topX = connLeft - langInk;
                btnInfo.Left = (btnLang.Right + btnHelp.Left - btnInfo.Width) / 2;
                // Geräteauswahl genau zwischen den beiden Reihen, darunter einzeilig die Verbindung, mittig zur unteren Tastenreihe
                int stationMid = (upperMid + lowerMid) / 2;
                btnStation.Location = new Point(connLeft - stationInk, stationMid - btnStation.Height / 2);
                btnNewWindow.Top = stationMid - btnNewWindow.Height / 2;
                lblConn.Location = new Point(connLeft - connInk, lowerMid - lblConn.Height / 2);
                CutGear(btnNewWindow.Bottom - btnGear.Top);
            }
            else
            {
                lblConn.Location = new Point(connRight - lblConn.Width, Math.Min(btnHelp.Bottom, header.Height - lblConn.Height));
                connLeft = lblConn.Left;
            }
            // ▶/⏸ Live und ⏻ übereinander links neben dem Geräteknopf, im Raster der Tasten daneben (Stumm, Ton am PC, TX, VOX)
            int colW = liveWidth; // fest für alle Zustände: Der Kopf springt nicht
            btnLive.Size = new Size(colW, btnH);
            btnPower.Size = new Size(colW, btnH);
            int colX = Math.Min(connLeft - Px(14), topX - Px(4)) - colW; // Live reicht bis in die Höhe der oberen Zeile: links davon bleiben
            // Lage und Größe bleiben immer gleich (auch ohne Live-Betrieb), ⏻ ist dann nur ausgegraut
            btnLive.Location = new Point(colX, top);
            btnPower.Location = new Point(colX, top + btnH + ReceiverBar.HeadRowGap);
            // links daneben Stumm, Ton am PC, TX und VOX, dann die Frequenz
            var keys = receiverBar.HeadButtons;
            keys.Location = new Point(colX - keys.Width - ReceiverBar.HeadGap, top);
            display.Location = new Point(keys.Left - display.Width - Px(8), top);
            // S-Meter zwischen Titel und Display, nur wenn genug Platz ist
            meter.Location = new Point(Math.Max(lblSubtitle.Right, lblBy.Right) + Px(14), (header.Height - meter.Height) / 2);
            int room = display.Left - Px(12);
            bool showMeter = meter.Right <= room;
            meter.Visible = showMeter;
            int x = meter.Right + Px(12);
            meterBars.Location = new Point(x, meter.Top);
            meterBars.Width = Math.Max(Px(120), Math.Min(Px(170), room - x)); // schmales Fenster: lieber schmalere Balken als keine
            // Fehlt dem Audio-Scope nur wenig, geben die Balken es ab
            int spared = room - x - Px(12) - (4 * Px(70) + Px(12));
            if (spared >= Px(135) && spared < meterBars.Width) meterBars.Width = spared;
            bool showBars = showMeter && meter.MeterStyle != SMeterControl.BarStyle && meterBars.Right <= room;
            meterBars.Visible = showBars;
            if (showBars) x = meterBars.Right + Px(12);
            waterfall.Location = new Point(x, meter.Top);
            // Wasserfall und Audio-Scope teilen den Platz 3 : 1 (zusammen höchstens 640 px); zu eng: nur der Wasserfall
            int avail = Math.Min(Px(640), room - x);
            int scw = (avail - Px(12)) / 4;
            bool showScope = showMeter && scw >= Px(70) && avail - Px(12) - scw >= Px(150);
            if (showScope) scope.Width = scw;
            scope.Visible = showScope;
            int scopeRoom = showScope ? scope.Width + Px(12) : 0;
            int wfw = showScope ? avail - scopeRoom : Math.Min(Px(480), avail);
            if (wfw >= Px(150)) waterfall.Width = wfw;
            waterfall.Visible = showMeter && wfw >= Px(150);
            if (showScope) scope.Location = new Point(waterfall.Right + Px(12), meter.Top);
        }

        /// <summary>Zustand des Geräts in der Display-Anzeige zeigen; im FT-991A-Design die Display-Farbe übernehmen.</summary>
        private void ShowRadioStatus(RadioStatus s)
        {
            string modeText = s != null && s.Valid ? MemoryFields.ModeText(s.Mode) : "";
            FilterWidth.Remember(s);
            display.SetStatus(s, modeText);
            if (s != null && s.Valid) { receiverBar.SetFrequency(s.FrequencyHz); receiverBar.SetMode(s.Mode, s.Transmitting); }
            // AM und FM haben mehr NF-Bandbreite: Spektrum, Kurve und Equalizer bis 5 kHz
            waterfall.Transmitting = s != null && s.Transmitting;
            waterfall.MaxHz = modeText.StartsWith("AM") || modeText.StartsWith("FM") || modeText.Contains("C4FM") || modeText == "WFM" || modeText == "DV" || modeText == "DATA-AM" ? 5000 : 3000;
            if (s != null && s.DisplayColor >= 0 && s.DisplayColor != displayColor)
            {
                displayColor = s.DisplayColor;
                if (themeName == "radio") { Theme.Current = Theme.Radio(displayColor); ApplyTheme(); }
                SaveSettings();
            }
        }

        private bool? lastConnOk;
        private string lastConnText;

        /// <summary>Verbindungsanzeige: ok=null → nicht geprüft.</summary>
        private void SetConn(bool? ok, string text)
        {
            lastConnOk = ok; lastConnText = text;
            var t = Theme.Current;
            var st = Stations.Loaded && btnStation.Visible ? Stations.Active : null;
            if (st != null)
            {
                // unter dem Geräteknopf nur die Verbindung: grün = verbunden, rot = nicht verbunden; Einzelheiten im Tooltip
                lblConn.Text = chkSim.Checked ? L.T("Simulation") : st.ConnectionText;
                lblConn.ForeColor = ok == true ? t.Success : t.Danger;
                powerTip.SetToolTip(lblConn, ok == null ? L.T("nicht verbunden") : (text ?? ""));
                PlaceHeader();
                return;
            }
            if (ok == null) { lblConn.Text = L.T("○  nicht geprüft"); lblConn.ForeColor = t.Muted; PlaceHeader(); }
            else
            {
                // dreizeilig und schmal: „FT-991A live“, Port, Baudrate untereinander
                var parts = (text ?? "").Split(new[] { "·" }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0);
                // Der Geräteknopf daneben nennt das Gerät schon: „IC-705 live“ → „live“
                string rigPrefix = RigProfiles.Current.Name + " ";
                if (btnStation.Visible) parts = parts.Select(p => p.StartsWith(rigPrefix, StringComparison.Ordinal) ? p.Substring(rigPrefix.Length) : p);
                lblConn.Text = "●  " + string.Join(btnStation.Visible ? "  ·  " : "\n     ", parts); // mit Geräteknopf darüber einzeilig
                lblConn.ForeColor = ok.Value ? t.Success : t.Danger;
            }
            PlaceHeader();
        }

        // ================================================================ Daten <-> Tabellen

        private void FillEmptyMemoryRows()
        {
            loading = true;
            gridMem.Rows.Clear();
            for (int ch = Ft991a.MemFirst; ch <= Ft991a.MemLast; ch++)
            {
                int i = gridMem.Rows.Add();
                var row = gridMem.Rows[i];
                row.Cells[cCh.Index].Value = Ft991a.ChannelLabel(ch);
                row.Tag = new MemRowInfo();
                SetMemRow(row, null);
            }
            loading = false;
        }

        private void LoadDocument(BackupData data, string source, string file)
        {
            menusIncomplete = data.MenusIncomplete; memoriesIncomplete = data.MemoriesIncomplete; quickRead = data.QuickRead; menuGaps = data.MenuGaps;
            // Ohne Kanäle (nur Menüs gelesen oder geöffnet) bleibt der gemerkte Stand mit seiner Zeitangabe stehen
            if (data.Memories.Count > 0 || !livePage.ShowsRemembered) livePage.SetMemories(data.Memories.Select(MemItem.From));
            if (rigView != null)
            {
                rigView.Show(data);
                currentFile = file; sourceText = source; createdText = data.Created; dirty = false;
                UpdateUi();
                return;
            }
            loading = true;
            var byChannel = new Dictionary<int, MemoryFields>();
            foreach (var m in data.Memories)
            {
                var f = MemoryFields.Parse(m.Raw);
                if (f != null) byChannel[f.Channel] = f;
            }
            for (int ch = Ft991a.MemFirst; ch <= Ft991a.MemLast; ch++)
            {
                MemoryFields f;
                byChannel.TryGetValue(ch, out f);
                FillMemRow(gridMem.Rows[ch - Ft991a.MemFirst], f);
            }

            gridMenu.Rows.Clear();
            foreach (var key in data.Menus.Keys.OrderBy(k => k)) AddMenuRow(key, data.Menus[key]);
            loading = false;

            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
            currentFile = file;
            sourceText = source;
            createdText = data.Created;
            dirty = false;
            ApplyMemFilter();
            ApplyMenuFilter();
            UpdateUi();
        }

        /// <summary>Kanal vom Gerät bzw. aus der Datei samt Ausgangswert in die Zeile setzen (null = leer).</summary>
        private void FillMemRow(DataGridViewRow row, MemoryFields f)
        {
            var info = new MemRowInfo();
            if (f != null) { info.BaseRaw = f.ToRaw(); info.VfoMem = f.VfoMem; info.Reserved = f.Reserved; info.Fixed = f.Fixed; }
            row.Tag = info;
            SetMemRow(row, f);
        }

        private void AddMenuRow(string key, string value)
        {
            string factory = MenuHelp.Factory(key);
            var row = gridMenu.Rows[gridMenu.Rows.Add(key, MenuNames.Get(key), MenuHelp.Short(key), value, MenuNames.Meaning(key, value), factory.Length > 0 ? factory : L.T("nicht belegt"), value)];
            row.Tag = new MenuRowInfo { Key = key, BaseValue = value };
            if (Ft991a.DefaultSkipMenus.Contains(key))
            {
                row.Cells[mValue.Index].ReadOnly = true;
                row.Cells[mName.Index].Value = MenuNames.Get(key) + L.T("  (nur lesen)");
            }
        }

        // ================================================================ Anzeige während des Lesens

        private Label lblMemHint, lblMenuHint;
        private string memHint, menuHint;
        private BackupFeed feed;
        private BackupFeedUpdate feedState;
        private readonly Timer feedTimer = new Timer { Interval = 200 };
        /// <summary>Kennzeichen des angezeigten Stands: Lesen abgebrochen, Menüpunkte ohne Wert.</summary>
        private bool menusIncomplete, memoriesIncomplete, quickRead;
        private Dictionary<string, MenuGap> menuGaps;

        /// <summary>Aus dem Gerät lesen und jede Zeile sofort zeigen. Bei Abbruch bleibt das Gelesene stehen, gekennzeichnet als unvollständig.</summary>
        private void StartReading(bool menus, bool mems, List<int> groups = null)
        {
            BackupData result = null;
            var before = BuildDocument(new List<string>());
            var service = Backups();
            var req = new BackupRequest { Menus = menus, Memories = mems, Groups = groups };
            var f = new BackupFeed();
            RunRadio("Lesen", radio =>
            {
                Ui(() => { feed = f; feedState = new BackupFeedUpdate(); feedTimer.Start(); });
                result = service.Read(radio, req, f).Data;
            }, () =>
            {
                EndFeed();
                if (result == null) return;
                WarnIncomplete(result);
                if (mems && rigView != null) RememberDeviceMemories(result.NoAnswer == 0 && !result.MemoriesIncomplete ? result : null);
                if (mems) { livePage.SetMemories(new MemItem[0]); RememberChannels(result); }
                if (!menus) result.KeepMenus(before);
                if (!mems) result.KeepMemories(before);
                LoadDocument(result, "Gerät", null);
                dirty = !result.Incomplete;
                UpdateUi();
                Log(mems && result.QuickRead ? L.T("Bekannte Gruppen gelesen. Kanäle in anderen Gruppen und Sicherungen: bitte vollständig lesen.") : L.T("Daten aus dem Gerät übernommen. Mit „Speichern“ als Datei sichern."));
            }, false, () =>
            {
                EndFeed();
                var part = f.Partial(before);
                if (part == null) return; // vor dem ersten Eintrag gescheitert: Die Tabellen sind unverändert
                LoadDocument(part, "Gerät", null);
                if (part.Memories.Count == 0) ShowLastChannels(); // abgebrochen, bevor ein Kanal gelesen war
                dirty = !part.Incomplete;
                UpdateUi();
                if (part.Incomplete && !part.QuickRead) Log(L.F("Lesen nicht beendet: {0} Menüpunkte und {1} Kanäle stehen in den Tabellen. Der Stand ist unvollständig und lässt sich nicht speichern oder zurückschreiben.", part.Menus.Count, part.Memories.Count));
            });
        }

        /// <summary>Gelesene Kanäle für den nächsten Programmstart merken (nicht aus der Simulation, nicht nach einem Abbruch).</summary>
        private void RememberChannels(BackupData data)
        {
            var st = Stations.Loaded ? Stations.Active : null;
            var last = st == null || chkSim.Checked || data == null ? null : LastChannels.From(data, RigProfiles.Current, data.QuickRead ? KnownChannels() : null);
            if (last == null) return;
            try { last.Save(LastChannels.FileFor(st.Id)); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { Log(L.F("Die Kanäle ließen sich nicht für den nächsten Start merken: {0}", ex.Message)); return; }
            if (livePage.ShowsRemembered) livePage.ShowRemembered(last);
        }

        /// <summary>Zuletzt gelesene Kanäle des aktiven Geräts; null = keine oder Simulation.</summary>
        private LastChannels KnownChannels()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            return st == null || chkSim.Checked ? null : LastChannels.Load(LastChannels.FileFor(st.Id), RigProfiles.Current);
        }

        /// <summary>Haltewahl und übersprungene Kanäle gehören zum Gerät.</summary>
        private void UseScanSettings() { livePage.UseScanSettings(new ScanSettings(Stations.Loaded && Stations.Active != null ? ScanSettings.FileFor(Stations.ActiveId) : null)); }

        /// <summary>Zuletzt gelesene Kanäle des aktiven Geräts in der Liste im Live-Betrieb zeigen. Die Tabellen bleiben leer.</summary>
        private void ShowLastChannels()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            UseScanSettings();
            if (st != null) livePage.ShowRemembered(LastChannels.Load(LastChannels.FileFor(st.Id), RigProfiles.Current));
        }

        /// <summary>Nach dem Schreiben in das Gerät: gemerkten Stand nachführen, wenn alle Kanäle angekommen sind.</summary>
        private void RememberWritten(BackupResult r, BackupData written)
        {
            if (r != null && r.Memories != null && r.Memories.Failed == 0) RememberChannels(LastChannels.AfterWrite(r.Data, written));
        }

        private void EndFeed() { feedTimer.Stop(); feed = null; feedState = null; }

        /// <summary>Neu Gelesenes in die Tabellen übernehmen (gebündelt, 5× je Sekunde). Ein Bereich wird erst geleert, wenn er an der Reihe ist.</summary>
        private void PumpFeed()
        {
            if (feed == null) return;
            var old = feedState;
            var u = feedState = feed.Take();
            bool menusBegin = !old.MenusStarted && u.MenusStarted, memsBegin = !old.MemoriesStarted && u.MemoriesStarted;
            if (menusBegin) { menuGaps = new Dictionary<string, MenuGap>(); menusIncomplete = false; }
            if (memsBegin) memoriesIncomplete = quickRead = false;
            foreach (var g in u.Gaps) menuGaps[g.Key] = g.Value;
            if (memsBegin) livePage.SetMemories(new MemItem[0]);
            if (u.Memories.Count > 0) livePage.AddMemories(u.Memories.Select(MemItem.From));
            if (rigView != null)
            {
                if (menusBegin) rigView.ClearMenus();
                if (memsBegin) rigView.ClearMemories();
                rigView.Append(u);
            }
            else
            {
                loading = true;
                if (menusBegin) gridMenu.Rows.Clear();
                if (memsBegin) foreach (DataGridViewRow r in gridMem.Rows) FillMemRow(r, null);
                foreach (var m in u.Menus) AddMenuRow(m.Key, m.Value);
                var rows = new List<DataGridViewRow>();
                foreach (var m in u.Memories)
                {
                    var f = MemoryFields.Parse(m.Raw);
                    if (f == null || f.Channel < Ft991a.MemFirst || f.Channel > Ft991a.MemLast) continue;
                    var row = gridMem.Rows[f.Channel - Ft991a.MemFirst];
                    FillMemRow(row, f); rows.Add(row);
                }
                loading = false;
                foreach (DataGridViewRow row in memsBegin ? gridMem.Rows.Cast<DataGridViewRow>() : rows) UpdateMemRowState(row);
                if ((memsBegin || rows.Count > 0) && (chkOnlyUsed.Checked || txtMemSearch.Text.Length > 0)) ApplyMemFilter();
                if (menusBegin || u.Menus.Count > 0)
                {
                    if (chkOnlyChanged.Checked || txtMenuSearch.Text.Length > 0 || menuGroups.Filtering) ApplyMenuFilter();
                    else menuGroups.ShowCounts(gridMenu.Rows.Cast<DataGridViewRow>().Select(MenuKey).ToList(), gridMenu.Rows.Count > 0);
                }
            }
            UpdateUi();
        }

        /// <summary>Zeile neben dem Suchfeld: Fortschritt beim Lesen, danach Lücken bzw. Abbruch, sonst der übliche Hinweis.</summary>
        private void UpdateHints()
        {
            if (lblMemHint == null || lblMenuHint == null) return;
            var s = feedState;
            string mem = memHint, menu = menuHint;
            bool warnMem = false, warnMenu = false;
            string broken = L.T("Unvollständig: Lesen abgebrochen   ·   Speichern und Zurückschreiben gesperrt, bitte neu lesen");
            if (quickRead) mem = L.T("Schnell gelesen: nur die bekannten Gruppen   ·   Speichern und Zurückschreiben erst nach vollständigem Lesen");
            else if (memoriesIncomplete) { mem = broken; warnMem = true; }
            if (menusIncomplete) { menu = broken; warnMenu = true; }
            else if (menuGaps != null)
            {
                var gaps = rigView != null ? RigDataView.ListedGaps(RigProfiles.Current, new BackupData { MenuGaps = menuGaps }) : menuGaps;
                int refused = gaps.Values.Count(g => g == MenuGap.Refused), other = gaps.Count - refused;
                if (other > 0 || (refused > 0 && rigView != null)) // FT-991A: abgelehnte Nummern sind normal, dort bleibt der Hinweis zum Bearbeiten
                {
                    menu = L.F("{0} Menüpunkte gelesen", rigView != null ? rigView.MenuCount : gridMenu.Rows.Count)
                        + (refused > 0 ? "   ·   " + L.F("{0} gibt es in diesem Gerät nicht", refused) : "") + (other > 0 ? "   ·   " + L.F("{0} ohne Antwort", other) : "");
                    warnMenu = other > 0;
                }
            }
            if (s != null)
            {
                bool inMems = s.MemoryTotal > 0, inMenus = s.MenuTotal > 0 && !inMems;
                string menuStep = L.F("Lese Menü-Einstellungen: {0} von {1} abgefragt", s.MenuDone, s.MenuTotal);
                if (inMenus) { menu = menuStep; mem = menuStep; warnMenu = warnMem = false; }
                if (inMems) { mem = L.F("Lese Speicherkanäle: {0} von {1} Plätzen abgefragt, {2} belegt", s.MemoryDone, s.MemoryTotal, s.MemoryCount); warnMem = false; }
            }
            SetHint(lblMemHint, mem, warnMem); SetHint(lblMenuHint, menu, warnMenu);
        }

        private static void SetHint(Label l, string text, bool warn)
        {
            if (l.Text != text) l.Text = text;
            l.ForeColor = warn ? Theme.Current.Warn : Theme.Current.Muted;
        }

        private void SetMemRow(DataGridViewRow row, MemoryFields f)
        {
            var c = row.Cells;
            if (f == null)
            {
                c[cFreq.Index].Value = null; c[cMode.Index].Value = null; c[cName.Index].Value = null;
                c[cShift.Index].Value = null; c[cTone.Index].Value = null; c[cClar.Index].Value = null;
                c[cRxClar.Index].Value = false; c[cTxClar.Index].Value = false;
                return;
            }
            c[cFreq.Index].Value = FormatMHz(f.FrequencyHz);
            string mode = MemoryFields.ModeText(f.Mode);
            if (!cMode.Items.Contains(mode)) cMode.Items.Add(mode);
            c[cMode.Index].Value = mode;
            c[cName.Index].Value = f.Name;
            c[cShift.Index].Value = MemoryFields.ShiftTexts[Math.Max(0, Math.Min(2, f.Shift - '0'))];
            c[cTone.Index].Value = MemoryFields.ToneTexts[Math.Max(0, Math.Min(4, f.ToneMode - '0'))];
            c[cClar.Index].Value = f.ClarifierHz.ToString("+0;-0;0");
            c[cRxClar.Index].Value = f.RxClarifier;
            c[cTxClar.Index].Value = f.TxClarifier;
        }

        /// <summary>Liest eine Zeile der Kanaltabelle. Liefert null für leere Kanäle; Fehler in 'error'.</summary>
        private MemoryFields ReadMemRow(DataGridViewRow row, out string error)
        {
            error = null;
            var c = row.Cells;
            var info = (MemRowInfo)row.Tag;
            string freqText = Convert.ToString(c[cFreq.Index].Value).Trim();
            if (freqText.Length == 0) return null;

            var f = new MemoryFields { Channel = row.Index + Ft991a.MemFirst, VfoMem = info.VfoMem, Reserved = info.Reserved, Fixed = info.Fixed };
            long hz;
            if (!TryParseMHz(freqText, out hz)) { error = L.T("Frequenz nicht lesbar (Beispiel: 145,500)"); return f; }
            f.FrequencyHz = hz;
            f.Mode = MemoryFields.ModeCode(Convert.ToString(c[cMode.Index].Value));
            f.Name = Convert.ToString(c[cName.Index].Value);
            f.Shift = (char)('0' + Math.Max(0, Array.IndexOf(MemoryFields.ShiftTexts, Convert.ToString(c[cShift.Index].Value))));
            f.ToneMode = (char)('0' + Math.Max(0, Array.IndexOf(MemoryFields.ToneTexts, Convert.ToString(c[cTone.Index].Value))));
            int clar;
            string clarText = Convert.ToString(c[cClar.Index].Value).Trim();
            if (clarText.Length == 0) clarText = "0";
            if (!int.TryParse(clarText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out clar)) { error = L.T("Clarifier: ganze Zahl in Hz"); return f; }
            f.ClarifierHz = clar;
            f.RxClarifier = Equals(c[cRxClar.Index].Value, true);
            f.TxClarifier = Equals(c[cTxClar.Index].Value, true);
            error = f.Validate();
            return f;
        }

        private void MemCellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0) return;
            var row = gridMem.Rows[e.RowIndex];
            if (e.ColumnIndex == cFreq.Index)
            {
                string text = Convert.ToString(row.Cells[cFreq.Index].Value).Trim();
                long hz;
                if (text.Length > 0 && TryParseMHz(text, out hz))
                {
                    loading = true;
                    row.Cells[cFreq.Index].Value = FormatMHz(hz);
                    if (row.Cells[cMode.Index].Value == null) row.Cells[cMode.Index].Value = MemoryFields.ModeText(MemoryFields.DefaultMode(hz));
                    if (row.Cells[cShift.Index].Value == null) row.Cells[cShift.Index].Value = MemoryFields.ShiftTexts[0];
                    if (row.Cells[cTone.Index].Value == null) row.Cells[cTone.Index].Value = MemoryFields.ToneTexts[0];
                    if (row.Cells[cClar.Index].Value == null) row.Cells[cClar.Index].Value = "0";
                    loading = false;
                }
                else if (text.Length == 0) { loading = true; SetMemRow(row, null); loading = false; }
            }
            dirty = true;
            UpdateMemRowState(row);
            UpdateUi();
        }

        private void UpdateMemRowState(DataGridViewRow row)
        {
            var t = Theme.Current;
            var info = (MemRowInfo)row.Tag;
            string err;
            var f = ReadMemRow(row, out err);
            info.Error = err;
            string raw = f == null || err != null ? null : f.ToRaw();
            bool changed = err != null || raw != info.BaseRaw;
            row.DefaultCellStyle.BackColor = err != null ? t.Error : changed ? t.Changed : Color.Empty;
            row.Cells[cCh.Index].Style.ForeColor = f == null ? t.Muted : Color.Empty;
        }

        private void MenuCellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0) return;
            dirty = true;
            UpdateMenuRowState(gridMenu.Rows[e.RowIndex]);
            UpdateUi();
        }

        private void UpdateMenuRowState(DataGridViewRow row)
        {
            var t = Theme.Current;
            var info = (MenuRowInfo)row.Tag;
            string val = Convert.ToString(row.Cells[mValue.Index].Value);
            info.Error = null;
            if (val.Length != info.BaseValue.Length)
                info.Error = L.F("Der Wert muss {0} Zeichen lang sein (wie ursprünglich).", info.BaseValue.Length);
            else if (info.BaseValue.All(char.IsDigit) && !val.All(char.IsDigit))
                info.Error = L.T("Nur Ziffern erlaubt.");
            else if (val.IndexOf(';') >= 0)
                info.Error = L.T("Das Zeichen ; ist nicht erlaubt.");
            row.DefaultCellStyle.BackColor = info.Error != null ? t.Error : val != info.BaseValue ? t.Changed : Color.Empty;
            string meaning = MenuNames.Meaning(info.Key, val);
            if (!Equals(row.Cells[mMeaning.Index].Value, meaning))
            {
                bool l = loading; loading = true;
                row.Cells[mMeaning.Index].Value = meaning;
                loading = l;
            }
        }

        private BackupData BuildDocument(List<string> errors)
        {
            if (rigView != null) return rigView.Data ?? new BackupData { RadioId = RigProfiles.Current.Id };
            var data = new BackupData
            {
                Created = createdText ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                RadioId = Ft991a.Ft991aId, MenusIncomplete = menusIncomplete, MemoriesIncomplete = memoriesIncomplete, MenuGaps = menuGaps
            };
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                var info = (MenuRowInfo)row.Tag;
                if (info.Error != null) errors.Add(L.T("Menü ") + info.Key + ": " + info.Error);
                else data.Menus[info.Key] = Convert.ToString(row.Cells[mValue.Index].Value);
            }
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string err;
                var f = ReadMemRow(row, out err);
                if (f == null) continue;
                if (err != null) { errors.Add(L.T("Kanal ") + Ft991a.ChannelLabel(f.Channel) + ": " + err); continue; }
                data.Memories.Add(Ft991a.Decode(f.ToRaw()));
            }
            return data;
        }

        private void AcceptAsBaseline()
        {
            loading = true;
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string err;
                var f = ReadMemRow(row, out err);
                if (err == null) ((MemRowInfo)row.Tag).BaseRaw = f == null ? null : f.ToRaw();
            }
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                var info = (MenuRowInfo)row.Tag;
                if (info.Error == null)
                {
                    info.BaseValue = Convert.ToString(row.Cells[mValue.Index].Value);
                    row.Cells[mOrig.Index].Value = info.BaseValue;
                }
            }
            loading = false;
            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
        }

        // ================================================================ Kontextmenü Kanäle

        private List<DataGridViewRow> SelectedMemRows()
        {
            var rows = gridMem.SelectedRows.Cast<DataGridViewRow>().ToList();
            if (rows.Count == 0 && gridMem.CurrentRow != null) rows.Add(gridMem.CurrentRow);
            return rows.OrderBy(r => r.Index).ToList();
        }

        private void CopyChannel()
        {
            var rows = SelectedMemRows();
            if (rows.Count == 0) return;
            string err;
            copied = ReadMemRow(rows[0], out err);
            Log(copied == null ? L.T("Kanal ist leer – nichts kopiert.") : L.F("Kanal {0} kopiert.", rows[0].Cells[cCh.Index].Value));
        }

        private void PasteChannel()
        {
            if (copied == null) { Log(L.T("Zuerst einen belegten Kanal kopieren.")); return; }
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, copied);
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            dirty = true;
            UpdateUi();
        }

        private void ClearChannels()
        {
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, null);
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            dirty = true;
            UpdateUi();
        }

        private void RevertMemRows()
        {
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, MemoryFields.Parse(((MemRowInfo)row.Tag).BaseRaw));
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            UpdateUi();
        }

        // ================================================================ Filter

        private void ApplyMemFilter()
        {
            if (rigView != null) { rigView.FilterMemories(txtMemSearch.Text); return; }
            string q = txtMemSearch.Text.Trim().ToLowerInvariant();
            gridMem.CurrentCell = null;
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string freq = Convert.ToString(row.Cells[cFreq.Index].Value);
                bool used = freq.Length > 0 || row.DefaultCellStyle.BackColor != Color.Empty;
                string text = (Convert.ToString(row.Cells[cCh.Index].Value) + " " + freq + " " + Convert.ToString(row.Cells[cName.Index].Value) + " " +
                               Convert.ToString(row.Cells[cMode.Index].Value)).ToLowerInvariant();
                row.Visible = (!chkOnlyUsed.Checked || used) && (q.Length == 0 || text.Contains(q));
            }
        }

        private void ApplyMenuFilter()
        {
            if (rigView != null) { rigView.FilterChanged(chkOnlyChanged.Checked); rigView.FilterMenus(txtMenuSearch.Text); return; }
            string q = txtMenuSearch.Text;
            menuGroups.Search(!string.IsNullOrWhiteSpace(q));
            var hits = new List<string>();
            gridMenu.CurrentCell = null;
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                string text = string.Join(" ", new[] { mNr, mName, mHelp, mMeaning }.Select(c => Convert.ToString(row.Cells[c.Index].Value)));
                bool changed = row.DefaultCellStyle.BackColor != Color.Empty, hit = (!chkOnlyChanged.Checked || changed) && RigDataView.Matches(text, q);
                if (hit) hits.Add(MenuKey(row));
                row.Visible = hit && menuGroups.Shows(MenuKey(row));
            }
            menuGroups.ShowCounts(hits, gridMenu.Rows.Count > 0);
            ShowMenuDetail();
        }

        private string MenuKey(DataGridViewRow row) { return Convert.ToString(row.Cells[mNr.Index].Value); }

        // ================================================================ Dateien

        private bool ConfirmDiscard()
        {
            if (!dirty) return true;
            var r = MessageBox.Show(this, L.T("Es gibt ungespeicherte Änderungen. Jetzt speichern?"), L.T("Ungespeicherte Änderungen"),
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(false);
            return true;
        }

        private void OpenFileDialogAndLoad()
        {
            if (busy || !ConfirmDiscard()) return;
            using (var dlg = new OpenFileDialog { Filter = BackupFileStore.OpenFilter(RigProfiles.Current), InitialDirectory = DefaultFolder })
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
        }

        private void OpenFile(string file)
        {
            try
            {
                var data = backupFiles.Load(file);
                if (rigView != null)
                {
                    if (data.RadioId != RigProfiles.Current.Id)
                        throw new InvalidDataException(L.F("Die Datei ist eine Sicherung von „{0}“, gewählt ist {1}.", BackupFileStore.RigNameOf(data), RigProfiles.Current.Name));
                }
                else if (data.RadioId != null && RigProfiles.ById(data.RadioId) != null && RigProfiles.ById(data.RadioId) != RigProfiles.Ft991a)
                    throw new InvalidDataException(L.F("Das ist eine Sicherung von „{0}“. Sie wird mit „Ins Gerät schreiben“ zurückgespielt (Gerät {0} wählen); die Tabellen zeigen nur FT-991A-Daten.", data.RadioId));
                int lost = rigView == null ? data.Memories.Count(m => !Ft991a.IsKnown(m)) : 0;
                LoadDocument(data, "Datei", lost > 0 ? null : file); // ohne Dateinamen: „Speichern“ fragt und ersetzt die Datei nicht durch die gekürzte Fassung
                if (lost > 0)
                {
                    string text = L.F("{0} Kanäle der Datei lassen sich nicht lesen und fehlen in der Tabelle. Damit nichts verloren geht, bleibt die Datei unverändert; „Speichern“ fragt nach einem neuen Namen.", lost);
                    Log("⚠ " + text);
                    MessageBox.Show(this, text, Path.GetFileName(file), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                Log(L.F("Geöffnet: {0} ({1} Menüpunkte, {2} Kanäle)", file, data.Menus.Count, data.Memories.Count));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.T("Datei kann nicht geöffnet werden"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool Save(bool askName)
        {
            if (busy) return false;
            gridMem.EndEdit(); gridMenu.EndEdit();
            var errors = new List<string>();
            var data = BuildDocument(errors);
            if (errors.Count > 0) { ShowErrors(errors, L.T("Speichern nicht möglich")); return false; }
            if (rigView != null && data.Menus.Count == 0 && data.Memories.Count == 0) { MessageBox.Show(this, L.T("Es sind keine Daten geladen.")); return false; }

            if (data.Incomplete) { ShowIncomplete(data); return false; }

            string file = currentFile;
            if (askName || file == null)
            {
                using (var dlg = new SaveFileDialog
                {
                    Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = DefaultFolder,
                    FileName = currentFile != null ? Path.GetFileName(currentFile) : RigProfiles.Current.Name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".json"
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    file = dlg.FileName;
                }
            }
            try
            {
                if (rigView == null) data.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture); // sonst: Zeitpunkt des Lesens
                backupFiles.Save(data, file);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.T("Fehler beim Speichern"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            currentFile = file;
            createdText = data.Created;
            sourceText = "Datei";
            dirty = false;
            AcceptAsBaseline();
            UpdateUi();
            Log(L.T("Gespeichert: ") + file);
            return true;
        }

        private void ExportCsv()
        {
            gridMem.EndEdit(); gridMenu.EndEdit();
            var errors = new List<string>();
            var data = BuildDocument(errors);
            if (errors.Count > 0) { ShowErrors(errors, L.T("Speichern nicht möglich")); return; } // sonst fehlten diese Kanäle in der Liste
            using (var dlg = new SaveFileDialog
            {
                Filter = L.T("CSV für Excel (*.csv)|*.csv"), InitialDirectory = DefaultFolder,
                FileName = currentFile != null ? Path.GetFileNameWithoutExtension(currentFile) + ".csv" : RigProfiles.Current.Name + (data.MemoriesIncomplete ? L.T("_Kanalliste_unvollständig") : "_Kanalliste") + ".csv"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { backupFiles.SaveCsv(data, dlg.FileName); }
                catch (Exception ex) when (SafeFile.IsFileError(ex)) // meist ist die Datei noch in Excel offen
                {
                    MessageBox.Show(this, ex.Message, L.T("Fehler beim Speichern"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Log(L.T("Kanalliste exportiert: ") + dlg.FileName);
            }
        }

        private void ShowIncomplete(BackupData data)
        {
            MessageBox.Show(this, data.IncompleteText, L.T("Unvollständig gelesen"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ShowErrors(List<string> errors, string title)
        {
            MessageBox.Show(this, L.T("Bitte zuerst die rot markierten Einträge korrigieren:\n\n") +
                string.Join("\n", errors.Take(15)) + (errors.Count > 15 ? "\n…" : ""), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static string DefaultFolder
        {
            get
            {
                string d = AppPaths.Documents;
                try { Directory.CreateDirectory(d); }
                catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // Dokumente nicht erreichbar: Der Dialog öffnet woanders, das Speichern selbst meldet den Fehler
                return d;
            }
        }

        // ================================================================ Funkgerät

        /// <summary>Sicherungsdateien (Dokumente\TRX-Manager, Vorab-Sicherungen unter „Automatisch“).</summary>
        private readonly BackupFileStore backupFiles = new BackupFileStore(() => DefaultFolder);

        /// <summary>Lesen/Schreiben für das aktive Gerät (läuft als exklusive Operation über RunRadio).</summary>
        private BackupService Backups() { return new BackupService(RigProfiles.Current, backupFiles, Log, SetProgress); }

        /// <summary>
        /// Icom/Kenwood: aus dem Gerät lesen und in den Reitern anzeigen (nur Anzeige); „Speichern“ legt die Sicherung als Datei ab.
        /// Vorgewählt ist, was zum offenen Reiter gehört: Alle Speicherkanäle eines IC-705/IC-7110 (über 10 000) dauern deutlich länger als die Menüs.
        /// </summary>
        private void ReadFromIcom()
        {
            if (!ConfirmDiscard()) return;
            if (!RigProfiles.Current.SupportsBackup) { Log(RigProfiles.Current.MemoriesUnavailableText); return; }
            bool menus, mems, noMenus = rigView.MenusUnavailable != null;
            // „Schnell lesen“: Welche Gruppen belegt sind, verrät das Gerät nicht, nur der letzte Stand
            var known = RigProfiles.Current is IcomProfile { HasMemoryGroups: true } ? KnownChannels() : null;
            string quick = known == null || known.Groups.Count is 0 or 100 ? null
                : L.F("Schnell lesen: nur die {0} Gruppen, in denen schon etwas stand ({1} statt 10 004 Plätze). Kanäle in neuen Gruppen fehlen dann. Für eine Sicherung ausschalten. Zuletzt vollständig: {2}",
                    known.Groups.Count, known.Groups.Count * 100 + 4, LastChannels.Date(known.FullRead.Length > 0 ? known.FullRead : known.Read));
            if (!AskAreas(L.T("Aus Gerät lesen"), L.F("Was soll aus dem Gerät {0} gelesen werden?\nAlle Speicherkanäle zu lesen kann mehrere Minuten dauern.", RigProfiles.Current.Name),
                          "Lesen", out menus, out mems, noMenus ? 0 : -1, -1, currentPage != 3, currentPage == 3 || noMenus, quick)) return;
            StartReading(menus, mems, mems && askedQuick ? known.Groups : null);
        }

        // ---------------------------------------------------------------- Speicherkanäle zwischen Geräten übertragen

        /// <summary>Zuletzt vollständig gelesene Kanäle des verbundenen Geräts (spart dem Assistenten das erneute Lesen); null = keine.</summary>
        private BackupData deviceMemories;
        /// <summary>Verbindung, über die deviceMemories gelesen wurde: gilt nie für ein anderes Gerät oder die Simulation.</summary>
        private string deviceMemoriesFrom;

        private string ConnectionKey()
        {
            var p = cbPort.SelectedItem as PortItem;
            return string.Join("|", chkSim.Checked, p == null ? "" : p.Name, Stations.ActiveId, txtCiv.Text);
        }

        private void RememberDeviceMemories(BackupData data) { deviceMemories = data; deviceMemoriesFrom = ConnectionKey(); }

        /// <summary>Merker für den Neustart beim Gerätewechsel: Datei, mit der der Assistent am Zielgerät weitermacht.</summary>
        private static string TransferNote { get { return AppPaths.DataFile("uebertragung.txt"); } }

        /// <summary>Assistent am Zielgerät: Kanäle aus der Sicherung eines anderen Geräts übernehmen.</summary>
        private void TransferFromFile(string preselect)
        {
            if (busy) return;
            var host = new MemoryTransferDialog.Host
            {
                Run = (title, work) => RunRadioAsync(title, work), Log = Log, Files = backupFiles, TargetState = deviceMemoriesFrom == ConnectionKey() ? deviceMemories : null,
                Cancel = () => { var c = opController; if (c != null) c.CancelExclusive(); }
            };
            using (var d = new MemoryTransferDialog((IcomProfile)RigProfiles.Current, host, preselect))
            {
                d.ShowDialog(this);
                RememberDeviceMemories(d.TargetState);
                RememberChannels(d.TargetState);
                // Tabelle nachführen, außer der Benutzer sieht sich gerade eine Datei an
                if (!d.Wrote || currentFile != null) return;
                var show = new BackupData { RadioId = deviceMemories.RadioId, Created = deviceMemories.Created, Memories = deviceMemories.Memories };
                show.KeepMenus(rigView.Data);
                LoadDocument(show, "Gerät", null);
                dirty = !show.Incomplete;
                UpdateUi();
            }
        }

        /// <summary>Am Quellgerät: Kanäle lesen (falls noch nicht geschehen), sichern und zum Zielgerät wechseln.</summary>
        private async void TransferToOtherRig()
        {
            if (busy) return;
            if (rigView.Data == null || rigView.Data.Memories.Count == 0 || rigView.Data.Incomplete)
            {
                if (MessageBox.Show(this, L.F("Zuerst werden die Speicherkanäle des {0} gelesen und gesichert. Das kann mehrere Minuten dauern. Jetzt lesen?", RigProfiles.Current.Name),
                        btnTransfer.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                BackupData read = null;
                var service = Backups();
                if (!await RunRadioAsync("Lesen", radio => { read = service.Read(radio, new BackupRequest { Memories = true }).Data; }) || read == null) return;
                WarnIncomplete(read);
                RememberChannels(read);
                if (read.Memories.Count == 0) { MessageBox.Show(this, L.T("Das Gerät hat keine belegten Speicherkanäle."), btnTransfer.Text); return; }
                if (rigView.Data != null && !rigView.Data.MenusIncomplete) read.KeepMenus(rigView.Data); // Unvollständiges ließe sich nicht sichern
                LoadDocument(read, "Gerät", null);
                dirty = true;
                UpdateUi();
            }
            string file = currentFile;
            if (file == null || dirty)
            {
                file = Path.Combine(DefaultFolder, RigProfiles.Current.Name + "_" + L.T("Kanäle") + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".json");
                try { backupFiles.Save(rigView.Data, file); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("Fehler beim Speichern"), MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                currentFile = file; dirty = false;
                UpdateUi();
                Log(L.T("Gespeichert: ") + file);
            }
            int n = rigView.Data.Memories.Count;
            var targets = Stations.Loaded ? Stations.All.Where(x => MemoryTransfer.IsTarget(x.Rig)).ToList() : new List<Station>();
            bool openElsewhere = targets.Count == 1 && RadioLock.Own.InUseElsewhere(targets[0]); // dort weitermachen statt hier umzuschalten
            if (targets.Count != 1 || openElsewhere)
            {
                MessageBox.Show(this, L.F("{0} Kanäle sind gesichert. Wechsle jetzt zum IC-7110 und klicke dort im Reiter Speicherkanäle auf „Von anderem Gerät übernehmen …“.", n), btnTransfer.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (openElsewhere) RadioLock.Own.ShowOther(targets[0]);
                return;
            }
            if (MessageBox.Show(this, L.F("{0} Kanäle sind gesichert. Jetzt zum {1} wechseln und dort weitermachen? Das Programm startet dafür neu.", n, targets[0].Title), btnTransfer.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { SafeFile.WriteAllText(TransferNote, file, new System.Text.UTF8Encoding(false)); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // dann geht es dort mit dem Knopf weiter
            SwitchStation(targets[0]);
        }

        /// <summary>Nach dem Wechsel vom Quellgerät: Reiter Speicherkanäle zeigen und den Assistenten mit der Sicherung öffnen.</summary>
        private void ResumeTransfer()
        {
            string file;
            try
            {
                if (!File.Exists(TransferNote)) return;
                file = File.ReadAllText(TransferNote).Trim();
                bool fresh = DateTime.Now - File.GetLastWriteTime(TransferNote) < TimeSpan.FromMinutes(5);
                File.Delete(TransferNote);
                if (!fresh || !File.Exists(file)) return;
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return; }
            if (!MemoryTransfer.IsTarget(RigProfiles.Current)) return;
            ShowPage(3);
            TransferFromFile(file);
        }

        private void WarnIncomplete(BackupData result)
        {
            if (result.NoAnswer == 0) return;
            string m = L.F("Achtung: {0} Einträge ohne Antwort vom Gerät – die Sicherung ist unvollständig. Bitte erneut lesen.", result.NoAnswer);
            Log(m);
            MessageBox.Show(this, m, L.T("Sicherung unvollständig"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>Icom/Kenwood: Sicherungsdatei auswählen und ins Gerät zurückspielen (vorher automatische Sicherung).</summary>
        private void WriteToIcom()
        {
            BackupData data;
            using (var dlg = new OpenFileDialog { Filter = BackupFileStore.OpenFilter(RigProfiles.Current), InitialDirectory = DefaultFolder })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { data = backupFiles.Load(dlg.FileName); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("Datei kann nicht geöffnet werden"), MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            }
            if (data.RadioId != RigProfiles.Current.Id)
            {
                MessageBox.Show(this, L.F("Die Datei ist eine Sicherung von „{0}“, gewählt ist {1}.", BackupFileStore.RigNameOf(data), RigProfiles.Current.Name), L.T("Anderes Gerät"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool menus, mems;
            if (!AskAreas(L.T("Ins Gerät schreiben"),
                    RigProfiles.Brand(L.T("Was soll in den FT-991A geschrieben werden?\n\nVorher wird der aktuelle Gerätezustand automatisch gesichert (Dokumente\\TRX-Manager\\Automatisch). Geschrieben werden nur Werte, die sich im Gerät unterscheiden.")),
                    "Schreiben", out menus, out mems, data.Menus.Count, data.Memories.Count)) return;
            var service = Backups();
            var req = new BackupRequest { Menus = menus, Memories = mems, Data = data };
            BackupResult written = null;
            RunRadio("Schreiben", radio => written = service.Write(radio, req, null), () => RememberWritten(written, data));
        }

        private void ReadFromRadio()
        {
            if (busy) return;
            if (RigProfiles.Current.Protocol != RigProtocol.YaesuCat) { ReadFromIcom(); return; }
            if (!ConfirmDiscard()) return;
            bool menus, mems;
            if (!AskAreas(L.T("Aus Gerät lesen"), L.T("Was soll aus dem FT-991A gelesen werden?\nDauer: etwa 1–2 Minuten."),
                          "Lesen", out menus, out mems)) return;
            StartReading(menus, mems);
        }

        private void WriteToRadio()
        {
            if (busy) return;
            if (RigProfiles.Current.Protocol != RigProtocol.YaesuCat) { WriteToIcom(); return; }
            gridMem.EndEdit(); gridMenu.EndEdit();
            var errors = new List<string>();
            var data = BuildDocument(errors);
            if (errors.Count > 0) { ShowErrors(errors, L.T("Schreiben nicht möglich")); return; }
            if (data.Incomplete) { ShowIncomplete(data); return; }
            if (data.Menus.Count == 0 && data.Memories.Count == 0) { MessageBox.Show(this, L.T("Es sind keine Daten geladen.")); return; }

            bool menus, mems;
            if (!AskAreas(L.T("Ins Gerät schreiben"),
                    L.T("Was soll in den FT-991A geschrieben werden?\n\nVorher wird der aktuelle Gerätezustand automatisch gesichert (Dokumente\\TRX-Manager\\Automatisch). Geschrieben werden nur Werte, die sich im Gerät unterscheiden."),
                    "Schreiben", out menus, out mems, data.Menus.Count, data.Memories.Count)) return;

            int cleared = gridMem.Rows.Cast<DataGridViewRow>().Count(r =>
            {
                string er; return ReadMemRow(r, out er) == null && ((MemRowInfo)r.Tag).BaseRaw != null;
            });
            if (mems && cleared > 0)
                Log(L.F("Hinweis: {0} geleerte Kanäle können über CAT nicht gelöscht werden – bitte am Gerät löschen.", cleared));

            var service = Backups();
            var req = new BackupRequest { Menus = menus, Memories = mems, Data = data, SkipMenus = Ft991a.DefaultSkipMenus };
            // anderes Gerät gemeldet: Entscheidung im Fenster (Rückfrage, abbrechbar)
            Func<string, bool> confirmId = id => (bool)Invoke(new Func<bool>(() => MessageBox.Show(this,
                L.F("Das verbundene Gerät meldet ID {0} (FT-991A = 0670). Trotzdem schreiben?", id),
                L.T("Anderes Gerät"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes));
            BackupResult written = null;
            RunRadio("Schreiben", radio => written = service.Write(radio, req, confirmId), () => RememberWritten(written, data));
        }

        /// <summary>Antwort auf die Wahl „Schnell lesen“ im letzten Aufruf von <see cref="AskAreas"/>.</summary>
        private bool askedQuick;

        private bool AskAreas(string title, string text, string okText, out bool menus, out bool mems, int menuCount = -1, int memCount = -1, bool menusOn = true, bool memsOn = true, string quick = null)
        {
            menus = mems = askedQuick = false;
            int quickHeight = quick == null ? 0 : TextRenderer.MeasureText(quick, Font, new Size(Px(392), 0), TextFormatFlags.WordBreak).Height + Px(8), extra = quick == null ? 0 : quickHeight + Px(4);
            var t = Theme.Current;
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(Px(480), Px(240) + extra), Font = Font, ShowInTaskbar = false,
                BackColor = t.Surface, ForeColor = t.Text
            })
            {
                var lbl = new Label { Text = text, Location = new Point(Px(20), Px(18)), Size = new Size(Px(440), Px(84)) };
                var c1 = new CheckBox { Text = L.T("Menü-Einstellungen") + (menuCount >= 0 ? " (" + menuCount + ")" : ""), Checked = menuCount != 0 && menusOn, Enabled = menuCount != 0, Location = new Point(Px(24), Px(108)), AutoSize = true, FlatStyle = FlatStyle.Flat };
                var c2 = new CheckBox { Text = L.T("Speicherkanäle") + (memCount >= 0 ? " (" + memCount + ")" : ""), Checked = memCount != 0 && memsOn, Enabled = memCount != 0, Location = new Point(Px(24), Px(138)), AutoSize = true, FlatStyle = FlatStyle.Flat };
                var c3 = new CheckBox { Text = quick, Checked = quick != null, Visible = quick != null, Enabled = c2.Checked, Location = new Point(Px(44), Px(166)), Size = new Size(Px(416), quickHeight), CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft, FlatStyle = FlatStyle.Flat };
                c2.CheckedChanged += (s, e) => c3.Enabled = c2.Checked;
                foreach (var c in new[] { c1, c2, c3 }) { c.FlatAppearance.BorderColor = t.Border; c.FlatAppearance.CheckedBackColor = t.Accent; }
                var ok = new ModernButton(L.T(okText), okText == "Schreiben" ? ButtonKind.Warn : ButtonKind.Primary) { DialogResult = DialogResult.OK };
                var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
                cancel.Location = new Point(f.ClientSize.Width - cancel.Width - Px(20), Px(188) + extra);
                ok.Location = new Point(cancel.Left - ok.Width - Px(10), Px(188) + extra);
                f.Controls.AddRange(new Control[] { lbl, c1, c2, c3, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                f.HandleCreated += (s, e) => Theme.ApplyTitleBar(f, t.IsDark);
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                menus = c1.Checked; mems = c2.Checked; askedQuick = quick != null && mems && c3.Checked;
                return menus || mems;
            }
        }

        // ================================================================ Update

        private readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer { Interval = 15 * 60 * 1000 };
        private ReleaseInfo announceWhenIdle;
        private string announcedTag = "";

        /// <summary>Neue Version gefunden (beim Start oder bei laufendem Programm): Knopf zeigen und einmal je Version das Update-Fenster öffnen.
        /// Läuft gerade ein Gerätevorgang oder ist das Fenster nicht im Vordergrund, erscheint das Fenster später.</summary>
        private void OnUpdateFound(ReleaseInfo r)
        {
            pendingUpdate = r;
            btnUpdate.Text = L.T("⬆  Update ") + r.Display; btnUpdate.Visible = true;
            if (r.Tag == announcedTag) return;
            announcedTag = r.Tag;
            Log(L.F("Neue Version {0} verfügbar – Knopf „Update“ oben rechts.", r.Display));
            if (busy || !ContainsFocus || OwnedForms.Length > 0) { announceWhenIdle = r; updateTimer.Interval = 60 * 1000; return; }
            ShowUpdate(r);
        }

        /// <summary>Bricht das laufende Herunterladen eines Updates ab; null = es läuft keines.</summary>
        private System.Threading.CancellationTokenSource updateCancel;

        private async void ShowUpdate(ReleaseInfo r)
        {
            updateTimer.Interval = 15 * 60 * 1000;
            pendingUpdate = r;
            btnUpdate.Text = L.T("⬆  Update ") + r.Display; btnUpdate.Visible = true;
            DialogResult res;
            using (var d = new UpdateDialog(r)) res = d.ShowDialog(this);
            if (res == DialogResult.Ignore) { Updater.Skip(r); btnUpdate.Visible = false; return; }
            if (res != DialogResult.Yes) return;
            if (RadioLock.Own.OtherWindows())
            {
                MessageBox.Show(this, L.T("Vor dem Update bitte die anderen Fenster des TRX-Managers schließen und das Update dann noch einmal starten."), L.T("Update verfügbar"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!ConfirmDiscard()) return;
            Log(L.F("Lade Update {0} herunter …", r.Display));
            SetBusy(true);
            bool quit = false;
            string problem = null;
            using (updateCancel = new System.Threading.CancellationTokenSource())
            {
                var cancel = updateCancel.Token;
                try { quit = await Task.Run(() => Updater.DownloadAndRunAsync(r, pct => SetProgress(pct, 100), cancel)); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { problem = ""; Log(L.T("Update abgebrochen.")); }
                catch (Exception ex) { problem = ex.Message; }
                updateCancel = null;
            }
            if (IsDisposed) return;
            SetBusy(false);
            if (quit) { Log(L.T("Setup gestartet – das Programm wird beendet und danach neu gestartet.")); dirty = false; Close(); } // Schließen wartet auf die Freigabe der Verbindung
            else if (!string.IsNullOrEmpty(problem)) { Log(L.T("Update fehlgeschlagen: ") + problem); MessageBox.Show(this, problem, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ================================================================ Live-Betrieb

        private void StartLive()
        {
            if (busy || liveStopping || (live != null && live.Running)) return;
            var pi = cbPort.SelectedItem as PortItem;
            bool simulate = chkSim.Checked;
            if (!simulate && pi != null && pi.IsNetwork && !NetworkReady()) return;
            if (!simulate && pi == null)
            {
                string missing = RigProfiles.Current.Protocol == RigProtocol.YaesuCat ? L.T("Live-Betrieb: kein COM-Port gefunden – ist der FT-991A per USB angeschlossen und eingeschaltet?")
                    : L.F("Live-Betrieb: kein COM-Port gefunden – ist das {0} per USB angeschlossen und eingeschaltet?", RigProfiles.Current.Name);
                Log(missing);
                livePage.SetLive(false, missing); // das Protokoll ist meist zugeklappt
                return;
            }
            if (!ClaimRadio()) return;
            var opts = ConnectionSnapshot();
            LiveController lc = null;
            lc = new LiveController(ct =>
            {
                var c = connections.Open(opts, true, ct);
                if (opts.Simulate) return c.Transport;
                int used = c.UsedBaud;
                // nur, solange diese Sitzung noch die aktuelle ist (nicht nach Stop oder Wechsel)
                if (used != opts.Baud) Ui(() => { if (IsCurrentLive(lc)) { cbBaud.SelectedIndex = cbBaud.Items.IndexOf(used.ToString()); SaveSettings(); } });
                string text = opts.Rig.LiveText + (opts.NetworkText ?? opts.Port + "  ·  " + used + L.T(" Bd"));
                Ui(() => { if (IsCurrentLive(lc)) { liveConnText = text; SetConn(true, text); } });
                return c.Transport;
            }, Log, opts.Rig);
            if (!opts.Simulate) lc.Release = OpenRelease();
            if (!opts.Simulate) lc.MenuChanges = OpenMenuChanges(); // Simulation: nur im Speicher
            if (!opts.Simulate) lc.Filters = rig.SavedFilters = OpenFilters();
            if (!opts.Simulate) lc.EdgeNumbers = new ScopeEdgeNumbers(AppPaths.WindowFile("scope-grenzen.txt"), RigProfiles.Current.Id);
            lc.FilterChanged += r => Ui(() => { if (IsCurrentLive(lc)) rig.OnFilter(r); });
            lc.ScanChanged += r => Ui(() => { if (IsCurrentLive(lc)) livePage.ShowScan(r); });
            lc.TxBandChanged += r => Ui(() => { if (IsCurrentLive(lc)) rig.OnTxBand(r); });
            lc.SatTxFailed += text => Ui(() => { if (IsCurrentLive(lc)) rig.OnSatTxFailed(text); });
            live = lc;
            if (liveSubscription != null) liveSubscription.Dispose(); // Handler der abgelösten Sitzung lösen
            liveSubscription = BindLive(live, simulate);
            livePage.Controller = live;
            liveOk = null; // bis zur ersten Antwort
            live.Start();
            UpdatePowerButton();
            if (!waterfall.UserOff) waterfall.Start();
        }

        // ================================================================ Live-Ereignisse (nur aktuelle Sitzung, im UI-Thread)

        private LiveEventBinding liveSubscription;

        /// <summary>Sitzung ist die aktuelle und nimmt noch normale Rückmeldungen an (nicht gestoppt, nicht abgelöst).</summary>
        private bool IsCurrentLive(LiveController c)
        {
            var b = liveSubscription;
            return c != null && c == live && b != null && b.Controller == c && b.Accepting;
        }

        /// <summary>Ereignisse einer Sitzung binden. Rückmeldungen einer abgelösten Sitzung (c ≠ live) ändern die Anzeige nicht.</summary>
        private LiveEventBinding BindLive(LiveController c, bool simulate)
        {
            return new LiveEventBinding(c, ui, x => x == live, OnLiveStatus, OnLiveValue, (ok, text) => OnLiveState(ok, text, simulate), on => UpdatePowerButton());
        }

        private void OnLiveStatus(RadioStatus st)
        {
            ShowRadioStatus(st); livePage.ShowStatus(st); rig.OnStatus(st); tuning.ShowStatus(st); filter.ShowStatus(st);
            // „nicht verbunden“ passt nicht zu einem Gerät, das gerade antwortet; einen Ausfall (false) hebt nur OnLiveState auf
            if (st.Valid && lastConnOk == null) SetConn(true, chkSim.Checked ? L.T("Simulation live") : liveConnText ?? RigProfiles.Brand("FT-991A live"));
            if (bandScope != null && st.Valid) { bandScope.MarkerHz = st.FrequencyHz; bandScope.Transmitting = st.Transmitting; }
            if (liveAudio != null) liveAudio.ShowStatus(st);
            meter.SetValues(true, st.SMeter, st.PoRaw, st.SwrRaw, st.AlcRaw, st.FrequencyHz, st.Transmitting, st.Mode);
            meterBars.SetValues(true, st.PoRaw, st.SwrRaw, st.AlcRaw, st.Transmitting, st.FrequencyHz, st.Mode);
        }

        private void OnLiveValue(string k, string v)
        {
            livePage.ShowValue(k, v); LiveFuncStrip.Publish(k, v); meter.SetGain(k, v);
            if (bandScope != null) bandScope.ShowValue(k, v);
            if (liveAudio != null) liveAudio.ShowValue(k, v);
        }

        private void OnLiveState(bool ok, string text, bool simulate)
        {
            livePage.SetLive(ok, ok ? null : (text == "pausiert" ? null : L.T("Live-Betrieb: ") + L.T(text)));
            LiveFuncStrip.SetConnected(ok);
            if (liveAudio != null) liveAudio.SetConnected(ok);
            if (bandScope != null && ok != scopeConnected)
            {
                scopeConnected = ok;
                bandScope.SetConnected(ok);
                if (ok && bandScope.UserOn) bandScope.SendOnOff(); // nach (Neu-)Verbindung Scope-Ausgabe einschalten
            }
            if (!ok && text != "pausiert") SetConn(false, L.T(text));
            if (ok && lastConnOk == false) SetConn(true, simulate ? L.T("Simulation live") : liveConnText ?? RigProfiles.Brand("FT-991A live"));
            UpdatePowerButton();
            if (!ok) { display.TxOff(); meter.SetValues(false, -1, -1, -1); meterBars.SetValues(false, -1, -1, -1); }
            if (simulate && ok) SetConn(true, L.T("Simulation live"));
        }

        /// <summary>Hat das gewählte Gerät die letzte Rückkehr auf Empfang bestätigt? Überdauert jede Verbindung dieses Programmlaufs.</summary>
        private PendingRelease OpenRelease()
        {
            string key = RigProfiles.Current.Id + "/" + (Stations.Loaded ? Stations.ActiveId : "");
            PendingRelease r;
            if (!releases.TryGetValue(key, out r)) releases[key] = r = new PendingRelease();
            return r;
        }
        private readonly Dictionary<string, PendingRelease> releases = new Dictionary<string, PendingRelease>();

        /// <summary>Gemerkte Filterwerte (Reiter Digital) des gewählten Geräts in diesem Fenster.</summary>
        private static FilterMemory OpenFilters()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            return new FilterMemory(AppPaths.WindowFile("digital-filter.txt"), RigProfiles.Current.Id + (st != null ? "/" + st.Id : ""));
        }

        /// <summary>Gemerkte Menüänderungen des gewählten Geräts (Modell und Eintrag der Geräteliste).</summary>
        private MenuChanges OpenMenuChanges()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            var c = new MenuChanges(AppPaths.DataFile("geraete-aenderungen.txt"), RigProfiles.Current.Id + (st != null ? "/" + st.Id : ""));
            c.Failed += s => Log("⚠ " + s);
            return c;
        }

        /// <summary>Höchstens so lange auf das Ende des Live-Betriebs warten (das Fenster bleibt dabei bedienbar).</summary>
        private const int LiveStopWaitMs = 8000;

        /// <summary>Auf das Ende der Live-Sitzung warten, ohne das Fenster zu blockieren. true = beendet, Verbindung frei.</summary>
        private async Task<bool> WaitLiveStoppedAsync()
        {
            var lc = live;
            if (lc == null) return true;
            var t = lc.StopAsync();
            if (t.IsCompleted) return true;
            Cursor = Cursors.WaitCursor;
            liveStopping = true;
            try { return await Task.WhenAny(t, Task.Delay(LiveStopWaitMs)) == t; }
            finally { liveStopping = false; Cursor = Cursors.Default; }
        }

        /// <summary>Es wird gerade auf das Ende des Live-Betriebs gewartet: keine weiteren Geräteaktionen starten.</summary>
        private bool liveStopping;

        private AsyncCloseGuard closeGuard;

        /// <summary>Live-Betrieb beenden. false = der Live-Thread beendet sich noch; der Port ist dann noch nicht frei.</summary>
        private async Task<bool> StopLiveAsync()
        {
            if (live == null) return true;
            // bewusster Stop: Status-/Wertmeldungen des endenden Laufs (auch schon eingereihte) nicht mehr anzeigen
            if (liveSubscription != null && liveSubscription.Controller == live) liveSubscription.EndUpdates();
            bool done = await WaitLiveStoppedAsync();
            if (!done)
            {
                string ending = L.T("Der Live-Betrieb beendet sich noch (Verbindung antwortet nicht) – bitte einen Moment warten und dann erneut versuchen.");
                Log(ending);
                ShowLive(ending, false);
                return false;
            }
            livePage.SetLive(false, null);
            LiveFuncStrip.SetConnected(false);
            display.SetStatus(null, "");
            tuning.ShowStatus(null);
            filter.ShowStatus(null);
            meter.SetValues(false, -1, -1, -1);
            meterBars.SetValues(false, -1, -1, -1);
            waterfall.Stop();
            UpdatePowerButton();
            Log(L.T("Live-Betrieb pausiert – der COM-Port ist frei (z. B. für WSJT-X)."));
            return true;
        }

        private void ShowConnectionDialog()
        {
            var t = Theme.Current;
            using (var f = new Form
            {
                Text = RigProfiles.Brand(L.T("Verbindung zum FT-991A")), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(Px(820), Px(150)), BackColor = t.Surface, ForeColor = t.Text, Font = Font,
                ShowInTaskbar = false
            })
            {
                f.HandleCreated += (s, e) => Theme.ApplyTitleBar(f, t.IsDark);
                var hint = new Label
                {
                    Dock = DockStyle.Top, Height = Px(50), Padding = new Padding(Px(20), Px(14), Px(20), 0), ForeColor = t.Muted,
                    Text = L.T("Der „Enhanced COM Port“ und die Baudrate werden automatisch erkannt. Hier nur eingreifen, wenn das nicht klappt.")
                };
                var close = new ModernButton(L.T("Schließen"), ButtonKind.Primary);
                var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Px(52), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(Px(16), Px(8), Px(16), Px(8)), BackColor = t.Surface };
                bottom.Controls.Add(close);
                close.Click += (s, e) => f.Close();
                connBar.Dock = DockStyle.Top;
                f.Controls.Add(connBar);
                f.Controls.Add(hint);
                f.Controls.Add(bottom);
                // so breit, dass „Verbindung prüfen“ ganz sichtbar ist (abhängig von Sprache und Bildschirmskalierung)
                f.ClientSize = new Size(Math.Max(f.ClientSize.Width, connBar.GetPreferredSize(Size.Empty).Width + Px(24)), f.ClientSize.Height);
                f.FormClosing += (s, e) => f.Controls.Remove(connBar); // Steuerelemente nicht mit dem Dialog entsorgen
                f.ShowDialog(this);
            }
        }

        /// <summary>⏻-Knopf: Beschriftung je nach Gerätezustand, ohne Live-Betrieb nur das Symbol.</summary>
        /// <summary>Was das Gerät zuletzt gemeldet hat: läuft, antwortet nicht, noch nichts (null); dazu der ganze Satz für die Kurzhilfe.</summary>
        private bool? liveOk;
        private string liveSentence = "";
        private int liveWidth;

        private void ShowLive(string sentence, bool on)
        {
            liveOk = on;
            liveSentence = sentence;
            if (liveWidth > 0) UpdatePowerButton(); // der Kopf steht erst nach BuildHeader
        }

        /// <summary>
        /// Die Taste „Live“ zeigt den Zustand (Entscheidung DG1MLK 2027-01-02): grün = verbunden, blau = aus, orange = läuft, aber das Gerät meldet sich nicht.
        /// Die Simulation steht ausdrücklich da und wird nicht grün, damit niemand sie für echten Betrieb hält.
        /// </summary>
        internal static (string Text, ButtonKind Kind) LiveKey(bool running, bool? ok, bool simulate)
        {
            if (!running) return (L.T("▶  Live"), ButtonKind.Start);
            if (ok == false) return (L.T("Keine Antwort"), ButtonKind.Silent);
            return simulate ? ("⏸ " + L.T("Simulation"), ButtonKind.Normal) : (L.T("⏸  Live"), ok == true ? ButtonKind.Running : ButtonKind.Normal);
        }

        /// <summary>Breite für den längsten Zustand in der gewählten Sprache.</summary>
        internal static int LiveKeyWidth(Font font)
        {
            return new[] { LiveKey(false, null, false), LiveKey(true, true, false), LiveKey(true, true, true), LiveKey(true, false, false) }
                .Max(k => TextRenderer.MeasureText(k.Text, font).Width) + Px(6);
        }

        private void UpdatePowerButton()
        {
            bool running = live != null && live.Running;
            bool shown = running || liveOk == true; // ohne Gerät nur für Bildschirmfotos
            var (liveText, liveKind) = LiveKey(shown, liveOk, chkSim.Checked);
            btnLive.Text = liveText;
            btnLive.Kind = liveKind;
            string click = shown ? L.T("Live-Betrieb pausieren – der COM-Port wird frei (z. B. für WSJT-X)") : L.T("Live-Betrieb starten – Werte laufend vom Gerät lesen");
            string state = shown && liveOk == null ? L.T("Live-Betrieb startet …") : liveSentence;
            powerTip.SetToolTip(btnLive, state.Length == 0 ? click : state + "\n" + L.T("Klick: ") + click);
            btnLive.AccessibleName = liveText.TrimStart('▶', '⏸', ' ');
            btnLive.AccessibleDescription = state;
            btnLive.Invalidate();
            bool on = running && live.RadioOn != false;
            btnPower.Visible = true;
            btnPower.Ready = running && RigProfiles.Current.CanSwitchPower; // ohne Live-Betrieb keine Verbindung zum Schalten
            btnPower.On = on;
            btnPower.Invalidate();
            powerTip.SetToolTip(btnPower, !RigProfiles.Current.CanSwitchPower ? L.F("Der {0} lässt sich nur am Gerät ein- und ausschalten", RigProfiles.Current.Name) : !running ? L.T("Gerät ein- und ausschalten: erst „Live“ starten") : on ? RigProfiles.Brand(L.T("FT-991A ausschalten")) : RigProfiles.Brand(L.T("FT-991A einschalten")));
            PlaceHeader();
        }

        private void TogglePower()
        {
            if (live == null || !live.Running || !RigProfiles.Current.CanSwitchPower) return;
            if (live.RadioOn == false)
            {
                Log(RigProfiles.Brand(L.T("FT-991A wird eingeschaltet – das dauert einige Sekunden …")));
                live.RequestPowerOn();
                return;
            }
            if (MessageBox.Show(this, RigProfiles.Brand(L.T("FT-991A jetzt ausschalten?")), L.T("Ausschalten"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                live.RequestPowerOff();
        }

        /// <summary>Controller der laufenden Geräteoperation (für „Abbrechen“).</summary>
        private LiveController opController;

        /// <summary>
        /// Geräteoperation (Lesen, Schreiben, Verbindungsprüfung) ausführen. Läuft der Live-Betrieb, geschieht das exklusiv in dessen
        /// Sitzung (Polling ruht, danach geht Live weiter); sonst öffnet ein eigener Controller die Verbindung nur für die Operation.
        /// Das Fenster öffnet keinen Port und hat keinen eigenen Geräte-Thread.
        /// </summary>
        private async void RunRadio(string title, Action<Ft991a> work, Action onSuccessUi = null, bool quiet = false, Action onFailedUi = null) { await RunRadioAsync(title, work, onSuccessUi, quiet, onFailedUi); }

        /// <summary>Wie <see cref="RunRadio"/>, zum Warten auf das Ende: true = ohne Fehler und ohne Abbruch beendet.</summary>
        private async Task<bool> RunRadioAsync(string title, Action<Ft991a> work, Action onSuccessUi = null, bool quiet = false, Action onFailedUi = null)
        {
            if (busy || liveStopping) return false;
            bool inLive = live != null && live.Running;
            SaveSettings();
            var pi = cbPort.SelectedItem as PortItem;
            string port = pi == null ? null : pi.Name;
            bool simulate = chkSim.Checked;
            if (!inLive)
            {
                if (!simulate && pi != null && pi.IsNetwork && !NetworkReady()) return false;
                if (!simulate && string.IsNullOrEmpty(port))
                {
                    MessageBox.Show(this, RigProfiles.Brand(L.T("Kein COM-Port gefunden. Ist der FT-991A per USB angeschlossen und eingeschaltet? (Oder „Simulation“ einschalten.)")));
                    return false;
                }
                if (!simulate && pi.IsStandard &&
                    MessageBox.Show(this, L.F("{0} ist der „Standard COM Port“ (PTT/Tastung) – CAT läuft über den „Enhanced COM Port“.\nTrotzdem verwenden?", port),
                        L.T("Falscher Port?"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
                if (!ClaimRadio()) return false;
            }
            var opts = ConnectionSnapshot();
            int baud = opts.Baud;

            SetBusy(true);
            string net = opts.NetworkText;
            if (!quiet) Log("── " + L.T(title) + (simulate ? L.T(" (Simulation)") : net != null ? L.T(" über ") + net : L.T(" über ") + port + ", " + baud + L.T(" Baud")) + " ──");
            int used = baud;
            var lc = inLive ? live : new LiveController(ct => { var c = connections.Open(opts, false, ct); used = c.UsedBaud; return c.Transport; }, Log, opts.Rig);
            if (!inLive && !simulate) lc.Release = OpenRelease();
            opController = lc;
            Action<Ft991a> step = radio =>
            {
                if (!inLive && used != baud)
                {
                    Log(L.F("Baudrate automatisch erkannt: {0} (entspricht Menü 031 CAT RATE).", used));
                    Ui(() => { cbBaud.SelectedIndex = cbBaud.Items.IndexOf(used.ToString()); SaveSettings(); });
                }
                string id = radio.RadioId;
                var rp = opts.Rig;
                Ui(() => SetConn(rp.IsExpectedId(id), rp.ConnectedText(id) +
                    (simulate ? L.T(" (Simulation)") : net != null ? "  ·  " + net : "  ·  " + port + "  ·  " + used + " Bd")));
                work(radio);
                try { var st = radio.ReadStatus(); Ui(() => ShowRadioStatus(st)); } catch { }
            };
            bool ok = false, silent = false;
            try
            {
                await (inLive ? lc.RunExclusiveAsync(step, Log) : lc.RunOnceAsync(step, Log));
                ok = true;
                if (!quiet) Log(L.F("{0} abgeschlossen.", L.T(title)));
            }
            catch (OperationCanceledException ex) { Log(ex.Message); }
            catch (RadioSilentException ex)
            {
                Log(L.T("FEHLER: ") + ex.Message);
                SetConn(false, L.T("Gerät aus"));
                // Verbindungsprüfung: Live-Betrieb trotzdem starten, damit sich das Gerät mit ⏻ einschalten lässt
                silent = title == "Verbindungsprüfung" && !simulate && !inLive;
            }
            catch (UnauthorizedAccessException)
            {
                Log(L.F("FEHLER: {0} ist belegt – läuft noch ein anderes CAT-Programm (WSJT-X, Log, ADMS)?", port));
                SetConn(false, port + L.T(" belegt"));
            }
            catch (Exception ex)
            {
                Log(L.T("FEHLER: ") + ex.Message);
                SetConn(false, L.T("keine Verbindung"));
            }
            finally
            {
                opController = null;
                if (!ui.IsClosed)
                {
                    SetBusy(false);
                    // Live läuft weiter: wieder die Live-Verbindung anzeigen (wie nach dem bisherigen Neustart des Live-Betriebs)
                    if (ok && inLive && live == lc && live.Running) SetConn(true, simulate ? L.T("Simulation live") : liveConnText ?? RigProfiles.Brand("FT-991A live"));
                    if ((ok || silent) && onSuccessUi != null) onSuccessUi();
                    if (!ok && !silent && onFailedUi != null) onFailedUi();
                }
            }
            return ok;
        }

        // ================================================================ UI-Hilfen

        public static bool NoAutoConnect;
        public void SelectTab(int i)
        {
            ShowPage(i);
            int group; if (menuGroups != null && int.TryParse(Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_GRUPPE"), out group)) menuGroups.Select(group); // Tab, 0 = Alle
            txtMenuSearch.Text = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_SUCHE") ?? "";
            string menu = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_MENUE"); // Nummer des Menüpunkts, „ABWEICHEND“ = nur vom Werk abweichende
            if (menu == null) return;
            if (rigView == null)
            {
                var row = gridMenu.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => Equals(r.Cells[mNr.Index].Value, menu));
                if (row != null) { gridMenu.ClearSelection(); gridMenu.CurrentCell = row.Cells[mNr.Index]; }
                return;
            }
            if (menu == "ABWEICHEND") { chkOnlyChanged.Checked = true; menu = "0128"; }
            rigView.Select(menu);
        }
        public void ForceClose() { dirty = false; Close(); }

        /// <summary>Nur für Entwickler-Schnappschüsse: ein paar Änderungen vornehmen.</summary>
        public void DemoEdit()
        {
            gridMem.Rows[5].Cells[cFreq.Index].Value = "433,500";
            gridMem.Rows[5].Cells[cName.Index].Value = "Neu";
            gridMem.Rows[1].Cells[cName.Index].Value = "DB0XYZ Rel";
            gridMem.Rows[2].Cells[cFreq.Index].Value = "abc";
            var r = gridMenu.Rows[11];
            r.Cells[mValue.Index].Value = new string('1', Convert.ToString(r.Cells[mValue.Index].Value).Length);
        }

        public void SetThemeForSnapshot(string name) { themeName = name; Theme.Current = Theme.ByName(name, displayColor); ApplyTheme(); }
        public void DemoLive()
        {
            var web = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_WEB");
            if (!string.IsNullOrEmpty(web)) { DemoWeb(web); return; }
            foreach (var f in LiveFuncs.All) if (f.SimDefault != null) livePage.ShowValue(f.Key, f.SimDefault);
            livePage.ShowValue("PWR", "050");
            livePage.SetLive(true, null);
            string liveDemo = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_LIVE"); // Zustand der Taste: „sim“, „stumm“, „aus“
            if (liveDemo != null)
            {
                var k = LiveKey(liveDemo != "aus", liveDemo != "stumm", liveDemo == "sim");
                btnLive.Text = k.Text; btnLive.Kind = k.Kind; PlaceHeader();
            }
            string demo = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_MODUS") ?? "4"; // interner Modecode und Filter, z. B. „B2“ = FM-N mit FIL2, „22“ = USB mit FIL2
            string demoFilter = demo.Length > 1 ? demo.Substring(1) : RigProfiles.Current.FilterFunc?.SimDefault;
            if (demo[0] == '2') foreach (var w in new[] { ("1", 3000), ("3", 1800), ("2", 2400) }) FilterWidth.Remember(new RadioStatus { Valid = true, Mode = '2', Filter = w.Item1, FilterHz = w.Item2 });
            var shown = new RadioStatus { Valid = true, Channel = "010", MemoryKey = "010", FrequencyHz = 145600000, Mode = demo[0], State = '1', SMeter = 120, PowerW = Px(50), Filter = demoFilter };
            livePage.ShowStatus(shown);
            SetConn(true, "FT-991A live  ·  COM4  ·  4800 Bd");
            ShowRadioStatus(shown);
            meter.SetValues(true, 150, 0, -1, -1, 145600000);
            meterBars.SetValues(true, 0, -1, -1);
            waterfall.Demo();
            scope.Demo();
            dxPage.DemoSpots();
            kwPage.Demo();
            beaconPage.Demo();
            satPage.Demo();
            contestPage.Demo();
            logbookPage.Demo();
            digitalPage.Demo();
            var contact = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_DIGITAL"); if (contact == "FT8" || contact == "FT4" || contact == "PSK31") digitalPage.DemoContact(contact); else if (contact == "WSPR") digitalPage.DemoReports(); else if (contact == "FT8FRAGE" || contact == "FT4FRAGE") digitalPage.DemoContact(contact.Substring(0, 3), true); else if (contact == "FT8BELEGT" || contact == "FT8WARTET") digitalPage.DemoContact("FT8", true, busy: true, waiting: contact == "FT8WARTET"); else if (contact == "FT8LAUF" || contact == "FT4LAUF") digitalPage.DemoContact(contact.Substring(0, 3), running: true); else if (contact == "JS8" || contact == "JS8TX") digitalPage.DemoJs8(contact == "JS8TX"); else if (contact == "FT8DX" || contact == "FT8DXRAPPORT") digitalPage.DemoDxpedition(contact == "FT8DXRAPPORT");
            if (contact == "RTTYCONTEST" || contact == "RTTYCONTESTLEER") Shown += (s, e) => BeginInvoke(() => digitalPage.DemoRttyContest(contact == "RTTYCONTESTLEER"));
            if (Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_SCAN") is { } demoScan) Shown += (s, e) => BeginInvoke(() => livePage.DemoScan("70 cm", 6, demoScan == "HALT", demoScan != "AUS")); // die Datei wird erst dann geladen
            receiverBar.Demo();
            tuning.Demo(145600000, MemoryFields.ModeText(demo[0]));
            filter.Demo(); filter.ShowStatus(shown);
            var st = new RadioStatus { Valid = true, Channel = "000", FrequencyHz = 7012500, Mode = '3', State = '0', SMeter = 90 };
            rig.OnStatus(st);
        }

        /// <summary>Bildschirmfotos für die Programmseite, nur erfundene Daten: live, kontakt, kacheln, wspr, log.</summary>
        private void DemoWeb(string scene)
        {
            ShortwaveInfo.MyLocator = "EN50";
            foreach (var f in LiveFuncs.All) if (f.SimDefault != null) livePage.ShowValue(f.Key, f.SimDefault);
            livePage.SetLive(true, null);
            bool live = scene == "live", wspr = scene == "wspr";
            bool bake = scene == "baken", normal = scene == "normal", sat = scene == "sat"; if (scene == "sstv") live = false;
            long hz = live ? 14285000 : wspr ? 14095600 : bake ? 28205000 : normal ? 9995000 : sat ? 435650630 : scene == "js8" ? 14078000 : scene == "sstv" ? 14230000 : scene == "olivia" ? 14071500 : scene == "rtty" ? 14085000 : 14074000;
            var mems = new (string Name, string Mode, long Hz)[] { ("DL-Runde 80m", "LSB", 3685000), ("40m Ortsrunde", "LSB", 7105000), ("20m QRP", "USB", 14285000), ("20m FT8", "USB-D", 14074000), ("17m FT8", "USB-D", 18100000), ("10m FM Anruf", "FM", 29600000),
                ("6m SSB Anruf", "USB", 50150000), ("2m SSB Anruf", "USB", 144300000), ("2m FM Anruf", "FM", 145500000), ("Relais A", "FM", 145600000), ("Relais B", "FM", 145750000), ("70cm FM Anruf", "FM", 433500000), ("Relais C", "FM", 438800000), ("Relais D", "FM", 439100000), ("Wetterfax", "USB", 3853100), ("Zeitzeichen", "AM", 9996000) };
            if (L.Code != "de") mems = mems.Select(m => (m.Name.Replace("DL-Runde 80m", "80m SSB").Replace("40m Ortsrunde", "40m SSB").Replace("Anruf", "Call").Replace("Relais", "Repeater").Replace("Wetterfax", "Weather fax").Replace("Zeitzeichen", "Time signal"), m.Mode, m.Hz)).ToArray();
            livePage.SetMemories(mems.Select((m, i) => new MemItem { Key = "00-" + (i + 1).ToString("00"), Label = "00-" + (i + 1).ToString("00"), Name = m.Name, Mode = m.Mode, FrequencyHz = m.Hz, Shift = m.Hz is 145600000 or 145750000 ? "−0,6" : m.Hz is 438800000 or 439100000 ? "−7,6" : "", Tone = m.Hz is 145750000 ? "T 88,5" : m.Hz is 439100000 ? "TSQ 67,0" : "" }));
            lblStatus.Text = ""; tabMem.Text = L.T("Speicherkanäle  ") + mems.Length;
            SetConn(true, "IC-7110 live  ·  WLAN"); { var k = LiveKey(true, true, false); btnLive.Text = k.Text; btnLive.Kind = k.Kind; PlaceHeader(); }
            var st = new RadioStatus { Valid = true, Channel = live ? "003" : "000", MemoryKey = "00-03", FrequencyHz = hz, Mode = live || normal || sat ? '2' : bake ? '3' : scene == "rtty" ? '6' : 'C', State = live ? '1' : '0', SMeter = live ? 132 : 105, PowerW = live ? 50 : 5 };
            livePage.ShowStatus(st);
            ShowRadioStatus(st);
            meter.SetValues(true, st.SMeter, 0, -1, -1, hz);
            meterBars.SetValues(true, 0, -1, -1);
            waterfall.Demo(); scope.Demo();
            receiverBar.Demo();
            LiveFuncStrip.Publish("PWR", live ? "050" : "005"); livePage.ShowValue("PWR", live ? "050" : "005");
            tuning.Demo(hz, "USB"); filter.Demo();
            rig.OnStatus(st);
            digitalPage.DemoWeb(scene);
            if (scene == "log") logbookPage.Demo();
            if (normal) kwPage.Demo();
            if (bake) beaconPage.Demo();
            if (sat) satPage.Demo();
            if (scene == "contest") contestPage.Demo();
            if (scene == "rtty") Shown += (s, e) => BeginInvoke(() => digitalPage.DemoRttyContest());
            bandScope.SetConnected(true);
            foreach (var (k, v) in new[] { ("SREF", "+000"), ("SSPD", "1"), ("SVBW", "0"), ("SAVG", "00"), ("SHLD", "0") }) bandScope.ShowValue(k, v);
            bandScope.MarkerHz = hz;
            var late = new Timer { Interval = 700 };
            late.Tick += (s, e) => { late.Dispose(); if (bandScope != null) bandScope.Demo(hz); digitalPage.DemoAudio(); if (live && liveAudio != null) liveAudio.Demo(); };
            late.Start();
        }

        /// <summary>Im RTTY-Contest-Modus gehören F1 bis F8 und Strg + Enter ihm, sonst bleibt F1 die Hilfe. Bit 30: Die Taste war schon gedrückt.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return currentPage == 2 && digitalPage != null && digitalPage.ContestKey(keyData, (msg.LParam.ToInt64() >> 30 & 1) != 0) || base.ProcessCmdKey(ref msg, keyData);
        }

        public void DemoStatus() { ShowRadioStatus(new RadioStatus { Valid = true, Channel = "010", FrequencyHz = 145600000, Mode = '4', State = '1' }); }

        private void SetBusy(bool b)
        {
            busy = b;
            foreach (var btn in new Control[] { btnOpen, btnSave, btnSaveAs, btnRead, btnWrite, btnCsv, btnTransfer, btnRefresh, btnNet, btnTest, chkSim, btnLive, btnStation, btnNewWindow }) btn.Enabled = !b;
            cbPort.Enabled = cbBaud.Enabled = cbStop.Enabled = !b && !chkSim.Checked;
            UpdatePortFields();
            cbRig.Enabled = txtCiv.Enabled = !b;
            btnCancel.Visible = b;
            livePage.SetBusy(b);
            foreach (var h in emptyHints) h.Allow(!b);
            gridMem.ReadOnly = gridMenu.ReadOnly = b;
            if (!b)
            {
                cCh.ReadOnly = mNr.ReadOnly = mName.ReadOnly = mOrig.ReadOnly = true;
                mHelp.ReadOnly = mMeaning.ReadOnly = mFactory.ReadOnly = true;
                foreach (DataGridViewRow r in gridMenu.Rows)
                    if (Ft991a.DefaultSkipMenus.Contains(((MenuRowInfo)r.Tag).Key)) r.Cells[mValue.Index].ReadOnly = true;
            }
            progress.Value = 0;
            if (!b) UpdateUi();
        }

        private void SetProgress(int done, int total)
        {
            Ui(() => { progress.Maximum = total; progress.Value = done; });
        }

        /// <summary>Protokoll auf- oder zuklappen. Zu bleibt nur die Überschrift, der Platz geht an die Reiter; mitgeschrieben wird immer.</summary>
        private void SetLogOpen(bool open)
        {
            body.LogOpen = open;
            if (open) { txtLog.SelectionStart = txtLog.TextLength; txtLog.ScrollToCaret(); }
        }

        /// <summary>Aktion abgelehnt: bei zugeklapptem Protokoll in der Überschrift zeigen (protokolliert wird getrennt).</summary>
        private void Refused(string text) { Ui(() => logHeader.Report(DateTime.Now.ToString("HH:mm:ss"), text, true)); }

        private void Log(string text)
        {
            string time = DateTime.Now.ToString("HH:mm:ss"), line = time + "   " + text;
            Action a = () =>
            {
                TextLog.Append(txtLog, line, 500000);
                logHeader.Report(time, text, false);
                if (busy) lblStatus.Text = text.Trim();
            };
            if (InvokeRequired) Ui(a); else if (!ui.IsClosed) a();
        }

        /// <summary>Rückmeldungen aus Arbeitsthreads (nach dem Schließen verworfen).</summary>
        private readonly UiDispatcher ui;
        private Action<string> txBlocked;
        private Action<bool, string> txEnabledChanged;

        /// <summary>Rückmeldung aus einem Arbeitsthread im UI-Thread ausführen – siehe <see cref="UiDispatcher"/>.</summary>
        private void Ui(Action a) { ui.Post(a); }

        private void UpdateUi()
        {
            UpdateHints();
            int memChanged = gridMem.Rows.Cast<DataGridViewRow>().Count(r => r.DefaultCellStyle.BackColor != Color.Empty);
            int menuChanged = gridMenu.Rows.Cast<DataGridViewRow>().Count(r => r.DefaultCellStyle.BackColor != Color.Empty);
            int used = gridMem.Rows.Cast<DataGridViewRow>().Count(r => Convert.ToString(r.Cells[cFreq.Index].Value).Length > 0);
            int menuRows = gridMenu.Rows.Count;
            if (rigView != null) { used = rigView.Memories.Rows.Count; menuRows = rigView.MenuCount; }

            string where = currentFile != null ? Path.GetFileName(currentFile) : quickRead && !menusIncomplete ? L.T("schnell gelesen") : menusIncomplete || memoriesIncomplete ? L.T("Unvollständig gelesen") : sourceText == "Gerät" ? L.T("aus dem Gerät gelesen (noch nicht gespeichert)") : ""; // leer: noch nichts geöffnet oder gelesen
            if (!busy) // ohne Daten sagt es der Hinweis in der leeren Liste
                lblStatus.Text = menuRows == 0 && used == 0 ? ""
                    : (where.Length > 0 ? where + "   ·   " : "") + L.F("{0} belegte Kanäle", used) + "   ·   " + L.F("{0} Menüpunkte", menuRows);
            lblChanges.Text = memChanged + menuChanged > 0 ? L.F("● Geändert: {0} Kanäle, {1} Menüpunkte", memChanged, menuChanged) : "";
            tabMem.Text = L.T("Speicherkanäle  ") + used + (memChanged > 0 ? "  •" : "");
            tabMenu.Text = L.T("Menü-Einstellungen  ") + menuRows + (menuChanged > 0 ? "  •" : "");
            FitTabs();
            titleText = AppInfo.Name + " " + AppInfo.Version + (where.Length > 0 ? " – " + where : "") + (dirty ? " *" : "");
            UpdateTitle();
        }

        private string titleText = "";

        /// <summary>Gerät zuerst: So sind mehrere Fenster in der Taskleiste zu unterscheiden.</summary>
        private void UpdateTitle()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            Text = (st != null ? st.Title + " – " : "") + titleText;
        }

        private static string FormatMHz(long hz)
        {
            // immer 4 Nachkommastellen (100 Hz), damit die Kommas untereinander stehen; feinere Werte (z. B. 145,60625) vollständig,
            // weil der Zelltext beim Speichern wieder gelesen wird und nichts gerundet werden darf
            return (hz / 1e6).ToString(hz % 100 == 0 ? "0.0000" : "0.0000##", CultureInfo.GetCultureInfo("de-DE"));
        }

        internal static bool TryParseMHz(string text, out long hz)
        {
            hz = 0;
            decimal mhz;
            string t = text.Replace(" ", "").Replace("MHz", "").Replace("mhz", "").Replace(',', '.');
            if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out mhz) || mhz > 1000000m) return false; // weit außerhalb jedes Geräts, sonst läuft hz über
            hz = (long)Math.Round(mhz * 1000000m);
            return true;
        }

        /// <summary>Port eines gespeicherten Geräts für RefreshPorts; „automatisch“ behält den bisherigen COM-Port, aber keine Netzwerkadresse eines anderen Geräts.</summary>
        private string PreferredPort(Station st)
        {
            var old = cbPort.SelectedItem as PortItem;
            return st.Port.Length > 0 ? st.Port : old != null && old.IsTcp ? "" : null;
        }

        /// <summary>
        /// Verbindungsanzeige nach dem Einlesen der Ports. Läuft der Live-Betrieb, meldet er selbst, ob das Gerät antwortet: Windows meldet auch fremde
        /// Geräteänderungen (Kopfhörer, USB-Stick), danach stand „nicht verbunden“ da, obwohl die Verbindung lief.
        /// </summary>
        private void PortConn(bool? ok, string text) { if (live == null || !live.Running) SetConn(ok, text); }

        /// <summary>Portliste neu einlesen; den „Enhanced COM Port“ des FT-991A automatisch wählen.</summary>
        private void RefreshPorts(bool preferEnhanced, string preferred = null)
        {
            var old = cbPort.SelectedItem as PortItem;
            string keep = preferred ?? (old != null ? old.Name : null);
            string oldTcp = cbPort.Items.OfType<PortItem>().Where(p => p.IsTcp).Select(p => p.Name).FirstOrDefault();
            var ports = PortFinder.Find();
            cbPort.Items.Clear();
            foreach (var p in ports) cbPort.Items.Add(p);
            var icom = RigProfiles.Current as IcomProfile;
            if (icom != null && icom.SupportsNetwork)
            {
                var ns = IcomNetSettings.Load();
                var ni = new PortItem { Name = PortItem.NetworkName, IsNetwork = true, Description = ns.IsComplete ? ns.Host : "" };
                cbPort.Items.Add(ni);
                if (keep == PortItem.NetworkName) { cbPort.SelectedItem = ni; PortConn(null, null); return; }
            }
            if (icom != null && icom.SupportsSerialTcp)
            {
                // Netzwerkadresse des Geräts (⚙): bleibt in der Liste, auch wenn gerade ein COM-Port gewählt ist
                string tcp = TcpAddress.IsTcp(keep) ? keep : preferred == null ? oldTcp : null;
                if (tcp != null)
                {
                    var ti = new PortItem { Name = tcp };
                    cbPort.Items.Add(ti);
                    if (keep == tcp) { cbPort.SelectedItem = ti; PortConn(null, null); return; }
                }
            }
            if (ports.Count == 0)
            {
                if (cbPort.Items.Count > 0) cbPort.SelectedIndex = 0;
                var sel = cbPort.SelectedItem as PortItem;
                if (sel != null && (sel.IsNetwork || sel.IsTcp)) PortConn(null, null); // nur WLAN: kein Fehler
                else PortConn(false, L.T("kein COM-Port gefunden"));
                return;
            }

            var enhanced = ports.FirstOrDefault(p => p.IsEnhanced);
            PortItem pick = null;
            if (preferEnhanced && enhanced != null && RigProfiles.Current.PrefersEnhancedPort) pick = enhanced;
            if (pick == null && keep != null) pick = ports.FirstOrDefault(p => p.Name == keep);
            if (pick == null) pick = ports[0];
            cbPort.SelectedItem = pick;
            if (enhanced != null && (old == null || old.Name != enhanced.Name) && pick == enhanced)
                Log(L.T("FT-991A CAT-Port automatisch erkannt: ") + enhanced.Name + " (" + enhanced.Description + ")");
        }

        // ================================================================ WLAN (IC-705, IC-7110)

        private string netHost = "";

        /// <summary>Baud und Stoppbits gelten nur für USB.</summary>
        private void UpdatePortFields()
        {
            var pi = cbPort.SelectedItem as PortItem;
            IcomNetAudio.Selected = pi != null && pi.IsNetwork && !chkSim.Checked; // Wasserfall, Scope, Decoder: Ton über WLAN
            receiverBar.RefreshPcAudio();
            if (liveAudio != null) liveAudio.RefreshPort();
            if (pi != null && (pi.IsNetwork || pi.IsTcp)) cbBaud.Enabled = cbStop.Enabled = false;
            else if (!busy && !chkSim.Checked) cbBaud.Enabled = cbStop.Enabled = true;
        }

        /// <summary>Beim Start sofort verbinden? FT-991A über den Enhanced COM Port, Icom/Kenwood über den gewählten
        /// COM-Port (nicht den Standard-Port für PTT), WLAN nur mit vollständigen Zugangsdaten (beim Start kein Dialog).</summary>
        private bool AutoConnectPossible(PortItem p)
        {
            if (p.IsNetwork) return IcomNetSettings.Load().IsComplete;
            if (RigProfiles.Current.Protocol == RigProtocol.YaesuCat) return p.IsEnhanced;
            return !p.IsStandard && p.Name == savedPort; // nur der zuletzt benutzte Port, kein fremdes COM-Gerät
        }

        /// <summary>Beim letzten Beenden gewählter Port (aus den Einstellungen).</summary>
        private string savedPort;

        /// <summary>WLAN gewählt: Zugangsdaten vorhanden? Sonst den Dialog öffnen.</summary>
        private bool NetworkReady()
        {
            var s = IcomNetSettings.Load();
            if (s.IsComplete) { netHost = s.Host; return true; }
            if (Stations.Loaded) { ManageStations(); return false; }
            return EditNetwork();
        }

        private bool EditNetwork()
        {
            var icom = RigProfiles.Current as IcomProfile;
            if (icom == null || !icom.SupportsNetwork) return false;
            using (var d = new NetworkDialog(IcomNetSettings.Load(), icom.Name))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return false;
                try { d.Result.Save(); }
                catch (Exception ex) { Log(L.T("WLAN-Einstellungen konnten nicht gespeichert werden: ") + ex.Message); return false; }
                netHost = d.Result.Host;
            }
            RefreshPorts(false, PortItem.NetworkName);
            SaveSettings();
            Log(L.F("WLAN eingerichtet: {0} – Verbindung über „Port: WLAN“.", netHost));
            return true;
        }

        // ================================================================ Einstellungen merken

        internal static string SettingsFile
        {
            get { return AppPaths.WindowFile("settings.txt"); }
        }

        private AppSettingsStore SettingsStore { get { return new AppSettingsStore(SettingsFile); } }

        /// <summary>Wechsel und Abgleich der gespeicherten Geräte (ohne Oberfläche).</summary>
        private StationCoordinator stations { get { return new StationCoordinator(SettingsStore); } }

        /// <summary>Design und Anzeigen aus settings.txt auf die Oberfläche anwenden (vor dem Aufbau der Seiten).</summary>
        private void ReadSettingsTheme()
        {
            try
            {
                var s = SettingsStore.Load();
                if (s == null) return;
                themeName = "radio";
                if (s.DisplayColor.HasValue) displayColor = s.DisplayColor.Value;
                if (s.MeterStyle.HasValue) meter.MeterStyle = s.MeterStyle.Value;
                waterfall.UserOff = s.WaterfallOff;
                logHeader.Open = s.LogOpen;
                if (s.ScopeMode.HasValue) scope.Mode = s.ScopeMode.Value;
                if (s.ScopeTimeBase.HasValue) scope.TimeBase = s.ScopeTimeBase.Value;
            }
            catch { }
        }

        private void LoadSettings()
        {
            string port = null, baud = "4800", stop = "1";
            try
            {
                var s = SettingsStore.Load();
                if (s != null && s.HasConnection) { port = s.Port; baud = s.Baud; stop = s.Stop; }
            }
            catch { }
            var st = Stations.Loaded ? Stations.Active : null;
            if (st != null) { port = st.Port.Length > 0 ? st.Port : null; if (st.Baud.Length > 0) baud = st.Baud; stop = st.Stop; }
            savedPort = port;
            RefreshPorts(true, port);
            cbBaud.SelectedIndex = Math.Max(0, cbBaud.Items.IndexOf(baud));
            cbStop.SelectedIndex = Math.Max(0, cbStop.Items.IndexOf(stop));
            Theme.ApplyScrollbars(gridMem, Theme.Current.IsDark);
            Theme.ApplyScrollbars(gridMenu, Theme.Current.IsDark);
            Theme.ApplyScrollbars(txtLog, Theme.Current.IsDark);
            stationSync = true;
        }

        private void SaveSettings()
        {
            var p = cbPort.SelectedItem as PortItem;
            WriteSettings(p != null ? p.Name : "", (string)cbBaud.SelectedItem ?? "4800", (string)cbStop.SelectedItem ?? "1", RigProfiles.SettingsLines());
            SyncActiveStation();
        }

        private void WriteSettings(string port, string baud, string stop, string[] rigLines)
        {
            try { SettingsStore.Save(SettingsSnapshot(port, baud, stop, rigLines)); }
            catch { }
        }

        /// <summary>Schnappschuss der Oberfläche im UI-Thread; Format und Dateizugriff liegen in AppSettings/AppSettingsStore.</summary>
        private AppSettings SettingsSnapshot(string port, string baud, string stop, string[] rigLines)
        {
            return new AppSettings
            {
                Port = port, Baud = baud, Stop = stop, Theme = themeName, DisplayColor = displayColor,
                MeterStyle = meter.MeterStyle, WaterfallOff = waterfall.UserOff,
                ScopeMode = scope.Mode, ScopeTimeBase = scope.TimeBase, RigLines = rigLines, LogOpen = logHeader.Open
            };
        }

        // ================================================================ Gespeicherte Geräte

        /// <summary>Port, Baud, Stoppbits und CI-V-Adresse der Oberfläche ins aktive Gerät übernehmen (z. B. nach automatischer Baudrate).</summary>
        private void SyncActiveStation()
        {
            var st = Stations.Loaded && stationSync ? Stations.Active : null;
            var p = cbPort.SelectedItem as PortItem;
            if (!stations.Sync(st, RigProfiles.Current, p == null ? null : p.Name, p != null && (p.IsNetwork || p.IsTcp), (string)cbBaud.SelectedItem, (string)cbStop.SelectedItem)) return;
            UpdateStationButton();
        }

        private void UpdateStationButton()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            btnStation.Visible = btnNewWindow.Visible = st != null;
            UpdateTitle();
            if (st == null) return;
            btnStation.Text = st.Title + "  ▾";
            btnStation.Width = TextRenderer.MeasureText(btnStation.Text, btnStation.Font).Width + Px(24);
            if (lblConn.IsHandleCreated) SetConn(lastConnOk, lastConnText); // Verbindungszeile des neuen Geräts
            powerTip.SetToolTip(btnStation, st.Rig.Name + "  ·  " + st.ConnectionText + "\n" + L.T("Klick: anderes Gerät wählen"));
            if (header.IsHandleCreated) PlaceHeader();
        }

        private void ShowStationMenu()
        {
            FillStationMenu(Stations.All, st => SwitchStation(st));
            stationMenu.Show(btnStation, new Point(0, btnStation.Height));
        }

        /// <summary>Menü des Fensterknopfs: alle Geräte außer dem dieses Fensters; schon geöffnete kommen nach vorn.</summary>
        private void ShowNewWindowMenu()
        {
            FillStationMenu(Stations.All.Where(s => s.Id != Stations.ActiveId), OpenInNewWindow);
            stationMenu.Show(btnNewWindow, new Point(0, btnNewWindow.Height));
        }

        private void FillStationMenu(IEnumerable<Station> which, Action<Station> click)
        {
            var t = Theme.Current;
            Stations.Refresh(); // Geräte, die in einem anderen Fenster angelegt oder geändert wurden
            stationMenu.Items.Clear();
            stationMenu.BackColor = t.Surface; stationMenu.ForeColor = t.Text;
            foreach (var s in which)
            {
                var st = s;
                bool own = st.Id == Stations.ActiveId;
                string text = st.MenuText;
                if (!own && RadioLock.Own.InUseElsewhere(st)) text += "    " + L.T("(in anderem Fenster geöffnet)");
                var it = new ToolStripMenuItem(text) { Checked = own, ForeColor = t.Text };
                it.Click += (o, e) => click(st);
                stationMenu.Items.Add(it);
            }
            if (stationMenu.Items.Count > 0) stationMenu.Items.Add(new ToolStripSeparator());
            var manage = new ToolStripMenuItem(L.T("Geräte verwalten …")) { ForeColor = t.Text };
            manage.Click += (o, e) => ManageStations();
            stationMenu.Items.Add(manage);
        }

        private void OpenInNewWindow(Station st)
        {
            if (ShownElsewhere(st)) return;
            SyncActiveStation(); // das neue Fenster liest die Geräteliste aus der Datei
            try { Program.StartWindow(st.Id); Log(L.F("„{0}“ wird in einem neuen Fenster geöffnet.", st.Title)); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException) { Log(L.T("FEHLER: ") + ex.Message); }
        }

        /// <summary>Benutzt ein anderes Fenster dieses Gerät, kommt es nach vorn (true).</summary>
        private bool ShownElsewhere(Station st)
        {
            if (!RadioLock.Own.InUseElsewhere(st)) return false;
            Log(L.F("„{0}“ ist schon in einem anderen Fenster geöffnet.", st.Title));
            if (!RadioLock.Own.ShowOther(st)) RadioInUse(st);
            return true;
        }

        private void RadioInUse(Station st)
        {
            MessageBox.Show(this, L.F("„{0}“ ist schon in einem anderen Fenster geöffnet.", st.Title) + "\n" + L.T("Ein Funkgerät lässt sich nur in einem Fenster bedienen."),
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>Vor jedem Verbinden: Das gewählte Gerät mit dieser Verbindung gehört diesem Fenster. false = ein anderes benutzt es (Hinweis gezeigt).</summary>
        private bool ClaimRadio()
        {
            var st = Stations.Loaded ? Stations.Active : null;
            if (st == null || chkSim.Checked) return true;
            st = st.Clone();
            var p = cbPort.SelectedItem as PortItem;
            if (p != null) st.Port = p.Name;
            if (RadioLock.Own.TryClaim(st)) return true;
            SetConn(false, L.T("in anderem Fenster geöffnet"));
            RadioInUse(st);
            return false;
        }

        /// <summary>Eigenes Rufzeichen und Locator abfragen; true = übernommen.</summary>
        private bool EditOwnStation()
        {
            using (var d = new OwnStationDialog(dxPage.OwnCall, ShortwaveInfo.MyLocator))
            {
                if (d.ShowDialog(ActiveForm ?? this) != DialogResult.OK) return false;
                bool locked = !TxGuard.TxEnabled;
                dxPage.OwnCall = d.Call.Text.Trim();
                if (d.Locator.Text.Trim() != ShortwaveInfo.MyLocator) ShortwaveInfo.MyLocator = d.Locator.Text;
                if (locked && TxGuard.TxEnabled) ReconnectForTransmit();
                return true;
            }
        }

        /// <summary>Über WLAN gibt das Gerät den Sendeweg nur beim Verbinden frei: nach dem ersten Rufzeichen einmal neu verbinden.</summary>
        private async void ReconnectForTransmit()
        {
            if (busy || liveStopping || live == null || !live.Running || !IcomNetAudio.Selected) return;
            if (await StopLiveAsync()) StartLive();
        }

        private void ManageStations()
        {
            if (!Stations.Loaded) { ShowConnectionDialog(); return; }
            Stations.Refresh();
            using (var d = new StationDialog(Stations.ActiveId, chkSim.Checked))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (chkSim.Checked != d.Simulation) chkSim.Checked = d.Simulation;
                var active = Stations.Active;
                if (active != null) RadioLock.Own.TryClaim(active); // klappt es nicht, meldet das spätestens das Verbinden
                if (d.ConnectTo != null) SwitchStation(d.ConnectTo, true);
                else if (active != null && active.Rig == RigProfiles.Current)
                {
                    // aktives Gerät geändert: Werte übernehmen, Verbindung bleibt bis zum nächsten Verbinden
                    try { active.Net.Save(); } catch { }
                    Stations.ApplyRig(active);
                    savedPort = active.Port;
                    RefreshPorts(false, PreferredPort(active));
                    UpdatePortFields();
                    UpdateStationButton();
                }
                else UpdateStationButton();
                Log(L.T("Geräte gespeichert."));
            }
        }

        /// <summary>
        /// Auf ein gespeichertes Gerät wechseln, auch im laufenden Betrieb: Live-Betrieb beenden, Verbindung des neuen Geräts
        /// übernehmen und verbinden. Anderes Modell: Das Programm startet neu (Reiter und Funktionen hängen vom Modell ab)
        /// und verbindet danach sofort.
        /// </summary>
        private async void SwitchStation(Station st, bool force = false)
        {
            if (st == null) return;
            if (busy || liveStopping) { Log(L.T("Bitte warten, bis der laufende Vorgang beendet ist (oder Abbrechen).")); return; }
            if (!force && st.Id == Stations.ActiveId && live != null && live.Running) return;
            if (st.Id != Stations.ActiveId && ShownElsewhere(st)) return;
            // Weiteres Fenster: Seine Einstellungen gehören zu seinem Gerät, deshalb startet es auch bei gleichem Modell neu
            bool newWindow = AppPaths.WindowId != null && (st.Id != AppPaths.WindowId || st.Rig != RigProfiles.Current);
            if ((newWindow || st.Rig != RigProfiles.Current) && !ConfirmDiscard()) return; // Neustart: ungespeicherte Änderungen vorher sichern
            if (live != null && live.Running && !await StopLiveAsync()) return;
            if (newWindow)
            {
                Log(L.F("Wechsel zu {0} ({1}) – das Programm startet neu und verbindet sich danach.", st.Title, st.Rig.Name));
                SaveSettings();
                RadioLock.Own.ReleaseAll();
                try { Program.StartWindow(st.Id); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException) { Log(L.T("FEHLER: ") + ex.Message); return; }
                switchingRig = true;
                Close();
                switchingRig = false;
                return;
            }
            if (st.Rig == RigProfiles.Current && !RadioLock.Own.TryClaim(st)) { RadioInUse(st); return; }
            bool restart;
            try { restart = stations.Activate(st, RigProfiles.Current, SettingsSnapshot("", "", "", new string[0])); }
            catch (Exception ex) { Log(L.T("Geräte konnten nicht gespeichert werden: ") + ex.Message); return; }
            if (restart)
            {
                Log(L.F("Wechsel zu {0} ({1}) – das Programm startet neu und verbindet sich danach.", st.Title, st.Rig.Name));
                switchingRig = true;
                RadioLock.Own.ReleaseAll(); // der Nachfolger übernimmt
                Application.Restart();
                switchingRig = false;
                return;
            }
            civSim = null;
            savedPort = st.Port;
            RefreshPorts(false, PreferredPort(st));
            if (st.Baud.Length > 0 && cbBaud.Items.Contains(st.Baud)) cbBaud.SelectedItem = st.Baud;
            cbStop.SelectedItem = st.Stop == "2" ? "2" : "1";
            UpdatePortFields();
            SaveSettings();
            SetConn(null, null);
            UpdateStationButton();
            UseScanSettings();
            if (livePage.ShowsRemembered || BuildDocument(new List<string>()).Memories.Count == 0) ShowLastChannels(); // Kanäle gehören zum Gerät
            Log(L.F("Gerät: {0} ({1}, {2}).", st.Title, st.Rig.Name, st.ConnectionText));
            var p = cbPort.SelectedItem as PortItem;
            if (chkSim.Checked) StartLive();
            else if (p != null && (!p.IsNetwork || st.Net.IsComplete)) RunRadio("Verbindungsprüfung", r => { }, StartLive, true);
            else Log(L.T("Verbindung nicht vollständig eingerichtet – bitte unter ⚙ ergänzen."));
        }

        /// <summary>Gerät gewählt: wird gespeichert und gilt nach einem Neustart (Live-Reiter und Funktionen hängen vom Gerät ab).</summary>
        private void OnRigSelected()
        {
            var p = cbRig.SelectedItem as RigProfile;
            if (p == null || p == RigProfiles.Selected) return;
            RigProfiles.Selected = p;
            SaveSettings();
            if (p == RigProfiles.Current) { Log(L.F("Gerät: {0}.", p.Name)); return; }
            Log(L.F("Gerät {0} gewählt – gilt nach einem Neustart des Programms.", p.Name));
            MessageBox.Show(this, L.F("Gerät {0} gewählt – gilt nach einem Neustart des Programms.", p.Name), p.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>CI-V-Adresse übernehmen (hex, z. B. 94 oder A4); leer = Standard des Geräts.</summary>
        private void OnCivAddressEntered()
        {
            var icom = RigProfiles.Current as IcomProfile;
            if (icom == null) return;
            int adr = txtCiv.Text.Trim().Length == 0 ? icom.DefaultAddress : RigProfiles.ParseAddress(txtCiv.Text);
            if (adr < 0)
            {
                Log(L.F("Ungültige CI-V-Adresse „{0}“ – erlaubt sind 01 bis DF (hex), z. B. {1}.", txtCiv.Text, icom.DefaultAddress.ToString("X2")));
                txtCiv.Text = icom.Address.ToString("X2");
                return;
            }
            txtCiv.Text = ((byte)adr).ToString("X2");
            if (adr == icom.Address) return;
            icom.Address = (byte)adr;
            civSim = null;
            SaveSettings();
            Log(L.F("CI-V-Adresse {0}h – gilt ab der nächsten Verbindung.", txtCiv.Text));
        }
    }
}
