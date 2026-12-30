// Olivia (Pawel Jalocha, SP9VRC): Sender und Empfänger, selbst geschrieben nach der freien Beschreibung
// „The Draft Specification for the Olivia HF Transmission System“; Tonfolge an fldigi als Gegenstelle geprüft.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

/// <summary>Tonzahl und Bandbreite, z. B. 8/250. Tonabstand = Symbolrate = Bandbreite / Tonzahl.</summary>
internal sealed record OliviaVariant(int Tones, int Bandwidth)
{
    /// <summary>Angebotene Kombinationen, schmalste zuerst.</summary>
    internal static readonly OliviaVariant[] All = [new(4, 125), new(4, 250), new(8, 250), new(8, 500), new(16, 500), new(16, 1000), new(32, 1000)];
    internal static readonly OliviaVariant Default = new(8, 250);

    internal string Name => $"{Tones}/{Bandwidth}";
    internal double Spacing => Bandwidth / (double)Tones;
    /// <summary>Bits je Symbol = Zeichen je Block.</summary>
    internal int Bits => System.Numerics.BitOperations.Log2((uint)Tones);
    internal double BlockSeconds => OliviaCode.Symbols / Spacing;

    internal static OliviaVariant Find(string? name) => All.FirstOrDefault(v => v.Name == name) ?? Default;
}

/// <summary>Fehlerschutz: je Zeichen eine Walsh-Funktion aus 64 Bits, verwürfelt und schräg über die Symbole verteilt.</summary>
internal static class OliviaCode
{
    internal const int Symbols = 64;
    private const ulong Scramble = 0xE257E6D0291574EC;

    /// <summary>Verwürfelung für Symbol k beim Zeichen f des Blocks: −1 oder +1.</summary>
    internal static int Sign(int f, int k) => (Scramble >> ((k + 13 * f) & 63) & 1) != 0 ? -1 : 1;

    /// <summary>Block aus Bits Zeichen (7 Bit) → 64 Tonnummern.</summary>
    internal static int[] Encode(ReadOnlySpan<char> chars, int bits)
    {
        var tones = new int[Symbols];
        for (int f = 0; f < bits; f++)
        {
            int c = f < chars.Length ? chars[f] & 127 : 0;
            for (int k = 0; k < Symbols; k++)
            {
                // untere 6 Bits wählen die Walsh-Funktion, das siebte kehrt sie um
                bool negative = (System.Numerics.BitOperations.PopCount((uint)(c & 63 & ~k)) & 1) != 0;
                if ((c & 64) != 0) negative = !negative;
                if (Sign(f, k) < 0) negative = !negative;
                if (negative) tones[k] |= 1 << ((f + k) % bits);
            }
        }
        for (int k = 0; k < Symbols; k++) tones[k] ^= tones[k] >> 1; // Gray
        return tones;
    }

    /// <summary>Schnelle Walsh-Transformation an Ort und Stelle.</summary>
    internal static void Transform(float[] v)
    {
        for (int half = 1; half < v.Length; half *= 2)
            for (int start = 0; start < v.Length; start += 2 * half)
                for (int k = start; k < start + half; k++)
                    (v[k], v[k + half]) = (v[k] + v[k + half], v[k] - v[k + half]);
    }
}

internal static class OliviaEncoder
{
    /// <summary>Tonfolge: Einstimmtöne an beiden Rändern, Textblöcke, Schlusstöne.</summary>
    internal static List<int> Tones(string text, OliviaVariant v)
    {
        text = string.Concat(ByteText.Encode(text).Select(b => b < 128 ? ((char)b).ToString() : "\x7f" + (char)(b & 127)));
        var tones = new List<int>();
        Edges(tones, v, 4);
        for (int at = 0; at < text.Length; at += v.Bits)
            tones.AddRange(OliviaCode.Encode(text.AsSpan(at, Math.Min(v.Bits, text.Length - at)), v.Bits));
        Edges(tones, v, 2);
        return tones;
    }

    /// <summary>Tiefster und höchster Ton im Wechsel, je eine Viertelsekunde: so sind Lage und Breite zu sehen.</summary>
    private static void Edges(List<int> tones, OliviaVariant v, int count)
    {
        int length = Math.Max(2, (int)Math.Round(v.Spacing / 4));
        for (int k = 0; k < count; k++) tones.AddRange(Enumerable.Repeat(k % 2 == 0 ? 0 : v.Tones - 1, length));
    }

    internal static double Seconds(string text, OliviaVariant v) => (Tones(text, v).Count + 1) / v.Spacing;

