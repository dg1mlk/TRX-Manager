// RTTY-Empfang (AFSK, ITA2). Ursprung: Shortwave Decoder (DG1MLK); Demodulator und Zeichensuche für TRX-Manager neu.
#nullable enable
using System;
using System.Collections.Generic;

namespace Ft991aBackup.Digital;

/// <summary>
/// Beide Töne werden über eine volle Bitdauer gefiltert und einzeln im Pegel nachgeführt: Fällt bei selektivem
/// Schwund ein Ton aus, entscheidet der andere allein. Jedes Zeichen wird als Ganzes (Start, 5 Daten, Stopp) an die
/// am besten passende Zeitlage gelegt. Eine automatische Frequenzkorrektur gleicht ungenaues Einstellen aus.
/// </summary>
internal sealed class RttyDecoder
{
    private const int Sub = 16;                           // Schritte je Bit
    private const int MaximumOffsetHz = 50;

    private readonly double _rate, _mark, _shift, _baud;
    private readonly int _decimation;
    private readonly bool _reverse;
    private double _sum;
    private int _sumCount;

    // Rohton für Frequenzkorrektur und Neustart
    private readonly float[] _audio;
    private long _audioCount;
    private long _nextCheck;
    private double _offset;

    // Demodulator
    private readonly double _samplesPerStep;
    private double _position, _phaseMark, _phaseSpace;
    private readonly double[] _accumulator = new double[4];
    private readonly double[,] _window = new double[Sub, 4];
    private readonly double[] _total = new double[4];
    private int _windowIndex;
    private double _peakMark, _peakSpace, _noise;

    // Zeichensuche: _soft[i] = Entscheidungswert (−1 … 1) am Ende des Schritts _softBase + i
    private readonly List<double> _soft = [];
    private long _softBase;
    private long _search = Sub;
    private bool _synchronized;
    private long _lastStart, _lastSpacing;
    private double _quality;
    private readonly Queue<int> _held = new();
    private bool _open;

    public event Action<int>? CodeDecoded;

    /// <summary>
    /// Zeichen in gleichbleibendem Abstand zum vorigen. Bei vertauschter Polarität findet die Suche zwar auch
    /// Zeichen, aber in wechselndem Abstand.
    /// </summary>
    public int SteadyFrames { get; private set; }
    /// <summary>Ermittelte Ablage der Töne in Hz.</summary>
    public double Offset => _offset;

    public RttyDecoder(int sampleRate, double mark, double shift, double baud, bool reverse)
    {
        _decimation = Math.Max(1, sampleRate / 10000);
        _rate = sampleRate / (double)_decimation;
        _mark = mark;
        _shift = shift;
        _baud = Math.Max(1, baud);
        _reverse = reverse;
        _samplesPerStep = _rate / _baud / Sub;
        _audio = new float[(int)(_rate * 3)];
        _nextCheck = (long)(_rate * 1.2);
    }

    public void Process(short[] samples)
    {
        foreach (var sample in samples)
        {
            _sum += sample / 32768.0;
            if (++_sumCount < _decimation) continue;
            var value = _sum / _decimation;
            _sum = 0;
            _sumCount = 0;
            _audio[_audioCount % _audio.Length] = (float)value;
            _audioCount++;
            Demodulate(value);
            if (_audioCount < _nextCheck) continue;
            _nextCheck += (long)(_rate * .8);
            CorrectFrequency();
        }
    }

    // ------------------------------------------------------------------ Frequenz

