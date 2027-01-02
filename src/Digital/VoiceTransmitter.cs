// Sprechen mit dem Mikrofon am PC über WLAN (Wunsch DG1MLK 2026-12-30).
#nullable enable
using System.Globalization;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>
/// Ein Durchgang mit der Taste PTT: Der Ton kommt laufend vom Mikrofon und geht erst nach dem Tasten zum Gerät. Rufzeichen, Bandgrenzen und Zeitgrenze
/// prüft wie beim Knopf „TX“ der LiveController. Kommt vom Mikrofon nichts mehr oder scheitert der Tonweg, endet das Senden.
/// </summary>
/// <param name="openLink">Tonweg zum Gerät öffnen; Fehler hier: Es wird nicht getastet. Ergebnis: einen Block von 20 ms senden.</param>
internal sealed class VoiceTransmitter(Func<TxJob, Task<TxResult>> transmit, Func<Action<short[]>> openLink)
{
    /// <summary>Nach dem Loslassen noch auf Senden bleiben, bis das Ende des letzten Worts aus dem Puffer des Geräts (300 ms) heraus ist.</summary>
    internal const double TailSeconds = 0.35;
    /// <summary>So lange darf das Mikrofon schweigen, ohne dass ein Block kommt (abgezogen).</summary>
    internal const double StallSeconds = 1.0;

    /// <summary>Rufton für Relais: Dauer, Frequenz und Pegel (−3 dBFS, unabhängig von der Verstärkung des Mikrofons; den Hub begrenzt das Gerät).</summary>
    internal const double CallSeconds = 1.5, CallHz = 1750, CallDb = -3;

    private readonly object gate = new();
    private readonly List<short> pending = new();
    private TxJob? job;
    private Action<short[]>? link;
    private bool keyed, ending;
    /// <summary>Rufton oder DTMF-Folge, die gerade statt des Mikrofons hinausgeht; null = nichts.</summary>
    private ToneClip? clip;
    private string? error;
    private long lastBlock;
    private RateConverter? converter;
    private SpeechCompressor? compressor;

    /// <summary>Durchgang angefordert, sendend oder im Nachlauf.</summary>
    internal bool Active { get { lock (gate) return job is not null; } }
    /// <summary>Das Gerät sendet.</summary>
    internal bool Keyed { get { lock (gate) return job is not null && keyed; } }

    /// <summary>Stufe, mit der das Programm diese Sendung gerade verdichtet; 0 = gar nicht.</summary>
    internal int Compressing { get { lock (gate) return job is { Ssb: true } && keyed ? VoiceProcessor.Strength : 0; } }

    /// <summary>Hinweis vom Gerät während des Sendens, z. B. keine Leistung; null = keiner.</summary>
    internal string? Notice { get; private set; }

    /// <summary>So lange geht noch der Rufton hinaus, 0 = keiner.</summary>
    internal double CallLeft { get { lock (gate) return job is null || ending || clip is not { IsDtmf: false } ? 0 : clip.SecondsLeft; } }

    /// <summary>DTMF geht gerade hinaus: Nummer des Zeichens (0 = noch keins), Anzahl und das Zeichen, das zu hören ist ('\0' = Pause). null = kein DTMF.</summary>
    internal (int Number, int Count, char Key)? DtmfNow
    {
        get { lock (gate) return job is null || ending || clip is not { IsDtmf: true } ? null : (clip.Progress.Number, clip.Progress.Count, clip.Sounding); }
    }

    /// <summary>DTMF, während PTT läuft: ersetzt so lange das Mikrofon. Weitere Zeichen hängen sich an. false = es läuft kein PTT, es endet gerade oder der Rufton ist dran.</summary>
    internal bool DtmfWhileTalking(string code, int ms)
    {
        lock (gate)
        {
            if (job is null || ending || job.ToneBurst || code.Length == 0 || clip is { IsDtmf: false }) return false;
            if (clip is null) clip = ToneClip.Code(code, ms, false); else clip.Append(code, ms);
            return true;
        }
    }

    /// <summary>Rufton 1750 Hz: Läuft PTT schon, ersetzt er so lange das Mikrofon, sonst ein eigener kurzer Durchgang ohne Mikrofon.</summary>
    internal bool CallWhileTalking()
    {
        lock (gate)
        {
            if (job is null || ending || job.ToneBurst) return false;
            clip = ToneClip.Call();
            return true;
        }
    }

