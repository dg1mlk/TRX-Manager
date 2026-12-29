#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

/// <summary>PSK31-Varicode (G3PLX): Zeichencodes ohne „00“; zwischen zwei Zeichen stehen zwei Nullen.</summary>
internal static class Psk31Varicode
{
    // Index = ASCII 0–127
    internal static readonly string[] Codes =
    [
        "1010101011", "1011011011", "1011101101", "1101110111", "1011101011", "1101011111", "1011101111", "1011111101",
        "1011111111", "11101111", "11101", "1101101111", "1011011101", "11111", "1101110101", "1110101011",
        "1011110111", "1011110101", "1110101101", "1110101111", "1101011011", "1101101011", "1101101101", "1101010111",
        "1101111011", "1101111101", "1110110111", "1101010101", "1101011101", "1110111011", "1011111011", "1101111111",
        "1", "111111111", "101011111", "111110101", "111011011", "1011010101", "1010111011", "101111111",
        "11111011", "11110111", "101101111", "111011111", "1110101", "110101", "1010111", "110101111",
        "10110111", "10111101", "11101101", "11111111", "101110111", "101011011", "101101011", "110101101",
        "110101011", "110110111", "11110101", "110111101", "111101101", "1010101", "111010111", "1010101111",
        "1010111101", "1111101", "11101011", "10101101", "10110101", "1110111", "11011011", "11111101",
        "101010101", "1111111", "111111101", "101111101", "11010111", "10111011", "11011101", "10101011",
        "11010101", "111011101", "10101111", "1101111", "1101101", "101010111", "110110101", "101011101",
        "101110101", "101111011", "1010101101", "111110111", "111101111", "111111011", "1010111111", "101101101",
        "1011011111", "1011", "1011111", "101111", "101101", "11", "111101", "1011011",
        "101011", "1101", "111101011", "10111111", "11011", "111011", "1111", "111",
        "111111", "110111111", "10101", "10111", "101", "110111", "1111011", "1101011",
        "11011111", "1011101", "111010101", "1010110111", "110111011", "1010110101", "1011010111", "1110110101",
    ];

    private static readonly Dictionary<string, char> Lookup = Build();

    private static Dictionary<string, char> Build()
    {
        var d = new Dictionary<string, char>();
        for (int i = 0; i < Codes.Length; i++) d[Codes[i]] = (char)i;
        return d;
    }

    internal static bool TryDecode(string code, out char c) => Lookup.TryGetValue(code, out c);

    /// <summary>Prüft die Tabelle: 128 Einträge, eindeutig, nur 0/1, beginnt und endet mit 1, kein „00“.</summary>
    internal static bool TableValid()
    {
        if (Codes.Length != 128 || Lookup.Count != 128) return false;
        foreach (var c in Codes)
            if (c.Length == 0 || c[0] != '1' || c[^1] != '1' || c.Contains("00", StringComparison.Ordinal) || c.Trim('0', '1').Length != 0) return false;
        return Codes[' '] == "1" && Codes['e'] == "11";
    }
}

/// <summary>
/// PSK31-Empfänger (BPSK, 31,25 Baud): Mischung auf Basisband, an die Impulsform angepasster Symbolfilter, Takt aus dem
/// Betrag. Die Trägerablage wird über das quadrierte Signal gesucht (dort steht der Träger ohne Modulation), beim
/// Einrasten wird der gespeicherte Ton von vorn gelesen. Jedes Symbol wird mit der über mehrere Symbole gemittelten
/// Phase verglichen (gleich = 1, Umkehr = 0); das ist empfindlicher als der Vergleich nur mit dem Vorgänger.
/// </summary>
internal sealed class Psk31Decoder
{
    private const double Baud = 31.25;
    private const int Sub = 16;                           // Unterabtastungen je Symbol
    private const int Taps = 2 * Sub - 5;                 // Filterlänge
    private const int HistorySteps = 3 * 500;             // 3 s
    private const double SearchHz = 40, FollowHz = 80;

