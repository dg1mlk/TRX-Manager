// FT8/FT4: Encoder (GFSK-Audio) und Decoder (Takt nach PC-Uhr, Costas-Sync, LDPC).
// Verfahren nach ft8_lib von Kārlis Goba (MIT-Lizenz, siehe THIRD-PARTY-NOTICES.txt).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Kennwerte von FT8 bzw. FT4. Rate: interne Abtastrate, bei der ein Symbol genau SymbolSamples lang ist.</summary>
internal sealed record FtxProtocol(string Name, char Marker, double SymbolPeriod, double SlotSeconds, int Tones, double Bt,
    double Rate, int SymbolSamples, int TotalSymbols)
{
    internal static readonly FtxProtocol Ft8 = new("FT8", '~', 0.16, 15, 8, 2.0, 12800, 2048, 79);
    internal static readonly FtxProtocol Ft4 = new("FT4", '+', 0.048, 7.5, 4, 1.0, 32000.0 / 3, 512, 105);

    internal double ToneSpacing => 1 / SymbolPeriod;
    // JS8: Aufbau wie FT8, aber eigene Sync-Folgen, eigener Fehlerschutz, kein Gray-Code, harte Umtastung und vier Geschwindigkeiten
    internal static readonly FtxProtocol Js8Normal = new("JS8", '~', 0.16, 15, 8, 50, 12800, 2048, 79) { Js8Costas = Js8Code.CostasNormal };
    internal static readonly FtxProtocol Js8Fast = new("JS8", '~', 0.1, 10, 8, 50, 10240, 1024, 79) { Js8Costas = Js8Code.CostasOther, StartDelay = .2 };
    internal static readonly FtxProtocol Js8Turbo = new("JS8", '~', 0.05, 6, 8, 50, 10240, 512, 79) { Js8Costas = Js8Code.CostasOther, StartDelay = .1 };
    internal static readonly FtxProtocol Js8Slow = new("JS8", '~', 0.32, 30, 8, 50, 12800, 4096, 79) { Js8Costas = Js8Code.CostasOther };
    internal static readonly FtxProtocol[] Js8All = [Js8Normal, Js8Fast, Js8Turbo, Js8Slow];

    /// <summary>Regulärer Beginn des Tons nach dem Taktanfang (s).</summary>
    internal double StartDelay { get; init; } = .5;
    /// <summary>Nur JS8: Sync-Folge je Gruppe.</summary>
    internal byte[][]? Js8Costas { get; init; }

    internal double SignalSeconds => TotalSymbols * SymbolPeriod;
    internal bool IsJs8 => Js8Costas is not null;
    internal bool IsFt4 => Tones == 4;
    internal byte[] Gray => IsJs8 ? Js8Code.Direct : IsFt4 ? Ftx.Gray4 : Ftx.Gray;
    internal byte[] TonesFor(byte[] payload) => Js8Costas is { } costas ? Js8Code.Tones(payload, costas) : IsFt4 ? Ftx.Ft4Tones(payload) : Ftx.Ft8Tones(payload);
    /// <summary>Sync-Symbol k der Gruppe: Platz im Signal und Ton.</summary>
    internal (int Symbol, int Tone) SyncSymbol(int group, int k) => IsFt4 ? (1 + 33 * group + k, Ftx.Costas4[group, k]) : (36 * group + k, Js8Costas is { } costas ? costas[group][k] : Ftx.Costas[k]);

    /// <summary>LDPC-Iteration; Nutzdaten, wenn Prüfgleichungen und CRC stimmen.</summary>
    internal byte[]? Decode(float[] llr, int iterations, byte[] plain) => IsJs8
        ? Js8Code.DecodeLdpc(llr, iterations, plain) ? Js8Code.CheckCrc(plain) : null
        : Ftx.DecodeLdpc((float[])llr.Clone(), iterations, plain) == 0 ? Ftx.CheckCrc(plain) : null;

    /// <summary>Nachdekodierung; Nutzdaten nur, wenn das Codewort nahe genug liegt.</summary>
    internal byte[]? DecodeOsd(float[] llr, byte[] plain, double maximumDistance)
    {
        double distance;
        if (IsJs8) Js8Code.DecodeOsd(llr, plain, out distance);
        else Ftx.DecodeOsd(llr, plain, out distance);
        return distance > maximumDistance ? null : IsJs8 ? Js8Code.CheckCrc(plain) : Ftx.CheckCrc(plain);
    }
}

/// <summary>Leistung einer eigenen Sendung als fertiger Text; steht erst nach ihrem Ende fest, bis dahin leer.</summary>
internal sealed class TxPowerNote
{
    internal string Text { get; private set; } = "";

    /// <summary>Gemessen „4,2 W (36 dBm)“, ohne Messwert die am Gerät eingestellte „einst. 10 W (40 dBm)“, sonst leer.</summary>
    internal void Set(string measured, double measuredWatts, int setWatts) =>
        Text = measured.Length > 0 ? measured + Dbm(measuredWatts) : setWatts > 0 ? L.F("einst. {0} W", setWatts) + Dbm(setWatts) : "";

    private static string Dbm(double watts) => watts > 0 ? $" ({Math.Round(10 * Math.Log10(watts * 1000)):0} dBm)" : ""; // 0 W hat keinen dBm-Wert
}

