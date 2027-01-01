// Selbsttest „SSTV senden“: jedes Verfahren erzeugen, mit dem eigenen Empfänger zurücklesen und Bildpunkte vergleichen.
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

internal static class SstvEncoderSelfTest
{
    internal static bool Run(TextWriter log)
    {
        // Alle Verfahren des Empfängers, auch die langen: So ist zugleich deren Zeilenraster geprüft
        var results = SstvDecoder.Modes.AsParallel().AsOrdered().Select(mode => (mode.Name, Error: Check(mode, 12000))).ToList();
        results.Add(("Martin M1, 48 kHz", Check(SstvEncoder.Find("Martin M1")!, 48000)));
        foreach (var (name, error) in results.Where(r => r.Error.Length > 0)) log.WriteLine($"  SSTV senden FEHLER: {name}: {error}");

        bool colors = true;
        foreach (var (r, g, b) in new[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (90, 160, 30) })
        {
            double y = SstvColor.Y(r, g, b), ry = SstvColor.Ry(r, g, b), by = SstvColor.By(r, g, b);
            var back = SstvColor.Rgb(y, ry, by);
            colors &= y is > 15.9 and < 235.1 && ry is > 15.9 and < 240.1 && by is > 15.9 and < 240.1
                && Math.Abs(back.R - r) + Math.Abs(back.G - g) + Math.Abs(back.B - b) < .01;
        }
        if (!colors) log.WriteLine("  SSTV senden FEHLER: Umrechnung der Farben");

        // Dauer laut Spezifikation (ohne VIS-Kopf, dieser dauert 0,91 s)
        bool times = new[] { ("Robot 36", 36.0), ("Robot 72", 72.0), ("Martin M1", 114.29), ("Martin M2", 58.06), ("Scottie S1", 109.62), ("Scottie S2", 71.09), ("Scottie DX", 268.88),
            ("PD 120", 126.10), ("PD 160", 160.88), ("PD 180", 187.05), ("PD 240", 248.0) }
            .All(t => Math.Abs(SstvEncoder.Seconds(SstvDecoder.Modes.First(m => m.Name == t.Item1)) - .91 - t.Item2) < .02);
        if (!times) log.WriteLine("  SSTV senden FEHLER: Dauer weicht von der Spezifikation ab");

        // Jedes angebotene Bild passt samt Reserve in die Zeitgrenze, die übrigen Betriebsarten behalten ihre
        bool limits = SstvEncoder.SendModes.All(n => SstvEncoder.Seconds(SstvEncoder.Find(n)!) + 3.5 < new TxJob { Picture = true }.MaxSeconds)
            && new TxJob().MaxSeconds == TxJob.HardLimitSeconds && SstvEncoder.Find("Scottie DX") is null;
        if (!limits) log.WriteLine("  SSTV senden FEHLER: Zeitgrenze");

        bool porch = RobotPorches();
        if (!porch) log.WriteLine("  SSTV senden FEHLER: Pausentöne bei Robot 72");

        bool ok = colors && times && limits && porch && results.All(r => r.Error.Length == 0);
        log.WriteLine($"SSTV senden: {SstvDecoder.Modes.Length} Verfahren erzeugt und zurückgelesen, Farben, Dauer, Zeitgrenze {(ok ? "OK" : "FEHLER")}");
        return ok;
    }

    /// <summary>Robot 72: Die Pause vor R−Y liegt bei 1900 Hz, die vor B−Y bei 1500 Hz. Der Empfänger überspringt beide, er merkt einen Fehler nicht.</summary>
    private static bool RobotPorches()
    {
        const int rate = 48000;
        var mode = SstvEncoder.Find("Robot 72")!;
        var audio = SstvEncoder.Audio(mode, TestPicture(mode.Width, mode.Height), rate);
        return Louder(154.5, 1900, 1500) && Louder(229.5, 1500, 1900);

        // Summe über alle Zeilen (je 300 ms, davor 910 ms Kopf)
        bool Louder(double atMs, double hz, double than) => Enumerable.Range(0, mode.Height).Sum(y => Power(910 + 300 * y + atMs, hz) - Power(910 + 300 * y + atMs, than)) > 0;
        double Power(double ms, double hz)
        {
            double re = 0, im = 0;
            for (int i = (int)(ms * rate / 1000), end = i + (int)(SstvDecoder.RobotPorchMs * rate / 1000); i < end; i++)
            {
                re += audio[i] * Math.Cos(2 * Math.PI * hz * i / rate);
                im += audio[i] * Math.Sin(2 * Math.PI * hz * i / rate);
            }
            return re * re + im * im;
        }
    }

    /// <summary>Weiche Farbverläufe und scharfe senkrechte Kanten; oben links, unten rechts verschieden, damit Spiegelungen auffallen.</summary>
    internal static byte[] TestPicture(int width, int height)
    {
        var rgb = new byte[width * height * 3];
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 3)
            {
                bool bar = x * 8 / width % 4 == 1;
                rgb[i] = (byte)(bar ? 230 : 40 + 180 * x / width);
                rgb[i + 1] = (byte)(bar ? 230 : 40 + 180 * y / height);
                rgb[i + 2] = (byte)(bar ? 230 : 200 - 150 * x / width);
            }
        return rgb;
    }

    /// <summary>"" = in Ordnung.</summary>
    private static string Check(SstvModeSpec mode, int rate)
    {
        var picture = TestPicture(mode.Width, mode.Height);
        var decoder = new SstvDecoder(rate, new SstvSettings("Auto (VIS)", 160, 0, 0));
        string? name = null;
        int lines = 0;
        double sum = 0;
        var wrong = new double[3];
        decoder.ModeIdentified += value => name = value;
        decoder.LineReady += (row, rgb) =>
        {
            lines++;
            for (int i = 0; i < rgb.Length; i++)
            {
                double d = rgb[i] - picture[row * rgb.Length + i];
                sum += d * d;
                wrong[i % 3] += d;
            }
        };
        var pcm = TxSignal.ToPcm(SstvEncoder.Audio(mode, picture, rate), rate, .5);
        decoder.Process(new short[rate / 2]);
        for (int i = 0; i < pcm.Length; i += 1024) decoder.Process(pcm[i..Math.Min(pcm.Length, i + 1024)]);
        decoder.Process(new short[rate / 2]);
        if (name != mode.Name || lines != mode.Height) return $"erkannt als {name ?? "nichts"}, {lines} von {mode.Height} Zeilen";
        double error = Math.Sqrt(sum / picture.Length), tint = wrong.Max(w => Math.Abs(w)) / (picture.Length / 3);
        return error < 16 && tint < 4 ? "" : $"mittlerer Fehler {error:0.0}, Farbstich {tint:0.0} von 255";
    }
}