    /// <summary>
    /// Audio (−1 … 1). Jeder Ton wird über zwei Symbole weich ein- und ausgeblendet; in der Mitte des Übergangs liegen beide Töne
    /// zufällig um ±90° versetzt, damit auch gleiche Töne nacheinander keinen reinen Dauerton ergeben.
    /// </summary>
    internal static float[] Audio(string text, int rate, double centerHz, OliviaVariant v)
    {
        var tones = Tones(text, v);
        double symbol = rate / v.Spacing, low = centerHz - v.Spacing * (v.Tones - 1) / 2;
        var audio = new float[(int)Math.Ceiling((tones.Count + 1) * symbol)];
        var random = new Random(text.Length);
        double phase = 0, previous = low;                  // Phase des vorigen Tons in der Mitte des Übergangs
        for (int n = 0; n < tones.Count; n++)
        {
            double hz = low + tones[n] * v.Spacing, start = n * symbol, middle = start + symbol / 2;
            phase += 2 * Math.PI * previous * symbol / rate + (random.Next(2) == 0 ? .5 : -.5) * Math.PI;
            phase = Math.IEEERemainder(phase, 2 * Math.PI);
            previous = hz;
            int last = Math.Min(audio.Length - 1, (int)(start + 2 * symbol));
            for (int i = (int)Math.Ceiling(start); i <= last; i++)
                audio[i] += (float)((.5 - .5 * Math.Cos(Math.PI * (i - start) / symbol)) * Math.Sin(phase + 2 * Math.PI * hz * (i - middle) / rate));
        }
        return audio;
    }
}

/// <summary>
/// Olivia-Empfänger: prüft zu jedem Zeitschritt und zu jeder Ablage im Suchbereich, wie gut die letzten 64 Symbole zu Walsh-Funktionen
/// passen. Ausgegeben wird ein Block, wenn er innerhalb einer halben Blocklänge davor und danach der beste ist und über dem Rauschen liegt.
/// </summary>
internal sealed class OliviaDecoder
{
    private const int Steps = 4;                           // Zeitschritte je Symbol
    private const int Block = OliviaCode.Symbols * Steps;
    private const double Memory = .6;                      // so stark zählt der vorige Block an derselben Stelle mit
    private const double Strong = 6;                       // besser zählt nicht mehr
    private const double SearchHz = 70;

    private readonly OliviaVariant _v;
    private readonly ToneBank _bank;
    private readonly int _search, _offsets, _bits;
    private readonly float[] _soft;                        // [Schritt im Block, Ablage, Bit]
    private readonly double[] _quality;                    // [Schritt im Block, Ablage], über die Blöcke gemittelt
    private readonly (double Quality, string Text, int Offset)[] _best = new (double, string, int)[5 * Block];
    private readonly float[] _walsh = new float[OliviaCode.Symbols];
    private readonly double[] _zero, _one;
    private readonly double _threshold, _floor;             // Güte im Rauschen: im Mittel 2,6, je mehr Zeichen im Block, desto weniger streut sie
    private long _steps, _lastOutput = -5 * Block, _next;
    private double _lastQuality;
    private bool _escape;
    private readonly ByteText _bytes = new();

    internal event Action<string>? TextDecoded;
    /// <summary>Abstand des Signals von der eingestellten Mitte in Hz (letzter ausgegebener Block).</summary>
    internal double OffsetHz { get; private set; }
    /// <summary>Güte des letzten Zeitschritts (für den Prüfstand).</summary>
    internal double BestQuality { get; private set; }

    internal OliviaDecoder(int rate, double centerHz, OliviaVariant variant, double threshold = 0)
    {
        _v = variant;
        _bits = variant.Bits;
        _search = (int)Math.Ceiling(SearchHz / variant.Spacing * ToneBank.Fine);
        _offsets = 2 * _search + 1;
        _bank = new ToneBank(rate, centerHz, variant.Spacing, variant.Tones, _search, Steps, overlap: true);
        _bank.Step += OnStep;
        _soft = new float[Block * _offsets * _bits];
        _quality = new double[Block * _offsets];
        _zero = new double[_bits];
        _one = new double[_bits];
        _threshold = threshold > 0 ? threshold : _bits switch { 2 => 4.5, 3 => 4.0, 4 => 3.6, _ => 3.45 };
        _floor = _bits switch { 2 => 3.8, 3 => 3.6, 4 => 3.5, _ => 3.4 };
    }

    internal void Process(short[] samples) => _bank.Process(samples);

    private void OnStep()
    {
        int at = (int)(_steps % Block);
        var energy = _bank.Energy;
        for (int o = 0; o < _offsets; o++) Soft(energy, o, _soft.AsSpan((at * _offsets + o) * _bits, _bits));

        double best = 0;
        int bestOffset = 0;
        for (int o = 0; o < _offsets; o++)
        {
            double now = 0;
            for (int f = 0; f < _bits; f++) now += Walsh(at, o, f).Quality;
            ref double kept = ref _quality[at * _offsets + o];
            now /= _bits;
            kept = Memory * kept + (1 - Memory) * Math.Min(now, Strong);
            // Ein guter Block davor hilft einem schwachen, ersetzt ihn aber nicht (Ende der Sendung)
            double score = Math.Max(kept, .8 * now);
            if (now < _floor) score *= .5;
            if (score <= best) continue;
            best = score;
            bestOffset = o;
        }
        BestQuality = best;
        var text = new char[_bits];
        for (int f = 0; f < _bits; f++) text[f] = Walsh(at, bestOffset, f).Char;
        _best[_steps % _best.Length] = (best, new string(text), bestOffset);
        _steps++;
        Emit();
    }

