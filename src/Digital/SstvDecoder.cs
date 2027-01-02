// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für TRX-Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace Ft991aBackup.Digital;

internal sealed record SstvSettings(string Mode, int SyncToleranceHz, int FrequencyCorrectionHz, int SlantPpm);

internal sealed record SstvModeSpec(
    string Name, int VisCode, int Width, int Height, double SyncMs, SstvFamily Family,
    double ScanMs, double PorchMs = 0, double SeparatorMs = 0);

internal enum SstvFamily { Robot36, Robot72, Martin, Scottie, Pd }

internal sealed class SstvDecoder
{
    public static readonly SstvModeSpec[] Modes =
    [
        new("Robot 36", 8, 320, 240, 9, SstvFamily.Robot36, 88, 3, 4.5),
        new("Robot 72", 12, 320, 240, 9, SstvFamily.Robot72, 138, 3, 4.5),
        new("Martin M1", 44, 320, 256, 4.862, SstvFamily.Martin, 146.432, .572, .572),
        new("Martin M2", 40, 320, 256, 4.862, SstvFamily.Martin, 73.216, .572, .572),
        new("Scottie S1", 60, 320, 256, 9, SstvFamily.Scottie, 138.24, 0, 1.5),
        new("Scottie S2", 56, 320, 256, 9, SstvFamily.Scottie, 88.064, 0, 1.5),
        new("Scottie DX", 76, 320, 256, 9, SstvFamily.Scottie, 345.6, 0, 1.5),
        new("PD 120", 95, 640, 496, 20, SstvFamily.Pd, 121.6, 2.08),
        new("PD 160", 98, 512, 400, 20, SstvFamily.Pd, 195.584, 2.08),
        new("PD 180", 96, 640, 496, 20, SstvFamily.Pd, 183.04, 2.08),
        new("PD 240", 97, 640, 496, 20, SstvFamily.Pd, 244.48, 2.08)
    ];

    /// <summary>Robot: Schulter vor den Farbdifferenzen und deren Dauer.</summary>
    internal const double RobotPorchMs = 1.5, Robot36ChromaMs = 44, Robot72ChromaMs = 69;

    private const double Center = 1750;
    private const int RingSize = 1 << 17, RingMask = RingSize - 1;

    private readonly SstvSettings _settings;
    /// <summary>Von Hand gewähltes Verfahren für Bilder, deren Kopf fehlt; null = nur über den VIS-Kopf.</summary>
    private SstvModeSpec? _manual;

    // Basisband um 1750 Hz mit rund 11–12 kHz Abtastrate, dazu laufende Summen für die Frequenzmessung
    private readonly int _decimation;
    private readonly double _rate;
    private readonly double[] _taps, _inI, _inQ;
    private int _inPosition, _skip;
    private readonly double _step;
    private double _oscillator;
    private readonly double[] _re = new double[RingSize], _im = new double[RingSize];
    private readonly double[] _sumRe = new double[RingSize], _sumIm = new double[RingSize], _sumPower = new double[RingSize];
    private long _count, _nextCheck, _visBlockedUntil;

    private SstvModeSpec? _mode;
    private double _noise;               // Beitrag des Rauschens zum Phasendifferenz-Produkt je Sample
    private readonly double _noiseCorrelation;
    private double _offset;              // Ablage des Senders gegenüber der Sollfrequenz in Hz
    private bool _active, _startedByVis;
    private int _lineNumber, _group;
    private long _lastRealSync;
    private double _syncRate;            // Anteil gefundener Zeilen-Syncs in den letzten Sekunden
    private long _lostSince;             // 0 = Syncs kommen

    // Zeilenraster: Sync der Zeilengruppe k liegt bei _start + k · _period
    private double _start, _period, _priorStart, _priorPeriod;
    private readonly List<(int Group, double Time, double Weight)> _syncs = [];
    private int _missedSyncs, _jumps;

    // Zeilensuche bei fest eingestelltem Modus: Sync-Güte im Millisekundenraster
    private readonly List<double> _syncScores = [];
    private double _scoreStart;

    private double _robotParity;
    private byte[]? _robotY, _robotChroma;

    /// <summary>
    /// Im Auto-Modus: ein per VIS gestartetes Bild läuft noch. Gilt nur, solange echte Zeilen-Syncs kommen
    /// (höchstens 3 s ohne Sync) – ein abgebrochenes Bild blockiert die übrige Auto-Erkennung nicht bis zum
    /// rechnerischen Bildende.
    /// </summary>
    internal bool IsReceivingImage => _manual is null && _active && _count - _lastRealSync < _rate * 3;

