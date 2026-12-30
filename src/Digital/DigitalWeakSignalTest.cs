#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

/// <summary>
/// Hält die Empfindlichkeit der Decoder fest: jede Betriebsart muss ein Signal lesen, das die Decoder bis 0.0.16
/// nicht oder nur bruchstückhaft lasen, und bei reinem Rauschen still bleiben. Störabstände gelten für 2,5 kHz
/// Bandbreite; Rauschen und Lage sind fest vorgegeben, das Ergebnis ist also bei jedem Lauf gleich.
/// </summary>
internal static class DigitalWeakSignalTest
{
    private const int Rate = 12000;
    private const double Sigma = .1;
    private const string Message = "CQ CQ DE DL0TEST DL0TEST PSE K UR RST 599 NAME IS MAX 73";

    internal static bool Run(TextWriter log)
    {
        var ok = true;
        void Check(string name, bool passed, string detail)
        {
            ok &= passed;
            log.WriteLine($"Digital schwach {name}: {(passed ? "OK" : "FEHLER")} ({detail})");
        }
        void Text(string name, DecoderSettings settings, float[] audio, double snr, double limit)
        {
            var text = Receive(settings, AddNoise(audio, snr, 5));
            var errors = Errors(Message, text) / (double)Message.Length;
            Check(name, errors <= limit, $"{errors * 100:0.0} % Fehler, erlaubt {limit * 100:0} %");
        }

        var cw = new DecoderSelection("CW").Settings(Rate);
        Text("CW 12 WPM, 6 dB", cw, CwEncoder.Audio("VVV " + Message, Rate, 700, 12), 6, .04);
        Text("CW 20 WPM, 0 dB", cw, CwEncoder.Audio("VVV " + Message, Rate, 640, 20), 0, .06);

        var rtty = new DecoderSelection("RTTY", 4545, 170, 2000).Settings(Rate);
        Text("RTTY 45/170, -5 dB", rtty, RttyEncoder.Audio(Message, Rate, 2085, 170, 45.45), -5, .06);
        Text("RTTY 40 Hz verstimmt, -3 dB", rtty, RttyEncoder.Audio(Message, Rate, 2125, 170, 45.45), -3, .06);
        Text("RTTY selektiver Schwund, 0 dB", rtty, SelectiveFading(RttyEncoder.Audio(Message, Rate, 2085, 170, 45.45)), 0, .08);

        var psk = new DecoderSelection("PSK31").SelectAudio(1000).Settings(Rate);
        Text("PSK31, -10 dB", psk, Psk31Encoder.Audio(Message, Rate, 1008, 1).Select(v => v / 32767f).ToArray(), -10, .06);

        var silence = new float[Rate * 30];
        var garbage = new[] { cw, rtty, psk }.Sum(settings => Receive(settings, AddNoise(silence, 0, 9)).Trim().Length);
        Check("CW/RTTY/PSK31 im Rauschen", garbage <= 3, $"{garbage} Zeichen in 3 × 30 s");

        ReceiveFtx(FtxProtocol.Ft8, [("CQ K1ABC FN42", 900, .5, -20), ("CQ DL1ABC JO62", 1500, .6, 0), ("K1ABC W9XYZ R-09", 1512, .4, -8)], Check);
        // Der dritte Sender beginnt spät: FT4 wurde früher nur bis 0,9 s nach Taktbeginn gesucht
        ReceiveFtx(FtxProtocol.Ft4, [("CQ K1ABC FN42", 900, .5, -15), ("CQ DL1ABC JO62", 1500, .6, 0), ("W9XYZ K1ABC RR73", 2200, 1.2, -8)], Check);
        EarlyFtx(FtxProtocol.Ft8, Check);
        EarlyFtx(FtxProtocol.Ft4, Check);
        ReceiveWspr(Check);
        ReceiveSstv(Check);
        ReceiveFax(Check);
        return ok;
    }

    private static string Receive(DecoderSettings settings, short[] audio)
    {
        var engine = new DecoderEngine(settings);
        var text = new StringBuilder();
        engine.TextDecoded += value => text.Append(value);
        for (var i = 0; i < audio.Length; i += 1024) engine.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
        return text.ToString();
    }

