// Ablauf eines Sendedurchgangs: Tonausgabe öffnen, Takt abwarten, tasten (über den LiveController), Ton abspielen, Empfang.
#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>
/// Führt immer nur einen Durchgang aus und nur auf Anforderung, wiederholt nichts von selbst. Folgemeldungen eines FT8/FT4-Kontakts fordert <see cref="QsoRunner"/> einzeln an.
/// Reihenfolge: Erst wenn die Tonausgabe offen und das Signal fertig ist, wird getastet; endet der Ton (auch durch einen Fehler),
/// geht das Gerät sofort zurück auf Empfang. Die Zeitgrenze überwacht zusätzlich der Thread der Geräteverbindung.
/// </summary>
internal sealed class DigitalTransmitter(Func<TxJob, Task<TxResult>> transmit, Func<AudioOutputDevice, ITxAudioSink> openSink)
{
    /// <summary>Vorlauf vor dem Tasten für Betriebsart und Signalberechnung.</summary>
    private const double PrepareSeconds = 2.0;
    /// <summary>Knapper Vorlauf, wenn ein leicht verspäteter Beginn erlaubt ist (FT8, FT4).</summary>
    private const double LatePrepareSeconds = 1.0;
    /// <summary>Bis zu dieser Verspätung den Ton unverkürzt abspielen.</summary>
    private const double CutFromSeconds = 0.1;
    /// <summary>Zeit zwischen Tasten und Tonbeginn.</summary>
    private const double KeyLeadSeconds = 0.2;
    /// <summary>Reserve der Zeitgrenze über die Signaldauer hinaus.</summary>
    private const double MarginSeconds = 3;

    private readonly object gate = new();
    private CancellationTokenSource? running;
    private TxTiming? timing;
    private TxStream? playing;
    private double level;
    private bool fixedLevel;

    /// <summary>Pegel (0 … 1) des laufenden Durchgangs ändern, auch mitten im Ton. Beim Einmessen wirkungslos, dort bestimmt ihn der Prüfton.</summary>
    internal void SetLevel(double value)
    {
        lock (gate)
        {
            if (running is null || fixedLevel) return;
            level = value;
            if (playing is not null) playing.Level = value;
        }
    }

    /// <summary>Durchgang vorbereitet, wartend oder sendend.</summary>
    internal bool Active { get { lock (gate) return running is not null; } }

    /// <summary>Zeiten des laufenden Durchgangs für die Anzeige, null = nichts läuft.</summary>
    internal TxTiming? Timing { get { lock (gate) return timing; } }

    /// <summary>Der Ton, der zu dieser Zeit zum Gerät geht (nach Pegel): die letzten count Abtastwerte; null = es wird nicht gesendet.</summary>
    internal (short[] Samples, int Rate)? AudioAt(DateTimeOffset now, int count)
    {
        TxTiming? t;
        TxStream? p;
        lock (gate) { t = timing; p = playing; }
        if (t is not { Start: { } start, End: not null, Stopping: false } || p is null) return null;
        long end = (long)((now - start).TotalSeconds * p.Rate);
        return (p.Sent(end, count), p.Rate);
    }

    /// <summary>Text für die Anzeige; kommt aus beliebigem Thread.</summary>
    internal event Action<string>? StatusChanged;
    /// <summary>Das Gerät sendet jetzt; kommt aus beliebigem Thread.</summary>
    internal event Action<TxSignal>? Started;

    /// <summary>Senden bzw. Warten sofort abbrechen.</summary>
    internal void Stop()
    {
        lock (gate)
        {
            if (timing is not null) timing = timing with { Stopping = true };
            running?.Cancel();
        }
    }

    /// <summary>Einen Durchgang senden. parity: 0/1 = nur gerade/ungerade Takte (FT8, FT4), sonst der nächste. sweep: Einmessen, Pegel und Leistung bleiben.</summary>
    internal async Task<TxResult> SendAsync(TxSignal signal, AudioOutputDevice device, double level, int parity = -1, bool sweep = false, long expectedHz = 0)
    {
        var cancel = new CancellationTokenSource();
        lock (gate)
        {
            if (running is not null) return new TxResult { Error = L.T("Es wird bereits gesendet.") };
            running = cancel;
            (this.level, fixedLevel, playing) = (level, sweep, null);
            timing = new TxTiming(TimeSync.UtcNow, null);
        }
        try { return await Task.Run(() => RunAsync(signal, device, parity, expectedHz, cancel.Token)).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new TxResult(); }
        catch (Exception ex) { return new TxResult { Error = ex.Message }; }
        finally { lock (gate) { running = null; timing = null; playing = null; } cancel.Dispose(); }
    }

    /// <summary>Beginn des Tons, wenn jetzt gesendet würde (FT8, FT4, WSPR).</summary>
    internal static DateTimeOffset NextStart(TxSignal signal, DateTimeOffset now, int parity) => TxSignal.NextStart(now, signal.Period, signal.StartOffset, parity,
        signal.MaxLateSeconds > 0 ? LatePrepareSeconds - signal.MaxLateSeconds : PrepareSeconds);