    public event Action<string>? StatusChanged;
    public event Action<string, int, int>? ImageStarted;
    public event Action<int, byte[]>? LineReady;
    public event Action<string>? ModeIdentified;
    /// <summary>Genug Zeilen mit echtem Synchronimpuls: Das begonnene Bild ist kein Fehlstart (einmal je Bild).</summary>
    public event Action? ImageProven;
    private SstvProof _proof = new();

    public SstvDecoder(int sampleRate, SstvSettings settings)
    {
        _settings = settings;
        _manual = Find(settings.Mode);
        _decimation = Math.Max(1, sampleRate / 11000);
        _rate = sampleRate / (double)_decimation;

        // Linearphasiger Tiefpass ±850 Hz: lässt 1100–2300 Hz durch und verschiebt Kanten nicht
        var half = Math.Max(4, (int)Math.Round(sampleRate * .0009));
        _taps = new double[2 * half + 1];
        for (var k = -half; k <= half; k++)
        {
            var x = 2 * 850.0 * k / sampleRate;
            var sinc = k == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
            _taps[k + half] = sinc * (.54 + .46 * Math.Cos(Math.PI * k / (half + 1)));
        }
        var sum = _taps.Sum();
        for (var k = 0; k < _taps.Length; k++) _taps[k] /= sum;
        double own = 0, next = 0;
        for (var k = 0; k < _taps.Length; k++)
        {
            own += _taps[k] * _taps[k];
            if (k + _decimation < _taps.Length) next += _taps[k] * _taps[k + _decimation];
        }
        _noiseCorrelation = next / own;
        _inI = new double[_taps.Length];
        _inQ = new double[_taps.Length];
        _step = 2 * Math.PI * (Center + settings.FrequencyCorrectionHz) / sampleRate;
    }

    private static SstvModeSpec? Find(string name) => Modes.FirstOrDefault(mode => mode.Name == name);

    /// <summary>
    /// Verfahren von Hand wählen (unbekannter Name = automatisch), auch während des Empfangs. Ein VIS-Kopf hat immer Vorrang, und
    /// ein darüber begonnenes Bild läuft weiter, solange seine Zeilen ankommen. Gesucht wird auch im Ton der letzten Sekunden.
    /// </summary>
    internal void Select(string name)
    {
        var mode = Find(name);
        if (mode == _manual) return;
        _manual = mode;
        if (mode is null) return;
        if (_active && !_startedByVis && _mode != mode) { _active = false; _mode = null; }
        _syncScores.Clear();
        _scoreStart = Math.Max(1, _count - 8 * _rate);
    }

    public void Process(short[] samples)
    {
        foreach (var sample in samples)
        {
            var x = sample / 32768.0;
            _oscillator += _step;
            if (_oscillator >= 2 * Math.PI) _oscillator -= 2 * Math.PI;
            _inI[_inPosition] = x * Math.Cos(_oscillator);
            _inQ[_inPosition] = -x * Math.Sin(_oscillator);
            if (++_inPosition == _inI.Length) _inPosition = 0;
            if (++_skip < _decimation) continue;
            _skip = 0;

            double re = 1e-12, im = 0;
            var position = _inPosition;
            foreach (var tap in _taps)
            {
                re += tap * _inI[position];
                im += tap * _inQ[position];
                if (++position == _inI.Length) position = 0;
            }
            Append(re, im);
            if (_count < _nextCheck) continue;
            _nextCheck = _count + Samples(5);
            Advance();
        }
    }

    private void Append(double re, double im)
    {
        var n = (int)(_count & RingMask);
        var p = (int)((_count - 1) & RingMask);
        _re[n] = re;
        _im[n] = im;
        _sumRe[n] = _sumRe[p] + re * _re[p] + im * _im[p];
        _sumIm[n] = _sumIm[p] + im * _re[p] - re * _im[p];
        _sumPower[n] = _sumPower[p] + re * re + im * im;
        _count++;
    }

