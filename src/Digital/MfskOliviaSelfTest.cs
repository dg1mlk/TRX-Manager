// Selbsttest für MFSK und Olivia: Tabellen, feste Tonfolgen, Senden → Empfang mit Rauschen, Verstimmung und Umlauten.
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

internal static class MfskOliviaSelfTest
{
    private const int Rate = 48000;
    private const string Message = "CQ DE K1ABC GRÜSSE 599 73";

    internal static bool Run(TextWriter log)
    {
        bool ok = true;
        var gate = new object();
        void Check(string name, bool passed, string detail = "")
        {
            lock (gate)
            {
                ok &= passed;
                log.WriteLine($"Digital {name}: {(passed ? "OK" : "FEHLER")}{(detail.Length > 0 ? $" ({detail})" : "")}");
            }
        }

        Check("MFSK-Zeichentabelle", MfskCode.TableValid());
        // Tonfolge einer fldigi-Aussendung (4.2.03, Olivia 8/500, erster Block: 0, „C“, 0)
        int[] heard = [0, 7, 6, 7, 6, 7, 1, 3, 1, 0, 2, 0, 4, 2, 7, 5, 2, 0, 1, 7, 4, 6, 1, 3, 4, 6, 2, 2, 1, 7, 0, 7];
        Check("Olivia-Tonfolge", OliviaCode.Encode("\0C\0", 3).Take(heard.Length).SequenceEqual(heard));
        var mfsk = MfskEncoder.Tones("\u0002\nCQ CQ de K1ABC", MfskVariant.Default);
        // ebenso MFSK16 nach dem Vorlauf: CR, STX, CR, Text
        int[] heard16 = [15, 0, 0, 0, 15, 0, 15, 15, 0, 15, 8, 15, 15, 8, 7, 0, 8, 7, 7, 0, 7, 3, 11, 12, 15, 3, 12, 3, 7, 0, 2, 0, 14, 11, 12, 3, 2, 12, 6, 15];
        Check("MFSK-Tonfolge", mfsk.SkipWhile(t => t == 0).Take(heard16.Length).SequenceEqual(heard16), string.Join(' ', mfsk.SkipWhile(t => t == 0).Take(20)));
        Check("MFSK-Vorlauf", mfsk.TakeWhile(t => t == 0).Count() >= 8 && mfsk.TakeLast(10).All(t => t == 0));
        var bytes = new ByteText();
        string umlauts = string.Concat(ByteText.Encode("Grüße").Select(b => bytes.Add(b))), latin = string.Concat("Gr\u00FC\u00DFe".Select(c => bytes.Add((byte)c)));
        Check("Umlaute UTF-8 und Latin-1", umlauts == "Grüße" && latin == "Grüße" && ByteText.Unsupported("aäß\nΩ\t") == "Ω\t");

        // SNR in 2500 Hz; 30 Hz neben die Mitte geklickt
        var cases = new (string Mode, string Variant, double Snr)[] { ("MFSK", "16", -11), ("MFSK", "32", -8), ("MFSK", "64", -4), ("OLIVIA", "4/250", -11), ("OLIVIA", "8/250", -13), ("OLIVIA", "16/500", -13), ("OLIVIA", "32/1000", -12) };
        System.Threading.Tasks.Parallel.ForEach(cases, c =>
        {
            var signal = TxSignal.Create(new TxRequest(c.Mode, Message, 1530, Variant: c.Variant), "K1ABC", out _);
            string text = signal is null ? "" : Receive(c.Mode, c.Variant, Noise(signal.Render(Rate, false), c.Snr, 3));
            Check($"{c.Mode} {c.Variant}, {c.Snr} dB", text.Contains(Message, StringComparison.Ordinal) && text.Trim().Length <= Message.Length + 8, text.Trim().Replace('\n', '|'));
        });
        System.Threading.Tasks.Parallel.ForEach(new[] { ("MFSK", "16"), ("OLIVIA", "8/250") }, c =>
        {
            string text = Receive(c.Item1, c.Item2, Noise(new float[Rate * 60], 0, 11)).Trim();
            Check($"{c.Item1} {c.Item2} im Rauschen", text.Length == 0, text);
        });
        return ok;
    }

    private static string Receive(string mode, string variant, short[] audio)
    {
        var engine = new DecoderEngine(new DecoderSelection(mode, Variant: variant).Settings(Rate));
        var text = new StringBuilder();
        engine.TextDecoded += t => text.Append(t);
        for (int i = 0; i < audio.Length; i += 2048) engine.ProcessDecodedAudio(audio[i..Math.Min(audio.Length, i + 2048)]);
        return text.ToString();
    }

    private static short[] Noise(float[] signal, double snr, int seed)
    {
        const double sigma = .05;
        double power = signal.Sum(v => (double)v * v) / signal.Length, gain = power > 0 ? Math.Sqrt(sigma * sigma * 2500 / (Rate / 2.0) * Math.Pow(10, snr / 10) / power) : 0;
        var random = new Random(seed);
        var audio = new short[Rate + signal.Length + 5 * Rate];
        for (int i = 0; i < audio.Length; i++)
        {
            double noise = sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
            double value = i >= Rate && i - Rate < signal.Length ? gain * signal[i - Rate] : 0;
            audio[i] = (short)Math.Clamp(Math.Round(32767 * (value + noise)), -32768, 32767);
        }
        return audio;
    }
}
