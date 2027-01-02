// Kontaktkarte bei FT8/FT4: Gegenstation, die Schritte des Kontakts mit Sendetext und der laufende Versuch.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>
/// Zeigt den Ablauf als Leiter (jeder Schritt mit Sendetext) oder kompakt als Kette mit einer Zeile für den aktuellen Text.
/// Klick auf einen Schritt oder Pfeiltasten und Enter setzen die Meldung ein. Sendet nichts.
/// </summary>
internal sealed class QsoCard : Control
{
    /// <summary>Höhe der kompakten Form und kleinste Höhe der Leiter.</summary>
    internal static readonly int ChainHeight = Px(122), LadderMinHeight = Px(56) + 6 * Px(20) + Px(6);

    private readonly QsoFlow flow;
    private readonly QsoRunner runner;
    private QsoStep[] steps => flow.Dxpedition ? flow.Steps : QsoFlow.StepsFor("FT8");
    private readonly ToolTip tip = new ModernTip();
    private bool ladder = true;
    private int hover = -1, cursor;

    internal event Action<QsoStep>? StepChosen;

    internal QsoCard(QsoFlow flow, QsoRunner runner)
    {
        this.flow = flow;
        this.runner = runner;
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleName = L.T("Eigener Funkverkehr");
        tip.SetToolTip(this, L.T("Diese Meldung in das Sendefeld einsetzen. Gesendet wird erst mit „Senden“, danach läuft der Kontakt bis 73 von selbst weiter."));
    }

    internal bool Ladder { get => ladder; set { ladder = value; Invalidate(); } }

    private bool Usable(QsoStep step) => step == QsoStep.Cq || flow.Partner.Length > 0 && !Theirs(step);
    /// <summary>Das RR73 kommt von der DXpedition, hier gibt es nichts einzusetzen.</summary>
    private bool Theirs(QsoStep step) => flow.Dxpedition && step == QsoStep.Rr73 && (flow.Step != step || flow.Done);
    private bool Current(QsoStep step) => step == flow.Step && !flow.Done;
    /// <summary>Schon gesendete Versuche der aktuellen Meldung; 0 = nur vorbereitet.</summary>
    internal int Attempts => (runner.Active || runner.Waiting || runner.Pause is not null) && runner.Step == flow.Step ? runner.Attempts : 0;
    private string TextOf(QsoStep step) => Theirs(step) && flow.Partner.Length > 0 ? L.T("kommt von der DXpedition") : TxGuard.Callsign.Length > 0 && Usable(step) ? flow.Text(step, TxGuard.Callsign, ShortwaveInfo.MyLocator) : "";

    private int RowHeight => Math.Clamp((Height - Px(58)) / steps.Length, Px(20), Px(32));

    private Rectangle StepBounds(int i)
    {
        if (ladder) return new(Px(8), Px(54) + i * RowHeight, Width - Px(16), RowHeight);
        int width = Math.Max(1, (Width - Px(12)) / steps.Length);
        return new(Px(6) + i * width, Px(36), width, Px(46));
    }

    private int At(Point p)
    {
        for (int i = 0; i < steps.Length; i++) if (Usable(steps[i]) && StepBounds(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int at = At(e.Location);
        if (at == hover) return;
        hover = at;
        Cursor = at >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && At(e.Location) is >= 0 and var i) { cursor = i; StepChosen?.Invoke(steps[i]); }
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int move = e.KeyCode is Keys.Down or Keys.Right ? 1 : e.KeyCode is Keys.Up or Keys.Left ? -1 : 0;
        if (move != 0) { cursor = (cursor + move + steps.Length) % steps.Length; Invalidate(); }
        else if (e.KeyCode is Keys.Enter or Keys.Space && cursor < steps.Length && Usable(steps[cursor])) StepChosen?.Invoke(steps[cursor]);
        else return;
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); cursor = Math.Max(0, Array.IndexOf(steps, flow.Step)); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    internal QsoStep[] TestSteps => steps;

    /// <summary>Für den Selbsttest: Klick in die Mitte eines Schritts.</summary>
    internal void TestClick(QsoStep step)
    {
        var r = StepBounds(Array.IndexOf(steps, step));
        OnMouseClick(new MouseEventArgs(MouseButtons.Left, 1, r.X + r.Width / 2, r.Y + r.Height / 2, 0));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(Areas.Field);
        DrawHead(g);
        if (ladder) DrawLadder(g); else DrawChain(g);
        if (Focused && ShowFocusCues && cursor < steps.Length)
        {
            var r = StepBounds(cursor);
            r.Inflate(-1, -1);
            using var pen = new Pen(t.Accent) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, r);
        }
    }

