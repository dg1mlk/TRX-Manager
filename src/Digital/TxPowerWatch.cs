// Kommt beim Senden Leistung heraus? Greift die ALC zu stark ein? Wertet die Messwerte (PO, ALC) eines Durchgangs aus.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal sealed class TxPowerWatch
{
    /// <summary>Erst nach dieser Zeit ab Tonbeginn urteilen (Anlauf, Puffer im Gerät).</summary>
    private const double SettleSeconds = 1, JudgeSeconds = 3;
    private const int MinReadings = 4;
    /// <summary>ALC gilt ab diesem Anteil des ALC-Bereichs als hoch; einzelne Spitzen zählen nicht (Zähler auf und ab).</summary>
    private const int HighAlcPercent = 50, HighAlcPercentLinear = 10, HighAlcReadings = 4, MaxAlcCount = 8;
    private int readings, alcCount;
    private bool judged, linear;

    /// <summary>Letzter und höchster Rohwert (Skala MeterCal), -1 = noch keiner.</summary>
    internal int Last { get; private set; } = -1;
    internal int Max { get; private set; } = -1;

    /// <summary>Der Ton läuft, das Gerät meldet Messwerte, aber durchgehend 0 W.</summary>
    internal bool NoPower => judged && Max == 0;

    /// <summary>Die ALC steht gerade anhaltend hoch bzw. stand es in diesem Durchgang.</summary>
    internal bool HighAlc { get; private set; }
    internal bool HadHighAlc { get; private set; }

    /// <summary>linear: Signal mit schwankender Hüllkurve (PSK31), dort soll die ALC gar nicht eingreifen.</summary>
    internal void Reset(bool linear = false) { this.linear = linear; readings = alcCount = 0; judged = HighAlc = HadHighAlc = false; Last = Max = -1; }

    /// <summary>Pegel oder Sendeleistung mitten im Durchgang geändert: neu urteilen.</summary>
    internal void Changed() { readings = alcCount = 0; judged = HighAlc = HadHighAlc = false; Max = Last; }

    internal void Feed(DateTimeOffset now, TxTiming? tx, int poRaw, int alcRaw = -1)
    {
        if (poRaw < 0 || tx is not { Start: { } start, End: { } end, Stopping: false } || now > end) return;
        Last = poRaw;
        Max = Math.Max(Max, poRaw);
        double tone = (now - start).TotalSeconds;
        if (tone < SettleSeconds) return;
        if (alcRaw >= 0)
        {
            alcCount = Math.Clamp(alcCount + (MeterCal.AlcPercent(alcRaw) >= (linear ? HighAlcPercentLinear : HighAlcPercent) ? 1 : -1), 0, MaxAlcCount);
            HighAlc = alcCount >= HighAlcReadings || HighAlc && alcCount > 0;
            HadHighAlc |= HighAlc;
        }
        readings++;
        judged |= readings >= MinReadings && tone >= JudgeSeconds;
    }
}
