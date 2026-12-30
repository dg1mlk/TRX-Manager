// Frequenzkontrolle: misst die Tonhöhe eines Normalfrequenzträgers und rechnet daraus aus, wie weit das Gerät danebenliegt.
// Nur Empfang; gelesen wird über SharedAudioInput, am Gerät wird nichts verstellt.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ft991aBackup.Digital;

internal enum CarrierState { Good, Silent, Weak, Unclear }

/// <summary>Ein Abschnitt von rund 5 s. ToneHz gilt nur bei Good.</summary>
internal readonly record struct CarrierBlock(CarrierState State, double ToneHz, double SnrDb);

/// <summary>
/// Sucht den Träger im Bereich ToneHz ± SearchHz. Die Modulation der Sender (Sekundentöne ab 440 Hz, Zeitcode bei 100 Hz) liegt
/// außerhalb. Auflösung etwa 0,3 Hz, die Lage der Spitze wird zwischen den Linien geschätzt.
/// </summary>
internal sealed class CarrierMeter
{
    internal const double SearchHz = 60;
    private const int Points = 2048, Padded = 4096;
    /// <summary>Mindestabstand über dem Rauschen je Linie. Reines Rauschen erreicht unter gut 1000 Linien etwa 9 dB.</summary>
    private const double MinSnrDb = 15;
    /// <summary>Zweite Linie weniger als so viel schwächer: getasteter Träger oder zwei Signale, nicht eindeutig.</summary>
    private const double SecondLineDb = 6;
    /// <summary>
    /// Schwächer als so viel unter dem gesamten Ton: kein Träger, sondern Reste der Rechnung. Der Tiefpass dämpft fremde Töne um rund 90 dB,
    /// in einem Ton ganz ohne Rauschen stünde selbst dieser Rest noch deutlich da.
    /// </summary>
    private const double MinLevelDb = -65;

    private readonly int step;
    private readonly double blockRate, mixStep;
    private readonly double[] filter, fir, fii, re = new double[Points], im = new double[Points];
    private readonly FtxDecoder.Transform fft = new(Padded);
    private int firPos, untilOutput, count, zeros, longestZeros, skip;
    private long sample;
    private double energy;
    private readonly int rate;

    internal CarrierMeter(int sampleRate)
    {
        rate = sampleRate;
        step = Math.Max(1, (int)Math.Round(sampleRate / 400.0));
        blockRate = sampleRate / (double)step;
        mixStep = -2 * Math.PI * StandardStations.ToneHz / sampleRate;
        filter = LowPass(12 * step, blockRate / 2 / sampleRate);
        fir = new double[filter.Length];
        fii = new double[filter.Length];
        Reset(0);
    }

