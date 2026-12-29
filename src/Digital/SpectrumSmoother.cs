// Tempo der Spektrum-Anzeige beim Empfang (Wunsch DG1MLK 2026-12-29: langsamer). Die Decoder rechnen getrennt davon.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

/// <param name="Average">Mittelung der Kurve in s.</param>
/// <param name="Repaint">Abstand, in dem die Kurve neu gezeichnet wird, in s.</param>
/// <param name="Line">Dauer einer Zeile im Wasserfall in s; das Bild hat 72 Zeilen.</param>
internal readonly record struct SpectrumPace(double Average, double Repaint, double Line)
{
    /// <summary>Bis 0.0.17 überall: keine Mittelung, Kurve und Wasserfall alle 0,085 s (rund 6 s im Bild).</summary>
    internal static SpectrumPace For(string mode) => mode switch
    {
        "WSPR" => new(1.5, 0.5, 120.0 / DigitalSpectrum.History), // ein ganzer Zyklus von 2 min im Bild
        "FT8" => new(0.8, 0.25, 30.0 / DigitalSpectrum.History), // zwei Takte
        "FT4" => new(0.8, 0.25, 15.0 / DigitalSpectrum.History), // zwei Takte
        "CW" => new(0.3, 0.17, 0.17), // Tastung bleibt erkennbar
        _ => new(0.6, 0.25, 0.25)
    };
}

/// <summary>Mittelt die Leistung der einzelnen Spektren zu einer ruhigen Kurve und zu Wasserfallzeilen.</summary>
internal sealed class SpectrumSmoother
{
    private const double GapSeconds = 2; // nach einer Lücke (Senden, anderer Reiter) neu beginnen
    private double[] curve = [], line = [];
    private double level, last = double.NegativeInfinity, nextCurve, nextLine;
    private int lines;

    internal void Reset() { curve = []; last = double.NegativeInfinity; }

    /// <param name="time">Zeit im Empfangston in s.</param>
    /// <returns>Kurve mit Pegel bzw. Wasserfallzeile, jeweils null = noch nicht fällig.</returns>
    internal (float[]? Curve, float Rms, float[]? Line) Add(float[] bins, float rms, double time, SpectrumPace pace)
    {
        double step = time - last;
        last = time;
        if (curve.Length != bins.Length || step is < 0 or > GapSeconds)
        {
            curve = new double[bins.Length];
            line = new double[bins.Length];
            lines = 0;
            level = 0;
            step = double.PositiveInfinity; // erster Wert zählt ganz
            nextCurve = nextLine = time;
        }
        double weight = 1 - Math.Exp(-step / pace.Average);
        for (int i = 0; i < bins.Length; i++)
        {
            double power = (double)bins[i] * bins[i];
            curve[i] += weight * (power - curve[i]);
            line[i] += power;
        }
        lines++;
        level += weight * ((double)rms * rms - level);

        float[]? newCurve = null, newLine = null;
        if (time >= nextCurve)
        {
            newCurve = Array.ConvertAll(curve, p => (float)Math.Sqrt(p));
            nextCurve = Next(nextCurve, pace.Repaint);
        }
        if (time >= nextLine)
        {
            newLine = Array.ConvertAll(line, p => (float)Math.Sqrt(p / lines));
            Array.Clear(line);
            lines = 0;
            nextLine = Next(nextLine, pace.Line);
        }
        return (newCurve, (float)Math.Sqrt(level), newLine);

        double Next(double due, double every) => due + every > time ? due + every : time + every;
    }
}
