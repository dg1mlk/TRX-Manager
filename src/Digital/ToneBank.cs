// Gemeinsamer Eingang für MFSK und Olivia: Umsetzung ins Basisband und Tonenergien je Zeitschritt.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

/// <summary>
/// Mischt das Signal ins Basisband, setzt es auf Tonzahl × 4 Abtastwerte je Symbol um und liefert zu jedem Zeitschritt
/// die Energien in einem Raster von einem Viertel Tonabstand (Tonabstand = Symbolrate).
/// </summary>
internal sealed class ToneBank
{
    /// <summary>Rasterpunkte je Tonabstand.</summary>
    internal const int Fine = 4;
    private const int Phases = 64;                     // Unterteilung des Tiefpasses zwischen zwei Abtastwerten

    private readonly double _turn, _ratio;
    private readonly double[] _taps;
    private readonly int _tapCount;
    private readonly double[] _inI, _inQ;              // Ringspeicher, doppelt geschrieben
    private int _inPos;
    private double _mix, _next;

    private readonly double[] _baseI, _baseQ, _window;
    private readonly int _step, _size, _firstBin;
    private int _basePos, _untilStep;
    private readonly double[] _re, _im, _cos, _sin;
    private readonly int[] _reverse;

    /// <summary>Energien ab „search“ Rasterpunkte unter dem tiefsten Ton; Ton k bei Ablage o steht an k · Fine + o + search.</summary>
    internal double[] Energy { get; }

    /// <summary>Nächster Zeitschritt liegt in Energy.</summary>
    internal event Action? Step;

    /// <param name="spacing">Tonabstand und Symbolrate in Hz.</param>
    /// <param name="tones">Zahl der Töne (Zweierpotenz).</param>
    /// <param name="search">Suchbereich je Seite in Rasterpunkten.</param>
    /// <param name="overlap">Fenster zwei Symbole lang und weich (Olivia), sonst genau ein Symbol (MFSK).</param>
    internal ToneBank(int rate, double centerHz, double spacing, int tones, int search, int stepsPerSymbol, bool overlap)
    {
        int symbol = tones * 4;
        _step = symbol / stepsPerSymbol;
        _size = symbol * Fine;
        Energy = new double[(tones - 1) * Fine + 1 + 2 * search];
        // Der Ton Nummer tones/2 liegt im Basisband bei null
        _turn = 2 * Math.PI * (centerHz + spacing / 2) / rate;
        _firstBin = -tones / 2 * Fine - search;

        double outRate = spacing * symbol;
        _ratio = rate / outRate;
        double pass = spacing * (tones / 2.0 + search / (double)Fine + 1);
        double transition = Math.Max(outRate / 2 - pass, outRate * .1);
        double cutoff = Math.Min(outRate / 2, rate * .49) / rate;
        _tapCount = Math.Max(8, (int)Math.Ceiling(2.8 * rate / transition));
        _taps = new double[_tapCount * Phases + 1];
        double sum = 0;
        for (int k = 0; k < _taps.Length; k++)
        {
            double x = 2 * Math.PI * cutoff * (k / (double)Phases - _tapCount / 2.0), at = 2 * Math.PI * k / (_taps.Length - 1);
            _taps[k] = (Math.Abs(x) < 1e-9 ? 1 : Math.Sin(x) / x) * (.42 - .5 * Math.Cos(at) + .08 * Math.Cos(2 * at));
            sum += _taps[k];
        }
        for (int k = 0; k < _taps.Length; k++) _taps[k] *= Phases / sum;
        _inI = new double[2 * _tapCount];
        _inQ = new double[2 * _tapCount];

        int span = overlap ? 2 * symbol : symbol;
        _window = new double[span];
        for (int k = 0; k < span; k++) _window[k] = overlap ? .5 - .5 * Math.Cos(2 * Math.PI * (k + .5) / span) : 1;
        _baseI = new double[span];
        _baseQ = new double[span];
        _untilStep = _step;

        _re = new double[_size];
        _im = new double[_size];
        _cos = new double[_size / 2];
        _sin = new double[_size / 2];
        for (int k = 0; k < _size / 2; k++) (_sin[k], _cos[k]) = Math.SinCos(-2 * Math.PI * k / _size);
        _reverse = new int[_size];
        for (int k = 1; k < _size; k++) _reverse[k] = _reverse[k >> 1] >> 1 | ((k & 1) != 0 ? _size >> 1 : 0);
    }

    internal void Process(short[] samples)
    {
        foreach (short sample in samples)
        {
            double x = sample / 32768.0;
            var (sin, cos) = Math.SinCos(_mix);
            _mix -= _turn;
            if (_mix < -Math.PI) _mix += 2 * Math.PI;
            _inI[_inPos] = _inI[_inPos + _tapCount] = x * cos;
            _inQ[_inPos] = _inQ[_inPos + _tapCount] = x * sin;
            _inPos = (_inPos + 1) % _tapCount;
            for (_next -= 1; _next < 0; _next += _ratio)
            {
                int phase = Math.Min((int)(-_next * Phases), Phases - 1), newest = _inPos + _tapCount - 1;
                double i = 0, q = 0;
                for (int k = 0, t = phase; k < _tapCount; k++, t += Phases)
                {
                    i += _inI[newest - k] * _taps[t];
                    q += _inQ[newest - k] * _taps[t];
                }
                Base(i, q);
            }
        }
    }

    private void Base(double i, double q)
    {
        _baseI[_basePos] = i;
        _baseQ[_basePos] = q;
        _basePos = (_basePos + 1) % _baseI.Length;
        if (--_untilStep > 0) return;
        _untilStep = _step;
        Array.Clear(_re);
        Array.Clear(_im);
        for (int k = 0; k < _window.Length; k++)
        {
            int from = (_basePos + k) % _window.Length, to = _reverse[k];
            _re[to] = _baseI[from] * _window[k];
            _im[to] = _baseQ[from] * _window[k];
        }
        for (int half = 1; half < _size; half *= 2)
            for (int start = 0, turn = _size / (2 * half); start < _size; start += 2 * half)
                for (int k = 0; k < half; k++)
                {
                    int a = start + k, b = a + half;
                    double wr = _cos[k * turn], wi = _sin[k * turn];
                    double re = _re[b] * wr - _im[b] * wi, im = _re[b] * wi + _im[b] * wr;
                    _re[b] = _re[a] - re;
                    _im[b] = _im[a] - im;
                    _re[a] += re;
                    _im[a] += im;
                }
        for (int k = 0; k < Energy.Length; k++)
        {
            int bin = (_firstBin + k) & (_size - 1);
            Energy[k] = _re[bin] * _re[bin] + _im[bin] * _im[bin];
        }
        Step?.Invoke();
    }
}
