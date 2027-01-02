// Live-Anzeige unter den Sendeelementen: laufender Zyklus, Warten auf den Sendebeginn, Restzeit der Sendung.
#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>
/// Zeiten des laufenden Durchgangs in der Programmzeit (TimeSync.UtcNow, dieselbe Uhr wie beim Senden).
/// Start: Beginn des Tons im Takt (null = sofort). End: Ende des Tons; erst bekannt, wenn das Gerät sendet.
/// </summary>
internal sealed record TxTiming(DateTimeOffset Requested, DateTimeOffset? Start, DateTimeOffset? End = null, bool Stopping = false)
{
    internal bool Keyed => End is not null;
}

internal enum CyclePhase { Idle, Receive, Wait, Transmit }

/// <summary>Was die Leiste zeigt. Fraction: Anteil der gefüllten Leiste (0 … 1).</summary>
internal sealed record CycleView(CyclePhase Phase, string Text, double Fraction)
{
    internal static CycleView At(string mode, DateTimeOffset now, TxTiming? tx, bool unconfirmed = false, double? slotSeconds = null)
    {
        double period = slotSeconds ?? TxSignal.PeriodOf(mode);
        if (tx is { End: { } end })
        {
            // Rest abgelaufen oder Stopp: Bis das Gerät den Empfang bestätigt, gilt es weiter als sendend
            double left = (end - now).TotalSeconds;
            if (tx.Stopping || left <= 0) return new(CyclePhase.Transmit, L.T("TX · wird beendet …"), 1);
            var begin = tx.Start ?? tx.Requested;
            return new(CyclePhase.Transmit, L.F("TX · noch {0}", Clock(left, period)), Part(now - begin, end - begin));
        }
        if (unconfirmed) return new(CyclePhase.Transmit, L.T("TX? · Empfang nicht bestätigt, bitte am Gerät prüfen"), 1);
        if (tx is { Stopping: false })
        {
            if (tx.Start is not { } start || start <= now) return new(CyclePhase.Wait, L.T("Senden wird vorbereitet …"), 1);
            return new(CyclePhase.Wait, L.F("Senden beginnt in {0}", Clock((start - now).TotalSeconds, period)), Part(now - tx.Requested, start - tx.Requested));
        }
        if (period <= 0) return new(CyclePhase.Idle, "RX", 0);
        long slot = TxSignal.SlotIndex(now, period);
        double elapsed = (now.ToUnixTimeMilliseconds() - slot * period * 1000) / 1000;
        string rest = Clock(period - elapsed, period);
        string text = mode == "JS8" ? L.F("RX · nächster Durchgang in {0}", rest)
            : mode == "WSPR" ? L.F("RX · nächster Zyklus in {0}", rest)
            : slot % 2 == 0 ? L.F("RX · nächster Takt (ungerade) in {0}", rest) : L.F("RX · nächster Takt (gerade) in {0}", rest);
        return new(CyclePhase.Receive, text, elapsed / period);
    }

    private static double Part(TimeSpan done, TimeSpan total) => total > TimeSpan.Zero ? Math.Clamp(done / total, 0, 1) : 1;

    /// <summary>Restzeit m:ss, aufgerundet (2 ms Spielraum für abgeschnittene Millisekunden); beim kurzen FT4-Takt Zehntelsekunden.</summary>
    private static string Clock(double seconds, double period)
    {
        if (period is > 0 and < 10) return L.F("{0:0.0} s", Math.Ceiling((seconds - 0.002) * 10) / 10);
        int whole = (int)Math.Ceiling(seconds - 0.002);
        return $"{whole / 60}:{whole % 60:00}";
    }
}

