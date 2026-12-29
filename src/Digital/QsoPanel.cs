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

    // Rückfrage nach drei Versuchen: bleibt stehen, bis sie beantwortet ist; solange wird nicht gesendet
    private readonly Panel question = new() { Dock = DockStyle.Top, Height = 38, Visible = false, Padding = new Padding(8, 4, 4, 4) };
    private readonly Label questionText = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ModernButton resume = new(L.T("Weiter versuchen")) { Dock = DockStyle.Right };
    private readonly ModernButton cancel = new(L.T("Abbrechen")) { Dock = DockStyle.Right };
    private readonly QsoRunner runner;

    // FT8/FT4: Kontaktkarte, daneben der Verlauf als Sprechblasen; in der Kachelansicht oder bei wenig Platz kompakt über der Liste
    private const int LadderMinWidth = 330, BubblesMinWidth = 250, CardGap = 8;
    private readonly QsoCard card;
    private readonly ListBox bubbles = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 48, BorderStyle = BorderStyle.None, IntegralHeight = false, Cursor = Cursors.Hand, Visible = false };
    private readonly Panel gap = new() { Visible = false };
    private FtxView view;
    private Control? cardHost;

    internal event Action? ResumeClicked, CancelClicked;
    internal event Action<QsoStep>? StepChosen;
    internal event Action<FtxSpot>? SpotClicked;

    internal QsoPanel(QsoFlow flow, QsoRunner runner)
    {
        this.runner = runner;
        this.flow = flow;
        Dock = DockStyle.Fill;
        Padding = new Padding(10, 0, 0, 0);
        list.AccessibleName = L.T("Eigener Funkverkehr");
        var tip = new ModernTip();
        foreach (var step in QsoFlow.StepsFor("FT8"))
        {
            var button = new ModernButton(StepName(step), ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
            button.Width = TextRenderer.MeasureText(button.Text, button.Font).Width + 14;
            tip.SetToolTip(button, L.T("Diese Meldung in das Sendefeld einsetzen. Gesendet wird erst mit „Senden“, danach läuft der Kontakt bis 73 von selbst weiter."));
            button.Click += (_, _) => StepChosen?.Invoke(step);
            buttons.Add(step, button);
            steps.Controls.Add(button);
        }
        card = new QsoCard(flow, runner) { Visible = false };
        card.StepChosen += step => StepChosen?.Invoke(step);
        bubbles.AccessibleName = L.T("Eigener Funkverkehr");
        bubbles.DrawItem += DrawBubble;
        bubbles.HandleCreated += (_, _) => Theme.ApplyScrollbars(bubbles, Theme.Current.IsDark);
        bubbles.SizeChanged += (_, _) => bubbles.Invalidate();
        OnItemClick(bubbles, spot => SpotClicked?.Invoke(spot));
        SizeChanged += (_, _) => Arrange();
        list.DrawItem += Draw;
        list.HandleCreated += (_, _) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        OnItemClick(list, spot => SpotClicked?.Invoke(spot));
        gap.Paint += (_, e) => PaintGap(e.Graphics, gap);
        question.Paint += (_, e) =>
        {
            if (Relief.Flat || !QsoFlow.IsFtx(flow.Mode)) return;
            using var ground = new SolidBrush(Relief.Ground);
            e.Graphics.FillRectangle(ground, 0, question.Height - Under, question.Width, Under);
            PaintGap(e.Graphics, question);
        };
        question.Controls.AddRange([questionText, resume, cancel]);
        resume.Click += (_, _) => ResumeClicked?.Invoke();
        cancel.Click += (_, _) => CancelClicked?.Invoke();
        Controls.AddRange([list, bubbles, gap, card, question, steps, station]);
        ShowFlow();
    }

    internal static string StepName(QsoStep step) => step switch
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
        // Sprechblasen: neueste unten; nicht wegrollen, wenn der Nutzer gerade weiter oben liest
        bool atEnd = bubbles.TopIndex + bubbles.ClientSize.Height / bubbles.ItemHeight >= bubbles.Items.Count - 1;
        bubbles.BeginUpdate();
        bubbles.Items.Add(spot);
        while (bubbles.Items.Count > MaxEntries) bubbles.Items.RemoveAt(0);
        if (atEnd) ShowLatest();
        bubbles.EndUpdate();
    }

    /// <summary>Was die Rahmen auf den Streifen zwischen ihnen zeichnen.</summary>
    private void PaintGap(Graphics g, Control strip)
    {
        if (Relief.Flat) return;
        g.TranslateTransform(-strip.Left, -strip.Top);
        if (card.Parent == this) Relief.Paint(g, card.Bounds);
        Relief.Paint(g, BubblesShown ? bubbles.Bounds : list.Bounds);
        g.TranslateTransform(strip.Left, strip.Top);
    }

    private void ShowLatest() => bubbles.TopIndex = Math.Max(0, bubbles.Items.Count - bubbles.ClientSize.Height / bubbles.ItemHeight);

    /// <summary>Gewählte Ansicht für FT8/FT4; andere Betriebsarten behalten Knöpfe und Liste.</summary>
    internal FtxView View { get => view; set { view = value; Arrange(); } }
    /// <summary>
    /// FT8/FT4 im großen Fenster: eigener Platz für die Kontaktkarte in der Ansicht „Kontakt“; hier bleibt dann nur der Verlauf.
    /// null = alles in diesem Bereich.
    /// </summary>
    internal Control? CardHost
    {
        get => cardHost;
        set { cardHost = value; Arrange(); }
    }

    /// <summary>Rand links zur Liste daneben; im großen Fenster steht der Verlauf allein, dafür mit Abstand zum Spektrum darüber.</summary>
    private void SetPadding()
    {
        var around = Relief.Around;
        Padding = Relief.Flat ? new Padding(cardHost is null ? 10 : 0, 0, 0, 0)
            : new Padding(around.Left + (cardHost is null ? 4 : 0), cardHost is null ? around.Top : 6, around.Right, around.Bottom);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Relief.Flat) return;
        var g = e.Graphics;
        var area = DisplayRectangle;
        if (!QsoFlow.IsFtx(flow.Mode))
        {
            Relief.Paint(g, area);
            g.TranslateTransform(area.X, area.Y);
            Relief.Head(g, area.Width, station.Height);
            g.TranslateTransform(-area.X, -area.Y);
            return;
        }
        if (card.Parent == this) Relief.Paint(g, card.Bounds);
        Relief.Paint(g, BubblesShown ? bubbles.Bounds : list.Bounds);
    }

    /// <summary>Für den Selbsttest.</summary>
    internal QsoCard Card => card;
    internal bool BubblesShown { get; private set; }

    /// <summary>Teile je nach Betriebsart, Ansicht und Platz anordnen.</summary>
    private void Arrange()
    {
        bool ftx = QsoFlow.IsFtx(flow.Mode);
        SetPadding();
        int width = ClientSize.Width - Padding.Horizontal;
        // mit Rahmen bleibt darunter ein Streifen frei
        question.Padding = new Padding(8, 4, 4, ftx ? 4 + Under : 4);
        question.Height = (width < 560 ? 52 : 38) + (ftx ? Under : 0); // schmal: Rückfrage zweizeilig, damit sie ganz zu lesen ist
        int height = ClientSize.Height - (runner.Pause is null ? 0 : question.Height);
        bool apart = ftx && cardHost is not null && view == FtxView.Contact;
        BubblesShown = apart || ftx && view == FtxView.Contact && width >= LadderMinWidth + CardGap + BubblesMinWidth && height >= QsoCard.LadderMinHeight;
        SuspendLayout();
        station.Visible = steps.Visible = !ftx;
        station.Padding = new Padding(Relief.Flat ? 0 : 5, 0, 0, 0);
        if (apart != (card.Parent != this))
        {
            if (apart) cardHost!.Controls.Add(card);
            else { Controls.Add(card); Controls.SetChildIndex(card, Controls.GetChildIndex(gap) + 1); }
        }
        card.Visible = ftx;
        gap.Visible = ftx && !apart;
        card.Ladder = BubblesShown;
        card.Dock = apart ? DockStyle.Fill : BubblesShown ? DockStyle.Left : DockStyle.Top;
        gap.Dock = BubblesShown ? DockStyle.Left : DockStyle.Top;
        if (apart) { }
        else if (BubblesShown) { card.Width = Math.Max(LadderMinWidth, Math.Min(470, (width - CardGap) / 2)); gap.Width = CardGap + 2 * Relief.Edge; }
        else { card.Height = QsoCard.ChainHeight; gap.Height = Relief.Flat ? 4 : 2 * Relief.Edge + Relief.Shadow + 2; }
        bool shown = bubbles.Visible;
        bubbles.Visible = BubblesShown;
        list.Visible = !BubblesShown;
        list.ItemHeight = ftx ? FtxLook.ListRow : 22;
        ResumeLayout(true);
        if (BubblesShown && !shown) ShowLatest();
        Invalidate();
    }

    private static int Under => Relief.Flat ? 0 : Relief.Edge + 3;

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
        bool asked = question.Visible;
        question.Visible = runner.Pause is not null;
        questionText.Text = runner.Pause switch
        {
            not null when runner.AnsweredLate => L.F("{0} hat doch noch geantwortet. Weitermachen?", flow.Partner),
            QsoPause.NoAnswer => L.F("{0} antwortet nicht. Weiter versuchen?", flow.Partner),
            QsoPause.Busy => L.F("{0} arbeitet gerade mit {1}. Weiter versuchen?", flow.Partner, runner.BusyWith),
            QsoPause.NoReception => L.T("Angehalten: kein Empfang. Weiter versuchen?"),
            _ => ""
        };
        if (asked != (runner.Pause is not null) || card.Visible != QsoFlow.IsFtx(flow.Mode)) Arrange();
        card.Invalidate();
    }

    /// <summary>Für den Selbsttest: Text der sichtbaren Rückfrage, sonst leer.</summary>
    internal string Question => runner.Pause is null ? "" : questionText.Text;
    internal void TestAnswer(bool go) { if (go) ResumeClicked?.Invoke(); else CancelClicked?.Invoke(); }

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
        if (runner.Active && runner.Attempts > 0) parts.Add(L.F("Versuch {0} von {1}", runner.Attempts, QsoRunner.MaxAttempts));
        if (flow.Done) parts.Add(L.T("Kontakt beendet"));
        return string.Join("  ·  ", parts);
    }

    private void Draw(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not FtxSpot s) return;
        var t = Theme.Current;
        bool own = s.Message.StartsWith(SentMark, StringComparison.Ordinal);
        if (QsoFlow.IsFtx(s.Mode))
        {
            FtxLook.Row(e, s, null, false);
            var row = e.Bounds;
            FtxLook.Text(e.Graphics, FtxLook.Clock(s), FtxLook.List, new Rectangle(row.X + 14, row.Y, 54, row.Height), t.Muted);
            FtxLook.Text(e.Graphics, own ? "TX" : FtxLook.Snr(s), FtxLook.List, new Rectangle(row.X + 66, row.Y, 32, row.Height), own ? FtxLook.Own : t.Text, TextFormatFlags.Right);
            FtxLook.Message(e.Graphics, s, FtxLook.List, FtxLook.ListBold, Rectangle.FromLTRB(row.X + 112, row.Y, DrawPower(e.Graphics, s, row), row.Bottom));
            return;
        }
        FillRow(e, s, list.BackColor);
        string[] cells = [s.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), own ? "TX" : s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture), s.Message.Replace('\n', ' ')];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < Columns.Length ? e.Bounds.X + Columns[i + 1] - 4 : DrawPower(e.Graphics, s, e.Bounds);
            var r = Rectangle.FromLTRB(e.Bounds.X + Columns[i], e.Bounds.Y, Math.Max(e.Bounds.X + Columns[i] + 10, right), e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 2 ? bold : list.Font, r, i == 2 ? MessageColor(s.Message) : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Leistung einer eigenen Sendung rechtsbündig in der Zeile. Liefert, wo der Text davor enden muss.</summary>
    private static int DrawPower(Graphics g, FtxSpot s, Rectangle row)
    {
        if (s.Power is not { Text.Length: > 0 } power) return row.Right - 4;
        int width = FtxLook.Width(g, power.Text, FtxLook.Small);
        FtxLook.Text(g, power.Text, FtxLook.Small, new Rectangle(row.Right - 8 - width, row.Y, width + 1, row.Height), Theme.Current.Muted);
        return row.Right - 16 - width;
    }

    /// <summary>Für den Selbsttest: Leistung der letzten eigenen Sendung.</summary>
    internal string LastPower => list.Items.OfType<FtxSpot>().FirstOrDefault(FtxLook.IsSent)?.Power?.Text ?? "";

    /// <summary>Eine Leistung ist eingetragen: Verlauf neu zeichnen.</summary>
    internal void ShowPower() { bubbles.Invalidate(); list.Invalidate(); }

    /// <summary>Verlauf wie ein Gespräch: Empfangenes links, eigene Sendungen rechts.</summary>
    private void DrawBubble(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= bubbles.Items.Count || bubbles.Items[e.Index] is not FtxSpot s) return;
        var t = Theme.Current;
        var g = e.Graphics;
        using (var brush = new SolidBrush(bubbles.BackColor)) g.FillRectangle(brush, e.Bounds);
        bool own = FtxLook.IsSent(s), mine = FtxLook.IsMine(s);
        // Oben rechts, wie stark: Empfangenes in dB, eigene Sendung mit ihrer Leistung
        string head = FtxLook.Clock(s) + (own ? "   " + L.T("gesendet") : ""), strength = own ? s.Power?.Text ?? "" : FtxLook.Snr(s) + " dB", body = FtxLook.Body(s);
        int room = e.Bounds.Width - 16;
        int width = Math.Min(room, Math.Max(Math.Min(210, room), 26 + Math.Max(FtxLook.Width(g, head, FtxLook.Small) + 14 + FtxLook.Width(g, strength, FtxLook.Small), FtxLook.Width(g, body, FtxLook.LargeBold))));
        var r = new Rectangle(own ? e.Bounds.Right - 8 - width : e.Bounds.X + 8, e.Bounds.Y + 3, width, e.Bounds.Height - 6);
        var fill = own ? FtxLook.Tint(FtxLook.Own, 0.2f) : mine ? FtxLook.Tint(t.Danger, 0.35f) : t.Surface2;
        FtxLook.Box(g, r, fill, (e.State & DrawItemState.Selected) != 0 && bubbles.Focused ? t.Accent : own ? FtxLook.Own : mine ? t.Danger : t.Border, 8);
        var quiet = mine ? Theme.Mix(t.Muted, t.Text, 0.5f) : t.Muted;
        FtxLook.Text(g, head, FtxLook.Small, new Rectangle(r.X + 12, r.Y + 3, r.Width - 16, 16), quiet);
        FtxLook.Text(g, strength, FtxLook.Small, new Rectangle(r.X + 12, r.Y + 3, r.Width - 24, 16), quiet, TextFormatFlags.Right);
        FtxLook.Text(g, body, FtxLook.LargeBold, new Rectangle(r.X + 12, r.Y + 18, r.Width - 16, 21), FtxLook.IsCq(s) && !own ? t.Success : t.Text);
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
        BackColor = Relief.Ground;
        steps.BackColor = Relief.Inside;
        station.BackColor = HeadPanel.On;
        station.ForeColor = t.Text;
        question.BackColor = Theme.Mix(t.Bg, t.Warn, 0.45f);
        questionText.ForeColor = t.Text;
        list.BackColor = Relief.Field;
        list.ForeColor = t.Text;
        Theme.ApplyScrollbars(list, t.IsDark);
        list.Invalidate();
        gap.BackColor = Relief.Ground;
        bubbles.BackColor = Relief.Field;
        bubbles.ForeColor = t.Text;
        Theme.ApplyScrollbars(bubbles, t.IsDark);
        bubbles.Invalidate();
        card.Invalidate();
        Arrange();
    }
}