    private void Advance()
    {
        // Auch während eines Bildes: ein neuer VIS-Kopf heißt, dass das alte Bild abgebrochen wurde
        TryDetectVis();
        // Ein Bild, dessen Zeilen ausbleiben, steht der Suche nicht im Weg: Die Gegenstation kann längst mit einem neuen begonnen haben
        if (_manual is not null && (!_active || _lostSince > 0)) SearchLines(_manual);
        else { _syncScores.Clear(); _scoreStart = 0; }
        while (_active && _mode is not null && TryDecodeGroup(_mode)) { }
        // Mitten im Bild eingestiegen: Das Ende ist nicht an der Zeilenzahl zu erkennen
        if (!_active || _startedByVis || _lostSince == 0 || _count - _lostSince < EndAfterSeconds * _rate) return;
        StatusChanged?.Invoke(L.F("{0}: Signal zu Ende – warte auf das nächste Bild", _mode!.Name));
        _active = false;
        _mode = null;
    }

    /// <summary>Ohne VIS-Kopf begonnenes Bild: so lange ohne Zeilen-Syncs, dann ist es zu Ende.</summary>
    private const int EndAfterSeconds = 5;

    private int Samples(double ms) => Math.Max(1, (int)Math.Round(ms * _rate / 1000));

    /// <summary>Mittlere Frequenz im Abschnitt (Mitte und Länge in Samples), nach Leistung gewichtet.</summary>
    private double Frequency(double center, double length)
    {
        var from = center - length / 2;
        var to = from + length;
        var re = Interpolate(_sumRe, to) - Interpolate(_sumRe, from);
        var im = Interpolate(_sumIm, to) - Interpolate(_sumIm, from);
        // Rauschen zöge das Ergebnis zur Bandmitte (Kontrastverlust): seinen bekannten Beitrag abziehen
        re -= _noise * length;
        return Center + Math.Atan2(im, re) * _rate / (2 * Math.PI) - _offset;
    }

    private double Interpolate(double[] sums, double time)
    {
        time = Math.Clamp(time, Math.Max(0, _count - RingSize + 2), _count - 1.001);
        var index = (long)time;
        var fraction = time - index;
        return sums[index & RingMask] * (1 - fraction) + sums[(index + 1) & RingMask] * fraction;
    }

    /// <summary>Anteil der Leistung im Abschnitt, der auf den angegebenen Ton entfällt (0 … 1).</summary>
    private double ToneShare(double start, int count, double frequency)
    {
        var first = (long)Math.Round(start);
        if (first < 0 || first < _count - RingSize + 1 || first + count > _count) return 0;
        var angle = -2 * Math.PI * (frequency - Center) / _rate;
        double cos = Math.Cos(angle), sin = Math.Sin(angle), wr = 1, wi = 0, re = 0, im = 0, power = 1e-20;
        for (var k = 0; k < count; k++)
        {
            var n = (int)((first + k) & RingMask);
            re += _re[n] * wr - _im[n] * wi;
            im += _re[n] * wi + _im[n] * wr;
            power += _re[n] * _re[n] + _im[n] * _im[n];
            (wr, wi) = (wr * cos - wi * sin, wr * sin + wi * cos);
        }
        return (re * re + im * im) / (count * power);
    }

    private double MaximumOffset => Math.Clamp(_settings.SyncToleranceHz, 20, 150);

