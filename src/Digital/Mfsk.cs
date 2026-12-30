// MFSK16, MFSK32 und MFSK64 (Nino Porcino, IZ8BLY, und Murray Greenman, ZL1BPU): Sender und Empfänger, selbst geschrieben
// nach der freien Beschreibung der beiden (Technical Specification, FEC Coder, Interleaver, Varicode); Bitfolgen an fldigi
// als Gegenstelle geprüft.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

/// <summary>16 Töne, Tonabstand = Symbolrate. Bandbreite rund 16 Tonabstände.</summary>
internal sealed record MfskVariant(string Name, double Baud)
{
    internal static readonly MfskVariant[] All = [new("16", 15.625), new("32", 31.25), new("64", 62.5)];
    internal static readonly MfskVariant Default = All[0];

    internal double Bandwidth => MfskCode.Tones * Baud;
    internal static MfskVariant Find(string? name) => All.FirstOrDefault(v => v.Name == name) ?? Default;
}

/// <summary>Zeichencode, Faltungscode (Rate ½, K = 7) und Verschachtelung.</summary>
internal static class MfskCode
{
    internal const int Tones = 16, Bits = 4;
    /// <summary>Zehn schräge 4×4-Verschachteler hintereinander: Bit i des Symbols kommt 10 · i Symbole später.</summary>
    internal const int Depth = 10;
    internal const int Spread = Depth * (Bits - 1);
    private const uint First = 0x6D, Second = 0x4F;

    /// <summary>Codepaar zum Schieberegister (neuestes Bit unten): Bit 1 = erstes gesendetes, Bit 0 = zweites.</summary>
    internal static readonly byte[] Pair = Enumerable.Range(0, 128)
        .Select(r => (byte)((System.Numerics.BitOperations.PopCount((uint)r & First) & 1) << 1 | System.Numerics.BitOperations.PopCount((uint)r & Second) & 1)).ToArray();

    /// <summary>Varicode, Index = Byte. Jeder Code beginnt mit 1 und endet mit 00; „001“ kommt nur an der Grenze zweier Zeichen vor.</summary>
    internal static readonly string[] Varicode =
    [
        "11101011100", "11101100000", "11101101000", "11101101100", "11101110000", "11101110100", "11101111000", "11101111100",
        "10101000", "11110000000", "11110100000", "11110101000", "11110101100", "10101100", "11110110000", "11110110100",
        "11110111000", "11110111100", "11111000000", "11111010000", "11111010100", "11111011000", "11111011100", "11111100000",
        "11111101000", "11111101100", "11111110000", "11111110100", "11111111000", "11111111100", "100000000000", "101000000000",
        "100", "111000000", "111111100", "1011011000", "1010101000", "1010100000", "1000000000", "110111100",
        "111110100", "111110000", "1010110100", "111100000", "10100000", "111011000", "111010100", "111101000",
        "11100000", "11110000", "101000000", "101010100", "101110100", "101100000", "101101100", "110100000",
        "110000000", "110101100", "111101100", "111111000", "1011000000", "111011100", "1010111100", "111010000",
        "1010000000", "10111100", "100000000", "11010100", "11011100", "10111000", "11111000", "101010000",
        "101011000", "11000000", "110110100", "101111100", "11110100", "11101000", "11111100", "11010000",
        "11101100", "110110000", "11011000", "10110100", "10110000", "101011100", "110101000", "101101000",
        "101110000", "101111000", "110111000", "1011101000", "1011010000", "1011101100", "1011010100", "1010110000",
        "1010101100", "10100", "1100000", "111000", "110100", "1000", "1010000", "1011000",
        "110000", "11000", "10000000", "1110000", "101100", "1000000", "11100", "10000",
        "1010100", "1111000", "100000", "101000", "1100", "111100", "1101100", "1101000",
        "1110100", "1011100", "1111100", "1011011100", "1010111000", "1011100000", "1011110000", "101010000000",
        "101010100000", "101010101000", "101010101100", "101010110000", "101010110100", "101010111000", "101010111100", "101011000000",
        "101011010000", "101011010100", "101011011000", "101011011100", "101011100000", "101011101000", "101011101100", "101011110000",
        "101011110100", "101011111000", "101011111100", "101100000000", "101101000000", "101101010000", "101101010100", "101101011000",
        "101101011100", "101101100000", "101101101000", "101101101100", "101101110000", "101101110100", "101101111000", "101101111100",
        "1011110100", "1011111000", "1011111100", "1100000000", "1101000000", "1101010000", "1101010100", "1101011000",
        "1101011100", "1101100000", "1101101000", "1101101100", "1101110000", "1101110100", "1101111000", "1101111100",
        "1110000000", "1110100000", "1110101000", "1110101100", "1110110000", "1110110100", "1110111000", "1110111100",
        "1111000000", "1111010000", "1111010100", "1111011000", "1111011100", "1111100000", "1111101000", "1111101100",
        "1111110000", "1111110100", "1111111000", "1111111100", "10000000000", "10100000000", "10101000000", "10101010000",
        "10101010100", "10101011000", "10101011100", "10101100000", "10101101000", "10101101100", "10101110000", "10101110100",
        "10101111000", "10101111100", "10110000000", "10110100000", "10110101000", "10110101100", "10110110000", "10110110100",
        "10110111000", "10110111100", "10111000000", "10111010000", "10111010100", "10111011000", "10111011100", "10111100000",
        "10111101000", "10111101100", "10111110000", "10111110100", "10111111000", "10111111100", "11000000000", "11010000000",
        "11010100000", "11010101000", "11010101100", "11010110000", "11010110100", "11010111000", "11010111100", "11011000000",
        "11011010000", "11011010100", "11011011000", "11011011100", "11011100000", "11011101000", "11011101100", "11011110000",
        "11011110100", "11011111000", "11011111100", "11100000000", "11101000000", "11101010000", "11101010100", "11101011000",
    ];

