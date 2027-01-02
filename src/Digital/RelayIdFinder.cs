// Sucht im gespeicherten Empfangston die CW-Kennung eines Relais. Der CwReceiver liest laufend mit und verliert den Ton, sobald jemand
// darüber spricht. Hier wird die Kennung deshalb im Nachhinein als Ganzes gesucht, über Tonhöhe, Tempo und Lage: D, ein Buchstabe, 0,
// ein bis drei Buchstaben. Gemessen bisher nur mit erzeugten Signalen und Computersprache.
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Eine gefundene Kennung. Seconds: Lage der Null im übergebenen Ton. Ranking: alle geprüften Lesarten mit Güte, die beste zuerst.</summary>
internal sealed record RelayIdHit(string Call, double Seconds, double ToneHz, double Wpm, double Score, IReadOnlyList<(string Call, double Fit)> Ranking);

internal static class RelayIdFinder
{
    internal const int SampleRate = 8000;
    internal const double SlowestWpm = 10, FastestWpm = 45;
    /// <summary>So viel Ton muss vor und hinter der Null liegen, damit auch eine langsame Kennung ganz darin ist.</summary>
    internal const double SecondsBefore = 50 * 1.2 / SlowestWpm, SecondsAfter = 75 * 1.2 / SlowestWpm;

    private const int StepSamples = 40;                               // 5 ms
    private const double StepSeconds = StepSamples / (double)SampleRate;
    private const double LowestHz = 325, HighestHz = 2200, SpacingHz = 25;
    private const double NeedScore = .62, NeedLetter = .35;           // Güte insgesamt und je Zeichen (1 = ungestört)
    private const double UnitCost = .55;                              // sonst wächst das Rufzeichen in die Stille hinein
    private static readonly double[] Gaps = [2, 2.5, 3, 3.5, 4, 5, 6];    // Pause zwischen Zeichen in Punktlängen

    /// <summary>Morsezeichen in Punktlängen, samt den Pausen darin.</summary>
    private sealed record Letter((int Start, int End, bool On)[] Parts, int Length);
    private static readonly Dictionary<char, Letter> Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0/".ToDictionary(c => c, Build);

    private static Letter Build(char c)
    {
        var parts = new List<(int, int, bool)>();
        int at = 0;
        foreach (char e in CwEncoder.Morse(c.ToString()))
        {
            if (at > 0) parts.Add((at, ++at, false));
            int length = e == '-' ? 3 : 1;
            parts.Add((at, at + length, true));
            at += length;
        }
        return new Letter([.. parts], at);
    }