    /// <summary>
    /// Sucht den VIS-Kopf (Vorspann 1900 Hz, Startbit 1200 Hz, 7 Datenbits 1100/1300 Hz, Parität, Stoppbit).
    /// Der Vorspann liefert zugleich die Frequenzablage; die Bits werden über den Leistungsanteil ihrer
    /// beiden Töne entschieden und nicht über die Momentanfrequenz – das trägt auch bei starkem Rauschen.
    /// </summary>
    private void TryDetectVis()
    {
        var bit = Samples(30);
        var start = _count - Samples(300 + 12);
        if (start < Samples(260) || start < _visBlockedUntil) return;

        // Schnelle Vorprüfung mit den laufenden Summen
        var (savedOffset, savedNoise) = (_offset, _noise);
        _offset = _noise = 0;
        var leaderOffset = Frequency(start - Samples(105), Samples(190)) - 1900;
        var startFrequency = Frequency(start + bit / 2.0, bit * .7);
        (_offset, _noise) = (savedOffset, savedNoise);
        if (Math.Abs(leaderOffset) > MaximumOffset + 40 || Math.Abs(startFrequency - 1200 - leaderOffset) > 330) return;

        double bestShare = 0, offset = 0;
        for (var candidate = leaderOffset - 40; candidate <= leaderOffset + 40; candidate += 2)
        {
            var share = ToneShare(start - Samples(200), Samples(95), 1900 + candidate) +
                        ToneShare(start - Samples(105), Samples(95), 1900 + candidate);
            if (share > bestShare) { bestShare = share; offset = candidate; }
        }
        if (bestShare < .6 || Math.Abs(offset) > MaximumOffset) return;

        var bestScore = 0.0; var bestStart = 0.0; var code = -1;
        for (var shift = -9.0; shift <= 9; shift += .5)
        {
            var s = start + shift * _rate / 1000;
            var first = ToneShare(s, bit, 1200 + offset);
            var last = ToneShare(s + 9 * _rate * .03, bit, 1200 + offset);
            if (first < .25 || last < .25) continue;
            var score = first + last;
            var weakest = 1.0; var bits = 0;
            for (var k = 0; k < 8; k++)
            {
                var at = s + (k + 1) * _rate * .03;
                var one = ToneShare(at, bit, 1100 + offset);
                var zero = ToneShare(at, bit, 1300 + offset);
                if (one > zero) bits |= 1 << k;
                weakest = Math.Min(weakest, Math.Abs(one - zero));
                score += Math.Max(one, zero);
            }
            if (weakest < .12 || score <= bestScore) continue;
            (bestScore, bestStart, code) = (score, s, bits);
        }
        if (bestScore < 4.5 || (System.Numerics.BitOperations.PopCount((uint)code) & 1) != 0) return;
        // Der nächste Kopf kann frühestens nach diesem beginnen
        _visBlockedUntil = _count + Samples(300);
        var mode = Modes.FirstOrDefault(m => m.VisCode == (code & 127));
        if (mode is null) return;

        _mode = mode;
        _offset = offset;
        StatusChanged?.Invoke($"VIS {mode.VisCode}: {mode.Name}");
        ModeIdentified?.Invoke(mode.Name);
        var sync = bestStart + .3 * _rate;
        // Scottie sendet nach dem VIS einen eigenen Start-Sync; der Zeilen-Sync steht erst vor dem Rot
        if (mode.Family == SstvFamily.Scottie)
            sync += (mode.SyncMs + 2 * (mode.SeparatorMs + mode.ScanMs)) * _rate / 1000;
        _startedByVis = true;
        StartImage(mode, sync);
    }

    private void StartImage(SstvModeSpec mode, double firstSync)
    {
        _active = true;
        _mode = mode;
        _syncRate = 1;
        _lostSince = 0;
        _lineNumber = _group = 0;
        _lastRealSync = _count;
        _start = _priorStart = firstSync;
        _period = _priorPeriod = PeriodMs(mode) * _rate / 1000 * (1 + _settings.SlantPpm / 1e6);
        _syncs.Clear();
        _missedSyncs = _jumps = 0;
        _proof = new();
        _robotParity = 0;
        _robotY = _robotChroma = null;
        ImageStarted?.Invoke(mode.Name, mode.Width, mode.Height);
        StatusChanged?.Invoke(L.F("{0} erkannt – Bildempfang läuft", mode.Name));
    }