    private void DrawHead(Graphics g)
    {
        var t = Theme.Current;
        var quiet = t.Muted;
        int right = Width - Px(10);
        if (flow.Partner.Length == 0)
        {
            FtxLook.Text(g, L.T("Eigener Funkverkehr"), FtxLook.Title, new Rectangle(Px(14), Px(6), Width - Px(22), Px(26)), t.Text);
            if (ladder) FtxLook.Text(g, L.T("Links einen Ruf anklicken, um zu antworten."), FtxLook.Small, new Rectangle(Px(14), Px(32), Width - Px(22), Px(18)), quiet);
            return;
        }
        var font = ladder ? FtxLook.Partner : FtxLook.Title;
        int width = Math.Min(FtxLook.Width(g, flow.Partner, font), Width / 2);
        FtxLook.Text(g, flow.Partner, font, new Rectangle(Px(14), ladder ? Px(8) : Px(5), width + Px(2), ladder ? Px(38) : Px(28)), t.Text);
        int x = Px(14) + width + Px(16);
        var place = new List<string>();
        if (flow.Locator.Length > 0)
        {
            place.Add(flow.Locator);
            if (DigitalPage.Distance(flow.Locator, out var km, out var bearing)) { place.Add(km); place.Add(bearing); }
        }
        var reports = Reports(g, right - x - (ladder ? 0 : PlaceRoom));
        if (ladder)
        {
            // erste Zeile Ort und Ende, zweite Rapporte; was fehlt, lässt keine Lücke
            bool first = place.Count > 0 || flow.Done;
            DrawReports(g, reports, x, first ? Px(28) : Px(18), Px(22));
            int y = reports.Count > 0 ? Px(10) : Px(20);
            if (flow.Done)
            {
                string ended = L.T("Kontakt beendet");
                int w = Math.Min(FtxLook.Width(g, ended, FtxLook.Small), Math.Max(0, right - x));
                FtxLook.Text(g, ended, FtxLook.Small, new Rectangle(right - w, y, w + 1, Px(18)), t.Success);
                right -= w + Px(12);
            }
            DrawPlace(g, place, new Rectangle(x, y, Math.Max(0, right - x), Px(18)));
            return;
        }
        int left = right - WidthOf(reports);
        DrawReports(g, reports, left, Px(5), Px(28));
        DrawPlace(g, place, new Rectangle(x, Px(9), Math.Max(0, left - (reports.Count > 0 ? ReportGap : 0) - x), Px(20)));
    }

    /// <summary>Platz, der in der kompakten Karte neben den Rapporten für den Locator bleibt.</summary>
    private static readonly int PlaceRoom = Px(40);
    private static readonly int ReportGap = Px(14), ValueWidth = Px(28);
    private readonly record struct ReportPart(string Name, int NameWidth, string Value, bool Given);

    /// <summary>Ort der Gegenstation; was nicht passt, entfällt von hinten, statt abgeschnitten zu werden.</summary>
    private static void DrawPlace(Graphics g, List<string> place, Rectangle r)
    {
        while (place.Count > 1 && FtxLook.Width(g, string.Join("  ·  ", place), FtxLook.Small) > r.Width) place.RemoveAt(place.Count - 1);
        FtxLook.Text(g, string.Join("  ·  ", place), FtxLook.Small, r, Theme.Current.Muted);
    }