    private async Task<TxResult> RunAsync(TxSignal signal, AudioOutputDevice device, int parity, long expectedHz, CancellationToken cancel)
    {
        if (!TxGuard.TxEnabled) return new TxResult { Error = L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben.") };
        DateTimeOffset? start = null;
        if (signal.Period > 0)
        {
            var next = NextStart(signal, TimeSync.UtcNow, parity);
            start = next;
            lock (gate) timing = timing! with { Start = next };
            StatusChanged?.Invoke(next <= TimeSync.UtcNow ? L.T("Senden wird vorbereitet …") : L.F("Senden vorgemerkt: {0} beginnt um {1} UTC.", signal.Mode, next.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
            var wait = next - TimeSync.UtcNow - TimeSpan.FromSeconds(PrepareSeconds);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel).ConfigureAwait(false); // Gerät bleibt bis dahin bedienbar
        }

        using var sink = openSink(device); // Fehler hier: es wird gar nicht getastet
        float[] tone = [];
        bool missed = false;
        var keyed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new TxJob
        {
            Name = signal.Mode == "TUNE" ? L.T("Pegelton") : signal.Mode,
            Picture = signal.Mode == "SSTV", LowHz = signal.LowHz, HighHz = signal.HighHz, UsbOnly = signal.UsbOnly, NetworkAudio = device.Id == TxAudioOutput.NetworkDevice.Id, CwToneHz = signal.CwToneHz, FixedPower = fixedLevel, ExpectedHz = expectedHz,
            Keyed = () => keyed.TrySetResult(),
            Prepare = lsb =>
            {
                // Vorbereitung hat zu lange gedauert: gar nicht erst tasten
                if (start is { } planned && signal.MaxLateSeconds > 0 && (TimeSync.UtcNow - planned).TotalSeconds + sink.LatencySeconds > signal.MaxLateSeconds) { missed = true; return 0; }
                tone = TxSignal.SoftEdges(signal.Render(sink.SampleRate, lsb), sink.SampleRate);
                return tone.Length == 0 ? 0 : tone.Length / (double)sink.SampleRate + MarginSeconds;
            }
        };
        if (start is { } at)
        {
            job.KeyAtUtc = at.UtcDateTime.AddSeconds(-TimeSync.CorrectionSeconds - sink.LatencySeconds - KeyLeadSeconds);
            if (signal.MaxLateSeconds > 0) job.LatestKeyUtc = at.UtcDateTime.AddSeconds(signal.MaxLateSeconds - TimeSync.CorrectionSeconds - sink.LatencySeconds);
        }

        using var stopAudio = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var abort = cancel.Register(job.Release);
        var completion = transmit(job);
        string? audioError = null;
        if (await Task.WhenAny(keyed.Task, completion).ConfigureAwait(false) == keyed.Task)
        {
            // Beginn des hörbaren Tons: im Takt bzw. gleich nach dem Tasten. Bei Verspätung fehlt in FT8/FT4 der Anfang, sonst endet der Ton später
            var soonest = TimeSync.UtcNow.AddSeconds(sink.LatencySeconds + (start is null ? KeyLeadSeconds : 0));
            var begin = start is { } planned && planned > soonest ? planned : soonest;
            if (start is { } onTime && signal.MaxLateSeconds > 0 && (begin - onTime).TotalSeconds is > CutFromSeconds and var late)
            {
                if (late > signal.MaxLateSeconds)
                {
                    // Das Gerät hat zum Umschalten zu lange gebraucht: ohne Ton zurück auf Empfang
                    job.Release();
                    var ended = await completion.ConfigureAwait(false);
                    ended.Error ??= TxJob.SlowKeyingText;
                    return ended;
                }
                tone = TxSignal.CutStart(tone, sink.SampleRate, late);
            }
            TxStream audio;
            lock (gate)
            {
                playing = audio = new TxStream(tone, sink.SampleRate, level);
                timing = timing! with { Start = begin, End = begin.AddSeconds(audio.Seconds) };
            }
            Started?.Invoke(signal);
            var player = Task.Factory.StartNew(() =>
            {
                try
                {
                    double lead = start is { } s ? (s - TimeSync.UtcNow).TotalSeconds - sink.LatencySeconds : KeyLeadSeconds;
                    if (lead > 0 && stopAudio.Token.WaitHandle.WaitOne((int)(Math.Min(lead, 1) * 1000))) return;
                    sink.Play(audio, stopAudio.Token);
                }
                catch (Exception ex) { audioError = ex.Message; }
                finally { job.Release(); } // Ton zu Ende oder gescheitert: sofort zurück auf Empfang
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await completion.ConfigureAwait(false);
            stopAudio.Cancel(); // Gerät ist auf Empfang (z. B. Zeitgrenze, Live gestoppt): Ton nicht weiterlaufen lassen
            await player.ConfigureAwait(false);
        }
        var result = await completion.ConfigureAwait(false);
        if (missed && result.Error is null) (result.Error, result.Missed) = (TxJob.TooLateText, true);
        result.Error ??= audioError ?? (result.TimedOut ? L.T("Senden durch die Zeitbegrenzung beendet.") : null);
        return result;
    }
}