    private readonly int _rate;
    private readonly double _startCarrier;
    private double _carrier;
    private double _phase, _accI, _accQ, _subPos;
    private readonly double _subLen;
    private static readonly double[] Shape = Enumerable.Range(0, Taps)
        .Select(i => Math.Pow(Math.Sin(Math.PI * (i + 1) / (Taps + 1)), 2)).ToArray();

    // Unterabtastwerte bei fester Mischfrequenz _startCarrier; die Feinablage dreht _tune heraus
    private readonly double[] _rawI = new double[HistorySteps], _rawQ = new double[HistorySteps];
    private long _steps, _nextSearch = 500, _printed;
    private double _tunePhase;
    private readonly double[] _filterI = new double[Taps], _filterQ = new double[Taps];
    private int _filterPos;

    private readonly double[] _binAmp = new double[Sub];
    private int _subIndex, _sampleAt;
    private double _refI, _refQ;
    private double _level, _codeLevel;
    private double _quality;
    private bool _carrierFound, _open;
    private string _bits = "";

    public event Action<string>? TextDecoded;

    /// <summary>Aktuelle (nachgeführte) Tonfrequenz in Hz.</summary>
    public double Carrier => _carrier;
    /// <summary>Signalqualität 0–1 (1 = saubere Phasensprünge).</summary>
    public double Quality => _quality;

    public Psk31Decoder(int sampleRate, double carrierHz)
    {
        _rate = sampleRate;
        _carrier = _startCarrier = carrierHz;
        _subLen = sampleRate / (Baud * Sub);
    }

    public void Process(short[] samples)
    {
        foreach (var s in samples)
        {
            var x = s / 32768.0;
            _accI += x * Math.Cos(_phase);
            _accQ -= x * Math.Sin(_phase);
            _phase += 2 * Math.PI * _startCarrier / _rate;
            if (_phase > Math.PI) _phase -= 2 * Math.PI;
            if (++_subPos < _subLen) continue;
            _subPos -= _subLen;
            var at = _steps % HistorySteps;
            _rawI[at] = _accI / _subLen;
            _rawQ[at] = _accQ / _subLen;
            _accI = _accQ = 0;
            _steps++;
            SubSample(_rawI[at], _rawQ[at]);
            if (_steps < _nextSearch) continue;
            _nextSearch += _open ? 250 : 125;
            FindCarrier();
        }
    }

    /// <summary>Ablage aus dem quadrierten Signal: Quadrieren hebt die Phasensprünge auf, die Linie liegt bei der doppelten Ablage.</summary>
    private void FindCarrier()
    {
        var count = (int)Math.Min(_steps, _open ? 1000 : HistorySteps);
        var squareI = new double[count];
        var squareQ = new double[count];
        double energy = 0;
        for (var k = 0; k < count; k++)
        {
            var at = (_steps - count + k) % HistorySteps;
            double i = _rawI[at], q = _rawQ[at];
            squareI[k] = i * i - q * q;
            squareQ[k] = 2 * i * q;
            energy += squareI[k] * squareI[k] + squareQ[k] * squareQ[k];
        }
        if (energy <= 0) return;
        var current = _carrier - _startCarrier;
        double low = _open ? current - 4 : -SearchHz, high = _open ? current + 4 : SearchHz;
        low = Math.Max(low, -FollowHz);
        high = Math.Min(high, FollowHz);
        double bestPower = 0, best = current;
        const double step = .1;
        for (var offset = low; offset <= high; offset += step)
        {
            var power = LinePower(squareI, squareQ, offset);
            if (power > bestPower) { bestPower = power; best = offset; }
        }
        // Eine halbe Baudrate daneben liegt eine schwächere Nebenlinie. War das Einrasten dort, neu beginnen.
        if (_open)
            foreach (var side in new[] { current - Baud / 2, current + Baud / 2 })
                for (var offset = side - 1; offset <= side + 1; offset += step)
                {
                    var power = LinePower(squareI, squareQ, offset);
                    if (power < bestPower * 1.3) continue;
                    _open = _carrierFound = false;
                    (bestPower, best) = (power, offset);
                }
        // Rauschen: Leistung der Linie im Mittel gleich energy, das Maximum über alle Schritte rund das Siebenfache
        if (bestPower < energy * (_open ? 6 : 14)) return;
        if (_open) { _carrier = _startCarrier + current + .5 * (best - current); return; }
        if (_carrierFound && Math.Abs(best - current) < .5) return;
        // Ohne gesicherten Träger wird nichts ausgegeben: 15,6 Hz daneben sähe das Signal sauber, aber umgekehrt aus
        _carrierFound = true;
        // Schon ausgegebenen Text nicht wiederholen
        count = (int)Math.Min(count, _steps - _printed);
        // Neu eingerastet: gespeicherte Unterabtastwerte mit richtiger Ablage noch einmal lesen
        _carrier = _startCarrier + best;
        Array.Clear(_filterI);
        Array.Clear(_filterQ);
        Array.Clear(_binAmp);
        _refI = _refQ = _quality = 0;
        _bits = "";
        // Takt zuerst über den ganzen Abschnitt bestimmen, dann lesen
        for (var round = 0; round < 2; round++)
        {
            _filterPos = 0;
            _tunePhase = 0;
            _subIndex = 0;
            for (var k = 0; k < count; k++)
            {
                var at = (_steps - count + k) % HistorySteps;
                SubSample(_rawI[at], _rawQ[at], round == 0);
            }
            if (round > 0) break;
            _sampleAt = Array.IndexOf(_binAmp, _binAmp.Max());
        }
    }