    /// <summary>
    /// „gegeben -09“ und „erhalten -12“, sobald einer bekannt ist, immer in dieser Reihenfolge; der andere ist bis dahin ein Strich.
    /// Reicht der Platz nicht, stehen dort kurze Zeichen statt der Wörter.
    /// </summary>
    private List<ReportPart> Reports(Graphics g, int room)
    {
        if (!flow.ReportSent && flow.Received.Length == 0) return [];
        string given = flow.ReportSent ? flow.SentReport : NoReport, received = flow.Received.Length > 0 ? flow.Received : NoReport;
        List<ReportPart> Parts(string a, string b) => [new(a, FtxLook.Width(g, a, FtxLook.Small), given, true), new(b, FtxLook.Width(g, b, FtxLook.Small), received, false)];
        var words = Parts(L.T("gegeben"), L.T("erhalten"));
        return WidthOf(words) <= room ? words : Parts("TX", "RX");
    }

    private const string NoReport = "–";

    private static int WidthOf(List<ReportPart> parts)
    {
        int width = 0;
        foreach (var p in parts) width += p.NameWidth + Px(6) + ValueWidth + (p.Given ? ReportGap : 0);
        return width;
    }

    private static void DrawReports(Graphics g, List<ReportPart> parts, int x, int y, int height)
    {
        var t = Theme.Current;
        foreach (var p in parts)
        {
            FtxLook.Text(g, p.Name, FtxLook.Small, new Rectangle(x, y + 1, p.NameWidth + 1, height), t.Muted);
            x += p.NameWidth + Px(6);
            FtxLook.Text(g, p.Value, FtxLook.Bold, new Rectangle(x, y, ValueWidth + Px(2), height), p.Value == NoReport ? t.Muted : p.Given ? FtxLook.Own : t.Text);
            x += ValueWidth + ReportGap;
        }
    }

    /// <summary>Für den Selbsttest: Beschriftung und Werte, wie sie in der Karte stehen.</summary>
    internal string TestReports
    {
        get { using var g = CreateGraphics(); return string.Join(" ", Reports(g, Px(1000)).ConvertAll(p => p.Name + " " + p.Value)); }
    }

    /// <summary>Farbe des aktuellen Schritts: läuft = eigene Sendung, nur vorbereitet = Akzent.</summary>
    private Color Active => Attempts > 0 || runner.Active ? FtxLook.Own : Theme.Current.Accent;

    private void Dot(Graphics g, QsoStep step, int cx, int cy, int radius)
    {
        var t = Theme.Current;
        bool sent = flow.SentSteps.Contains(step), current = Current(step);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(cx - radius, cy - radius, 2 * radius, 2 * radius);
        using (var brush = new SolidBrush(current ? Active : sent ? t.Success : Areas.Field)) g.FillEllipse(brush, r);
        if (!current && !sent) { r.Inflate(-1, -1); using var pen = new Pen(Usable(step) ? t.Muted : t.Border, Px(2)); g.DrawEllipse(pen, r); }
        else if (!current)
        {
            using var pen = new Pen(Areas.Field, Px(2));
            g.DrawLines(pen, [new PointF(cx - radius * 0.45f, cy), new PointF(cx - radius * 0.1f, cy + radius * 0.4f), new PointF(cx + radius * 0.5f, cy - radius * 0.35f)]);
        }
    }

    /// <summary>„●●○ 2 von 3“ bzw. „bereit“, rechtsbündig. Liefert die linke Kante.</summary>
    private int DrawAttempts(Graphics g, Rectangle r, bool wide)
    {
        var t = Theme.Current;
        int count = Attempts, limit = runner.LimitFor(flow.Step);
        string text = count == 0 ? (runner.Waiting ? L.T("wartet") : flow.Partner.Length > 0 ? L.T("bereit") : "") : wide ? L.F("Versuch {0} von {1}", count, limit) : L.F("{0} von {1}", count, limit);
        int width = FtxLook.Width(g, text, FtxLook.Normal), x = r.Right - Px(10) - width;
        FtxLook.Text(g, text, FtxLook.Normal, new Rectangle(x, r.Y, width + Px(2), r.Height), t.Text);
        if (count == 0) return x;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        x -= Px(4) + limit * Px(14);
        for (int i = 0; i < limit; i++)
        {
            var dot = new Rectangle(x + i * 14, r.Y + r.Height / 2 - Px(4), Px(9), Px(9));
            if (i < count) { using var brush = new SolidBrush(FtxLook.Own); g.FillEllipse(brush, dot); }
            else { using var pen = new Pen(t.Muted, Px(1.5f)); g.DrawEllipse(pen, dot); }
        }
        return x;
    }