    /// <summary>Weiche Bits eines Symbols: positiv = 0.</summary>
    private void Soft(double[] energy, int offset, Span<float> bits)
    {
        Array.Clear(_zero);
        Array.Clear(_one);
        double sum = 0;
        for (int tone = 0; tone < _v.Tones; tone++)
        {
            double e = energy[tone * ToneBank.Fine + offset];
            e *= e;                                        // starke Töne stärker werten
            sum += e;
            int value = tone;
            for (int shift = tone >> 1; shift > 0; shift >>= 1) value ^= shift;
            for (int b = 0; b < _bits; b++) if ((value >> b & 1) != 0) _one[b] += e; else _zero[b] += e;
        }
        for (int b = 0; b < _bits; b++) bits[b] = sum > 0 ? (float)((_zero[b] - _one[b]) / sum) : 0;
    }

    /// <summary>Zeichen f des Blocks, der mit Schritt at endet, und wie deutlich es aus dem Rauschen ragt.</summary>
    private (char Char, double Quality) Walsh(int at, int offset, int f)
    {
        double power = 0;
        for (int k = 0, from = at + Steps; k < OliviaCode.Symbols; k++, from += Steps)
        {
            if (from >= Block) from -= Block;
            float soft = _soft[(from * _offsets + offset) * _bits + (f + k) % _bits];
            power += soft * soft;
            _walsh[k] = OliviaCode.Sign(f, k) * soft;
        }
        if (power <= 0) return ('\0', 0);
        OliviaCode.Transform(_walsh);
        int top = 0;
        for (int j = 1; j < _walsh.Length; j++) if (Math.Abs(_walsh[j]) > Math.Abs(_walsh[top])) top = j;
        bool negative = _walsh[top] < 0 != ((System.Numerics.BitOperations.PopCount((uint)top) & 1) != 0);
        // Rauschen: Summe aller Quadrate = 64 · power, ohne den Spitzenwert auf 63 Stellen verteilt
        double peak = _walsh[top] * (double)_walsh[top], noise = Math.Max((OliviaCode.Symbols * power - peak) / (OliviaCode.Symbols - 1), power * .05);
        return ((char)(top | (negative ? 64 : 0)), Math.Sqrt(peak / noise));
    }

    private void Emit()
    {
        const int half = Block / 2;
        for (; _next + half < _steps; _next++)
        {
            var it = _best[_next % _best.Length];
            long since = _next - _lastOutput;
            // Nach dem letzten Block ragt dessen zweite Hälfte noch in die folgenden Fenster und sähe wie ein schwacher Block aus
            if (it.Quality <= _threshold || since < half || since < Block - 2 * Steps && it.Quality < 1.2 * _lastQuality) continue;
            bool fresh = since > 2 * Block;
            // Ebenso vor dem ersten Block: dort einen ganzen Block vorausschauen
            int ahead = fresh ? Block - 2 * Steps : half;
            if (_next + ahead >= _steps) return;
            bool beaten = false;
            for (long s = Math.Max(0, _next - half); s <= _next + ahead && !beaten; s++) beaten = _best[s % _best.Length].Quality > it.Quality;
            if (beaten) continue;
            if (fresh) Earlier(it.Offset);
            _lastOutput = _next;
            _lastQuality = it.Quality;
            OffsetHz = (it.Offset - _search) * _v.Spacing / ToneBank.Fine;
            Output(it.Text);
        }
    }

    /// <summary>Die ersten Blöcke eines schwachen Signals nachholen: gleiche Stelle, gleiche Ablage, etwas geringere Güte genügt.</summary>
    private void Earlier(int offset)
    {
        var found = new Stack<string>();
        for (long at = _next - Block; at >= Steps && at > _lastOutput + Block / 2 && found.Count < 2; at -= Block)
        {
            var top = Enumerable.Range(-Steps, 2 * Steps + 1).Select(d => _best[(at + d) % _best.Length])
                .Where(b => Math.Abs(b.Offset - offset) <= 1).OrderByDescending(b => b.Quality).FirstOrDefault();
            if (top.Text is null || top.Quality < .7 * _threshold) break;
            found.Push(top.Text);
        }
        foreach (string text in found) Output(text);
    }

    private void Output(string block)
    {
        var text = new StringBuilder();
        foreach (char c in block)
        {
            // Bytes ab 128 kommen als 127 und Wert minus 128
            if (_escape) { _escape = false; text.Append(_bytes.Add((byte)(c | 128))); }
            else if (c == 127) _escape = true;
            else if (c is '\n' or '\r' or >= ' ') text.Append(_bytes.Add((byte)c));
        }
        if (text.Length > 0) TextDecoded?.Invoke(text.ToString());
    }
}
