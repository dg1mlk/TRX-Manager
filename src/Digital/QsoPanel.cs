// Rechte Hälfte der Ergebnisse im Reiter „Digital“: Gegenstation, übliche Meldungen zum Anklicken, eigener Funkverkehr.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class QsoPanel : Panel
{
    /// <summary>Kennzeichen eigener Sendungen in den Listen.</summary>
    internal const string SentMark = "▲ ";
    private const int MaxEntries = 300;
    private static readonly int[] Columns = [6, 70, 108];

    private readonly QsoFlow flow;
    private readonly Label station = new() { Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly FlowLayoutPanel steps = new() { Dock = DockStyle.Top, Height = 28, WrapContents = false };
    private readonly Dictionary<QsoStep, ModernButton> buttons = [];
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22, BorderStyle = BorderStyle.None, IntegralHeight = false, Cursor = Cursors.Hand };

    internal event Action<QsoStep>? StepChosen;
    internal event Action<FtxSpot>? SpotClicked;

    internal QsoPanel(QsoFlow flow)
    {
        this.flow = flow;
        Dock = DockStyle.Fill;
        Padding = new Padding(10, 0, 0, 0);
        list.AccessibleName = L.T("Eigener Funkverkehr");
        var tip = new ToolTip();
        foreach (var step in QsoFlow.StepsFor("FT8"))
        {
            var button = new ModernButton(StepName(step), ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
            button.Width = TextRenderer.MeasureText(button.Text, button.Font).Width + 14;
            tip.SetToolTip(button, L.T("Diese Meldung in das Sendefeld einsetzen. Gesendet wird erst mit „Senden“."));
            button.Click += (_, _) => StepChosen?.Invoke(step);
            buttons.Add(step, button);
            steps.Controls.Add(button);
        }
        list.DrawItem += Draw;
        list.HandleCreated += (_, _) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        OnItemClick(list, spot => SpotClicked?.Invoke(spot));
        Controls.AddRange([list, steps, station]);
        ShowFlow();
    }

    private static string StepName(QsoStep step) => step switch
    {
        QsoStep.Call => L.T("Anruf"),
        QsoStep.Report => L.T("Rapport"),
        QsoStep.RogerReport => L.T("R+Rapport"),
        QsoStep.Rr73 => "RR73",
        QsoStep.Bye => "73",
        _ => "CQ"
    };

    /// <summary>Eine Zeile anklicken oder mit Enter wählen; auch zweimal hintereinander dieselbe.</summary>
    internal static void OnItemClick(ListBox box, Action<FtxSpot> action)
    {
        box.MouseClick += (_, e) =>
        {
            int i = box.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && i < box.Items.Count && box.GetItemRectangle(i).Contains(e.Location) && box.Items[i] is FtxSpot spot) action(spot);
        };
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && box.SelectedItem is FtxSpot spot) { e.Handled = true; action(spot); } };
    }

    internal void Add(FtxSpot spot)
    {
        if (list.Items.Contains(spot)) return;
        list.BeginUpdate();
        list.Items.Insert(0, spot);
        while (list.Items.Count > MaxEntries) list.Items.RemoveAt(list.Items.Count - 1);
        list.EndUpdate();
    }

    /// <summary>Gegenstation und gewählten Schritt anzeigen.</summary>
    internal void ShowFlow()
    {
        var available = QsoFlow.StepsFor(flow.Mode);
        foreach (var (step, button) in buttons)
        {
            button.Visible = available.Contains(step);
            button.Enabled = step == QsoStep.Cq || flow.Partner.Length > 0;
            button.Checked = button.Enabled && step == flow.Step;
            button.Invalidate();
        }
        station.Text = Describe();
    }

    private string Describe()
    {
        if (flow.Partner.Length == 0) return L.T("Eigener Funkverkehr") + "  ·  " + L.T("Links einen Ruf anklicken, um zu antworten.");
        var parts = new List<string> { L.T("Eigener Funkverkehr"), flow.Partner };
        if (flow.Locator.Length > 0)
        {
            parts.Add(flow.Locator);
            if (DigitalPage.Distance(flow.Locator, out var km, out var bearing)) { parts.Add(km); parts.Add(bearing); }
        }
        if (flow.Received.Length > 0) parts.Add(L.F("Rapport erhalten {0}", flow.Received));
        if (flow.Done) parts.Add(L.T("Kontakt beendet"));
        return string.Join("  ·  ", parts);
    }

    private void Draw(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not FtxSpot s) return;
        var t = Theme.Current;
        bool own = s.Message.StartsWith(SentMark, StringComparison.Ordinal);
        FillRow(e, s, list.BackColor);
        string[] cells = [s.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), own ? "TX" : s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture), s.Message.Replace('\n', ' ')];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < Columns.Length ? e.Bounds.X + Columns[i + 1] - 4 : e.Bounds.Right;
            var r = Rectangle.FromLTRB(e.Bounds.X + Columns[i], e.Bounds.Y, Math.Max(e.Bounds.X + Columns[i] + 10, right), e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 2 ? bold : list.Font, r, i == 2 ? MessageColor(s.Message) : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Zeilenhintergrund: Meldungen an das eigene Rufzeichen rot hinterlegt.</summary>
    internal static void FillRow(DrawItemEventArgs e, FtxSpot s, Color back)
    {
        var t = Theme.Current;
        var color = (e.State & DrawItemState.Selected) != 0 ? t.Selection : back;
        if (QsoFlow.IsFor(s.Message, TxGuard.Callsign)) color = Theme.Mix(color, t.Danger, 0.35f);
        using var brush = new SolidBrush(color);
        e.Graphics.FillRectangle(brush, e.Bounds);
    }

    /// <summary>Eigene Sendung orange, CQ grün, an das eigene Rufzeichen normale Schrift (auf Rot), übrige blau.</summary>
    internal static Color MessageColor(string message)
    {
        var t = Theme.Current;
        return message.StartsWith(SentMark, StringComparison.Ordinal) ? t.Warn
            : QsoFlow.IsFor(message, TxGuard.Callsign) ? t.Text
            : message.StartsWith("CQ ", StringComparison.Ordinal) ? t.Success : t.Accent;
    }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = steps.BackColor = t.Bg;
        station.ForeColor = t.Text;
        list.BackColor = t.Surface;
        list.ForeColor = t.Text;
        Theme.ApplyScrollbars(list, t.IsDark);
        list.Invalidate();
    }
}
