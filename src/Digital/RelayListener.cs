// Hört beim FM-Empfang mit und sucht Relaiskennungen im Ton der letzten Sekunden. Der Ton bleibt im Arbeitsspeicher, wird nie gespeichert
// und beim Wechsel der Frequenz verworfen: Es sind Gespräche Dritter. Einzige Ausnahme: die Aufnahme nach einem Rufton (RelayRecording).
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Ton der letzten Sekunden mit 8 kHz. Gibt alle paar Sekunden ein Stück zum Durchsuchen heraus; jede Stelle wird genau einmal durchsucht.</summary>
internal sealed class RelayAudioBuffer
{
    internal const double Every = 4;
    private readonly float[] _ring = new float[(int)((RelayIdFinder.SecondsBefore + Every + RelayIdFinder.SecondsAfter + 1) * RelayIdFinder.SampleRate)];
    private readonly double _ratio;                   // Werte am Eingang je Wert im Speicher
    private double _sum, _due;
    private int _count;
    private long _written, _searched;

    internal RelayAudioBuffer(int inputRate) { _ratio = inputRate / (double)RelayIdFinder.SampleRate; Clear(); }

    /// <summary>Vergisst allen Ton.</summary>
    internal void Clear()
    {
        Array.Clear(_ring);
        _sum = 0;
        _count = 0;
        _due = _ratio;
        // Stille davor: So geht auch eine Kennung gleich am Anfang nicht verloren
        _written = (long)(RelayIdFinder.SecondsBefore * RelayIdFinder.SampleRate);
        _searched = _written;
    }

    internal void Add(short[] samples)
    {
        foreach (short s in samples)
        {
            _sum += s / 32768.0;
            _count++;
            if (--_due > 0) continue;
            _due += _ratio;
            _ring[_written++ % _ring.Length] = (float)(_sum / _count);
            _sum = 0;
            _count = 0;
        }
    }

    /// <summary>Nächstes Stück, wenn genug Ton da ist. Age: Alter der ersten Stelle des Stücks in Sekunden.</summary>
    internal (float[] Audio, double From, double To, double Age)? Take()
    {
        const int rate = RelayIdFinder.SampleRate;
        long end = _written - (long)(RelayIdFinder.SecondsAfter * rate);
        if (end - _searched < Every * rate) return null;
        long start = _searched - (long)(RelayIdFinder.SecondsBefore * rate), oldest = Math.Max(0, _written - _ring.Length);
        start = Math.Max(start, oldest);
        var audio = new float[_written - start];
        for (int i = 0; i < audio.Length; i++) audio[i] = _ring[(start + i) % _ring.Length];
        double from = Math.Max(0, (_searched - start) / (double)rate), to = (end - start) / (double)rate;
        _searched = end;
        return (audio, from, to, (_written - start) / (double)rate);
    }
}

/// <summary>Liest den gemeinsamen Toneingang im Hintergrund. Nur Empfang, der COM-Port wird nicht berührt.</summary>
internal sealed class RelayListener
{
    /// <summary>Ton vom Umschalten (WLAN kommt verzögert an) gehört noch zur vorigen Frequenz.</summary>
    private const double SkipSeconds = .8;

    private sealed class Session
    {
        public readonly CancellationTokenSource Stop = new();
        public required AudioInputDevice Device;
        public volatile bool Ended;
        public volatile Task? Search;
    }

    private Session? _session;
    private volatile int _generation;                 // wächst beim Verwerfen; ältere Ergebnisse zählen nicht mehr
    private volatile string[] _listed = [];
    private readonly ConcurrentQueue<(int Generation, DateTime Utc, RelayIdHit Hit)> _hits = new();

    private volatile RelayRecording? _recording;

    /// <summary>Nimmt ab jetzt zusätzlich auf; null beendet das. Anderes Abstimmen und Senden unterbrechen die Aufnahme nicht, das regelt der Aufrufer.</summary>
    public RelayRecording? Recording { get => _recording; set => _recording = value; }

    public bool Running => _session is { Ended: false };
    public AudioInputDevice? Device => _session?.Device;
    /// <summary>Relais der Liste auf dieser Frequenz, werden immer mit geprüft.</summary>
    public IReadOnlyList<string> Listed { set => _listed = [.. value]; }

    public void Start(AudioInputDevice device)
    {
        Stop();
        var session = _session = new Session { Device = device };
        new Thread(() => Run(session)) { IsBackground = true, Name = "Relaiskennung" }.Start();
    }

    public void Stop()
    {
        if (_session is { } s) lock (s) if (!s.Ended) s.Stop.Cancel();
        _session = null;
        Forget();
    }

    /// <summary>Andere Frequenz oder Senden: Ton und noch nicht abgeholte Funde verwerfen.</summary>
    public void Forget()
    {
        _generation++;
        _hits.Clear();
    }

    /// <summary>Neue Funde seit dem letzten Aufruf.</summary>
    public IEnumerable<(DateTime Utc, RelayIdHit Hit)> Take()
    {
        while (_hits.TryDequeue(out var h)) if (h.Generation == _generation) yield return (h.Utc, h.Hit);
    }

    private void Run(Session session)
    {
        try
        {
            RelayAudioBuffer buffer = null!;
            int rate = 0, skip = 0, generation = _generation;
            SharedAudioInput.Read(session.Device, session.Stop.Token, r =>
            {
                rate = r;
                buffer = new RelayAudioBuffer(r);
                skip = (int)(r * SkipSeconds);
            }, samples =>
            {
                _recording?.Add(samples, rate);
                if (generation != _generation) { generation = _generation; buffer.Clear(); skip = (int)(rate * SkipSeconds); }
                if (skip > 0) { skip -= samples.Length; return; }
                buffer.Add(samples);
                // Die Suche läuft daneben, damit der Toneingang nicht wartet
                if (session.Search is { IsCompleted: false } || buffer.Take() is not { } part) return;
                var utc = DateTime.UtcNow.AddSeconds(-part.Age);
                int g = generation;
                var stop = session.Stop.Token;
                session.Search = Task.Run(() =>
                {
                    foreach (var hit in RelayIdFinder.Find(part.Audio, part.From, part.To, _listed, stop)) _hits.Enqueue((g, utc.AddSeconds(hit.Seconds), hit));
                });
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // z. B. USB-Kabel gezogen: RelayPanel versucht es später wieder
        finally { lock (session) { session.Ended = true; session.Stop.Dispose(); } }
    }
}