    private static readonly Dictionary<string, byte> Lookup = Varicode.Select((code, value) => (code, value)).ToDictionary(p => p.code, p => (byte)p.value);
    internal static readonly int LongestCode = Varicode.Max(c => c.Length);

    internal static bool TryDecode(string code, out byte value) => Lookup.TryGetValue(code, out value);

    /// <summary>Tabelle vollständig, eindeutig und mit den nötigen Eigenschaften?</summary>
    internal static bool TableValid()
        => Varicode.Length == 256 && Lookup.Count == 256 && Varicode.All(c => c[0] == '1' && c.EndsWith("00", StringComparison.Ordinal)
            && !c.Contains("001", StringComparison.Ordinal) && c.Trim('0', '1').Length == 0) && Varicode[' '] == "100" && Varicode['e'] == "1000";
}

internal static class MfskEncoder
{
    /// <summary>Tonfolge: Vorlauf auf dem tiefsten Ton, Text, Nachlauf bis alles aus der Verschachtelung heraus ist.</summary>
    internal static List<int> Tones(string text, MfskVariant v)
    {
        var data = new StringBuilder();
        data.Append('0', 2 * Math.Max(8, (int)(v.Baud * .75)));
        data.Append(MfskCode.Varicode['\r']);
        foreach (byte b in ByteText.Encode(text)) data.Append(MfskCode.Varicode[b == '\n' ? '\r' : b]);
        data.Append(MfskCode.Varicode['\r']);
        data.Append('1');                                  // schließt das letzte Zeichen ab
        data.Append('0', 2 * (MfskCode.Spread + 32));
        if (data.Length % 2 != 0) data.Append('0');

        var symbols = new int[data.Length / 2];
        int register = 0;
        for (int k = 0; k < data.Length; k++)
        {
            register = (register << 1 | data[k] - '0') & 127;
            symbols[k / 2] = symbols[k / 2] << 2 | MfskCode.Pair[register];
        }
        var tones = new List<int>(symbols.Length);
        for (int n = 0; n < symbols.Length; n++)
        {
            int value = 0;
            for (int i = 0; i < MfskCode.Bits; i++)
            {
                int from = n - i * MfskCode.Depth;
                value = value << 1 | (from < 0 ? 0 : symbols[from] >> (MfskCode.Bits - 1 - i) & 1);
            }
            // Gray: benachbarte Töne unterscheiden sich in einem Bit
            for (int shift = value >> 1; shift > 0; shift >>= 1) value ^= shift;
            tones.Add(value);
        }
        return tones;
    }