    /// <summary>
    /// Von Hand gewähltes Verfahren ohne VIS (mitten im Bild eingeschaltet): beginnt, sobald genug Zeilen-Syncs im
    /// richtigen Abstand aufeinander folgen. Die kurzen Syncs von Martin ahmt Rauschen leichter nach, daher dort mehr.
    /// </summary>
    private void SearchLines(SstvModeSpec mode)
    {
        var length = Samples(mode.SyncMs);
        var millisecond = _rate / 1000;
        var period = PeriodMs(mode) * (1 + _settings.SlantPpm / 1e6);
        var lines = mode.SyncMs < 6 ? 8 : 5;
        if (_scoreStart <= 0) _scoreStart = Math.Max(1, _count - length - 1);
        while (_scoreStart + _syncScores.Count * millisecond + length <= _count - 1)
        {
            var at0 = _scoreStart + _syncScores.Count * millisecond;
            _syncScores.Add(Math.Max(ToneShare(at0, length, 1200),
                Math.Max(ToneShare(at0, length, 1140), ToneShare(at0, length, 1260))));
            var first = _syncScores.Count - 2 - (int)Math.Ceiling((lines - 1) * period);
            if (first < 1) continue;
            double Score(int at)
            {
                double sum = 0, between = 0;
                var weak = 0;
                for (var k = 0; k < lines; k++)
                {
                    var index = (int)Math.Round(at + k * period);
                    var value = Math.Max(_syncScores[index], Math.Max(_syncScores[index - 1], _syncScores[index + 1]));
                    sum += value;
                    if (value < .25) weak++;
                    // Gegenprobe zwischen den Syncs: Ein Dauerton bei 1200 Hz ist kein Bild
                    if (k < lines - 1) between += _syncScores[(int)(at + (k + .5) * period)];
                }
                return weak > lines / 8 || between / (lines - 1) > .6 * sum / lines ? 0 : sum / lines;
            }
            var score = Score(first);
            if (score > .5)
            {
                // Auf den Höchstwert der Umgebung setzen; die Feinlage bestimmt die Sync-Messung
                var sync = _scoreStart + first * millisecond;
                double best = 0, bestTime = sync;
                for (var time = sync; time <= sync + length + 2 * millisecond; time++)
                {
                    var value = 0.0;
                    for (var k = 0; k < 3; k++) value += ToneShare(time + k * period * millisecond, length, 1200);
                    if (value > best) { best = value; bestTime = time; }
                }
                best = 0;
                for (var candidate = -MaximumOffset; candidate <= MaximumOffset; candidate += 5)
                {
                    var value = 0.0;
                    for (var k = 0; k < 3; k++)
                        value += ToneShare(bestTime + k * period * millisecond, length, 1200 + candidate);
                    if (value > best) { best = value; _offset = candidate; }
                }
                _syncScores.Clear();
                _scoreStart = 0;
                _startedByVis = false;
                StartImage(mode, bestTime);
                return;
            }
            if (_syncScores.Count > 20000)
            {
                _syncScores.RemoveRange(0, 10000);
                _scoreStart += 10000 * millisecond;
            }
        }
    }

    /// <summary>Wertet die nächste Zeilengruppe (PD: zwei Zeilen) aus, sobald sie vollständig empfangen ist.</summary>
    private bool TryDecodeGroup(SstvModeSpec mode)
    {
        var expected = _start + _group * _period;
        var scale = _rate / 1000 * _period / _priorPeriod * (1 + _settings.SlantPpm / 1e6);
        var end = mode.Family == SstvFamily.Scottie
            ? mode.SyncMs + mode.SeparatorMs + mode.ScanMs
            : PeriodMs(mode);
        var search = _syncs.Count < 5 || _missedSyncs > 8 ? 8 : 2.5;
        if (_count < expected + end * scale + 2 || _count < expected + (mode.SyncMs + search + .5) * scale) return false;

        // Nach VIS geht das Stoppbit (ebenfalls 1200 Hz) ohne Kante in den ersten Sync über: nicht messbar
        if (_group > 0 || !_startedByVis || mode.Family == SstvFamily.Scottie) MeasureSync(mode, expected, search * _rate / 1000);
        DecodeLines(mode, _start + _group * _period, scale);
        _group++;
        if (_lineNumber < mode.Height) return true;

        _active = false;
        StatusChanged?.Invoke(L.F("{0}: Bild vollständig – warte auf das nächste Bild", mode.Name));
        _mode = null;
        return false;
    }

    private void MeasureSync(SstvModeSpec mode, double expected, double search)
    {
        var length = Samples(mode.SyncMs);
        var first = (int)Math.Round(expected - search);
        var shares = new double[(int)(2 * search) + 1];
        var best = 0;
        for (var k = 0; k < shares.Length; k++)
        {
            shares[k] = ToneShare(first + k, length, 1200 + _offset);
            if (shares[k] > shares[best]) best = k;
        }
        if (shares[best] < .4 || best == 0 || best == shares.Length - 1) { _missedSyncs++; _proof.Add(false); CountSync(mode, false); return; }
        _missedSyncs = 0;
        CountSync(mode, true);
        if (_proof.Add(true)) ImageProven?.Invoke();
        _lastRealSync = _count;

        // Feinlage: Sync (1200 Hz) und anschließende Schwarzschulter (1500 Hz) gemeinsam einpassen. Der Sync
        // allein säße zu spät, weil sich 1200 und 1500 Hz auf so kurze Zeit kaum trennen lassen.
        var porch = Samples(mode.PorchMs > 0 ? mode.PorchMs : mode.SeparatorMs);
        double Fit(double at) => length * ToneShare(at, length, 1200 + _offset) +
                                 porch * ToneShare(at + length, porch, 1500 + _offset);
        var near = first + best;
        var reach = Samples(1);
        var peak = near;
        var peakValue = 0.0;
        for (var at = near - reach; at <= near + reach; at++)
        {
            var value = Fit(at);
            if (value > peakValue) { peakValue = value; peak = at; }
        }
        double before = Fit(peak - 2), after = Fit(peak + 2), bend = 2 * peakValue - before - after;
        // Die Kante liegt ein halbes Sample vor dem ersten Sample des Syncs
        var time = peak - .5 + (bend > 0 ? Math.Clamp((after - before) / bend, -1, 1) : 0);

        // Ausgelassene Samples (überlastete Soundkarte): sitzen fünf Syncs in Folge daneben, Raster neu ansetzen
        _jumps = Math.Abs(time - expected) > .8 * _rate / 1000 ? _jumps + 1 : 0;
        _syncs.Add((_group, time, shares[best] * shares[best]));
        if (_jumps >= 5 && _syncs.Count > 10)
        {
            _syncs.RemoveRange(0, _syncs.Count - 5);
            _priorStart = time - _group * _period;
            _jumps = 0;
        }
        FitLines();
    }