    /// <summary>
    /// Tiefpass vor dem Verringern der Abtastrate (gefensterter Sinc, Blackman-Harris). Nach dem Verringern fallen Töne im Abstand von
    /// Vielfachen der Blockrate (rund 400 Hz) aufeinander: Bis SearchHz muss alles durch, ab Blockrate − SearchHz nichts mehr (über 85 dB).
    /// </summary>
    private static double[] LowPass(int taps, double cutoff)
    {
        var h = new double[taps];
        for (int i = 0; i < taps; i++)
        {
            double x = i - (taps - 1) / 2.0, w = 2 * Math.PI * i / (taps - 1);
            double sinc = x == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * x) / (Math.PI * x);
            h[i] = sinc * (0.35875 - 0.48829 * Math.Cos(w) + 0.14128 * Math.Cos(2 * w) - 0.01168 * Math.Cos(3 * w));
        }
        double sum = h.Sum();
        return h.Select(v => v / sum).ToArray();
    }

    internal double BlockSeconds => Points / blockRate;

    /// <summary>Angefangenen Abschnitt verwerfen und die nächsten Sekunden überspringen (nach dem Abstimmen steckt noch alter Ton im Puffer).</summary>
    internal void Reset(double skipSeconds)
    {
        skip = (int)(skipSeconds * rate);
        count = zeros = longestZeros = 0;
        energy = 0;
        untilOutput = filter.Length;
    }

    internal void Add(short[] samples, Action<CarrierBlock> onBlock)
    {
        foreach (short value in samples)
        {
            if (skip > 0) { skip--; continue; }
            // Verlorene WLAN-Pakete ersetzt das Programm durch Stille (genau 0)
            if (value == 0) longestZeros = Math.Max(longestZeros, ++zeros); else zeros = 0;
            energy += (double)value * value;
            double phase = mixStep * sample;
            sample = (sample + 1) % rate; // ToneHz ist ganzzahlig: nach einer Sekunde wiederholt sich die Phase
            fir[firPos] = value * Math.Cos(phase);
            fii[firPos] = value * Math.Sin(phase);
            firPos = (firPos + 1) % fir.Length;
            if (--untilOutput > 0) continue;
            untilOutput = step;
            double a = 0, b = 0;
            for (int i = 0, k = firPos; i < filter.Length; i++)
            {
                a += filter[i] * fir[k];
                b += filter[i] * fii[k];
                if (++k == fir.Length) k = 0;
            }
            re[count] = a;
            im[count] = b;
            if (++count < Points) continue;
            bool gap = longestZeros > rate / 50;
            double power = energy / ((double)Points * step);
            count = zeros = longestZeros = 0;
            energy = 0;
            onBlock(gap ? new CarrierBlock(CarrierState.Silent, 0, 0) : Analyze(power));
        }
    }

    /// <summary>power = mittlere Leistung des ganzen Tons im Abschnitt.</summary>
    private CarrierBlock Analyze(double power)
    {
        double[] x = new double[Padded], y = new double[Padded];
        for (int i = 0; i < Points; i++)
        {
            double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Points);
            x[i] = re[i] * w;
            y[i] = im[i] * w;
        }
        fft.Run(x, y);
        double hz = blockRate / Padded;
        int half = (int)(SearchHz / hz);
        var p = new double[2 * half + 1];
        for (int i = 0; i < p.Length; i++)
        {
            int k = (i - half + Padded) % Padded;
            p[i] = x[k] * x[k] + y[k] * y[k];
        }
        int best = 0;
        for (int i = 1; i < p.Length; i++) if (p[i] > p[best]) best = i;
        if (p[best] <= 0) return new CarrierBlock(CarrierState.Silent, 0, 0);
        double noise = Math.Max(1e-9, p.OrderBy(v => v).ElementAt(p.Length / 2) / Math.Log(2)); // Median → Mittelwert der Rauschleistung
        double snr = 10 * Math.Log10(p[best] / noise);
        double carrier = 8 * p[best] / ((double)Points * Points); // Leistung des Sinustons, der diese Spitze ergibt (Hann-Fenster)
        if (snr < MinSnrDb || carrier < power * Math.Pow(10, MinLevelDb / 10)) return new CarrierBlock(CarrierState.Weak, 0, snr);
        if (best == 0 || best == p.Length - 1) return new CarrierBlock(CarrierState.Unclear, 0, snr); // Träger liegt außerhalb des Suchbereichs
        int near = (int)Math.Ceiling(0.8 / hz);
        double second = 0;
        for (int i = 0; i < p.Length; i++) if (Math.Abs(i - best) >= near) second = Math.Max(second, p[i]);
        if (second > p[best] * Math.Pow(10, -SecondLineDb / 10)) return new CarrierBlock(CarrierState.Unclear, 0, snr);
        double l = Math.Log(Math.Max(1e-12, p[best - 1])), c = Math.Log(p[best]), r = Math.Log(Math.Max(1e-12, p[best + 1]));
        double bend = l - 2 * c + r, shift = bend < 0 ? Math.Clamp(0.5 * (l - r) / bend, -0.5, 0.5) : 0;
        return new CarrierBlock(CarrierState.Good, StandardStations.ToneHz + (best - half + shift) * hz, snr);
    }
}

/// <summary>
/// Mittelt die Abschnitte und rechnet in die Abweichung des Geräts um. Alte Abschnitte verfallen: Ein aktueller Wert braucht genug Abschnitte
/// aus den letzten zwei Minuten und einen guten aus den letzten Sekunden. Was danach bleibt, ist der letzte Messwert mit seiner Uhrzeit.
/// </summary>
internal sealed class FrequencyCheck
{
    /// <summary>Ab so vielen guten Abschnitten (gut 20 s) gibt es einen Wert, gemittelt wird über die letzten MaxBlocks (rund 2 Minuten).</summary>
    internal const int MinBlocks = 4, MaxBlocks = 24;
    internal static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(130), MaxPause = TimeSpan.FromSeconds(20);
    private readonly List<(CarrierBlock Block, DateTime Utc)> good = [];
    private readonly double carrierHz;

    internal FrequencyCheck(double carrierHz) { this.carrierHz = carrierHz; }

    internal int Count => good.Count;
    /// <summary>Letzter Abschnitt, auch wenn er nichts taugte.</summary>
    internal CarrierBlock? Last { get; private set; }
    internal DateTime LastUtc { get; private set; }
    /// <summary>Letzter berechneter Wert und wann er entstand; bleibt nach dem Verfallen der Abschnitte stehen, bis Clear ihn löscht.</summary>
    internal ((double Hz, double PlusMinus, double Ppm) Value, DateTime Utc)? Latest { get; private set; }

    /// <summary>Gerät verstellt oder anderer Toneingang: Nichts Bisheriges gilt mehr.</summary>
    internal void Clear()
    {
        good.Clear();
        Last = null;
        Latest = null;
    }

    internal void Add(CarrierBlock block, DateTime utc)
    {
        Last = block;
        LastUtc = utc;
        Expire(utc);
        if (block.State != CarrierState.Good) return;
        good.Add((block, utc));
        if (good.Count > MaxBlocks) good.RemoveAt(0);
        if (Average() is { } r) Latest = (r, utc);
    }

