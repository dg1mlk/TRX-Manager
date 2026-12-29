// Sendeleiste im Reiter „Digital“: Text, Vorlage, Tonlage, Takt, Pegel, Tonausgabe, Senden/Stopp. Anfangs eingeklappt.
#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalTransmitPanel : Panel
{
    internal const int ShownHeight = 112;
    private readonly RigControl rig;
    private readonly DigitalTransmitter transmitter;
    private readonly TextBox text = new() { Width = 370, MaxLength = 1000, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(3, 7, 10, 0), AccessibleName = L.T("Sendetext") };
    private readonly ModernButton template = new(L.T("Vorlage"));
    private readonly ModernButton send = new(L.T("Senden"), ButtonKind.Warn);
    private readonly ModernButton stop = new(L.T("Stopp (Esc)"));
    private readonly ModernButton tune = new(L.T("Pegelton 10 s"));
    private readonly NumericUpDown tone = new() { Minimum = 200, Maximum = 2850, Increment = 10, Value = 1500, Width = 70, Margin = new Padding(0, 7, 12, 0), BorderStyle = BorderStyle.FixedSingle };
    private readonly NumericUpDown speed = new() { Minimum = 5, Maximum = 50, Value = 20, Width = 52, Margin = new Padding(0, 7, 12, 0), BorderStyle = BorderStyle.FixedSingle };
    private readonly Label speedLabel = Caption(L.T("WPM"));
    private readonly Label slotLabel = Caption(L.T("Takt"));
    private readonly ModernCombo slot = new() { Width = 110 };
    private readonly MiniSlider level = new() { Min = 1, Max = 100, Width = 110, Margin = new Padding(0, 9, 4, 0) };
    private readonly Label levelText = Caption("");
    private readonly ModernCombo output = new() { Width = 210, AccessibleName = L.T("Tonausgabe") };
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new Padding(3, 0, 0, 0) };
    private DecoderSelection selection = new("AUTO");
    private string savedOutput = "", lastTemplate = "";
    private bool loading, warning, closed;

    /// <summary>Ein Durchgang wird gesendet (Oberflächen-Thread).</summary>
    internal event Action<TxSignal>? Transmitted;

    internal DigitalTransmitPanel(RigControl rig)
    {
        this.rig = rig;
        transmitter = new DigitalTransmitter(rig.TransmitAsync, TxAudioOutput.Open);
        transmitter.StatusChanged += value => OnUi(() => ShowStatus(value));
        transmitter.Started += signal => OnUi(() =>
        {
            ShowStatus(L.F("Sendet: {0}", (signal.Mode == "TUNE" ? L.T("Pegelton") : signal.Mode + "  " + signal.Text).Replace('\n', ' ')), true);
            if (signal.Mode != "TUNE") Transmitted?.Invoke(signal);
        });
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        var first = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false, Margin = Padding.Empty };
        var second = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false, Margin = Padding.Empty };
        first.Controls.AddRange([text, template, send, stop, tune]);
        second.Controls.AddRange([Caption(L.T("Ton (Hz)")), tone, speedLabel, speed, slotLabel, slot, Caption(L.T("Pegel")), level, levelText, Caption(L.T("Tonausgabe")), output]);
        Controls.AddRange([status, second, first]);
        slot.Items.AddRange([L.T("nächster"), L.T("gerade"), L.T("ungerade")]);
        slot.SelectedIndex = 0;

        var tip = new ToolTip();
        tip.SetToolTip(template, L.T("CQ-Ruf bzw. WSPR-Text mit eigenem Rufzeichen und Locator einsetzen."));
        tip.SetToolTip(tune, L.T("Dauerton zum Einstellen: Pegel so wählen, dass die ALC gerade nicht ausschlägt. Das Gerät sendet dabei!"));
        tip.SetToolTip(output, L.T("Wiedergabegerät des Funkgeräts, meist „USB Audio CODEC“ – nicht die PC-Lautsprecher."));
        tip.SetToolTip(slot, L.T("FT8/FT4: in welchem Takt gesendet wird. Beim Anklicken einer Meldung wird der Gegentakt gewählt."));

        send.Click += (_, _) => Send();
        stop.Click += (_, _) => transmitter.Stop();
        template.Click += (_, _) => InsertTemplate();
        tune.Click += (_, _) => Run(TxSignal.LevelTone((double)tone.Value), -1);
        text.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Send(); } };
        level.Changing += _ => ShowLevel();
        level.Committed += _ => { ShowLevel(); Save(); };
        speed.ValueChanged += (_, _) => Save();
        output.SelectedIndexChanged += (_, _) => { if (!loading && output.SelectedItem is AudioOutputDevice d) { savedOutput = d.Name; Save(); } };
        output.DropDown += (_, _) => { if (!transmitter.Active) RefreshOutputs(); };
        VisibleChanged += (_, _) => { if (Visible && !transmitter.Active) RefreshOutputs(); };
        TxGuard.TxEnabledChanged += OnTxEnabled;
        Load();
        SetSelection(selection);
        ShowIdle();
    }

    /// <summary>Betriebsart, RTTY-Daten und angeklickte Tonlage vom Empfänger übernehmen.</summary>
    internal void SetSelection(DecoderSelection next)
    {
        bool modeChanged = next.Mode != selection.Mode;
        selection = next;
        if (next.SelectedAudioHz is { } picked) SetTone(picked);
        else if (modeChanged) SetTone(next.Mode switch { "CW" => 700, "RTTY" => next.AudioCenterHz > 0 ? next.AudioCenterHz : 2040, "PSK31" => 1000, _ => 1500 });
        speed.Visible = speedLabel.Visible = next.Mode == "CW";
        slot.Visible = slotLabel.Visible = next.Mode is "FT8" or "FT4";
        // Vorlage der alten Betriebsart nicht stehen lassen; selbst Geschriebenes bleibt
        if (modeChanged && text.Text == lastTemplate) text.Text = lastTemplate = "";
        UpdateButtons();
        if (!transmitter.Active) ShowIdle();
    }

    /// <summary>FT8/FT4: Antwort auf eine angeklickte Meldung vorbereiten (gesendet wird erst mit „Senden“).</summary>
    internal void PrepareReply(FtxSpot spot)
    {
        if (transmitter.Active || spot.Mode != selection.Mode) return;
        if (TxSignal.Reply(spot.Message, TxGuard.Callsign, ShortwaveInfo.MyLocator, spot.Snr) is not { } reply) return;
        text.Text = lastTemplate = reply;
        slot.SelectedIndex = TxSignal.SlotIndex(spot.Time, TxSignal.PeriodOf(spot.Mode)) % 2 == 0 ? 2 : 1; // Gegentakt
        ShowStatus(L.F("Antwort vorbereitet: {0}", reply));
    }

    /// <summary>Esc bricht Senden und Warten ab. true = es gab etwas abzubrechen.</summary>
    internal bool StopTransmission()
    {
        if (!transmitter.Active) return false;
        transmitter.Stop();
        return true;
    }

    private void Send()
    {
        var signal = TxSignal.Create(new TxRequest(selection.Mode, text.Text, (double)tone.Value, (int)speed.Value,
            selection.RttyBaudX100 > 0 ? selection.RttyBaudX100 : 4545, selection.RttyShiftHz > 0 ? selection.RttyShiftHz : 170), TxGuard.Callsign, out var error);
        if (signal is null) { ShowStatus(error, true); return; }
        Run(signal, slot.Visible ? slot.SelectedIndex - 1 : -1);
    }

    private async void Run(TxSignal signal, int parity)
    {
        if (transmitter.Active) return;
        if (!TxGuard.TxEnabled) { ShowIdle(); return; }
        if (output.SelectedItem is not AudioOutputDevice device) { ShowStatus(L.T("Bitte die Tonausgabe zum Funkgerät wählen (meist „USB Audio CODEC“)."), true); return; }
        var task = transmitter.SendAsync(signal, device, level.Value / 100.0, parity);
        UpdateButtons();
        var result = await task;
        if (closed) return;
        UpdateButtons();
        if (result.MayStillTransmit) ShowStatus(L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!"), true);
        else if (result.Error is not null) ShowStatus(result.Error, true);
        else ShowStatus(result.WasKeyed ? L.T("Senden beendet, Empfang.") : L.T("Nicht gesendet (abgebrochen)."));
    }

    private void InsertTemplate()
    {
        if (!TxGuard.TxEnabled) { ShowIdle(); return; }
        if (!TxSignal.CanSend(selection.Mode)) { ShowIdle(); return; }
        text.Text = lastTemplate = TxSignal.Template(selection.Mode, TxGuard.Callsign, ShortwaveInfo.MyLocator, rig.LastStatus?.PowerW ?? -1);
        text.Focus();
        text.SelectionStart = text.TextLength;
    }

    private void RefreshOutputs()
    {
        var all = TxAudioOutput.ListDevices();
        loading = true;
        output.Items.Clear();
        output.Items.AddRange(all);
        output.SelectedItem = TxAudioOutput.Preferred(all, savedOutput, IcomNetAudio.Selected);
        loading = false;
    }

    private void UpdateButtons()
    {
        bool active = transmitter.Active;
        send.Enabled = !active && TxSignal.CanSend(selection.Mode);
        tune.Enabled = output.Enabled = level.Enabled = !active;
        stop.Enabled = active;
    }

    private void OnTxEnabled(bool on, string call) => OnUi(() => { if (!transmitter.Active) ShowIdle(); });

    private void ShowIdle()
    {
        if (!TxGuard.TxEnabled) ShowStatus(L.T("Senden gesperrt: Bitte zuerst im Reiter DX-Cluster das eigene Rufzeichen eingeben."), true);
        else if (!TxSignal.CanSend(selection.Mode)) ShowStatus(L.T("Senden geht in CW, RTTY, PSK31, FT8, FT4 und WSPR – bitte oben eine dieser Betriebsarten wählen."));
        else ShowStatus(L.F("Bereit zum Senden als {0}.", TxGuard.Callsign));
    }

    private void ShowStatus(string value, bool warn = false)
    {
        warning = warn;
        status.Text = value;
        status.ForeColor = warn ? Theme.Current.Warn : Theme.Current.Muted;
    }

    private void SetTone(double hz) => tone.Value = Math.Clamp((decimal)Math.Round(hz), tone.Minimum, tone.Maximum);
    private void ShowLevel() => levelText.Text = level.Value + " %";

    private static Label Caption(string value) => new() { Text = value, AutoSize = true, Margin = new Padding(3, 11, 6, 0) };

    private void OnUi(Action action)
    {
        if (closed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!closed) action(); }); }
        catch (InvalidOperationException) { } // Fenster schließt gerade
    }

    // ---------------------------------------------------------------- Einstellungen: Pegel, Tonausgabe, CW-Tempo

    private static string SettingsFile => AppPaths.DataFile("digital-senden.txt");

    private void Load()
    {
        loading = true;
        level.Value = 30; // vorsichtiger Anfangswert
        try
        {
            if (File.Exists(SettingsFile))
            {
                var lines = File.ReadAllLines(SettingsFile);
                if (lines.Length > 0 && int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out int l)) level.Value = l;
                if (lines.Length > 1) savedOutput = lines[1];
                if (lines.Length > 2 && int.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out int w)) speed.Value = Math.Clamp(w, 5, 50);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        loading = false;
        ShowLevel();
    }

    private void Save()
    {
        if (loading) return;
        try { SafeFile.WriteAllLines(SettingsFile, [level.Value.ToString(CultureInfo.InvariantCulture), savedOutput, speed.Value.ToString(CultureInfo.InvariantCulture)]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = t.Bg;
        foreach (Control row in Controls)
        {
            row.BackColor = t.Bg;
            foreach (Control c in row.Controls)
                if (c is TextBox or NumericUpDown) { c.BackColor = t.Surface2; c.ForeColor = t.Text; }
                else if (c is Label) c.ForeColor = t.Muted;
        }
        output.BackColor = slot.BackColor = t.Surface2;
        output.ForeColor = slot.ForeColor = t.Text;
        status.ForeColor = warning ? t.Warn : t.Muted;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closed = true;
            transmitter.Stop();
            TxGuard.TxEnabledChanged -= OnTxEnabled;
        }
        base.Dispose(disposing);
    }
}
