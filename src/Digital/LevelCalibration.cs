// Pegel einmessen: Der Prüfton steigt stufenweise an, dabei werden ALC und Leistung gemessen. Sobald die ALC eingreift, ist Schluss.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal enum CalibrationOutcome { Aborted, NoReadings, NoPower, AlwaysHigh, HighSwr, Found }

/// <summary>
/// Ergebnis: Pegel in Prozent mit den dort gemessenen Rohwerten (Skala MeterCal). LinearLevel: etwas niedrigerer Pegel ohne jeden
/// ALC-Ausschlag für Signale mit schwankender Hüllkurve (PSK31).
/// Swr: höchstes gemessenes SWR; 0 = das Gerät hat keines gemeldet, es wurde also nicht überwacht.
/// </summary>
internal sealed record CalibrationResult(CalibrationOutcome Outcome, int Level = 0, int PoRaw = -1, int AlcRaw = -1, int LinearLevel = 0, double Swr = 0);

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
    /// <summary>
    /// So viele Messwerte in Folge müssen die ALC zeigen. Bis 5 % Pegel mehr, das ist dort unbedenklich leise: Am IC-7110 meldete das zweite
    /// Einmessen gleich am Anfang ALC, das erste nicht (DG1MLK 2026-12-30). Ein echter Ausschlag bleibt, denn der Pegel steigt nur.
    /// </summary>
    private const int HighAlcReadings = 2, HighAlcReadingsLow = 6, LowPercent = 5;
    private int alcHighs, alcStep, alcFirst, poFirst;
    /// <summary>Kleinster Pegel, der noch diesen Anteil der höchsten sauberen Leistung bringt.</summary>
    private const double PowerShare = 0.9;

    /// <summary>Steigt das SWR darüber, endet das Einmessen sofort (Wunsch DG1MLK 2026-12-29).</summary>
    internal const double MaxSwr = 3;
    /// <summary>Beim Anlaufen und bei kaum Leistung ist das SWR ungenau: einzelne Ausreißer zählen nicht, unter 0,5 W sind mehr Messwerte nötig.</summary>
    private const double SwrFromSeconds = 0.3, SureWatts = 0.5;
    private const int HighReadings = 2, HighReadingsWeak = 4;
    private int highCount;
    private bool lastSure, swrTooHigh;
    private double swr;

    private readonly int[] po = new int[Steps.Length], alc = new int[Steps.Length];
    private int current = -1;

    internal LevelCalibration() { Array.Fill(po, -1); Array.Fill(alc, -1); }

    /// <summary>Die ALC hat eingegriffen oder das SWR ist zu hoch: Ton sofort beenden.</summary>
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
    internal bool Feed(DateTimeOffset now, TxTiming? tx, int poRaw, int alcRaw, int swrRaw = -1)
    {
        if (Done || tx is null or { Stopping: true }) return false;
        int step = StepAt(now, tx, out double inside);
        if (step < 0) return false;
        // in jeder Stufe von Anfang an prüfen, nicht erst nach dem Einschwingen der ALC
        if (HighSwr((now - tx.Start!.Value).TotalSeconds, poRaw, swrRaw)) return swrTooHigh = Done = true;
        bool high = poRaw >= 0 && MeterCal.AlcPercent(alcRaw) > MaxAlcPercent, settled = inside >= SettleSeconds;
        if (settled) current = step;
        // Zum Bestätigen zählt auch die nächste, lautere Stufe schon vor dem Einschwingen: So bleibt nur kurz übersteuert
        if (high && (settled || alcHighs > 0))
        {
            if (++alcHighs == 1) (alcStep, alcFirst, poFirst) = (step, alcRaw, poRaw);
            if (alcHighs < (Steps[alcStep] <= LowPercent ? HighAlcReadingsLow : HighAlcReadings)) return false;
            KeepHighAlc();
            return Done = true;
        }
        if (!settled || poRaw < 0 || alcRaw < 0) return false;
        alcHighs = 0; // der hohe Messwert davor war ein Ausreißer
        po[step] = Math.Max(po[step], poRaw);
        alc[step] = Math.Max(alc[step], alcRaw);
        return false;
    }

    private void KeepHighAlc()
    {
        po[alcStep] = Math.Max(po[alcStep], poFirst);
        alc[alcStep] = Math.Max(alc[alcStep], alcFirst);
    }

    private bool HighSwr(double seconds, int poRaw, int swrRaw)
    {
        // ohne Leistung gibt es kein SWR; fehlt nur der Leistungswert, zählt es trotzdem
        if (seconds < SwrFromSeconds || swrRaw < 0 || poRaw == 0) return false;
        double value = MeterCal.SwrValue(swrRaw);
        swr = Math.Max(swr, value);
        if (value <= MaxSwr + 0.005) { highCount = 0; return false; }
        lastSure = MeterCal.PoWatts(poRaw) >= SureWatts;
        return ++highCount >= (lastSure ? HighReadings : HighReadingsWeak);
    }

    internal CalibrationResult Result() => Evaluate() with { Swr = swr };

    private CalibrationResult Evaluate()
    {
        // auch wenn der Ton gerade nach dem ersten hohen Messwert endete: keinen Pegel übernehmen
        if (swrTooHigh || Done && highCount > 0 && lastSure) return new(CalibrationOutcome.HighSwr);
        // Ton vorzeitig zu Ende (Verbindung weg, Zeitgrenze, Rufzeichen gelöscht): nichts übernehmen
        if (!Done && current < Steps.Length - 2) return new(CalibrationOutcome.Aborted);
        if (!Done && alcHighs > 0) KeepHighAlc(); // Ton zu Ende, bevor es bestätigt war: vorsichtshalber werten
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