    private static double Amplitude(double snr) =>
        Math.Sqrt(2 * Sigma * Sigma * 2500 / (Rate / 2.0) * Math.Pow(10, snr / 10));

    private static double Gauss(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>Signal (Amplitude 1) mit einer halben Sekunde Vor- und einer Sekunde Nachlauf im Rauschen.</summary>
    private static short[] AddNoise(float[] signal, double snr, int seed)
    {
        var random = new Random(seed);
        var lead = Rate / 2;
        var audio = new short[lead + signal.Length + Rate];
        // Starke Signale nicht übersteuern: dann das Rauschen entsprechend leiser machen
        var level = Math.Min(1, .7 / (Amplitude(snr) + 3 * Sigma));
        for (var i = 0; i < audio.Length; i++)
        {
            var value = Sigma * Gauss(random);
            if (i >= lead && i - lead < signal.Length) value += Amplitude(snr) * signal[i - lead];
            audio[i] = (short)Math.Clamp(value * level * 32767, -32768, 32767);
        }
        return audio;
    }

    /// <summary>Zwei Ausbreitungswege: mal löscht sich der eine, mal der andere Ton fast aus.</summary>
    private static float[] SelectiveFading(float[] signal)
    {
        var result = new float[signal.Length];
        for (var i = 0; i < signal.Length; i++)
        {
            var delay = (int)(Rate * (.0025 + .00025 * (1 + Math.Sin(2 * Math.PI * .2 * i / Rate))));
            result[i] = (float)((signal[i] + .85 * (i >= delay ? signal[i - delay] : 0)) / 1.31);
        }
        return result;
    }

    /// <summary>Editierabstand; zusätzliche Zeichen vor und nach der Meldung zählen nicht.</summary>
    private static int Errors(string expected, string received)
    {
        var text = string.Join(' ', received.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var row = new int[text.Length + 1];
        for (var i = 1; i <= expected.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= text.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (expected[i - 1] == text[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row.Min();
    }

    /// <summary>FT8/FT4: Meldung kommt vor dem Taktende und nur einmal; ein spät begonnenes Signal erst mit der Auswertung am Taktende.</summary>
    private static void EarlyFtx(FtxProtocol protocol, Action<string, bool, string> check)
    {
        const double origin = 1_800_000_000;
        var noise = new Random(5);
        var audio = new float[(int)(Rate * protocol.SlotSeconds)];
        for (int i = 0; i < audio.Length; i++) audio[i] = (float)((noise.NextDouble() - 0.5) * 0.02);
        void Mix(string text, double hz, double start)
        {
            var wave = FtxEncoder.Audio(protocol, FtxEncoder.Tones(protocol, text)!, Rate, hz, 0.1);
            for (int i = 0, at = (int)(start * Rate); i < wave.Length && at + i < audio.Length; i++) audio[at + i] += wave[i];
        }
        Mix("CQ K1ABC FN42", 900, 0.5);
        Mix("CQ DL1ABC JO62", 1800, protocol.IsFt4 ? 1.7 : 2.2);
        double now = 0;
        var seen = new System.Collections.Generic.List<(string Text, double At)>();
        var decoder = new FtxDecoder(Rate, protocol) { DecodeSynchronously = true };
        decoder.SpotDecoded += s => seen.Add((s.Message, now));
        for (int at = 0; at < audio.Length; at += Rate / 10)
        {
            now = at / (double)Rate;
            decoder.ProcessAt(audio[at..Math.Min(audio.Length, at + Rate / 10)], origin + now);
        }
        now = protocol.SlotSeconds;
        decoder.Flush();
        var first = seen.FindAll(s => s.Text == "CQ K1ABC FN42");
        int lateCount = seen.FindAll(s => s.Text == "CQ DL1ABC JO62").Count;
        check(protocol.Name + " vor dem Taktende", first.Count == 1 && first[0].At < protocol.SlotSeconds - 1 && lateCount == 1,
            $"{first.Count} × gelesen, nach {(first.Count > 0 ? first[0].At : 0):0.0} s; spät begonnenes Signal {lateCount} ×");
    }

    private static void ReceiveFtx(FtxProtocol protocol, (string Text, double Hz, double Start, double Snr)[] signals,
        Action<string, bool, string> check)
    {
        var random = new Random(21);
        var audio = new float[(int)(Rate * protocol.SlotSeconds)];
        foreach (var signal in signals)
        {
            var wave = FtxEncoder.Audio(protocol, FtxEncoder.Tones(protocol, signal.Text)!, Rate, signal.Hz, Amplitude(signal.Snr));
            var start = (int)(signal.Start * Rate);
            for (var i = 0; i < wave.Length && start + i < audio.Length; i++) audio[start + i] += wave[i];
        }
        for (var i = 0; i < audio.Length; i++) audio[i] += (float)(Sigma * Gauss(random));
        var found = new List<string>();
        var decoder = new FtxDecoder(Rate, protocol) { DecodeSynchronously = true };
        decoder.SpotDecoded += spot => found.Add(spot.Message);
        for (var i = 0; i < audio.Length; i += 1200)
            decoder.ProcessAt(audio[i..Math.Min(audio.Length, i + 1200)], 1_800_000_000 + i / (double)Rate);
        decoder.Flush();
        var hits = signals.Count(signal => found.Contains(signal.Text));
        check($"{protocol.Name}, {signals[0].Snr} dB und überlagerte Sender", hits == signals.Length && found.Count == hits,
            $"{hits} von {signals.Length}, falsche {found.Count - hits}");
    }

    private static void ReceiveWspr(Action<string, bool, string> check)
    {
        (string Call, double Hz, double Snr)[] signals = [("K1ABC", 1450, -26), ("DL1ABC", 1520, -5), ("G4XYZ", 1526, -20)];
        var random = new Random(4);
        var audio = new float[Rate * 120];
        foreach (var signal in signals)
        {
            var wave = WsprEncoder.Audio(WsprEncoder.Symbols(signal.Call, "JO62", 23)!, Rate, signal.Hz, Amplitude(signal.Snr));
            for (var i = 0; i < wave.Length; i++) audio[Rate + i] += wave[i];
        }
        var found = new List<string>();
        var decoder = new WsprDecoder(Rate, new WsprSettings(1500, 200, 20, 2000)) { DecodeSynchronously = true };
        decoder.SpotDecoded += spot => found.Add(spot.Call);
        var block = new short[Rate / 10];
        for (var p = 0; p < audio.Length; p += block.Length)
        {
            for (var i = 0; i < block.Length; i++)
                block[i] = (short)Math.Clamp((audio[p + i] + Sigma * Gauss(random)) * .5 * 32767, -32768, 32767);
            decoder.ProcessAt(block, 1_800_000_000 + p / (double)Rate);
        }
        decoder.Flush();
        var hits = signals.Count(signal => found.Contains(signal.Call));
        check("WSPR, -26 dB und überlagerte Sender", hits == signals.Length && found.Count == hits,
            $"{hits} von {signals.Length}, falsche {found.Count - hits}");
    }

    /// <summary>Erzeugt einen Ton mit laufender Phase und wahlweise falschem Sampletakt.</summary>
    private sealed class ToneWriter(double clockError)
    {
        private double _phase, _time;
        internal List<float> Samples { get; } = [];

        internal void Tone(double frequency, double ms)
        {
            _time += ms / 1000 * Rate * (1 + clockError);
            while (Samples.Count < _time)
            {
                _phase += 2 * Math.PI * frequency / Rate;
                Samples.Add((float)Math.Sin(_phase));
            }
        }
    }

    /// <summary>Robot 36 mit 100 ppm Taktfehler, 40 Hz Ablage und 8 dB: alle Zeilen, ohne Schräglauf.</summary>
    private static void ReceiveSstv(Action<string, bool, string> check)
    {
        const double offset = 40;
        var writer = new ToneWriter(1e-4);
        void Tone(double frequency, double ms) => writer.Tone(frequency + offset, ms);
        Tone(1900, 300); Tone(1200, 10); Tone(1900, 300); Tone(1200, 30);
        for (var bit = 0; bit < 7; bit++) Tone((8 >> bit & 1) == 1 ? 1100 : 1300, 30);
        Tone(1100, 30); Tone(1200, 30);
        // Graubild mit senkrechten Balken: ein Schräglauf würde sie nach unten hin verschieben
        static int Gray(int x) => x / 40 % 2 == 0 ? 60 : 200;
        for (var line = 0; line < 240; line++)
        {
            Tone(1200, 9); Tone(1500, 3);
            for (var x = 0; x < 320; x++) Tone(1500 + Gray(x) * 800 / 255.0, 88 / 320.0);
            Tone(line % 2 == 0 ? 1500 : 2300, 4.5); Tone(1900, 1.5); Tone(1500 + 128 * 800 / 255.0, 44);
        }
        Tone(1500, 200);
        var decoder = new SstvDecoder(Rate, new SstvSettings("Auto (VIS)", 160, 0, 0));
        string? mode = null;
        var lines = 0;
        double sum = 0;
        long count = 0;
        decoder.ModeIdentified += name => mode = name;
        decoder.LineReady += (_, rgb) =>
        {
            lines++;
            for (var x = 0; x < 320; x++, count++)
                sum += Math.Pow((rgb[x * 3] + rgb[x * 3 + 1] + rgb[x * 3 + 2]) / 3.0 - (Gray(x) - 16) * 255 / 219.0, 2); // Schwarz liegt bei 16, Weiß bei 235
        };
        var audio = AddNoise(writer.Samples.ToArray(), 8, 6);
        for (var i = 0; i < audio.Length; i += 1024) decoder.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
        var error = count == 0 ? 255 : Math.Sqrt(sum / count);
        check("SSTV Robot 36, 8 dB, 100 ppm Taktfehler", mode == "Robot 36" && lines == 240 && error < 34,
            $"{mode ?? "kein VIS"}, {lines} Zeilen, mittlerer Fehler {error:0.0} von 255");
    }

    /// <summary>Wetterfax (120/576) mit 8 dB: Startsignal, Phasenlage, Bild und Stoppsignal werden erkannt.</summary>
    private static void ReceiveFax(Action<string, bool, string> check)
    {
        var writer = new ToneWriter(0);
        for (var i = 0; i < 3000; i++) writer.Tone(i % 2 == 0 ? 2300 : 1500, 1000 / 600.0);
        for (var i = 0; i < 20; i++) { writer.Tone(2300, 12.5); writer.Tone(1500, 475); writer.Tone(2300, 12.5); }
        for (var line = 0; line < 30; line++)
            for (var bar = 0; bar < 10; bar++) writer.Tone(bar % 2 == 0 ? 2300 : 1500, 50);
        for (var i = 0; i < 4500; i++) writer.Tone(i % 2 == 0 ? 2300 : 1500, 1000 / 900.0);
        writer.Tone(1900, 500);
        var engine = new DecoderEngine(new DecoderSelection("FAX", AudioCenterHz: 1900).Settings(Rate));
        var status = 0;
        var rows = 0;
        double sum = 0;
        long count = 0;
        engine.FaxStatusChanged += _ => status++;
        engine.FaxLineReady += row =>
        {
            if (++rows > 28) return;
            for (var x = 0; x < row.Length; x++, count++)
                sum += Math.Pow(row[x] - (x * 10 / row.Length % 2 == 0 ? 255 : 0), 2);
        };
        var audio = AddNoise(writer.Samples.ToArray(), 8, 7);
        for (var i = 0; i < audio.Length; i += 1024) engine.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
        var error = count == 0 ? 255 : Math.Sqrt(sum / count);
        check("Wetterfax, 8 dB", status == 4 && rows is >= 28 and <= 33 && error < 45,
            $"{status} Statusmeldungen, {rows} Zeilen, mittlerer Fehler {error:0.0} von 255");
    }
}