    /// <summary>Senden bis Stop. Der Task endet immer mit einem Ergebnis, nie mit einer Ausnahme.</summary>
    /// <param name="repeaterCall">nur der Rufton, danach von selbst zurück auf Empfang</param>
    internal Task<TxResult> SendAsync(bool repeaterCall = false) => repeaterCall ? SendAsync(TxJob.RepeaterCall(), ToneClip.Call()) : SendAsync(TxJob.PcVoice(), null);

    /// <summary>Eine DTMF-Folge senden, ohne Mikrofon, danach von selbst zurück auf Empfang.</summary>
    internal Task<TxResult> SendDtmfAsync(string code, int ms)
    {
        if (code.Length == 0) return Task.FromResult(new TxResult { Error = L.T("Zuerst eine DTMF-Folge eingeben.") });
        var tones = ToneClip.Code(code, ms, true);
        return SendAsync(TxJob.Dtmf(tones.SecondsLeft), tones);
    }

    private async Task<TxResult> SendAsync(TxJob next, ToneClip? tones)
    {
        TxJob mine;
        lock (gate)
        {
            if (job is not null) return new TxResult { Error = L.T("Es wird bereits gesendet.") };
            if (!TxGuard.TxEnabled) return new TxResult { Error = L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben.") };
            try { link = openLink(); }
            catch (Exception ex) { return new TxResult { Error = ex.Message }; }
            job = mine = next;
            clip = tones;
            (keyed, ending, error, converter, compressor) = (false, false, null, null, null);
            pending.Clear();
            Notice = null;
            mine.Notice = text => { lock (gate) if (job == mine) Notice = text; };
            mine.Keyed = () => { lock (gate) { if (job != mine) return; keyed = true; lastBlock = Environment.TickCount64; } if (tones != null) _ = Task.Run(() => PlayTones(mine)); };
        }
        try
        {
            var completion = transmit(mine);
            while (await Task.WhenAny(completion, Task.Delay(100)).ConfigureAwait(false) != completion)
                lock (gate)
                    if (keyed && !ending && Environment.TickCount64 - lastBlock > StallSeconds * 1000) Fail(L.T("Vom Mikrofon kommt kein Ton mehr (Gerät abgezogen?)."));
            var result = await completion.ConfigureAwait(false);
            lock (gate) result.Error ??= error;
            return result;
        }
        catch (Exception ex) { mine.Release(); return new TxResult { Error = ex.Message, WasKeyed = Keyed }; }
        finally { lock (gate) { job = null; link = null; keyed = false; clip = null; pending.Clear(); } }
    }

    /// <summary>Taste losgelassen: das letzte Wort noch hinausgehen lassen. Wurde noch nicht getastet, wird gar nicht gesendet.</summary>
    internal void Finish()
    {
        TxJob mine;
        lock (gate)
        {
            if (job is null || ending) return;
            mine = job;
            if (!keyed) { mine.Release(); return; }
            ending = true;
            if (pending.Count > 0) { pending.AddRange(new short[IcomNetCivPort.TxBlock - pending.Count]); Flush(); }
        }
        _ = Task.Delay(TimeSpan.FromSeconds(TailSeconds)).ContinueWith(_ => mine.Release(), TaskScheduler.Default);
    }

    /// <summary>Sofort zurück auf Empfang (Esc, anderes Fenster, Trennung). true = es gab etwas zu beenden.</summary>
    internal bool Abort()
    {
        lock (gate)
        {
            if (job is null) return false;
            ending = true;
            job.Release();
            return true;
        }
    }

    /// <summary>Ton vom Mikrofon, schon verstärkt. Außerhalb eines Durchgangs wird er verworfen.</summary>
    internal void Feed(short[] samples, int rate)
    {
        lock (gate)
        {
            if (job is null || !keyed || ending || job.ToneBurst) return;
            lastBlock = Environment.TickCount64;
            if (converter is null || converter.From != rate) converter = new RateConverter(rate, IcomNetAudio.SampleRate);
            int from = pending.Count;
            converter.Convert(samples, pending);
            if (job.Ssb) (compressor ??= new SpeechCompressor(IcomNetAudio.SampleRate)).Process(pending, from, VoiceProcessor.Strength); // nur das Mikrofon, Rufton und DTMF ersetzen es danach
            for (int i = from; i < pending.Count && clip != null; i++) pending[i] = NextTone();
            Flush();
        }
    }

    /// <summary>Rufton oder DTMF-Folge im Takt der PC-Uhr hinausgeben, 80 ms im Voraus wie bei den digitalen Betriebsarten.</summary>
    private void PlayTones(TxJob mine)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int at = 0; ; at += IcomNetCivPort.TxBlock)
        {
            double wait = at / (double)IcomNetAudio.SampleRate - 0.08 - clock.Elapsed.TotalSeconds;
            if (wait > 0) Thread.Sleep((int)Math.Ceiling(wait * 1000));
            lock (gate)
            {
                if (job != mine || !keyed || ending) return;
                if (clip == null) break;
                lastBlock = Environment.TickCount64;
                for (int i = 0; i < IcomNetCivPort.TxBlock; i++) pending.Add(NextTone());
                Flush();
            }
        }
        Thread.Sleep(80); // den Vorlauf abwarten, sonst fehlt er am Ende
        lock (gate) if (job != mine) return;
        Finish();
    }

    /// <summary>Nächster Wert des Tons; nach dem letzten ist wieder das Mikrofon dran.</summary>
    private short NextTone()
    {
        if (clip == null) return 0;
        short value = clip.Next();
        if (clip.Done) clip = null;
        return value;
    }

    private void Flush()
    {
        int at = 0;
        try
        {
            for (; pending.Count - at >= IcomNetCivPort.TxBlock; at += IcomNetCivPort.TxBlock) link!(pending.GetRange(at, IcomNetCivPort.TxBlock).ToArray());
        }
        catch (Exception ex) { Fail(ex.Message); }
        pending.RemoveRange(0, Math.Min(at, pending.Count));
    }

    private void Fail(string message)
    {
        error ??= message;
        ending = true;
        pending.Clear();
        job?.Release();
    }
}

