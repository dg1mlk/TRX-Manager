#nullable enable
using System;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>
/// Spektrum nur für die Anzeige: gleitender Abschnitt von rund 0,1 s mit Hann-Fenster. Ohne Fenster zeigte ein reiner Ton
/// (CW, Pegelton) über den ganzen Bereich regelmäßige Bögen, die Nebenkeulen des kurzen Audioblocks.
/// </summary>
internal sealed class DisplaySpectrum
{
    private const int Bins = 256;
    private readonly FtxDecoder.Transform _fft;
    private readonly short[] _ring;
    private readonly double[] _window, _re, _im;
    private readonly double _hzPerLine, _hzPerBin;
    private int _position;

    internal DisplaySpectrum(int sampleRate)
    {
        int size = 256;
        while (size * 1.5 < sampleRate * 0.1) size *= 2; // Zweierpotenz, 67 bis 133 ms
        _fft = new FtxDecoder.Transform(size);
        _ring = new short[size];
        _re = new double[size];
        _im = new double[size];
        _window = Enumerable.Range(0, size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size)).ToArray();
        _hzPerLine = sampleRate / (double)size;
        _hzPerBin = Math.Min(DigitalSpectrum.MaxHz, sampleRate / 2.0) / Bins;
    }

    /// <summary>Block anhängen; liefert 256 Werte bis DigitalSpectrum.MaxHz, Vollaussteuerung = 1 (Wert i gehört zu (i + 1) · Schrittweite).</summary>
    internal float[] Process(short[] samples)
    {
        foreach (var value in samples)
        {
            _ring[_position] = value;
            _position = (_position + 1) % _ring.Length;
        }
        for (int i = 0; i < _re.Length; i++)
        {
            _re[i] = _ring[(_position + i) % _ring.Length] * _window[i];
            _im[i] = 0;
        }
        _fft.Run(_re, _im);

        var result = new float[Bins];
        double scale = 4.0 / _re.Length / short.MaxValue; // einseitig, Hann-Fenster halbiert die Amplitude
        for (int bin = 0; bin < Bins; bin++)
        {
            // stärkste Linie im Bereich des Anzeigewerts, damit ein schmaler Ton nicht zwischen zwei Werte fällt
            int first = (int)Math.Ceiling((bin + 0.5) * _hzPerBin / _hzPerLine), last = (int)Math.Floor((bin + 1.5) * _hzPerBin / _hzPerLine);
            if (last < first) first = last = (int)Math.Round((bin + 1) * _hzPerBin / _hzPerLine);
            double power = 0;
            for (int line = first; line <= Math.Min(last, _re.Length / 2); line++)
                power = Math.Max(power, _re[line] * _re[line] + _im[line] * _im[line]);
            result[bin] = (float)(Math.Sqrt(power) * scale);
        }
        return result;
    }
}