    /// <summary>Sucht die Ablage, bei der je Bit einer der beiden Töne am stärksten herauskommt.</summary>
    private void CorrectFrequency()
    {
        var length = (int)(_rate / _baud);
        var available = (int)Math.Min(_audioCount, _audio.Length);
        // Bei kleiner Shift darf die Suche nicht bis zum anderen Ton reichen
        var range = Math.Min(MaximumOffsetHz, _shift * .3);
        const double step = 6;
        double best = 0, bestScore = -1, current = 0;
        var count = (int)(range / step);
        for (var k = -count; k <= count + 1; k++)
        {
            var offset = k > count ? _offset : k * step;  // zuletzt die jetzige Einstellung
            double cm = 2 * Math.Cos(2 * Math.PI * (_mark + offset) / _rate), cs = 2 * Math.Cos(2 * Math.PI * (_mark - _shift + offset) / _rate);
            double score = 0;
            for (var from = _audioCount - available; from + length <= _audioCount; from += length / 2)
            {
                double m1 = 0, m2 = 0, s1 = 0, s2 = 0;
                for (var i = 0; i < length; i++)
                {
                    var x = _audio[(from + i) % _audio.Length];
                    var m0 = x + cm * m1 - m2; m2 = m1; m1 = m0;
                    var s0 = x + cs * s1 - s2; s2 = s1; s1 = s0;
                }
                score += Math.Max(m1 * m1 + m2 * m2 - cm * m1 * m2, s1 * s1 + s2 * s2 - cs * s1 * s2);
            }
            if (k > count) current = score;
            else if (score > bestScore) { bestScore = score; best = offset; }
        }
        // Rauschen verschiebt das Maximum nur um wenige Prozent
        if (Math.Abs(best - _offset) < step || bestScore < current * 1.12) return;
        _offset = best;
        if (_open) return;
        // Noch nichts ausgegeben: den gespeicherten Ton mit der neuen Frequenz von vorn lesen
        _position = _phaseMark = _phaseSpace = 0;
        Array.Clear(_accumulator);
        Array.Clear(_window);
        Array.Clear(_total);
        _windowIndex = 0;
        _peakMark = _peakSpace = _noise = 0;
        _soft.Clear();
        _softBase = 0;
        _search = Sub;
        _synchronized = false;
        _held.Clear();
        _quality = 0;
        for (var i = _audioCount - available; i < _audioCount; i++) Demodulate(_audio[i % _audio.Length]);
    }

    // ------------------------------------------------------------------ Demodulator

    private void Demodulate(double x)
    {
        _accumulator[0] += x * Math.Cos(_phaseMark);
        _accumulator[1] += x * Math.Sin(_phaseMark);
        _accumulator[2] += x * Math.Cos(_phaseSpace);
        _accumulator[3] += x * Math.Sin(_phaseSpace);
        _phaseMark = (_phaseMark + 2 * Math.PI * (_mark + _offset) / _rate) % (2 * Math.PI);
        _phaseSpace = (_phaseSpace + 2 * Math.PI * (_mark - _shift + _offset) / _rate) % (2 * Math.PI);
        if (++_position < _samplesPerStep) return;
        _position -= _samplesPerStep;
        for (var i = 0; i < 4; i++)
        {
            _total[i] += _accumulator[i] - _window[_windowIndex, i];
            _window[_windowIndex, i] = _accumulator[i];
            _accumulator[i] = 0;
        }
        _windowIndex = (_windowIndex + 1) % Sub;
        double mark = Math.Sqrt(_total[0] * _total[0] + _total[1] * _total[1]), space = Math.Sqrt(_total[2] * _total[2] + _total[3] * _total[3]);
        // Hüllkurve je Ton: steigt schnell, fällt über rund zwei Zeichen; Rauschen umgekehrt
        _peakMark += (mark - _peakMark) * (mark > _peakMark ? 4.0 / Sub : 1.0 / (16 * Sub));
        _peakSpace += (space - _peakSpace) * (space > _peakSpace ? 4.0 / Sub : 1.0 / (16 * Sub));
        var low = Math.Min(mark, space);
        _noise += (low - _noise) * (low < _noise ? 4.0 / Sub : 1.0 / (48 * Sub));
        // Schwelle je Ton nach seinem eigenen Pegel (optimale Pegelnachführung nach W7AY)
        double pm = Math.Max(_peakMark - _noise, 1e-9), ps = Math.Max(_peakSpace - _noise, 1e-9);
        double m = Math.Clamp(mark - _noise, 0, pm), s = Math.Clamp(space - _noise, 0, ps);
        var soft = (m * pm - s * ps - .25 * (pm * pm - ps * ps)) / (.5 * (pm * pm + ps * ps));
        _soft.Add(Math.Clamp(_reverse ? -soft : soft, -1.5, 1.5));
        Search();
    }

