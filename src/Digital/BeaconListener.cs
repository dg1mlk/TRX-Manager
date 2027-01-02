// Auswertung der NCDXF/IARU-Baken: Jede Bake sendet 10 s lang ihr Rufzeichen in CW (22 WpM),
// danach vier Striche von je 1 s mit 100 W, 10 W, 1 W und 0,1 W. Aus dem Audio eines Zeitschlitzes
// wird der CW-Ton gesucht, das Rufzeichen dekodiert und gezählt, wie viele Leistungsstufen hörbar waren.
// Nur Empfang – der COM-Port wird nicht berührt, gelesen wird über SharedAudioInput.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ft991aBackup.Digital;

/// <summary>Ergebnis eines Bakenschlitzes.</summary>
internal sealed class BeaconHearing
{
    public string Decoded = "";      // dekodierter Text (kann unvollständig sein)
    public int Dashes;               // hörbare Striche: 1 = nur 100 W … 4 = bis 0,1 W, 0 = nichts
    public double SnrDb;             // Ton über Rauschen, dB
    public double ToneHz;
    public DateTime SlotUtc;
    public int Band;                 // Index der Bakenfrequenz, auf der gehört wurde
    public bool Expected;            // die Bake des Sendeplans wurde erkannt
    public bool Partial;             // nur ein Teil ihres Rufzeichens, aber ein Leistungsstrich an der richtigen Stelle
    public bool NoAudio;             // nur Stille vom Gerät (z. B. Rauschsperre zu), also keine Aussage
    public bool Heard => Dashes > 0 || Decoded.Length > 0;
}

internal static class BeaconAnalyzer
{
    private const int Rate = 8000;   // intern auf 8 kHz heruntergerechnet
    private const int Hop = 80;      // 10 ms

    /// <summary>Audio eines 10-s-Schlitzes auswerten (beliebige Abtastrate).</summary>
    public static BeaconHearing Analyze(IReadOnlyList<short> samples, int sampleRate, double wpm = 22)
    {
        var x = Decimate(samples, sampleRate);
        var result = new BeaconHearing();
        if (x.Length < Rate * 2) return result;

        // 1) Ton suchen: 300–1200 Hz in 10-Hz-Schritten, Leistung über 20-ms-Blöcke summiert
        double best = 0, bestHz = 700;
        for (double f = 300; f <= 1200; f += 10)
        {
            double sum = 0;
            for (int i = 0; i + 160 <= x.Length; i += 160) sum += Goertzel(x, i, 160, f);
            if (sum > best) { best = sum; bestHz = f; }
        }
        result.ToneHz = bestHz;

        // 2) Hüllkurve in 10-ms-Schritten (20-ms-Fenster)
        int n = (x.Length - 160) / Hop;
        var p = new double[n];
        for (int k = 0; k < n; k++) p[k] = Goertzel(x, k * Hop, 160, bestHz);
        var sorted = (double[])p.Clone(); Array.Sort(sorted);
        // Rauschleistung: 20-%-Wert / 0,223 = Mittelwert bei Rauschen (Exponentialverteilung); der Ton belegt oft mehr als die Hälfte des Schlitzes
        double noise = Math.Max(1e-12, sorted[n / 5] / 0.223), peak = sorted[Math.Min(n - 1, n * 98 / 100)];
        result.SnrDb = 10 * Math.Log10(peak / noise);
        if (peak < noise * 10) return result; // kein Ton (Spitze unter 10 dB über Rauschen)

        // 3) Rufzeichen: Schwelle in der Mitte (geometrisch) zwischen Rauschen und Spitze, kurz entprellt
        double thr = Math.Sqrt(noise * peak);
        var on = new bool[n];
        for (int k = 0; k < n; k++) on[k] = p[k] > thr;
        for (int k = 1; k + 1 < n; k++) if (on[k - 1] == on[k + 1] && on[k] != on[k - 1]) on[k] = on[k - 1];
        var runs = new List<(bool On, int Start, int Len)>();
        for (int k = 0; k < n;)
        {
            int s = k; while (k < n && on[k] == on[s]) k++;
            runs.Add((on[s], s, k - s));
        }
        double unit = 120.0 / wpm; // Punktlänge in 10-ms-Schritten
        int longDash = -1;
        var text = new StringBuilder();
        string code = "";
        bool started = false;
        foreach (var r in runs)
        {
            if (r.On)
            {
                if (r.Len > 60) { longDash = r.Start; break; } // ≥ 0,6 s: erster Leistungsstrich (100 W)
                code += r.Len < 2 * unit ? "." : "-";
                started = true;
            }
            else if (started && r.Len >= 2 * unit)
            {
                Flush(text, ref code);
                if (r.Len >= 5 * unit && text.Length > 0 && text[^1] != ' ') text.Append(' ');
            }
        }
        Flush(text, ref code);
        result.Decoded = text.ToString().Trim();

        // 4) Leistungsstufen: ab dem 100-W-Strich jede Sekunde mitteln; hörbar, wenn mindestens 3 dB über Rauschen
        if (longDash >= 0)
        {
            int dashes = 0, pos = longDash;
            for (int d = 0; d < 4; d++)
            {
                // Strich suchen: Fenster von 1 s, Beginn innerhalb 0–0,5 s nach dem erwarteten Ende des vorigen
                double bestMean = 0; int bestStart = pos;
                for (int s = pos; s <= pos + 50 && s + 90 < n; s += 5)
                {
                    double m = 0; for (int k = s; k < s + 90; k++) m += p[k];
                    m /= 90;
                    if (m > bestMean) { bestMean = m; bestStart = s; }
                }
                if (bestMean < noise * 2) break;
                dashes++;
                pos = bestStart + 100;
            }
            result.Dashes = dashes;
        }
        return result;
    }