    private void CountSync(SstvModeSpec mode, bool found)
    {
        _syncRate += ((found ? 1 : 0) - _syncRate) * Math.Clamp(PeriodMs(mode) / 3000, .1, .5);
        if (_syncRate >= .35) _lostSince = 0;
        else if (_lostSince == 0) _lostSince = _count;
    }

    /// <summary>
    /// Ausgleichsgerade durch alle Zeilen-Syncs. Damit wirkt sich ein verrauschter Sync nicht auf seine
    /// Zeile aus, und ein Taktfehler der Soundkarte wird ohne Schräglauf ausgeglichen.
    /// </summary>
    private void FitLines()
    {
        double start = _start, period = _period;
        var millisecond = _rate / 1000;
        for (var pass = 0; pass < 4; pass++)
        {
            // Vorwissen: Startlage auf 3 ms, Zeilendauer auf 300 ppm genau (Messfehler eines Syncs: 0,2 ms)
            var wp = Math.Pow(.2 / 3, 2);
            var wq = Math.Pow(.2 * millisecond / (3e-4 * _priorPeriod), 2);
            double a = wp, b = 0, c = wq, d = wp * _priorStart, e = wq * _priorPeriod;
            foreach (var (group, time, quality) in _syncs)
            {
                var error = Math.Abs(time - start - group * period) / (.4 * millisecond);
                var w = quality * (error <= 1 ? 1 : 1 / (error * error));
                a += w;
                b += w * group;
                c += w * group * (double)group;
                d += w * time;
                e += w * group * time;
            }
            var determinant = a * c - b * b;
            start = (d * c - b * e) / determinant;
            period = (a * e - b * d) / determinant;
        }
        (_start, _period) = (start, period);
    }

    /// <summary>Nominale Dauer von Sync zu Sync in Millisekunden.</summary>
    internal static double PeriodMs(SstvModeSpec mode) => mode.Family switch
    {
        SstvFamily.Robot36 => mode.SyncMs + mode.PorchMs + mode.ScanMs + mode.SeparatorMs + RobotPorchMs + Robot36ChromaMs,
        SstvFamily.Robot72 => mode.SyncMs + mode.PorchMs + mode.ScanMs + 2 * (mode.SeparatorMs + RobotPorchMs + Robot72ChromaMs),
        SstvFamily.Martin => mode.SyncMs + mode.PorchMs + 3 * (mode.ScanMs + mode.SeparatorMs),
        SstvFamily.Scottie => mode.SyncMs + 3 * (mode.SeparatorMs + mode.ScanMs),
        _ => mode.SyncMs + mode.PorchMs + 4 * mode.ScanMs
    };

    /// <summary>Leistung von Signal und Rauschen im Abschnitt, aus der Schwankung der (beim Senden konstanten) Hüllkurve.</summary>
    private (double Signal, double Noise) MeasurePower(double start, double length)
    {
        double m2 = 0, m4 = 0;
        var count = 0;
        for (var n = Math.Max(0, (long)start); n < Math.Min(_count, start + length); n++, count++)
        {
            var power = _re[n & RingMask] * _re[n & RingMask] + _im[n & RingMask] * _im[n & RingMask];
            m2 += power;
            m4 += power * power;
        }
        if (count == 0 || m2 <= 0) return (0, 0);
        m2 /= count;
        m4 /= count;
        var signal = Math.Sqrt(Math.Max(0, 2 * m2 * m2 - m4));
        return (signal, Math.Max(0, m2 - signal));
    }