/// <summary>Abtastrate laufend umrechnen (linear; für Sprache bis 3 kHz genügt das).</summary>
internal sealed class RateConverter(int from, int to)
{
    private double position;
    private short last;
    internal int From => from;

    internal void Convert(short[] input, List<short> output)
    {
        if (input.Length == 0) return;
        if (from == to) { output.AddRange(input); return; }
        double step = from / (double)to;
        // position zählt ab dem letzten Wert des vorigen Blocks (Stelle 0), input[0] ist Stelle 1
        for (; position < input.Length; position += step)
        {
            int i = (int)position;
            double a = i == 0 ? last : input[i - 1], b = input[i];
            output.Add((short)Math.Round(a + (b - a) * (position - i)));
        }
        position -= input.Length;
        last = input[^1];
    }
}

/// <summary>Mikrofon am PC: läuft, solange es gebraucht wird (Pegelanzeige und PTT), und liefert den verstärkten Ton.</summary>
internal sealed class PcMicrophone(Action<AudioInputDevice, CancellationToken, Action<int>, Action<short[]>> capture) : IDisposable
{
    internal PcMicrophone() : this(SharedAudioInput.Read) { }

    private CancellationTokenSource? running;
    private volatile int gain = 50;
    private readonly PeakMeter meter = new();

    /// <summary>Ende des Reglers. Ein Headset erreichte erst bei 80 bis 100 % die Marke, daher Reserve (DG1MLK 2027-01-02).</summary>
    internal const int MaxGain = 130;
    /// <summary>Verstärkung 0–130 %: 50 % lässt den Pegel, wie er ist, 100 % = +30 dB, 130 % = +48 dB, 0 = stumm. Spitzen hält <see cref="Limiter"/> auf.</summary>
    internal int Gain { get => gain; set => gain = Math.Clamp(value, 0, MaxGain); }
    internal AudioInputDevice? Device { get; private set; }
    /// <summary>Verstärkter Ton und Abtastrate, aus dem Aufnahme-Thread.</summary>
    internal event Action<short[], int>? Samples;
    /// <summary>Aufnahme ist abgebrochen (Text), aus dem Aufnahme-Thread.</summary>
    internal event Action<string>? Failed;

    internal static double Factor(int percent) => percent <= 0 ? 0 : Math.Pow(10, (percent - 50) * 0.6 / 20);
    /// <summary>Spitzenpegel in dBFS, klingt langsam ab; −∞ = Stille.</summary>
    internal double LevelDb => meter.Read();