    // ------------------------------------------------------------------ Suche nach der Bake des Sendeplans

    /// <summary>Mindestgüte; damit gab es in 500 erzeugten Schlitzen nur mit Rauschen keinen Fehlalarm.</summary>
    internal const double Detection = 7;
    private static readonly double[] Tempi = [21.5, 22, 22.5];

    /// <summary>
    /// Der Sendeplan sagt, welches Rufzeichen kommen muss. Gesucht wird daher das ganze Tastmuster (Rufzeichen und 100-W-Strich) auf einmal:
    /// Ton, Beginn und Tempo mit dem größten Unterschied zwischen „Taste gedrückt“ und „Pause“. So werden auch Baken gefunden,
    /// deren einzelne Zeichen im Rauschen untergehen. Nachbarn und Dauerträger fallen heraus, weil ihr Muster nicht passt.
    /// </summary>
    /// <param name="samples">Audio, das lead Sekunden vor dem Schlitz beginnt.</param>
    public static BeaconHearing Find(IReadOnlyList<short> samples, int sampleRate, string call, double lead, IEnumerable<string> others)
    {
        var x = Decimate(samples, sampleRate);
        var result = new BeaconHearing();
        int n = (x.Length - 160) / Hop;
        if (n < 800) return result;
        if (x.All(v => Math.Abs(v) < 1e-4f)) { result.NoAudio = true; return result; }

        // Beginn: bis 0,5 s zu früh (Uhr der Bake oder des PCs), bis 1,5 s zu spät (Ton über WLAN)
        int first = Math.Max(0, (int)((lead - .5) * 100)), last = (int)((lead + 1.5) * 100);
        var patterns = Tempi.Select(w => Pattern(call, w)).ToArray();
        double best = 0, bestNoise = 1;
        int bestStart = 0;
        double[]? bestSum = null;
        var bestPattern = patterns[0];
        for (double f = 300; f <= 1200; f += 20)
        {
            var p = new double[n];
            for (int k = 0; k < n; k++) p[k] = Goertzel(x, k * Hop, 160, f);
            var sorted = (double[])p.Clone(); Array.Sort(sorted);
            double noise = Math.Max(1e-12, sorted[n / 5] / .223);
            // Logarithmisch gewichtet: Knackstörungen zählen kaum mehr als ein kräftiger Ton
            var sum = new double[n + 1];
            for (int k = 0; k < n; k++) sum[k + 1] = sum[k] + Math.Log(1 + p[k] / noise);
            foreach (var pattern in patterns)
                for (int start = first; start <= last; start += 2)
                {
                    double q = Quality(sum, pattern, start);
                    if (q <= best) continue;
                    (best, bestStart, bestPattern, bestSum, bestNoise, result.ToneHz) = (q, start, pattern, sum, noise, f);
                }
        }
        if (bestSum == null || best < Detection) return result;
        double own = Contrast(bestSum, bestPattern, bestStart);
        if (own < (best > 20 ? .8 : .7)) return result;                  // fremdes CW: auch in den Pausen ist etwas zu hören
        // Ein anderes CW-Signal passt zufällig auch einmal ein wenig. Dann passt es aber nicht gerade zu dieser Bake am besten.
        foreach (var other in others)
        {
            if (other == call) continue;
            foreach (double w in Tempi)
            {
                var pattern = Pattern(other, w);
                for (int start = first; start <= last; start += 2) if (Quality(bestSum, pattern, start) >= best && Contrast(bestSum, pattern, start) >= own) return result;
            }
        }
        result.Expected = true;
        result.Decoded = call;
        int dash = Means(bestSum, bestPattern, bestStart).Dash;
        double Level(int from, int length)
        {
            int to = Math.Min(n, from + length);
            return to - from < length / 2 ? 0 : Math.Exp((bestSum[to] - bestSum[from]) / (to - from)) - 1;
        }
        result.SnrDb = 10 * Math.Log10(Math.Max(1, Level(dash + 10, 75)));
        // Leistungsstufen: Die Striche folgen im Abstand von gut einer Sekunde. Reines Rauschen ergibt hier etwa 0,8.
        result.Dashes = 1;
        int pos = dash;
        for (int d = 1; d < 4; d++)
        {
            double top = 0; int at = pos + 100;
            for (int s = pos + 98; s <= pos + 125; s += 3) { double v = Level(s + 5, 85); if (v > top) { top = v; at = s; } }
            if (top < 1.5) break;
            result.Dashes++;
            pos = at;
        }
        return result;
    }