internal sealed class CycleBar : Control
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private readonly Func<CycleView> read;
    private CycleView view = new(CyclePhase.Idle, "", 0);
    private int filled;
    private readonly ModernTip tip = new() { AutoPopDelay = 12000 };
    private ClockState clock;
    private string clockText = "";

    internal CycleBar(Func<CycleView> read)
    {
        this.read = read;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        AccessibleName = L.T("Zyklus und Restzeit");
        timer.Tick += (_, _) => ShowNow();
        MouseEnter += (_, _) => tip.SetToolTip(this, view.Phase == CyclePhase.Idle ? "" : ClockDetails());
        VisibleChanged += (_, _) => { timer.Enabled = Visible; if (Visible) ShowNow(); };
    }

    /// <summary>Sofort neu lesen; gezeichnet wird nur bei einer sichtbaren Änderung.</summary>
    internal void ShowNow()
    {
        var next = read();
        int width = (int)Math.Round(next.Fraction * ClientSize.Width);
        bool changed = next.Text != view.Text || next.Phase != view.Phase || width != filled;
        string say = ClockText(out var state);
        changed |= say != clockText || state != clock;
        (clock, clockText) = (state, say);
        view = next;
        filled = width;
        if (changed) Invalidate();
    }

    /// <summary>Stimmt die Zeit für den Takt? „OK“ nur nach einer Messung, die nicht zu lange her ist.</summary>
    internal static string ClockText(out ClockState state)
    {
        state = TimeSync.State;
        return state switch
        {
            ClockState.Good => L.T("Zeit OK"),
            ClockState.Corrected => L.T("Zeit OK · korrigiert"),
            ClockState.Wrong => TimeSync.RemainingError > 0 ? L.F("PC-Uhr {0:0.0} s nach", TimeSync.RemainingError) : L.F("PC-Uhr {0:0.0} s vor", -TimeSync.RemainingError!),
            _ => L.T("Zeit nicht geprüft")
        };
    }

    internal static string ClockDetails()
    {
        var state = TimeSync.State;
        if (state == ClockState.Unknown) return L.T("Kein Zeitserver hat geantwortet, oder die Messung ist zu alt. Ohne Internet lässt sich die PC-Uhr nicht prüfen. Das Programm versucht es alle paar Minuten wieder.");
        string text = L.F("Abweichung der PC-Uhr vom Zeitserver: {0:+0.00;-0.00;0.00} s, gemessen vor {1} min.", -TimeSync.LastOffset!, (int)Math.Max(0, (DateTime.UtcNow - TimeSync.LastCheckUtc).TotalMinutes));
        return state switch
        {
            ClockState.Corrected => text + "\n" + L.T("Das Programm gleicht das aus, der Takt stimmt. Die Windows-Uhr bleibt unverändert."),
            ClockState.Wrong => text + "\n" + L.T("Der Takt stimmt dadurch nicht. „Zeit korrigieren“ gleicht das im Programm aus."),
            _ => text
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var (color, share) = view.Phase switch
        {
            CyclePhase.Transmit => (t.Danger, 0.8f),
            CyclePhase.Wait => (t.Warn, 0.6f),
            _ => (t.Accent, 0.3f)
        };
        BarSurface.PaintBehind(e.Graphics, this);
        Areas.Fill(e.Graphics, ClientRectangle, Px(5), view.Phase is CyclePhase.Transmit or CyclePhase.Wait ? Theme.Mix(t.Surface2, color, 0.25f) : t.Surface2);
        e.Graphics.SetClip(new Rectangle(0, 0, (int)Math.Round(view.Fraction * ClientSize.Width), ClientSize.Height));
        Areas.Fill(e.Graphics, ClientRectangle, Px(5), Theme.Mix(t.Surface2, color, share));
        e.Graphics.ResetClip();
        using var font = new Font("Segoe UI Semibold", 9f);
        TextRenderer.DrawText(e.Graphics, view.Text, font, new Rectangle(Px(8), 0, Math.Max(0, ClientSize.Width - Px(16)), ClientSize.Height),
            view.Phase == CyclePhase.Idle ? t.Muted : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        if (view.Phase != CyclePhase.Idle) DrawClock(e.Graphics, TextRenderer.MeasureText(e.Graphics, view.Text, font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(8));
    }

    /// <summary>Rechts im Balken; weicht dem Text, wenn beides nicht nebeneinander passt.</summary>
    private void DrawClock(Graphics g, int textEnd)
    {
        var t = Theme.Current;
        using var font = new Font("Segoe UI", 9f);
        int width = TextRenderer.MeasureText(g, clockText, font, Size.Empty, TextFormatFlags.NoPadding).Width, x = ClientSize.Width - Px(10) - width;
        if (x - Px(14) < textEnd + Px(16)) return;
        TextRenderer.DrawText(g, clockText, font, new Rectangle(x, 0, width + Px(4), ClientSize.Height), clock == ClockState.Unknown ? t.Muted : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(clock switch { ClockState.Unknown => t.Muted, ClockState.Wrong => FtxLook.Own, _ => t.Success });
        g.FillEllipse(brush, x - Px(14), ClientSize.Height / 2 - Px(4), Px(8), Px(8));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}
