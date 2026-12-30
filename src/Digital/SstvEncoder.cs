// SSTV-Sendesignal: VIS-Kopf und Bildzeilen nach „Proposal for SSTV Mode Specifications“ (Dayton 2000, N7CXI), selbst geschrieben.
#nullable enable
using System;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Bild zum Senden: RGB, 3 Byte je Bildpunkt, zeilenweise, genau in der Größe des Verfahrens.</summary>
internal static class SstvEncoder
{
    /// <summary>
    /// Verfahren zum Senden, in der Reihenfolge der Auswahl. Bewusst ohne die ganz langen (Scottie DX, PD 160/180/240: bis viereinhalb Minuten
    /// Dauerträger); empfangen werden sie weiterhin.
    /// </summary>
    internal static readonly string[] SendModes = ["Martin M1", "Martin M2", "Scottie S1", "Scottie S2", "Robot 36", "Robot 72", "PD 120"];

    /// <summary>Tonbereich: 1100 Hz (VIS) bis 2300 Hz (Weiß).</summary>
    internal const double LowHz = 1100, HighHz = 2300;

    internal static SstvModeSpec? Find(string name) => SendModes.Contains(name) ? SstvDecoder.Modes.First(m => m.Name == name) : null;

    private const double VisMs = 300 + 10 + 300 + 10 * 30;

    /// <summary>Dauer der ganzen Sendung in Sekunden.</summary>
    internal static double Seconds(SstvModeSpec mode) => (VisMs + (mode.Family == SstvFamily.Scottie ? mode.SyncMs : 0)
        + SstvDecoder.PeriodMs(mode) * mode.Height / (mode.Family == SstvFamily.Pd ? 2 : 1)) / 1000;

    /// <summary>So viele Bildzeilen sind nach dieser Zeit gesendet.</summary>
    internal static int RowsAt(SstvModeSpec mode, double seconds)
    {
        int step = mode.Family == SstvFamily.Pd ? 2 : 1;
        double head = VisMs + (mode.Family == SstvFamily.Scottie ? mode.SyncMs : 0);
        return Math.Clamp((int)((seconds * 1000 - head) / SstvDecoder.PeriodMs(mode)) * step, 0, mode.Height);
    }