    private static double LinePower(double[] squareI, double[] squareQ, double offset)
    {
        var angle = -4 * Math.PI * offset / (Baud * Sub);
        double cos = Math.Cos(angle), sin = Math.Sin(angle), wr = 1, wi = 0, re = 0, im = 0;
        for (var k = 0; k < squareI.Length; k++)
        {
            re += squareI[k] * wr - squareQ[k] * wi;
            im += squareI[k] * wi + squareQ[k] * wr;
            var next = wr * cos - wi * sin;
            wi = wr * sin + wi * cos;
            wr = next;
        }
        return re * re + im * im;
    }

    private void SubSample(double rawI, double rawQ, bool timingOnly = false)
    {
        // restliche Ablage herausdrehen
        double c = Math.Cos(_tunePhase), s = Math.Sin(_tunePhase);
        _tunePhase -= 2 * Math.PI * (_carrier - _startCarrier) / (Baud * Sub);
        if (_tunePhase < -Math.PI) _tunePhase += 2 * Math.PI;
        else if (_tunePhase > Math.PI) _tunePhase -= 2 * Math.PI;
        _filterI[_filterPos] = rawI * c - rawQ * s;
        _filterQ[_filterPos] = rawI * s + rawQ * c;
        _filterPos = (_filterPos + 1) % Taps;
        double fi = 0, fq = 0;
        for (var k = 0; k < Taps; k++)
        {
            var at = _filterPos + k < Taps ? _filterPos + k : _filterPos + k - Taps;
            fi += _filterI[at] * Shape[k];
            fq += _filterQ[at] * Shape[k];
        }

        // Takt: in der Symbolmitte ist der gefilterte Betrag am größten
        var amp = Math.Sqrt(fi * fi + fq * fq);
        _binAmp[_subIndex] = _binAmp[_subIndex] * .97 + amp * .03;
        var bin = _subIndex;
        _subIndex = (_subIndex + 1) % Sub;
        if (timingOnly || bin != _sampleAt) return;       // genau eine Entscheidung je Symbol
        var best = 0;
        for (var k = 1; k < Sub; k++) if (_binAmp[k] > _binAmp[best]) best = k;
        if (_binAmp[best] < _binAmp[_sampleAt] * 1.03) best = _sampleAt; // Totzone: nur bei deutlichem Unterschied nachstellen
        var diff = (best - _sampleAt + Sub + Sub / 2) % Sub - Sub / 2;
        if (diff > 0) _sampleAt = (_sampleAt + 1) % Sub;
        else if (diff < 0) _sampleAt = (_sampleAt + Sub - 1) % Sub;

        // Vergleich mit der gemittelten Phase der letzten Symbole
        var projection = fi * _refI + fq * _refQ;
        var size = Math.Sqrt((_refI * _refI + _refQ * _refQ) * (fi * fi + fq * fq));
        var one = projection >= 0;
        // Betragsquadrat des Kosinus: 1 bei 0° und 180°, im Mittel ½ bei Rauschen
        if (size > 1e-15)
        {
            var cosine = projection / size;
            _quality += .06 * (2 * cosine * cosine - 1 - _quality);
        }
        // Bezugsphase mitführen: letztes Symbol zählt voll, frühere mit richtigem Vorzeichen abklingend
        var sign = one ? 1 : -1;
        _refI = .72 * _refI * sign + fi;
        _refQ = .72 * _refQ * sign + fq;
        if (_carrierFound && _quality > .42) _open = true;
        else if (_quality < .22) { if (_open) _carrierFound = false; _open = false; }
        var symbol = Math.Sqrt(fi * fi + fq * fq);
        _level += .05 * (symbol - _level);
        _codeLevel += .25 * (symbol - _codeLevel);
        Bit(one);
    }