    /// <summary>
    /// Kennungen, deren Null zwischen from und to (Sekunden) beginnt, je Stelle nur die beste Lesart. audio: 8 kHz, beliebiger Pegel.
    /// listed: Rufzeichen, die auf dieser Frequenz in Frage kommen; sie werden immer mit geprüft.
    /// </summary>
    internal static List<RelayIdHit> Find(float[] audio, double from, double to, IReadOnlyCollection<string> listed, CancellationToken stop = default)
    {
        int steps = audio.Length / StepSamples;
        int first = Math.Max(0, (int)(from / StepSeconds)), last = Math.Min(steps, (int)(to / StepSeconds));
        if (last <= first) return [];
        var found = new ConcurrentBag<Candidate>();
        // Höchstens zwei Kerne, damit Ton und Anzeige daneben ungestört laufen
        Parallel.For(0, (int)((HighestHz - LowestHz) / SpacingHz) + 1, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            if (!stop.IsCancellationRequested) SearchTone(audio, steps, LowestHz + i * SpacingHz, first, last, found);
        });
        if (stop.IsCancellationRequested) return [];
        var best = new List<Candidate>();
        foreach (var c in found.OrderByDescending(c => c.Score + .3 * c.Weakest))
            if (!best.Exists(o => Math.Abs(o.Zero - c.Zero) * StepSeconds < 1.5)) best.Add(c);
        return [.. best.OrderBy(c => c.Zero).Select(c => Refine(audio, steps, c, listed))];
    }

    private sealed record Candidate(string Call, double Zero, double Hz, double Unit, double Score, double Weakest, string[] Suffixes);

    // ------------------------------------------------------------------ erste Stufe: Null suchen, davor und dahinter lesen

    /// <summary>Aufsummierter Ton hz je Rasterschritt (Schritte first bis first+count), daraus lässt sich jede Filterlänge bilden.</summary>
    private static (double[] Re, double[] Im) Mix(float[] audio, double hz, int first, int count)
    {
        var re = new double[count + 1];
        var im = new double[count + 1];
        double w = 2 * Math.PI * hz / SampleRate, c = Math.Cos(w), s = Math.Sin(w);
        for (int i = 0; i < count; i++)
        {
            int at = (first + i) * StepSamples;
            double x = Math.Cos(w * at), y = Math.Sin(w * at), a = 0, b = 0;
            for (int k = 0; k < StepSamples; k++)
            {
                a += audio[at + k] * x;
                b -= audio[at + k] * y;
                (x, y) = (x * c - y * s, x * s + y * c);
            }
            re[i + 1] = re[i] + a;
            im[i + 1] = im[i] + b;
        }
        return (re, im);
    }

    private static double[] Magnitude((double[] Re, double[] Im) mixed, int filter, int ahead)
    {
        var (re, im) = mixed;
        int n = re.Length - 1;
        var level = new double[n];
        for (int i = 0; i < n; i++)
        {
            int s = Math.Max(0, i - filter / 2), e = Math.Min(n, s + ahead);
            double a = re[e] - re[s], b = im[e] - im[s];
            level[i] = Math.Sqrt(a * a + b * b) / ((e - s) * StepSamples) * 2;
        }
        return level;
    }

    private static void SearchTone(float[] audio, int steps, double hz, int first, int last, ConcurrentBag<Candidate> found)
    {
        var mixed = Mix(audio, hz, 0, steps);
        double[] level = [], sum = [];
        int filter = 0;
        for (double wpm = FastestWpm; wpm >= SlowestWpm; wpm /= 1.05)
        {
            double unit = 1.2 / wpm / StepSeconds;
            int f = Math.Clamp((int)Math.Round(unit * .7), 4, 9);
            if (f != filter)
            {
                filter = f;
                level = Magnitude(mixed, f, f);
                sum = new double[steps + 1];
                for (int i = 0; i < steps; i++) sum[i + 1] = sum[i] + level[i];
            }
            // Anker ist die Null: fünf gleich starke Striche, dazwischen leiser
            double peak = 0;
            int peakAt = -1, end = Math.Min(last, steps - (int)(22 * unit) - 1);
            for (int t = first; t < end; t++)
            {
                double on = 0, off = 0, weakest = double.MaxValue;
                for (int k = 0; k < 5; k++)
                {
                    int s = (int)(t + 4 * k * unit + .5), e = (int)(s + 3 * unit + .5), g = (int)(s + 4 * unit + .5);
                    double dash = sum[e] - sum[s];
                    on += dash;
                    weakest = Math.Min(weakest, dash);
                    off += sum[g] - sum[e];
                }
                on /= 15 * unit;
                off /= 5 * unit;
                double contrast = on > 1e-4 && weakest / (3 * unit) >= .5 * on ? (on - off) / on : 0;
                if (contrast > .3 && (peakAt < 0 || contrast > peak)) { peak = contrast; peakAt = t; }
                if (peakAt < 0 || t - peakAt <= unit && contrast > .3) continue;
                if (Read(level, steps, peakAt, unit, hz) is { } c) found.Add(c);
                peakAt = -1;
                peak = 0;
            }
            if (peakAt >= 0 && Read(level, steps, peakAt, unit, hz) is { } rest) found.Add(rest);
        }
    }

    /// <summary>Liest um eine Null herum: rückwärts „D“ und einen Buchstaben, vorwärts ein bis drei. null = passt nicht.</summary>
    private static Candidate? Read(double[] level, int steps, int zeroAt, double unit, double hz)
    {
        // Ein FM-Relais sendet die Kennung mit festem Pegel; gemessen wird er an den fünf Strichen
        var dashes = new List<double>();
        for (int k = 0; k < 5; k++)
            for (int i = (int)(zeroAt + (4 * k + .5) * unit); i < (int)(zeroAt + (4 * k + 2.5) * unit); i++) dashes.Add(level[i]);
        dashes.Sort();
        double mark = dashes[dashes.Count / 2];
        int low = Math.Max(0, (int)(zeroAt - 45 * unit)), high = Math.Min(steps, (int)(zeroAt + 90 * unit)), n = high - low;
        var total = new double[n + 1];
        for (int i = 0; i < n; i++)
        {
            // +1 = genau der Tonpegel, −1 = still. Viel lauter ist nicht die Kennung, sondern Sprache, und sagt wenig.
            double r = level[low + i] / mark;
            double v = r < .5 ? -1 + 2.5 * Math.Max(0, r - .1) : r < 1 ? (r - .5) * 2 : r < 1.6 ? 1 : Math.Max(-.2, 1 - (r - 1.6) * 1.2);
            total[i + 1] = total[i] + Math.Clamp(v, -1, 1);
        }
        double On(double a, double b) => (total[Math.Clamp((int)(b + .5) - low, 0, n)] - total[Math.Clamp((int)(a + .5) - low, 0, n)]) / unit;

        (double Sum, double Weakest) Fit(char c, double at)
        {
            double on = 0, off = 0;
            int onUnits = 0, offUnits = 0;
            foreach (var (s, e, isOn) in Letters[c].Parts)
            {
                double v = On(at + s * unit, at + e * unit);
                if (isOn) { on += v; onUnits += e - s; } else { off -= v; offUnits += e - s; }
            }
            double weakest = on / onUnits;
            if (offUnits > 0) weakest = Math.Min(weakest, off / offUnits + .15);
            return (on + off, weakest);
        }
        double shift = Math.Max(1, unit * .2);
        (double Sum, double At, double Weakest) Best(char c, double at)
        {
            (double Sum, double At, double Weakest) best = (double.MinValue, at, 0);
            for (int j = -1; j <= 1; j++)
            {
                var (s, w) = Fit(c, at + j * shift);
                s -= .15 * Math.Abs(j);
                if (s > best.Sum) best = (s, at + j * shift, w);
            }
            return best;
        }

        int zeroUnits = Letters['0'].Length, dUnits = Letters['D'].Length;
        var zero = Best('0', zeroAt);
        if (zero.Weakest < .3) return null;

        // vor der Null
        (double Sum, double Weakest, char Letter) front = (double.MinValue, 0, ' ');
        for (char c = 'A'; c <= 'R'; c++)
        {
            int units = Letters[c].Length;
            foreach (double g in Gaps)
            {
                var a = Best(c, zero.At - (g + units) * unit);
                double gap = -On(a.At + units * unit, zero.At);
                if (a.Weakest < NeedLetter || gap / g + .15 < NeedLetter) continue;
                foreach (double h in Gaps)
                {
                    double start = a.At - (h + dUnits) * unit;
                    if (start - 3 * unit < low) continue;
                    var d = Best('D', start);
                    double gap2 = -On(d.At + dUnits * unit, a.At), lead = -On(d.At - 2.5 * unit, d.At);
                    double weakest = Math.Min(Math.Min(a.Weakest, d.Weakest), Math.Min(Math.Min(gap / g, gap2 / h), lead / 2.5) + .15);
                    double sum = a.Sum + gap + d.Sum + gap2 + lead - .6 * (Math.Abs(g - 3) + Math.Abs(h - 3)) - UnitCost * (g + h + units);
                    if (weakest >= NeedLetter && sum > front.Sum) front = (sum, weakest, c);
                }
            }
        }
        if (front.Letter == ' ') return null;

        // hinter der Null, die besten Anfänge weiterverfolgen
        var open = new List<(string Text, double Sum, double Weakest, double End, int Units)> { ("", zero.Sum, zero.Weakest, zero.At + zeroUnits * unit, zeroUnits) };
        var done = new List<(string Text, double Sum, double Weakest, int Units)>();
        for (int k = 0; k < 3; k++)
        {
            var next = new List<(string Text, double Sum, double Weakest, double End, int Units)>();
            foreach (var b in open)
                for (char c = 'A'; c <= 'Z'; c++)
                    foreach (double g in Gaps)
                    {
                        int units = Letters[c].Length;
                        var a = Best(c, b.End + g * unit);
                        double gap = -On(b.End, a.At), weakest = Math.Min(b.Weakest, Math.Min(a.Weakest, gap / g + .15));
                        if (weakest < NeedLetter) continue;
                        next.Add((b.Text + c, b.Sum + a.Sum + gap - .6 * Math.Abs(g - 3) - UnitCost * (g + units), weakest, a.At + units * unit, b.Units + units + 3));
                    }
            open = [.. next.OrderByDescending(q => q.Sum).DistinctBy(q => q.Text).Take(24)];
            foreach (var b in open)
            {
                const double tail = 5.5;              // danach muss Ruhe sein (Wortpause)
                double quiet = -On(b.End, b.End + tail * unit);
                if (quiet / tail + .2 >= NeedLetter) done.Add((b.Text, b.Sum + quiet, Math.Min(b.Weakest, quiet / tail + .2), b.Units + 5));
                // oder es geht mit „/R“ weiter, wie es z. B. SvxLink anhängt
                foreach (double g in Gaps)
                {
                    var (units, more) = (Letters['/'].Length, Letters['R'].Length);
                    var a = Best('/', b.End + g * unit);
                    var z = Best('R', a.At + (units + g) * unit);
                    double gap = -On(b.End, a.At), gap2 = -On(a.At + units * unit, z.At), weakest = Math.Min(Math.Min(b.Weakest, Math.Min(a.Weakest, z.Weakest)), Math.Min(gap, gap2) / g + .15);
                    if (weakest >= NeedLetter) done.Add((b.Text, b.Sum + a.Sum + gap + z.Sum + gap2 - .6 * Math.Abs(g - 3) - UnitCost * (2 * g + units + more), weakest, b.Units + units + more + 6));
                }
            }
        }
        if (done.Count == 0) return null;
        done.Sort((a, b) => b.Sum.CompareTo(a.Sum));
        var top = done[0];
        int inner = top.Units + Letters[front.Letter].Length + 6;
        double score = (top.Sum + front.Sum + UnitCost * (inner - zeroUnits - 5)) / (inner + dUnits + 2.5);
        double least = Math.Min(front.Weakest, top.Weakest);
        return score < NeedScore || least < NeedLetter ? null
            : new Candidate("D" + front.Letter + "0" + top.Text, zero.At, hz, unit, score, least, [.. done.Select(q => q.Text).Distinct().Take(20)]);
    }

    // ------------------------------------------------------------------ zweite Stufe: erwartete Hüllkurve jeder Lesart vergleichen

    /// <summary>Striche und Punkte des ganzen Rufzeichens in Punktlängen, dazu der Beginn der Null und die Länge.</summary>
    private static ((double Start, double End)[] Marks, double Zero, double Length) Pattern(string call, double gap)
    {
        var marks = new List<(double, double)>();
        double at = 0, zero = 0;
        foreach (char c in call)
        {
            if (c == '0') zero = at;
            foreach (var (s, e, on) in Letters[c].Parts) if (on) marks.Add((at + s, at + e));
            at += Letters[c].Length + gap;
        }
        return ([.. marks], zero, at - gap);
    }

    private static readonly string[] Ends = ["", "/R"];

    /// <summary>Ton, Tempo und Lage fein nachstellen und alle Lesarten damit vergleichen; so lassen sich B und K oder S und N unter Sprache besser trennen.</summary>
    private static RelayIdHit Refine(float[] audio, int steps, Candidate c, IReadOnlyCollection<string> listed)
    {
        int filter = Math.Clamp((int)Math.Round(c.Unit * .6), 3, 8);
        int low = Math.Max(0, (int)(c.Zero - 50 * c.Unit)), n = Math.Min(steps, (int)(c.Zero + 110 * c.Unit)) - low;

        double Mark(double[] level)
        {
            var v = new List<double>();
            for (int k = 0; k < 5; k++)
                for (int i = (int)(c.Zero + (4 * k + .5) * c.Unit) - low; i < (int)(c.Zero + (4 * k + 2.5) * c.Unit) - low; i++)
                    if (i >= 0 && i < n) v.Add(level[i]);
            v.Sort();
            return v.Count == 0 ? 1 : v[v.Count / 2];
        }
        double Fit(double[] level, double mark, ((double Start, double End)[] Marks, double Zero, double Length) p, double unit, double zero)
        {
            double begin = zero - p.Zero * unit - low, sum = 0;
            int from = Math.Max(0, (int)(begin - 3 * unit)), to = Math.Min(n, (int)(begin + (p.Length + 6) * unit)), j = 0;
            for (int i = from; i < to; i++)
            {
                double a = i - filter / 2, b = a + filter, on = 0;
                while (j < p.Marks.Length && begin + p.Marks[j].End * unit < a) j++;
                for (int k = j; k < p.Marks.Length && begin + p.Marks[k].Start * unit < b; k++)
                    on += Math.Max(0, Math.Min(b, begin + p.Marks[k].End * unit) - Math.Max(a, begin + p.Marks[k].Start * unit));
                double d = level[i] / mark - on / filter;
                sum += .1 - Math.Min(.45, d * d);
            }
            return sum / unit;
        }

        (double Fit, double Unit, double Zero, double Hz, double[] Level, double Mark, double Gap) best = (double.MinValue, 0, 0, 0, [], 1, 3);
        for (double offset = -12; offset <= 12; offset += 6)
        {
            var level = Magnitude(Mix(audio, c.Hz + offset, low, n), filter, filter);
            double mark = Mark(level);
            // Manche Kennungsgeber lassen zwischen den Zeichen mehr oder weniger Platz als drei Punktlängen
            foreach (double gap in Gaps)
                foreach (string end in Ends)
                {
                    var first = Pattern(c.Call + end, gap);
                    for (int a = -6; a <= 6; a++)
                        for (int b = -4; b <= 4; b++)
                        {
                            double unit = c.Unit * (1 + a * .01), zero = c.Zero + b * c.Unit * .12, fit = Fit(level, mark, first, unit, zero);
                            if (fit > best.Fit) best = (fit, unit, zero, c.Hz + offset, level, mark, gap);
                        }
                }
        }
        var calls = new HashSet<string>(listed.Where(Readable));
        for (char l = 'A'; l <= 'R'; l++) foreach (string s in c.Suffixes) calls.Add("D" + l + "0" + s);
        var ranking = calls.Select(call =>
        {
            double fit = double.MinValue;
            foreach (var p in Ends.Select(end => Pattern(call + end, best.Gap))) for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++) fit = Math.Max(fit, Fit(best.Level, best.Mark, p, best.Unit * (1 + a * .01), best.Zero + b * best.Unit * .12));
            return (Call: call, Fit: fit);
        }).OrderByDescending(r => r.Fit).ThenBy(r => r.Call, StringComparer.Ordinal).ToList();
        return new RelayIdHit(ranking[0].Call, c.Zero * StepSeconds, best.Hz, 1.2 / best.Unit / StepSeconds, c.Score, ranking);
    }

    /// <summary>Rufzeichen, nach denen gesucht werden kann: D, Buchstabe A–R, 0, ein bis drei Buchstaben.</summary>
    internal static bool Readable(string call) =>
        call.Length is >= 4 and <= 6 && call[0] == 'D' && call[1] is >= 'A' and <= 'R' && call[2] == '0' && call.Skip(3).All(c => c is >= 'A' and <= 'Z');
}