    private void DecodeLines(SstvModeSpec mode, double sync, double scale)
    {
        // Je mehr Rauschen, desto breiter die Mittelung über benachbarte Bildpunkte
        var (signal, noise) = MeasurePower(sync, _period * .8);
        _noise = Math.Min(noise, signal) * _noiseCorrelation;
        var snr = 10 * Math.Log10((signal + 1e-12) / (noise + 1e-4 * signal + 1e-12));
        var smoothing = Math.Clamp((24 - snr) / 14, 0, 1);
        var cursor = mode.SyncMs;
        byte[] Read(double duration, bool chroma = false)
        {
            var pixels = new byte[mode.Width];
            var pixel = duration / pixels.Length;
            var minimum = chroma ? .3 + .9 * smoothing : .22 + .6 * smoothing;
            var width = Math.Max(pixel, minimum);
            for (var x = 0; x < pixels.Length; x++)
            {
                // Am Zeilenrand schmaler mitteln, sonst läuft der Nachbarabschnitt ins Bild
                var center = (x + .5) * pixel;
                var window = Math.Max(pixel, Math.Min(width, 2 * Math.Min(center, duration - center)));
                pixels[x] = ToByte(Frequency(sync + (cursor + center) * scale, window * scale));
            }
            cursor += duration;
            return pixels;
        }

        switch (mode.Family)
        {
            case SstvFamily.Robot36:
                cursor += mode.PorchMs;
                var y36 = Read(mode.ScanMs);
                // Der Trennton sagt, welche Farbdifferenz folgt: 1500 Hz = R−Y, 2300 Hz = B−Y.
                // Ohne VIS begonnene Bilder können mit jeder der beiden anfangen.
                var separator = Frequency(sync + (cursor + mode.SeparatorMs / 2) * scale, mode.SeparatorMs * .7 * scale);
                _robotParity += Math.Clamp((1900 - separator) / 400, -1, 1) * ((_group & 1) == 0 ? 1 : -1);
                cursor += mode.SeparatorMs + RobotPorchMs;
                var chroma36 = Read(Robot36ChromaMs, true);
                if ((_group & 1) == 0) { _robotY = y36; _robotChroma = chroma36; _lineNumber++; break; }
                if (_robotY is null || _robotChroma is null) { _lineNumber++; break; }
                var (u36, v36) = _robotParity > -1.5 ? (chroma36, _robotChroma) : (_robotChroma, chroma36);
                LineReady?.Invoke(_lineNumber - 1, Yuv(_robotY, u36, v36));
                LineReady?.Invoke(_lineNumber, Yuv(y36, u36, v36));
                _lineNumber++;
                break;
            case SstvFamily.Robot72:
                cursor += mode.PorchMs;
                var y72 = Read(mode.ScanMs);
                cursor += mode.SeparatorMs + RobotPorchMs;
                var v72 = Read(Robot72ChromaMs, true);
                cursor += mode.SeparatorMs + RobotPorchMs;
                var u72 = Read(Robot72ChromaMs, true);
                EmitLine(Yuv(y72, u72, v72));
                break;
            case SstvFamily.Martin:
                cursor += mode.PorchMs;
                var green = Read(mode.ScanMs); cursor += mode.SeparatorMs;
                var blue = Read(mode.ScanMs); cursor += mode.SeparatorMs;
                var red = Read(mode.ScanMs);
                EmitLine(Rgb(red, green, blue));
                break;
            case SstvFamily.Scottie:
                // Scottie-Zeile: Sep G Sep B Sync Sep R – Grün und Blau liegen vor dem Sync
                cursor = -2 * mode.ScanMs - mode.SeparatorMs;
                var sg = Read(mode.ScanMs); cursor += mode.SeparatorMs;
                var sb = Read(mode.ScanMs);
                cursor = mode.SyncMs + mode.SeparatorMs;
                var sr = Read(mode.ScanMs);
                EmitLine(Rgb(sr, sg, sb));
                break;
            case SstvFamily.Pd:
                cursor += mode.PorchMs;
                var yEven = Read(mode.ScanMs);
                var pv = Read(mode.ScanMs, true);
                var pu = Read(mode.ScanMs, true);
                var yOdd = Read(mode.ScanMs);
                EmitLine(Yuv(yEven, pu, pv));
                if (_lineNumber < mode.Height) EmitLine(Yuv(yOdd, pu, pv));
                break;
        }
    }