    // ------------------------------------------------------------------ Zeichen

    private double Soft(long step) => _soft[(int)(step - _softBase)];

    /// <summary>
    /// Güte eines Zeichens mit Startflanke bei start. Der Filter ist ein Bit lang: Der Wert am Bitende gehört zum ganzen Bit.
    /// </summary>
    private double Score(long start, out bool framed)
    {
        double before = Soft(start), first = Soft(start + Sub), stop = Soft(start + 7 * Sub), data = 0;
        for (var bit = 2; bit <= 6; bit++) data += Math.Abs(Soft(start + bit * Sub));
        framed = before > 0 && first < 0 && stop > 0;
        return (Math.Min(before, 1) * .5 - first + stop + data) / 7.5;
    }

    private void Search()
    {
        var last = _softBase + _soft.Count - 1;
        const int slack = 12;                             // so weit wird nach einer besseren Lage gesucht
        while (_search + 7 * Sub + slack <= last)
        {
            double best = double.MinValue;
            long at = -1;
            if (_synchronized)
            {
                // Nächstes Zeichen folgt meist nach 1, 1,5 oder 2 Stoppbits
                for (var t = _lastStart + 7 * Sub - 3; t <= _lastStart + 8 * Sub + 3; t++)
                {
                    if (t + 7 * Sub > last) return;
                    var score = Score(t, out var framed);
                    if (framed && score > best) { best = score; at = t; }
                }
            }
            if (at < 0)
            {
                if (!Framed(_search)) { _search++; Trim(); if (_search > _lastStart + 9 * Sub) _synchronized = false; continue; }
                for (var t = _search; t <= _search + slack; t++)
                {
                    var score = Score(t, out var framed);
                    if (framed && score > best) { best = score; at = t; }
                }
            }
            var code = 0;
            for (var bit = 0; bit < 5; bit++) if (Soft(at + (bit + 2) * Sub) > 0) code |= 1 << bit;
            Accept(code, best);
            var spacing = at - _lastStart;
            if (_synchronized && Math.Abs(spacing - _lastSpacing) <= 2) SteadyFrames++;
            _lastSpacing = spacing;
            _lastStart = at;
            _synchronized = true;
            _search = at + 7 * Sub - 3;
            Trim();
        }
        return;

        bool Framed(long t) { Score(t, out var framed); return framed; }
    }

    private void Trim()
    {
        var drop = (int)(Math.Min(_search, _lastStart + 7 * Sub - 3) - 2 * Sub - _softBase);
        if (!_synchronized) drop = (int)(_search - 2 * Sub - _softBase);
        if (drop < 512) return;
        _soft.RemoveRange(0, drop);
        _softBase += drop;
    }

    /// <summary>
    /// Rauschsperre: öffnet nach drei sauberen Zeichen in Folge und gibt diese dann mit aus. Danach warten unsichere
    /// Zeichen auf das nächste sichere; reißt der Empfang ab, werden sie verworfen.
    /// </summary>
    private void Accept(int code, double score)
    {
        _quality += .2 * (score - _quality);
        if (!_open)
        {
            if (score < OpenScore) { _held.Clear(); return; }
            _held.Enqueue(code);
            if (_held.Count < 3) return;
            _open = true;
            _quality = Math.Max(_quality, OpenScore);
        }
        else
        {
            if (_quality < CloseScore) { _open = false; _held.Clear(); return; }
            _held.Enqueue(code);
            if (score < CloseScore && _held.Count < 6) return;
        }
        while (_held.Count > 0)
        {
            var next = _held.Dequeue();                   // auch ohne Abonnenten leeren
            CodeDecoded?.Invoke(next);
        }
    }

    private const double OpenScore = .72, CloseScore = .6;
}