    internal static double Seconds(string text, MfskVariant v) => Tones(text, v).Count / v.Baud;

    /// <summary>Audio (−1 … 1): immer genau ein Ton, ohne Phasensprung, gleichbleibende Amplitude.</summary>
    internal static float[] Audio(string text, int rate, double centerHz, MfskVariant v)
    {
        var tones = Tones(text, v);
        double symbol = rate / v.Baud, low = centerHz - v.Baud * (MfskCode.Tones - 1) / 2, phase = 0;
        var audio = new float[(int)(tones.Count * symbol)];
        for (int i = 0; i < audio.Length; i++)
        {
            audio[i] = (float)Math.Sin(phase);
            phase += 2 * Math.PI * (low + tones[Math.Min(tones.Count - 1, (int)(i / symbol))] * v.Baud) / rate;
            if (phase > Math.PI) phase -= 2 * Math.PI;
        }
        return audio;
    }
}

/// <summary>
/// MFSK-Empfänger: Für jede Symbollage (Achtelsymbol) und jede Ablage (Viertel Tonabstand) läuft ein eigener Viterbi-Decoder mit.
/// Gelesen wird dort, wo die empfangenen Töne am besten zum Fehlerschutzcode passen; ein eigenes Synchronisationssignal gibt es nicht.
/// </summary>
internal sealed class MfskDecoder
{
    private const int Steps = 8, States = 64;
    private const int Trace = 57;                          // so viele Codepaare später gilt ein Bit als entschieden
    private const int History = 512;                       // Codepaare je Spur
    private const int Hold = 24;                           // so lange wird ein Bit zurückgehalten, bis feststeht, ob dort noch Signal war
    private const double SearchHz = 45;

    private sealed class Track
    {
        internal readonly float[][] Symbols = Enumerable.Range(0, MfskCode.Spread + 1).Select(_ => new float[MfskCode.Bits]).ToArray();
        internal float[] Metric = new float[States], NextMetric = new float[States];
        internal ulong[] Path = new ulong[States], NextPath = new ulong[States];
        internal readonly (float A, float B)[] Soft = new (float, float)[64];
        internal readonly byte[] Bit = new byte[History];
        internal readonly float[] Fit = new float[History], Fast = new float[History], Pure = new float[History];
        internal double Good, Total = .5, FastGood, FastTotal = .5; // Anfangswert drückt die Güte, bis genug gelesen ist
        internal double Quality => Good / Total;
        internal long Pairs, Count;
    }

    private readonly ToneBank _bank;
    private readonly MfskVariant _v;
    private readonly int _search, _offsets;
    private readonly Track[] _tracks;
    private const double Open = .925, Close = .895;       // im Rauschen kommt die Güte bis 0,91, ein lesbares Signal liegt über 0,93
    private long _steps;
    private int _current = -1;
    private bool _pass;
    private long _emitted = -1;                            // Zeit des letzten ausgegebenen Codepaars in halben Symbolschritten
    private readonly StringBuilder _bits = new();
    private readonly ByteText _bytes = new();

    internal event Action<string>? TextDecoded;
    /// <summary>Abstand des Signals von der eingestellten Mitte in Hz.</summary>
    internal double OffsetHz => _current < 0 ? 0 : (_current % _offsets - _search) * _v.Baud / ToneBank.Fine;
    internal bool Locked => _current >= 0;
    internal double BestQuality { get; private set; }

