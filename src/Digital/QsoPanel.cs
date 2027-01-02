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
    private static readonly int[] Columns = [Px(6), Px(70), Px(108)];

    private readonly QsoFlow flow;
    private readonly Label station = new() { Dock = DockStyle.Top, Height = Px(22), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly FlowLayoutPanel steps = new() { Dock = DockStyle.Top, Height = Px(28), WrapContents = false };
    private readonly Dictionary<QsoStep, ModernButton> buttons = [];
    /// <summary>Gespeicherter eigener Text, daneben der Knopf zum Ändern.</summary>
    private readonly ModernButton ownText = new(L.T("Text"), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
    private readonly ModernButton editText = new("✎", ButtonKind.Tab) { Height = Px(28), Width = Px(30), Margin = Padding.Empty, AccessibleName = L.T("Eigenen Text ändern") };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(22), BorderStyle = BorderStyle.None, IntegralHeight = false, Cursor = Cursors.Hand };

    // Rückfrage nach drei Versuchen: bleibt stehen, bis sie beantwortet ist; solange wird nicht gesendet. Auch der Wartezustand steht hier
    private readonly Panel question = new() { Dock = DockStyle.Top, Height = Px(38), Visible = false };
    private readonly Label questionText = new() { TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ModernButton resume = new(L.T("Weiter versuchen"));
    private readonly ModernButton cancel = new(L.T("Abbrechen"));
    private readonly QsoRunner runner;

    // FT8/FT4: Kontaktkarte, daneben der Verlauf als Sprechblasen; in der Kachelansicht oder bei wenig Platz kompakt über der Liste
    private static readonly int LadderMinWidth = Px(330), BubblesMinWidth = Px(250), CardGap = Px(8);
    private readonly QsoCard card;
    private readonly ListBox bubbles = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(48), BorderStyle = BorderStyle.None, IntegralHeight = false, Cursor = Cursors.Hand, Visible = false };
    private readonly Panel gap = new() { Visible = false };
    private FtxView view;
    private Control? cardHost;

    internal event Action? ResumeClicked, CancelClicked;
    /// <summary>Gegenstation, Schritt oder Zustand neu gezeigt.</summary>
    internal event Action? FlowShown;
    internal event Action<QsoStep>? StepChosen;
    internal event Action? OwnTextClicked, EditTextClicked;
    /// <summary>Im Sendefeld steht der eigene Text statt der Meldung des Schritts.</summary>
    internal bool OwnTextChosen { get; set; }
    internal event Action<FtxSpot>? SpotClicked;

    internal QsoPanel(QsoFlow flow, QsoRunner runner)
    {
        this.runner = runner;
        this.flow = flow;
        Dock = DockStyle.Fill;
        Padding = new Padding(Px(10), 0, 0, 0);
        list.AccessibleName = L.T("Eigener Funkverkehr");
        var tip = new ModernTip();
        foreach (var step in QsoFlow.StepsFor("FT8"))
        {
            var button = new ModernButton(StepName(step), ButtonKind.Tab) { Height = Px(28), Margin = Padding.Empty };
            button.Width = TextRenderer.MeasureText(button.Text, button.Font).Width + Px(14);
            tip.SetToolTip(button, L.T("Diese Meldung in das Sendefeld einsetzen. Gesendet wird erst mit „Senden“, danach läuft der Kontakt bis 73 von selbst weiter."));
            button.Click += (_, _) => StepChosen?.Invoke(step);
            buttons.Add(step, button);
            steps.Controls.Add(button);
        }
        ownText.Width = TextRenderer.MeasureText(ownText.Text, ownText.Font).Width + Px(14);
        ownText.Click += (_, _) => OwnTextClicked?.Invoke();
        ownText.MouseEnter += (_, _) => tip.SetToolTip(ownText, OwnText.Load() is { Length: > 0 } saved
            ? L.T("Eigenen Text in das Sendefeld einsetzen. Gesendet wird erst mit „Senden“.") + "\n" + (saved.Length > 80 ? saved[..80] + " …" : saved)
            : L.T("Noch kein eigener Text gespeichert: Ein Klick öffnet die Eingabe."));
        editText.Click += (_, _) => EditTextClicked?.Invoke();
        tip.SetToolTip(editText, L.T("Eigenen Text ändern"));
        steps.Controls.AddRange([ownText, editText]);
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
            if (!QsoFlow.IsFtx(flow.Mode)) return;
            using var ground = new SolidBrush(Areas.Ground);
            e.Graphics.FillRectangle(ground, 0, question.Height - Under, question.Width, Under);
            PaintGap(e.Graphics, question);
        };
        question.Controls.AddRange([questionText, resume, cancel]);
        resume.Click += (_, _) => ResumeClicked?.Invoke();
        cancel.Click += (_, _) => CancelClicked?.Invoke();
        var questionTip = new ModernTip();
        resume.MouseEnter += (_, _) => questionTip.SetToolTip(resume, runner.AsksToWait ? L.F("Sendet jetzt nichts. Beendet die Station ihren Kontakt oder ruft sie CQ, wird sie von selbst angerufen, höchstens {0}-mal. Gewartet wird höchstens {1} Minuten. Esc beendet das Warten.", QsoRunner.MaxAttempts, QsoRunner.MaxWaitMinutes) : "");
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
        g.TranslateTransform(-strip.Left, -strip.Top);
        if (card.Parent == this) Areas.Paint(g, card.Bounds);
        Areas.Paint(g, BubblesShown ? bubbles.Bounds : list.Bounds);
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
        var around = Areas.Around;
        Padding = new Padding(around.Left + (cardHost is null ? Px(4) : 0), cardHost is null ? around.Top : Px(6), around.Right, around.Bottom);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var area = DisplayRectangle;
        if (!QsoFlow.IsFtx(flow.Mode))
        {
            Areas.Paint(g, area);
            return;
        }
        if (card.Parent == this) Areas.Paint(g, card.Bounds);
        Areas.Paint(g, BubblesShown ? bubbles.Bounds : list.Bounds);
    }

    /// <summary>Für den Selbsttest.</summary>
    internal QsoCard Card => card;
    internal bool BubblesShown { get; private set; }
    internal (ModernButton Insert, ModernButton Edit) OwnTextButtons => (ownText, editText);

    /// <summary>Teile je nach Betriebsart, Ansicht und Platz anordnen.</summary>
    private void Arrange()
    {
        bool ftx = QsoFlow.IsFtx(flow.Mode);
        SetPadding();
        int width = ClientSize.Width - Padding.Horizontal;
        // mit Rahmen bleibt darunter ein Streifen frei
        question.Height = QuestionHeight(width);
        PlaceQuestion(width);
        int height = ClientSize.Height - (Asks ? question.Height : 0);
        bool apart = ftx && cardHost is not null && view == FtxView.Contact;
        BubblesShown = apart || ftx && view == FtxView.Contact && width >= LadderMinWidth + CardGap + BubblesMinWidth && height >= QsoCard.LadderMinHeight;
        SuspendLayout();
        station.Visible = steps.Visible = !ftx;
        station.Padding = new Padding(Px(5), 0, 0, 0);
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
        else if (BubblesShown) { card.Width = Math.Max(LadderMinWidth, Math.Min(Px(470), (width - CardGap) / 2)); gap.Width = CardGap + 2 * Areas.Edge; }
        else { card.Height = QsoCard.ChainHeight; gap.Height = 2 * Areas.Edge + Px(4); }
        bool shown = bubbles.Visible;
        bubbles.Visible = BubblesShown;
        list.Visible = !BubblesShown;
        list.ItemHeight = ftx ? FtxLook.ListRow : Px(22);
        ResumeLayout(true);
        if (BubblesShown && !shown) ShowLatest();
        Invalidate();
    }

    private static int Under => Areas.Edge + Px(3);

    // Rückfrage: Text neben den Knöpfen, wenn beides in eine Zeile passt, sonst darüber
    private int QuestionButtons => cancel.Width + Px(8) + (runner.Pause is not null ? resume.Width + Px(6) : 0);
    private bool QuestionStacked(int width) => TextRenderer.MeasureText(questionText.Text, questionText.Font).Width + Px(20) + QuestionButtons > width;
    private int QuestionHeight(int width) => (QuestionStacked(width) ? Px(66) : Px(38)) + (QsoFlow.IsFtx(flow.Mode) ? Under : 0);

    private void PlaceQuestion(int width)
    {
        bool stacked = QuestionStacked(width);
        int top = stacked ? Px(30) : Px(4);
        cancel.SetBounds(width - Px(4) - cancel.Width, top, cancel.Width, Px(30));
        resume.SetBounds(cancel.Left - Px(6) - resume.Width, top, resume.Width, Px(30));
        questionText.SetBounds(Px(8), stacked ? Px(4) : 0, (stacked ? width : width - QuestionButtons) - Px(12), stacked ? Px(24) : Px(38));
    }

    /// <summary>Gegenstation und gewählten Schritt anzeigen.</summary>
    internal void ShowFlow()
    {
        var available = flow.Steps;
        foreach (var (step, button) in buttons)
        {
            button.Visible = available.Contains(step);
            button.Enabled = step == QsoStep.Cq || flow.Partner.Length > 0;
            button.Checked = button.Enabled && step == flow.Step && !OwnTextChosen;
            button.Invalidate();
        }
        ownText.Checked = OwnTextChosen;
        ownText.Invalidate();
        station.Text = Describe();
        bool asked = question.Visible;
        question.Visible = Asks;
        questionText.Text = runner.Pause switch
        {
            not null when runner.AnsweredLate => L.F("{0} hat doch noch geantwortet. Weitermachen?", flow.Partner),
            QsoPause.NoAnswer => L.F("{0} antwortet nicht. Weiter versuchen?", flow.Partner),
            QsoPause.Busy => L.F("{0} arbeitet gerade mit {1}. Danach wieder anrufen?", flow.Partner, runner.BusyWith),
            QsoPause.NotFree => L.F("{0} wurde in {1} Minuten nicht frei. Weiter warten?", flow.Partner, QsoRunner.MaxWaitMinutes),
            QsoPause.Lost => L.F("{0} ist nicht mehr zu lesen. Weiter warten?", flow.Partner),
            QsoPause.NoReception when flow.Dxpedition => L.F("{0} ist nicht mehr zu lesen. Weiter versuchen?", flow.Partner),
            QsoPause.NoReception => L.T("Angehalten: kein Empfang. Weiter versuchen?"),
            _ => runner.Waiting ? WaitingText : ""
        };
        resume.Text = runner.AsksToWait ? L.T("Warten, bis Station wieder frei ist") : L.T("Weiter versuchen");
        resume.Visible = runner.Pause is not null;
        var back = runner.Waiting ? Theme.Mix(Theme.Current.Bg, Theme.Current.Accent, 0.3f) : Theme.Mix(Theme.Current.Bg, Theme.Current.Warn, 0.45f);
        if (question.BackColor != back) question.BackColor = back;
        if (asked != Asks || question.Visible && question.Height != QuestionHeight(ClientSize.Width - Padding.Horizontal) || card.Visible != QsoFlow.IsFtx(flow.Mode)) Arrange();
        PlaceQuestion(ClientSize.Width - Padding.Horizontal);
        card.Invalidate();
        FlowShown?.Invoke();
    }

    /// <summary>Rückfrage oder Wartezustand ist zu sehen.</summary>
    private bool Asks => runner.Pause is not null || runner.Waiting;

    private string WaitingText => L.F("Wartet, bis {0} frei ist (noch {1} min).", flow.Partner, runner.WaitMinutes(TimeSync.UtcNow));

    /// <summary>Restzeit beim Warten erneuern.</summary>
    internal void ShowWait() { if (runner.Waiting) questionText.Text = WaitingText; }

    /// <summary>Für den Selbsttest: Text der sichtbaren Rückfrage oder des Wartezustands, sonst leer; Aufschrift des linken Knopfs.</summary>
    internal string Question => Asks ? questionText.Text : "";
    internal string ResumeText => runner.Pause is null ? "" : resume.Text;
    /// <summary>Für den Selbsttest: Schrift und Knöpfe überdecken sich nicht und sind ganz zu sehen.</summary>
    internal bool QuestionFits
    {
        get
        {
            var room = questionText.ClientSize;
            var need = TextRenderer.MeasureText(questionText.Text, questionText.Font, new Size(room.Width, Px(1000)), TextFormatFlags.WordBreak);
            return need.Width <= room.Width && need.Height <= room.Height && cancel.Right <= question.Width && (runner.Pause is null || resume.Left >= 0 && resume.Right <= cancel.Left && resume.Width >= TextRenderer.MeasureText(resume.Text, resume.Font).Width)
                && (questionText.Bottom <= cancel.Top || questionText.Right <= (runner.Pause is not null ? resume.Left : cancel.Left));
        }
    }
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
        if (runner.Active && runner.Attempts > 0) parts.Add(L.F("Versuch {0} von {1}", runner.Attempts, runner.LimitFor(flow.Step)));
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
            FtxLook.Text(e.Graphics, FtxLook.Clock(s), FtxLook.List, new Rectangle(row.X + Px(14), row.Y, Px(54), row.Height), t.Muted);
            FtxLook.Text(e.Graphics, own ? "TX" : FtxLook.Snr(s), FtxLook.List, new Rectangle(row.X + Px(66), row.Y, Px(32), row.Height), own ? FtxLook.Own : t.Text, TextFormatFlags.Right);
            FtxLook.Message(e.Graphics, s, FtxLook.List, FtxLook.ListBold, Rectangle.FromLTRB(row.X + Px(112), row.Y, DrawPower(e.Graphics, s, row), row.Bottom));
            return;
        }
        FillRow(e, s, list.BackColor);
        string[] cells = [s.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), own ? "TX" : s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture), s.Message.Replace('\n', ' ')];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < Columns.Length ? e.Bounds.X + Columns[i + 1] - Px(4) : DrawPower(e.Graphics, s, e.Bounds);
            var r = Rectangle.FromLTRB(e.Bounds.X + Columns[i], e.Bounds.Y, Math.Max(e.Bounds.X + Columns[i] + Px(10), right), e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 2 ? bold : list.Font, r, i == 2 ? MessageColor(s.Message) : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Leistung einer eigenen Sendung rechtsbündig in der Zeile. Liefert, wo der Text davor enden muss.</summary>
    private static int DrawPower(Graphics g, FtxSpot s, Rectangle row)
    {
        if (s.Power is not { Text.Length: > 0 } power) return row.Right - Px(4);
        int width = FtxLook.Width(g, power.Text, FtxLook.Small);
        FtxLook.Text(g, power.Text, FtxLook.Small, new Rectangle(row.Right - Px(8) - width, row.Y, width + 1, row.Height), Theme.Current.Muted);
        return row.Right - Px(16) - width;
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
        int room = e.Bounds.Width - Px(16);
        int width = Math.Min(room, Math.Max(Math.Min(Px(210), room), Px(26) + Math.Max(FtxLook.Width(g, head, FtxLook.Small) + Px(14) + FtxLook.Width(g, strength, FtxLook.Small), FtxLook.Width(g, body, FtxLook.LargeBold))));
        var r = new Rectangle(own ? e.Bounds.Right - Px(8) - width : e.Bounds.X + Px(8), e.Bounds.Y + Px(3), width, e.Bounds.Height - Px(6));
        var fill = own ? FtxLook.Tint(FtxLook.Own, 0.2f) : mine ? FtxLook.Tint(t.Danger, 0.35f) : t.Surface2;
        FtxLook.Box(g, r, fill, (e.State & DrawItemState.Selected) != 0 && bubbles.Focused ? t.Accent : fill, 8);
        var quiet = mine ? Theme.Mix(t.Muted, t.Text, 0.5f) : t.Muted;
        FtxLook.Text(g, head, FtxLook.Small, new Rectangle(r.X + Px(12), r.Y + Px(3), r.Width - Px(16), Px(16)), quiet);
        FtxLook.Text(g, strength, FtxLook.Small, new Rectangle(r.X + Px(12), r.Y + Px(3), r.Width - Px(24), Px(16)), quiet, TextFormatFlags.Right);
        FtxLook.Text(g, body, FtxLook.LargeBold, new Rectangle(r.X + Px(12), r.Y + Px(18), r.Width - Px(16), Px(21)), FtxLook.IsCq(s) && !own ? t.Success : t.Text);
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
        BackColor = Areas.Ground;
        steps.BackColor = Areas.Field;
        station.BackColor = Areas.Field;
        station.ForeColor = t.Text;
        questionText.ForeColor = t.Text;
        list.BackColor = Areas.Field;
        list.ForeColor = t.Text;
        Theme.ApplyScrollbars(list, t.IsDark);
        list.Invalidate();
        gap.BackColor = Areas.Ground;
        bubbles.BackColor = Areas.Field;
        bubbles.ForeColor = t.Text;
        Theme.ApplyScrollbars(bubbles, t.IsDark);
        bubbles.Invalidate();
        ShowFlow();
        Arrange();
    }
}
