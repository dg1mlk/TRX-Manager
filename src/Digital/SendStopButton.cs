// Eine Schaltfläche für „Senden“ und „Stopp (Esc)“ (Wunsch DG1MLK 2026-12-29).
#nullable enable
using System;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>
/// Zeigt in Ruhe „Senden“, solange etwas anzuhalten ist „Stopp (Esc)“; Größe und Platz bleiben gleich.
/// Ein Klick, der noch „Stopp“ galt, löst nie eine neue Sendung aus. Der zweite Klick eines Doppelklicks auf „Senden“ hält nicht gleich wieder an.
/// </summary>
internal sealed class SendStopButton : ModernButton
{
    /// <summary>So lange nach dem Wechsel auf „Senden“ gilt ein Klick noch dem „Stopp“ von eben.</summary>
    internal const int SettleMs = 1000;
    /// <summary>Abstand zu einem übergangenen Klick, damit gehaltene Tasten und Klickserien nichts auslösen.</summary>
    private const int RepeatMs = 400;

    /// <summary>Uhr in ms; der Selbsttest setzt eine eigene ein.</summary>
    internal Func<long> Clock = () => Environment.TickCount64;
    internal event Action? SendClicked;
    internal event Action? StopClicked;

    private bool stops, pressedAsStop;
    private long sendFrom = long.MinValue, stopFrom = long.MinValue;

    public SendStopButton() : base(L.T("Stopp (Esc)"), ButtonKind.Warn)
    {
        int width = Width; // Platz für die längere der beiden Aufschriften
        Text = L.T("Senden");
        fullWidth = Math.Max(width, Width);
        Width = fullWidth;
    }

    private readonly int fullWidth;

    /// <summary>
    /// Nicht über MinimumSize: Die Anordnung rechnet mit der verlangten Breite, also nach einer Sendung mit der von „Senden“,
    /// und der Knopf daneben läge halb darunter.
    /// </summary>
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) =>
        base.SetBoundsCore(x, y, Math.Max(width, fullWidth), height, specified);

    internal bool Stops => stops;

    /// <summary>stop: es gibt etwas anzuhalten. canSend: Senden ist in der gewählten Betriebsart möglich. Anhalten geht immer.</summary>
    internal void Set(bool stop, bool canSend)
    {
        if (stop != stops)
        {
            stops = stop;
            if (!stop) sendFrom = Clock() + SettleMs;
            Kind = stop ? ButtonKind.Normal : ButtonKind.Warn;
            Text = L.T(stop ? "Stopp (Esc)" : "Senden");
            Invalidate();
        }
        Enabled = stop || canSend;
    }

    /// <summary>Darf jetzt eine neue Sendung beginnen? Sonst gehört der Druck noch zur vorigen.</summary>
    internal bool MaySend()
    {
        if (stops) return false;
        long now = Clock();
        if (now >= sendFrom) return true;
        sendFrom = Math.Max(sendFrom, now + RepeatMs);
        return false;
    }

    protected override void OnMouseDown(MouseEventArgs e) { pressedAsStop = stops; base.OnMouseDown(e); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Press(e is MouseEventArgs && pressedAsStop);
    }

    /// <summary>downOnStop: Die Maustaste ging noch auf „Stopp“ hinunter.</summary>
    internal void Press(bool downOnStop)
    {
        if (stops)
        {
            if (Clock() >= stopFrom) StopClicked?.Invoke();
            return;
        }
        if (!MaySend() || downOnStop) return;
        stopFrom = Clock() + SystemInformation.DoubleClickTime; // nur für diesen Start; Esc hält auch in dieser Zeit an
        SendClicked?.Invoke();
        if (!stops) stopFrom = long.MinValue; // nicht angenommen
    }
}