/// <summary>Eine empfangene FT8- oder FT4-Meldung.</summary>
internal sealed record FtxSpot(string Mode, DateTimeOffset Time, int Snr, double Dt, double AudioHz, string Message)
{
    /// <summary>Nur bei eigenen Sendungen.</summary>
    internal TxPowerNote? Power { get; init; }
    /// <summary>Nur JS8: Inhalt des Rahmens und Geschwindigkeit.</summary>
    internal Js8Frame? Js8 { get; init; }
    internal FtxProtocol? Js8Speed { get; init; }
    internal string Line => string.Create(CultureInfo.InvariantCulture,
        $"{Time:HHmmss} {Snr,4} {Dt,5:0.0;-0.0;0.0} {AudioHz,5:0} {(Mode == "FT4" ? '+' : '~')}  {Message}\n");
}

/// <summary>
/// Erzeugt das Sendesignal: FT8 79 Töne (6,25 Hz, 0,16 s, GFSK BT 2), FT4 105 Töne (20,83 Hz, 48 ms, GFSK BT 1),
/// mit weichem Ein-/Ausblenden. Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard).
/// </summary>
internal static class FtxEncoder
{
    /// <summary>Text → Töne; null, wenn sich der Text nicht kodieren lässt.</summary>
    internal static byte[]? Tones(FtxProtocol protocol, string message, FtxCallHash? table = null) =>
        Ftx.Pack(message, table) is { } payload ? protocol.TonesFor(payload) : null;

    /// <summary>Audio (-1 … 1); Ton 0 liegt bei baseHz.</summary>
    internal static float[] Audio(FtxProtocol protocol, byte[] tones, int sampleRate, double baseHz, double amplitude = 1.0)
    {
        var sps = (int)Math.Round(sampleRate * protocol.SymbolPeriod);
        var phases = Phases(protocol, tones, sps, sampleRate, baseHz);
        var wave = phases.Length;
        var signal = new float[wave];
        for (var k = 0; k < wave; k++) signal[k] = (float)(amplitude * Math.Sin(phases[k]));
        // FT8: 1/8 Symbol, FT4: ganzes Rampensymbol
        var ramp = protocol.IsFt4 ? sps : sps / 8;
        for (var i = 0; i < ramp; i++)
        {
            var env = (float)((1 - Math.Cos(Math.PI * i / ramp)) / 2);
            signal[i] *= env;
            signal[wave - 1 - i] *= env;
        }
        return signal;
    }

    /// <summary>Phasenverlauf (rad) des GFSK-Signals mit sps Abtastwerten je Symbol.</summary>
    internal static double[] Phases(FtxProtocol protocol, byte[] tones, int sps, double sampleRate, double baseHz)
    {
        var count = tones.Length;
        var dphi = new double[(count + 2) * sps];
        var peak = 2 * Math.PI / sps;
        Array.Fill(dphi, 2 * Math.PI * baseHz / sampleRate);
        var pulse = Pulse(sps, protocol.Bt);
        for (var i = 0; i < count; i++)
            for (var j = 0; j < 3 * sps; j++) dphi[i * sps + j] += peak * tones[i] * pulse[j];
        // gedachte Töne vor dem ersten und nach dem letzten Symbol
        for (var j = 0; j < 2 * sps; j++)
        {
            dphi[j] += peak * pulse[j + sps] * tones[0];
            dphi[j + count * sps] += peak * pulse[j] * tones[count - 1];
        }
        var phases = new double[count * sps];
        double phi = 0;
        for (var k = 0; k < phases.Length; k++)
        {
            phases[k] = phi;
            phi = (phi + dphi[k + sps]) % (2 * Math.PI);
        }
        return phases;
    }

    private static double[] Pulse(int sps, double bt)
    {
        const double k = 5.336446256636997; // π·√(2/ln 2)
        var pulse = new double[3 * sps];
        for (var i = 0; i < pulse.Length; i++)
        {
            var t = i / (double)sps - 1.5;
            pulse[i] = (Erf(k * bt * (t + 0.5)) - Erf(k * bt * (t - 0.5))) / 2;
        }
        return pulse;
    }

    /// <summary>Fehlerfunktion (Abramowitz/Stegun 7.1.26, Fehler &lt; 1,5·10⁻⁷).</summary>
    private static double Erf(double x)
    {
        var sign = Math.Sign(x);
        x = Math.Abs(x);
        var t = 1 / (1 + 0.3275911 * x);
        var y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return sign * y;
    }
}

/// <summary>
/// FT8/FT4-Empfang: Audio wird auf die interne Rate umgesetzt und im Takt der PC-Uhr (UTC) gesammelt.
/// Kurz nach Sendeschluss und nochmals am Taktende: Wasserfall (2-fach überabgetastet in Zeit und Frequenz), Costas-Suche, LDPC, CRC.
/// </summary>
internal sealed class FtxDecoder
{
    private const int TimeOsr = 2, FreqOsr = 2;
    private const int MaxCandidates = 250, MaxCandidatesJs8 = 100, LdpcIterations = 30;
    private const float MinScore = 6;

