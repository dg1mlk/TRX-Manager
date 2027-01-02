// Bedienzeile im Reiter „Digital“: Empfang, Tonlage, Takt, Pegel, Text, Vorlage, Senden/Stopp, Pegelton in einer oder zwei Zeilen; darunter Zyklus und Status.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalTransmitPanel : Panel, IBarSurface
{
    /// <summary>Zeilenhöhe der Auswahlfelder, damit sie so hoch werden wie <see cref="FieldPanel.FieldHeight"/>.</summary>
    internal static readonly int FieldItemHeight = FieldPanel.FieldHeight - Px(6);
    private static readonly int SendHeight = FieldPanel.FieldHeight + Px(4);
    private static readonly int RowHeight = Px(42), StatusHeight = Px(24), CycleHeight = Px(20), GroupGap = Px(24), MinTextWidth = Px(120), MinStatusWidth = Px(420), WarningWidth = Px(860), OneLineWidth = Px(1400),
        CompactCombo = Px(136), CompactPair = Px(176), CompactStatusWidth = Px(620), CompactStatusHeight = Px(36);
    private readonly FlowLayoutPanel receive;
    private readonly FlowLayoutPanel buttons = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
    private readonly FlowLayoutPanel settings = new() { WrapContents = true, Margin = Padding.Empty };
    /// <summary>Zusammengehöriges bricht nur gemeinsam um.</summary>
    private readonly FlowLayoutPanel toneGroup = Group(), levelGroup = Group(), outputGroup = Group(), modulation = Group();
    private readonly Control[] toneOrder;
    private readonly Control[] receiveCombos;
    private readonly Label receiveCaption = Caption("RX");
    /// <summary>Andere Tonausgabe gewählt oder Liste erneuert.</summary>
    internal event Action? OutputChanged;
    internal AudioOutputDevice? Output => output.SelectedItem as AudioOutputDevice;
    internal AudioOutputDevice[] Outputs => output.Items.OfType<AudioOutputDevice>().ToArray();

    /// <summary>Vom gemeinsamen Auswahlfeld. false = geht gerade nicht (Sendung läuft oder Gerät fehlt).</summary>
    internal bool ChooseOutput(AudioOutputDevice device)
    {
        if (transmitter.Active || !output.Items.Contains(device)) return false;
        output.SelectedItem = device;
        return true;
    }

    /// <summary>Selbsttest: feste Liste, sonst nimmt WatchOutputs das erfundene Gerät nach zwei Sekunden wieder heraus.</summary>
    internal AudioOutputDevice[]? TestDevices;
    private AudioOutputDevice[] ListOutputs() => TestDevices ?? TxAudioOutput.ListDevices();
    /// <summary>Abgezogene oder neue Geräte übernehmen, auch den Wechsel zwischen WLAN und USB. Nie während einer Sendung.</summary>
    internal void WatchOutputs()
    {
        if (transmitter.Active || output.DroppedDown) return;
        var all = ListOutputs();
        if (!Outputs.SequenceEqual(all)) RefreshOutputs();
    }

    /// <summary>Getrennte Felder für Empfang und Senden (RX, TX) oder ein gemeinsames.</summary>
    internal void ShowSeparate(bool separate)
    {
        receiveCaption.Visible = outputGroup.Visible = separate;
    }

    private readonly Panel separator = new() { Width = 1 };
    private readonly RigControl rig;
    private readonly DigitalTransmitter transmitter;
    private readonly TextBox text = new() { MaxLength = 1000, Font = new Font("Segoe UI", 10.5f), AccessibleName = L.T("Sendetext") };
    private readonly ModernButton template = new(L.T("Vorlage")) { Margin = Padding.Empty };
    /// <summary>Sendetext mit „Vorlage“ am rechten Ende.</summary>
    private readonly TextField textField;
    /// <summary>Etwas höher als die übrigen Bedienelemente.</summary>
    private readonly SendStopButton send = new() { Height = SendHeight, Margin = Padding.Empty };
    private readonly ModernButton tune = new(L.T("Pegelton 10 s")) { JoinLeft = true, Margin = Padding.Empty };
    private readonly NumberBox tone = new() { Minimum = 200, Maximum = 2850, Increment = 10, Unit = "Hz", Value = 1500, Margin = new Padding(0, 0, Px(12), 0), AccessibleName = L.T("Ton (Hz)") };
    private readonly NumberBox speed = new() { Minimum = 5, Maximum = 50, Unit = L.T("WPM"), Value = 20, Margin = new Padding(0, 0, Px(12), 0), AccessibleName = L.T("WPM") };
    /// <summary>SSTV: Sendebild und Verfahren; der Sendetext steht dort im Bild.</summary>
    internal readonly SstvSendPanel Picture = new();
    private readonly Label toneLabel = Caption(L.T("Ton")), formatLabel = Caption(L.T("Verfahren (Senden)")), textLabel = Caption(L.T("Text im Bild"));
    private bool Sstv => selection.Mode == "SSTV";
    private readonly Label slotLabel = Caption(L.T("Takt"));
    private readonly ModernCombo slot = new() { Width = Px(100), ItemHeight = FieldItemHeight, Margin = new Padding(0, 0, Px(12), 0) };
    /// <summary>WSPR: in welchem Zyklus gesendet wird (Wunsch DG1MLK 2026-12-30), wie der Takt bei FT8.</summary>
    private readonly ModernCombo pace = new() { Width = Px(146), ItemHeight = FieldItemHeight, Margin = new Padding(0, 0, Px(12), 0), Visible = false, AccessibleName = L.T("Takt") };
    /// <summary>MFSK und Olivia: Variante für Empfang und Senden, je Betriebsart gemerkt.</summary>
    private readonly Label variantLabel = Caption(L.T("Variante"));
    private readonly ModernCombo variant = new() { Width = Px(92), ItemHeight = FieldItemHeight, Margin = new Padding(0, 0, Px(12), 0), Visible = false, AccessibleName = L.T("Variante") };
    private readonly Dictionary<string, string> variants = new() { ["MFSK"] = MfskVariant.Default.Name, ["OLIVIA"] = OliviaVariant.Default.Name };
    /// <summary>Vom Nutzer gewählt.</summary>
    internal event Action<string>? VariantChosen;
    private readonly MiniSlider level = new() { Min = 1, Max = 100, KeyWidth = Px(18), Width = Px(116), Margin = new Padding(0, Px(6), Px(4), 0) };
    private readonly Label levelText = Caption("");
    private readonly ModernButton calibrate = new(L.T("Einmessen")) { JoinRight = true, Margin = new Padding(Px(4), 0, 0, 0) };
    private readonly ModernCombo output = new() { Width = Px(170), ItemHeight = FieldItemHeight, Margin = Padding.Empty, AccessibleName = L.T("Tonausgabe") };
    private readonly StatusLine status = new() { Padding = new Padding(Px(3), 0, 0, 0) };
    /// <summary>Icom: Modulationseingang, wie ihn das Gerät meldet. Feste Breite, damit die Anordnung nicht springt.</summary>
    private readonly Label input = new() { AutoSize = false, Size = new Size(Px(170), Px(24)), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = new Padding(Px(12), Px(5), 0, 0) };
    private readonly ModernButton switchInput = new("DATA MOD") { AutoSize = false, Size = new Size(Px(170), Px(30)), Margin = new Padding(Px(12), Px(2), 0, 0), Visible = false };
    private readonly CycleBar cycle;
    private readonly TxPowerWatch power = new();
    /// <summary>Läuft gerade ein Einmessen; null = nein oder vom Nutzer abgebrochen.</summary>
    private LevelCalibration? calibration;
    /// <summary>Letzter ALC- und SWR-Rohwert beim Einmessen, -1 = noch keiner.</summary>
    private int sweepAlc = -1, sweepSwr = -1;
    /// <summary>Pegel für Einton-Verfahren [0] und für PSK31 und Olivia [1], dort etwas kleiner; der Regler zeigt den der gewählten Betriebsart.</summary>
    private readonly int[] levels = [15, 12]; // vorsichtige Anfangswerte (am IC-7110 über WLAN stand die ALC bei 30 % schon hoch)
    /// <summary>Wofür die Pegel eingemessen wurden (Band, Sendeleistung in W, Tonweg oder "" = unbekannt); null = von Hand eingestellt.</summary>
    private readonly (string Band, int PowerW, string Path)?[] measured = new (string, int, string)?[2];
    /// <summary>Pegel je Band; <see cref="recalled"/> = wofür zuletzt nachgesehen wurde.</summary>
    private LevelMemory memory = new();
    private LevelKey? recalled, sweepKey;
    private int LevelSlot => TxSignal.IsLinear(selection.Mode) ? 1 : 0;
    private (string Band, int PowerW, string Path)? MeasuredFor => measured[LevelSlot];
    private int powerW = -1;
    private DataMod? dataMod;
    /// <summary>Ablage (DUP) oder Split am Gerät: Das Gerät sendet dann woanders, digital wird nicht gesendet.</summary>
    private TxShift? shift;
    private long dialHz;
    private (string Mode, long DialHz) asked, confirmed;
    private long askedAt;
    private DecoderSelection selection = new("AUTO");
    private string savedOutput = "", lastTemplate = "";
    private bool loading, closed, unconfirmed, idleShown;

    /// <summary>Ein Durchgang wird gesendet (Oberflächen-Thread).</summary>
    internal event Action<TxSignal>? Transmitted;
    /// <summary>„Senden“ gedrückt und angenommen, noch vor dem Durchgang.</summary>
    internal event Action? SendPressed;
    /// <summary>Durchgang zu Ende; true = vollständig gesendet, ohne Fehler und mit Leistung.</summary>
    internal event Action<bool>? Finished;
    /// <summary>Bei <see cref="Finished"/>: nicht gesendet, weil das Gerät nicht rechtzeitig geantwortet hat (Meldung und geplanter Beginn).</summary>
    internal (string Text, DateTimeOffset Start)? Missed { get; private set; }
    internal static string MissedText => L.T("Diese Sendung ist ausgefallen: Das Gerät hat nicht rechtzeitig geantwortet. Nächster Versuch im nächsten passenden Takt.");
    private int seriesMissed;
    /// <summary>Stopp oder Esc.</summary>
    internal event Action? StopPressed;
    private bool following;
    /// <summary>Ein FT8/FT4-Kontakt läuft selbst weiter: „Stopp“ bleibt auch zwischen den Sendungen bedienbar.</summary>
    internal bool Following { get => following; set { if (following == value) return; following = value; UpdateButtons(); } }
    /// <summary>Beginn des laufenden Durchgangs.</summary>
    internal DateTimeOffset? SendStart => transmitter.Timing?.Start;

    /// <summary>
    /// Nächste Meldung des laufenden Kontakts senden. false = geht nicht, der Grund steht in der Statuszeile; null = dieser Takt ist verpasst.
    /// </summary>
    internal bool? SendNext(string expected, int parity)
    {
        if (transmitter.Active) return null;
        if (!string.Equals(text.Text.Trim(), expected, StringComparison.OrdinalIgnoreCase)) { ShowStatus(L.T("Ablauf angehalten: Der Sendetext wurde geändert."), true); return false; }
        var signal = TxSignal.Create(new TxRequest(selection.Mode, expected, (double)tone.Value), TxGuard.Callsign, out var error);
        if (signal is null) { ShowStatus(error, true); return false; }
        // Nicht vormerken: Bis zum übernächsten Takt kann die Gegenstation geantwortet haben
        if ((DigitalTransmitter.NextStart(signal, TimeSync.UtcNow, parity) - TimeSync.UtcNow).TotalSeconds > 3) return null;
        Run(signal, parity);
        return transmitter.Active;
    }
    /// <summary>Tonausgabe; der Selbsttest setzt eine eigene ein.</summary>
    internal Func<AudioOutputDevice, ITxAudioSink> OpenSink = TxAudioOutput.Open;
    /// <summary>Für den Selbsttest: senden wie über die Knöpfe.</summary>
    internal void Transmit(TxSignal signal) => Run(signal, -1);
    internal bool Active => transmitter.Active;
    internal SendStopButton SendButton => send;
    /// <summary>Das Gerät sendet jetzt (auch Pegelton).</summary>
    internal event Action? Keyed;
    /// <summary>Sendet das Programm gerade? Aus jedem Thread.</summary>
    internal bool OnAir => transmitter.Timing is { Keyed: true };
    /// <summary>Der gerade gesendete Ton für das Spektrum, null = Empfang.</summary>
    internal (short[] Samples, int Rate)? SentAudio(int count) => transmitter.AudioAt(TimeSync.UtcNow, count);

    /// <param name="receiveControls">Bedienelemente des Empfangs, sie stehen links in derselben Zeile.</param>
    internal DigitalTransmitPanel(RigControl rig, params Control[] receiveControls)
    {
        receive = new FlowLayoutPanel { WrapContents = true, Margin = Padding.Empty };
        receiveCaption.Visible = false;
        receive.Controls.Add(receiveCaption);
        receive.Controls.AddRange(receiveControls);
        receiveCombos = receiveControls.Where(c => c is ComboBox).ToArray();
        outputGroup.Visible = false;
        outputGroup.Margin = new Padding(Px(12), 0, 0, 0);
        this.rig = rig;
        transmitter = new DigitalTransmitter(rig.TransmitAsync, device => OpenSink(device));
        transmitter.StatusChanged += value => OnUi(() => ShowStatus(value));
        transmitter.Started += signal => OnUi(() =>
        {
            ShowStatus(L.F("Sendet: {0}", (signal.Mode == "TUNE" ? L.T("Pegelton") : signal.Mode + "  " + signal.Text).Replace('\n', ' ')) + (SeriesOn ? "  ·  " + SeriesPlace(seriesSent + 1) : signal.Parts > 1 ? "  ·  " + PartPlace(signal) : ""), sending: true);
            if (SeriesOn) seriesStart = transmitter.Timing?.Start ?? TimeSync.UtcNow;
            Keyed?.Invoke();
            if (signal.Mode != "TUNE") Transmitted?.Invoke(signal);
        });
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        tone.FitWidth();
        speed.FitWidth();
        template.Height = FieldPanel.FieldHeight - Px(8);
        template.Font = new Font("Segoe UI", 9f);
        template.FitWidth();
        textField = new TextField(text, template);
        buttons.Controls.Add(send);
        toneGroup.Controls.AddRange(toneOrder = [formatLabel, Picture.Format, toneLabel, tone, speed, variantLabel, variant, slotLabel, slot, pace]);
        levelGroup.Controls.AddRange([Caption(L.T("Pegel")), level, levelText, calibrate, tune]);
        outputGroup.Controls.AddRange([Caption("TX"), output]);
        modulation.Controls.AddRange([input, switchInput]);
        settings.Controls.AddRange([toneGroup, levelGroup, outputGroup, modulation]);
        levelText.MinimumSize = new Size(TextRenderer.MeasureText("100 % ✓", levelText.Font).Width, 0); // laufender Wert verschiebt die Zeile nicht
        cycle = new CycleBar(() => { ShowSweepLevel(); return ReadCycle(); });
        Controls.AddRange([receive, separator, textLabel, textField, buttons, settings, status, cycle]);
        SizeChanged += (_, _) => Arrange(ClientSize.Width);
        slot.Items.AddRange([L.T("nächster"), L.T("gerade"), L.T("ungerade")]);
        slot.SelectedIndex = 0;
        pace.Items.AddRange([L.T("nächster"), "00, 04, 08 … min", "02, 06, 10 … min", L.T("zufällig")]);
        pace.SelectedIndex = 0;
        variant.SelectedIndexChanged += (_, _) =>
        {
            if (loading || variant.SelectedItem is not string chosen) return;
            variants[selection.Mode] = chosen;
            Save();
            VariantChosen?.Invoke(chosen);
        };
        pace.SelectedIndexChanged += (_, _) =>
        {
            Save();
            if (!SeriesOn || transmitter.Timing is { Keyed: true }) return; // läuft gerade: gilt ab der nächsten Sendung
            if (transmitter.Active) { seriesRestart = true; transmitter.Stop(); return; } // erst vorgemerkt: neu einplanen
            PlanSeries();
            ShowSeries();
        };

        var tip = new ModernTip();
        tip.SetToolTip(template, L.T("CQ-Ruf bzw. WSPR-Text mit eigenem Rufzeichen und Locator einsetzen."));
        tip.SetToolTip(level, L.T("Pegel") + "\n" + MiniSlider.KeyHint + "\n" + L.T("Der Pegel wird je Band gemerkt, zusammen mit Sendeleistung, Modulationseingang und Tonausgabe. ✓: dafür eingemessen."));
        tip.SetToolTip(tune, L.T("Dauerton zum Einstellen: Pegel so wählen, dass die ALC gerade nicht ausschlägt. Das Gerät sendet dabei!"));
        tip.SetToolTip(calibrate, L.T("Sendet höchstens 10 s einen langsam lauter werdenden Ton und stellt den Pegel so ein, dass die ALC noch nicht eingreift. Das Gerät sendet dabei! Am Gerät wird nichts verstellt."));
        tip.SetToolTip(output, L.T("Tonausgabe") + ": " + L.T("Wiedergabegerät des Funkgeräts, meist „USB Audio CODEC“ – nicht die PC-Lautsprecher."));
        tip.SetToolTip(slot, L.T("FT8/FT4: in welchem Takt gesendet wird. Beim Anklicken einer Meldung wird der Gegentakt gewählt."));

        tip.SetToolTip(variant, L.T("Muss mit der Gegenstation übereinstimmen und gilt für Empfang und Senden.") + "\n" + L.T("MFSK: 16 ist üblich, 32 und 64 sind schneller und breiter.")
            + "\n" + L.T("Olivia: Zahl der Töne / Bandbreite in Hz. 8/250 ist üblich; mehr Töne sind sicherer, mehr Bandbreite ist schneller."));
        tip.SetToolTip(pace, L.F("WSPR: in welchem 2-Minuten-Zyklus gesendet wird (Minute des Beginns). „Senden“ sendet {0}-mal, dazwischen wird empfangen, danach schaltet es sich ab. „zufällig“: im Mittel jeder 4. Zyklus.", SeriesCount));

        send.SendClicked += Send;
        send.StopClicked += () => StopTransmission();
        template.Click += (_, _) => InsertTemplate();
        tone.ValueChanged += (_, _) => ToneChanged?.Invoke();
        tune.Click += (_, _) => Run(TxSignal.LevelTone((double)tone.Value), -1);
        calibrate.Click += (_, _) => Run(TxSignal.LevelSweep((double)tone.Value), -1, new LevelCalibration());
        formatLabel.Visible = textLabel.Visible = false;
        Picture.Changed += () => { if (idleShown && Sstv && !transmitter.Active) ShowIdle(); };
        Picture.Problem += value => { if (!transmitter.Active) ShowStatus(value, true); };
        text.TextChanged += (_, _) =>
        {
            if (!Sstv) return;
            confirmed = asked = default; // ohne Rufzeichen im Text erneut nachfragen
            Picture.PictureText = text.Text;
            if (idleShown && !transmitter.Active) ShowIdle();
        };
        text.TextChanged += (_, _) => { ShowLength(); if (idleShown && selection.Mode == "WSPR" && !transmitter.Active) ShowIdle(); };
        text.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (send.MaySend()) Send(); } };
        switchInput.Click += (_, _) => { if (transmitter.Active) return; if (shift is { Active: true }) rig.ClearShift(); else if (output.SelectedItem is AudioOutputDevice d) rig.SetDataMod(IsNetwork(d)); };
        level.Changing += _ => { ShowLevel(); ApplyLevel(); };
        level.Committed += _ => { if (level.ShowsLive || level.Value == levels[LevelSlot]) return; SetByHand(CurrentKey); ShowLevel(); ApplyLevel(); if (idleShown) ShowIdle(); };
        speed.ValueChanged += (_, _) => Save();
        output.SelectedIndexChanged += (_, _) => { if (!loading && output.SelectedItem is AudioOutputDevice d) { savedOutput = d.Name; Save(); ShowInput(); string? taken = Recall(); if (idleShown) ShowIdle(); if (taken is not null) Notice(taken); OutputChanged?.Invoke(); } };
        output.DropDown += (_, _) => { if (!transmitter.Active) RefreshOutputs(); };
        VisibleChanged += (_, _) =>
        {
            if (!Visible || transmitter.Active) return;
            RefreshOutputs();
            RefreshText(); // Rufzeichen oder Locator können inzwischen in einem anderen Reiter eingetragen sein
            if (selection.Mode == "WSPR") ShowIdle();
        };
        tip.SetToolTip(input, L.T("Woher das Gerät im Datenmodus den Sendeton nimmt, und der Pegel dieses Eingangs. Am Gerät: MENU, SET, Connectors, MOD Input.")
            + "\n" + L.T("Klick: vom TRX Manager geänderte Geräteeinstellungen ansehen und zurücksetzen."));
        input.Click += (_, _) => { if (dataMod is not null && !transmitter.Active) MenuChangesDialog.Open(FindForm(), rig); };
        seriesTimer.Tick += (_, _) => SeriesTick();
        TxGuard.TxEnabledChanged += OnTxEnabled;
        rig.StatusChanged += OnRadio;
        Load();
        SetSelection(selection);
        ShowIdle();
    }

    /// <summary>
    /// Ordnet alles für die Breite an und liefert die nötige Höhe. Passt alles nebeneinander, stehen Empfang, Einstellungen, Text und Knöpfe
    /// in einer Zeile (Wunsch DG1MLK 2026-12-29). Sonst kommen die Einstellungen in die zweite Zeile, das Textfeld wird dafür breiter;
    /// im schmalen Fenster rückt auch das Senden als Ganzes in eine eigene Zeile. Gruppen bleiben immer zusammen.
    /// </summary>
    internal int Arrange(int width)
    {
        if (width <= 0) return RowHeight * 2;
        SuspendLayout();
        try
        {
            int inner = width - 2 * BarPadX;
            int height = OneRow(inner) is > 0 and var one ? one : TwoRows(inner);
            // Was unter der Zeile steht, nutzt wieder die ganze Breite
            int edge = Compact ? RowHeight - 1 : settings.Bottom;
            BarSize = (Compact ? RowHeight : settings.Bottom) + BarExtra;
            int gap = BandPad;
            foreach (Control c in Controls)
                if (c.Top < edge) c.Location = new Point(c.Left + BarPadX, c.Top + BarPadY);
                else c.Location = new Point(c.Left + BarPadX, c.Top + BarExtra + gap);
            // Takt und Meldung darunter gehören zur selben Fläche
            int end = BarSize;
            foreach (Control c in Controls)
                if (c.Visible && c.Top >= BarSize) end = Math.Max(end, c.Bottom + BandEnd);
            AreaBottom = end;
            PaintParts();
            Invalidate(true);
            return Math.Max(height + BarExtra + gap, AreaBottom + AreaGap);
        }
        finally { ResumeLayout(true); }
    }

    /// <summary>Rand der Bedienzeile links und rechts, oben, zusätzliche Höhe und Abstand zu Takt und Meldung darunter.</summary>
    private static readonly int BarPadX = DigitalPage.BarSide, BarPadY = Px(6), BarExtra = Px(4);
    /// <summary>Höhe der Bedienzeile, auch zweizeilig.</summary>
    internal int BarSize { get; private set; }
    /// <summary>Ende der Fläche mit Bedienzeile, Takt und Meldung.</summary>
    internal int AreaBottom { get; private set; }
    /// <summary>Steht nicht direkt unter der Zeile mit den Betriebsarten: eigene Fläche statt gemeinsamer.</summary>
    internal bool Alone { get => alone; set { if (alone == value) return; alone = value; Invalidate(); } }
    private bool alone = true;
    int IBarSurface.BarSize => AreaBottom;
    private static readonly int BandPad = Px(2), BandEnd = Px(5), AreaGap = Px(8);

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        Areas.PaintBar(e.Graphics, Width, 0, AreaBottom, Alone, true);
    }

    /// <summary>Hintergrund der Gruppen.</summary>
    private void PaintParts()
    {
        foreach (Control row in new Control[] { receive, buttons, settings, toneGroup, levelGroup, outputGroup, modulation, status })
            if (row.BackColor != Areas.Field) row.BackColor = Areas.Field;
    }

    /// <summary>Steht alles in einer Zeile?</summary>
    internal bool Compact { get; private set; }

    private void SetCompact(bool compact)
    {
        Compact = compact;
        foreach (var combo in receiveCombos) combo.Width = !compact ? Px(210) : combo.Tag is "pair" ? CompactPair : CompactCombo;
        output.Width = compact ? CompactCombo : Px(170);
        // „DATA MOD“ steht im einzeiligen Aufbau bei der Meldung darunter
        Control home = compact ? this : settings;
        if (modulation.Parent != home) home.Controls.Add(modulation);
    }

    private static readonly int SendTop = (FieldPanel.FieldHeight - SendHeight) / 2;

    private static int WidthOf(Control row) => row.GetPreferredSize(Size.Empty).Width;

    /// <summary>0 = passt nicht.</summary>
    private int OneRow(int width)
    {
        SetCompact(true);
        int receiveWidth = WidthOf(receive), settingsWidth = WidthOf(settings), buttonsWidth = WidthOf(buttons);
        // lange Texte (CW, RTTY, PSK31) bekommen lieber eine eigene breite Zeile
        int minText = selection.Mode switch { "CW" or "RTTY" or "PSK31" or "SSTV" or "MFSK" or "OLIVIA" => Px(280), "JS8" => Px(360), "FT8" or "FT4" => Px(150), _ => MinTextWidth } + template.Width;
        int left = receiveWidth + GroupGap + settingsWidth + Px(6);
        if (left + minText + Px(10) + buttonsWidth > width) return 0;
        receive.SetBounds(0, 0, receiveWidth, RowHeight);
        separator.Visible = true;
        separator.SetBounds(receiveWidth + GroupGap / 2 - 1, Px(5), 1, RowHeight - Px(12));
        settings.SetBounds(receiveWidth + GroupGap, 0, settingsWidth, RowHeight);
        buttons.Location = new Point(width - buttonsWidth, SendTop);
        PlaceText(left, 0, width - buttonsWidth - Px(10) - left);
        // darunter Takt, DATA MOD und Meldung (zweizeilig, damit Warnungen vollständig zu lesen sind)
        int inputWidth = WidthOf(modulation), top = RowHeight;
        if (width >= OneLineWidth)
        {
            int at = width - CompactStatusWidth;
            cycle.SetBounds(0, top + (CompactStatusHeight - CycleHeight) / 2, at - inputWidth - Px(10), CycleHeight);
            modulation.SetBounds(at - inputWidth - Px(2), top - 1, inputWidth, RowHeight - Px(2));
            status.SetBounds(at, top, CompactStatusWidth, CompactStatusHeight);
            return top + CompactStatusHeight + Px(6);
        }
        modulation.SetBounds(width - inputWidth, top - 1, inputWidth, RowHeight - Px(2));
        status.SetBounds(0, top, width - inputWidth - Px(10), CompactStatusHeight);
        top += CompactStatusHeight + Px(2);
        cycle.SetBounds(0, top, width, CycleHeight);
        return top + CycleHeight + Px(6);
    }

    /// <summary>Textfeld, bei SSTV mit Beschriftung davor.</summary>
    private void PlaceText(int left, int top, int width)
    {
        int label = Sstv ? textLabel.Width + Px(6) : 0;
        textLabel.Location = new Point(left, top + (FieldPanel.FieldHeight - textLabel.Height) / 2);
        textField.SetBounds(left + label, top, width - label, FieldPanel.FieldHeight);
    }

    private int TwoRows(int width)
    {
        SetCompact(false);
        int receiveWidth = WidthOf(receive), buttonsWidth = WidthOf(buttons);
        bool oneRow = receiveWidth + GroupGap + MinTextWidth + template.Width + Px(10) + buttonsWidth <= width;
        int receiveHeight = oneRow ? RowHeight : Math.Max(RowHeight, receive.GetPreferredSize(new Size(width, 0)).Height);
        receive.SetBounds(0, 0, oneRow ? receiveWidth : width, receiveHeight);
        int left = oneRow ? receiveWidth + GroupGap : 0, top = oneRow ? 0 : receiveHeight;
        separator.Visible = oneRow;
        separator.SetBounds(receiveWidth + GroupGap / 2 - 1, Px(5), 1, RowHeight - Px(12));
        buttons.Location = new Point(width - buttonsWidth, top + SendTop);
        PlaceText(left, top, Math.Max(Px(40), width - buttonsWidth - Px(10) - left));
        top += RowHeight;

        int settingsWidth = WidthOf(settings);
        bool statusBeside = settingsWidth + MinStatusWidth <= width;
        int settingsHeight = Math.Max(RowHeight, settings.GetPreferredSize(new Size(width, 0)).Height);
        settings.SetBounds(0, top, statusBeside ? settingsWidth : width, settingsHeight);
        // neben den Einstellungen zweizeilig, damit Warnungen vollständig zu lesen sind
        if (statusBeside) status.SetBounds(settingsWidth + Px(10), top, width - settingsWidth - Px(10), RowHeight - Px(2));
        else if (width >= OneLineWidth)
        {
            // Takt und Meldung in einer Zeile; auch die längste Warnung passt rechts daneben
            int split = width - WarningWidth;
            cycle.SetBounds(0, top + settingsHeight + Px(2), split - Px(10), CycleHeight);
            status.SetBounds(split, top + settingsHeight, WarningWidth, StatusHeight);
            return top + settingsHeight + StatusHeight + Px(6);
        }
        else status.SetBounds(0, top + settingsHeight, width, StatusHeight);
        top += settingsHeight + (statusBeside ? 0 : StatusHeight);
        cycle.SetBounds(0, top, width, CycleHeight);
        return top + CycleHeight + Px(6);
    }

    /// <summary>MFSK und Olivia ohne Angabe: die zuletzt benutzte Variante.</summary>
    internal DecoderSelection WithVariant(DecoderSelection next)
        => next.Variant.Length == 0 && variants.TryGetValue(next.Mode, out var last) ? next with { Variant = last } : next;

    private void ShowVariant()
    {
        variantLabel.Visible = variant.Visible = variants.ContainsKey(selection.Mode);
        if (!variants.ContainsKey(selection.Mode)) return; // für Fotos auch bei verdecktem Reiter
        bool before = loading;
        loading = true;
        object[] names = selection.Mode == "MFSK" ? [.. MfskVariant.All.Select(v => v.Name)] : [.. OliviaVariant.All.Select(v => v.Name)];
        if (!variant.Items.Cast<object>().SequenceEqual(names)) { variant.Items.Clear(); variant.Items.AddRange(names); }
        variant.SelectedItem = selection.Mode == "MFSK" ? MfskVariant.Find(selection.Variant).Name : OliviaVariant.Find(selection.Variant).Name;
        loading = before;
    }

    /// <summary>Betriebsart, RTTY-Daten und angeklickte Tonlage vom Empfänger übernehmen.</summary>
    internal void SetSelection(DecoderSelection next)
    {
        bool modeChanged = next.Mode != selection.Mode;
        if (modeChanged) noticeUntil = 0; // z. B. „Filter für SSTV …“ gehört zur bisherigen Betriebsart
        if (!level.ShowsLive && level.Value != levels[LevelSlot]) SetByHand(CurrentKey); // gerade erst verstellt: gehört zur bisherigen Betriebsart
        selection = next;
        if (level.Value != levels[LevelSlot]) { level.Value = levels[LevelSlot]; ShowLevel(); }
        if (next.SelectedAudioHz is { } picked) SetTone(picked);
        else if (modeChanged) SetTone(next.Mode switch { "CW" => 700, "RTTY" => next.AudioCenterHz > 0 ? next.AudioCenterHz : 2040, "PSK31" => 1000, "SSTV" => 1900, _ => 1500 });
        speed.Visible = next.Mode == "CW";
        tone.Visible = toneLabel.Visible = !Sstv; // die Tonlage von SSTV ist fest
        formatLabel.Visible = Picture.Format.Visible = textLabel.Visible = Sstv;
        ShowVariant();
        slot.Visible = next.Mode is "FT8" or "FT4";
        ShowLength();
        slotLabel.Visible = next.Mode is "FT8" or "FT4" or "WSPR";
        pace.Visible = next.Mode == "WSPR";
        // Erst jetzt sichtbar gewordene Elemente können sonst vor ihrer Beschriftung landen
        for (int i = 0; i < toneOrder.Length; i++) toneGroup.Controls.SetChildIndex(toneOrder[i], i);
        // Vorlage der alten Betriebsart nicht stehen lassen; selbst Geschriebenes bleibt
        if (modeChanged && text.Text == lastTemplate) text.Text = lastTemplate = "";
        if (modeChanged) FillPictureText();
        RefreshText();
        UpdateButtons();
        if (EndIfChanged()) return;
        if (!transmitter.Active) ShowIdle();
    }

    /// <summary>Kann eine Antwort vorbereitet werden? Sonst den Grund anzeigen.</summary>
    internal bool CheckReady()
    {
        if (!TxGuard.TxEnabled) { ShowIdle(); return false; }
        if (!transmitter.Active) return true;
        ShowStatus(L.T("Es läuft noch eine Sendung: erst mit Stopp (Esc) abbrechen oder das Ende abwarten, dann die Antwort wählen."), true);
        return false;
    }

    /// <summary>Fertige Meldung in das Sendefeld (gesendet wird erst mit „Senden“). replace: auch selbst Geschriebenes ersetzen.</summary>
    internal void Prepare(string message, bool replace)
    {
        if (!replace && text.TextLength > 0 && text.Text != lastTemplate) return;
        text.Text = lastTemplate = message;
        if (!transmitter.Active) ShowStatus(Following ? L.F("Als Nächstes: {0}", message) : L.F("Vorbereitet: {0} – „Senden“ schickt es ab.", message));
    }

    /// <summary>FT8/FT4: im Takt nach der Gegenstation senden.</summary>
    internal void SetOppositeSlot(FtxSpot spot) => slot.SelectedIndex = TxSignal.SlotIndex(spot.Time, TxSignal.PeriodOf(spot.Mode)) % 2 == 0 ? 2 : 1;

    /// <summary>FT8/FT4: auf der Frequenz der Gegenstation senden; das ganze Signal bleibt im Sendebereich.</summary>
    internal void SetFtxTone(double hz) => SetTone(Math.Min(hz, selection.Mode == "FT4" ? 2800 : 2840));

    /// <summary>Anruf bei einer DXpedition: Frequenzhinweis und CQ-Sperre danach richten.</summary>
    internal bool Dxpedition { get => dxpedition; set { dxpedition = value; SetToneFloor(200); if (!transmitter.Active) ShowIdle(); } }
    private bool dxpedition;
    /// <summary>Tiefster einstellbarer Ton; beim Anruf einer DXpedition 1000 Hz, darunter hört sie nicht.</summary>
    internal void SetToneFloor(int hz) { decimal now = tone.Value; tone.Minimum = hz; tone.Value = now; }
    internal event Action? ToneChanged;

    /// <summary>Vom Programm eingesetzten Text entfernen, selbst Geschriebenes bleibt.</summary>
    internal void ClearPrepared() { if (text.Text == lastTemplate) text.Text = lastTemplate = ""; }

    /// <summary>Hinweis in der Statuszeile.</summary>
    internal void Say(string value) => ShowStatus(value);
    /// <summary>Warnung in der Statuszeile; gesendet werden kann trotzdem.</summary>
    internal void Warn(string value) => ShowStatus(value, true);

    private string notice = "";
    private long noticeUntil;

    /// <summary>Nebensächliche Meldung für einige Sekunden; Warnungen, Sendung und andere Meldungen haben Vorrang.</summary>
    internal void Notice(string value)
    {
        if (transmitter.Active || !idleShown) return;
        (notice, noticeUntil) = (value, Environment.TickCount64 + 8000);
        ShowIdle();
    }

    /// <summary>Für den Selbsttest: Sendetext, Ton und Taktauswahl.</summary>
    internal (string Text, int Tone, int Slot) Prepared => (text.Text, (int)tone.Value, slot.SelectedIndex);
    internal void TestOutput(AudioOutputDevice device)
    {
        loading = true;
        output.Items.Clear();
        output.Items.Add(device);
        output.SelectedItem = device;
        loading = false;
    }
    internal void TestType(string value) => text.Text = value;
    internal void TestSend(AudioOutputDevice device)
    {
        loading = true; // Einstellungen des Nutzers nicht ändern
        if (!output.Items.Contains(device)) output.Items.Add(device);
        output.SelectedItem = device;
        loading = false;
        Send();
    }
    internal string StatusText => status.Text;
    /// <summary>Für den Selbsttest: wie ein Klick auf die Meldungszeile.</summary>
    internal void PressStatus() => status.OnPress?.Invoke();
    internal string LevelText => levelText.Text;
    internal void TestStatus(RadioStatus state) => OnRadio(state);
    internal void TestCalibrated(CalibrationResult result) { sweepKey = CurrentKey; ApplyCalibration(result); }

    /// <summary>Esc bricht Senden und Warten ab. true = es gab etwas abzubrechen.</summary>
    internal bool StopTransmission()
    {
        // Zwischen zwei Teilen einer JS8-Meldung läuft für einen Augenblick nichts: Auch dann darf keiner mehr folgen
        if (!transmitter.Active && js8Part is not null) { js8Stopped = true; return true; }
        if (!transmitter.Active && !following && !SeriesOn) return false;
        bool series = SeriesOn;
        EndSeries(null);
        StopPressed?.Invoke();
        if (!transmitter.Active && series) { ShowStatus(L.T("WSPR-Serie beendet.")); return true; }
        if (!transmitter.Active) { ShowStatus(L.T("Ablauf angehalten.")); return true; }
        calibration = null; // abgebrochen: Pegel bleibt
        js8Stopped = true;
        transmitter.Stop();
        cycle.ShowNow();
        return true;
    }

    /// <summary>Vorbereitete Meldung senden wie mit „Senden“, mit allen Prüfungen. Eine laufende Sendung bleibt unberührt.</summary>
    internal void SendPrepared() { if (!transmitter.Active) Send(); }

    private TxRequest Request(string message) => new(selection.Mode, message, (double)tone.Value, (int)speed.Value,
        selection.RttyBaudX100 > 0 ? selection.RttyBaudX100 : 4545, selection.RttyShiftHz > 0 ? selection.RttyShiftHz : 170, selection.Variant, js8Speed);

    /// <summary>Warum sich dieser Text mit den jetzigen Einstellungen nicht senden lässt, sonst leer.</summary>
    internal string ProblemOf(string message) { TxSignal.Create(Request(message), TxGuard.Callsign, out string error); return error; }

    private void Send()
    {
        if (!TxGuard.TxEnabled || LocatorMissing && text.Text.Trim().Length == 0) { AskStation(); return; }
        string error;
        var signal = Sstv ? Picture.CreateSignal(out error) : TxSignal.Create(Request(text.Text), TxGuard.Callsign, out error);
        if (signal is null) { ShowStatus(error, true); return; }
        if (shift?.Problem is not null) { Run(signal, -1); return; } // sendet nicht, sagt nur warum
        if (dxpedition && signal.Text.StartsWith("CQ ", StringComparison.Ordinal)) { ShowStatus(L.T("Im DXpedition-Modus ruft nur die DXpedition CQ. Klick eine ihrer Meldungen an."), true); return; }
        // Falsche Frequenz: erst nachfragen. Der zweite Klick gilt für diese Frequenz und Betriebsart; ein Doppelklick zählt nicht
        if (FrequencyHint is { } hint && confirmed != (selection.Mode, dialHz))
        {
            if (asked != (selection.Mode, dialHz) || Environment.TickCount64 - askedAt < 700)
            {
                if (asked != (selection.Mode, dialHz)) askedAt = Environment.TickCount64;
                asked = (selection.Mode, dialHz);
                ShowStatus(Sstv ? L.F("{0} Trotzdem senden: nochmals „Senden“ drücken.", hint) : L.F("{0} Trotzdem hier senden: nochmals „Senden“ drücken.", hint), true);
                idleShown = true; // andere Frequenz: Hinweis verschwindet
                return;
            }
            confirmed = asked;
        }
        SendPressed?.Invoke();
        if (selection.Mode == "WSPR") { StartSeries(signal); return; }
        Run(signal, slot.Visible ? slot.SelectedIndex - 1 : -1);
    }

    // ---------------------------------------------------------------- JS8: lange Meldungen in mehreren Durchgängen hintereinander

    private FtxProtocol js8Speed = FtxProtocol.Js8Normal;
    /// <summary>JS8: Geschwindigkeit der nächsten Meldung; eine laufende behält ihre.</summary>
    internal FtxProtocol Js8Speed { get => js8Speed; set { js8Speed = value; ShowLength(); cycle.ShowNow(); } }
    /// <summary>Teil, der gerade läuft oder vorgemerkt ist; null = keine JS8-Meldung.</summary>
    private TxSignal? js8Part;
    private bool js8Stopped;
    private int js8Missed, js8HighSwr;
    private long js8Hz;
    private bool Js8Multi => js8Part is { Parts: > 1 };
    private static string PartPlace(TxSignal s) => L.F("Teil {0} von {1}", s.Part, s.Parts);

    /// <summary>„4 Teile · 1:00“ im Textfeld.</summary>
    private void ShowLength() => textField.Note = selection.Mode == "JS8" && TxGuard.TxEnabled && text.TextLength > 0
        && TxSignal.Create(new TxRequest("JS8", text.Text, 1500, Js8: js8Speed), TxGuard.Callsign, out _) is { } s ? TxSignal.Js8Length(s.Parts, js8Speed) : "";

    /// <summary>Text einsetzen, ohne etwas zu melden.</summary>
    internal void SetText(string value) { text.Text = lastTemplate = value; text.SelectionStart = text.TextLength; }

    /// <summary>
    /// Ein Teil ist zu Ende: den nächsten vormerken, einen ausgefallenen wiederholen. true = es geht weiter.
    /// „Stopp“, Fehler, fehlende Leistung, hohes SWR oder eine andere Frequenz beenden die ganze Meldung; der Grund steht dann in why.
    /// </summary>
    private bool ContinueJs8(TxSignal signal, TxResult result, out string? why)
    {
        why = null;
        if (js8Stopped || dropped is not null || !TxGuard.TxEnabled) return false;
        bool complete = result is { WasKeyed: true, Error: null, MayStillTransmit: false } && !power.NoPower;
        var next = complete ? signal.Next : result.Missed && ++js8Missed < QsoRunner.MaxMisses ? signal : null;
        if (next is null) return false;
        if (complete) js8Missed = 0;
        if (js8HighSwr >= HighSwrReadings) why = L.T("Abgebrochen: Das SWR lag über 3. Bitte Antenne und Tuner prüfen.");
        else if (selection.Mode != "JS8") why = L.T("Nicht gesendet: Die Betriebsart wurde inzwischen gewechselt.");
        else if (js8Hz > 0 && dialHz != js8Hz) why = L.T("Nicht gesendet: Die Frequenz wurde inzwischen geändert.");
        if (why is not null) return false;
        Run(next, -1);
        if (!transmitter.Active) why = status.Text; // nicht angenommen, der Grund steht schon da
        return transmitter.Active;
    }

    // ---------------------------------------------------------------- WSPR: fünf Sendungen, dazwischen Empfangszyklen

    /// <summary>So viele Sendungen je Klick, danach schaltet sich „Senden“ ab (Wunsch DG1MLK 2026-12-30).</summary>
    internal const int SeriesCount = 5;
    /// <summary>Dauer eines Zyklus; der Selbsttest kürzt ab.</summary>
    internal double SeriesCycleSeconds = 120;
    /// <summary>
    /// Zyklen bis zur nächsten Sendung, wenn die letzte im Zyklus index begann; mindestens 2, damit immer ein ganzer Empfangszyklus dazwischen liegt.
    /// Auswahl 0: jeder zweite; 1 und 2: gerade bzw. ungerade Zyklen (Minute 00, 04 … bzw. 02, 06 …); 3: zufällig 2 bis 6, im Mittel 4.
    /// </summary>
    internal static int SeriesGap(int choice, long index, Random random) => choice switch { 1 => index % 2 == 0 ? 2 : 3, 2 => index % 2 != 0 ? 2 : 3, 3 => random.Next(2, 7), _ => 2 };
    private bool seriesRestart;
    private void PlanSeries() => seriesGap = SeriesGap(pace.SelectedIndex, (long)Math.Floor(seriesStart.ToUnixTimeMilliseconds() / 1000.0 / SeriesCycleSeconds), Random.Shared);
    private int seriesGap = Px(2);
    private DateTimeOffset SeriesNext => seriesStart.AddSeconds(seriesGap * SeriesCycleSeconds);
    /// <summary>Für den Selbsttest: anderes Signal statt der 111 Sekunden.</summary>
    internal Func<TxSignal, TxSignal> SeriesSignal = signal => signal;
    private const int HighSwrReadings = 4;
    private readonly System.Windows.Forms.Timer seriesTimer = new() { Interval = 100 };
    private int seriesSent = -1, seriesHighSwr;
    private long seriesHz;
    private string? dropped;
    /// <summary>Durchgang der Serie läuft oder wartet auf seinen Takt, bis Run das Ergebnis verarbeitet hat.</summary>
    private bool seriesBusy;
    private DateTimeOffset seriesStart;

    /// <summary>Läuft eine WSPR-Serie, auch während des Empfangszyklus?</summary>
    internal bool SeriesOn => seriesSent >= 0;
    internal int SeriesSentCount => seriesSent;
    internal DateTimeOffset LastSeriesStart => seriesStart;
    /// <summary>Für den Selbsttest: Zyklus wählen, ohne die Einstellung des Nutzers zu speichern.</summary>
    internal int TestPace(int? choice) { loading = true; if (choice is { } c) pace.SelectedIndex = c; loading = false; return pace.SelectedIndex; }
    private static string SeriesPlace(int number) => L.F("Sendung {0} von {1}", number, SeriesCount);

    private void StartSeries(TxSignal signal)
    {
        if (SeriesOn) return;
        seriesSent = 0;
        seriesHz = dialHz; // gilt für alle Sendungen, auch solange die erste noch auf ihren Takt wartet
        seriesTimer.Start();
        SeriesRun(signal);
    }

    private void SeriesRun(TxSignal signal)
    {
        seriesHighSwr = 0;
        seriesBusy = true;
        // Die erste Sendung wartet auf den gewählten Zyklus, für die weiteren ist er schon berechnet
        Run(SeriesSignal(signal), seriesSent == 0 && pace.SelectedIndex is 1 or 2 ? pace.SelectedIndex - 1 : -1, series: true);
        if (transmitter.Active) return;
        seriesBusy = false;
        EndSeries(null); // nicht angenommen, der Grund steht schon da
    }

    /// <summary>Durchgang zu Ende: Empfangszyklus abwarten oder Schluss. Die Meldung des Durchgangs steht schon in der Statuszeile.</summary>
    private void SeriesSent(bool ok)
    {
        if (!ok && Missed is { } missed && ++seriesMissed < QsoRunner.MaxMisses)
        {
            seriesStart = missed.Start; // fällt schon die erste aus, gibt es noch keinen Beginn einer Sendung, nach dem sich planen ließe
            // Aussetzer der Verbindung: Die Serie geht im nächsten Takt weiter
            PlanSeries(); seriesTimer.Start(); UpdateButtons();
            ShowStatus(MissedText, true);
            return;
        }
        seriesMissed = 0;
        if (!ok) { EndSeries(null); return; }
        seriesSent++;
        if (seriesHighSwr >= HighSwrReadings) EndSeries(L.T("WSPR-Serie beendet: Das SWR lag über 3. Bitte Antenne und Tuner prüfen."));
        else if (seriesSent >= SeriesCount)
        {
            EndSeries(null);
            ShowStatus(L.F("WSPR: Alle {0} Sendungen sind fertig, das Programm sendet nicht weiter.", SeriesCount) + (power.HadHighAlc ? " " + L.T("ALC hoch: Pegel senken") : ""), power.HadHighAlc);
        }
        else { PlanSeries(); seriesTimer.Start(); ShowSeries(); UpdateButtons(); }
    }

    private void ShowSeries()
    {
        ShowStatus(L.F("WSPR: Empfang. {0} beginnt um {1} UTC, „Stopp (Esc)“ beendet die Serie.", SeriesPlace(seriesSent + 1),
            SeriesNext.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)) + (power.HadHighAlc ? " " + L.T("ALC hoch: Pegel senken") : ""), power.HadHighAlc);
        idleShown = true;
    }

    /// <summary>Warum die Serie nicht weitergehen darf; null = alles unverändert.</summary>
    private string? SeriesProblem() => !rig.Connected ? L.T("WSPR-Serie beendet: Die Verbindung zum Gerät wurde getrennt.")
        : selection.Mode != "WSPR" ? L.T("WSPR-Serie beendet: Die Betriebsart wurde gewechselt.")
        : dialHz != seriesHz ? L.T("WSPR-Serie beendet: Die Frequenz wurde geändert.")
        : !TxGuard.TxEnabled ? L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben.")
        : shift?.Problem;

    /// <summary>Im Empfangszyklus und beim Warten auf den Takt: Änderungen beenden die Serie, sonst rechtzeitig die nächste Sendung vormerken.</summary>
    private void SeriesTick()
    {
        if (!SeriesOn || closed) { seriesTimer.Stop(); return; }
        if (transmitter.Timing is { Keyed: true }) return;
        if (EndIfChanged() || seriesBusy) return;
        var next = SeriesNext;
        double left = (next - TimeSync.UtcNow).TotalSeconds;
        if (left > SeriesCycleSeconds / 10) return;
        if (left < SeriesCycleSeconds / 40) { seriesGap += 2; ShowSeries(); return; } // verpasst (z. B. Ruhezustand): im selben Takt später
        RefreshText(); // Leistung (dBm) für diese Sendung
        var signal = TxSignal.Create(new TxRequest("WSPR", text.Text, (double)tone.Value), TxGuard.Callsign, out var error);
        if (signal is null) EndSeries(error);
        else SeriesRun(signal);
    }

    /// <summary>
    /// Betriebsart oder Frequenz gewechselt, bevor getastet wurde: Eine vorgemerkte Sendung (WSPR, FT8, FT4) verfällt, eine WSPR-Serie endet.
    /// Eine laufende Sendung geht normal zu Ende. true = etwas beendet.
    /// </summary>
    private bool EndIfChanged()
    {
        if (closed || transmitter.Timing is { Keyed: true }) return false;
        string? problem = SeriesOn ? SeriesProblem()
            : !transmitter.Active || waiting is not { } w ? null
            : w.Mode != selection.Mode ? L.T("Nicht gesendet: Die Betriebsart wurde inzwischen gewechselt.")
            : w.Hz > 0 && w.Hz != dialHz ? L.T("Nicht gesendet: Die Frequenz wurde inzwischen geändert.") : null;
        if (problem is null) return false;
        waiting = null;
        dropped = transmitter.Active ? problem : null; // Run meldet sonst nur „abgebrochen“
        transmitter.Stop();
        EndSeries(null);
        ShowStatus(problem, true);
        return true;
    }

    /// <summary>Wofür die Sendung im Takt vorgemerkt ist; null = nichts vorgemerkt.</summary>
    private (string Mode, long Hz)? waiting;

    private void EndSeries(string? why)
    {
        if (!SeriesOn) return;
        seriesSent = -1;
        seriesTimer.Stop();
        UpdateButtons();
        if (why is not null) ShowStatus(why, true);
    }

    private async void Run(TxSignal signal, int parity, LevelCalibration? measure = null, bool series = false)
    {
        if (transmitter.Active || SeriesOn && !series) return;
        if (!TxGuard.TxEnabled) { AskStation(); return; }
        if (output.SelectedItem is not AudioOutputDevice device) { ShowStatus(L.T("Bitte die Tonausgabe zum Funkgerät wählen (meist „USB Audio CODEC“)."), true); return; }
        if (shift?.Problem is { } moved) { ShowStatus(L.F("Nicht gesendet: {0}", moved), true); idleShown = true; return; }
        // Nicht erst den Takt abwarten, wenn der Ton gar nicht auf Sendung ginge (geprüft wird vor dem Tasten noch einmal)
        if (IsNetwork(device) && dataMod?.Problem(true) is { } wrong) { ShowStatus(L.F("Nicht gesendet: {0}", wrong), true); idleShown = true; return; }
        power.Reset(TxSignal.IsLinear(signal.Mode));
        if (signal is { Js8: not null, Part: 1 }) { if (js8Part is null) js8Missed = 0; js8Stopped = false; js8Hz = dialHz; }
        js8Part = signal.Js8 is null ? null : signal;
        js8HighSwr = 0;
        calibration = measure;
        sweepAlc = sweepSwr = -1;
        if (measure is not null)
        {
            // gerade erst mit dem Mausrad verstellt: gilt als bisheriger Pegel
            if (levels[LevelSlot] != level.Value) SetByHand(CurrentKey);
            sweepKey = CurrentKey;
            SetSweep(true);
        }
        sentSlot = LevelSlot;
        waiting = signal.Period > 0 ? (selection.Mode, series ? seriesHz : dialHz) : null;
        var planned = signal.Period > 0 ? DigitalTransmitter.NextStart(signal, TimeSync.UtcNow, parity) : TimeSync.UtcNow;
        Missed = null;
        var task = transmitter.SendAsync(signal, device, measure is null ? level.Value / 100.0 : 1, parity, measure is not null, waiting?.Hz ?? 0);
        unconfirmed = false;
        if (signal.Mode == "SSTV" && transmitter.Active) Picture.Begin(() => transmitter.Timing);
        UpdateButtons();
        cycle.ShowNow();
        var result = await task;
        if (closed) return;
        Picture.End();
        waiting = null;
        seriesBusy = false;
        SetSweep(false);
        measure = calibration;
        calibration = null;
        RefreshText(); // Leistung kann sich seit dem Klick geändert haben
        unconfirmed = result.MayStillTransmit;
        string? js8Ended = null;
        if (signal.Js8 is not null)
        {
            if (ContinueJs8(signal, result, out js8Ended)) return;
            js8Part = null;
        }
        cycle.ShowNow();
        UpdateButtons();
        bool restart = seriesRestart;
        seriesRestart = false;
        if (restart && series && SeriesOn && !result.WasKeyed && result.Error is null)
        {
            if (seriesSent == 0) SeriesRun(signal);
            else { PlanSeries(); seriesTimer.Start(); ShowSeries(); }
            return;
        }
        if (result.MayStillTransmit) ShowStatus(L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!"), true);
        else if (result.Error is not null) ShowStatus(result.Error, true);
        else if (measure is not null && result.WasKeyed) ApplyCalibration(measure.Result());
        else if (power.NoPower) ShowStatus(NoPowerText, true);
        else if (result.WasKeyed && power.HadHighAlc) ShowStatus(L.F("Senden beendet, Empfang. Gemessene Leistung: bis {0}.", MeterCal.WattsAbout(power.Max)) + " " + L.T("ALC hoch: Pegel senken"), true);
        else ShowStatus(result.WasKeyed && power.Max >= 0 ? L.F("Senden beendet, Empfang. Gemessene Leistung: bis {0}.", MeterCal.WattsAbout(power.Max))
            : result.WasKeyed ? L.T("Senden beendet, Empfang.") : L.T("Nicht gesendet (abgebrochen)."));
        if (dropped is { } why && !result.WasKeyed) ShowStatus(why, true);
        if (js8Ended is not null) ShowStatus(js8Ended, true);
        bool sent = result is { WasKeyed: true, Error: null, MayStillTransmit: false } && !power.NoPower;
        if (result.Missed && signal.Period > 0 && dropped is null) Missed = (signal.Text, planned);
        dropped = null;
        if (signal.Js8 is not null) sent &= signal.Next is null && !js8Stopped;
        if (signal.Mode != "TUNE") Finished?.Invoke(sent);
        if (series && SeriesOn) SeriesSent(sent);
    }

    private static bool IsNetwork(AudioOutputDevice device) => device.Id == TxAudioOutput.NetworkDevice.Id;
    /// <summary>Was vor dem Senden eine Nachfrage braucht: ungewöhnliche Frequenz oder SSTV-Bild ohne Rufzeichen.</summary>
    private string? FrequencyHint => Sstv ? Picture.HasPicture && !text.Text.Contains(TxGuard.Callsign, StringComparison.OrdinalIgnoreCase) ? L.T("Im Text im Bild fehlt das eigene Rufzeichen.") : null
        : DigitalPresets.TxHint(selection.Mode, dialHz, (double)tone.Value, dxpedition);

    /// <summary>Passt der Modulationseingang zur gewählten Tonausgabe? Über USB nur beim Codec des Geräts, eine eigene Soundkarte kann an MIC oder ACC hängen.</summary>
    private string? InputProblem => output.SelectedItem is not AudioOutputDevice d || dataMod is null ? null
        : IsNetwork(d) ? dataMod.Problem(true)
        : d.Name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) ? dataMod.Problem(false) : null;

    /// <summary>Gerätestatus (Oberflächen-Thread): Messwerte beim Senden, sonst Frequenz und Modulationseingang.</summary>
    private void OnRadio(RadioStatus state)
    {
        if (closed || !state.Valid) return;
        if (transmitter.Timing is { Keyed: true } timing)
        {
            if (calibration is { } measure)
            {
                if (state.Transmitting && state.AlcRaw >= 0) sweepAlc = state.AlcRaw;
                if (state.Transmitting && measure.Feed(TimeSync.UtcNow, timing, state.PoRaw, state.AlcRaw, state.SwrRaw)) transmitter.Stop();
                if (state.Transmitting) sweepSwr = state.PoRaw == 0 ? -1 : state.SwrRaw;
                if (state.Transmitting) power.Feed(TimeSync.UtcNow, timing, state.PoRaw); // nur für die Anzeige
                return;
            }
            if (state.PowerW > 0 && state.PowerW != powerW)
            {
                int old = SetWatts;
                powerW = state.PowerW;
                power.Changed();
                // Der Text der laufenden Sendung ist schon unterwegs; für die nächste setzt RefreshText die neue Zahl ein
                if (selection.Mode == "WSPR" && old > 0 && SetWatts > 0 && TxSignal.Dbm(old) != TxSignal.Dbm(SetWatts))
                    ShowStatus(L.F("Leistung geändert: Die laufende WSPR-Sendung nennt noch die alte Leistung ({0} dBm), die nächste {1} dBm.", TxSignal.Dbm(old), TxSignal.Dbm(SetWatts)), true);
            }
            bool before = power.NoPower;
            if (state.Transmitting) power.Feed(TimeSync.UtcNow, timing, state.PoRaw, state.AlcRaw);
            if (SeriesOn && state.Transmitting && state.PoRaw > 0 && state.SwrRaw >= 0)
                seriesHighSwr = MeterCal.SwrValue(state.SwrRaw) > 3 ? seriesHighSwr + 1 : seriesHighSwr >= HighSwrReadings ? seriesHighSwr : 0;
            if (Js8Multi && state.Transmitting && state.PoRaw > 0 && state.SwrRaw >= 0 && js8HighSwr < HighSwrReadings) js8HighSwr = MeterCal.SwrValue(state.SwrRaw) > 3 ? js8HighSwr + 1 : 0;
            if (power.NoPower && !before) ShowStatus(NoPowerText, true);
            return;
        }
        bool changed = state.FrequencyHz != dialHz || state.DataMod?.Text != dataMod?.Text || TxShift.Key(state.Shift) != TxShift.Key(shift) || state.PowerW != powerW;
        powerW = state.PowerW;
        dialHz = state.FrequencyHz;
        dataMod = state.DataMod;
        var last = shift;
        shift = state.Shift;
        EndIfChanged();
        string? taken = Recall();
        bool over = notice.Length > 0 && Environment.TickCount64 >= noticeUntil;
        if (over) notice = "";
        if (!changed && taken is null) { if (over && idleShown && !transmitter.Active) ShowIdle(); return; }
        if (!level.ShowsLive) ShowLevel(); // das Häkchen gilt nur für Band, Leistung und Tonweg der Messung
        ShowInput();
        if (!transmitter.Active && !(text.Focused && text.TextLength == 0)) RefreshText(); // nicht mitten in eine Eingabe
        if (idleShown && !transmitter.Active) ShowIdle();
        if (last is { Active: true } && shift is { State: TxShift.Kind.None }) taken = taken is null ? TxShift.ClearedText(last) : TxShift.ClearedText(last) + " " + taken;
        if (taken is not null) { idleShown |= !status.Warning; Notice(taken); } // eine Warnung nach dem Senden bleibt stehen
    }

    private string BandName => DigitalPresets.HamBand(dialHz) is { Length: > 0 } band ? band : dialHz / 1000000 + " MHz";

    /// <summary>Pegel eingemessen, aber inzwischen anderes Band, andere Sendeleistung oder anderer Tonweg.</summary>
    private bool NeedsCalibration => MeasuredFor is { } m && dialHz > 0 && (m.Band != BandName || powerW >= 0 && m.PowerW >= 0 && m.PowerW != powerW
        || m.Path.Length > 0 && AudioPath is { } path && path != m.Path);

    /// <summary>Modulationseingang mit Pegel und Tonausgabe; null = Eingang (noch) nicht gelesen, obwohl das Gerät ihn meldet.</summary>
    private string? AudioPath => output.SelectedItem is not AudioOutputDevice d || DataMod.Menu(RigProfiles.Current) != 0 && (dataMod is null || dataMod.LevelPercent < 0 && (dataMod.Network || dataMod.Usb)) ? null
        : LevelMemory.Clean(dataMod is null ? d.Name : dataMod.Name + " " + dataMod.LevelPercent + " / " + d.Name);

    /// <summary>null = Band, Leistung oder Tonweg unbekannt: Dann wird kein Pegel gemerkt und keiner geholt.</summary>
    private LevelKey? CurrentKey => dialHz > 0 && powerW >= 0 && AudioPath is { } path ? new LevelKey(RigProfiles.Current.Id, BandName, powerW, path) : null;

    /// <summary>Von Hand verstellt: gilt, und wird für dieses Band gemerkt, damit ein Bandwechsel ihn nicht durch den eingemessenen ersetzt.</summary>
    private void SetByHand(LevelKey? at)
    {
        levels[LevelSlot] = level.Value;
        measured[LevelSlot] = null;
        if (at is { } key) memory.Set(key, LevelSlot, new StoredLevel(level.Value, false));
        Save();
        SaveMemory();
    }

    /// <summary>
    /// Nach einem Wechsel von Band, Leistung oder Tonweg den dafür gemerkten Pegel einstellen, nie während einer Sendung.
    /// Ist keiner gemerkt, bleibt der Pegel, und der Hinweis zum Einmessen erscheint. Ergebnis: Text für den Nutzer oder null.
    /// </summary>
    private string? Recall()
    {
        if (transmitter.Active || level.ShowsLive || level.Capture || CurrentKey is not { } key || key == recalled) return null;
        if (level.Value != levels[LevelSlot]) SetByHand(recalled); // Tasten und Mausrad melden sich erst kurz nach dem Verstellen: gehört noch zum vorigen Band
        recalled = key;
        int shown = level.Value;
        bool any = false;
        for (int i = 0; i < levels.Length; i++)
        {
            if (memory.Find(key, i) is not { } stored) continue;
            any = true;
            levels[i] = stored.Percent;
            measured[i] = stored.Measured ? (key.Band, key.PowerW, key.Path) : null;
        }
        if (!any) return null;
        level.Value = levels[LevelSlot];
        ShowLevel();
        Save();
        if (level.Value == shown || memory.Find(key, LevelSlot) is not { } now) return null;
        return now.Measured ? L.F("Pegel für {0} und {1} W übernommen: {2} %, eingemessen.", key.Band, key.PowerW, now.Percent)
            : L.F("Pegel für {0} und {1} W übernommen: {2} %, von Hand eingestellt.", key.Band, key.PowerW, now.Percent);
    }

    private void ApplyCalibration(CalibrationResult r)
    {
        switch (r.Outcome)
        {
            case CalibrationOutcome.Found:
                // eine Messung gilt für alle Betriebsarten
                (levels[0], levels[1]) = (r.Level, r.LinearLevel);
                measured[0] = measured[1] = sweepKey is { } key ? (key.Band, key.PowerW, key.Path) : (BandName, powerW, "");
                if (sweepKey is { } tested)
                {
                    memory.Set(tested, 0, new StoredLevel(r.Level, true));
                    memory.Set(tested, 1, new StoredLevel(r.LinearLevel, true));
                    recalled = tested;
                    SaveMemory();
                }
                level.Value = levels[LevelSlot];
                ShowLevel();
                Save();
                string found = LevelSlot == 1 ? L.F("Pegel für PSK31 und Olivia eingemessen: {0} %, die ALC greift dabei nicht ein.", r.LinearLevel)
                    : L.F("Pegel eingemessen: {0} % (Leistung {1}, ALC {2} %).", r.Level, MeterCal.WattsAbout(r.PoRaw), MeterCal.AlcPercent(r.AlcRaw));
                if (r.Swr > 0) ShowStatus(found);
                else ShowStatus(found + " " + L.T("Das Gerät hat kein SWR gemeldet, es wurde nicht überwacht."), true);
                idleShown = true; // bei Bandwechsel durch den Hinweis zum Neueinmessen ersetzen
                break;
            case CalibrationOutcome.HighSwr:
                ShowStatus(L.F("Einmessen abgebrochen: SWR {0}, erlaubt ist höchstens 3. Bitte Antenne und Tuner prüfen. Der Pegel bleibt.", MeterCal.SwrText(r.Swr)), true);
                break;
            case CalibrationOutcome.NoPower: ShowStatus(NoPowerText, true); break;
            case CalibrationOutcome.AlwaysHigh:
                ShowStatus(L.F("Nicht eingemessen: Die ALC greift schon bei kleinem Pegel ein. Bitte am Gerät {0} senken oder die Sendeleistung erhöhen.",
                    dataMod is null ? L.T("den Eingangspegel") : (dataMod.Network ? dataMod.NetworkName : "USB") + " MOD Level"), true);
                break;
            case CalibrationOutcome.NoReadings: ShowStatus(L.T("Nicht eingemessen: Das Gerät hat zu wenige Messwerte für Leistung und ALC gemeldet. Der Pegel bleibt."), true); break;
            default: ShowStatus(L.T("Einmessen abgebrochen, der Pegel bleibt.")); break;
        }
    }

    private void ShowInput()
    {
        input.Text = dataMod?.Text ?? "";
        input.Cursor = dataMod is null ? Cursors.Default : Cursors.Hand;
        // Falscher Eingang: Der Knopf zum Umstellen steht an der Stelle der Anzeige (der jetzige Wert steht in der Warnung daneben)
        bool wrong = InputProblem is not null && output.SelectedItem is AudioOutputDevice d && !dataMod!.Fits(IsNetwork(d));
        if (wrong) switchInput.Text = L.F("DATA MOD auf {0}", IsNetwork((AudioOutputDevice)output.SelectedItem!) ? dataMod!.NetworkName : "USB");
        if (shift is { Active: true } && TxShift.CanClear(RigProfiles.Current)) { wrong = true; switchInput.Text = L.F("{0} ausschalten", shift.Name); }
        input.Visible = !wrong;
        switchInput.Visible = wrong;
        input.ForeColor = InputProblem is null ? BarSurface.Caption : Theme.Current.Warn;
    }

    private string NoPowerText
    {
        get
        {
            bool network = output.SelectedItem is AudioOutputDevice d && IsNetwork(d);
            string causes = dataMod is not null && InputProblem is null ? L.T("Der Modulationseingang passt; bitte Pegel, MOD Level und Sendeleistung am Gerät prüfen.")
                : RigProfiles.Current.Protocol switch
                {
                    RigProtocol.IcomCiv => L.F("Am Gerät prüfen: DATA MOD auf {0}, Pegel, MOD Level und Sendeleistung.", network ? "WLAN (Wi-Fi)" : "USB"),
                    RigProtocol.YaesuCat => L.T("Am Gerät prüfen: Menü 070 auf REAR, 072 auf USB, Pegel und Sendeleistung."),
                    _ => L.T("Am Gerät prüfen: Toneingang für den Datenmodus, Pegel und Sendeleistung.")
                };
            return L.T("Keine Ausgangsleistung gemessen (0 W).") + " " + causes;
        }
    }

    /// <summary>Zyklusleiste; beim Senden mit der gemessenen Leistung.</summary>
    private CycleView ReadCycle()
    {
        var timing = transmitter.Timing;
        var view = CycleView.At(selection.Mode, TimeSync.UtcNow, timing, unconfirmed, selection.Mode == "JS8" ? js8Speed.SlotSeconds : null);
        if (timing is not null && js8Part is { Parts: > 1 } part) view = view with { Text = view.Text + "  ·  " + PartPlace(part) };
        if (timing is not { Keyed: true, Stopping: false }) return view;
        if (calibration is not null && LevelCalibration.LevelAt(TimeSync.UtcNow, timing) is > 0 and var step)
            view = view with { Text = view.Text + "  ·  " + L.F("Einmessen: Pegel {0} %", step) };
        if (SeriesOn) view = view with { Text = view.Text + "  ·  " + SeriesPlace(seriesSent + 1) };
        if (power.Last < 0) return view;
        return view with { Text = view.Text + "  ·  " + (power.NoPower ? L.T("keine Ausgangsleistung!") : L.F("Leistung {0}", MeterCal.WattsAbout(power.Last)) + (calibration is not null && sweepAlc >= 0 ? $"  ·  ALC {MeterCal.AlcPercent(sweepAlc)} %  ·  SWR {(sweepSwr >= 0 ? MeterCal.SwrText(MeterCal.SwrValue(sweepSwr)) : "–")}" : power.HighAlc ? "  ·  " + L.T("ALC hoch: Pegel senken") : "")) };
    }

    /// <summary>Beim Einmessen zeigen Regler und Prozentzahl den gerade gesendeten Pegel; danach wieder den gespeicherten.</summary>
    private void SetSweep(bool on)
    {
        if (level.ShowsLive == on) return;
        level.ShowsLive = on;
        levelText.ForeColor = on ? Theme.Current.Text : BarSurface.Caption;
        if (!on) { level.Value = levels[LevelSlot]; ShowLevel(); }
    }

    private void ShowSweepLevel()
    {
        if (!level.ShowsLive || LevelCalibration.LevelAt(TimeSync.UtcNow, transmitter.Timing) is not (> 0 and var now) || now == level.Value) return;
        level.Value = now;
        ShowLevel();
    }

    /// <summary>Höchste gemessene Leistung der letzten Sendung, "" ohne brauchbaren Messwert.</summary>
    internal string MeasuredPower => power.Max > 0 || power.NoPower ? MeterCal.WattsAbout(power.Max) : "";
    internal double MeasuredWatts => power.Max > 0 ? MeterCal.PoWatts(power.Max) : 0;
    /// <summary>Am Gerät eingestellte Leistung in Watt, 0 oder weniger = unbekannt.</summary>
    internal int SetWatts => TxSignal.SetWatts(RigProfiles.Current, dialHz, powerW);

    /// <summary>Hinweis zur dBm-Zahl im WSPR-Text: vom Gerät, selbst eingetragen oder zu prüfen.</summary>
    private void ShowWsprPower()
    {
        int watts = SetWatts;
        if (TxSignal.WsprDbm(text.Text) is not { } dbm)
            ShowStatus(L.T("Die Sendeleistung ist nicht sicher bekannt: Bitte im Text die dBm-Zahl ergänzen (23 = 0,2 W, 37 = 5 W)."), true);
        else if (watts <= 0) ShowStatus(L.F("Bereit zum Senden als {0}. Die Zahl im Text ist die Leistung in dBm (23 = 0,2 W, 37 = 5 W) – bitte prüfen.", TxGuard.Callsign));
        else if (dbm == TxSignal.Dbm(watts)) ShowStatus(L.F("Bereit zum Senden als {0}. {1} dBm = {2} W, vom Gerät.", TxGuard.Callsign, dbm, watts));
        else ShowStatus(L.F("Bereit zum Senden als {0}. {1} dBm selbst eingetragen, am Gerät sind {2} W ({3} dBm) eingestellt.", TxGuard.Callsign, dbm, watts, TxSignal.Dbm(watts)));
    }

    private void InsertTemplate()
    {
        if (!TxSignal.CanSend(selection.Mode)) { ShowIdle(); return; }
        if (StationMissing && !AskStation()) return;
        text.Text = lastTemplate = TxSignal.Template(selection.Mode, TxGuard.Callsign, ShortwaveInfo.MyLocator, SetWatts);
        text.Focus();
        text.SelectionStart = text.TextLength;
        if (selection.Mode is "FT8" or "FT4" or "JS8" && TxSignal.Grid4(ShortwaveInfo.MyLocator).Length == 0)
            ShowStatus(L.T("Vorlage ohne Locator eingesetzt. Eintragen lässt er sich über das Zahnrad oben rechts unter „Eigene Station“."));
        else ShowIdle();
    }

    /// <summary>WSPR geht nicht ohne Locator.</summary>
    private bool LocatorMissing => selection.Mode == "WSPR" && TxSignal.Grid4(ShortwaveInfo.MyLocator).Length == 0;

    /// <summary>Rufzeichen oder (WSPR) Locator fehlt.</summary>
    private bool StationMissing => !TxGuard.TxEnabled || LocatorMissing;

    /// <summary>Fehlende Angabe gleich abfragen; true = jetzt vollständig. Gesendet wird danach nicht von selbst.</summary>
    private bool AskStation()
    {
        ShowIdle();
        if (!OwnStation.Edit()) return false;
        RefreshText();
        ShowIdle();
        return !StationMissing;
    }

    /// <summary>SSTV: das leere Textfeld mit dem Rufzeichen füllen. Selbst Geschriebenes bleibt.</summary>
    private void FillPictureText()
    {
        if (!Sstv) return;
        if (text.TextLength == 0 && TxGuard.TxEnabled) text.Text = lastTemplate = TxSignal.Template("SSTV", TxGuard.Callsign, null, 0);
        Picture.PictureText = text.Text;
    }

    /// <summary>Beispiel für das leere Feld; bei WSPR den festen Text selbst einsetzen. Gesendet wird dadurch nichts.</summary>
    private void RefreshText()
    {
        text.PlaceholderText = TxSignal.Example(selection.Mode, TxGuard.Callsign, ShortwaveInfo.MyLocator);
        if (selection.Mode != "WSPR") return;
        string filled = TxSignal.FillWspr(text.Text, lastTemplate, TxGuard.Callsign, ShortwaveInfo.MyLocator, SetWatts);
        if (filled != text.Text) text.Text = lastTemplate = filled;
    }

    private void RefreshOutputs()
    {
        var all = ListOutputs();
        loading = true;
        output.Items.Clear();
        output.Items.AddRange(all);
        output.SelectedItem = TxAudioOutput.Preferred(all, savedOutput, IcomNetAudio.Selected);
        loading = false;
        ShowInput();
        OutputChanged?.Invoke();
    }

    private void UpdateButtons()
    {
        bool active = transmitter.Active, possible = TxSignal.CanSend(selection.Mode);
        // Automatik, Wetterfax: nichts zu senden
        text.Enabled = template.Enabled = tone.Enabled = speed.Enabled = slot.Enabled = possible;
        output.Enabled = possible && !active;
        tune.Enabled = calibrate.Enabled = possible && !active && !SeriesOn; // die nächste Sendung der Serie käme dazwischen
        level.Enabled = possible && !level.ShowsLive; // auch beim Senden; beim Einmessen stellt ihn das Programm
        switchInput.Enabled = !active;
        foreach (var combo in receiveCombos) if (combo.Tag is "pair") combo.Enabled = !active; // bestimmt auch die Tonausgabe
        send.Set(active || following || SeriesOn, possible || SeriesOn);
    }

    /// <summary>Für den Selbsttest: Mindestens ein Knopf, der sendet, ist bedienbar.</summary>
    internal bool CanTransmit => send is { Enabled: true, Stops: false } || tune.Enabled || calibrate.Enabled;

    private void OnTxEnabled(bool on, string call) => OnUi(() => { if (!transmitter.Active) { FillPictureText(); RefreshText(); ShowIdle(); } });

    /// <summary>SSTV ist ein Dauerträger über Minuten: Dauer nennen, bei hoher Leistung einen Rat geben.</summary>
    private void ShowPictureReady()
    {
        if (!Picture.HasPicture) { ShowStatus(L.T("Zum Senden bitte zuerst ein Bild wählen.")); return; }
        string length = SstvSendPanel.Length(Picture.Mode);
        if (SetWatts > PictureWatts) ShowStatus(L.F("Bereit zum Senden als {0}. SSTV sendet {1} min ohne Pause mit {2} W: Zur Schonung des Geräts sind höchstens etwa {3} W üblich.", TxGuard.Callsign, length, SetWatts, PictureWatts));
        else ShowStatus((SetWatts > 0 ? L.F("Bereit zum Senden als {0}, am Gerät sind {1} W eingestellt.", TxGuard.Callsign, SetWatts) : L.F("Bereit zum Senden als {0}.", TxGuard.Callsign)) + " " + L.F("Dauer {0} min.", length));
    }
    private const int PictureWatts = 50;

    private void ShowIdle()
    {
        if (SeriesOn && seriesSent > 0 && !transmitter.Active) { ShowSeries(); return; }
        if (!TxGuard.TxEnabled) ShowStatus(L.T("Senden gesperrt – hier klicken und das eigene Rufzeichen eintragen."), true, onClick: () => AskStation());
        else if (!TxSignal.CanSend(selection.Mode)) ShowStatus(L.T("Senden geht in CW, RTTY, SSTV, PSK31, MFSK, Olivia, FT8, FT4, JS8 und WSPR – bitte oben eine dieser Betriebsarten wählen."));
        else if (shift?.Problem is { } moved) ShowStatus(moved, true);
        else if (LocatorMissing) ShowStatus(L.T("Für WSPR fehlt der Locator – hier klicken und eintragen."), true, onClick: () => AskStation());
        else if (InputProblem is { } wrong) ShowStatus(wrong, true);
        else if (FrequencyHint is { } hint) ShowStatus(hint, true);
        else if (NeedsCalibration) ShowStatus(MeasuredFor!.Value.PowerW >= 0
            ? L.F("Der Pegel ist für {0} und {1} W eingemessen, jetzt ist etwas anderes eingestellt. Bitte neu einmessen.", MeasuredFor.Value.Band, MeasuredFor.Value.PowerW)
            : L.F("Der Pegel ist für {0} eingemessen. Bitte neu einmessen.", MeasuredFor.Value.Band));
        else if (selection.Mode == "WSPR") ShowWsprPower();
        else if (Sstv) ShowPictureReady();
        else ShowStatus(SetWatts > 0 ? L.F("Bereit zum Senden als {0}, am Gerät sind {1} W eingestellt.", TxGuard.Callsign, SetWatts) : L.F("Bereit zum Senden als {0}.", TxGuard.Callsign));
        if (!status.Warning && Environment.TickCount64 < noticeUntil) status.ShowNote(notice);
        idleShown = true;
    }

    private void ShowStatus(string value, bool warn = false, bool sending = false, Action? onClick = null)
    {
        idleShown = false;
        status.OnPress = onClick;
        if (warn) status.ShowWarning(value);
        else if (sending) status.ShowActive(value);
        else status.ShowNote(value);
    }

    /// <summary>Pegel der laufenden Sendung, siehe <see cref="LevelSlot"/>: nach einem Wechsel der Betriebsart gehört der Regler nicht mehr zu ihr.</summary>
    private int sentSlot;

    /// <summary>Verstellten Pegel sofort in die laufende Sendung übernehmen (Wunsch DG1MLK 2026-12-30).</summary>
    private void ApplyLevel()
    {
        if (!transmitter.Active || level.ShowsLive || sentSlot != LevelSlot) return;
        transmitter.SetLevel(level.Value / 100.0);
        power.Changed();
    }

    private void SetTone(double hz) => tone.Value = Math.Clamp((decimal)Math.Round(hz), tone.Minimum, tone.Maximum);
    /// <summary>„15 % ✓“: für Band, Leistung und Tonweg eingemessen, wie sie gerade eingestellt sind.</summary>
    private void ShowLevel() => levelText.Text = level.Value + " %" + (dialHz > 0 && !level.ShowsLive && level.Value == levels[LevelSlot] && MeasuredFor is not null && !NeedsCalibration ? " ✓" : "");

    private static FlowLayoutPanel Group() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
    private static Label Caption(string value) => new() { Text = value, AutoSize = true, Font = CaptionFont, Margin = new Padding(Px(3), Px(9), Px(6), 0) };
    private static readonly Font CaptionFont = new("Segoe UI", 9f);

    /// <summary>Was vor dem ersten Öffnen des Reiters geschah (Rufzeichen eingetragen), kam über <see cref="OnUi"/> nicht an.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (idleShown && !transmitter.Active) { FillPictureText(); RefreshText(); ShowIdle(); }
    }

    private void OnUi(Action action)
    {
        if (closed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!closed) action(); }); }
        catch (InvalidOperationException) { } // Fenster schließt gerade
    }

    // ---------------------------------------------------------------- Einstellungen: Pegel, Tonausgabe, CW-Tempo

    private static string SettingsFile => AppPaths.WindowFile("digital-senden.txt");

    private void Load()
    {
        loading = true;
        try
        {
            if (File.Exists(SettingsFile))
            {
                var lines = File.ReadAllLines(SettingsFile);
                if (lines.Length > 0 && int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out int l)) { levels[0] = Math.Clamp(l, 1, 100); levels[1] = Math.Max(1, levels[0] * 8 / 10); }
                if (lines.Length > 1) savedOutput = lines[1];
                if (lines.Length > 2 && int.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out int w)) speed.Value = Math.Clamp(w, 5, 50);
                measured[0] = Measured(lines, 3, 9);
                if (lines.Length > 5 && int.TryParse(lines[5], NumberStyles.None, CultureInfo.InvariantCulture, out int psk)) levels[1] = Math.Clamp(psk, 1, 100);
                measured[1] = Measured(lines, 6, 10);
                if (lines.Length > 8 && int.TryParse(lines[8], NumberStyles.None, CultureInfo.InvariantCulture, out int often) && often < pace.Items.Count) pace.SelectedIndex = often;
                if (lines.Length > 11) variants["MFSK"] = MfskVariant.Find(lines[11]).Name;
                if (lines.Length > 12) variants["OLIVIA"] = OliviaVariant.Find(lines[12]).Name;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        try { memory = LevelMemory.Parse(SafeFile.ReadLinesOrEmpty(MemoryFile)); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // dann ohne gemerkte Pegel
        level.Value = levels[LevelSlot];
        loading = false;
        ShowLevel();

        static (string, int, string)? Measured(string[] lines, int at, int path) => lines.Length > at + 1 && lines[at].Length > 0
            && int.TryParse(lines[at + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int watts) ? (lines[at], watts, lines.Length > path ? lines[path] : "") : null;
    }

    private static string MemoryFile => AppPaths.WindowFile("digital-pegel.txt");

    private void SaveMemory()
    {
        if (loading || TestDevices is not null) return;
        try { SafeFile.WriteAllLines(MemoryFile, memory.Lines()); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
    }

    private void Save()
    {
        if (loading || TestDevices is not null) return; // Selbsttest: Einstellungen des Nutzers nicht ändern
        try { SafeFile.WriteAllLines(SettingsFile, [levels[0].ToString(CultureInfo.InvariantCulture), savedOutput, speed.Value.ToString(CultureInfo.InvariantCulture),
            measured[0]?.Band ?? "", (measured[0]?.PowerW ?? -1).ToString(CultureInfo.InvariantCulture),
            levels[1].ToString(CultureInfo.InvariantCulture), measured[1]?.Band ?? "", (measured[1]?.PowerW ?? -1).ToString(CultureInfo.InvariantCulture), pace.SelectedIndex.ToString(CultureInfo.InvariantCulture), measured[0]?.Path ?? "", measured[1]?.Path ?? "", variants["MFSK"], variants["OLIVIA"]]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = Areas.Ground;
        PaintParts();
        separator.BackColor = BarSurface.Line;
        foreach (Control group in new[] { receive, toneGroup, levelGroup, outputGroup, modulation }) foreach (Control c in group.Controls) if (c is Label) c.ForeColor = c == levelText && level.ShowsLive ? t.Text : BarSurface.Caption;
        foreach (var combo in receiveCombos) combo.BackColor = BarSurface.Field;
        foreach (var field in new FieldPanel[] { textField, tone, speed }) field.ApplyTheme();
        ShowInput();
        textLabel.BackColor = Areas.Field;
        textLabel.ForeColor = BarSurface.Caption;
        Picture.ApplyTheme();
        output.BackColor = variant.BackColor = slot.BackColor = pace.BackColor = Picture.Format.BackColor = BarSurface.Field;
        output.ForeColor = variant.ForeColor = slot.ForeColor = pace.ForeColor = Picture.Format.ForeColor = t.Text;
        status.ApplyTheme();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closed = true;
            Picture.Dispose(); // liegt neben dem Empfangsbild, nicht in dieser Zeile
            seriesTimer.Dispose();
            transmitter.Stop();
            TxGuard.TxEnabledChanged -= OnTxEnabled;
            rig.StatusChanged -= OnRadio;
        }
        base.Dispose(disposing);
    }
}