    internal void Use(AudioInputDevice? device)
    {
        if (device == Device) return;
        running?.Cancel();
        (running, Device) = (null, device);
        meter.Clear();
        if (device is null) return;
        var stop = running = new CancellationTokenSource();
        _ = Task.Factory.StartNew(() =>
        {
            int rate = 0;
            var limiter = new Limiter();
            try
            {
                capture(device, stop.Token, r => rate = r, block =>
                {
                    if (stop.IsCancellationRequested) return;
                    var louder = limiter.Amplify(block, Factor(gain), rate);
                    meter.Add(louder, rate);
                    Samples?.Invoke(louder, rate);
                });
            }
            catch (Exception ex) { if (!stop.IsCancellationRequested) Failed?.Invoke(ex.Message); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Dispose() => Use(null);
}

/// <summary>Verstärkt und regelt laute Stellen auf −3 dBFS zurück, statt sie abzuschneiden. Darunter bleibt der Ton unverändert.</summary>
internal sealed class Limiter
{
    internal const double Ceiling = 23197; // −3 dBFS
    private const double ReleaseSeconds = 0.15;
    private double envelope;

    internal short[] Amplify(short[] block, double factor, int rate)
    {
        var louder = new short[block.Length]; // der Block gehört allen Lesern des Eingangs: nicht ändern
        double release = Math.Exp(-1 / (ReleaseSeconds * Math.Max(1, rate)));
        for (int i = 0; i < block.Length; i++)
        {
            double v = block[i] * factor;
            envelope = Math.Max(Math.Abs(v), envelope * release);
            louder[i] = (short)Math.Round(envelope > Ceiling ? v * Ceiling / envelope : v);
        }
        return louder;
    }
}

/// <summary>Zu leises Mikrofon beim Senden erkennen. In SSB entsteht ohne lauten Ton keine Leistung (Befund DG1MLK 2027-01-02: −35 dBFS, 0 W).</summary>
internal sealed class QuietMicrophone
{
    internal const int AfterMs = 4000;
    /// <summary>Darunter kommt der Hinweis; Ziel ist die Marke der Pegelanzeige. Unter SilentDb wird wohl nicht gesprochen: dann keinen Wert vorschlagen.</summary>
    internal const double QuietDb = -24, TargetDb = -12, SilentDb = -50;

    private long start;
    private double peak;
    private int gain;

    /// <summary>Regelmäßig aufrufen, solange gesendet wird. Es zählt der lauteste Ton dieser Sendung, Sprechpausen stören also nicht.</summary>
    internal string? Feed(bool keyed, double db, int gainNow, long now)
    {
        if (!keyed) { start = 0; return null; }
        if (start == 0 || gain != gainNow) (start, peak, gain) = (now, double.NegativeInfinity, gainNow); // nach dem Verstellen neu beurteilen
        peak = Math.Max(peak, db);
        return now - start < AfterMs || peak >= QuietDb ? null : Text(peak, gainNow);
    }

    internal static string Text(double peak, int gain)
    {
        if (gain == 0) return L.T("Die Verstärkung des Mikrofons steht auf 0 %.");
        if (peak < SilentDb) return L.T("Vom Mikrofon kommt fast kein Ton.");
        int better = gain + (int)Math.Ceiling((TargetDb - peak) / 0.6); // Regler: 0,6 dB je Prozent, siehe PcMicrophone.Factor
        string level = Math.Round(peak).ToString("0", CultureInfo.CurrentCulture).Replace('-', '−');
        return better <= PcMicrophone.MaxGain ? L.F("Mikrofon zu leise ({0} dBFS). Verstärkung auf etwa {1} % stellen.", level, better)
            : L.F("Mikrofon zu leise ({0} dBFS). Verstärkung auf {1} % stellen und in Windows die Eingangslautstärke erhöhen.", level, PcMicrophone.MaxGain);
    }
}

/// <summary>Spitzenpegel für die Balken: steigt sofort, fällt mit 20 dB je Sekunde. Aus beliebigen Threads.</summary>
internal sealed class PeakMeter
{
    private const double FallDbPerSecond = 20, SilentAfterMs = 500;
    private readonly object gate = new();
    private double level = double.NegativeInfinity;
    private long at;

    internal void Add(short[] block, int rate)
    {
        int peak = 0;
        foreach (var v in block) peak = Math.Max(peak, Math.Abs((int)v));
        double db = peak == 0 ? double.NegativeInfinity : 20 * Math.Log10(peak / 32768.0);
        lock (gate) { level = Math.Max(db, level - FallDbPerSecond * block.Length / Math.Max(1, rate)); at = Environment.TickCount64; }
    }

    internal double Read() { lock (gate) return Environment.TickCount64 - at > SilentAfterMs ? double.NegativeInfinity : level; }
    internal void Clear() { lock (gate) level = double.NegativeInfinity; }
}