    private void DrawLadder(Graphics g)
    {
        var t = Theme.Current;
        int nameWidth = 0;
        foreach (var step in steps) nameWidth = Math.Max(nameWidth, FtxLook.Width(g, QsoPanel.StepName(step), FtxLook.Bold));
        var first = StepBounds(0);
        using (var pen = new Pen(t.Border, Px(2))) g.DrawLine(pen, Px(28), first.Y + first.Height / 2, Px(28), StepBounds(steps.Length - 1).Y + first.Height / 2);
        for (int i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            var r = StepBounds(i);
            bool current = Current(step), sent = flow.SentSteps.Contains(step);
            if (current) Areas.Fill(g, r, Px(6), FtxLook.Tint(Active, 0.22f));
            else if (i == hover) Areas.Fill(g, r, Px(6), t.Surface2);
            Dot(g, step, Px(28), r.Y + r.Height / 2, r.Height >= Px(24) ? Px(8) : Px(6));
            var color = current || sent || i == hover ? t.Text : t.Muted;
            FtxLook.Text(g, QsoPanel.StepName(step), current ? FtxLook.Bold : FtxLook.Normal, new Rectangle(Px(50), r.Y, nameWidth + Px(4), r.Height), color);
            int x = Px(50) + nameWidth + Px(18), right = current ? DrawAttempts(g, r, false) - Px(8) : r.Right - Px(6);
            FtxLook.Text(g, TextOf(step), current ? FtxLook.Bold : FtxLook.Normal, new Rectangle(x, r.Y, Math.Max(0, right - x), r.Height), current ? t.Text : t.Muted);
        }
    }

    private void DrawChain(Graphics g)
    {
        var t = Theme.Current;
        int y = Px(50);
        Point Center(int i) { var r = StepBounds(i); return new(r.X + r.Width / 2, y); }
        int at = Array.IndexOf(steps, flow.Step);
        using (var pen = new Pen(t.Border, Px(2))) g.DrawLine(pen, Center(0), Center(steps.Length - 1));
        if (flow.Partner.Length > 0 && flow.Step != QsoStep.Cq && flow.SentSteps.Count > 0) using (var pen = new Pen(t.Success, Px(2))) g.DrawLine(pen, Center(0), Center(at));
        for (int i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            var c = Center(i);
            bool current = Current(step);
            Dot(g, step, c.X, y, Px(8));
            string name = QsoPanel.StepName(step);
            var font = !current ? FtxLook.Small : FtxLook.Width(g, name, FtxLook.Bold) <= StepBounds(i).Width ? FtxLook.Bold : FtxLook.SmallBold;
            FtxLook.Text(g, name, font, new Rectangle(c.X - StepBounds(i).Width / 2, y + Px(12), StepBounds(i).Width, Px(20)),
                current || i == hover || flow.SentSteps.Contains(step) ? t.Text : t.Muted, TextFormatFlags.HorizontalCenter);
        }
        var strip = new Rectangle(Px(8), Px(86), Width - Px(16), Px(28));
        if (strip.Bottom > Height) return;
        bool idle = flow.Partner.Length == 0 || flow.Done;
        Areas.Fill(g, strip, Px(6), idle ? Areas.Tile : FtxLook.Tint(Active, 0.22f));
        if (idle)
        {
            FtxLook.Text(g, flow.Done ? L.T("Kontakt beendet") : L.T("Links einen Ruf anklicken, um zu antworten."), FtxLook.Normal, new Rectangle(strip.X + Px(10), strip.Y, strip.Width - Px(20), strip.Height), t.Muted);
            return;
        }
        int end = DrawAttempts(g, strip, Width >= Px(420));
        FtxLook.Text(g, TextOf(flow.Step), FtxLook.Bold, new Rectangle(strip.X + Px(10), strip.Y, Math.Max(0, end - strip.X - Px(18)), strip.Height), t.Text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }
}
