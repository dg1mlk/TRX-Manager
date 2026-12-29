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
    private (short[] Pcm, int Rate) playing = ([], 0);

    /// <summary>Durchgang vorbereitet, wartend oder sendend.</summary>
    internal bool Active { get { lock (gate) return running is not null; } }

    /// <summary>Zeiten des laufenden Durchgangs für die Anzeige, null = nichts läuft.</summary>
    internal TxTiming? Timing { get { lock (gate) return timing; } }

    /// <summary>Der Ton, der zu dieser Zeit zum Gerät geht (nach Pegel): die letzten count Abtastwerte; null = es wird nicht gesendet.</summary>
    internal (short[] Samples, int Rate)? AudioAt(DateTimeOffset now, int count)
    {
        TxTiming? t;
        (short[] Pcm, int Rate) p;
        lock (gate) { t = timing; p = playing; }
        if (t is not { Start: { } start, End: not null, Stopping: false } || p.Rate == 0) return null;
        long end = (long)((now - start).TotalSeconds * p.Rate);
        var part = new short[count]; // vor und nach dem Ton: Stille
        long from = Math.Max(0, end - count), to = Math.Min(end, p.Pcm.Length);
        if (to > from) Array.Copy(p.Pcm, from, part, from - (end - count), to - from);
        return (part, p.Rate);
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

    /// <summary>Einen Durchgang senden. parity: 0/1 = nur gerade/ungerade Takte (FT8, FT4), sonst der nächste.</summary>
    internal async Task<TxResult> SendAsync(TxSignal signal, AudioOutputDevice device, double level, int parity = -1)
    {
        var cancel = new CancellationTokenSource();
        lock (gate)
        {
            if (running is not null) return new TxResult { Error = L.T("Es wird bereits gesendet.") };
            running = cancel;
            timing = new TxTiming(TimeSync.UtcNow, null);
        }
        try { return await Task.Run(() => RunAsync(signal, device, level, parity, cancel.Token)).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new TxResult(); }
        catch (Exception ex) { return new TxResult { Error = ex.Message }; }
        finally { lock (gate) { running = null; timing = null; playing = ([], 0); } cancel.Dispose(); }
    }

    /// <summary>Beginn des Tons, wenn jetzt gesendet würde (FT8, FT4, WSPR).</summary>
    internal static DateTimeOffset NextStart(TxSignal signal, DateTimeOffset now, int parity) => TxSignal.NextStart(now, signal.Period, signal.StartOffset, parity,
        signal.MaxLateSeconds > 0 ? LatePrepareSeconds - signal.MaxLateSeconds : PrepareSeconds);

    private async Task<TxResult> RunAsync(TxSignal signal, AudioOutputDevice device, double level, int parity, CancellationToken cancel)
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
        short[] pcm = [];
        bool missed = false;
        var keyed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new TxJob
        {
            Name = signal.Mode == "TUNE" ? L.T("Pegelton") : signal.Mode,
            LowHz = signal.LowHz, HighHz = signal.HighHz, UsbOnly = signal.UsbOnly, NetworkAudio = device.Id == TxAudioOutput.NetworkDevice.Id, CwToneHz = signal.CwToneHz,
            Keyed = () => keyed.TrySetResult(),
            Prepare = lsb =>
            {
                // Vorbereitung hat zu lange gedauert: gar nicht erst tasten
                if (start is { } planned && signal.MaxLateSeconds > 0 && (TimeSync.UtcNow - planned).TotalSeconds + sink.LatencySeconds > signal.MaxLateSeconds) { missed = true; return 0; }
                pcm = TxSignal.ToPcm(signal.Render(sink.SampleRate, lsb), sink.SampleRate, level);
                return pcm.Length == 0 ? 0 : pcm.Length / (double)sink.SampleRate + MarginSeconds;
            }
        };
        if (start is { } at)
            job.KeyAtUtc = at.UtcDateTime.AddSeconds(-TimeSync.CorrectionSeconds - sink.LatencySeconds - KeyLeadSeconds);

        using var stopAudio = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var abort = cancel.Register(job.Release);
        var completion = transmit(job);
        string? audioError = null;
        if (await Task.WhenAny(keyed.Task, completion).ConfigureAwait(false) == keyed.Task)
        {
            // Beginn des hörbaren Tons: im Takt bzw. gleich nach dem Tasten. Bei Verspätung fehlt in FT8/FT4 der Anfang, sonst endet der Ton später
            var soonest = TimeSync.UtcNow.AddSeconds(sink.LatencySeconds + (start is null ? KeyLeadSeconds : 0));
            var begin = start is { } planned && planned > soonest ? planned : soonest;
            if (start is { } onTime && signal.MaxLateSeconds > 0 && (begin - onTime).TotalSeconds is > CutFromSeconds and var late) pcm = TxSignal.CutStart(pcm, sink.SampleRate, late);
            lock (gate) playing = (pcm, sink.SampleRate);
            lock (gate) timing = timing! with { Start = begin, End = begin.AddSeconds(pcm.Length / (double)sink.SampleRate) };
            Started?.Invoke(signal);
            var player = Task.Factory.StartNew(() =>
            {
                try
                {
                    double lead = start is { } s ? (s - TimeSync.UtcNow).TotalSeconds - sink.LatencySeconds : KeyLeadSeconds;
                    if (lead > 0 && stopAudio.Token.WaitHandle.WaitOne((int)(Math.Min(lead, 1) * 1000))) return;
                    sink.Play(pcm, stopAudio.Token);
                }
                catch (Exception ex) { audioError = ex.Message; }
                finally { job.Release(); } // Ton zu Ende oder gescheitert: sofort zurück auf Empfang
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await completion.ConfigureAwait(false);
            stopAudio.Cancel(); // Gerät ist auf Empfang (z. B. Zeitgrenze, Live gestoppt): Ton nicht weiterlaufen lassen
            await player.ConfigureAwait(false);
        }
        var result = await completion.ConfigureAwait(false);
        if (missed) result.Error ??= L.T("Nicht gesendet: Für diesen Takt war es zu spät. Bitte noch einmal „Senden“ drücken.");
        result.Error ??= audioError ?? (result.TimedOut ? L.T("Senden durch die Zeitbegrenzung beendet.") : null);
        return result;
    }
}