    /// <summary>Steckt ein Stück des Rufzeichens im Text („6 E 3B“ von CS3B)? Es muss die Hälfte sein und zu keiner anderen Bake besser passen.</summary>
    internal static bool PartOf(string decoded, string call)
    {
        string text = decoded.Replace(" ", "");
        int Common(string other)
        {
            for (int length = other.Length; length > 0; length--)
                for (int i = 0; i + length <= other.Length; i++)
                    if (text.Contains(other.Substring(i, length), StringComparison.Ordinal)) return length;
            return 0;
        }
        int own = Common(call);
        return own >= 2 && own * 2 >= call.Length && BeaconSchedule.All.All(b => b.Call == call || Common(b.Call) < own);
    }

    private sealed record Keying(List<(int Start, int End)> On, List<(int Start, int End)> Off, int Dash);

    /// <summary>Tastmuster in 10-ms-Schritten ab Beginn des Rufzeichens, ohne die Flanken (das Messfenster ist 20 ms lang).</summary>
    private static Keying Pattern(string call, double wpm)
    {
        double unit = 120 / wpm, t = 0;
        var on = new List<(int, int)>(); var off = new List<(int, int)>();
        void Add(List<(int, int)> list, double length)
        {
            int a = (int)Math.Round(t), b = (int)Math.Round(t + length) - 1;
            if (b > a) list.Add((a, b));
            t += length;
        }
        foreach (string letter in CwEncoder.Morse(call).Split(' '))
        {
            for (int i = 0; i < letter.Length; i++)
            {
                Add(on, letter[i] == '-' ? 3 * unit : unit);
                Add(off, i + 1 < letter.Length ? unit : 3 * unit);
            }
        }
        return new Keying(on, off, (int)Math.Round(t));
    }

    /// <summary>1 = in allen Pausen nur Rauschen, 0 = kein Unterschied zwischen „an“ und „aus“. Hängt nicht von der Länge des Rufzeichens ab.</summary>
    private static double Contrast(double[] sum, Keying pattern, int start)
    {
        var (on, off, _, _) = Means(sum, pattern, start);
        return on < .8 ? 0 : (on - off) / (on - .6);  // .6 = Mittelwert von ln(1 + P) bei Rauschen
    }

    /// <summary>Unterschied der Mittelwerte von „an“ und „aus“ in Standardabweichungen.</summary>
    private static double Quality(double[] sum, Keying pattern, int start)
    {
        var (on, off, scale, _) = Means(sum, pattern, start);
        return (on - off) * scale;
    }