    private readonly FtxProtocol _p;
    private readonly int _nfft, _slotSamples, _blocks, _minBin, _numBins, _blockStride;
    private readonly double[] _window;
    private readonly Transform _transform, _slotTransform, _basebandTransform;
    private readonly int _inputRate;
    private readonly FtxCallHash _calls;
    private readonly Biquad _lp1, _lp2;
    private readonly float[] _slot;
    private long _slotNumber = long.MinValue;
    private int _minPosition, _maxPosition;
    private double _prevInput, _nextOut, _inputIndex;
    private double _anchorUnix = double.NaN;
    private long _outCount;
    // Vorab-Auswertung kurz nach Sendeschluss: So bleibt Zeit, noch im direkt folgenden Takt zu antworten
    private const double EarlyMargin = 0.4;
    private readonly int _earlyPosition;
    private bool _earlyDone;
    private Task _decode = Task.CompletedTask;
    private volatile bool _finalQueued;
    private DateTimeOffset _reportedSlot;
    private readonly HashSet<string> _reported = [];          // im laufenden Takt schon gemeldet
    private readonly List<FtxSpot> _reportedSpots = [];

    /// <summary>Für Datei-Wiedergabe und Tests: Takte synchron statt im Hintergrund auswerten.</summary>
    internal bool DecodeSynchronously { get; init; }

    public event Action<string>? TextDecoded;
    public event Action<string>? StatusChanged;
    public event Action<FtxSpot>? SpotDecoded;
    /// <summary>Alle Meldungen eines Takts sind gemeldet (Taktbeginn); je Takt meist zweimal: vorab (false) und am Taktende (true).</summary>
    public event Action<DateTimeOffset, bool>? SlotDecoded;
    /// <summary>Meldungen zeigen übereinstimmend einen großen Zeitversatz (Median DT in Sekunden).</summary>
    public event Action<double>? ClockSuspect;

    /// <param name="calls">Gehörte Rufzeichen; gemeinsam benutzt bleiben sie über einen Neustart des Empfangs hinaus bekannt.</param>
    public FtxDecoder(int inputRate, FtxProtocol protocol, FtxCallHash? calls = null)
    {
        _calls = calls ?? new();
        _p = protocol;
        _inputRate = inputRate;
        _nfft = 2 * protocol.SymbolSamples;
        _slotSamples = (int)Math.Round(protocol.Rate * protocol.SlotSeconds);
        _blocks = (int)(protocol.SlotSeconds / protocol.SymbolPeriod);
        _minBin = (int)(200 * protocol.SymbolPeriod);
        var maxBin = (int)(3000 * protocol.SymbolPeriod) + 1;
        _numBins = maxBin - _minBin;
        _blockStride = TimeOsr * FreqOsr * _numBins;
        _slot = new float[_slotSamples];
        _minPosition = _slotSamples;
        _earlyPosition = (int)(protocol.Rate * (protocol.StartDelay + protocol.SignalSeconds + EarlyMargin));
        _window = Enumerable.Range(0, _nfft).Select(i => 2.0 / _nfft * Math.Pow(Math.Sin(Math.PI * i / _nfft), 2)).ToArray();
        _transform = new Transform(_nfft);
        var slotSize = 1;
        while (slotSize < _slotSamples) slotSize *= 2;
        _slotTransform = new Transform(slotSize);
        _basebandTransform = new Transform(slotSize / (protocol.SymbolSamples / BasebandSymbol));
        // Butterworth 4. Ordnung bei 3,4 kHz vor dem Umsetzen auf die interne Rate
        _lp1 = new Biquad(inputRate, 3400, .541196100146197);
        _lp2 = new Biquad(inputRate, 3400, 1.306562964876377);
    }

    /// <summary>Live-Eingang: Zeit aus der PC-Uhr.</summary>
    public void Process(short[] samples) =>
        ProcessAt(samples, TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - samples.Length / (double)_inputRate);

