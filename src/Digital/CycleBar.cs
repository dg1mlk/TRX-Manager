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

    internal CycleBar(Func<CycleView> read)
    {
        this.read = read;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        AccessibleName = L.T("Zyklus und Restzeit");
        timer.Tick += (_, _) => ShowNow();
        VisibleChanged += (_, _) => { timer.Enabled = Visible; if (Visible) ShowNow(); };
    }

    /// <summary>Sofort neu lesen; gezeichnet wird nur bei einer sichtbaren Änderung.</summary>
    internal void ShowNow()
    {
        var next = read();
        int width = (int)Math.Round(next.Fraction * ClientSize.Width);
        bool changed = next.Text != view.Text || next.Phase != view.Phase || width != filled;
        view = next;
        filled = width;
        if (changed) Invalidate();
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
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