    /// <summary>Mittelwerte für „an“ (mit dem 100-W-Strich) und „aus“, dazu der Beginn des Strichs. Ohne passenden Strich lauter Nullen.</summary>
    private static (double On, double Off, double Scale, int Dash) Means(double[] sum, Keying pattern, int start)
    {
        const int length = 80;
        int n = sum.Length - 1;
        if (start + pattern.Dash + length + 10 > n) return default;
        double on = 0, off = 0; int nOn = 0, nOff = 0;
        foreach (var (a, b) in pattern.On) { on += sum[start + b] - sum[start + a]; nOn += b - a; }
        foreach (var (a, b) in pattern.Off) { off += sum[start + b] - sum[start + a]; nOff += b - a; }
        // Die Pause vor dem ersten Strich ist nicht genau festgelegt: bis 0,7 s länger als zwischen zwei Zeichen
        double dash = 0; int at = 0;
        for (int s = start + pattern.Dash; s <= start + pattern.Dash + 70 && s + length + 10 <= n; s += 10)
        {
            double v = sum[s + 10 + length] - sum[s + 10];
            if (v > dash) { dash = v; at = s; }
        }
        // Auch der Strich muss da sein, sonst ist es etwas anderes
        if (dash / length - off / nOff < .6 * (on / nOn - off / nOff)) return default;
        on += dash; nOn += length;
        // ln(1 + P) streut bei Rauschen um 0,55; benachbarte 10-ms-Werte hängen zusammen, daher zählt jeder nur zu zwei Dritteln
        return (on / nOn, off / nOff, 1 / (.55 * Math.Sqrt(1.5 / nOn + 1.5 / nOff)), at);
    }

    private static void Flush(StringBuilder text, ref string code)
    {
        if (code.Length == 0) return;
        text.Append(CwEncoder.CharOf(code) ?? '·');
        code = "";
    }

    private static float[] Decimate(IReadOnlyList<short> s, int rate)
    {
        int step = Math.Max(1, (int)Math.Round(rate / (double)Rate));
        var y = new float[s.Count / step];
        for (int i = 0; i < y.Length; i++)
        {
            double sum = 0; int b = i * step;
            for (int j = 0; j < step; j++) sum += s[b + j];
            y[i] = (float)(sum / step / 32768.0);
        }
        return y;
    }

    private static double Goertzel(float[] x, int start, int len, double f)
    {
        double w = 2 * Math.PI * f / Rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = start; i < start + len; i++) { double s0 = x[i] + c * s1 - s2; s2 = s1; s1 = s0; }
        return (s1 * s1 + s2 * s2 - c * s1 * s2) / (len * (double)len);
    }

    /// <summary>Testsignal wie eine Bake: Rufzeichen, dann vier 1-s-Striche mit je 10 dB weniger, dazu Rauschen.</summary>
    public static short[] Synthesize(string call, double noise, int rate = 48000, double tone = 700, int seed = 1)
    {
        var audio = new List<float>(CwEncoder.Audio(call, rate, tone, 22));
        audio.AddRange(new float[rate / 5]);
        foreach (var a in new[] { 1.0, 0.316, 0.1, 0.0316 })
        {
            for (int i = 0; i < rate; i++) audio.Add((float)(a * Math.Sin(2 * Math.PI * tone * i / rate)));
            audio.AddRange(new float[rate / 20]);
        }
        while (audio.Count < rate * 10) audio.Add(0);
        var rnd = new Random(seed);
        var r = new short[audio.Count];
        for (int i = 0; i < r.Length; i++)
        {
            double g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
            r[i] = (short)Math.Clamp((audio[i] * 0.5 + g * noise) * 32767, -32767, 32767);
        }
        return r;
    }
}

/// <summary>
/// Teilt den laufenden Ton in die 10-s-Schlitze des Sendeplans. Ausgewertet wird mit je gut 1 s davor und danach,
/// damit verspäteter Ton (WLAN) und eine etwas falsche Uhr nichts abschneiden.
/// </summary>
internal sealed class BeaconSlots(int rate)
{
    internal const double Lead = 1, Tail = 1.5;
    private readonly short[] ring = new short[(int)(rate * (Lead + 10 + Tail))];
    private long count;
    private long slot = long.MinValue;
    private int lastBand = -1;
    private DateTime bandSince, lastNow;