    /// <summary>Alte Abschnitte entfernen. Nach einer längeren Pause beginnt die Messung ganz neu.</summary>
    private void Expire(DateTime utc)
    {
        if (good.Count > 0 && utc - good[^1].Utc > MaxPause) good.Clear();
        good.RemoveAll(b => utc - b.Utc > MaxAge);
    }

    /// <summary>Aktueller Wert zum Zeitpunkt utc, null = keiner (zu wenige oder zu alte Abschnitte, zu unruhig).</summary>
    internal (double Hz, double PlusMinus, double Ppm)? Result(DateTime utc)
    {
        Expire(utc);
        return Average();
    }

    /// <summary>
    /// Ergebnis in Hz: positiv = das Gerät empfängt höher, als es anzeigt. In USB ist Ton = Träger − wirkliche Empfangsfrequenz; liegt sie zu
    /// hoch, ist der Ton zu tief. null = noch zu wenige gute Abschnitte oder zu unruhig.
    /// </summary>
    private (double Hz, double PlusMinus, double Ppm)? Average()
    {
        if (good.Count < MinBlocks) return null;
        double tone = Median(good.Select(b => b.Block.ToneHz));
        double spread = 1.4826 * Median(good.Select(b => Math.Abs(b.Block.ToneHz - tone)));
        if (spread > 2) return null;
        double scatter = 2 * 1.25 * spread / Math.Sqrt(good.Count);
        // Ionosphäre: rund 1 · 10⁻⁷ (1 Hz bei 10 MHz), meist unter 1 Hz (M. Lombardi, NIST, tf.boulder.nist.gov/general/pdf/3205.pdf)
        double path = Math.Max(0.3, carrierHz * 1e-7);
        const double clock = StandardStations.ToneHz * 100e-6; // Takt der Tonkarte: bis 100 ppm vom Ton, nicht von der Funkfrequenz
        double hz = StandardStations.ToneHz - tone;
        return (hz, Math.Sqrt(scatter * scatter + path * path + clock * clock), hz / carrierHz * 1e6);
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToArray();
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    // ------------------------------------------------------------ Texte

    internal static string Number(double v, string format) =>
        (v < 0 ? "−" : "+") + Math.Abs(v).ToString(format, System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>„+12,3 Hz ± 1,0 Hz   (+1,23 ppm)“</summary>
    internal static string ValueText((double Hz, double PlusMinus, double Ppm) r) =>
        Number(r.Hz, "0.0") + " Hz  ± " + r.PlusMinus.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " Hz   (" + Number(r.Ppm, "0.00") + " ppm)";

    internal static string Verdict((double Hz, double PlusMinus, double Ppm) r) =>
        Math.Abs(r.Hz) <= r.PlusMinus ? L.T("Das Gerät stimmt, soweit sich das auf Kurzwelle messen lässt.")
        : r.Hz > 0 ? L.T("Das Gerät liegt zu hoch: Es empfängt höher, als es anzeigt.")
        : L.T("Das Gerät liegt zu tief: Es empfängt tiefer, als es anzeigt.");
}

/// <summary>Liest den Empfangston und meldet Abschnitte (aus dem eigenen Thread).</summary>
internal sealed class CarrierListener
{
    private CancellationTokenSource? cts;

    /// <summary>Lauf, Abschnitt. Der Lauf unterscheidet späte Meldungen eines schon beendeten Laufs.</summary>
    public event Action<int, CarrierBlock>? Block;
    public int Run { get; private set; }
    public bool Running => cts != null && !failed;
    public string? Problem { get; private set; }
    private volatile bool failed;
    /// <summary>Für den Selbsttest.</summary>
    internal CancellationTokenSource? Source => cts;

    /// <summary>device = null: kein Eingang, das steht dann in Problem.</summary>
    public void Start(AudioInputDevice? device)
    {
        Stop();
        Problem = null;
        failed = false;
        if (device == null) { Problem = L.T("kein USB-Audio"); return; }
        var session = cts = new CancellationTokenSource();
        int run = ++Run;
        new Thread(() => Read(device, run, session)) { IsBackground = true, Name = "Frequenzkontrolle" }.Start();
    }

    public void Stop()
    {
        var c = cts;
        cts = null;
        Run++;
        if (c == null) return;
        lock (c) try { c.Cancel(); } catch (ObjectDisposedException) { } // schon von selbst zu Ende
    }

    private void Read(AudioInputDevice device, int run, CancellationTokenSource session)
    {
        var token = session.Token;
        try
        {
            CarrierMeter? meter = null;
            SharedAudioInput.Read(device, token, rate =>
            {
                meter = new CarrierMeter(rate);
                meter.Reset(1); // Ton von vor dem Umstellen steckt noch im Puffer
            }, samples => meter!.Add(samples, b => { if (!token.IsCancellationRequested) Block?.Invoke(run, b); }));
        }
        catch (Exception ex)
        {
            // Eingang weg oder Leser zu langsam: melden statt das Programm zu beenden
            lock (session)
            {
                if (token.IsCancellationRequested) return;
                Problem = ex.Message;
                failed = true;
            }
        }
        finally { lock (session) session.Dispose(); }
    }
}