    private void Bit(bool one)
    {
        if (one)
        {
            _bits += '1';
            if (_bits.Length > 12) _bits = "";            // kein gültiger Code
            return;
        }
        if (_bits.Length == 0) return;                    // Leerlauf (nur Phasenumkehr)
        if (_bits[^1] != '0') { _bits += '0'; return; }
        var code = _bits[..^1];
        _bits = "";
        // Nach dem Sendeende bricht der Pegel ein: das Rauschen danach nicht mehr als Zeichen lesen
        if (!_open || _codeLevel < .45 * _level || !Psk31Varicode.TryDecode(code, out var c)) return;
        _printed = _steps;
        if (c == '\n') TextDecoded?.Invoke("\n");
        else if (c >= ' ' && c != (char)127) TextDecoded?.Invoke(c.ToString());
    }
}

/// <summary>PSK31-Sender (nur Testsignal für den Selbsttest – es wird nichts an die Soundkarte ausgegeben).</summary>
internal static class Psk31Encoder
{
    /// <summary>Bitfolge: Vorlauf (Phasenumkehren), Text in Varicode mit „00“, Nachlauf (Träger).</summary>
    internal static string Bits(string text, int preamble = 32, int postamble = 32)
    {
        var sb = new StringBuilder(new string('0', preamble));
        foreach (var ch in text)
        {
            int c = ch;
            if (c < 0 || c > 127) c = '?';
            sb.Append(Psk31Varicode.Codes[c]).Append("00");
        }
        sb.Append('1', postamble);
        return sb.ToString();
    }

    /// <summary>Erzeugt PSK31 mit Kosinus-Übergängen bei Phasenumkehr (schmales Spektrum wie im Original).</summary>
    internal static short[] Audio(string text, int sampleRate, double carrierHz, double amplitude = 0.4)
    {
        string bits = Bits(text);
        double spb = sampleRate / 31.25;
        int total = (int)Math.Ceiling(bits.Length * spb);
        var outp = new short[total];
        double sign = 1, phase = 0;
        for (int n = 0; n < total; n++)
        {
            int k = Math.Min(bits.Length - 1, (int)(n / spb));
            double t = n / spb - k; // 0..1 innerhalb des Symbols
            bool reverse = bits[k] == '0';
            double a = reverse ? sign * Math.Cos(Math.PI * t) : sign;
            if (n + 1 < total && (int)((n + 1) / spb) != k && reverse) sign = -sign;
            outp[n] = (short)Math.Round(32767 * amplitude * a * Math.Cos(phase));
            phase += 2 * Math.PI * carrierHz / sampleRate;
            if (phase > Math.PI) phase -= 2 * Math.PI;
        }
        return outp;
    }
}