    internal MfskDecoder(int rate, double centerHz, MfskVariant variant)
    {
        _v = variant;
        _search = Math.Max(4, (int)Math.Ceiling(SearchHz / variant.Baud * ToneBank.Fine));
        _offsets = 2 * _search + 1;
        _tracks = Enumerable.Range(0, Steps * _offsets).Select(_ => new Track()).ToArray();
        _bank = new ToneBank(rate, centerHz, variant.Baud, MfskCode.Tones, _search, Steps, overlap: false);
        _bank.Step += OnStep;
    }

    internal void Process(short[] samples) => _bank.Process(samples);

    private void OnStep()
    {
        int lane = (int)(_steps % Steps);
        long symbol = _steps / Steps;
        _steps++;
        for (int o = 0; o < _offsets; o++) Symbol(_tracks[lane * _offsets + o], _bank.Energy, o, symbol);
        if (lane == Steps - 1) Select();
        if (_current >= 0 && _current / _offsets == lane) Emit(_tracks[_current], lane);
    }

    private static void Symbol(Track t, double[] energy, int offset, long symbol)
    {
        int slots = t.Symbols.Length, now = (int)(symbol % slots);
        var soft = t.Symbols[now];
        double sum = 0;
        Span<double> one = stackalloc double[MfskCode.Bits];
        one.Clear();
        for (int tone = 0; tone < MfskCode.Tones; tone++)
        {
            double e = energy[tone * ToneBank.Fine + offset];
            e *= e;
            sum += e;
            int value = tone ^ tone >> 1;
            for (int i = 0; i < MfskCode.Bits; i++) if ((value >> (MfskCode.Bits - 1 - i) & 1) != 0) one[i] += e;
        }
        for (int i = 0; i < MfskCode.Bits; i++) soft[i] = sum > 0 ? (float)(1 - 2 * one[i] / sum) : 0; // positiv = 0
        float At(int i) => t.Symbols[(now + slots - (MfskCode.Bits - 1 - i) * MfskCode.Depth) % slots][i];
        Pair(t, At(0), At(1));
        Pair(t, At(2), At(3));
    }

    private static void Pair(Track t, float a, float b)
    {
        t.Soft[t.Pairs & 63] = (a, b);
        Span<float> gain = [a + b, a - b, b - a, -a - b];
        float top = float.MinValue;
        int best = 0;
        for (int s = 0; s < States; s++)
        {
            // Zustand s = letzte sechs Bits; Vorgänger unterscheiden sich im ältesten
            int low = s >> 1, high = low | 32, bit = s & 1;
            float fromLow = t.Metric[low] + gain[MfskCode.Pair[low << 1 | bit]], fromHigh = t.Metric[high] + gain[MfskCode.Pair[high << 1 | bit]];
            bool upper = fromHigh > fromLow;
            t.NextMetric[s] = upper ? fromHigh : fromLow;
            t.NextPath[s] = t.Path[upper ? high : low] << 1 | (uint)bit;
            if (t.NextMetric[s] > top) { top = t.NextMetric[s]; best = s; }
        }
        (t.Metric, t.NextMetric) = (t.NextMetric, t.Metric);
        (t.Path, t.NextPath) = (t.NextPath, t.Path);
        for (int s = 0; s < States; s++) t.Metric[s] -= top;
        t.Pairs++;
        // Entschiedenes Bit und wie gut das empfangene Codepaar dazu passt
        int register = (int)(t.Path[best] >> Trace) & 127, pair = MfskCode.Pair[register];
        var (x, y) = t.Soft[(t.Pairs - 1 - Trace) & 63];
        double fit = ((pair & 2) != 0 ? -x : x) + ((pair & 1) != 0 ? -y : y), size = Math.Abs(x) + Math.Abs(y);
        t.Good += (fit - t.Good) / 100;
        t.Total += (size - t.Total) / 100;
        t.FastGood += (fit - t.FastGood) / 20;
        t.FastTotal += (size - t.FastTotal) / 20;
        int at = (int)(t.Count++ % History);
        t.Bit[at] = (byte)(register & 1);
        t.Fit[at] = (float)(fit - .88 * size);
        t.Fast[at] = (float)(t.FastGood / t.FastTotal);
        t.Pure[at] = (float)t.FastGood;
    }

