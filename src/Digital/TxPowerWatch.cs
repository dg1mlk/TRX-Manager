// Kommt beim Senden Leistung heraus? Wertet die Messwerte (PO) eines Durchgangs aus.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal sealed class TxPowerWatch
{
    /// <summary>Erst nach dieser Zeit ab Tonbeginn urteilen (Anlauf, Puffer im Gerät).</summary>
    private const double SettleSeconds = 1, JudgeSeconds = 3;
    private const int MinReadings = 4;
    private int readings;
    private bool judged;

    /// <summary>Letzter und höchster Rohwert (Skala MeterCal), -1 = noch keiner.</summary>
    internal int Last { get; private set; } = -1;
    internal int Max { get; private set; } = -1;

    /// <summary>Der Ton läuft, das Gerät meldet Messwerte, aber durchgehend 0 W.</summary>
    internal bool NoPower => judged && Max == 0;

    internal void Reset() { readings = 0; judged = false; Last = Max = -1; }

    internal void Feed(DateTimeOffset now, TxTiming? tx, int poRaw)
    {
        if (poRaw < 0 || tx is not { Start: { } start, End: { } end, Stopping: false } || now > end) return;
        Last = poRaw;
        Max = Math.Max(Max, poRaw);
        double tone = (now - start).TotalSeconds;
        if (tone < SettleSeconds) return;
        readings++;
        judged |= readings >= MinReadings && tone >= JudgeSeconds;
    }
}