    /// <summary>Erzeugt den Ton mit Amplitude 1. LSB und USB klingen gleich, weil die Gegenstation dasselbe Seitenband einstellt.</summary>
    internal static float[] Audio(SstvModeSpec mode, byte[] rgb, int rate)
    {
        int width = mode.Width;
        if (rgb.Length != width * mode.Height * 3) throw new ArgumentException("SSTV: Bildgröße passt nicht zum Verfahren.", nameof(rgb));
        var signal = new float[(int)Math.Ceiling(Seconds(mode) * rate)];
        int at = 0;
        double phase = 0, end = 0; // end: Sollzeit in Abtastwerten, Rundungen summieren sich dadurch nicht

        void Put(double frequency)
        {
            phase += 2 * Math.PI * frequency / rate;
            if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
            signal[at++] = (float)Math.Sin(phase);
        }
        void Tone(double frequency, double ms)
        {
            end += ms * rate / 1000;
            while (at < end && at < signal.Length) Put(frequency);
        }
        void Scan(double[] values, double ms)
        {
            double start = end, step = values.Length / (ms * rate / 1000);
            end += ms * rate / 1000;
            while (at < end && at < signal.Length)
                Put(1500 + values[Math.Clamp((int)((at - start) * step), 0, values.Length - 1)] * 800 / 255);
        }
        // Anteile einer Zeile; bei zwei Zeilen gemittelt
        double[] Line(int first, int rows, Func<double, double, double, double> part)
        {
            var values = new double[width];
            for (int y = first; y < first + rows; y++)
                for (int x = 0, i = y * width * 3; x < width; x++, i += 3) values[x] += part(rgb[i], rgb[i + 1], rgb[i + 2]) / rows;
            return values;
        }
        double[] Red(int y) => Line(y, 1, (r, _, _) => r);
        double[] Green(int y) => Line(y, 1, (_, g, _) => g);
        double[] Blue(int y) => Line(y, 1, (_, _, b) => b);
        double[] Luma(int y) => Line(y, 1, SstvColor.Y);

        Tone(1900, 300); Tone(1200, 10); Tone(1900, 300);
        Tone(1200, 30);
        for (int bit = 0; bit < 7; bit++) Tone((mode.VisCode >> bit & 1) == 1 ? 1100 : 1300, 30);
        Tone((System.Numerics.BitOperations.PopCount((uint)mode.VisCode) & 1) == 1 ? 1100 : 1300, 30);
        Tone(1200, 30);

        if (mode.Family == SstvFamily.Scottie) Tone(1200, mode.SyncMs);
        for (int y = 0; y < mode.Height; y++)
        {
            switch (mode.Family)
            {
                case SstvFamily.Martin:
                    Tone(1200, mode.SyncMs); Tone(1500, mode.PorchMs);
                    Scan(Green(y), mode.ScanMs); Tone(1500, mode.SeparatorMs);
                    Scan(Blue(y), mode.ScanMs); Tone(1500, mode.SeparatorMs);
                    Scan(Red(y), mode.ScanMs); Tone(1500, mode.SeparatorMs);
                    break;
                case SstvFamily.Scottie:
                    Tone(1500, mode.SeparatorMs); Scan(Green(y), mode.ScanMs);
                    Tone(1500, mode.SeparatorMs); Scan(Blue(y), mode.ScanMs);
                    Tone(1200, mode.SyncMs);
                    Tone(1500, mode.SeparatorMs); Scan(Red(y), mode.ScanMs);
                    break;
                case SstvFamily.Robot36:
                    // Gerade Zeilen tragen R−Y, ungerade B−Y, jeweils für beide Zeilen des Paars
                    bool even = (y & 1) == 0;
                    Tone(1200, mode.SyncMs); Tone(1500, mode.PorchMs);
                    Scan(Luma(y), mode.ScanMs);
                    Tone(even ? 1500 : 2300, mode.SeparatorMs); Tone(1900, SstvDecoder.RobotPorchMs);
                    Scan(Line(y & ~1, 2, even ? SstvColor.Ry : SstvColor.By), SstvDecoder.Robot36ChromaMs);
                    break;
                case SstvFamily.Robot72:
                    Tone(1200, mode.SyncMs); Tone(1500, mode.PorchMs);
                    Scan(Luma(y), mode.ScanMs);
                    Tone(1500, mode.SeparatorMs); Tone(1900, SstvDecoder.RobotPorchMs); Scan(Line(y, 1, SstvColor.Ry), SstvDecoder.Robot72ChromaMs);
                    Tone(2300, mode.SeparatorMs); Tone(1900, SstvDecoder.RobotPorchMs); Scan(Line(y, 1, SstvColor.By), SstvDecoder.Robot72ChromaMs);
                    break;
                case SstvFamily.Pd:
                    Tone(1200, mode.SyncMs); Tone(1500, mode.PorchMs);
                    Scan(Luma(y), mode.ScanMs);
                    Scan(Line(y, 2, SstvColor.Ry), mode.ScanMs); Scan(Line(y, 2, SstvColor.By), mode.ScanMs);
                    Scan(Luma(++y), mode.ScanMs);
                    break;
            }
        }
        return signal;
    }
}

/// <summary>
/// Helligkeit und Farbdifferenzen der Robot- und PD-Verfahren: ITU-R BT.601 mit eingeschränktem Bereich (Schwarz 16, Weiß 235, Farbe 128 ± 112),
/// wie in der Spezifikation (Anhang B) festgelegt.
/// </summary>
internal static class SstvColor
{
    private const double Kr = .299, Kb = .114, Kg = 1 - Kr - Kb, LumaRange = 219 / 255.0, ChromaRange = 224 / 255.0;

    private static double Gray(double r, double g, double b) => Kr * r + Kg * g + Kb * b;
    internal static double Y(double r, double g, double b) => 16 + LumaRange * Gray(r, g, b);
    internal static double Ry(double r, double g, double b) => 128 + ChromaRange * (r - Gray(r, g, b)) / (2 * (1 - Kr));
    internal static double By(double r, double g, double b) => 128 + ChromaRange * (b - Gray(r, g, b)) / (2 * (1 - Kb));

    internal static (double R, double G, double B) Rgb(double y, double ry, double by)
    {
        double gray = (y - 16) / LumaRange, red = 2 * (1 - Kr) * (ry - 128) / ChromaRange, blue = 2 * (1 - Kb) * (by - 128) / ChromaRange;
        return (gray + red, gray - (Kr * red + Kb * blue) / Kg, gray + blue);
    }
}