    private void Select()
    {
        // Good statt Quality: Bei starken Signalen passen auch schiefe Lagen zum Code, ihre Töne sind aber weniger rein
        int best = 0, any = 0;
        for (int k = 1; k < _tracks.Length; k++)
        {
            if (_tracks[k].Good > _tracks[best].Good) best = k;
            if (_tracks[k].Quality > _tracks[any].Quality) any = k;
        }
        BestQuality = _tracks[any].Quality;
        if (_current < 0)
        {
            if (_tracks[best].Quality < Open) best = any;
            if (_tracks[best].Quality < Open) return;
            _current = best;
            _pass = true;
            Begin(_tracks[best], best / _offsets);
            return;
        }
        if (_tracks[_current].Quality < Close && BestQuality < Close) { _current = -1; _bits.Clear(); _bytes.Reset(); return; }
        if (_tracks[best].Good > 1.02 * _tracks[_current].Good && _tracks[best].Quality > _tracks[_current].Quality - .01) _current = best;
    }

    /// <summary>Neu gefunden: rückwärts den Punkt suchen, ab dem die Spur zum Code passt, und den Text von dort nachholen.</summary>
    private void Begin(Track t, int lane)
    {
        double sum = 0, top = 0;
        long start = t.Count;
        for (long at = t.Count - 1; at >= Math.Max(0, t.Count - History + 1); at--)
        {
            sum += t.Fit[at % History];
            if (sum > top) { top = sum; start = at; }
            else if (sum < top - 6) break;
        }
        _emitted = Math.Max(_emitted, Time(start, lane) - 1);
        _bits.Clear();
        _bytes.Reset();
    }

    /// <summary>Zeit eines Codepaars in Zeitschritten; je Symbol zwei Paare.</summary>
    private static long Time(long pair, int lane) => pair * (Steps / 2) + lane;

    private void Emit(Track t, int lane)
    {
        long last = t.Count - 1 - Hold;
        // Nach dem Wechsel der Spur dort weiterlesen, wo die vorige aufgehört hat
        long next = Math.Max(Math.Max(0, t.Count - History), (_emitted + Steps / 4 - lane + Steps / 2 - 1) / (Steps / 2));
        for (; next <= last; next++)
        {
            _emitted = Time(next, lane);
            // Ende der Sendung: Kurz nach diesem Bit fällt die Güte oder die Reinheit der Töne deutlich unter die bisherige
            double fast = t.Fast[(next + Hold - 4) % History], level = Math.Max(Close, t.Quality);
            if (t.Pure[(next + Hold - 4) % History] < .6 * t.Good || (_pass ? fast < (level + .8) / 2 : fast < level - .03)) { _pass = false; _bits.Clear(); continue; }
            _pass = true;
            Bit(t.Bit[next % History]);
        }
    }

    private void Bit(byte bit)
    {
        _bits.Append((char)('0' + bit));
        int n = _bits.Length;
        if (n >= 3 && bit == 1 && _bits[n - 2] == '0' && _bits[n - 3] == '0')
        {
            string code = _bits.ToString(0, n - 1);
            _bits.Clear().Append('1');
            // Leerlauf: vor und nach Zeichen können weitere Nullen stehen
            code = code.TrimStart('0');
            if (code.Length > MfskCode.LongestCode) return;
            if (!MfskCode.TryDecode(code, out byte value)) return;
            string text = value == '\r' ? "\n" : value is (byte)'\n' or >= 32 ? _bytes.Add(value) : "";
            if (text.Length > 0) TextDecoded?.Invoke(text);
        }
        else if (n > 4 * MfskCode.LongestCode) _bits.Remove(0, n - 2 * MfskCode.LongestCode);
    }
}
