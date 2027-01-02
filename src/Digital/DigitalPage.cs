#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalPage : Panel
{
    private readonly RigControl rig;
    private readonly DigitalModeBar modeBar;
    private readonly DigitalSpectrum spectrum = new();
    private readonly ModernCombo devices = new() { Width = Px(210), ItemHeight = DigitalTransmitPanel.FieldItemHeight, AccessibleName = L.T("Audioeingang") };
    /// <summary>Ein Feld für Ton vom und zum Gerät; devices und die Tonausgabe erscheinen nur bei getrennter Wahl.</summary>
    private readonly ModernCombo pair = new() { Width = Px(210), ItemHeight = DigitalTransmitPanel.FieldItemHeight, SpeakerIcon = true, AccessibleName = L.T("Ton vom und zum Gerät"), Tag = "pair", Margin = new Padding(0, 0, Px(6), 0) };
    private readonly ToolTip deviceTips = new ModernTip();
    private AudioPair[] pairs = [];
    private bool wantSeparate = AudioPair.LoadSeparate(), separate;
    /// <summary>Die Eingänge wurden schon gelesen; vorher ist nicht zu entscheiden, ob Ein- und Ausgang zusammengehören.</summary>
    private bool inputsKnown;
    internal bool SeparateAudio => separate;

    /// <summary>Für den Selbsttest: angenommene Tongeräte statt derer des Rechners; keine Einstellungen werden gelesen oder geschrieben.</summary>
    internal void TestAudio(AudioInputDevice input, AudioOutputDevice output, bool apart)
    {
        Automatic = false;
        filling = true;
        devices.Items.Clear();
        devices.Items.Add(input);
        devices.SelectedItem = input;
        filling = false;
        (chosen, wantSeparate, inputsKnown) = (input.Name, apart, true);
        transmit.TestOutput(output);
        ShowPair();
    }
    private readonly ModernButton refresh = new("⟳") { Width = Px(34), AccessibleName = L.T("Aktualisieren") };
    private readonly ModernButton reset = new(L.T("Erkennung neu starten"));
    private readonly ModernButton saveImage = new(L.T("Bild speichern …")) { Enabled = false };
    private readonly DigitalTransmitPanel transmit;
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label mode = new() { Dock = DockStyle.Top, Height = Px(22), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TextBox text = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    private Bitmap? picture;
    private readonly ImageView image = new() { Dock = DockStyle.Fill };
    private ImageWindow? imageWindow;
    private readonly FlowLayoutPanel imageTools = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(Px(12), 0, 0, 0), Visible = false }; // nur beim Bild
    private readonly ModernButton openImage = new(L.T("Vergrößern")) { Height = Px(26), Margin = new Padding(0, 0, Px(6), 0) };
    private readonly ModernButton turnLeft = new("↺") { Width = Px(32), Height = Px(26), Margin = new Padding(0, 0, Px(6), 0), AccessibleName = L.T("Links drehen") };
    private readonly ModernButton turnRight = new("↻") { Width = Px(32), Height = Px(26), Margin = Padding.Empty, AccessibleName = L.T("Rechts drehen") };
    private readonly ModernButton openFolder = new(L.T("Ordner öffnen")) { Height = Px(26), Margin = new Padding(Px(6), 0, 0, 0) };
    private readonly ModernButton resultText = new(L.T("Text"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    private readonly ModernButton resultImage = new(L.T("Bild"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    private readonly ModernButton resultWspr = new("WSPR", ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    private readonly ListBox wsprList = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(22), BorderStyle = BorderStyle.None, IntegralHeight = false };
    private readonly Panel wsprHead = new() { Dock = DockStyle.Top, Height = Px(22) };
    private readonly Panel wsprView = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly List<WsprSpot> wsprSpots = [];
    private static readonly int[] WsprColumns = [Px(6), Px(50), Px(136), Px(192), Px(304), Px(376), Px(432), Px(488), Px(546)];
    // FT8/FT4-Meldungen als Tabelle: UTC, dB, DT, Hz, Nachricht, Entfernung, Richtung
    private readonly ModernButton resultFtx = new(L.T("Meldungen"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    private readonly ListBox ftxList = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = FtxLook.ListRow, BorderStyle = BorderStyle.None, IntegralHeight = false };
    private readonly Panel ftxHead = new() { Dock = DockStyle.Top, Height = Px(22) };
    private readonly Panel ftxView = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly FlowLayoutPanel resultTabs = new() { Dock = DockStyle.Top, Height = Px(28), WrapContents = false };
    private readonly CqTiles tiles;
    // Statuszeile, bei FT8/FT4 rechts daneben der Umschalter der Ansicht
    private readonly Panel statusRow = new() { Dock = DockStyle.Top, Height = Px(28) };
    private readonly FlowLayoutPanel viewSwitch = new() { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Visible = false };
    /// <summary>Nur bei SSTV: Verfahren für den Empfang. Ab Werk und nach jedem Wechsel der Betriebsart automatisch.</summary>
    private readonly FlowLayoutPanel sstvReceive = new() { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Visible = false };
    private readonly Label sstvLabel = new() { Text = L.T("Verfahren (Empfang)"), AutoSize = true, Font = new Font("Segoe UI", 9f), Margin = new Padding(Px(8), Px(6), Px(6), 0) };
    private readonly ModernCombo sstvFormat = new() { Width = Px(128), ItemHeight = Px(20), Margin = new Padding(0, Px(1), Px(6), 0), AccessibleName = L.T("Verfahren (Empfang)") };
    /// <summary>Häufige zuerst, wie in der Liste zum Senden.</summary>
    internal static readonly string[] SstvReceiveModes = [.. SstvEncoder.SendModes, .. SstvDecoder.Modes.Select(m => m.Name).Except(SstvEncoder.SendModes)];
    private readonly ModernButton viewContact = new(L.T("Kontakt"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty }, viewTiles = new(L.T("CQ-Kacheln"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    /// <summary>Nur in FT8/FT4: Die Liste zeigt bloß CQ-Rufe und Meldungen an mich. Alles andere (Kacheln, Kontakt, Logbuch) bekommt weiter jede Meldung.</summary>
    private readonly ModernCheck cqOnly = new() { Text = "CQ only", AutoSize = false, Height = Px(28), Margin = new Padding(0, 0, Px(14), 0) };
    private readonly ModernCheck stationOnly = new() { AutoSize = false, Height = Px(28), Margin = new Padding(0, 0, Px(14), 0) };
    private string filterStation = "";
    private long refilled;
    private readonly System.Windows.Forms.Timer clockTimer = new() { Interval = 30000 };
    /// <summary>Alle Meldungen, neueste zuerst; ftxList zeigt davon, was der Filter durchlässt.</summary>
    private readonly List<FtxSpot> ftxSpots = [];
    private readonly QsoFlow flow = new();
    /// <summary>FT8/FT4: gehörte Rufzeichen; bleiben beim Wechsel von Betriebsart oder Toneingang erhalten.</summary>
    private readonly FtxCallHash ftxCalls;
    private readonly QsoPanel qso;
    /// <summary>Meldet vollständige Kontakte für das Logbuch.</summary>
    internal readonly Logbook.ContactTracker Contacts = new();
    /// <summary>Letzter Kontakt mit einem Rufzeichen auf einem Band in den vergangenen Tagen (aus dem Logbuch), sonst null.</summary>
    internal Func<string, string, Logbook.QsoRecord?> WorkedBefore = (_, _) => null;
    private readonly QsoRunner runner;
    private readonly Js8View js8 = new();
    private long receiveHz;
    private readonly System.Windows.Forms.Timer runnerTimer = new() { Interval = 1000 };
    // Ergebnisse links, eigener Funkverkehr rechts; Trennlinie mit der Maus verschiebbar
    private readonly SplitContainer split = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, SplitterWidth = Px(6), TabStop = false };
    /// <summary>
    /// Nur bei WSPR sichtbar: Platz unter der Bedienzeile für die Rapporte. Im schmalen Fenster teilen sich Ergebnisse und Rapporte den unteren Bereich.
    /// Solange nichts darin liegt, nutzt der obere Block den Platz.
    /// </summary>
    internal readonly Panel WsprBelow = new() { Visible = false, Margin = Padding.Empty };
    /// <summary>Wer das eigene WSPR-Signal gehört hat.</summary>
    private readonly WsprReportsPanel heard;
    private bool wsprOnAir;
    private Action? fitLayout;
    private Action<int>? shrinkTo;
    /// <summary>
    /// FT8/FT4 im großen Fenster (Wunsch DG1MLK 2026-12-29): Bedienzeilen oben, darunter drei Spalten über die ganze Höhe: Tabelle mit
    /// Kacheln bzw. Kontaktkarte, Spektrum mit eigenem Funkverkehr, Meldungen. underTable und underSpectrum sind die unteren Hälften.
    /// </summary>
    private bool ftxWide;
    private readonly Panel underTable = new() { Dock = DockStyle.Bottom, Visible = false, Padding = new Padding(0, Px(6), 0, Px(8)) }, underSpectrum = new() { Dock = DockStyle.Bottom, Visible = false };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 65 };
    /// <summary>Beim Senden: eigenen Ton ins Spektrum.</summary>
    private readonly System.Windows.Forms.Timer txTimer = new() { Interval = 100 };
    private DisplaySpectrum? txSpectrum;
    private int txRate;
    private long quietUntil;
    private readonly Panel clockBar = new() { Dock = DockStyle.Top, Height = Px(36), Visible = false, Padding = new Padding(Px(10), Px(4), Px(4), Px(4)) };
    private readonly Label clockText = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ModernButton clockFix = new(L.T("Zeit korrigieren")) { Dock = DockStyle.Right, Width = Px(150) };
    private readonly System.Windows.Forms.Timer clockHide = new() { Interval = 8000 };
    private bool clockChecking;
    private readonly RxTextFormatter textFormatter = new();
    private readonly StringBuilder pendingText = new();

    private ReceptionSession? capture;
    private DecoderSelection selection = new("AUTO");
    private AutoDetectionResult? detection;
    private (long FrequencyHz, char Mode)? lastTuning;
    private bool fax;
    private int imageRows;

    public DigitalPage(RigControl rig)
    {
        this.rig = rig;
        rig.StatusChanged += OnRadioStatus;
        modeBar = new DigitalModeBar(rig) { Page = this };
        modeBar.ModeChanged += selected => { SelectDecoder(new DecoderSelection(selected)); AdaptFilter(); };
        modeBar.DxpeditionChanged += SetDxpedition;
        modeBar.ContestChanged += SetContest;
        modeBar.PresetTuned += preset =>
        {
            if (modeBar.SwitchDecoder)
            {
                using var pause = new RedrawPause(this);
                if (modeBar.Mode != preset.Mode) modeBar.Mode = preset.Mode;
                SelectDecoder(DecoderSelection.FromPreset(preset));
            }
            AdaptFilter();
        };
        modeBar.AutoFilterChanged += on =>
        {
            if (on) { AdaptFilter(); return; }
            (filterWanted, filterWaits) = ("", null);
            SendFilter();
        };
        rig.FilterChanged += OnFilter;
        rig.TxBandChanged += OnTxBand;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 0, 0, Px(10));
        Visible = false;
        devices.Margin = new Padding(0, 0, Px(6), 0);
        deviceTips.SetToolTip(devices, L.T("Audioeingang"));
        deviceTips.SetToolTip(refresh, L.T("Audioeingang") + ": " + L.T("Aktualisieren"));
        transmit = new DigitalTransmitPanel(rig, pair, devices, refresh, reset, saveImage);
        runner = new QsoRunner(flow);
        qso = new QsoPanel(flow, runner) { View = FtxLook.LoadView() };
        ftxCalls = new(() => [TxGuard.Callsign, flow.Partner]);
        tiles = new CqTiles(() => flow.Partner) { Dock = DockStyle.Left, Visible = false };
        tiles.SpotClicked += spot => tileCall = AnswerSpot(spot) ? flow.Partner : "";
        tiles.CallDoubleClicked += CallAtOnce;
        tiles.ShowFox = () => flow.Dxpedition && flow.Partner.Length > 0 && !flow.Done;
        transmit.ToneChanged += ShowCallTone;
        viewSwitch.Controls.AddRange([cqOnly, stationOnly, viewContact, viewTiles]);
        cqOnly.Width = cqOnly.PreferredSize.Width;
        cqOnly.Checked = FtxLook.LoadFilter() == FtxFilter.Cq;
        stationOnly.Checked = FtxLook.LoadFilter() == FtxFilter.Station;
        NameStationFilter();
        // höchstens einer von beiden
        cqOnly.CheckedChanged += (_, _) => { if (cqOnly.Checked) stationOnly.Checked = false; FillFtx(); };
        stationOnly.CheckedChanged += (_, _) => { if (stationOnly.Checked) cqOnly.Checked = false; FillFtx(); };
        cqOnly.Click += (_, _) => FtxLook.SaveView(qso.View, Filter);
        stationOnly.Click += (_, _) => FtxLook.SaveView(qso.View, Filter);
        qso.FlowShown += FollowStation;
        viewContact.Click += (_, _) => ChooseFtxView(FtxView.Contact);
        viewTiles.Click += (_, _) => ChooseFtxView(FtxView.Tiles);
        var viewTips = new ModernTip();
        viewTips.SetToolTip(viewContact, L.T("Liste der Meldungen, daneben der laufende Kontakt mit allen Schritten und dem Verlauf."));
        viewTips.SetToolTip(viewTiles, L.T("Stationen, die gerade CQ rufen, als Kacheln neben der Liste. In einem schmalen Fenster bleibt nur die Liste."));
        viewTips.SetToolTip(cqOnly, L.T("Nur CQ-Rufe in der Liste zeigen. Meldungen an dich bleiben sichtbar. Ohne Haken sind alle Meldungen wieder da."));
        viewTips.SetToolTip(stationOnly, L.T("Nur Meldungen von und an die Station, mit der du arbeitest oder auf die du wartest, auch ihre Meldungen an andere. Meldungen an dich bleiben sichtbar. Ohne Kontakt und nach seinem Ende zeigt die Liste alles."));
        void ChooseFtxView(FtxView view)
        {
            if (view == qso.View) return;
            SetFtxView(view);
            FtxLook.SaveView(view, Filter);
        }
        qso.ResumeClicked += () =>
        {
            runner.Continue(TimeSync.UtcNow);
            waitSession = rig.Session;
            ShowRunner(runner.Waiting ? WaitHint : L.T("Geht nach dem nächsten Takt der Gegenstation weiter."));
        };
        qso.CancelClicked += () => StopRunner(L.T("Kontakt abgebrochen."));
        transmit.SendPressed += () => { runner.Arm(); ShowRunner(); };
        transmit.StopPressed += () => StopRunner();
        WireJs8();
        transmit.Finished += ok =>
        {
            NotePower();
            if (js8.Log.Sent(ok) is { } own) { Js8Sent(own); return; }
            if (selection.Mode == "JS8") return;
            if (transmit.Missed is { } m) runner.Missed(m.Text, flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator), m.Start, TimeSync.UtcNow);
            else runner.Ended(ok, TimeSync.UtcNow);
            ShowRunner(transmit.Missed is not null && runner.Active ? DigitalTransmitPanel.MissedText : null);
        };
        heard = new WsprReportsPanel(() => Automatic) { Dock = DockStyle.Fill };
        WsprBelow.Controls.Add(heard);
        transmit.Finished += ok => { if (ok && wsprOnAir) heard.Sent(TimeSync.UtcNow); wsprOnAir = false; };
        runnerTimer.Tick += (_, _) => TickRunner();
        qso.SpotClicked += spot => AnswerSpot(spot);
        qso.StepChosen += step =>
        {
            if (!transmit.CheckReady() || !flow.Choose(step)) return;
            StopRunner();
            PrepareStep(true);
        };
        qso.OwnTextClicked += InsertOwnText;
        qso.EditTextClicked += () => EditOwnText(qso.OwnTextChosen);
        // Gerade neu gefüllt: Der zweite Klick eines Doppelklicks träfe eine andere Zeile
        QsoPanel.OnItemClick(ftxList, spot => { if (Environment.TickCount64 - refilled > SystemInformation.DoubleClickTime) AnswerSpot(spot); });
        ftxList.Cursor = Cursors.Hand;
        ftxHead.SizeChanged += (_, _) => { ftxHead.Invalidate(); ftxList.Invalidate(); };
        wsprList.MouseClick += (_, e) => { if (wsprList.IndexFromPoint(e.Location) >= 0) transmit.Say(BeaconHint); };
        text.MouseMove += (_, e) => text.Cursor = QsoFlow.CallAt(text.Text, TextIndexAt(e.Location)).Length > 0 ? Cursors.Hand : Cursors.IBeam;
        text.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left && text.SelectionLength == 0) AnswerText(TextIndexAt(e.Location)); };
        resultTabs.Controls.AddRange([resultText, resultImage, resultWspr, resultFtx]);
        resultFtx.Width = TextRenderer.MeasureText(resultFtx.Text, resultFtx.Font).Width + Px(24);
        imageTools.Controls.AddRange([openImage, turnLeft, turnRight, openFolder]);
        resultTabs.Controls.Add(imageTools);
        resultTabs.SizeChanged += (_, _) => FitImageTools();
        openImage.Click += (_, _) => OpenImageWindow();
        image.DoubleClick += (_, _) => OpenImageWindow();
        turnLeft.Click += (_, _) => TurnImage(-1);
        turnRight.Click += (_, _) => TurnImage(1);
        var imageTips = new ModernTip();
        imageTips.SetToolTip(openImage, L.T("Bild in einem eigenen Fenster zeigen, auch während des Empfangs (oder Doppelklick auf das Bild)."));
        openFolder.Click += (_, _) => OpenImageFolder();
        imageTips.SetToolTip(openFolder, L.T("Empfangene Wetterfax- und SSTV-Bilder werden von selbst gespeichert. Hier öffnet sich der Ordner."));
        keepTimer.Tick += (_, _) => WatchImage(Environment.TickCount64);
        archive.Saved += OnImageSaved;
        imageTips.SetToolTip(turnLeft, L.T("Links drehen"));
        imageTips.SetToolTip(turnRight, L.T("Rechts drehen"));
        resultFtx.Click += (_, _) => ShowView(3);
        ftxView.Controls.AddRange([ftxList, ftxHead, tiles]);
        ftxHead.Paint += (_, e) => DrawFtxHead(e.Graphics);
        ftxList.DrawItem += DrawFtxSpot;
        ftxList.HandleCreated += (_, _) => Theme.ApplyScrollbars(ftxList, Theme.Current.IsDark);
        resultWspr.Click += (_, _) => ShowView(2);
        wsprView.Controls.AddRange([wsprList, wsprHead]);
        new ModernTip { AutoPopDelay = 20000 }.SetToolTip(wsprHead, L.T("Drift: Frequenzänderung in Hz vom Anfang bis zum Ende der Sendung (knapp 2 Minuten), + steigend, - fallend.\nBerechnet beim Decodieren. Auch der eigene Empfänger kann driften."));
        wsprHead.Paint += (_, e) => DrawWsprHead(e.Graphics);
        wsprList.DrawItem += DrawWsprSpot;
        wsprList.HandleCreated += (_, _) => Theme.ApplyScrollbars(wsprList, Theme.Current.IsDark);
        resultText.Click += (_, _) => ShowResult(false);
        resultImage.Click += (_, _) => ShowResult(true);
        transmit.Picture.Dock = DockStyle.Fill;
        transmit.Picture.Visible = false;
        transmit.Picture.Received = ImageSnapshot;
        split.Panel2.Controls.Add(qso);
        split.Panel2.Controls.Add(transmit.Picture);
        split.SizeChanged += (_, _) => FitSplit();
        split.Panel1.SizeChanged += (_, _) => ArrangeFtx();
        split.MouseUp += (_, _) => { if (split.Width > 0) splitShares[ShareIndex] = split.SplitterDistance / (double)split.Width; };
        split.Panel1.Controls.AddRange([js8.List, ftxView, wsprView, image, text, resultTabs, statusRow, mode, clockBar]);
        sstvReceive.Controls.AddRange([sstvLabel, sstvFormat]);
        sstvFormat.Items.Add(L.T("Automatisch"));
        sstvFormat.Items.AddRange(SstvReceiveModes);
        sstvFormat.SelectedIndex = 0;
        sstvFormat.SelectedIndexChanged += (_, _) => ChooseSstv();
        viewTips.SetToolTip(sstvFormat, L.T("Automatisch: Das Verfahren wird am Kopf erkannt, den jedes Bild am Anfang sendet.\nFehlt der Anfang, wähle das Verfahren von Hand, dann steigt das Programm mitten im Bild ein. Bilder mit erkanntem Kopf kommen trotzdem im richtigen Verfahren."));
        statusRow.Controls.AddRange([status, viewSwitch, sstvReceive, js8.Heartbeats]);
        statusRow.SizeChanged += (_, _) => sstvLabel.Visible = statusRow.Width >= Px(430); // sonst bliebe für die Meldung nichts übrig
        split.Panel2.Controls.Add(js8.Talk);
        underTable.Controls.Add(js8.Stations);
        split.Panel1.Paint += (_, e) => Areas.Paint(e.Graphics, split.Panel1.DisplayRectangle);
        split.Panel1.SizeChanged += (_, _) => split.Panel1.Invalidate();
        underTable.Paint += (_, e) => Areas.Paint(e.Graphics, underTable.DisplayRectangle);
        underTable.SizeChanged += (_, _) => underTable.Invalidate();
        clockBar.Controls.AddRange([clockText, clockFix]);
        new ModernTip().SetToolTip(clockFix, L.T("Stellt die Programmzeit nach einem Zeitserver (PTB bzw. pool.ntp.org). Die Windows-Uhr bleibt unverändert."));
        clockFix.Click += async (_, _) => await FixClock();
        clockHide.Tick += (_, _) => { clockHide.Stop(); clockBar.Visible = false; };
        clockTimer.Tick += (_, _) => { if (NeedsClock && TimeSync.Due) CheckClock(); };
        clockTimer.Start();
        UpdateResultTabs();

        // Oben: Frequenztabelle, bei WSPR im breiten Fenster die Ergebnisse, ganz rechts das Spektrum mit Wasserfall.
        // FT8/FT4 im großen Fenster: Tabelle, Spektrum, Meldungen
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(Side, 0, Side, 0) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, modeBar.ContentWidth));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        modeBar.Dock = DockStyle.Fill;
        modeBar.Margin = Padding.Empty;
        spectrum.Dock = DockStyle.None;
        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.AddRange([spectrum, underSpectrum]);
        var left = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        left.Controls.AddRange([modeBar, underTable]);
        // Tabelle nur so breit wie ihr Inhalt, Spektrum nur bis 3 kHz: 60 % der halben Breite, der Rest rechts bleibt frei
        // (Wünsche DG1MLK 2026-12-29); in schmalen Fenstern das Spektrum lesbar halten
        int SpectrumWidth() => Math.Max(MinSpectrumWidth, (top.Width / 2 - ColumnGap) * 3 / 5);
        void FitSpectrum()
        {
            if (spectrum.Parent != right) return; // im Contest-Modus ausgeliehen
            int edge = Areas.Edge, height = right.ClientSize.Height - edge;
            // mit Rahmen auf einer Höhe mit der Tabelle links
            if (ftxWide) height -= underSpectrum.Height + Px(8);
            else height -= edge;
            spectrum.SetBounds(edge, edge, (ftxWide ? right.ClientSize.Width : Math.Min(right.ClientSize.Width, SpectrumWidth())) - 2 * edge, height);
            right.Invalidate();
        }
        right.Paint += (_, e) => Areas.Paint(e.Graphics, spectrum.Bounds, spectrum.BackColor);
        // Der Rand der Flächen liegt im vorhandenen Abstand, damit keine Zeile verloren geht
        var beside = new Padding(ColumnGap, 0, 0, Px(8) - Areas.Edge);
        right.Margin = beside;
        split.Panel1.Padding = Areas.Around;
        underTable.Padding = new Padding(Areas.Edge, Px(6), Areas.Edge, Px(8));
        void FitColumns()
        {
            if (top.Width <= 0) return;
            int table = modeBar.ContentWidth;
            var columns = top.ColumnStyles;
            if (ftxWide)
            {
                int rest = top.Width - table - 2 * ColumnGap;
                columns[0].Width = table;
                (columns[1].SizeType, columns[1].Width) = (SizeType.Absolute, ColumnGap + Math.Clamp(rest * 44 / 100, MinSpectrumWidth, Math.Clamp(rest - MinFtxList, MinSpectrumWidth, MaxFtxMiddle)));
                (columns[2].SizeType, columns[2].Width) = (SizeType.Percent, 100);
            }
            else if (split.Parent == top)
            {
                columns[0].Width = table;
                (columns[1].SizeType, columns[1].Width) = (SizeType.Percent, 100);
                (columns[2].SizeType, columns[2].Width) = (SizeType.Absolute, ColumnGap + Math.Clamp(top.Width - table - 2 * ColumnGap - MinWsprWidth, MinSpectrumWidth, SpectrumWidth()));
            }
            else
            {
                columns[0].Width = Math.Min(table, Math.Max(top.Width / 2, top.Width - ColumnGap - MinSpectrumWidth));
                (columns[1].SizeType, columns[1].Width) = (SizeType.Absolute, 0);
                (columns[2].SizeType, columns[2].Width) = (SizeType.Percent, 100);
            }
            FitSpectrum();
        }
        right.SizeChanged += (_, _) => FitSpectrum();
        top.SizeChanged += (_, _) => FitColumns();
        top.Controls.Add(left, 0, 0);
        top.Controls.Add(right, 2, 0);

        // Unten: Ergebnisse, bei WSPR auch der Platz für die Rapporte
        var below = new Panel { Dock = DockStyle.Fill, Margin = new Padding(Side, 0, Side, 0) };
        below.Controls.AddRange([split, WsprBelow]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, MinTopHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0)); // Empfang und Senden, Höhe je nach Breite
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(top, 0, 0);
        layout.Controls.Add(transmit, 0, 1);
        layout.Controls.Add(below, 0, 2);
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        viewport.Controls.Add(layout);
        // Bei wenig Höhe schrumpfen Tabelle (rollt in sich) und Ergebnisse gemeinsam; erst darunter rollt der Bereich
        int least = 0; // so viel Höhe braucht der Inhalt mindestens, darunter rollt er
        void FitLayout()
        {
            if (viewport.Width <= 0) return;
            if (contestView is { On: true })
            {
                layout.SuspendLayout();
                int lines = transmit.Arrange(viewport.ClientSize.Width);
                least = lines + Contests.RttyContestView.LeastHeight(viewport.ClientSize.Width);
                int whole = Math.Max(least, viewport.ClientSize.Height);
                layout.RowStyles[0].Height = lines;
                layout.RowStyles[1].Height = whole - lines;
                layout.Height = whole;
                layout.ResumeLayout(true);
                layout.Invalidate(true);
                NoNeedlessScrollbar(whole);
                return;
            }
            bool wspr = selection.Mode == "WSPR", reports = wspr && WsprBelow.Controls.Count > 0;
            // mit Platz für den Rollbalken gerechnet, sonst könnte die Anordnung hin und her springen
            int room = viewport.Width - SystemInformation.VerticalScrollBarWidth - 2 * Side;
            bool three = wspr && room >= modeBar.ContentWidth + MinWsprWidth + MinSpectrumWidth + 2 * ColumnGap;
            bool stacked = reports && !three && room < 2 * MinWsprWidth;
            layout.SuspendLayout();
            top.SuspendLayout();
            int bars = transmit.Arrange(viewport.ClientSize.Width);
            bool wide = (QsoFlow.IsFtx(selection.Mode) || selection.Mode == "JS8") && room >= modeBar.ContentWidth + MinSpectrumWidth + MinFtxList + 2 * ColumnGap
                && viewport.Height - bars >= MinTopHeight + MinUnderTable;
            if (wide != ftxWide)
            {
                ftxWide = wide;
                transmit.Alone = !wide;
                modeBar.Joined = wide;
                layout.SetRow(transmit, wide ? 0 : 1);
                layout.SetRow(top, wide ? 1 : 0);
                if (wide)
                {
                    top.SetColumn(right, 1);
                    underTable.Controls.Add(tiles);
                    underSpectrum.Controls.Add(qso);
                    underSpectrum.Controls.Add(js8.Talk);
                }
                else
                {
                    split.Panel2.Controls.Add(qso);
                    split.Panel2.Controls.Add(js8.Talk);
                    ftxView.Controls.Add(tiles); // hinten = nimmt sich seinen Rand vor der Liste
                    top.SetColumn(right, 2);
                }
                tiles.Dock = wide ? DockStyle.Fill : DockStyle.Left;
                qso.CardHost = wide ? underTable : null;
                js8.Talk.Apart = wide;
                underTable.Visible = underSpectrum.Visible = wide;
                split.Panel2Collapsed = wide;
            }
            if ((three || wide) != (split.Parent == top) || split.Parent == top && top.GetColumn(split) != (wide ? 2 : 1))
            {
                split.Margin = three || wide ? beside : Padding.Empty;
                if (three || wide) top.Controls.Add(split, wide ? 2 : 1, 0);
                else { below.Controls.Add(split); split.BringToFront(); } // vorn = bekommt den Rest neben den Rapporten
            }
            int minTop = three ? MinTopHeight + 3 * DigitalModeBar.RowHeight : MinTopHeight;
            int minBelow = three && !reports ? 0 : stacked ? 2 * MinResultHeight : MinResultHeight;
            least = wide ? bars + MinTopHeight + MinUnderTable : minTop + bars + minBelow;
            int height = Math.Max(least, viewport.ClientSize.Height);
            if (wide)
            {
                layout.RowStyles[0].Height = bars;
                layout.RowStyles[1].Height = height - bars;
                int table = Math.Clamp((height - bars) * 48 / 100, MinTopHeight, Math.Min(MaxTopHeight, height - bars - MinUnderTable));
                underTable.Height = height - bars - table;
                underSpectrum.Height = underTable.Height - right.Margin.Bottom; // der Rand der Spalte kommt dazu
            }
            else
            {
                // drei Spalten ohne Rapporte: der obere Block bekommt die ganze Höhe
                layout.RowStyles[0].Height = minBelow == 0 ? height - bars : Math.Clamp((height - bars) / 2, minTop, Math.Max(minTop, Math.Min(MaxTopHeight, height - bars - minBelow)));
                layout.RowStyles[1].Height = bars;
            }
            layout.Height = height;
            WsprBelow.Visible = reports;
            WsprBelow.Dock = three ? DockStyle.Fill : stacked ? DockStyle.Bottom : DockStyle.Right;
            if (stacked) WsprBelow.Height = (int)(height - bars - layout.RowStyles[0].Height) / 2;
            else if (!three) WsprBelow.Width = (viewport.ClientSize.Width - 2 * Side) / 2;
            top.ResumeLayout(true);
            FitColumns();
            layout.ResumeLayout(true);
            layout.Invalidate(true); // Verschobene Behälter behalten sonst Reste der alten Anordnung in ihren Rändern
            if (QsoFlow.IsFtx(selection.Mode)) ArrangeFtx();
            NoNeedlessScrollbar(height);
        }
        // Beim Verkleinern des Fensters blieb sonst ein Rollbalken stehen, obwohl alles passt
        void NoNeedlessScrollbar(int height)
        {
            if (!viewport.VerticalScroll.Visible || height > viewport.Height) return;
            viewport.AutoScroll = false;
            viewport.AutoScroll = true;
            if (!viewport.VerticalScroll.Visible) FitLayout();
        }
        fitLayout = FitLayout;
        // Contest-Modus: Frequenztabelle und Ergebnisse machen Platz, das Spektrum zieht um und kommt beim Ausschalten zurück
        bool aloneBefore = true;
        placeContest = on =>
        {
            layout.SuspendLayout();
            top.Visible = below.Visible = !on;
            if (on)
            {
                aloneBefore = transmit.Alone;
                contestView!.Borrow(spectrum);
                layout.SetRow(transmit, 0);
                layout.Controls.Add(contestView, 0, 1);
            }
            else
            {
                contestView!.Borrow(null);
                layout.Controls.Remove(contestView);
                right.Controls.Add(spectrum);
                spectrum.BringToFront();
                layout.SetRow(transmit, 1);
            }
            transmit.Alone = !on && aloneBefore;
            modeBar.Joined = on;
            layout.ResumeLayout(true);
            FitLayout();
            if (!on) FitColumns();
        };
        // Wird die Seite niedriger, zuerst den Inhalt kürzen: Sonst blitzt der Rollbalken auf und alles ordnet sich dreimal an
        shrinkTo = height => { if (layout.Height > Math.Max(least, height)) layout.Height = Math.Max(least, height); };
                modeBar.ContentWidthChanged += FitLayout;
        WsprBelow.ControlAdded += (_, _) => FitLayout();
        viewport.SizeChanged += (_, _) => FitLayout();
        transmit.Transmitted += OnTransmitted;
        transmit.VariantChosen += name => SelectDecoder(selection with { Variant = name }, clearSpectrum: false);
        transmit.Keyed += () => { txSpectrum = null; txTimer.Start(); ShowSentAudio(); };
        txTimer.Tick += (_, _) => ShowSentAudio();
        Controls.Add(viewport);
        Controls.Add(modeBar.TopRow); // außerhalb des rollenden Bereichs: Betriebsart bleibt immer sichtbar
        UpdateModeLabel();
        spectrum.EnableTuning(selection.CanSelectAudio);
        UpdateResultTabs();
        spectrum.FrequencySelected += SelectAudioFrequency;
        devices.Visible = false;
        transmit.OutputChanged += ShowPair;
        pair.HandleCreated += (_, _) => Theme.ApplyScrollbars(pair, Theme.Current.IsDark);
        pair.SelectedIndexChanged += (_, _) =>
        {
            if (filling) return;
            if (pair.SelectedItem is AudioPair both) ChoosePair(both);
            else if (pair.SelectedItem is string) { AudioPair.SaveSeparate(wantSeparate = true); ShowPair(); }
        };
        refresh.Click += (_, _) => { retryAt = 0; Watch(); };
        devices.HandleCreated += (_, _) => Theme.ApplyScrollbars(devices, Theme.Current.IsDark);
        devices.SelectedIndexChanged += (_, _) =>
        {
            if (filling) return;
            if (devices.SelectedItem is PairEntry entry) ChoosePair(entry.Pair);
            else if (devices.SelectedItem is AudioInputDevice device) ChooseInput(device);
        };
        watch.Tick += (_, _) => Watch();
        reset.Click += (_, _) => ResetRecognition();
        saveImage.Click += (_, _) => SaveImage(this);
        timer.Tick += (_, _) => ReadResults();
        VisibleChanged += (_, _) =>
        {
            // Erst mit dem ersten Öffnen des Reiters; danach läuft der Empfang auch in anderen Reitern weiter
            if (!Visible || FindForm() is null) return;
            watch.Start();
            Watch();
        };
        UpdateButtons();
    }

    // ---------------------------------------------------------------- Empfang läuft von selbst

    private readonly System.Windows.Forms.Timer watch = new() { Interval = 1000 };
    private const int RetryMs = 3000, SilenceMs = 3000;
    /// <summary>In dieser Sitzung gewählter bzw. früher gespeicherter Eingang; "" = keiner.</summary>
    private string chosen = "", savedInput = LoadInput();
    private bool filling, network, noSound;
    private long retryAt;

    /// <summary>Empfang selbst starten und am Laufen halten; aus nur im Selbsttest und bei der Bildvorschau.</summary>
    internal bool Automatic = true;

    private void ChooseInput(AudioInputDevice device)
    {
        chosen = device.Name;
        SaveInput(device.Name);
        retryAt = 0;
        if (capture?.Device.Name != device.Name) capture?.Stop.Cancel(); // neuer Eingang: Empfang gleich dort fortsetzen
        Watch();
        ShowPair();
    }

    /// <summary>In der getrennten Auswahl: zurück zu einem gemeinsamen Gerät.</summary>
    private sealed record PairEntry(AudioPair Pair) { public override string ToString() => L.F("Gemeinsam: {0}", Pair.Name); }

    private void ChoosePair(AudioPair both)
    {
        // erst die Ausgabe: Geht das nicht (Sendung läuft), bleibt alles beim Alten
        if (transmit.ChooseOutput(both.Output))
        {
            AudioPair.SaveSeparate(wantSeparate = false);
            ChooseInput(both.Input);
        }
        ShowPair();
    }

    /// <summary>Auswahlfelder nach dem richten, was wirklich eingestellt ist; das gemeinsame Feld behauptet nie ein anderes Gerät.</summary>
    private void ShowPair()
    {
        if (pair.DroppedDown || filling || !inputsKnown) return;
        var inputs = devices.Items.OfType<AudioInputDevice>().ToArray();
        var input = devices.SelectedItem as AudioInputDevice ?? Array.Find(inputs, d => d.Name == chosen);
        var output = transmit.Output;
        pairs = AudioPair.Find(inputs, transmit.Outputs, IcomNetAudio.Selected);
        bool split = AudioPair.Separate(wantSeparate, pairs, input, output) && (inputs.Length > 0 || transmit.Outputs.Length > 0);
        var current = split ? null : AudioPair.Current(pairs, input, output);
        filling = true;
        object[] items = [.. pairs, L.T("Getrennt wählen …")];
        if (!pair.Items.Cast<object>().SequenceEqual(items)) { pair.Items.Clear(); pair.Items.AddRange(items); }
        if (!Equals(pair.SelectedItem, current)) pair.SelectedItem = current;
        object[] list = [.. inputs, .. pairs.Select(p => new PairEntry(p))];
        if (!devices.Items.Cast<object>().SequenceEqual(list)) { devices.Items.Clear(); devices.Items.AddRange(list); devices.SelectedItem = input; }
        else if (!Equals(devices.SelectedItem, input)) devices.SelectedItem = input;
        filling = false;
        deviceTips.SetToolTip(pair, current is null ? L.T("Ton vom und zum Gerät")
            : L.F("Empfang: {0}", current.Input.Name) + "\n" + L.F("Senden: {0}", current.Output.Name));
        if (split == separate) return;
        separate = split;
        pair.Visible = !split;
        devices.Visible = split;
        transmit.ShowSeparate(split);
        fitLayout?.Invoke();
    }

    /// <summary>Jede Sekunde: Ein- und Ausgänge abgleichen, Empfang starten, nach einem Abriss neu versuchen.</summary>
    private void Watch()
    {
        if (!Automatic || !watch.Enabled) return;
        if (network != IcomNetAudio.Selected) { network = IcomNetAudio.Selected; chosen = ""; retryAt = 0; } // anderer Weg zum Gerät
        if (!devices.DroppedDown && !pair.DroppedDown) { transmit.WatchOutputs(); RefreshDevices(); }
        var wanted = devices.SelectedItem as AudioInputDevice;
        if (capture is { } running)
        {
            if (running.Stop.IsCancellationRequested) return;
            if (wanted?.Name != running.Device.Name) running.Stop.Cancel();
            else ShowSilence(running);
        }
        else if (wanted is not null && Environment.TickCount64 >= retryAt) StartReception(wanted);
    }

    /// <summary>Der Eingang ist offen, liefert aber nichts (z. B. WLAN-Verbindung weg): einmal melden, danach wieder „aktiv“.</summary>
    private void ShowSilence(ReceptionSession running)
    {
        if (transmit.OnAir) running.LastSamples = Environment.TickCount64; // beim Senden kommt je nach Gerät kein Ton
        bool silent = Environment.TickCount64 - running.LastSamples > SilenceMs;
        if (silent == noSound) return;
        noSound = silent;
        ShowReception(ReceptionText());
    }

    /// <summary>Der Text der Statuszeile gehört zur gewählten Betriebsart (Decoder, JS8-Stationen, Bild) und nicht zum Empfang allgemein.</summary>
    private bool statusOfMode;
    private void ShowReception(string value) => (status.Text, statusOfMode) = (value, false);
    private void ShowModeStatus(string value) => (status.Text, statusOfMode) = (value, true);

    /// <summary>Stand des Empfangs, unabhängig von der Betriebsart; leer ohne laufenden Empfang.</summary>
    private string ReceptionText() => capture is not { } running || running.Stop.IsCancellationRequested ? ""
        : noSound ? L.F("Kein Ton von „{0}“. Der Empfang geht von selbst weiter, sobald wieder Ton kommt.", running.Device.Name)
        : running.Rate == 0 ? L.T("Audioeingang wird geöffnet …")
        : ActiveText(running);

    private static string ActiveText(ReceptionSession running) => L.F("Audioempfang aktiv  ·  {0}  ·  {1:0.#} kHz", running.Device.Name, running.Rate / 1000d);

    /// <summary>Selbst gewählter Eingang, sonst WLAN, sonst der gespeicherte, sonst der einzige „USB Audio CODEC“. Nie ein beliebiges Mikrofon.</summary>
    internal static AudioInputDevice? PreferredInput(AudioInputDevice[] all, string chosen, string saved, bool network)
    {
        var codecs = all.Where(d => d.Name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase)).ToArray();
        return all.FirstOrDefault(d => chosen.Length > 0 && d.Name == chosen)
            ?? (network ? DigitalAudioInput.NetworkDevice : null)
            ?? all.FirstOrDefault(d => saved.Length > 0 && d.Name == saved && d.Id != IcomNetAudio.DeviceId)
            ?? (codecs.Length == 1 ? codecs[0] : null);
    }

    /// <summary>Toneingang, den dieser Reiter gerade benutzt oder benutzen würde; null = keiner eindeutig. Auch für das Mithören im Reiter Baken.</summary>
    internal AudioInputDevice? CurrentInput => PreferredInput(DigitalAudioInput.ListDevices(), chosen, savedInput, IcomNetAudio.Selected);

    private static string InputFile => AppPaths.WindowFile("digital-empfang.txt");

    private static string LoadInput()
    {
        try { return File.Exists(InputFile) ? File.ReadAllText(InputFile).Trim() : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private void SaveInput(string name)
    {
        if (name == DigitalAudioInput.NetworkDevice.Name) return; // folgt der Verbindung
        savedInput = name;
        try { SafeFile.WriteAllLines(InputFile, [name]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void RefreshDevices()
    {
        var entries = DigitalAudioInput.ListDevices();
        var wanted = PreferredInput(entries, chosen, savedInput, IcomNetAudio.Selected);
        if (!devices.Items.OfType<AudioInputDevice>().SequenceEqual(entries) || !Equals(devices.SelectedItem, wanted))
        {
            filling = true;
            devices.Items.Clear();
            devices.Items.AddRange(entries.Cast<object>().ToArray());
            devices.SelectedItem = wanted;
            filling = false;
        }
        inputsKnown = true;
        ShowPair();
        if (capture is not null || wanted is not null) return;
        ShowReception(entries.Length == 0 ? L.T("Windows meldet keine Audioeingänge.")
            : RigProfiles.Brand(L.T("Audioeingang auswählen. Der FT-991A heißt in Windows meist „USB Audio CODEC“.")));
    }

    /// <summary>Empfang läuft und wird nicht gerade beendet.</summary>
    internal bool Receiving => capture is { } running && !running.Stop.IsCancellationRequested && !running.Work.IsCompleted;
    /// <summary>Für den Selbsttest.</summary>
    internal DigitalModeBar Table => modeBar;
    internal DigitalSpectrum Spectrum => spectrum;

    /// <summary>Bisherige Ergebnisse bleiben stehen, auch nach einem Abriss.</summary>
    private void StartReception(AudioInputDevice device)
    {
        CheckClock();
        var running = new ReceptionSession(selection, device) { SstvMode = SstvMode };
        capture = running;
        textFormatter.Reset();
        StartLine();
        ShowSelectedAudio();
        detection = null;
        noSound = false;
        UpdateModeLabel();
        if (retryAt == 0) ShowReception(L.T("Audioeingang wird geöffnet …")); // bei neuen Versuchen die Ursache stehen lassen

        running.Work = Task.Factory.StartNew(() => Receive(device, running), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        timer.Start();
        UpdateButtons();
    }

    private void Receive(AudioInputDevice device, ReceptionSession running)
    {
        var token = running.Stop.Token;
        DecoderEngine engine = null!;
        DecoderSelection current = null!;
        int rate = 0;
        SharedAudioInput.Read(device, token, sampleRate =>
        {
            rate = sampleRate;
            current = running.Selection;
            engine = CreateDecoder(rate, running, current);
            running.Rate = sampleRate;
            running.LastSamples = Environment.TickCount64;
            running.Results.Enqueue(() => { retryAt = 0; ShowReception(ActiveText(running)); });
        }, samples =>
        {
            running.LastSamples = Environment.TickCount64;
            running.Heard += samples.Length;
            var next = running.Selection;
            if (!ReferenceEquals(next, current))
            {
                current = next;
                engine = CreateDecoder(rate, running, current);
            }
            engine.SelectSstv(running.SstvMode);
            // Das eigene Signal (Mithören, Monitor) nicht auswerten: Stille, damit die Zeitzählung der Decoder weiterläuft
            if (transmit.OnAir) quietUntil = Environment.TickCount64 + QuietAfterTxMs;
            engine.Process(Environment.TickCount64 < quietUntil ? new short[samples.Length] : samples);
        });
    }

    /// <summary>So lange nach dem Sendeende kann noch eigener Ton ankommen (Verzögerung der Soundkarte bzw. des WLAN).</summary>
    private const int QuietAfterTxMs = 300;

    /// <summary>Eigenen Sendeton im Spektrum zeigen; nach dem Ende zurück auf Empfang.</summary>
    private void ShowSentAudio()
    {
        if (transmit.SentAudio(8192) is not { } audio)
        {
            txTimer.Stop();
            spectrum.SetTransmitting(false);
            return;
        }
        if (txSpectrum is null || txRate != audio.Rate) { txSpectrum = new DisplaySpectrum(audio.Rate); txRate = audio.Rate; }
        spectrum.SetTransmitting(true);
        int recent = Math.Min(audio.Samples.Length, audio.Rate / 10);
        double sum = 0;
        for (int i = audio.Samples.Length - recent; i < audio.Samples.Length; i++) sum += audio.Samples[i] * (double)audio.Samples[i];
        spectrum.UpdateData(txSpectrum.Process(audio.Samples), (float)(Math.Sqrt(sum / recent) / short.MaxValue));
    }

    private DecoderEngine CreateDecoder(int rate, ReceptionSession running, DecoderSelection configuration)
    {
        var engine = new DecoderEngine(configuration.Settings(rate)) { FtxCalls = ftxCalls };
        engine.SetAutoCwFrequency(configuration.SelectedAudioHz);
        engine.SelectSstv(running.SstvMode);
        int faxRow = 0;
        void Report(Action action) => running.Report(configuration, action);
        void Status(string value) => Report(() => ShowModeStatus(value));

        engine.AutoStatusChanged += Status;
        engine.WsprStatusChanged += Status;
        if (configuration.Mode != "JS8") engine.FtxStatusChanged += Status; // JS8 zeigt dort die Zahl der Stationen
        engine.FtxClockSuspect += _ => Report(() => CheckClock(true));
        engine.WsprSpotDecoded += spot => Report(() => AddWsprSpot(spot));
        engine.FtxSpotDecoded += spot => Report(() => AddFtxSpot(spot));
        engine.FtxSlotDecoded += (time, final) => Report(() => OnSlotDecoded(time, final));
        engine.FaxStatusChanged += Status;
        engine.SstvStatusChanged += Status;
        engine.TextDecoded += value => Report(() => textFormatter.Append(value, pendingText));
        engine.AutoModeDetected += result => Report(() =>
        {
            detection = result;
            spectrum.MarkTones(result.PrimaryFrequency, result.SecondaryFrequency);
            mode.Text = $"{result.Mode}  ·  {result.Confidence} %  ·  {result.Summary}";
            ShowResult(result.Mode is DecodeMode.FAX or DecodeMode.SSTV);
        });
        engine.FaxImageStarted += width =>
        {
            faxRow = 0;
            Report(() => StartImage(width, 0, L.T("Wetterfax")));
        };
        engine.FaxLineReady += data =>
        {
            int row = faxRow++;
            Report(() => AddImageLine(row, data));
        };
        engine.SstvImageStarted += (format, width, height) =>
            Report(() => StartImage(width, height, format));
        engine.ImageProven += () => Report(() => { if (kept is not null) kept.Proven = true; });
        engine.SstvLineReady += (row, data) => Report(() => AddImageLine(row, data));

        int frames = 0;
        engine.SpectrumReady += (bins, rms) =>
        {
            if (++frames % 4 != 0) return;
            double time = running.Heard / (double)rate;
            Report(() => { if (Visible && !spectrum.Transmitting) spectrum.Receive(bins, rms, time); });
        };
        return engine;
    }

    /// <summary>Senden und selbsttätigen Ablauf beenden (Esc, auch aus anderen Reitern). true = es gab etwas zu beenden.</summary>
    internal bool StopTransmission() => transmit.StopTransmission();

    /// <summary>Neue Größe (Fenster, Protokoll auf oder zu): Die Bereiche hängen voneinander ab, gezeichnet wird nur die fertige Anordnung.</summary>
    protected override void OnResize(EventArgs e)
    {
        using var pause = new RedrawPause(this);
        shrinkTo?.Invoke(DisplayRectangle.Height - modeBar.TopRow.Height);
        base.OnResize(e);
    }

    /// <summary>Esc beendet das Senden, egal wo im Reiter der Eingabefokus steht.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        => keyData == Keys.Escape && transmit.StopTransmission() || base.ProcessCmdKey(ref msg, keyData);

    /// <summary>Eigene Sendung im Ergebnis vermerken: Text (CW, RTTY, PSK31) bzw. Meldungsliste (FT8, FT4).</summary>
    private void OnTransmitted(TxSignal signal)
    {
        wsprOnAir = signal.Mode == "WSPR";
        if (signal.Mode == "SSTV") return; // Bild statt Text: gehört nicht in Funkverkehr und Kontaktablauf
        var now = TimeSync.UtcNow;
        if (signal.Mode == "JS8")
        {
            if (signal.Part == 1 || sentPower is null) sentPower = new TxPowerNote();
            js8.Log.Sending(signal, transmit.SendStart?.AddSeconds(-signal.StartOffset) ?? now, sentPower);
            return;
        }
        var spot = new FtxSpot(signal.Mode, now, 0, 0, signal.LowHz, SentMark + signal.Text) { Power = sentPower = new TxPowerNote() };
        if (signal.Mode is "FT8" or "FT4") AddFtxSpot(spot);
        else if (signal.Mode != "WSPR")
        {
            qso.Add(spot);
            StartLine();
            text.AppendText($"[{SentMark}{now:HH:mm}] {signal.Text}{Environment.NewLine}");
            textFormatter.Reset();
            if (contestView is { On: true }) { contestView.Sent(signal.Text); return; } // führt seinen Kontakt und sein Log selbst
        }
        long hz = rig.CurrentFrequencyHz;
        if (signal.Mode is "FT8" or "FT4") Contacts.Ftx(signal.Mode, signal.Text, true, now.UtcDateTime, hz > 0 ? hz + (long)signal.LowHz : 0, TxGuard.Callsign);
        else if (signal.Mode != "WSPR") Contacts.Text(signal.LogMode, signal.Text, flow.Partner, now.UtcDateTime, hz);
        if (flow.AdoptReport(signal.Text, TxGuard.Callsign)) PrepareStep(false);
        // Der Ablauf kann inzwischen einen Schritt weiter sein als die eben begonnene Sendung
        runner.Sent(signal.Text, flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator), transmit.SendStart ?? now);
        flow.Sent(signal.Text, TxGuard.Callsign, ShortwaveInfo.MyLocator);
        ShowRunner();
    }

    private TxPowerNote? sentPower;

    /// <summary>Sendung zu Ende: Jetzt steht ihre Leistung fest.</summary>
    private void NotePower()
    {
        sentPower?.Set(transmit.MeasuredPower, transmit.MeasuredWatts, transmit.SetWatts);
        sentPower = null;
        qso.ShowPower();
    }

    // ---------------------------------------------------------------- FT8/FT4: Kontakt läuft nach dem ersten „Senden“ selbst weiter

    /// <summary>Verbindung, mit der das Warten auf die Gegenstation begonnen hat.</summary>
    private object? waitSession;
    /// <summary>Eigener Ton, solange er vom Programm auf die Frequenz der Gegenstation gesetzt ist; -1 = von ihr unabhängig.</summary>
    private int followedTone = -1;
    private string WaitHint => L.F("Es wird nichts gesendet, bis {0} frei ist. Esc beendet das Warten.", flow.Partner);

    private void TickRunner()
    {
        if (runner.Waiting && !ReferenceEquals(rig.Session, waitSession) && !transmit.Active) { StopRunner(L.T("Warten beendet: Die Verbindung zum Gerät wurde unterbrochen.")); return; }
        if (!transmit.Active && runner.Tick(TimeSync.UtcNow) == QsoAction.Ask) ShowRunner(AskHint);
        else qso.ShowWait();
    }

    private static string AskHint => L.T("Es wird nichts mehr gesendet, bis du rechts die Rückfrage beantwortest.");

    private void OnSlotDecoded(DateTimeOffset time, bool final = true)
    {
        if (selection.Mode == "JS8") { js8.Log.Expire(time); return; }
        if (transmit.Active) return;
        if (runner.Waiting)
        {
            TickRunner(); // Frist abgelaufen oder Verbindung weg: jetzt nicht mehr rufen
            if (!runner.Waiting || (TimeSync.UtcNow - time).TotalSeconds > 3 * TxSignal.PeriodOf(selection.Mode)) return; // z. B. nach dem Ruhezustand: veraltet
        }
        bool waited = runner.Waiting;
        var action = runner.SlotDecoded(time, final);
        if (waited && !runner.Waiting) ShowRunner();
        switch (action)
        {
            case QsoAction.Wait:
                waitSession = rig.Session;
                ShowRunner(WaitHint);
                break;
            case QsoAction.Send:
                if (flow.Dxpedition && flow.Step == QsoStep.RogerReport) transmit.SetFtxTone(FoxTone.Answer(foxHz, runner.Step == flow.Step ? runner.Attempts : 0));
                switch (transmit.SendNext(flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator), runner.Parity))
                {
                    case false: StopRunner(); break; // Grund steht in der Statuszeile
                    case null: runner.TooLate(TimeSync.UtcNow); break;
                }
                break;
            case QsoAction.Finish:
                flow.Finish();
                ShowRunner(flow.Summary);
                break;
            case QsoAction.Ask:
                ShowRunner(AskHint);
                break;
        }
    }

    // ---------------------------------------------------------------- DXpedition (Fox/Hound)

    /// <summary>Tonfrequenz, auf der die DXpedition mir den Rapport gesendet hat.</summary>
    private double foxHz;

    // ---------------------------------------------------------------- RTTY-Contest

    private Contests.RttyContestView? contestView;
    private Action<bool>? placeContest;
    /// <summary>Stand des Contests; Logbuch und Simulation verbindet das Hauptfenster.</summary>
    internal readonly Contests.ContestState Contest = new();
    internal Contests.RttyContestView? ContestView => contestView;
    internal bool ContestOn => contestView is { On: true };

    private void SetContest(bool on)
    {
        using var pause = new RedrawPause(this);
        if (on)
        {
            if (contestView is null)
            {
                contestView = new Contests.RttyContestView(rig, transmit, Contest, new Contests.ContestSetup());
                contestView.Info += text => ImageInfo?.Invoke(text, false);
                contestView.HeadChanged += () => modeBar.ContestBar.Show(Contest.Contest, contestView.When, Contests.RttyContest.Sample(Contest.Contest));
                modeBar.ContestBar.Chosen += contestView.Choose;
                modeBar.ContestBar.SetupClicked += contestView.EditSetup;
                contestView.ApplyTheme();
            }
            SelectDecoder(new DecoderSelection("RTTY")); // 45,45 Baud und 170 Hz, auch nach einer Frequenz des Wetterdienstes
            contestView.Start();
            placeContest!(true);
            contestView.ApplyTheme();
        }
        else if (contestView is not null)
        {
            contestView.Stop();
            placeContest!(false);
        }
    }

    /// <summary>F1 bis F8 und Strg + Enter im Contest-Modus. Eine gehaltene Taste zählt nur einmal. true = Taste ist verbraucht.</summary>
    internal bool ContestKey(Keys key, bool repeated)
    {
        if (!Visible || !ContestOn) return false;
        if (key is >= Keys.F1 and <= Keys.F8) { if (!repeated) contestView!.Press(key - Keys.F1 + 1); return true; }
        if (key == (Keys.Control | Keys.Enter)) { if (!repeated) contestView!.LogNow(); return true; }
        return false;
    }

    /// <summary>Beispiel für Bilder und Selbsttest: mitten im ARRL RTTY Roundup. In das Logbuch wird nichts geschrieben.</summary>
    internal void DemoRttyContest(bool empty = false)
    {
        TxGuard.SetCallsign("W9XYZ");
        modeBar.Mode = "RTTY";
        TestSelect("RTTY");
        rig.OnStatus(new RadioStatus { Valid = true, Channel = "000", FrequencyHz = 14085000, Mode = '6', State = '0', SMeter = 90 });
        var now = new DateTime(2027, 1, 2, 20, 42, 0, DateTimeKind.Utc);
        var log = new List<Logbook.QsoRecord>();
        Contest.Now = () => now;
        Contest.Simulation = () => false;
        Contest.Logbook = _ => log;
        Contest.Save = log.Add;
        var roundup = Contests.RttyContest.All.First(c => c.Id == "arrl-rtty");
        (string Call, string Got, long Hz)[] worked =
        [
            ("K1ABC", "MA", 7045000), ("EA4XYZ", "012", 7045000), ("UA3XYZ", "031", 7046000), ("SP9XYZ", "027", 7044000), ("N4XYZ", "GA", 14086000), ("VE3XYZ", "ON", 14086000),
            ("JA1XYZ", "044", 14088000), ("OK1XYZ", "052", 14084000), ("I2XYZ", "061", 14085000), ("K1ABC", "MA", 14085000), ("W6XYZ", "CA", 14085000)
        ];
        if (!empty) for (int i = 0; i < worked.Length; i++)
            log.Add(Contests.RttyContest.Record(roundup, true, worked[i].Call, "599", Contests.RttyContest.Number(i + 1), worked[i].Got, worked[i].Hz, now.AddMinutes(-9 * (worked.Length - i))));
        modeBar.Contest = true;
        contestView!.Choose(roundup);
        contestView.Renew(true);
        contestView.ShowWaiting();
        if (empty) return;
        contestView.Receive("RYRY CQ TEST K1ABC K1ABC CQ\nCQ TEST G4XYZ G4XYZ CQ\n");
        contestView.Sent("W9XYZ W9XYZ");
        contestView.Receive("\nW9XYZ 599 087 087 G4XYZ\n");
        contestView.FeedClick("G4XYZ");
        contestView.FeedClick("087");
    }

    private void SetDxpedition(bool on)
    {
        StopRunner();
        flow.Dxpedition = tiles.Callers.Dxpedition = on;
        flow.Reset(selection.Mode);
        tiles.Clear();
        transmit.ClearPrepared();
        transmit.Dxpedition = on;
        ShowCallTone();
        qso.ShowFlow();
        SendTxBand();
        if (on) transmit.Say(L.T("DXpedition-Modus: Frequenz der DXpedition einstellen, dann eine ihrer Meldungen anklicken."));
    }

    /// <summary>Verbindung und Zustand, für die die Sendebandbreite geregelt ist, und die laufende Anfrage dazu.</summary>
    private (object? Session, bool On) bandDone, bandAsked;
    private DateTime bandAskedAt;

    /// <summary>
    /// Sendebandbreite am Gerät an den DXpedition-Modus anpassen, auch nach einem neuen Verbinden; ohne den Modus zurück, was noch verstellt ist.
    /// Während des Sendens nicht, dann mit einem der nächsten Statuswerte.
    /// </summary>
    private void SendTxBand()
    {
        var now = (rig.Session, flow.Dxpedition);
        if (now == bandDone) return;
        if (now.Session is null) // getrennt: Mit der nächsten Verbindung wird neu gefragt
        {
            if (bandDone.Session is not null) ShowTxBand(null);
            bandDone = bandAsked = default;
            return;
        }
        ShowTxBand(null);
        if (RigProfiles.Current.TxBandKey is null)
        {
            bandDone = now;
            if (flow.Dxpedition && RigProfiles.Current.CanTransmit) modeBar.SetBandNote(L.F("Sendebandbreite für Daten: beim {0} keine Einstellung bekannt", RigProfiles.Current.Name), false);
            return;
        }
        if (now == bandAsked && (DateTime.UtcNow - bandAskedAt).TotalSeconds < 5) return; // Antwort steht noch aus
        if (rig.FitTxBand(flow.Dxpedition)) (bandAsked, bandAskedAt) = (now, DateTime.UtcNow);
    }

    private void OnTxBand(TxBandState state)
    {
        if (state.On != flow.Dxpedition || state.Outcome == TxBandOutcome.Busy) return; // sendet gerade: SendTxBand fragt wieder
        bandDone = (rig.Session, state.On);
        ShowTxBand(state);
        if (runner.Active || flow.Step == QsoStep.Call) SetDxpeditionTone(); // die obere Grenze kann den Ton zum Anrufen verschieben
    }

    private void ShowTxBand(TxBandState? state)
    {
        spectrum.CallTop = FoxTone.Top(state is { On: true } ? state.High : 0);
        if (state is not { On: true }) { modeBar.SetBandNote(state is { Outcome: TxBandOutcome.Failed } ? L.T("Sendebandbreite nicht zurückgestellt, siehe Menü-Einstellungen") : "", true); return; }
        string range = state.High > 0 ? $"{state.Low} – {state.High} Hz" : $"{state.Low} Hz";
        modeBar.SetBandNote(state.Outcome switch
        {
            TxBandOutcome.Fits => L.F("Sendebandbreite {0}: passt", range),
            TxBandOutcome.Widened => L.F("Sendebandbreite jetzt {0}, danach wieder ab {1} Hz", range, state.BeforeLow),
            _ => L.T("Sendebandbreite nicht geregelt, am Gerät ab 300 Hz einstellen")
        }, state.Outcome == TxBandOutcome.Failed);
    }

    private void ShowCallTone() => spectrum.CallTone = flow.Dxpedition ? transmit.Prepared.Tone : 0;

    /// <summary>Sendeton zum Schritt: Anruf über 1000 Hz auf einer freien Stelle, R+Rapport auf der Frequenz der DXpedition.</summary>
    private void SetDxpeditionTone()
    {
        if (!flow.Dxpedition || flow.Partner.Length == 0) return;
        if (flow.Step != QsoStep.Call)
        {
            transmit.SetToneFloor(200);
            if (flow.Step == QsoStep.RogerReport && foxHz > 0) transmit.SetFtxTone(foxHz);
            return;
        }
        // Der eigene Ton bleibt, solange er im Bereich liegt und dort zuletzt kein anderer gerufen hat
        var now = TimeSync.UtcNow;
        var others = ftxSpots.TakeWhile(s => (now - s.Time).TotalSeconds < 90).Where(s => !FtxLook.IsSent(s)).Select(s => s.AudioHz).ToArray();
        if (!FoxTone.Usable(transmit.Prepared.Tone, others, spectrum.CallTop)) transmit.SetFtxTone(FoxTone.Free(others, spectrum.CallTop));
        transmit.SetToneFloor(FoxTone.CallFrom);
    }

    private void StopRunner(string? message = null)
    {
        runner.Stop();
        ShowRunner(message);
    }

    private void ShowRunner(string? message = null)
    {
        transmit.Following = runnerTimer.Enabled = runner.Active || runner.Waiting;
        qso.ShowFlow();
        if (message is not null) transmit.Say(message);
    }

    private const string SentMark = QsoPanel.SentMark;

    // ---------------------------------------------------------------- Rufe beantworten (bereitet nur vor, gesendet wird mit „Senden“)

    private static string BeaconHint => L.T("WSPR ist Bakenbetrieb, eine Antwort ist nicht vorgesehen. Für Verbindungen oben FT8 oder FT4 wählen.");

    /// <summary>Station, deren Antwort der letzte Klick auf eine Kachel ohne Einwand vorbereitet hat, sonst leer.</summary>
    private string tileCall = "";

    /// <summary>
    /// Doppelklick auf eine Kachel (Wunsch DG1MLK 2026-12-29): Der erste Klick hat die Antwort vorbereitet, der zweite wirkt wie „Senden“.
    /// Nicht, wenn der erste Klick etwas einzuwenden hatte (z. B. schon gearbeitet) oder inzwischen etwas anderes vorbereitet ist.
    /// </summary>
    private void CallAtOnce(string call)
    {
        bool same = tileCall == call && flow.Partner == call && transmit.Prepared.Text == flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator);
        tileCall = "";
        if (same) transmit.SendPrepared();
    }

    /// <summary>FT8/FT4: Klick auf eine Meldung. true = Antwort steht ohne Warnung bereit.</summary>
    private bool AnswerSpot(FtxSpot spot)
    {
        if (spot.Message.StartsWith(SentMark, StringComparison.Ordinal)) return false;
        if (spot.Mode != selection.Mode) { transmit.Say(L.F("Das ist eine {0}-Meldung: Zum Antworten oben {0} wählen.", spot.Mode)); return false; }
        if (spot.Time < bandSince) { transmit.Say(L.T("Diese Meldung ist älter als der letzte Bandwechsel. Bitte eine neuere anklicken.")); return false; }
        if (!transmit.CheckReady()) return false;
        // Anrufer der DXpedition sind keine Gegenstation
        if (flow.Dxpedition && !spot.Message.StartsWith("CQ ", StringComparison.Ordinal) && !QsoFlow.IsFor(spot.Message, TxGuard.Callsign) && FtxLocator(spot.Message).Length > 0)
        {
            transmit.Say(L.T("Das ist ein anderer Anrufer. Klick eine Meldung der DXpedition an."));
            return false;
        }
        if (!flow.Click(spot, TxGuard.Callsign)) { transmit.Say(L.T("In dieser Meldung steht kein Rufzeichen, das sich anrufen lässt.")); return false; }
        StopRunner();
        qso.Add(spot);
        // Wer mich ruft, hört auf meiner Sendefrequenz; eine andere Station rufe ich auf ihrer eigenen an
        if (flow.Dxpedition) foxHz = flow.Step == QsoStep.RogerReport ? spot.AudioHz : 0;
        else if (!QsoFlow.IsFor(spot.Message, TxGuard.Callsign)) transmit.SetFtxTone(spot.AudioHz);
        followedTone = flow.Dxpedition || QsoFlow.IsFor(spot.Message, TxGuard.Callsign) ? -1 : transmit.Prepared.Tone;
        transmit.SetOppositeSlot(spot);
        PrepareStep(true);
        return !WarnWorkedBefore();
    }

    /// <summary>Vor einem Anruf warnen, wenn die Station vor Kurzem schon auf diesem Band im Logbuch steht. Nur ein Hinweis, „Senden“ bleibt möglich.</summary>
    private bool WarnWorkedBefore()
    {
        if (flow.Step != QsoStep.Call || transmit.Active || Logbook.Adif.BandOf(rig.CurrentFrequencyHz) is not { Length: > 0 } band || WorkedBefore(flow.Partner, band) is not { Start: { } at } earlier) return false;
        transmit.Warn(L.F("Schon gearbeitet: {0} am {1} UTC auf {2} in {3}. „Senden“ ruft trotzdem an.", earlier.Call, at.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture), band, earlier.Mode));
        return true;
    }

    /// <summary>CW, RTTY, PSK31: Klick auf ein Rufzeichen im Text.</summary>
    private void AnswerText(int index)
    {
        string content = text.Text, call = QsoFlow.CallAt(content, index);
        if (call.Length == 0 || call == TxGuard.Callsign) return;
        int from = content.LastIndexOf('\n', index) + 1, to = content.IndexOf('\n', index);
        string line = content[from..(to < 0 ? content.Length : to)];
        if (line.Contains(" WSPR ", StringComparison.Ordinal) && line.Contains(" dBm", StringComparison.Ordinal)) { transmit.Say(BeaconHint); return; }
        if (!TxSignal.IsText(selection.Mode)) { transmit.Say(L.T("Zum Antworten oben die Betriebsart der Station wählen (CW, RTTY, PSK31, MFSK oder Olivia).")); return; }
        if (!transmit.CheckReady() || !flow.ClickText(content, index, TxGuard.Callsign)) return;
        PrepareStep(true);
        WarnWorkedBefore();
    }

    /// <summary>Eigenen Text in das Sendefeld setzen; ist noch keiner gespeichert, zuerst eingeben lassen.</summary>
    private void InsertOwnText()
    {
        if (OwnText.Load() is not { Length: > 0 } saved) { EditOwnText(true); return; }
        if (!transmit.CheckReady()) return;
        transmit.Prepare(saved, true);
        if (transmit.ProblemOf(saved) is { Length: > 0 } problem) transmit.Warn(problem);
        qso.OwnTextChosen = true;
        qso.ShowFlow();
    }

    /// <summary>Für den Selbsttest und Bilder: Eingabe statt des Fensters; null = abgebrochen.</summary>
    internal Func<string, string?>? TestOwnText;

    private void EditOwnText(bool insert)
    {
        // Während einer Sendung kein Fenster davor: Esc muss sie beenden können
        if (transmit.Active) { transmit.CheckReady(); return; }
        string? value;
        if (TestOwnText is { } test) value = test(OwnText.Load());
        else
        {
            using var dialog = new OwnTextDialog(OwnText.Load(), transmit.ProblemOf);
            value = dialog.ShowDialog(FindForm()) == DialogResult.OK ? dialog.Value : null;
        }
        if (value is null) return;
        try { OwnText.Save(value); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { transmit.Warn(L.F("Der Text wurde nicht gespeichert: {0}", ex.Message)); return; }
        if (insert && OwnText.Load().Length > 0) InsertOwnText();
    }

    /// <summary>Text des aktuellen Schritts in das Sendefeld. replace: auch selbst Geschriebenes ersetzen (nach einem Klick).</summary>
    private void PrepareStep(bool replace)
    {
        SetDxpeditionTone();
        qso.OwnTextChosen = false;
        transmit.Prepare(flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator), replace);
        qso.ShowFlow();
        tiles.Renew();
    }

    /// <summary>Zeichen unter dem Mauszeiger, -1 neben dem Text.</summary>
    private int TextIndexAt(Point point)
    {
        if (text.TextLength == 0) return -1;
        int index = text.GetCharIndexFromPosition(point);
        var at = text.GetPositionFromCharIndex(index);
        return point.X >= at.X && point.X - at.X < 2 * text.Font.Height && point.Y >= at.Y && point.Y < at.Y + text.Font.Height + 2 ? index : -1;
    }

    private void FitSplit()
    {
        if (split.Width < Px(300) || split.Panel2Collapsed) return;
        split.SplitterDistance = Math.Clamp((int)(split.Width * splitShares[ShareIndex]), Px(100), split.Width - Px(100) - split.SplitterWidth);
    }

    /// <summary>Für den Selbsttest: Meldung empfangen bzw. anklicken.</summary>
    internal void TestReceive(FtxSpot spot) => AddFtxSpot(spot);
    /// <summary>Für den Selbsttest: empfangener Text.</summary>
    internal string ReceivedText => text.Text;
    internal void TestText(string value) => text.AppendText(value);
    internal void TestSlot(DateTimeOffset time) => OnSlotDecoded(time);
    internal QsoPanel Contact => qso;
    internal QsoRunner Runner => runner;
    internal QsoFlow Flow => flow;
    internal void TestClick(FtxSpot spot) => AnswerSpot(spot);
    internal void DemoAudio()
    {
        filling = true; // bleibt so: ShowPair fasst die Auswahl dann nicht mehr an
        foreach (var box in new[] { pair, devices }) { box.Items.Clear(); box.Items.Add("Icom WLAN Audio"); box.SelectedIndex = 0; }
    }

    internal void DemoWeb(string scene)
    {
        Automatic = false;
        var rnd = new Random(3);
        if (scene == "wspr")
        {
            DemoReports();
            var t = new DateTimeOffset(TimeSync.UtcNow.Date.AddHours(19).AddMinutes(4), TimeSpan.Zero);
            foreach (var (call, grid, dbm, hz, sync, drift, back) in new[] { ("VK2XYZ", "QF56", 37, 1502.0, 38, -1.0, 4), ("EA8XYZ", "IL18", 23, 1478.0, 61, 0.0, 4), ("OH8XYZ", "KP34", 30, 1534.0, 57, 0.0, 2), ("G4XYZ", "IO91", 23, 1421.0, 72, 0.0, 2), ("K1ABC", "FN42", 37, 1465.0, 80, 0.0, 0), ("JA1XYZ", "PM95", 37, 1549.0, 41, 1.0, 0) })
                AddWsprSpot(new WsprSpot(t.AddMinutes(-back), hz, 0.3, call, grid, dbm, sync, drift));
        }
        else if (scene == "js8") DemoJs8(false);
        else if (scene == "sstv") DemoSstv();
        else if (scene == "olivia") DemoOlivia();
        else if (scene == "rtty") { }
        else DemoContact("FT8", running: true);
        // Audiobild: 8-FSK in 15-Sekunden-Takten bzw. schmale WSPR-Signale, nur gerechnet
        var tones = scene == "wspr" ? new[] { 1421, 1465, 1478, 1502, 1534, 1549 } : scene == "js8" ? new[] { 410, 640, 930, 1240, 1480, 1810, 2110 } : new[] { 410, 640, 900, 980, 1240, 1530, 1810, 2080, 2210, 2310, 2560 };
        if (scene is "sstv" or "olivia" or "rtty") tones = [];
        var level = tones.Select(_ => .012 + .1 * Math.Pow(rnd.NextDouble(), 2)).ToArray();
        for (int n = 0; n < DigitalSpectrum.History + 20; n++)
        {
            var bins = new float[256];
            for (int i = 0; i < bins.Length; i++) bins[i] = (float)(.0012 + .0016 * rnd.NextDouble());
            if (scene == "wspr" || n % 38 < 32)
                for (int k = 0; k < tones.Length; k++)
                {
                    if (scene != "wspr" && (n / 38 + k) % 3 == 0) continue;
                    double at = (tones[k] + (scene == "wspr" ? 0 : rnd.Next(8) * 6.25)) * 256 / DigitalSpectrum.MaxHz;
                    for (int i = Math.Max(0, (int)at - 3); i < Math.Min(256, at + 4); i++) bins[i] += (float)(level[k] * Math.Exp(-Math.Pow(i - at, 2) / 1.2));
                }
            for (int k = 0; scene == "olivia" && k < 8; k++)
            {
                double at = (1390.6 + 31.25 * k) * 256 / DigitalSpectrum.MaxHz, strength = .02 + .09 * rnd.NextDouble();
                for (int i = Math.Max(0, (int)at - 3); i < Math.Min(256, at + 4); i++) bins[i] += (float)(strength * Math.Exp(-Math.Pow(i - at, 2) / .8));
            }
            foreach (double hz in scene == "rtty" ? new[] { 1530.0, 1700, 2125, 2295, 2510, 2680 } : [])
                if (n % 90 < 62 || hz is 2125 or 2295)
                {
                    double at = hz * 256 / DigitalSpectrum.MaxHz, strength = (hz is 2125 or 2295 ? .09 : .025) * (.35 + .65 * rnd.NextDouble());
                    for (int i = Math.Max(0, (int)at - 3); i < Math.Min(256, at + 4); i++) bins[i] += (float)(strength * Math.Exp(-Math.Pow(i - at, 2) / .9));
                }
            for (int i = 0; scene == "sstv" && i < 256; i++)
            {
                double hz = i * DigitalSpectrum.MaxHz / 256.0;
                bins[i] += (float)(.05 * Math.Exp(-Math.Pow((hz - 1200) / 25, 2)) + (hz is > 1480 and < 2320 ? .03 * rnd.NextDouble() + .03 * Math.Exp(-Math.Pow((hz - 1750 - 120 * Math.Sin(n / 9.0)) / 160, 2)) : 0));
            }
            spectrum.UpdateData(bins, .08f);
        }
    }

    /// <summary>Gemaltes Bild (See, Berge, Antenne), kein Foto.</summary>
    private static Bitmap Painting(bool evening)
    {
        var b = new Bitmap(320, 256, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color C(int day, int night) => Color.FromArgb(255, Color.FromArgb(evening ? night : day));
        using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 320, 180), C(0x3B7DD8, 0xE8683A), C(0xBFE0F7, 0xF7B36B), 90f)) g.FillRectangle(sky, 0, 0, 320, 180);
        using (var sun = new SolidBrush(Color.FromArgb(255, 240, 180))) g.FillEllipse(sun, 42, 58, 36, 36);
        void Hill(Color c, double y, double h, double w, double p)
        {
            var points = Enumerable.Range(0, 81).Select(i => new PointF(i * 4, (float)(y - h * Math.Sin(i * 4 / w + p) - h * .4 * Math.Sin(i * 4 / w * 2.3 + p)))).Append(new PointF(320, 256)).Append(new PointF(0, 256)).ToArray();
            using var brush = new SolidBrush(c); g.FillPolygon(brush, points);
        }
        Hill(C(0x8093B8, 0x8C4A66), 128, 22, 34, .6);
        Hill(C(0x4C7355, 0x5C3150), 156, 14, 27, 2.1);
        using (var lake = new SolidBrush(C(0x4C8FC4, 0xC4775A))) g.FillRectangle(lake, 0, 176, 320, 80);
        Hill(C(0x6FA045, 0x4C4A30), 226, 7, 95, .2);
        using var pen = new Pen(Color.FromArgb(30, 30, 34), 2f);
        g.DrawLine(pen, 226, 74, 226, 222); g.DrawLine(pen, 226, 100, 190, 224); g.DrawLine(pen, 226, 100, 262, 224); g.DrawLine(pen, 180, 76, 272, 76);
        foreach (int x in new[] { 182, 204, 226, 248, 270 }) g.DrawLine(pen, x, 62, x, 90);
        return b;
    }

    private void DemoSstv()
    {
        TxGuard.SetCallsign("W9XYZ");
        clockBar.Visible = false;
        modeBar.Mode = "SSTV";
        TestSelect("SSTV");
        using (var far = SstvPicture.Compose(Painting(true), 320, 256, true, "CQ DE K1ABC", false, out _))
        {
            var rnd = new Random(5);
            StartImage(320, 256, "Martin M1");
            for (int y = 0; y < 256; y++)
            {
                var row = new byte[960];
                for (int x = 0; x < 320; x++) { var c = far.GetPixel(x, y); int k = rnd.Next(-14, 15); row[3 * x] = (byte)Math.Clamp(c.R + k, 0, 255); row[3 * x + 1] = (byte)Math.Clamp(c.G + k, 0, 255); row[3 * x + 2] = (byte)Math.Clamp(c.B + k, 0, 255); }
                AddImageLine(y, row);
            }
        }
        transmit.Picture.Take(Painting(false), "antenna.jpg");
        transmit.Prepare("K1ABC DE W9XYZ 595", true);
    }

    private void DemoOlivia()
    {
        TxGuard.SetCallsign("W9XYZ");
        clockBar.Visible = false;
        modeBar.Mode = "OLIVIA";
        TestSelect("OLIVIA");
        text.Text = "CQ CQ CQ DE K1ABC K1ABC K1ABC PSE K\r\n\r\nW9XYZ DE K1ABC\r\nGOOD EVENING, TNX FER CALL. UR RST 579 579\r\nNAME JOHN JOHN, QTH BOSTON BOSTON, LOC FN42\r\nHW CPY? W9XYZ DE K1ABC K\r\n";
        transmit.Prepare("K1ABC DE W9XYZ TNX JOHN, UR RST 589, NAME ALEX, QTH CHICAGO K", true);
    }

    internal void TestTick() => TickRunner();
    /// <summary>Für den Selbsttest: eigene FT8-Sendung vermerken, ohne zu senden.</summary>
    internal void TestSent(string message) => OnTransmitted(TxSignal.Create(new TxRequest("FT8", message, 1500), TxGuard.Callsign, out _)!);
    /// <summary>Für Bildschirmfotos: Kontakt in FT8 bzw. Text in PSK31; Rufzeichen nur für das Bild. FT991A_SNAPSHOT_ANSICHT=kacheln|kontakt wählt die Ansicht, FT991A_SNAPSHOT_CQ=1 den Filter „CQ only“.</summary>
    internal void DemoContact(string demoMode, bool question = false, bool running = false, bool busy = false, bool waiting = false)
    {
        if (Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_ANSICHT") is { } wanted) SetFtxView(wanted == "kacheln" ? FtxView.Tiles : FtxView.Contact);
        cqOnly.Checked = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_CQ") == "1";
        stationOnly.Checked = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_CQ") == "station";
        TxGuard.SetCallsign("W9XYZ");
        clockBar.Visible = false;
        modeBar.Mode = demoMode;
        TestSelect(demoMode);
        if (demoMode == "PSK31")
        {
            text.Text = "CQ CQ CQ DE K1ABC K1ABC K1ABC PSE K\r\nW9XYZ DE G4ABC G4ABC PSE K\r\n";
            AnswerText(text.Text.LastIndexOf("G4ABC", StringComparison.Ordinal));
            if (Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_EIGENTEXT") == "1") InsertOwnText();
            return;
        }
        var t0 = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        int n = 0;
        double period = TxSignal.PeriodOf(demoMode);
        if (running)
        {
            // Kontakt mitten im Ablauf: R+Rapport zweimal gesendet, die Gegenstation wiederholt ihren Rapport
            t0 = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 30 * 30).AddSeconds(-6 * period);
            foreach (var (m, snr, hz) in new[] { ("CQ OH8XYZ KP34", -14, 640.0), ("CQ K1ABC FN42", -7, 1240), ("CQ EA8XYZ IL18", -19, 2210), ("CQ DX JA1XYZ PM95", -21, 410) }) AddFtxSpot(S(m, snr, hz));
            AnswerSpot(S("CQ K1ABC FN42", -7, 1240));
            runner.Arm();
            for (n = 1; n < 6; n += 2)
            {
                string call = transmit.Prepared.Text;
                var note = new TxPowerNote();
                note.Set(n < 5 ? n == 1 ? "4,2 W" : "4,1 W" : "", 4.1, 5);
                AddFtxSpot(S(SentMark + call, 0, 1240) with { Power = note });
                runner.Sent(call, flow.Text(flow.Step, TxGuard.Callsign, ShortwaveInfo.MyLocator), t0.AddSeconds(period * n));
                flow.Sent(call, TxGuard.Callsign, ShortwaveInfo.MyLocator);
                n++;
                foreach (var (m, snr, hz) in new[] { ("G4XYZ OH8XYZ -09", -12, 640.0), ("CQ DX SP3XYZ JO82", -3, 1810), ("VK2XYZ F5XYZ RR73", -1, 980), ("DL1XYZ SM5XYZ R-11", -16, 1530), ("CQ I2XYZ", 4, 2310), ("CQ G3XYZ IO91", 2, 900) }) AddFtxSpot(S(m, snr, hz));
                AddFtxSpot(S("W9XYZ K1ABC -12", -9, 1240));
                runner.SlotDecoded(t0.AddSeconds(period * n));
                n--;
            }
            int mix = 0;
            foreach (string m in new[] { "G4XYZ OH8XYZ -09", "CQ LA2XYZ JO59", "PA3XYZ I2XYZ R-14", "CQ ZL1XYZ RF72", "CQ OE3XYZ JN88", "F5XYZ SM5XYZ RR73", "CQ JA1XYZ PM95", "CQ PY2XYZ GG66", "VK2XYZ OK1XYZ JN79", "CQ DX EA8XYZ IL18", "SP3XYZ ON4XYZ 73", "CQ G3XYZ IO91", "CQ HB9XYZ JN47", "ZS6XYZ F5XYZ -17", "CQ SP3XYZ JO82", "CQ VK2XYZ QF56", "CQ LU4XYZ GF05", "DL1XYZ SM5XYZ R-11", "CQ I2XYZ JN45", "CQ ZS6XYZ KG33", "CQ OH8XYZ KP34" })
                AddFtxSpot(S(m, new[] { -12, 3, -18, -6, 8, -15, -21, 1, -9 }[mix % 9], 420 + mix++ * 97));
            ShowModeStatus(L.F("{0} {1:HH:mm:ss} UTC · {2} Meldung(en)", demoMode, t0.AddSeconds(period * (n - 1)).UtcDateTime, mix));
            ShowRunner();
            return;
        }
        if (question)
        {
            t0 = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 30 * 30).AddSeconds(-8 * period);
            string station = busy ? "CQ EG26XMAS" : "CQ K1ABC FN42";
            for (; n < (busy ? 1 : 7); n += 2) { AddFtxSpot(S(station, -7, 1240)); AddFtxSpot(S("CQ OH8XYZ KP34", -14, 640)); }
            if (busy) n = 0;
            AnswerSpot(S(station, -7, 1240));
            runner.Arm();
            string call = transmit.Prepared.Text;
            if (busy)
            {
                n = 1; runner.Sent(call, call, t0.AddSeconds(period)); AddFtxSpot(S(SentMark + call, 0, 1240));
                n = 2; AddFtxSpot(S("YO3AF <EG26XMAS> -12", -7, 1240));
                runner.SlotDecoded(t0.AddSeconds(2 * period));
                ShowRunner(AskHint);
                if (waiting) qso.TestAnswer(true);
                return;
            }
            for (n = 1; n < 6; n += 2) { runner.Sent(call, call, t0.AddSeconds(period * n)); AddFtxSpot(S(SentMark + call, 0, 1240)); }
            for (n = 2; runner.Active; n += 2) OnSlotDecoded(t0.AddSeconds(period * n));
            return;
        }
        FtxSpot S(string m, int snr, double hz) => new(demoMode, t0.AddSeconds(period * n), snr, 0.1, hz, m);
        foreach (var (m, snr, hz) in new[] { ("CQ OH8XYZ KP34", -14, 640.0), ("CQ K1ABC FN42", -7, 1240), ("VK2XYZ EA8XYZ IL18", -19, 2210) }) AddFtxSpot(S(m, snr, hz));
        AnswerSpot(S("CQ K1ABC FN42", -7, 1240));
        n = 1; OnTransmitted(TxSignal.Create(new TxRequest(demoMode, transmit.Prepared.Text, 1240), "W9XYZ", out _)!);
        n = 2; AddFtxSpot(S("CQ DX SP3XYZ JO82", -3, 1810)); AddFtxSpot(S("W9XYZ G4ABC IO91", 2, 900)); AddFtxSpot(S("W9XYZ K1ABC -12", -9, 1240));
    }

    /// <summary>Für Bildschirmfotos: Anruf bei einer DXpedition, vor bzw. nach ihrem Rapport. Rufzeichen nur für das Bild.</summary>
    internal void DemoDxpedition(bool answered)
    {
        SetFtxView(Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_ANSICHT") == "kontakt" ? FtxView.Contact : FtxView.Tiles);
        TxGuard.SetCallsign("W9XYZ");
        clockBar.Visible = false;
        modeBar.Mode = "FT8";
        TestSelect("FT8");
        modeBar.Dxpedition = true;
        var t0 = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 30 * 30).AddSeconds(-90);
        long n = 0;
        FtxSpot S(string m, int snr, double hz) => new("FT8", t0.AddSeconds(15 * n), snr, 0.1, hz, m);
        void Hear(params (string M, int Snr, double Hz)[] all) { foreach (var (m, snr, hz) in all) AddFtxSpot(S(m, snr, hz)); }
        void Callers() => Hear(DemoPrefixes.Select((p, i) => ($"T88XYZ {p}{i % 10}ABC", i - 17, 1040.0 + 130 * i + (i > 5 ? 180 : 0))).ToArray());
        void Send()
        {
            string text = transmit.Prepared.Text;
            var note = new TxPowerNote();
            note.Set("10 W", 10, 10);
            AddFtxSpot(S(SentMark + text, 0, transmit.Prepared.Tone) with { Power = note });
            runner.Sent(text, text, t0.AddSeconds(15 * n));
            flow.Sent(text, TxGuard.Callsign, ShortwaveInfo.MyLocator);
        }
        Hear(("CQ T88XYZ PJ77", -10, 320));
        n = 1; Callers();
        AnswerSpot(new FtxSpot("FT8", t0, -10, 0.1, 320, "CQ T88XYZ PJ77"));
        runner.Arm();
        Send();
        n = 2; Hear(("K1ABC T88XYZ -09", -11, 320), ("G4ABC T88XYZ -13", -12, 380)); runner.SlotDecoded(t0.AddSeconds(30));
        n = 3; Callers(); Send();
        n = 4;
        Hear(("K1ABC RR73; JA1XYZ <T88XYZ> -08", -11, 320), (answered ? "G4ABC RR73; W9XYZ <T88XYZ> -14" : "G4ABC RR73; I2ABC <T88XYZ> -14", -11, 380), ("SP5ABC T88XYZ -04", -12, 440));
        runner.SlotDecoded(t0.AddSeconds(60));
        if (answered) { n = 5; Send(); }
        ShowTxBand(new TxBandState(true, answered ? TxBandOutcome.Widened : TxBandOutcome.Fits, 300, 2700, 500));
        ShowRunner(answered ? L.F("Als Nächstes: {0}", transmit.Prepared.Text) : null);
    }

    /// <summary>Für den Selbsttest.</summary>
    internal void TestDxpedition(bool on) { modeBar.Mode = "FT8"; modeBar.Dxpedition = on; }
    internal string TestBandNote => modeBar.BandNote;
    internal bool TestDxpeditionOn => flow.Dxpedition || modeBar.Dxpedition;

    private static readonly string[] DemoPrefixes = ["DL", "OZ", "LZ", "IK", "EA", "SP", "OE", "F", "OH", "JA", "K", "PY"];

    internal void TestSelect(string mode) => SelectDecoder(new DecoderSelection(mode));
    internal SplitContainer Results => split;

    // Höhen: Tabelle mit drei bis zehn Zeilen, Ergebnisse (Betriebsart, Status, Unterreiter und einige Zeilen)
    /// <summary>Abstand des Inhalts vom Fensterrand; die Bedienzeile reicht bis an den Rand.</summary>
    internal static readonly int Side = Areas.Side;
    /// <summary>Abstand der Bedienelemente zum Fensterrand, auf ihrer Fläche.</summary>
    internal static readonly int BarSide = Side + Px(8);
    private static readonly int MinSpectrumWidth = Px(340), ColumnGap = Px(10);
    /// <summary>FT8/FT4 in drei Spalten: Liste mit Entfernung und Richtung, größte Breite der Mitte, Leiter mit Rand.</summary>
    private static readonly int MinFtxList = Px(480), MaxFtxMiddle = Px(620), MinUnderTable = QsoCard.LadderMinHeight + Px(14);
    /// <summary>WSPR-Ergebnisse mit allen Spalten und Rollbalken.</summary>
    internal static readonly int MinWsprWidth = Px(600);
    private static readonly int MinTopHeight = DigitalModeBar.FixedHeight + 3 * DigitalModeBar.RowHeight,
        MaxTopHeight = DigitalModeBar.FixedHeight + 10 * DigitalModeBar.RowHeight, MinResultHeight = Px(140);

    /// <summary>Für den Selbsttest: Zeile mit Betriebsart, Band und Decoder-Haken.</summary>
    internal Control TopRow => modeBar.TopRow;

    /// <summary>Für den Selbsttest: Zeilen mit Empfang und Senden.</summary>
    internal DigitalTransmitPanel TransmitBar => transmit;

    // ---------------------------------------------------------------- Filterbandbreite am Gerät

    /// <summary>Noch nicht abgeschickter Wunsch: Decoder, "" = vorherige Werte zurück, null = nichts.</summary>
    private string? filterWanted;
    /// <summary>Decoder, zu dem die Betriebsart des Geräts noch nicht passt; nächster Versuch nach deren Wechsel.</summary>
    private string? filterWaits;

    internal DigitalModeBar ModeBar => modeBar;

    /// <summary>Einmal beim Wählen der Betriebsart oder Frequenz; nicht laufend, damit man von Hand enger stellen kann.</summary>
    private void AdaptFilter()
    {
        if (!modeBar.AutoFilter.Checked) return;
        (filterWanted, filterWaits) = (selection.Mode, null);
        SendFilter();
    }

    private void SendFilter()
    {
        if (filterWanted is { } wanted && rig.FitFilter(wanted)) filterWanted = null; // sonst mit einem der nächsten Statuswerte
    }

    private void OnFilter(FilterResult result)
    {
        if (result.Outcome == FilterOutcome.WrongMode && result.Decoder == selection.Mode) filterWaits = result.Decoder;
        if (result.Outcome == FilterOutcome.Set && result.Decoder != selection.Mode) return; // inzwischen anders gewählt
        if (DigitalFilter.Message(result) is { } message) transmit.Notice(message);
    }

    private void OnRadioStatus(RadioStatus state)
    {
        spectrum.SetRadio(state);
        if (!state.Valid) return;
        var current = (state.FrequencyHz, state.Mode);
        bool changed = lastTuning is { } previous && previous != current;
        if (!state.Transmitting) // bei Split meldet das Gerät beim Senden die andere Frequenz
        {
            if (receiveHz != 0 && receiveHz != state.FrequencyHz && (runner.Active || runner.Waiting || runner.Pause is not null)) StopRunner(L.T("Ablauf angehalten: Die Frequenz wurde geändert."));
            if (runner.Waiting && lastTuning is { } tuned && tuned.Mode != state.Mode) StopRunner(L.T("Warten beendet: Die Betriebsart am Gerät wurde geändert."));
            if (receiveHz != 0) OnRetuned(receiveHz, state.FrequencyHz);
            receiveHz = state.FrequencyHz;
        }
        if (lastTuning?.Mode != state.Mode && filterWanted is null)
        {
            if (filterWaits is not null) (filterWanted, filterWaits) = (filterWaits, null);
            else if (modeBar.AutoFilter is { Enabled: true, Checked: false } && rig.Filters.Any) filterWanted = ""; // je Betriebsart gemerkt
        }
        if (!state.Transmitting) { SendFilter(); SendTxBand(); }
        lastTuning = current;
        // RTTY: Mark und Space liegen je nach Seitenband vertauscht
        var adjusted = selection.ForRadioMode(state.Mode);
        if (selection.Mode == "RTTY" && adjusted != selection) changed = true;
        selection = adjusted;
        if (changed) ResetRecognition();
    }

    /// <summary>Empfangener Text beginnt in einer neuen Zeile. Ohne Leerzeilen: Beim Drehen am Abstimmknopf kommt das vielmals hintereinander.</summary>
    private void StartLine()
    {
        if (text.Text is { Length: > 0 } now && now[^1] != '\n') text.AppendText(Environment.NewLine);
    }

    /// <summary>
    /// Andere Frequenz (FT8, FT4): Die Rufer dort sind hier nicht zu erreichen, ihre Kacheln verschwinden. Auf einem anderen Band gilt auch die
    /// vorbereitete Antwort nicht mehr; der Verlauf bleibt.
    /// </summary>
    private void OnRetuned(long from, long to)
    {
        if (!QsoFlow.IsFtx(selection.Mode) || Math.Abs(to - from) < 1000) return;
        tiles.Clear();
        tileCall = "";
        if (DigitalPresets.HamBand(from) == DigitalPresets.HamBand(to)) return;
        bandSince = TimeSync.UtcNow;
        flow.Reset(selection.Mode);
        transmit.ClearPrepared();
        qso.ShowFlow();
    }
    /// <summary>Letzter Bandwechsel in FT8/FT4: Ältere Meldungen in der Liste lassen sich nicht mehr beantworten.</summary>
    private DateTimeOffset bandSince = DateTimeOffset.MinValue;

    /// <summary>Gewähltes Verfahren für den SSTV-Empfang, leer = automatisch.</summary>
    private string SstvMode => sstvFormat.SelectedIndex > 0 ? SstvReceiveModes[sstvFormat.SelectedIndex - 1] : "";

    private void ChooseSstv()
    {
        if (capture is { } running) running.SstvMode = SstvMode;
        if (selection.Mode != "SSTV") return;
        ShowModeStatus(SstvMode.Length == 0 ? L.T("Das Verfahren wird am Anfang jedes Bildes erkannt.")
            : L.F("Suche laufendes Bild in {0}. Ein erkannter Bildanfang hat Vorrang.", SstvMode));
    }

    /// <summary>Für den Selbsttest.</summary>
    internal ComboBox SstvFormat => sstvFormat;

    private void ResetRecognition(bool clearSpectrum = true)
    {
        KeepImage(); // Der Decoder beginnt neu, das Bild geht nicht weiter
        js8.Log.Interrupt();
        detection = null;
        UpdateModeLabel();
        if (capture is not { } running || running.Stop.IsCancellationRequested) return;
        running.Reset(selection);
        if (clearSpectrum) spectrum.Reset();
        ShowSelectedAudio();
        StartLine();
        textFormatter.Reset();
    }

    private void SelectDecoder(DecoderSelection next, bool clearSpectrum = true)
    {
        next = transmit.WithVariant(next.ForRadioMode(lastTuning?.Mode));
        if (selection == next) return;
        if (next.Mode != "FT8") modeBar.Dxpedition = false;
        if (next.Mode != "RTTY" || next.RttyBaudX100 is not (0 or 4545)) modeBar.Contest = false; // Wetterdienst statt Amateurfunk
        if (next.Mode != selection.Mode) { StopRunner(); qso.OwnTextChosen = false; flow.Reset(next.Mode); tiles.Clear(); sstvFormat.SelectedIndex = 0; }
        // Der Text des bisherigen Decoders gehört nicht zur neuen Betriebsart; Meldungen zum Empfang selbst bleiben.
        // Vor UpdateResultTabs, denn JS8 zeigt dort gleich die Zahl der Stationen.
        if (next.Mode != selection.Mode && statusOfMode) ShowReception(ReceptionText());
        selection = next;
        using var pause = new RedrawPause(this); // alle Zwischenstände der neuen Anordnung überspringen
        if (Filter != FtxFilter.None) FillFtx(); // gilt in der Automatik nicht
        transmit.SetSelection(next);
        qso.ShowFlow();
        spectrum.EnableTuning(selection.CanSelectAudio);
        UpdateResultTabs();
        ResetRecognition(clearSpectrum);
        if (capture is null || capture.Stop.IsCancellationRequested) ShowSelectedAudio();
        UpdateButtons();
        CheckClock();
    }

    // ---------------------------------------------------------------- Uhrzeit (WSPR, FT8, FT4)

    /// <summary>
    /// Bei zeitkritischen Betriebsarten die PC-Uhr per Zeitserver prüfen (alle 10 Minuten, force: sofort).
    /// Die Leiste erscheint nur, wenn die Abweichung über 0,5 s liegt; ohne Internet bleibt sie aus.
    /// </summary>
    private async void CheckClock(bool force = false)
    {
        if (!NeedsClock)
        {
            if (!clockHide.Enabled) clockBar.Visible = false;
            return;
        }
        if (clockChecking) return;
        clockChecking = true;
        try
        {
            if (force || TimeSync.LastOffset is null || TimeSync.Due)
                await TimeSync.MeasureAsync();
        }
        finally { clockChecking = false; }
        if (IsDisposed) return;
        // Während der Abfrage kann eine Betriebsart ohne Zeittakt gewählt worden sein
        if (!NeedsClock || TimeSync.RemainingError is not { } error || Math.Abs(error) < TimeSync.Tolerance)
        {
            if (!clockHide.Enabled) clockBar.Visible = false;
            return;
        }
        clockHide.Stop();
        clockText.Text = error > 0 ? L.F("Die PC-Uhr geht {0:0.0} s nach.", error) : L.F("Die PC-Uhr geht {0:0.0} s vor.", -error);
        clockFix.Visible = true;
        clockBar.Visible = true;
    }

    private bool NeedsClock => selection.Mode is "WSPR" or "FT8" or "FT4" or "JS8";

    private async Task FixClock()
    {
        clockFix.Enabled = false;
        try
        {
            var offset = await TimeSync.MeasureAsync();
            if (IsDisposed) return;
            if (offset is null)
            {
                clockText.Text = L.T("Zeitserver nicht erreichbar – bitte Internetverbindung prüfen.");
                return;
            }
            TimeSync.SetCorrection(offset.Value);
            clockText.Text = L.F("Programmzeit nach Zeitserver korrigiert ({0:+0.0;-0.0} s). Die Windows-Uhr bleibt unverändert.", offset.Value);
            clockFix.Visible = false;
            clockHide.Start();
        }
        finally { clockFix.Enabled = true; }
    }

    private void SelectAudioFrequency(double frequency)
    {
        if (!selection.CanSelectAudio) return;
        var next = selection;
        if (next.Mode == "AUTO" && detection is { Mode: DecodeMode.RTTY } rtty)
            next = next with { RttyShiftHz = (int)Math.Round(Math.Abs(rtty.PrimaryFrequency - rtty.SecondaryFrequency)) };
        SelectDecoder(next.SelectAudio(frequency), clearSpectrum: false);
    }

    private void ShowSelectedAudio()
    {
        var (first, second) = selection.AudioMarkers();
        spectrum.MarkTones(first, second);
    }

    private void UpdateModeLabel()
    {
        // Bei fest gewählter Betriebsart steht sie schon oben: Zeile für die Meldungen freigeben
        mode.Visible = selection.Mode == "AUTO" || !DigitalPresets.IsDecodable(selection.Mode);
        if (selection.Mode == "AUTO")
        {
            mode.Text = L.T("Automatische Betriebsart") + "  ·  " + (capture is null
                ? "CW, RTTY, " + L.T("Wetterfax") + ", SSTV, WSPR"
                : L.T("Suche läuft"));
            return;
        }
        mode.Text = L.T(DigitalPresets.Modes.First(item => item[0] == selection.Mode)[1]);
        if (!DigitalPresets.IsDecodable(selection.Mode)) mode.Text += "  ·  " + L.T("nur Abstimmen");
    }

    private void ReadResults()
    {
        if (capture is not { } running) return;
        bool stopping = running.Stop.IsCancellationRequested;
        for (int i = 0; i < 128 && running.Results.TryDequeue(out var result); i++)
        {
            if (!stopping) result();
        }
        if (pendingText.Length > 0)
        {
            if (text.TextLength > 60000) text.Text = text.Text[^40000..]; // Windows findet Zeichen unter der Maus nur bis 65535
            text.AppendText(pendingText.ToString().Replace("\n", Environment.NewLine));
            if (contestView is { On: true }) contestView.Receive(pendingText.ToString());
            pendingText.Clear();
        }

        if (running.Work.IsCompleted && (stopping || running.Results.IsEmpty))
        {
            timer.Stop();
            try { running.Work.GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                if (!stopping) ShowReception(L.F("Kein Empfang: {0} Neuer Versuch läuft von selbst.", ex.Message.TrimEnd('.') + "."));
            }
            retryAt = stopping ? 0 : Environment.TickCount64 + RetryMs;
            running.Stop.Dispose();
            capture = null;
            KeepImage();
            UpdateModeLabel();
            UpdateButtons();
            Watch();
        }
    }

    internal void StartImage(int width, int height, string caption)
    {
        KeepImage(); // das bisherige, bevor es verschwindet
        if (fax != (height == 0)) image.Turns = 0; // Drehung bleibt von Bild zu Bild, aber nicht zwischen Fax und SSTV
        fax = height == 0;
        imageRows = 0;
        var bitmap = new Bitmap(width, fax ? 400 : height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(fax ? Color.White : Color.Black);
        ReplaceImage(bitmap);
        string time = TimeSync.UtcNow.ToString("HH:mm", CultureInfo.InvariantCulture);
        imageCaption = selection.Mode == "SSTV" && !fax ? (L.F("Empfangen: {0}, {1} UTC", caption, time), $"{caption}, {time} UTC") : (caption, caption);
        FitImageTools();
        kept = new KeptImage(new ArchivedImage(ImageArchive.NameFor(TimeSync.UtcNow, fax ? "Wetterfax" : "SSTV " + caption, rig.CurrentFrequencyHz)));
        ShowImageTitle();
        ShowResult(true);
    }

    /// <summary>
    /// Nur Knöpfe zeigen, die in der Betriebsart etwas nützen. WSPR, FT8 und FT4 werten im festen Takt aus und beginnen bei einem
    /// Frequenzwechsel selbst neu; ein Neustart von Hand würde nur den laufenden Durchgang verwerfen.
    /// </summary>
    private void ShowTools()
    {
        string m = selection.Mode;
        bool restart = m is not ("WSPR" or "FT8" or "FT4" or "JS8"), save = m is "FAX" or "SSTV" || m == "AUTO" && saveImage.Enabled;
        if (restart == showsRestart && save == showsSave) return;
        reset.Visible = showsRestart = restart;
        saveImage.Visible = showsSave = save;
        fitLayout?.Invoke();
    }
    private bool showsRestart = true, showsSave = true;

    /// <summary>Es gibt ein empfangenes Bild zum Speichern.</summary>
    private void HaveImage(bool yes)
    {
        if (saveImage.Enabled == yes) return;
        saveImage.Enabled = yes;
        ShowTools();
    }

    /// <summary>Nur die Ergebnis-Reiter zeigen, die zur Betriebsart passen: Text (CW, RTTY, PSK31, FT8, FT4), Bild (Fax, SSTV), WSPR-Liste (WSPR); Automatik zeigt alle.</summary>
    private void UpdateResultTabs()
    {
        string m = selection.Mode;
        ShowTools();
        bool auto = m == "AUTO";
        bool txt = auto || TxSignal.IsText(m);
        bool ftx = auto || m is "FT8" or "FT4";
        bool img = auto || m is "FAX" or "SSTV";
        bool wspr = auto || m == "WSPR";
        // eigener Funkverkehr nur, wo man Verbindungen führt; Bild und WSPR-Liste behalten die volle Breite
        fitLayout?.Invoke();
        split.Panel2Collapsed = ftxWide || !TxSignal.CanSend(m) || m == "WSPR";
        transmit.Picture.Visible = sstvReceive.Visible = m == "SSTV";
        image.EmptyText = m == "SSTV" ? L.T("Hier erscheint das empfangene Bild. Das Verfahren erkennt das Programm selbst.\nLäuft schon ein Bild? Dann rechts oben das Verfahren wählen.") : "";
        image.Invalidate();
        qso.Visible = m is not ("SSTV" or "JS8"); // dort stehen Sendebild bzw. Gespräch
        ArrangeFtx();
        FitSplit();
        FitImageTools();
        resultText.Visible = txt; resultImage.Visible = img; resultWspr.Visible = wspr; resultFtx.Visible = ftx;
        js8.Visible = m == "JS8";
        if (m == "JS8") { ShowView(4); js8.ShowSummary(); }
        else if (ftx && !auto) ShowView(3);
        else if (wspr && !auto) ShowView(2);
        else if (img && !auto) ShowView(1);
        else if (!auto) ShowView(0);
        else if (!resultText.Checked && !resultImage.Checked && !resultWspr.Checked && !resultFtx.Checked) ShowView(0);
    }

    private void ShowResult(bool showImage)
    {
        // WSPR-Liste bleibt sichtbar, solange WSPR läuft und kein Bild ansteht
        if (!showImage && resultWspr.Checked && wsprSpots.Count > 0) return;
        if (!showImage && !resultText.Visible) return; // Betriebsart ohne Textausgabe (z. B. WSPR)
        if (showImage && !resultImage.Visible) return;
        ShowView(showImage ? 1 : 0);
    }

    /// <summary>0 = Text, 1 = Bild, 2 = WSPR-Liste, 3 = FT8/FT4-Meldungen, 4 = JS8.</summary>
    private void ShowView(int view)
    {
        text.Visible = resultText.Checked = view == 0;
        image.Visible = resultImage.Checked = view == 1;
        imageTools.Visible = view == 1;
        wsprView.Visible = resultWspr.Checked = view == 2;
        ftxView.Visible = resultFtx.Checked = view == 3;
        resultFtx.Invalidate();
        resultImage.Invalidate();
        resultText.Invalidate();
        resultWspr.Invalidate();
    }

    // ---------------------------------------------------------------- WSPR-Liste

    /// <summary>Für Bildschirmfotos: einige WSPR-Meldungen in der Liste.</summary>
    public void Demo()
    {
        Automatic = false;
        clockText.Text = L.F("Die PC-Uhr geht {0:0.0} s nach.", 2.3);
        clockBar.Visible = true;
        var t = new DateTimeOffset(2026, 12, 13, 14, 2, 0, TimeSpan.Zero);
        foreach (var m in new[] { "K1ABC FN42 37", "VK2XYZ QF56 33", "G4ABC IO91 23", "OH8XYZ KP34 30", "W6ABC CM87 37", "EA8XYZ IL18 27" })
        {
            var p = m.Split(' ');
            AddWsprSpot(new WsprSpot(t, 1420 + p[0].Length * 23, 0.3, p[0], p[1], int.Parse(p[2], CultureInfo.InvariantCulture), 40 + p[0].Length * 5, p[0].Length % 3 * -0.5));
        }
    }

    /// <summary>Für Bildschirmfotos: WSPR gewählt, mit erfundenen Rapporten.</summary>
    internal void DemoReports()
    {
        Automatic = false;
        TxGuard.SetCallsign("W9XYZ"); // nur für das Bild
        modeBar.Mode = "WSPR";
        SelectDecoder(new DecoderSelection("WSPR"));
        heard.Demo();
    }

    private void AddWsprSpot(WsprSpot spot)
    {
        wsprSpots.Insert(0, spot);
        if (wsprSpots.Count > 500) wsprSpots.RemoveAt(wsprSpots.Count - 1);
        wsprList.BeginUpdate();
        wsprList.Items.Insert(0, spot);
        while (wsprList.Items.Count > 500) wsprList.Items.RemoveAt(wsprList.Items.Count - 1);
        wsprList.EndUpdate();
        resultWspr.Text = L.F("WSPR ({0})", wsprSpots.Count);
        resultWspr.Width = TextRenderer.MeasureText(resultWspr.Text, resultWspr.Font).Width + Px(24);
        if (!image.Visible) ShowView(2);
    }

    private void AddFtxSpot(FtxSpot spot)
    {
        if (spot.Js8 is not null) { js8.Log.Add(spot); return; }
        bool sent = spot.Message.StartsWith(SentMark, StringComparison.Ordinal);
        if (sent || QsoFlow.IsFor(spot.Message, TxGuard.Callsign) || flow.Partner.Length > 0 && !flow.Dxpedition && QsoFlow.IsFrom(spot.Message, flow.Partner)
            || flow.Dxpedition && FtxLook.IsCq(spot) && QsoFlow.IsFrom(spot.Message, flow.Partner)) qso.Add(spot); // eine DXpedition sendet ständig an andere
        if (!sent)
        {
            Contacts.Ftx(spot.Mode, spot.Message, false, spot.Time.UtcDateTime, rig.CurrentFrequencyHz, TxGuard.Callsign);
            bool done = flow.Done;
            if (flow.Dxpedition && QsoFlow.IsFor(spot.Message, TxGuard.Callsign) && QsoFlow.IsFrom(spot.Message, flow.Partner)) foxHz = spot.AudioHz;
            if (flow.Receive(spot, TxGuard.Callsign)) { transmit.SetOppositeSlot(spot); PrepareStep(false); }
            runner.Heard(spot, TxGuard.Callsign);
            if (runner.Waiting && QsoFlow.IsFrom(spot.Message, flow.Partner))
            {
                // Beim Warten kann sie Takt und Frequenz wechseln
                transmit.SetOppositeSlot(spot);
                if (transmit.Prepared.Tone == followedTone) { transmit.SetFtxTone(spot.AudioHz); followedTone = transmit.Prepared.Tone; }
            }
            if (flow.Dxpedition && flow.Done && !done) transmit.ClearPrepared(); // RR73 der DXpedition: nichts mehr zu senden
            qso.ShowFlow();
        }
        tiles.Add(spot);
        ftxSpots.Insert(0, spot);
        var dropped = ftxSpots.Count > 1000 ? ftxSpots[^1] : null;
        if (dropped is not null) ftxSpots.RemoveAt(ftxSpots.Count - 1);
        bool gone = dropped is not null && ftxList.Items.Count > 0 && ReferenceEquals(ftxList.Items[^1], dropped);
        if (gone || InFtxList(spot))
        {
            ftxList.BeginUpdate();
            if (gone) ftxList.Items.RemoveAt(ftxList.Items.Count - 1);
            if (InFtxList(spot)) ftxList.Items.Insert(0, spot);
            ftxList.EndUpdate();
        }
        ftxHead.Invalidate();
        resultFtx.Text = L.F("Meldungen ({0})", ftxSpots.Count);
        resultFtx.Width = TextRenderer.MeasureText(resultFtx.Text, resultFtx.Font).Width + Px(24);
    }

    /// <summary>Der Filter gilt nur, wo sein Haken zu sehen ist, nicht in der Automatik.</summary>
    private bool CqFilter => cqOnly.Checked && QsoFlow.IsFtx(selection.Mode);

    private bool StationFilter => filterStation.Length > 0 && stationOnly.Checked && QsoFlow.IsFtx(selection.Mode);
    /// <summary>Gewählter Filter, auch wenn er gerade nicht wirkt.</summary>
    private FtxFilter Filter => cqOnly.Checked ? FtxFilter.Cq : stationOnly.Checked ? FtxFilter.Station : FtxFilter.None;

    private bool InFtxList(FtxSpot spot) => !CqFilter && !StationFilter || !FtxLook.IsSent(spot) && FtxLook.IsMine(spot)
        || (CqFilter ? FtxLook.IsCq(spot) : FtxLook.Concerns(spot, filterStation));

    /// <summary>Andere Gegenstation, auch beim Warten auf sie, oder Kontakt zu Ende: Aufschrift und Liste folgen.</summary>
    private void FollowStation()
    {
        string now = flow.Done || !QsoFlow.IsFtx(flow.Mode) ? "" : flow.Partner;
        if (now == filterStation) return;
        filterStation = now;
        NameStationFilter();
        if (!stationOnly.Checked) return;
        FillFtx();
        refilled = Environment.TickCount64;
    }

    private void NameStationFilter()
    {
        stationOnly.Text = filterStation.Length > 0 ? L.F("nur {0}", filterStation) : L.T("nur Station");
        stationOnly.Width = stationOnly.PreferredSize.Width;
    }

    /// <summary>Liste nach einem Wechsel des Filters neu füllen, in einem Zug gezeichnet.</summary>
    private void FillFtx()
    {
        ftxList.BeginUpdate();
        ftxList.Items.Clear();
        ftxList.Items.AddRange([.. ftxSpots.Where(InFtxList)]);
        ftxList.EndUpdate();
        ftxHead.Invalidate();
    }

    // ---------------------------------------------------------------- JS8

    private void WireJs8()
    {
        transmit.Js8Speed = js8.Speed;
        modeBar.SetJs8Speed(js8.Speed);
        modeBar.Js8SpeedChanged += speed => transmit.Js8Speed = js8.Speed = speed;
        js8.Summary += value => { if (selection.Mode == "JS8") ShowModeStatus(value); };
        js8.Prepare += value => { if (transmit.CheckReady()) transmit.Prepare(value, true); };
        js8.Completed += m =>
        {
            if (m.Own ? m.To.Length == 0 || Js8Text.IsGroup(m.To) : !Js8Log.IsMine(m)) return;
            long hz = rig.CurrentFrequencyHz;
            string report = m.Own ? OwnReport.Match(m.Text) is { Success: true } r ? r.Groups[1].Value : "" : m.Report;
            Contacts.Js8(m.Own ? m.To : m.From, m.Text, report, m.Own ? "" : js8.Log.Stations.FirstOrDefault(s => s.Call == m.From)?.Grid ?? "", m.Own, m.Time.UtcDateTime, hz > 0 && m.Own ? hz + (long)m.AudioHz : hz);
        };
    }

    private static readonly System.Text.RegularExpressions.Regex OwnReport = new(@"^SNR ([+-]\d{2})\b");

    /// <summary>Eigene Meldung ganz hinaus: Feld für die nächste an dieselbe Station leeren; ein CQ-Ruf und inzwischen Geändertes bleiben.</summary>
    private void Js8Sent(Js8Message own)
    {
        string text = own.To.Length > 0 ? own.To + " " + own.Text : own.Text;
        if (own.Gap || own.To.Length == 0 || Js8Text.Clean(transmit.Prepared.Text) != text) return;
        transmit.SetText(own.To + " ");
    }

    /// <summary>Für den Selbsttest.</summary>
    internal Js8View Js8 => js8;
    internal string StatusText => status.Text;
    /// <summary>Für den Selbsttest: angenommener laufender Empfang ohne Tongerät. Liefert den Decoder der gewählten Betriebsart und den Weg seiner Meldungen.</summary>
    internal (DecoderEngine Decoder, Action<string> Status) TestDecoder()
    {
        if (capture is not { } running)
        {
            capture = running = new ReceptionSession(selection, new AudioInputDevice(99, "Test")) { Rate = 12000, SstvMode = SstvMode };
            var work = new TaskCompletionSource();
            running.Work = work.Task;
            running.Stop.Token.Register(work.SetResult);
            ShowReception(ReceptionText());
        }
        var configuration = running.Selection;
        return (CreateDecoder(running.Rate, running, configuration), value => running.Report(configuration, () => ShowModeStatus(value)));
    }
    /// <summary>Für den Selbsttest: wartende Meldungen anzeigen; silent: es kommt gerade kein Ton.</summary>
    internal void TestResults() => ReadResults();
    internal void TestSilence(bool silent)
    {
        capture!.LastSamples = Environment.TickCount64 - (silent ? SilenceMs + 1000 : 0);
        ShowSilence(capture);
    }

    /// <summary>Für Bildschirmfotos: erfundene Stationen; sending = mitten in einer eigenen Meldung aus vier Teilen.</summary>
    internal void DemoJs8(bool sending)
    {
        TxGuard.SetCallsign("W9XYZ");
        clockBar.Visible = false;
        js8.Volatile = true;
        modeBar.Mode = "JS8";
        TestSelect("JS8");
        var t0 = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 15 * 15 - 600);
        int slot = 0;
        foreach (var (call, grid, line, snr, hz) in new[]
        {
            ("EA3XYZ", "JN11", "CQ CQ CQ JN11", -9, 1480), ("OH2XYZ", "KP20", "HB KP20", -17, 410), ("EA3XYZ", "JN11", "SP5XYZ TNX FER QSO ES 73", -9, 1480),
            ("SP5XYZ", "KO02", "EA3XYZ QSL", -14, 1520), ("SP5XYZ", "KO02", "HB KO02", -14, 1520), ("OE3XYZ", "JN88", "CQ CQ CQ JN88", 2, 1240), ("SM0XYZ", "JO99", "CQ DX JO99", -8, 2110),
            ("OE3XYZ", "JN88", "W9XYZ SNR -04", 2, 1240), ("OE3XYZ", "JN88", L.Code == "de" ? "W9XYZ GUTEN TAG, NAME IST HANS, QTH WIEN" : "W9XYZ GOOD EVENING, NAME HANS, QTH VIENNA", 2, 1240), ("K1XYZ", "FN42", "G4XYZ SNR -12", -19, 930),
            ("G4XYZ", "IO91", "K1XYZ UR 579 IN LONDON, WX RAIN AND WIND", -11, 640), ("IK2XYZ", "JN45", "CQ CQ CQ JN45", -6, 1810)
        })
        {
            foreach (var part in Js8Text.Frames(call, grid, line, false))
                AddFtxSpot(new FtxSpot("JS8", t0.AddSeconds(15 * slot++), snr, 0.1, hz, "") { Js8 = Js8Text.Read(part.Payload), Js8Speed = FtxProtocol.Js8Normal });
            if (line == "CQ DX JO99") Own("OE3XYZ SNR +02", 1);
        }
        js8.Answer("OE3XYZ");
        transmit.Prepare(L.Code == "de" ? "OE3XYZ HIER ALEX AUS CHICAGO, RIG IC-7110 MIT 10 W" : "OE3XYZ NAME ALEX, QTH CHICAGO, RIG IC-7110 10 W", true);
        if (sending) Own(transmit.Prepared.Text, 2);

        void Own(string message, int parts)
        {
            var signal = TxSignal.Create(new TxRequest("JS8", message, 1250, Js8: FtxProtocol.Js8Normal), TxGuard.Callsign, out _);
            var start = t0.AddSeconds(15 * slot);
            for (int i = 0; i < parts && signal is not null; i++, signal = signal.Next, slot++) js8.Log.Sending(signal, start, new TxPowerNote());
            if (signal is null) js8.Log.Sent(true);
        }
    }

    /// <summary>Locator (4-stellig) am Ende einer FT8/FT4-Nachricht, z. B. „CQ DX SP2WMU JO92“; "" wenn keiner (RR73 zählt nicht).</summary>
    internal static string FtxLocator(string message)
    {
        var parts = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return "";
        var last = parts[^1];
        return last.Length == 4 && last != "RR73" && last[0] is >= 'A' and <= 'R' && last[1] is >= 'A' and <= 'R' && char.IsDigit(last[2]) && char.IsDigit(last[3]) ? last : "";
    }

    private static readonly string[] FtxHeads = ["UTC", "dB", "DT", "Hz", "Entfernung", "Richtung", "Land"];

    private FtxColumns FtxColumnsNow => FtxColumns.For(ftxHead.Width - SystemInformation.VerticalScrollBarWidth);

    private string FtxTitle => CqFilter || StationFilter ? L.F("Meldungen ({0} von {1})", ftxList.Items.Count, ftxSpots.Count) : L.F("Meldungen ({0})", ftxSpots.Count);

    private void DrawFtxHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(Areas.Field);
        var c = FtxColumnsNow;
        int h = ftxHead.Height;
        Head(0, Px(14), Px(60));
        Head(1, c.SnrRight - Px(40), Px(40), TextFormatFlags.Right);
        if (c.Dt >= 0) Head(2, c.Dt, Px(40));
        if (c.Hz >= 0) Head(3, c.Hz, Px(46));
        // Die Anzahl steht im Kopf, weil bei fest gewähltem FT8/FT4 der Unterreiter entfällt
        FtxLook.Text(g, FtxTitle, FtxLook.ListBold, new Rectangle(c.Text, 0, Math.Max(0, c.TextRight - c.Text), h), t.Text);
        if (c.Land >= 0) Head(6, c.Land, c.LandRight - c.Land);
        if (c.Distance >= 0) { Head(4, c.Distance, Px(76), TextFormatFlags.Right); Head(5, c.Bearing - Px(8), Px(52), TextFormatFlags.Right); }

        void Head(int i, int x, int width, TextFormatFlags align = TextFormatFlags.Left) => FtxLook.Text(g, L.T(FtxHeads[i]), FtxLook.Small, new Rectangle(x, 0, width, h), t.Muted, align);
    }

    private void DrawFtxSpot(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= ftxList.Items.Count || ftxList.Items[e.Index] is not FtxSpot s) return;
        var t = Theme.Current;
        var g = e.Graphics;
        FtxLook.Row(e, s, e.Index > 0 ? ftxList.Items[e.Index - 1] as FtxSpot : null, true);
        var c = FtxColumnsNow;
        bool own = FtxLook.IsSent(s), twice = QsoFlow.Split(s.Message).Length > 1; // Doppelmeldung einer DXpedition: braucht den Platz der übrigen Spalten
        Cell(FtxLook.Clock(s), Px(14), Px(54), t.Muted);
        Cell(own ? "TX" : FtxLook.Snr(s), c.SnrRight - Px(32), Px(32), own ? FtxLook.Own : t.Text, TextFormatFlags.Right);
        if (c.Dt >= 0 && !own) Cell(s.Dt.ToString("0.0", CultureInfo.CurrentCulture), c.Dt, Px(40), t.Muted);
        if (c.Hz >= 0) Cell(s.AudioHz.ToString("0", CultureInfo.InvariantCulture), c.Hz, Px(46), t.Muted);
        var room = new Rectangle(e.Bounds.X + c.Text, e.Bounds.Y, Math.Max(0, (twice ? e.Bounds.Width - Px(6) : c.TextRight) - c.Text), e.Bounds.Height);
        // Was andere an die Station des Kontakts senden, tritt zurück
        if (StationFilter && !own && !FtxLook.IsMine(s) && !QsoFlow.IsFrom(s.Message, filterStation)) FtxLook.Text(g, FtxLook.Body(s), FtxLook.List, room, t.Muted);
        else FtxLook.Message(g, s, FtxLook.List, FtxLook.ListBold, room);
        if (c.Land >= 0 && !twice && FtxLook.Land(s) is { } land) Cell(land.Name, c.Land, c.LandRight - c.Land, t.Text);
        if (c.Distance >= 0 && !own && Distance(FtxLocator(s.Message), out var distance, out var bearing))
        {
            Cell(distance, c.Distance, Px(76), t.Text, TextFormatFlags.Right);
            Cell(bearing, c.Bearing, Px(44), t.Text, TextFormatFlags.Right);
        }

        void Cell(string value, int x, int width, Color color, TextFormatFlags align = TextFormatFlags.Left) =>
            FtxLook.Text(g, value, FtxLook.List, new Rectangle(e.Bounds.X + x, e.Bounds.Y, width, e.Bounds.Height), color, align);
    }

    // ---------------------------------------------------------------- FT8/FT4: Ansicht „Kontakt“ oder „CQ-Kacheln“

    /// <summary>Anteil der linken Seite: Textbetriebsarten, Ansicht „Kontakt“, Ansicht „CQ-Kacheln“; je für sich verschiebbar.</summary>
    private readonly double[] splitShares = [0.58, 0.43, 0.64, 0.5];
    private int ShareIndex => selection.Mode == "SSTV" ? 3 : !QsoFlow.IsFtx(selection.Mode) ? 0 : qso.View == FtxView.Contact ? 1 : 2;

    internal void SetFtxView(FtxView view)
    {
        qso.View = view;
        ArrangeFtx();
        FitSplit();
    }

    /// <summary>Umschalter und Kacheln zur Betriebsart, Ansicht und Breite.</summary>
    private void ArrangeFtx()
    {
        bool ftx = QsoFlow.IsFtx(selection.Mode), tiled = ftx && qso.View == FtxView.Tiles;
        viewContact.Checked = !tiled;
        viewTiles.Checked = tiled;
        viewContact.Invalidate();
        viewTiles.Invalidate();
        viewSwitch.Visible = ftx;
        resultTabs.Visible = !ftx && selection.Mode != "JS8"; // nur ein Unterreiter, seine Anzahl steht im Tabellenkopf
        int columns = !tiled ? 0 : ftxWide ? CqTiles.ColumnsIn(underTable.ClientSize.Width - Px(12)) : CqTiles.ColumnsFor(split.Panel1.ClientSize.Width);
        if (columns > 0) { if (!ftxWide) tiles.Width = CqTiles.WidthFor(columns); tiles.SetColumns(columns); }
        tiles.Visible = columns > 0;
        ftxHead.Invalidate();
        ftxList.Invalidate();
    }

    /// <summary>Für den Selbsttest.</summary>
    internal CqTiles Tiles => tiles;
    internal bool FtxWide => ftxWide;
    internal ListBox Messages => ftxList;
    internal string MessagesTitle => FtxTitle;
    internal CheckBox CqOnly => cqOnly;
    internal CheckBox StationOnly => stationOnly;

    private void ClearWspr()
    {
        wsprSpots.Clear();
        wsprList.Items.Clear();
        resultWspr.Text = "WSPR";
        resultWspr.Width = TextRenderer.MeasureText(resultWspr.Text, resultWspr.Font).Width + Px(24);
    }

    /// <summary>Entfernung und Richtung vom eigenen Locator (leer, wenn keiner eingetragen ist).</summary>
    internal static string WsprDistance(WsprSpot spot, string myLocator, out string bearing)
    {
        bearing = "";
        if (string.IsNullOrWhiteSpace(myLocator) ||
            !ShortwaveInfo.LocatorToLatLon(myLocator, out var lat1, out var lon1) ||
            !ShortwaveInfo.LocatorToLatLon(spot.Locator, out var lat2, out var lon2)) return "";
        ShortwaveInfo.DistanceBearing(lat1, lon1, lat2, lon2, out var km, out var deg);
        bearing = deg.ToString("0", CultureInfo.InvariantCulture) + "°";
        return km.ToString("#,0", CultureInfo.CurrentCulture) + " km";
    }

    /// <summary>Entfernung und Richtung vom eigenen Locator zu einem anderen, z. B. „612 km“ und „45°“. false = einer fehlt.</summary>
    internal static bool Distance(string locator, out string distance, out string bearing)
    {
        distance = bearing = "";
        if (locator.Length == 0 || !ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator ?? "", out var la, out var lo) || !ShortwaveInfo.LocatorToLatLon(locator, out var bl, out var bo)) return false;
        ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out var km, out var deg);
        distance = km.ToString("#,0", CultureInfo.CurrentCulture) + " km"; bearing = deg.ToString("0", CultureInfo.InvariantCulture) + "°";
        return true;
    }

    private static readonly string[] WsprHeads = ["UTC", "Rufzeichen", "Locator", "Leistung", "Entfernung", "Richtung", "Ton", "Drift", "Sync"];

    private void DrawWsprHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(Areas.Field);
        using var font = new Font("Segoe UI", 8.5f);
        for (int i = 0; i < WsprHeads.Length; i++)
            TextRenderer.DrawText(g, L.T(WsprHeads[i]), font, new Point(WsprColumns[i], Px(4)), t.Muted, TextFormatFlags.NoPadding);
    }

    private void DrawWsprSpot(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= wsprList.Items.Count || wsprList.Items[e.Index] is not WsprSpot s) return;
        var t = Theme.Current;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(selected ? t.Selection : wsprList.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
        string distance = WsprDistance(s, ShortwaveInfo.MyLocator, out var bearing);
        string[] cells =
        [
            s.Time.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture), s.Call, s.Locator,
            WsprSpot.PowerText(s.Dbm), distance.Length > 0 ? distance : "–", bearing.Length > 0 ? bearing : "–",
            s.AudioHz.ToString("0", CultureInfo.InvariantCulture) + " Hz",
            s.Drift.ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture) + " Hz", s.SyncPercent + " %"
        ];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < WsprColumns.Length ? WsprColumns[i + 1] - Px(4) : e.Bounds.Right;
            var r = new Rectangle(e.Bounds.X + WsprColumns[i], e.Bounds.Y, Math.Max(Px(10), right - WsprColumns[i]), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 1 ? bold : wsprList.Font, r, i == 1 ? t.Accent : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    internal void AddImageLine(int row, byte[] pixels)
    {
        if (picture is not { } bitmap || row < 0 || row >= DecoderEngine.MaxFaxRows || pixels.Length != bitmap.Width * (fax ? 1 : 3))
            return;

        if (fax && row >= bitmap.Height)
        {
            var larger = new Bitmap(bitmap.Width, Math.Min(DecoderEngine.MaxFaxRows, Math.Max(row + 1, bitmap.Height + 400)), PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(larger))
            {
                graphics.Clear(Color.White);
                graphics.DrawImageUnscaled(bitmap, 0, 0);
            }
            ReplaceImage(larger);
            bitmap = larger;
        }
        if (row >= bitmap.Height) return;

        var bgr = new byte[bitmap.Width * 3];
        for (int x = 0; x < bitmap.Width; x++)
        {
            int offset = x * 3;
            bgr[offset] = pixels[fax ? x : offset + 2];
            bgr[offset + 1] = pixels[fax ? x : offset + 1];
            bgr[offset + 2] = pixels[fax ? x : offset];
        }
        var data = bitmap.LockBits(new Rectangle(0, row, bitmap.Width, 1), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try { Marshal.Copy(bgr, 0, data.Scan0, bgr.Length); }
        finally { bitmap.UnlockBits(data); }
        imageRows = Math.Max(imageRows, row + 1);
        HaveImage(true);
        image.RowsReceived(imageRows);
        if (imageWindow is not null)
        {
            imageWindow.CanSave = true;
            imageWindow.View.RowsReceived(imageRows);
        }
        if (kept is null) return;
        (kept.NewRows, kept.LastRow) = (true, Environment.TickCount64);
        if (!fax && row == bitmap.Height - 1) KeepImage(); // vollständig
        else keepTimer.Start();
    }

    // ---------------------------------------------------------------- Empfangene Bilder von selbst speichern (Wunsch DG1MLK 2026-12-31)

    /// <summary>Das angezeigte Bild und was davon noch nicht in seiner Datei steht.</summary>
    private sealed class KeptImage(ArchivedImage file)
    {
        public readonly ArchivedImage File = file;
        /// <summary>Kein Fehlstart; nur dann wird gespeichert.</summary>
        public bool Proven;
        public bool NewRows, Turned;
        public long LastRow = Environment.TickCount64, LastSave = Environment.TickCount64, TurnedAt;
    }

    /// <summary>So lange ohne neue Zeile gilt der Empfang des Bildes als beendet; die langsamste Zeile dauert 2 s.</summary>
    private const int ImagePauseMs = 5000;
    /// <summary>Ein Wetterfax dauert bis zu einer Stunde: Zwischenstände, damit auch bei Absturz oder Stromausfall fast alles da ist.</summary>
    private const int InterimMs = 120_000, RetrySaveMs = 30_000, TurnPauseMs = 1000;
    private readonly System.Windows.Forms.Timer keepTimer = new() { Interval = 1000 };
    private KeptImage? kept;
    private ImageArchive archive = new(ImageArchive.DefaultFolder);

    /// <summary>Text fürs Protokoll; true = es ging etwas schief. Kommt aus dem Hintergrund.</summary>
    internal event Action<string, bool>? ImageInfo;

    /// <summary>Was vom angezeigten Bild noch nicht in der Datei steht, zum Speichern geben. Schreibt im Hintergrund.</summary>
    private void KeepImage(ImageSaving reason = ImageSaving.Full)
    {
        if (kept is not { Proven: true } now || picture is not { } bitmap || imageRows == 0) return;
        if (!now.NewRows && !now.File.Behind)
        {
            if (!now.Turned) return;
            reason = ImageSaving.Turned;
        }
        now.NewRows = now.Turned = now.File.Behind = false;
        now.LastSave = Environment.TickCount64;
        try { archive.Save(now.File, bitmap.Clone(new Rectangle(0, 0, bitmap.Width, fax ? imageRows : bitmap.Height), bitmap.PixelFormat), image.Turns, reason); }
        catch (Exception ex) when (ex is OutOfMemoryException or ExternalException) { now.File.Behind = true; } // GDI+ ohne Speicher: gleich noch einmal
    }

    /// <summary>Jede Sekunde, solange etwas offen ist: Bild zu Ende, Zwischenstand fällig, gedreht oder vorhin nicht gelungen.</summary>
    internal void WatchImage(long time)
    {
        if (kept is not { } now) { keepTimer.Stop(); return; }
        if (now.NewRows)
        {
            if (time - now.LastRow >= ImagePauseMs) KeepImage();
            else if (fax && time - now.LastSave >= InterimMs) KeepImage(ImageSaving.Interim);
        }
        else if (now.File.Behind) { if (time - now.LastSave >= RetrySaveMs) KeepImage(); }
        else if (now.Turned) { if (time - now.TurnedAt >= TurnPauseMs) KeepImage(); }
        else if (time - now.LastSave >= RetrySaveMs) keepTimer.Stop();
        // Fehlstart ohne weitere Zeilen: nichts mehr zu tun
        if (!now.Proven && time - now.LastRow >= ImagePauseMs) keepTimer.Stop();
    }

    /// <summary>Beim Beenden: Rest speichern und warten, bis er auf dem Datenträger ist.</summary>
    internal void StoreImages()
    {
        KeepImage();
        archive.Flush(10_000);
    }

    private void OnImageSaved(ImageSaved result)
    {
        if (result.First) ImageInfo?.Invoke(result.Text, result.Problem);
        if (!result.First && !result.Problem) return;
        try
        {
            // Statuszeile nur, solange die Betriebsart Bilder zeigt
            if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed && selection.Mode is "FAX" or "SSTV" or "AUTO") ShowModeStatus(result.Text); });
        }
        catch (InvalidOperationException) { } // Fenster schließt gerade
    }

    private void OpenImageFolder()
    {
        try { archive.Open(kept?.File); }
        catch (Exception ex) { ShowModeStatus(L.F("Der Ordner {0} lässt sich nicht öffnen: {1}", archive.Folder, ex.Message)); }
    }

    /// <summary>Für den Selbsttest: anderer Ordner statt „Bilder“.</summary>
    internal ImageArchive TestArchive
    {
        set { archive.Saved -= OnImageSaved; archive = value; archive.Saved += OnImageSaved; }
    }

    /// <summary>Bild im eigenen Fenster zeigen; ist es schon offen, nach vorn holen.</summary>
    internal ImageWindow OpenImageWindow()
    {
        if (imageWindow is { } open)
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return open;
        }
        var window = new ImageWindow { CanSave = saveImage.Enabled };
        imageWindow = window;
        window.RotateRequested += TurnImage;
        window.SaveRequested += () => SaveImage(window);
        window.FolderRequested += OpenImageFolder;
        window.FormClosed += (_, _) => { if (imageWindow == window) imageWindow = null; };
        window.View.Turns = image.Turns;
        window.View.SetImage(picture, imageRows);
        ShowImageTitle();
        window.Show();
        return window;
    }

    private void ShowImageTitle()
    {
        if (imageWindow is not null) imageWindow.Text = imageCaption.Full + " – TRX-Manager";
    }

    private (string Full, string Short) imageCaption = (L.T("Bild"), L.T("Bild"));

    /// <summary>Im schmalen Fenster kürzere Beschriftungen, damit „Ordner“ nicht rechts herausfällt.</summary>
    private void FitImageTools()
    {
        int others = selection.Mode == "AUTO" ? resultText.Width + resultWspr.Width + resultFtx.Width : 0;
        (string Tab, string Folder)[] steps = [(imageCaption.Full, L.T("Ordner öffnen")), (imageCaption.Full, L.T("Ordner")), (imageCaption.Short, L.T("Ordner"))];
        foreach (var step in steps)
        {
            if (resultImage.Text != step.Tab) resultImage.Text = step.Tab;
            if (openFolder.Text != step.Folder) openFolder.Text = step.Folder;
            int tools = imageTools.Margin.Horizontal + imageTools.Controls.Cast<Control>().Sum(c => c.Width + c.Margin.Horizontal);
            if (others + resultImage.Width + tools <= resultTabs.ClientSize.Width) return;
        }
    }

    /// <summary>Anzeige im Reiter und im eigenen Fenster gemeinsam drehen (+1 = Viertel rechts herum).</summary>
    internal void TurnImage(int quarters)
    {
        image.Turns += quarters;
        if (imageWindow is not null) imageWindow.View.Turns = image.Turns;
        if (kept is null) return;
        (kept.Turned, kept.TurnedAt) = (true, Environment.TickCount64);
        keepTimer.Start();
    }

    /// <summary>Empfangener Teil des Bildes, gedreht wie angezeigt.</summary>
    internal Bitmap? ImageSnapshot()
    {
        if (picture is not { } bitmap || imageRows == 0) return null;
        var snapshot = bitmap.Clone(new Rectangle(0, 0, bitmap.Width, fax ? imageRows : bitmap.Height), bitmap.PixelFormat);
        snapshot.RotateFlip((RotateFlipType)image.Turns); // Rotate90FlipNone = 1 … Rotate270FlipNone = 3
        return snapshot;
    }

    private void SaveImage(IWin32Window owner)
    {
        using var snapshot = ImageSnapshot();
        if (snapshot is null) return;
        using var dialog = new SaveFileDialog { Filter = L.T("PNG-Bild|*.png"), FileName = $"{(fax ? "fax" : "sstv")}-{DateTime.Now:yyyyMMdd-HHmmss}.png" };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        try { snapshot.Save(dialog.FileName, ImageFormat.Png); }
        catch (Exception ex)
        {
            ShowModeStatus(L.T("Bild konnte nicht gespeichert werden.") + " " + ex.Message);
            if (owner is ImageWindow) MessageBox.Show(owner, status.Text, "TRX-Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ReplaceImage(Bitmap? replacement)
    {
        var previous = picture;
        picture = replacement;
        int received = replacement is null ? 0 : imageRows;
        image.SetImage(replacement, received);
        HaveImage(false);
        if (imageWindow is not null)
        {
            imageWindow.CanSave = false;
            imageWindow.View.SetImage(replacement, received);
        }
        previous?.Dispose();
    }

    private void UpdateButtons()
    {
        reset.Enabled = capture is { Stop.IsCancellationRequested: false } && DigitalPresets.IsDecodable(selection.Mode);
    }

    public void ApplyTheme()
    {
        var theme = Theme.Current;
        BackColor = Areas.Ground;
        ForeColor = mode.ForeColor = theme.Text;
        status.ForeColor = theme.Muted;
        statusRow.BackColor = mode.BackColor = resultTabs.BackColor = Areas.Field;
        imageTools.BackColor = Areas.Field;
        status.BackColor = viewSwitch.BackColor = sstvReceive.BackColor = sstvLabel.BackColor = Areas.Field;
        sstvLabel.ForeColor = BarSurface.Caption;
        sstvFormat.BackColor = theme.Surface2;
        sstvFormat.ForeColor = theme.Text;
        Theme.ApplyScrollbars(sstvFormat, theme.IsDark);
        clockBar.BackColor = theme.Warn;
        clockText.ForeColor = Color.White;
        text.BackColor = image.BackColor = Areas.Field;
        wsprList.BackColor = wsprView.BackColor = Areas.Field;
        ftxList.BackColor = ftxView.BackColor = Areas.Field; ftxList.ForeColor = theme.Text; Theme.ApplyScrollbars(ftxList, theme.IsDark); ftxHead.Invalidate(); ftxList.Invalidate(); tiles.Invalidate(); resultFtx.Invalidate();
        wsprList.ForeColor = theme.Text;
        Theme.ApplyScrollbars(wsprList, theme.IsDark);
        wsprHead.Invalidate(); wsprList.Invalidate(); resultWspr.Invalidate();
        text.ForeColor = theme.Text;
        devices.BackColor = pair.BackColor = theme.Surface2;
        devices.ForeColor = pair.ForeColor = theme.Text;
        Theme.ApplyScrollbars(devices, theme.IsDark);
        Theme.ApplyScrollbars(text, theme.IsDark);
        modeBar.ApplyTheme();
        transmit.ApplyTheme();
        qso.ApplyTheme();
        contestView?.ApplyTheme();
        js8.ApplyTheme();
        heard.ApplyTheme();
        split.BackColor = Areas.Ground;
        spectrum.ApplyTheme();
        imageWindow?.ApplyTheme();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            rig.StatusChanged -= OnRadioStatus;
            contestView?.Dispose(); // liegt ausgeschaltet in keinem Behälter
            watch.Dispose();
            timer.Dispose();
            runnerTimer.Dispose();
            clockTimer.Dispose();
            txTimer.Dispose();
            if (capture is { } running)
            {
                capture = null;
                running.Stop.Cancel();
                try { running.Work.Wait(500); }
                catch (AggregateException) { }

                if (running.Work.IsCompleted) running.Stop.Dispose();
                else
                {
                    _ = running.Work.ContinueWith(task =>
                    {
                        _ = task.Exception;
                        running.Stop.Dispose();
                    }, TaskScheduler.Default);
                }
            }
            StoreImages();
            keepTimer.Dispose();
            imageWindow?.Dispose();
            imageWindow = null;
            ReplaceImage(null);
        }
        base.Dispose(disposing);
    }

    private sealed class ReceptionSession(DecoderSelection initialSelection, AudioInputDevice device)
    {
        public readonly AudioInputDevice Device = device;
        public volatile int Rate;
        /// <summary>SSTV: von Hand gewähltes Verfahren, leer = automatisch. Gilt ohne Neustart des Decoders, damit ein laufendes Bild nicht abreißt.</summary>
        public volatile string SstvMode = "";
        /// <summary>Bisher gelesene Werte, nur im Lesethread.</summary>
        public long Heard;
        private long lastSamples = Environment.TickCount64;
        public long LastSamples { get => Volatile.Read(ref lastSamples); set => Volatile.Write(ref lastSamples, value); }
        public readonly CancellationTokenSource Stop = new();
        public readonly ConcurrentQueue<Action> Results = new();
        public Task Work = Task.CompletedTask;
        private DecoderSelection selection = initialSelection;

        public DecoderSelection Selection => Volatile.Read(ref selection);
        public void Reset(DecoderSelection value) => Volatile.Write(ref selection, value with { });

        /// <summary>Ergebnis eines Decoders für die Oberfläche; verworfen, sobald inzwischen etwas anderes gewählt ist (auch noch beim Anzeigen).</summary>
        public void Report(DecoderSelection configuration, Action action)
        {
            if (!ReferenceEquals(Selection, configuration)) return;
            Results.Enqueue(() => { if (ReferenceEquals(Selection, configuration)) action(); });
        }
    }
}