    /// <summary>Samples mit Startzeit des ersten Samples (Unix-Sekunden, UTC).</summary>
    public void ProcessAt(short[] samples, double unixStartSeconds)
    {
        var floats = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) floats[i] = samples[i] / 32768f;
        ProcessAt(floats, unixStartSeconds);
    }

    internal void ProcessAt(float[] samples, double unixStartSeconds)
    {
        if (samples.Length == 0) return;
        // gleichmäßige Zeitachse: nur neu ausrichten, wenn die Uhr mehr als 0,25 s abweicht (Aussetzer, Uhrsprung)
        var expected = _anchorUnix + _outCount / _p.Rate;
        if (double.IsNaN(_anchorUnix) || Math.Abs(expected - unixStartSeconds) > 0.25)
        {
            _anchorUnix = unixStartSeconds;
            _outCount = 0;
            _inputIndex = 0;
            _nextOut = 0;
        }
        var step = _inputRate / _p.Rate;
        foreach (var raw in samples)
        {
            var value = _lp2.Process(_lp1.Process(raw));
            while (_nextOut <= _inputIndex)
            {
                var frac = 1 - (_inputIndex - _nextOut);
                var interpolated = _prevInput + (value - _prevInput) * frac;
                Store((float)interpolated, _anchorUnix + _outCount / _p.Rate);
                _outCount++;
                _nextOut += step;
            }
            _prevInput = value;
            _inputIndex++;
        }
    }

    /// <summary>Wertet einen angefangenen Takt sofort aus (Ende einer Datei-Wiedergabe, Test).</summary>
    internal void Flush()
    {
        if (_slotNumber == long.MinValue || !Complete()) return;
        StartDecode(true);
        _slotNumber = long.MinValue;
    }

    /// <summary>Takt brauchbar: Anfang bis 1 s und Ende bis kurz vor Sendeschluss (0,5 s + Signaldauer) vorhanden.</summary>
    private bool Complete() =>
        _minPosition < _p.Rate * 1.0 && _maxPosition > _p.Rate * (_p.StartDelay + _p.SignalSeconds - 0.3);

    private void Store(float value, double unixSeconds)
    {
        var slot = (long)Math.Floor(unixSeconds / _p.SlotSeconds);
        if (slot != _slotNumber)
        {
            if (_slotNumber != long.MinValue && Complete()) StartDecode(true);
            Array.Clear(_slot);
            _minPosition = _slotSamples;
            _maxPosition = 0;
            _slotNumber = slot;
            _earlyDone = false;
        }
        var position = (int)Math.Round((unixSeconds - slot * _p.SlotSeconds) * _p.Rate);
        if (position < 0 || position >= _slotSamples) return;
        _slot[position] = value;
        _minPosition = Math.Min(_minPosition, position);
        _maxPosition = Math.Max(_maxPosition, position);
        // JS8 antwortet nicht im nächsten Takt und wertet vier Geschwindigkeiten aus: einmal am Taktende genügt
        if (!_p.IsJs8 && !_earlyDone && position >= _earlyPosition)
        {
            _earlyDone = true;
            if (Complete()) StartDecode(false);
        }
    }

    /// <summary>
    /// Takt auswerten, nacheinander im Hintergrund. Ist der Rechner noch beschäftigt, entfällt die Vorab-Auswertung;
    /// die am Taktende wartet (höchstens eine), damit keine Meldung verloren geht.
    /// </summary>
    private void StartDecode(bool final)
    {
        if (!_decode.IsCompleted && (!final || _finalQueued)) return;
        var copy = (float[])_slot.Clone();
        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(_slotNumber * _p.SlotSeconds * 1000));
        if (DecodeSynchronously) { DecodeSlot(copy, time, final); return; }
        if (final) _finalQueued = true;
        _decode = _decode.ContinueWith(_ =>
        {
            if (final) _finalQueued = false;
            DecodeSlot(copy, time, final);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ Auswertung eines Takts

    private const int Passes = 3;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>
    /// Bis zu drei Durchgänge: Gelesene Signale werden vom Audio abgezogen, damit schwächere darunter sichtbar werden.
    /// </summary>
    internal void DecodeSlot(float[] audio, DateTimeOffset time, bool final)
    {
        if (time != _reportedSlot)
        {
            _reportedSlot = time;
            _reported.Clear();
            _reportedSpots.Clear();
        }
        audio = (float[])audio.Clone();
        var found = new List<FtxSpot>();
        var seen = new HashSet<string>();
        for (var pass = 0; pass < Passes; pass++)
        {
            var mag = Waterfall(audio);
            var noise = NoiseLevel(mag);
            var candidates = FindCandidates(mag);
            var spectrum = SlotSpectrum(audio);
            var results = candidates.AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(c => DecodeCandidate(spectrum, c)).ToList();
            var fresh = false;
            // JS8 ist hart umgetastet: Starke Signale lassen sich auch aus ihren Nebenausläufern lesen. Der stärkste Fund hat die richtige Tonhöhe
            var order = Enumerable.Range(0, results.Count);
            if (_p.IsJs8) order = order.Where(i => results[i] is not null).OrderByDescending(i => Energy(mag, candidates[i], _p.TonesFor(results[i]!.Payload)).Sum);
            foreach (var i in order.ToArray())
            {
                if (results[i] is not { } result || !seen.Add(Convert.ToHexString(result.Payload))) continue;
                var js8 = _p.IsJs8 ? Js8Text.Read(result.Payload) : null;
                if ((_p.IsJs8 ? js8 is null ? null : js8.ToString() : Ftx.Unpack(result.Payload, _calls)) is not { } text || text.Length == 0) continue;
                var tones = _p.TonesFor(result.Payload);
                var dt = Math.Round(result.Start - _p.StartDelay, 1);
                if (dt == 0) dt = 0; // kein "-0.0"
                if (_reported.Add(Convert.ToHexString(result.Payload))) found.Add(new FtxSpot(_p.Name, time, Snr(mag, candidates[i], tones, noise), dt, Math.Round(result.Hz), text) { Js8 = js8, Js8Speed = _p.IsJs8 ? _p : null });
                Subtract(audio, tones, result.Hz, result.Start);
                fresh = true;
            }
            if (!fresh) break;
        }
        found.Sort((a, b) => a.AudioHz.CompareTo(b.AudioHz));
        foreach (var spot in found)
        {
            TextDecoded?.Invoke(spot.Line);
            SpotDecoded?.Invoke(spot);
        }
        _reportedSpots.AddRange(found);
        Status(time, _reportedSpots, final);
        SlotDecoded?.Invoke(time, final);
    }

    /// <summary>Gelesene Meldung: Frequenz von Ton 0 (Hz) und Signalbeginn ab Taktanfang (s).</summary>
    private sealed record Result(byte[] Payload, double Hz, double Start);

    private const int BasebandSymbol = 32;                // Abtastwerte je Symbol nach dem Herausfiltern

    /// <summary>Spektrum des ganzen Takts; daraus wird jeder Kandidat schmalbandig herausgeschnitten.</summary>
    private (double[] Re, double[] Im) SlotSpectrum(float[] audio)
    {
        var size = _slotTransform.Size;
        var re = new double[size];
        var im = new double[size];
        for (var i = 0; i < audio.Length; i++) re[i] = audio[i];
        _slotTransform.Run(re, im);
        return (re, im);
    }

    private Result? DecodeCandidate((double[] Re, double[] Im) spectrum, Candidate c)
    {
        // Schmalband: Ton 0 liegt bei 0 Hz, 32 Werte je Symbol
        var size = _slotTransform.Size;
        var n = _basebandTransform.Size;
        var hz = (_minBin + c.FreqOffset + c.FreqSub / (double)FreqOsr) * _p.ToneSpacing;
        var center = (int)Math.Round(hz * size / _p.Rate);
        hz = center * _p.Rate / size;
        var re = new double[n];
        var im = new double[n];
        var perTone = _p.ToneSpacing * size / _p.Rate;
        int low = -(int)(1.6 * perTone), high = (int)((_p.Tones + .6) * perTone), edge = (int)(.5 * perTone);
        for (var k = low; k <= high; k++)
        {
            var bin = center + k;
            if (bin <= 0 || bin >= size / 2) continue;
            var fade = Math.Min(1, Math.Min(k - low, high - k) / (double)edge);
            fade = .5 - .5 * Math.Cos(Math.PI * fade);
            var target = (k + n) % n;
            // Rücktransformation über die konjugierte Hintransformation
            re[target] = spectrum.Re[bin] * fade;
            im[target] = -spectrum.Im[bin] * fade;
        }
        _basebandTransform.Run(re, im);
        for (var i = 0; i < n; i++) im[i] = -im[i];

        // Zeit und Frequenz genau bestimmen: Costas-Folgen je Gruppe phasenrichtig aufsummiert
        var start = (int)Math.Round((c.TimeOffset + c.TimeSub / (double)TimeOsr - 1) * BasebandSymbol);
        double bestPower = -1, bestShift = 0;
        var bestStart = start;
        void Search(int range, int step, double shiftRange, double shiftStep)
        {
            var (s0, f0) = (bestStart, bestShift);
            for (var f = -shiftRange; f <= shiftRange + 1e-9; f += shiftStep)
                for (var s = -range; s <= range; s += step)
                {
                    var power = SyncPower(re, im, s0 + s, f0 + f);
                    if (power <= bestPower) continue;
                    (bestPower, bestStart, bestShift) = (power, s0 + s, f0 + f);
                }
        }
        Search(12, 3, .375, .075);                        // Frequenz in Tonabständen
        Search(2, 1, .05, .025);

        // Komplexe Tonwerte aller Symbole
        var tones = _p.Tones;
        var cr = new double[_p.TotalSymbols, 8];
        var ci = new double[_p.TotalSymbols, 8];
        for (var symbol = 0; symbol < _p.TotalSymbols; symbol++)
            for (var tone = 0; tone < tones; tone++)
                (cr[symbol, tone], ci[symbol, tone]) = Correlate(re, im, bestStart, symbol, tone + bestShift);
        // Mindestens 7 der 21 bzw. 16 Sync-Symbole müssen als stärkster Ton stehen (Zufall: im Mittel 3 bis 4)
        int groups = _p.IsFt4 ? 4 : 3, length = _p.IsFt4 ? 4 : 7, hits = 0;
        for (var g = 0; g < groups; g++)
            for (var k = 0; k < length; k++)
            {
                var (symbol, expected) = _p.SyncSymbol(g, k);
                double top = -1;
                var at = 0;
                for (var t = 0; t < tones; t++)
                {
                    var p = cr[symbol, t] * cr[symbol, t] + ci[symbol, t] * ci[symbol, t];
                    if (p > top) { top = p; at = t; }
                }
                if (at == expected) hits++;
            }
        if (hits < 7) return null;

        var plain = new byte[Ftx.N];
        var combined = new float[Ftx.N];
        var llr = new float[Ftx.N];
        byte[]? payload = null;
        // Je mehr Symbole phasenrichtig zusammengefasst werden, desto empfindlicher, aber desto störanfälliger gegen Drift
        foreach (var span in _p.IsFt4 ? new[] { 1, 2, 4 } : new[] { 1, 2, 3 })
        {
            GroupLikelihood(cr, ci, span, llr);
            Normalize(llr);
            for (var i = 0; i < llr.Length; i++) combined[i] += llr[i];
            if ((payload = _p.Decode(llr, LdpcIterations, plain)) is not null) break;
        }
        if (payload is null)
        {
            Normalize(combined);
            payload = _p.Decode(combined, LdpcIterations, plain);
            if (payload is null && hits >= (_p.IsJs8 ? Js8OsdMinimumHits : OsdMinimumHits)) payload = _p.DecodeOsd(combined, plain, _p.IsJs8 ? Js8OsdMaximumDistance : OsdMaximumDistance);
        }
        if (payload is null || payload.All(b => b == 0)) return null;
        if (_p.IsFt4) Ftx.Ft4Scramble(payload);
        return new Result(payload, hz + bestShift * _p.ToneSpacing, bestStart * _p.SymbolPeriod / BasebandSymbol);
    }

    // Schwellen der Nachdekodierung: Rauschen allein ergab damit im Prüfstand in 400 Takten keine Meldung
    private const double OsdMaximumDistance = .11;
    private const int OsdMinimumHits = 9;
    // JS8 hat nur eine CRC mit 12 Bit, daher strenger
    private const double Js8OsdMaximumDistance = .08;
    private const int Js8OsdMinimumHits = 10;

    private double SyncPower(double[] re, double[] im, int start, double shift)
    {
        double power = 0;
        int groups = _p.IsFt4 ? 4 : 3, length = _p.IsFt4 ? 4 : 7;
        for (var g = 0; g < groups; g++)
        {
            double sr = 0, si = 0;
            for (var k = 0; k < length; k++)
            {
                var (symbol, tone) = _p.SyncSymbol(g, k);
                var (r, i) = Correlate(re, im, start, symbol, tone + shift);
                sr += r;
                si += i;
            }
            power += Math.Sqrt(sr * sr + si * si);
        }
        return power;
    }

    /// <summary>Korrelation eines Symbols mit einem Ton (in Tonabständen); Phase bezogen auf den Signalbeginn.</summary>
    private static (double Re, double Im) Correlate(double[] re, double[] im, int start, int symbol, double tone)
    {
        var step = -2 * Math.PI * tone / BasebandSymbol;
        var phase = step * symbol * BasebandSymbol;
        double wr = Math.Cos(phase), wi = Math.Sin(phase), cos = Math.Cos(step), sin = Math.Sin(step), sr = 0, si = 0;
        var offset = start + symbol * BasebandSymbol;
        for (var i = 0; i < BasebandSymbol; i++)
        {
            var p = offset + i;
            if (p >= 0 && p < re.Length)
            {
                sr += re[p] * wr - im[p] * wi;
                si += re[p] * wi + im[p] * wr;
            }
            var next = wr * cos - wi * sin;
            wi = wr * sin + wi * cos;
            wr = next;
        }
        return (sr, si);
    }

    /// <summary>Weiche Bits aus Gruppen von span aufeinanderfolgenden Symbolen (Töne phasenrichtig addiert).</summary>
    private void GroupLikelihood(double[,] cr, double[,] ci, int span, float[] llr)
    {
        var bitsPerSymbol = _p.IsFt4 ? 2 : 3;
        var gray = _p.Gray;
        const int block = 29;
        var blocks = _p.IsFt4 ? 3 : 2;
        var one = new double[bitsPerSymbol * span];
        var zero = new double[bitsPerSymbol * span];
        for (var b = 0; b < blocks; b++)
        {
            var firstSymbol = _p.IsFt4 ? 5 + 33 * b : 7 + 36 * b;
            for (var k = 0; k < block; k += span)
            {
                // Am Blockende rückt die Gruppe zurück, die schon bestimmten Bits bleiben
                var begin = Math.Min(k, block - span);
                var bits = bitsPerSymbol * span;
                Array.Fill(one, -1);
                Array.Fill(zero, -1);
                for (var value = 0; value < 1 << bits; value++)
                {
                    double r = 0, i = 0;
                    for (var s = 0; s < span; s++)
                    {
                        var tone = gray[value >> (bitsPerSymbol * (span - 1 - s)) & ((1 << bitsPerSymbol) - 1)];
                        r += cr[firstSymbol + begin + s, tone];
                        i += ci[firstSymbol + begin + s, tone];
                    }
                    var amplitude = Math.Sqrt(r * r + i * i);
                    for (var bit = 0; bit < bits; bit++)
                    {
                        if ((value >> (bits - 1 - bit) & 1) != 0) { if (amplitude > one[bit]) one[bit] = amplitude; }
                        else if (amplitude > zero[bit]) zero[bit] = amplitude;
                    }
                }
                for (var bit = (k - begin) * bitsPerSymbol; bit < bits; bit++)
                    llr[(b * block + begin) * bitsPerSymbol + bit] = (float)(one[bit] - zero[bit]);
            }
        }
    }

    /// <summary>Gelesenes Signal nachbilden und abziehen; Betrag und Phase folgen dem Empfang (Mittel über rund 0,3 s).</summary>
    private void Subtract(float[] audio, byte[] tones, double hz, double startSeconds)
    {
        var phases = FtxEncoder.Phases(_p, tones, _p.SymbolSamples, _p.Rate, hz);
        var start = (int)Math.Round(startSeconds * _p.Rate);
        var length = phases.Length;
        var productRe = new double[length + 1];
        var productIm = new double[length + 1];
        for (var i = 0; i < length; i++)
        {
            var p = start + i;
            var x = p >= 0 && p < audio.Length ? audio[p] : 0;
            productRe[i + 1] = productRe[i] + x * Math.Cos(phases[i]);
            productIm[i + 1] = productIm[i] - x * Math.Sin(phases[i]);
        }
        var half = (int)(_p.Rate * (_p.IsFt4 ? .1 : .16));
        for (var i = 0; i < length; i++)
        {
            var p = start + i;
            if (p < 0 || p >= audio.Length) continue;
            int from = Math.Max(0, i - half), to = Math.Min(length, i + half);
            // reelles Audio: halbe Amplitude im Produkt, daher Faktor 2
            var a = 2 * (productRe[to] - productRe[from]) / (to - from);
            var b = 2 * (productIm[to] - productIm[from]) / (to - from);
            audio[p] -= (float)(a * Math.Cos(phases[i]) - b * Math.Sin(phases[i]));
        }
    }

    private void Status(DateTimeOffset time, List<FtxSpot> found, bool final)
    {
        if (!final && found.Count == 0) return; // „0 Meldungen“ steht erst am Taktende fest
        if (final && (found.Count >= 2 || found.Count == 1 && Math.Abs(found[0].Dt) > 0.9))
        {
            var dts = found.Select(s => s.Dt).OrderBy(d => d).ToList();
            var median = dts[dts.Count / 2];
            // viele Meldungen mit gleichem großen Zeitversatz: Seite prüft die Uhr per Zeitserver
            if (Math.Abs(median) > 0.9) ClockSuspect?.Invoke(median);
        }
        StatusChanged?.Invoke(L.F("{0} {1:HH:mm:ss} UTC · {2} Meldung(en)", _p.Name, time, found.Count));
    }

    private readonly record struct Candidate(float Score, int TimeOffset, int TimeSub, int FreqOffset, int FreqSub);

    private int BaseIndex(Candidate c) => ((c.TimeOffset * TimeOsr + c.TimeSub) * FreqOsr + c.FreqSub) * _numBins + c.FreqOffset;

    /// <summary>Betrag in dB je (Block, Zeit-Unterschritt, Frequenz-Unterschritt, Ton-Bin).</summary>
    private float[] Waterfall(float[] audio)
    {
        var mag = new float[_blocks * _blockStride];
        var re = new double[_nfft];
        var im = new double[_nfft];
        var offset = 0;
        var sub = _p.SymbolSamples / TimeOsr;
        for (var block = 0; block < _blocks; block++)
            for (var ts = 0; ts < TimeOsr; ts++)
            {
                // Fenster (2 Symbole lang) endet am Ende des aktuellen Unterschritts
                var start = block * _p.SymbolSamples + (ts + 1) * sub - _nfft;
                for (var i = 0; i < _nfft; i++)
                {
                    var p = start + i;
                    re[i] = p >= 0 && p < audio.Length ? audio[p] * _window[i] : 0;
                    im[i] = 0;
                }
                _transform.Run(re, im);
                for (var fsub = 0; fsub < FreqOsr; fsub++)
                    for (var bin = _minBin; bin < _minBin + _numBins; bin++)
                    {
                        var src = bin * FreqOsr + fsub;
                        mag[offset++] = (float)(10 * Math.Log10(1e-12 + re[src] * re[src] + im[src] * im[src]));
                    }
            }
        return mag;
    }

    private List<Candidate> FindCandidates(float[] mag)
    {
        var list = new List<Candidate>();
        for (var tsub = 0; tsub < TimeOsr; tsub++)
            for (var fsub = 0; fsub < FreqOsr; fsub++)
                for (var toff = -(int)(1.6 / _p.SymbolPeriod); toff < (int)((_p.IsFt4 ? 2.3 : _p.IsJs8 ? _p.SlotSeconds - _p.SignalSeconds + .5 : 3.2) / _p.SymbolPeriod); toff++)
                    for (var foff = 0; foff + _p.Tones - 1 < _numBins; foff++)
                    {
                        var c = new Candidate(0, toff, tsub, foff, fsub);
                        var score = SyncScore(mag, c);
                        if (score >= MinScore) list.Add(c with { Score = score });
                    }
        list.Sort((a, b) => b.Score.CompareTo(a.Score));
        var most = _p.IsJs8 ? MaxCandidatesJs8 : MaxCandidates;
        if (list.Count > most) list.RemoveRange(most, list.Count - most);
        return list;
    }

    /// <summary>Costas-Sync: erwarteter Ton gegen Nachbartöne und Nachbarsymbole (Einheit wie ft8_lib: 0,5 dB).</summary>
    private float SyncScore(float[] mag, Candidate c)
    {
        float score = 0;
        var count = 0;
        var baseIndex = BaseIndex(c);
        int groups = _p.IsFt4 ? 4 : 3, length = _p.IsFt4 ? 4 : 7;
        for (var m = 0; m < groups; m++)
            for (var k = 0; k < length; k++)
            {
                var (block, sm) = _p.SyncSymbol(m, k);
                var abs = c.TimeOffset + block;
                if (abs < 0) continue;
                if (abs >= _blocks) break;
                var p = baseIndex + block * _blockStride;
                var v = mag[p + sm];
                if (sm > 0) { score += v - mag[p + sm - 1]; count++; }
                if (sm < _p.Tones - 1) { score += v - mag[p + sm + 1]; count++; }
                if (k > 0 && abs > 0) { score += v - mag[p + sm - _blockStride]; count++; }
                if (k + 1 < length && abs + 1 < _blocks) { score += v - mag[p + sm + _blockStride]; count++; }
            }
        return count > 0 ? 2 * score / count : 0;
    }

    private static void Normalize(float[] llr)
    {
        double sum = 0, sum2 = 0;
        foreach (var v in llr) { sum += v; sum2 += v * v; }
        var variance = (sum2 - sum * sum / llr.Length) / llr.Length;
        if (variance <= 0) return;
        var factor = (float)Math.Sqrt(24 / variance);
        for (var i = 0; i < llr.Length; i++) llr[i] *= factor;
    }

    /// <summary>Rauschleistung je Bin (Median über den ganzen Takt, linear).</summary>
    private static double NoiseLevel(float[] mag)
    {
        var sample = new List<float>(mag.Length / 6);
        for (var i = 0; i < mag.Length; i += 7) sample.Add(mag[i]);
        sample.Sort();
        // Median einer Exponentialverteilung liegt um ln 2 unter dem Mittelwert
        return Math.Pow(10, sample[sample.Count / 2] / 10.0) / Math.Log(2);
    }

    /// <summary>Summe der Leistung in den gesendeten Tönen und Zahl der Symbole dazu.</summary>
    private (double Sum, int Count) Energy(float[] mag, Candidate c, byte[] tones)
    {
        var baseIndex = BaseIndex(c);
        double signal = 0;
        var count = 0;
        for (var sym = 0; sym < tones.Length; sym++)
        {
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= _blocks) continue;
            if (_p.IsFt4 && (sym == 0 || sym == tones.Length - 1)) continue; // Rampensymbole
            signal += Math.Pow(10, mag[baseIndex + sym * _blockStride + tones[sym]] / 10.0);
            count++;
        }
        return (signal, count);
    }

    /// <summary>Signal-Rausch-Abstand in 2,5 kHz Bandbreite wie in WSJT-X üblich (Näherung).</summary>
    private int Snr(float[] mag, Candidate c, byte[] tones, double noise)
    {
        var baseIndex = BaseIndex(c);
        var (signal, count) = Energy(mag, c, tones);
        // Rauschen örtlich schätzen (±40 Ton-Bins um das Signal, ohne dessen 8 Töne): Ein globaler Median über 200–3000 Hz
        // liegt bei schmalem Empfangsfilter im stummen Bereich und ergab viel zu hohe Werte (+30 dB).
        var local = new List<float>();
        var rowStart = baseIndex - c.FreqOffset;
        for (var sym = 0; sym < tones.Length; sym += 2)
        {
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= _blocks) continue;
            var row = rowStart + sym * _blockStride;
            for (var bin = Math.Max(0, c.FreqOffset - 40); bin < Math.Min(_numBins, c.FreqOffset + 48); bin++)
                if (bin < c.FreqOffset - 1 || bin > c.FreqOffset + 8) local.Add(mag[row + bin]);
        }
        if (local.Count >= 40)
        {
            local.Sort();
            noise = Math.Pow(10, local[local.Count / 2] / 10.0) / Math.Log(2);
        }
        if (count == 0 || noise <= 0) return -30;
        var s = Math.Max(signal / count - noise, noise * 1e-3);
        // Hann-Fenster über zwei Symbole: Rauschbandbreite je Bin 1,5 × Rate / Nfft; +1 dB Abgleich mit Testsignalen
        var snr = 10 * Math.Log10(s / noise) + 10 * Math.Log10(1.5 * _p.Rate / _nfft / 2500.0) + 1;
        return (int)Math.Round(Math.Clamp(snr, -30, 30));
    }

    /// <summary>FFT fester Größe (Zweierpotenz); Run überschreibt die Eingabe.</summary>
    internal sealed class Transform
    {
        internal readonly int Size;
        private readonly double[] _cos, _sin;

        internal Transform(int size)
        {
            Size = size;
            _cos = Enumerable.Range(0, size / 2).Select(i => Math.Cos(-2 * Math.PI * i / size)).ToArray();
            _sin = Enumerable.Range(0, size / 2).Select(i => Math.Sin(-2 * Math.PI * i / size)).ToArray();
        }

        internal void Run(double[] re, double[] im)
        {
            var n = Size;
            for (int i = 1, j = 0; i < n; i++)
            {
                var bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (var len = 2; len <= n; len <<= 1)
            {
                var stride = n / len;
                for (var i = 0; i < n; i += len)
                    for (var k = 0; k < len / 2; k++)
                    {
                        double wc = _cos[k * stride], ws = _sin[k * stride];
                        var a = i + k;
                        var b = a + len / 2;
                        var tr = re[b] * wc - im[b] * ws;
                        var ti = re[b] * ws + im[b] * wc;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
            }
        }
    }

    private sealed class Biquad
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;

        public Biquad(double rate, double cutoff, double q)
        {
            var w = 2 * Math.PI * cutoff / rate;
            var alpha = Math.Sin(w) / (2 * q);
            var cos = Math.Cos(w);
            var a0 = 1 + alpha;
            _b0 = (1 - cos) / 2 / a0;
            _b1 = (1 - cos) / a0;
            _b2 = _b0;
            _a1 = -2 * cos / a0;
            _a2 = (1 - alpha) / a0;
        }

        public double Process(double x)
        {
            var y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }
}
