// Tempo der Spektrum-Anzeige beim Empfang, vom Nutzer gewählt (Wunsch DG1MLK 2026-12-29). Die Decoder rechnen getrennt davon.
#nullable enable
using System;
using System.IO;

namespace Ft991aBackup.Digital;

internal enum SpectrumSpeed { Slow, Medium, Fast }

/// <param name="Average">Mittelung der Kurve in s.</param>
/// <param name="Repaint">Abstand, in dem die Kurve neu gezeichnet wird, in s; 0 = mit jedem Messwert (alle 0,085 s).</param>
/// <param name="Line">Dauer einer Zeile im Wasserfall in s, 0 = jeder Messwert; das Bild hat 72 Zeilen.</param>
internal readonly record struct SpectrumPace(double Average, double Repaint, double Line)
{
    /// <summary>In allen Betriebsarten gleich. Je nach Betriebsart 12 bis 120 s im Bild waren viel zu langsam (Gerätetest DG1MLK, achte Testversion).</summary>
    internal static SpectrumPace For(SpectrumSpeed speed) => speed switch
    {
        SpectrumSpeed.Slow => new(0.5, 0.2, 20.0 / DigitalSpectrum.History),
        SpectrumSpeed.Fast => new(0.001, 0, 0), // wie bis 0.0.17: ohne Mittelung, rund 6 s im Bild
        _ => new(0.15, 0.125, 10.0 / DigitalSpectrum.History)
    };

    private static string SpeedFile => AppPaths.WindowFile("digital-spektrum.txt");

    internal static SpectrumSpeed Load()
    {
        try { return File.Exists(SpeedFile) ? File.ReadAllText(SpeedFile).Trim() switch { "langsam" => SpectrumSpeed.Slow, "schnell" => SpectrumSpeed.Fast, _ => SpectrumSpeed.Medium } : SpectrumSpeed.Medium; }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { return SpectrumSpeed.Medium; }
    }

    internal static void Save(SpectrumSpeed speed)
    {
        try { SafeFile.WriteAllLines(SpeedFile, [speed switch { SpectrumSpeed.Slow => "langsam", SpectrumSpeed.Fast => "schnell", _ => "mittel" }]); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
    }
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