    /// <summary>Tonblock, der um now ankam; band = eingestellte Bakenfrequenz (-1 = keine). Liefert am Ende eines Schlitzes das Ergebnis.</summary>
    public BeaconHearing? Feed(short[] samples, DateTime now, int band)
    {
        // Lücke im Ton oder Sprung der Uhr: Die Lage der Töne stimmt nicht mehr, neu sammeln
        if (Math.Abs((now - lastNow).TotalSeconds) > 1) { count = 0; slot = long.MinValue; }
        lastNow = now;
        if (band != lastBand) { lastBand = band; bandSince = now; }
        foreach (short v in samples) ring[count++ % ring.Length] = v;
        long ready = (long)Math.Floor((now - DateTime.UnixEpoch).TotalSeconds - Tail) / BeaconSchedule.SlotSeconds - 1; // zuletzt vollständig angekommen
        if (slot == long.MinValue) slot = ready;
        if (ready == slot) return null;
        slot = ready;
        var start = DateTime.UnixEpoch.AddSeconds(ready * BeaconSchedule.SlotSeconds);
        // Erst werten, wenn die Frequenz höchstens 1 s nach Beginn eingestellt war und der Ton den ganzen Schlitz umfasst
        if (band < 0 || bandSince > start.AddSeconds(1) || count < rate * (10 + Tail - 1)) return null;
        int length = (int)Math.Min(count, ring.Length);
        var window = new short[ring.Length];          // fehlt vorn noch etwas, steht dort Stille
        for (int i = 0; i < length; i++) window[ring.Length - length + i] = ring[(count - length + i) % ring.Length];
        // Das Ende des Puffers ist jetzt, nicht genau die Grenze: um den Rest verschieben
        double lead = Lead - (now - start).TotalSeconds + 10 + Tail;
        string call = BeaconSchedule.OnAir(band, start.AddSeconds(1)).Call;
        var result = BeaconAnalyzer.Find(window, rate, call, lead, BeaconSchedule.All.Select(b => b.Call));
        if (!result.Expected && !result.NoAudio)
        {
            int from = (int)(Lead * rate);
            result = BeaconAnalyzer.Analyze(new ArraySegment<short>(window, from, 10 * rate), rate);
            result.Partial = result.Dashes > 0 && BeaconAnalyzer.PartOf(result.Decoded, call);
        }
        result.SlotUtc = start;
        result.Band = band;
        return result;
    }
}

/// <summary>Hört bei eingestellter Bakenfrequenz mit und meldet jeden ausgewerteten 10-s-Schlitz. Läuft nur, solange Start() aktiv ist.</summary>
internal sealed class BeaconListener
{
    /// <summary>So lange ohne Ton: „kein Ton“.</summary>
    private const int SilenceMs = 3000;
    private CancellationTokenSource? cts;
    private long lastSamples;
    private volatile int band = -1;
    public event Action<BeaconHearing>? Heard;
    public bool Running => cts != null;
    /// <summary>Läuft, aber vom Gerät kommt kein Ton an.</summary>
    public bool Silent => Running && Environment.TickCount64 - Interlocked.Read(ref lastSamples) > SilenceMs;
    public string? Problem { get; private set; }
    public AudioInputDevice? Device { get; private set; }
    /// <summary>Eingestellte Bakenfrequenz (Index), -1 = gerade keine.</summary>
    public int Band { get => band; set => band = value; }

    public void Start(AudioInputDevice? dev)
    {
        if (cts != null) return;
        Device = dev;
        Problem = null;
        if (dev == null) return;
        Interlocked.Exchange(ref lastSamples, Environment.TickCount64);
        var c = cts = new CancellationTokenSource();
        new Thread(() => Guarded(dev, c)) { IsBackground = true, Name = "Baken-Auswertung" }.Start();
    }

    public void Stop()
    {
        var c = cts; cts = null;
        if (c == null) return;
        lock (c) try { c.Cancel(); } catch (ObjectDisposedException) { } // schon von selbst zu Ende
    }

    /// <summary>Fällt der Eingang aus (USB-Kabel gezogen), endet nur die Auswertung, nicht das Programm.</summary>
    private void Guarded(AudioInputDevice dev, CancellationTokenSource session)
    {
        try { Run(dev, session.Token); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Problem = ex.Message; }
        finally { Interlocked.CompareExchange(ref cts, null, session); lock (session) session.Dispose(); }
    }

    private void Run(AudioInputDevice dev, CancellationToken token)
    {
        BeaconSlots slots = null!;
        SharedAudioInput.Read(dev, token, rate => slots = new BeaconSlots(rate), samples =>
        {
            Interlocked.Exchange(ref lastSamples, Environment.TickCount64);
            if (slots.Feed(samples, TimeSync.UtcNow.UtcDateTime, band) is { } result) Heard?.Invoke(result);
        });
    }
}
