// Selbsttest „SSTV-Empfang“: Verfahren von Hand, Einstieg mitten im Bild, Vorrang des VIS-Kopfs, keine Fehlstarts.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ft991aBackup.Digital;

internal static class SstvReceiveSelfTest
{
    private const int Rate = 12000;

    internal static bool Run(TextWriter log)
    {
        bool ok = true;
        void Check(bool good, string what) { if (good) return; ok = false; lock (log) log.WriteLine("  SSTV-Empfang FEHLER: " + what); }

        // Jedes Verfahren: Einstieg nach 40 % des Bildes, danach Rauschen
        foreach (var (name, error) in SstvDecoder.Modes.AsParallel().Select(m => (m.Name, Error: Join(m))).ToList()) Check(error.Length == 0, name + ": " + error);

        short[] m1 = Picture("Martin M1"), s2 = Picture("Scottie S2"), r36 = Picture("Robot 36");

        // Vergessen zurückzustellen: Bilder mit Kopf kommen im richtigen Verfahren, danach gilt die Wahl weiter
        var hand = new Receiver("Martin M1");
        hand.Hear(Noisy([.. s2, .. new short[Rate], .. r36, .. new short[Rate], .. m1[(30 * Rate)..(60 * Rate)]], 15));
        Check(hand.Text() == "Scottie S2 256, Robot 36 240, Martin M1 " + hand.Rows && hand.Rows is > 60 and < 90, "Wahl Martin M1, dann drei Bilder: " + hand.Text());

        // Kopf mitten in einem von Hand begonnenen Bild
        hand = new Receiver("Martin M1");
        hand.Hear(Noisy([.. m1[(50 * Rate)..(70 * Rate)], .. s2, .. new short[Rate]], 15));
        Check(hand.Images.Count == 2 && hand.Images[1] == ("Scottie S2", 256), "neuer Kopf während eines Bildes: " + hand.Text());

        // Während eines automatisch erkannten Bildes gewählt: Es läuft weiter
        hand = new Receiver("");
        hand.Hear(s2[..(20 * Rate)]);
        hand.Decoder.Select("Martin M1");
        hand.Hear([.. s2[(20 * Rate)..], .. new short[Rate]]);
        Check(hand.Text() == "Scottie S2 256", "Wahl während eines Bildes: " + hand.Text());

        // Automatisch erkanntes Bild bricht ab, ein anderes läuft ohne gehörten Kopf: Die Wahl greift trotzdem
        hand = new Receiver("Martin M1");
        hand.Hear(Noisy([.. s2[..(15 * Rate)], .. new short[6 * Rate], .. m1[(30 * Rate)..(50 * Rate)]], 15));
        Check(hand.Images.Count == 2 && hand.Images[1].Name == "Martin M1" && hand.Rows > 35, "nach abgebrochenem Bild: " + hand.Text());

        // Wahl erst, wenn das Bild schon läuft: Die letzten Sekunden davor sind noch dabei
        hand = new Receiver("");
        hand.Hear(Noisy(m1[(30 * Rate)..(50 * Rate)], 15));
        Check(hand.Images.Count == 0, "ohne Kopf und Wahl: " + hand.Text());
        hand.Decoder.Select("Martin M1");
        hand.Hear(Noisy(m1[(50 * Rate)..(52 * Rate)], 15));
        Check(hand.Images.Count == 1 && hand.Rows is > 17 and < 25, "Wahl während des Empfangs: " + hand.Text());

        // Rauschen und Dauerton geben kein Bild
        foreach (var (mode, starts) in SstvDecoder.Modes.AsParallel().Select(m => (m.Name, Starts(m.Name, Noisy(new short[240 * Rate], 0)))).ToList())
            Check(starts == 0, $"{mode}: {starts} Fehlstarts im Rauschen");
        var tone = Enumerable.Range(0, 20 * Rate).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 1200 * i / Rate))).ToArray();
        Check(Starts("Martin M1", tone) + Starts("PD 120", tone) == 0, "Dauerton 1200 Hz gibt ein Bild");

        log.WriteLine("SSTV-Empfang: Verfahren von Hand, Einstieg im Bild, Vorrang des Kopfs, Rauschen " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static string Join(SstvModeSpec mode)
    {
        var picture = SstvEncoderSelfTest.TestPicture(mode.Width, mode.Height);
        var audio = TxSignal.ToPcm(SstvEncoder.Audio(mode, picture, Rate), Rate, .3);
        int from = (int)(audio.Length * .4), to = Math.Min(audio.Length, from + 40 * Rate);
        var receiver = new Receiver(mode.Name) { Picture = picture, Mode = mode };
        receiver.Hear(Noisy([.. audio[from..to], .. new short[12 * Rate]], 20));
        // gesendete Zeilen in diesem Abschnitt, samt der vollen und halben am Rand und dem Nachlauf bis zum erkannten Ende
        double rows = (to - from) / (double)Rate * 1000 / SstvDecoder.PeriodMs(mode) * (mode.Family == SstvFamily.Pd ? 2 : 1);
        double tail = 10000 / SstvDecoder.PeriodMs(mode) * (mode.Family == SstvFamily.Pd ? 2 : 1);
        if (receiver.Images.Count != 1) return "Bilder: " + receiver.Text();
        if (receiver.Rows < rows - 4 || receiver.Rows > rows + tail) return $"{receiver.Rows} Zeilen statt {rows:0}";
        if (!receiver.Ended) return "Ende nicht bemerkt";
        return receiver.Match((int)rows - 4) is var error && error < 20 ? "" : $"mittlerer Fehler {error:0.0}";
    }

    private static int Starts(string mode, short[] audio)
    {
        var receiver = new Receiver(mode);
        receiver.Hear(audio);
        return receiver.Images.Count;
    }

    private static short[] Picture(string name)
    {
        var mode = SstvDecoder.Modes.First(m => m.Name == name);
        return TxSignal.ToPcm(SstvEncoder.Audio(mode, SstvEncoderSelfTest.TestPicture(mode.Width, mode.Height), Rate), Rate, .3);
    }

    /// <summary>Rauschen im Abstand db unter einem Ton mit 30 % Aussteuerung.</summary>
    private static short[] Noisy(short[] audio, double db)
    {
        var random = new Random(5);
        double sigma = .3 * 32767 * Math.Sqrt(.5) / Math.Pow(10, db / 20);
        return Array.ConvertAll(audio, v => (short)Math.Clamp(v + sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()), -32767, 32767));
    }

    private sealed class Receiver
    {
        internal readonly SstvDecoder Decoder;
        internal readonly List<(string Name, int Rows)> Images = [];
        internal byte[]? Picture;
        internal SstvModeSpec? Mode;
        internal bool Ended;
        private readonly List<byte[]> lines = [];
        internal int Rows => Images.Count == 0 ? 0 : Images[^1].Rows;
        internal string Text() => string.Join(", ", Images.Select(i => $"{i.Name} {i.Rows}"));

        internal Receiver(string mode)
        {
            Decoder = new SstvDecoder(Rate, new SstvSettings(mode, 160, 0, 0));
            Decoder.ImageStarted += (name, _, _) => { Images.Add((name, 0)); Ended = false; };
            Decoder.LineReady += (row, rgb) => { Images[^1] = (Images[^1].Name, row + 1); if (Picture is not null) lines.Add(rgb); };
            Decoder.StatusChanged += text => Ended |= text == L.F("{0}: Signal zu Ende – warte auf das nächste Bild", Mode?.Name ?? "");
        }

        internal void Hear(short[] audio)
        {
            for (int i = 0; i < audio.Length; i += 1024) Decoder.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
        }

        /// <summary>Kleinster mittlerer Fehler der ersten Zeilen gegen das gesendete Bild, je nach Zeile des Einstiegs.</summary>
        internal double Match(int count)
        {
            int width = Mode!.Width * 3;
            count = Math.Min(count, lines.Count);
            return Enumerable.Range(0, Mode.Height - count + 1).Min(first =>
            {
                double sum = 0;
                for (int y = 0; y < count; y++)
                    for (int x = 0; x < width; x++) { double d = lines[y][x] - Picture![(first + y) * width + x]; sum += d * d; }
                return Math.Sqrt(sum / (count * width));
            });
        }
    }
}
