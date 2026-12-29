// Pegel einmessen: Der Prüfton steigt stufenweise an, dabei werden ALC und Leistung gemessen. Sobald die ALC eingreift, ist Schluss.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal enum CalibrationOutcome { Aborted, NoReadings, NoPower, AlwaysHigh, Found }

/// <summary>
/// Ergebnis: Pegel in Prozent mit den dort gemessenen Rohwerten (Skala MeterCal). LinearLevel: etwas niedrigerer Pegel ohne jeden
/// ALC-Ausschlag für Signale mit schwankender Hüllkurve (PSK31).
/// </summary>
internal sealed record CalibrationResult(CalibrationOutcome Outcome, int Level = 0, int PoRaw = -1, int AlcRaw = -1, int LinearLevel = 0);

/// <summary>
/// Wertet die Messwerte eines Prüftons (<see cref="TxSignal.LevelSweep"/>) aus. Stellt nichts am Gerät ein und sendet nicht selbst.
/// </summary>
internal sealed class LevelCalibration
{
    /// <summary>Pegelstufen in Prozent, je etwa 2,6 dB. Aufsteigend: Übersteuert wird höchstens eine Stufe lang.</summary>
    internal static readonly int[] Steps = [3, 4, 5, 7, 10, 13, 18, 25, 33, 45, 60, 80];
    internal const double StepSeconds = 0.8;
    /// <summary>So lange nach dem Stufenwechsel zählen Messwerte noch nicht (Verzögerung über WLAN, Einschwingen der ALC).</summary>
    private const double SettleSeconds = 0.45;
    /// <summary>Bis zu diesem Ausschlag gilt: Die ALC greift (fast) nicht ein.</summary>
    private const int MaxAlcPercent = 10;
    /// <summary>Kleinster Pegel, der noch diesen Anteil der höchsten sauberen Leistung bringt.</summary>
    private const double PowerShare = 0.9;

    private readonly int[] po = new int[Steps.Length], alc = new int[Steps.Length];
    private int current = -1;

    internal LevelCalibration() { Array.Fill(po, -1); Array.Fill(alc, -1); }

    /// <summary>Die ALC hat eingegriffen, der Ton kann enden.</summary>
    internal bool Done { get; private set; }

    /// <summary>Pegel der laufenden Stufe in Prozent, 0 = Ton läuft noch nicht.</summary>
    internal static int LevelAt(DateTimeOffset now, TxTiming? tx)
    {
        int step = StepAt(now, tx, out _);
        return step < 0 ? 0 : Steps[step];
    }

    private static int StepAt(DateTimeOffset now, TxTiming? tx, out double inside)
    {
        inside = 0;
        if (tx is not { Start: { } start, End: not null }) return -1;
        double t = (now - start).TotalSeconds;
        if (t < 0) return -1;
        int step = (int)(t / StepSeconds);
        inside = t - step * StepSeconds;
        return step < Steps.Length ? step : -1;
    }

    /// <summary>Messwerte übernehmen; true = fertig, Ton beenden.</summary>
    internal bool Feed(DateTimeOffset now, TxTiming? tx, int poRaw, int alcRaw)
    {
        if (Done || tx is null or { Stopping: true }) return false;
        int step = StepAt(now, tx, out double inside);
        if (step < 0 || inside < SettleSeconds) return false;
        current = step;
        if (poRaw < 0 || alcRaw < 0) return false;
        po[step] = Math.Max(po[step], poRaw);
        alc[step] = Math.Max(alc[step], alcRaw);
        return Done = MeterCal.AlcPercent(alcRaw) > MaxAlcPercent;
    }

    internal CalibrationResult Result()
    {
        // Ton vorzeitig zu Ende (Verbindung weg, Zeitgrenze, Rufzeichen gelöscht): nichts übernehmen
        if (!Done && current < Steps.Length - 2) return new(CalibrationOutcome.Aborted);
        double best = -1;
        int measured = 0, highestPo = 0;
        for (int i = 0; i < Steps.Length; i++)
        {
            if (po[i] < 0) continue;
            measured++;
            highestPo = Math.Max(highestPo, po[i]);
            if (Clean(i)) best = Math.Max(best, MeterCal.PoWatts(po[i]));
        }
        if (highestPo == 0) return new(Done ? CalibrationOutcome.AlwaysHigh : measured < 3 ? CalibrationOutcome.NoReadings : CalibrationOutcome.NoPower);
        if (best < 0) return new(po[0] >= 0 ? CalibrationOutcome.AlwaysHigh : CalibrationOutcome.NoReadings);
        // ohne ALC-Ausschlag nur mit genügend Messwerten entscheiden
        if (!Done && measured < 3) return new(CalibrationOutcome.NoReadings);
        for (int i = 0; i < Steps.Length; i++)
            if (Clean(i) && po[i] > 0 && MeterCal.PoWatts(po[i]) >= PowerShare * best) return new(CalibrationOutcome.Found, Steps[i], po[i], alc[i], LinearLevel(i));
        return new(CalibrationOutcome.AlwaysHigh); // Leistung kommt erst, wenn die ALC schon eingreift
    }

    /// <summary>Höchste Stufe bis zur gefundenen, auf der die ALC gar nicht ausschlug, mit rund 2 dB Reserve.</summary>
    private int LinearLevel(int found)
    {
        int i = found;
        while (i > 0 && alc[i] != 0) i--;
        return Math.Max(1, (int)(Steps[i] * 0.8));
    }

    private bool Clean(int step) => po[step] >= 0 && MeterCal.AlcPercent(alc[step]) <= MaxAlcPercent;
}