    /// <summary>Gibt eine Zeile aus und zählt weiter – auch ohne Abonnenten.</summary>
    private void EmitLine(byte[] pixels)
    {
        LineReady?.Invoke(_lineNumber, pixels);
        _lineNumber++;
    }

    private static byte ToByte(double frequency) => (byte)Math.Clamp((int)Math.Round((frequency - 1500) * 255 / 800), 0, 255);

    private static byte[] Rgb(byte[] r, byte[] g, byte[] b)
    {
        var result = new byte[r.Length * 3];
        for (var x = 0; x < r.Length; x++) { result[x * 3] = r[x]; result[x * 3 + 1] = g[x]; result[x * 3 + 2] = b[x]; }
        return result;
    }

    private static byte[] Yuv(byte[] y, byte[] u, byte[] v)
    {
        var result = new byte[y.Length * 3];
        for (var x = 0; x < y.Length; x++)
        {
            var (r, g, b) = SstvColor.Rgb(y[x], v[x], u[x]);
            (result[x * 3], result[x * 3 + 1], result[x * 3 + 2]) = (Clamp(r), Clamp(g), Clamp(b));
        }
        return result;
    }

    /// <summary>
    /// Selbsttest ohne Hardware: VIS-Kopf + zwei Robot-72-Zeilen, automatische Moduserkennung bei
    /// kleiner und großer Sync-Toleranz sowie bei 12 kHz und 48 kHz. Liefert "OK" oder eine Fehlerbeschreibung.
    /// </summary>
    internal static string SelfTest()
    {
        foreach (var (rate, tolerance) in new[] { (44100, 160), (44100, 60), (12000, 160), (48000, 190) })
        {
            var signal = new List<short>();
            double phase = 0;
            void Tone(double frequency, double ms)
            {
                var count = (int)Math.Round(rate * ms / 1000);
                for (var i = 0; i < count; i++)
                {
                    phase += 2 * Math.PI * frequency / rate;
                    signal.Add((short)(Math.Sin(phase) * 20000));
                }
            }
            void Robot72Line()
            {
                Tone(1200, 9); Tone(1500, 3); Tone(1900, 138);
                Tone(1500, 4.5); Tone(1900, 1.5); Tone(1900, 69);
                Tone(1500, 4.5); Tone(1900, 1.5); Tone(1900, 69);
            }
            Tone(1500, 50);
            Tone(1900, 300); Tone(1200, 10); Tone(1900, 300); Tone(1200, 30);
            var vis = 12; var ones = 0;
            for (var bit = 0; bit < 7; bit++)
            {
                var one = (vis >> bit & 1) == 1;
                if (one) ones++;
                Tone(one ? 1100 : 1300, 30);
            }
            Tone((ones & 1) == 1 ? 1100 : 1300, 30);
            Tone(1200, 30);
            for (var line = 0; line < 4; line++) Robot72Line();
            Tone(1500, 20);

            var decoder = new SstvDecoder(rate, new SstvSettings("Auto (VIS)", tolerance, 0, 0));
            string? mode = null; var lines = 0;
            decoder.ModeIdentified += name => mode = name;
            decoder.LineReady += (_, rgb) => { if (rgb.Length == 320 * 3) lines++; };
            var samples = signal.ToArray();
            for (var offset = 0; offset < samples.Length; offset += 517)
                decoder.Process(samples.AsSpan(offset, Math.Min(517, samples.Length - offset)).ToArray());
            if (mode != "Robot 72" || lines < 3)
                return $"Auto-VIS {rate} Hz/Toleranz {tolerance}: Modus={mode ?? "-"}, Zeilen={lines}";
        }

        // Gegenprobe: Rauschen darf keinen VIS auslösen.
        var random = new Random(4711);
        var noise = new short[44100 * 5];
        for (var i = 0; i < noise.Length; i++) noise[i] = (short)((random.NextDouble() * 2 - 1) * 12000);
        var probe = new SstvDecoder(44100, new SstvSettings("Auto (VIS)", 160, 0, 0));
        string? falseMode = null;
        probe.ModeIdentified += name => falseMode = name;
        probe.Process(noise);
        return falseMode is null ? "OK" : $"Fehlalarm im Rauschen: {falseMode}";
    }

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
