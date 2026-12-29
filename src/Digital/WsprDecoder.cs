// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für TRX-Manager
#nullable enable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Ft991aBackup.Digital;

internal sealed record WsprSettings(int CenterFrequency, int SearchWidth, int MinimumSyncPercent, int StartToleranceMs);

/// <summary>Eine WSPR-Meldung (Typ 1: Rufzeichen, 4er-Locator, Leistung). Drift in Hz vom Anfang bis zum Ende der Sendung, wie bei WSJT-X und wsprnet.org.</summary>
internal sealed record WsprSpot(DateTimeOffset Time, double AudioHz, double Dt, string Call, string Locator, int Dbm, int SyncPercent, double Drift = 0)
{
    /// <summary>Leistung in Watt aus dBm (37 dBm = 5 W).</summary>
    internal double Watts => Math.Pow(10, (Dbm - 30) / 10.0);

    /// <summary>Leistung als „5 W (37 dBm)“, kleine auf eine Stelle gerundet: „0,2 W (23 dBm)“.</summary>
    internal static string PowerText(int dbm)
    {
        double watts = Math.Pow(10, (dbm - 30) / 10.0), step = Math.Pow(10, Math.Floor(Math.Log10(watts) + 1e-9));
        return (watts < 10 ? Math.Round(watts / step) * step : Math.Round(watts)).ToString("0.######", CultureInfo.CurrentCulture) + $" W ({dbm} dBm)";
    }

    internal static WsprSpot? Parse(DateTimeOffset time, double audioHz, double dt, int syncPercent, string message, double drift = 0)
    {
        var p = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 3 || !int.TryParse(p[2], out var dbm)) return null;
        return new WsprSpot(time, audioHz, dt, p[0], p[1], dbm, syncPercent, drift);
    }
}

internal sealed class WsprDecoder
{
    private const int BasebandRate = 375;
    private const int CycleSamples = BasebandRate * 120;
    private const int SymbolSamples = 256;
    private const int SymbolCount = 162;
    private const double ToneSpacing = 12000.0 / 8192.0;
    private const uint Polynomial1 = 0xf2d05351;
    private const uint Polynomial2 = 0xe4613c47;

    private static readonly byte[] Sync =
    [
        1,1,0,0,0,0,0,0,1,0,0,0,1,1,1,0,0,0,1,0,
        0,1,0,1,1,1,1,0,0,0,0,0,0,0,1,0,0,1,0,1,
        0,0,0,0,0,0,1,0,1,1,0,0,1,1,0,1,0,0,0,1,
        1,0,1,0,0,0,0,1,1,0,1,0,1,0,1,0,1,0,0,1,
        0,0,1,0,1,1,0,0,0,1,1,0,1,0,1,0,0,0,1,0,
        0,0,0,0,1,0,0,1,0,0,1,1,1,0,1,1,0,0,1,1,
        0,1,0,0,0,1,1,1,0,0,0,0,0,1,0,1,0,0,1,1,
        0,0,0,0,0,0,0,1,1,0,1,0,1,1,0,0,0,1,1,0,
        0,0
    ];

    private readonly int _sampleRate;
    private readonly WsprSettings _settings;
    private readonly double[] _real = new double[CycleSamples];
    private readonly double[] _imag = new double[CycleSamples];
    private readonly bool[] _filled = new bool[CycleSamples];
    private long _cycle = long.MinValue;
    private int _filledCount;
    private bool _announce;
    private int _minimumIndex = CycleSamples;
    private int _maximumIndex;
    private double _oscillator, _resamplePhase, _sumI, _sumQ;
    private int _sumCount;
    private readonly Biquad _i1, _i2, _q1, _q2;
    private int _decodeBusy;

    /// <summary>Für Datei-Wiedergabe und Tests: Zyklen synchron statt im Hintergrund auswerten.</summary>
    internal bool DecodeSynchronously { get; init; }

    public event Action<string>? TextDecoded;
    public event Action<string>? StatusChanged;
    public event Action<WsprSpot>? SpotDecoded;

    public WsprDecoder(int sampleRate, WsprSettings settings)
    {
        _sampleRate = sampleRate;
        _settings = settings;
        // Butterworth 4. Ordnung vor der Dezimierung auf 375 Hz: Rauschen und Nachbarsignale außerhalb
        // des Suchbereichs dürfen nicht in das WSPR-Band zurückgefaltet werden.
        var cutoff = Math.Clamp(settings.SearchWidth / 2.0 + 25, 60, 170);
        _i1 = new Biquad(sampleRate, cutoff, .541196100146197);
        _i2 = new Biquad(sampleRate, cutoff, 1.306562964876377);
        _q1 = new Biquad(sampleRate, cutoff, .541196100146197);
        _q2 = new Biquad(sampleRate, cutoff, 1.306562964876377);
    }

    internal static string SelfTest()
    {
        const int power = 37;
        var n = PackTestCall("K1ABC");
        var m = PackTestGrid("FN42", power);
        var message = ((ulong)n << 22) | m;
        if (!UnpackMessage(message, out var packedMessage) || !packedMessage.Contains("K1ABC FN42 37 dBm", StringComparison.Ordinal))
            return "Pack/Unpack: " + packedMessage;
        var convolutional = new byte[SymbolCount];
        uint state = 0;
        for (var index = 0; index < 81; index++)
        {
            var bit = index < 50 ? (int)((message >> (49 - index)) & 1) : 0;
            state = (state << 1) | (uint)bit;
            convolutional[index * 2] = (byte)Parity(state & Polynomial1);
            convolutional[index * 2 + 1] = (byte)Parity(state & Polynomial2);
        }
        var interleaved = new byte[SymbolCount];
        var p = 0;
        for (var i = 0; p < SymbolCount; i++)
        {
            var j = ReverseByte((byte)i);
            if (j < SymbolCount) interleaved[j] = convolutional[p++];
        }
        var perfectSoft = Deinterleave(interleaved.Select(bit => bit == 1 ? 10.0 : -10.0).ToArray());
        if (!DecodeConvolutional(perfectSoft, out var decodedBits, out _) || decodedBits != message)
            return $"FEC: {decodedBits:X13} != {message:X13}";

        var real = new double[CycleSamples];
        var imag = new double[CycleSamples];
        const int start = BasebandRate;
        const int baseBin = 8;
        double phase = 0;
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var tone = Sync[symbol] + 2 * interleaved[symbol];
            var frequency = (baseBin + tone) * ToneSpacing;
            for (var i = 0; i < SymbolSamples; i++)
            {
                var index = start + symbol * SymbolSamples + i;
                real[index] = Math.Cos(phase);
                imag[index] = Math.Sin(phase);
                phase += 2 * Math.PI * frequency / BasebandRate;
            }
        }
        var decoder = new WsprDecoder(44100, new WsprSettings(1500, 200, 35, 0));
        string? decoded = null;
        decoder.TextDecoded += text => decoded = text;
        WsprSpot? spot = null;
        decoder.SpotDecoded += s => spot = s;
        decoder.DecodeCycle(real, imag, 0);
        if (decoded?.Contains("K1ABC FN42 37 dBm", StringComparison.Ordinal) != true) return "Audio: " + decoded;
        return spot is { Call: "K1ABC", Locator: "FN42", Dbm: 37 } && Math.Abs(spot.Watts - 5.01) < 0.01 ? "OK" : "Liste: " + spot;
    }

    /// <summary>
    /// WSPR-Typ-1-Meldung (Rufzeichen, 4er-Locator, Leistung in dBm) → 162 Kanalsymbole (0–3).
    /// null bei ungültigem Rufzeichen, Locator oder Leistungswert (erlaubt: 0, 3, 7, 10 … 60 dBm).
    /// </summary>
    internal static byte[]? EncodeSymbols(string callsign, string locator, int dbm)
    {
        var call = callsign.Trim().ToUpperInvariant();
        var grid = locator.Trim().ToUpperInvariant();
        if (call.Length is < 3 or > 6 || grid.Length != 4 || dbm is < 0 or > 60 || (dbm % 10) is not (0 or 3 or 7)) return null;
        if (!char.IsAsciiDigit(call[2]) && char.IsAsciiDigit(call[1])) call = " " + call;
        call = call.PadRight(6);
        if (call.Length != 6 || !char.IsAsciiDigit(call[2])) return null;
        static bool AlnumOrSpace(char c) => c == ' ' || char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c);
        static bool LetterOrSpace(char c) => c == ' ' || char.IsAsciiLetterUpper(c);
        if (!AlnumOrSpace(call[0]) || !char.IsAsciiDigit(call[1]) && !char.IsAsciiLetterUpper(call[1]) ||
            !LetterOrSpace(call[3]) || !LetterOrSpace(call[4]) || !LetterOrSpace(call[5])) return null;
        if (grid[0] is < 'A' or > 'R' || grid[1] is < 'A' or > 'R' || !char.IsAsciiDigit(grid[2]) || !char.IsAsciiDigit(grid[3])) return null;
        static int Code(char value) => value == ' ' ? 36 : char.IsAsciiDigit(value) ? value - '0' : value - 'A' + 10;
        uint n = (uint)Code(call[0]);
        n = n * 36 + (uint)Code(call[1]);
        n = n * 10 + (uint)Code(call[2]);
        n = n * 27 + (uint)(Code(call[3]) - 10);
        n = n * 27 + (uint)(Code(call[4]) - 10);
        n = n * 27 + (uint)(Code(call[5]) - 10);
        return MessageSymbols(((ulong)n << 22) | PackTestGrid(grid, dbm));
    }

    /// <summary>50 Nachrichtenbits → Faltungscode, Verschachtelung und Sync → 162 Kanalsymbole.</summary>
    private static byte[] MessageSymbols(ulong message)
    {
        var symbols = new byte[SymbolCount];
        uint state = 0;
        for (int index = 0, i = 0; index < 81; index++)
        {
            var bit = index < 50 ? (int)((message >> (49 - index)) & 1) : 0;
            state = (state << 1) | (uint)bit;
            foreach (var value in new[] { Parity(state & Polynomial1), Parity(state & Polynomial2) })
            {
                int j;
                do j = ReverseByte((byte)i++); while (j >= SymbolCount);
                symbols[j] = (byte)(Sync[j] + 2 * value);
            }
        }
        return symbols;
    }

    private static uint PackTestCall(string callsign)
    {
        var call = callsign.PadLeft(6);
        static int Code(char value) => value == ' ' ? 36 : char.IsDigit(value) ? value - '0' : value - 'A' + 10;
        uint n = (uint)Code(call[0]);
        n = n * 36 + (uint)Code(call[1]);
        n = n * 10 + (uint)Code(call[2]);
        n = n * 27 + (uint)(Code(call[3]) - 10);
        n = n * 27 + (uint)(Code(call[4]) - 10);
        return n * 27 + (uint)(Code(call[5]) - 10);
    }

    private static uint PackTestGrid(string grid, int power)
    {
        var a = grid[0] - 'A';
        var b = grid[1] - 'A';
        var c = grid[2] - '0';
        var d = grid[3] - '0';
        return (uint)(((179 - 10 * a - c) * 180 + 10 * b + d) * 128 + power + 64);
    }

    /// <summary>Live-Eingang: Zeitstempel aus der Systemuhr (NTP-Abgleich über SystemMonitor).</summary>
    public void Process(short[] samples) =>
        ProcessAt(samples, TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - samples.Length / (double)_sampleRate);

    /// <summary>
    /// Verarbeitet Samples mit ausdrücklicher Startzeit des ersten Samples (Unix-Sekunden, UTC).
    /// Damit lassen sich Aufnahmen mit bekannter Slotzeit wiedergeben (Datei, Test).
    /// </summary>
    public void ProcessAt(short[] samples, double unixStartSeconds)
    {
        for (var n = 0; n < samples.Length; n++)
        {
            var value = samples[n] / 32768.0;
            _oscillator += 2 * Math.PI * _settings.CenterFrequency / _sampleRate;
            if (_oscillator >= 2 * Math.PI) _oscillator -= 2 * Math.PI;
            _sumI += _i2.Process(_i1.Process(value * Math.Cos(_oscillator)));
            _sumQ += _q2.Process(_q1.Process(-value * Math.Sin(_oscillator)));
            _sumCount++;
            _resamplePhase += BasebandRate;
            if (_resamplePhase < _sampleRate) continue;
            _resamplePhase -= _sampleRate;
            // Mittelwert über das Ausgabeintervall (Boxcar) als zweite Dezimierungsstufe.
            StoreBaseband(_sumI / _sumCount, _sumQ / _sumCount, unixStartSeconds + n / (double)_sampleRate);
            _sumI = _sumQ = 0;
            _sumCount = 0;
        }
    }

    /// <summary>Letzten Zyklus (Basisband) speichern, damit ein Fehlschlag nachträglich mit --wspr-zyklus geprüft werden kann.</summary>
    private void SaveCycle(double[] real, double[] imag, long cycle)
    {
        try
        {
            var file = AppPaths.WindowFile("wspr-letzter-zyklus.bin");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(file));
            w.Write(cycle); w.Write(_settings.CenterFrequency); w.Write(_settings.SearchWidth); w.Write(real.Length);
            for (var i = 0; i < real.Length; i++) { w.Write(real[i]); w.Write(imag[i]); }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Entwickler-Hilfe: gespeicherten Zyklus erneut auswerten und Ergebnis ausgeben.</summary>
    internal static void DecodeSavedCycle(string path, System.IO.TextWriter log)
    {
        using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path));
        long cycle = r.ReadInt64(); int center = r.ReadInt32(), width = r.ReadInt32(), n = r.ReadInt32();
        var real = new double[n]; var imag = new double[n];
        for (var i = 0; i < n; i++) { real[i] = r.ReadDouble(); imag[i] = r.ReadDouble(); }
        var d = new WsprDecoder(12000, new WsprSettings(center, width, 20, 2000)) { DecodeSynchronously = true };
        d.StatusChanged += s => log.WriteLine("Status: " + s);
        d.TextDecoded += t => log.Write(t);
        log.WriteLine($"Zyklus {DateTimeOffset.FromUnixTimeSeconds(cycle * 120):yyyy-MM-dd HH:mm} UTC, Mitte {center} Hz, Breite {width} Hz");
        d.DecodeCycle(real, imag, cycle);
    }

    /// <summary>Wertet einen angefangenen Zyklus sofort aus (Ende einer Datei-Wiedergabe).</summary>
    internal void Flush()
    {
        if (_cycle == long.MinValue || _minimumIndex >= BasebandRate * 2 || _maximumIndex <= BasebandRate * 112) return;
        DecodeCycle((double[])_real.Clone(), (double[])_imag.Clone(), _cycle);
        _cycle = long.MinValue;
    }

    private void StoreBaseband(double real, double imag, double unixSeconds)
    {
        var cycle = (long)Math.Floor(unixSeconds / 120.0);
        if (cycle != _cycle)
        {
            if (_cycle != long.MinValue && _minimumIndex < BasebandRate * 2 &&
                _maximumIndex > BasebandRate * 112 && Interlocked.CompareExchange(ref _decodeBusy, 1, 0) == 0)
            {
                var oldReal = (double[])_real.Clone();
                var oldImag = (double[])_imag.Clone();
                var oldCycle = _cycle;
                if (DecodeSynchronously)
                {
                    try { DecodeCycle(oldReal, oldImag, oldCycle); }
                    finally { Interlocked.Exchange(ref _decodeBusy, 0); }
                }
                else
                    Task.Run(() =>
                    {
                        try { DecodeCycle(oldReal, oldImag, oldCycle); }
                        finally { Interlocked.Exchange(ref _decodeBusy, 0); }
                    });
            }
            Array.Clear(_real);
            Array.Clear(_imag);
            Array.Clear(_filled);
            _filledCount = 0;
            _minimumIndex = CycleSamples;
            _maximumIndex = 0;
            _cycle = cycle;
            _announce = true;
        }

        var position = (int)Math.Round((unixSeconds - cycle * 120) * BasebandRate);
        if (position < 0 || position >= CycleSamples) return;
        if (_announce)
        {
            // Zyklus beginnt bei voller gerader Minute; ausgewertet wird nur, wenn die Aufnahme in den ersten 2 s begann
            _announce = false;
            var start = DateTimeOffset.FromUnixTimeSeconds(_cycle * 120);
            StatusChanged?.Invoke(position > BasebandRate * 2
                ? L.F("WSPR: Zyklus {0:HH:mm} UTC hat schon begonnen – erste Auswertung um {1:HH:mm} UTC", start, start.AddMinutes(4))
                : L.F("WSPR-Aufzeichnung · Zyklus {0:HH:mm} UTC · Auswertung um {1:HH:mm} UTC", start, start.AddMinutes(2)));
        }
        _real[position] = real;
        _imag[position] = imag;
        if (!_filled[position]) { _filled[position] = true; _filledCount++; }
        _minimumIndex = Math.Min(_minimumIndex, position);
        _maximumIndex = Math.Max(_maximumIndex, position);
    }

    private void DecodeCycle(double[] real, double[] imag, long cycle)
    {
        StatusChanged?.Invoke(L.T("WSPR-Zyklus wird ausgewertet …"));
        if (!DecodeSynchronously) SaveCycle(real, imag, cycle);
        var cycleTime = DateTimeOffset.FromUnixTimeSeconds(cycle * 120);
        var messages = new HashSet<string>();
        var lines = new List<(double Frequency, string Text)>();
        real = (double[])real.Clone();
        imag = (double[])imag.Clone();
        var checkedCandidates = 0;
        double topSync = 0;
        // Zwei Durchgänge: Nach dem ersten werden die gelesenen Signale abgezogen, damit schwächere daneben sichtbar werden.
        for (var pass = 0; pass < 2; pass++)
        {
            var candidates = FindCandidates(real, imag);
            if (candidates.Count > 0) topSync = Math.Max(topSync, candidates[0].Sync);
            // Die Grobsuche trifft Zeit und Frequenz nur ungefähr und zeigt gut die Hälfte der eingestellten Güte
            var threshold = Math.Clamp(_settings.MinimumSyncPercent, 1, 100) * .55 / 100;
            var results = candidates.Where(c => c.Sync >= threshold).Take(MaxCandidates)
                .AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(c => DecodeCandidate(real, imag, c)).ToList();
            checkedCandidates = Math.Max(checkedCandidates, results.Count);
            var found = false;
            var accepted = new List<Decoded>();
            foreach (var result in results.OfType<Decoded>().OrderByDescending(r => r.Quality))
            {
                // Um zwei Töne versetzt passt derselbe Sync noch halb: Scheinergebnis neben einem gelesenen Signal
                if (accepted.Any(other => Math.Abs(other.Hz - result.Hz) < 5)) continue;
                if (!UnpackMessage(result.Bits, out var decoded) || !messages.Add(decoded)) continue;
                found = true;
                accepted.Add(result);
                Subtract(real, imag, result);
                var audioFrequency = _settings.CenterFrequency + result.Hz;
                var dt = (result.Start - BasebandRate) / (double)BasebandRate;
                lines.Add((audioFrequency, $"{cycleTime:HH:mm}  WSPR  {audioFrequency:0.0} Hz  DT {dt:+0.00;-0.00;0.00} s  {decoded}  (Sync {result.Sync * 100:0} %, FEC {result.Quality:0.00})\n"));
                if (WsprSpot.Parse(cycleTime, audioFrequency, dt, (int)Math.Round(result.Sync * 100), decoded, result.Drift) is { } spot) SpotDecoded?.Invoke(spot);
            }
            if (!found) break;
        }

        foreach (var line in lines.OrderBy(line => line.Frequency)) TextDecoded?.Invoke(line.Text);
        StatusChanged?.Invoke(lines.Count > 0
            ? L.F("WSPR {0:HH:mm} UTC · {1} Decode(s) · {2} Kandidaten geprüft", cycleTime, lines.Count, checkedCandidates)
            : checkedCandidates == 0
                ? L.F("WSPR: kein decodierbares Signal (Sync {0:0} %)", topSync * 100)
                : L.F("WSPR-Signal(e) erkannt, FEC nicht eindeutig · {0} Kandidaten · bester Sync {1:0} %", checkedCandidates, topSync * 100));
    }

    private const int MaxCandidates = 40, Paths = 6000;
    /// <summary>
    /// Mindestgüte des FEC-Ergebnisses: Anteil der weichen Bits, der zum gefundenen Codewort passt.
    /// Im Prüfstand lagen Fehldecodes bei höchstens 0,77, richtige fast immer darüber.
    /// </summary>
    private const double MinimumQuality = .775;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>Hz: Signalmitte relativ zur Suchmitte; Drift: Änderung in Hz über die ganze Aussendung.</summary>
    private sealed record Candidate(double Hz, double Drift, int Start, double Sync);
    private sealed record Decoded(ulong Bits, double Hz, double Drift, int Start, double Sync, double Quality);

    /// <summary>
    /// Grobsuche in Schritten von einem halben Tonabstand, einem Viertelsymbol und 1 Hz Drift:
    /// je Frequenz die beste Zeitlage, daraus die örtlichen Maxima, stärkste zuerst.
    /// </summary>
    private List<Candidate> FindCandidates(double[] real, double[] imag)
    {
        const int size = 2 * SymbolSamples, hop = SymbolSamples / 4;
        var tolerance = Math.Clamp(_settings.StartToleranceMs, 0, 2000) * BasebandRate / 1000;
        var firstStart = Math.Max(0, BasebandRate - tolerance);
        var starts = Math.Min(2 * tolerance, real.Length - SymbolCount * SymbolSamples - firstStart - 1) / hop + 1;
        var rows = SymbolCount * 4 + starts;
        const int span = 8;                               // Rand für Drift und Töne
        var half = Math.Min(size / 2 - 16, (int)Math.Round(_settings.SearchWidth / ToneSpacing));
        var width = 2 * (half + span) + 1;
        var amplitude = new float[rows][];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Workers };
        Parallel.For(0, rows, parallel, row =>
        {
            var data = new ComplexSample[size];
            var offset = firstStart + row * hop;
            for (var i = 0; i < SymbolSamples && offset + i < real.Length; i++) data[i] = new ComplexSample(real[offset + i], imag[offset + i]);
            Fft(data);
            var line = new float[width];
            for (var k = 0; k < width; k++)
            {
                var value = data[((k - half - span) % size + size) % size];
                line[k] = (float)Math.Sqrt(value.Real * value.Real + value.Imaginary * value.Imaginary);
            }
            amplitude[row] = line;
        });

        var best = new Candidate[2 * half + 1];
        Parallel.For(0, best.Length, parallel, index =>
        {
            // Die vier Töne liegen bei Mitte −1,5 … +1,5 Abständen = −3, −1, +1, +3 halbe Schritte
            var middle = index + span;
            var top = new Candidate(0, 0, 0, -1);
            var shifts = new int[SymbolCount];
            for (var drift = -3; drift <= 3; drift++)
            {
                for (var symbol = 0; symbol < SymbolCount; symbol++)
                    shifts[symbol] = middle + (int)Math.Round(drift * (symbol / (double)SymbolCount - .5) / (ToneSpacing / 2));
                for (var start = 0; start < starts; start++)
                {
                    double match = 0, total = 0;
                    for (var symbol = 0; symbol < SymbolCount; symbol++)
                    {
                        var line = amplitude[start + 4 * symbol];
                        var c = shifts[symbol];
                        double even = line[c - 3] + line[c + 1], odd = line[c - 1] + line[c + 3];
                        match += Sync[symbol] == 0 ? even - odd : odd - even;
                        total += even + odd;
                    }
                    var sync = match / (total + 1e-18);
                    if (sync > top.Sync) top = new Candidate((index - half) * ToneSpacing / 2, drift, firstStart + start * hop, sync);
                }
            }
            best[index] = top;
        });
        var result = new List<Candidate>();
        foreach (var candidate in best.OrderByDescending(c => c.Sync))
            if (result.All(other => Math.Abs(other.Hz - candidate.Hz) >= 1.4 * ToneSpacing)) result.Add(candidate);
        return result;
    }

    /// <summary>Feinabstimmung von Frequenz, Zeit und Drift auf besten Sync, danach FEC.</summary>
    private static Decoded? DecodeCandidate(double[] real, double[] imag, Candidate candidate)
    {
        var tones = new double[SymbolCount, 4];
        var best = candidate with { Sync = Correlate(real, imag, candidate, tones) };
        foreach (var (hz, start, drift) in new[] { (.37, 32, .5), (.18, 16, .25), (.09, 8, .25) })
            for (var round = 0; round < 2; round++)
            {
                var before = best.Sync;
                var center = best;
                Try(center with { Hz = center.Hz + hz });
                Try(center with { Hz = center.Hz - hz });
                center = best;
                Try(center with { Start = center.Start + start });
                Try(center with { Start = center.Start - start });
                center = best;
                Try(center with { Drift = center.Drift + drift });
                Try(center with { Drift = center.Drift - drift });
                if (best.Sync <= before) break;
            }
        Correlate(real, imag, best, tones);
        if (!DecodeConvolutional(Deinterleave(SoftBits(tones)), out var bits, out var quality) || quality < MinimumQuality) return null;
        return new Decoded(bits, best.Hz, best.Drift, best.Start, best.Sync, quality);

        void Try(Candidate next)
        {
            if (next.Start < 0 || next.Start + SymbolCount * SymbolSamples >= real.Length) return;
            var sync = Correlate(real, imag, next, tones);
            if (sync > best.Sync) best = next with { Sync = sync };
        }
    }

    /// <summary>Beträge der vier Töne je Symbol bei genauer Frequenz, Zeit und Drift; liefert die Sync-Güte.</summary>
    private static double Correlate(double[] real, double[] imag, Candidate c, double[,] tones)
    {
        double match = 0, total = 0;
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var offset = c.Start + symbol * SymbolSamples;
            var center = c.Hz + c.Drift * ((symbol + .5) / SymbolCount - .5);
            for (var tone = 0; tone < 4; tone++)
            {
                var step = -2 * Math.PI * (center + (tone - 1.5) * ToneSpacing) / BasebandRate;
                double cos = Math.Cos(step), sin = Math.Sin(step), wr = 1, wi = 0, re = 0, im = 0;
                for (var i = 0; i < SymbolSamples; i++)
                {
                    double x = real[offset + i], y = imag[offset + i];
                    re += x * wr - y * wi;
                    im += x * wi + y * wr;
                    var next = wr * cos - wi * sin;
                    wi = wr * sin + wi * cos;
                    wr = next;
                }
                tones[symbol, tone] = Math.Sqrt(re * re + im * im);
            }
            double even = tones[symbol, 0] + tones[symbol, 2], odd = tones[symbol, 1] + tones[symbol, 3];
            match += Sync[symbol] == 0 ? even - odd : odd - even;
            total += even + odd;
        }
        return match / (total + 1e-18);
    }

    /// <summary>
    /// Weiche Datenbits: Der Sync-Vektor ist bekannt, also stehen nur zwei Töne zur Wahl. Die beiden anderen Töne
    /// liefern das Rauschen; Signal- und Rauschpegel werden über die Nachbarsymbole gemittelt (Schwund).
    /// </summary>
    private static double[] SoftBits(double[,] tones)
    {
        var soft = new double[SymbolCount];
        const int range = 12;
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            double noise = 0, both = 0;
            var count = 0;
            for (var k = Math.Max(0, symbol - range); k <= Math.Min(SymbolCount - 1, symbol + range); k++)
            {
                int s = Sync[k];
                noise += tones[k, 1 - s] * tones[k, 1 - s] + tones[k, 3 - s] * tones[k, 3 - s];
                both += tones[k, s] * tones[k, s] + tones[k, s + 2] * tones[k, s + 2];
                count++;
            }
            noise = noise / (2 * count) + 1e-18;
            var signal = Math.Max(both / count - 2 * noise, .3 * noise);
            var factor = 2 * Math.Sqrt(signal) / noise;
            var sync = Sync[symbol];
            soft[symbol] = Math.Clamp(LogBessel(factor * tones[symbol, sync + 2]) - LogBessel(factor * tones[symbol, sync]), -12, 12);
        }
        return soft;
    }

    /// <summary>ln I0(x), Näherung nach Abramowitz/Stegun 9.8.1 und 9.8.2.</summary>
    internal static double LogBessel(double x)
    {
        if (x < 3.75)
        {
            var t = x / 3.75;
            t *= t;
            return Math.Log(1 + t * (3.5156229 + t * (3.0899424 + t * (1.2067492 + t * (.2659732 + t * (.0360768 + t * .0045813))))));
        }
        var u = 3.75 / x;
        return x - .5 * Math.Log(x) + Math.Log(.39894228 + u * (.01328592 + u * .00225319));
    }

    /// <summary>Gelesenes Signal nachbilden und abziehen; Betrag und Phase folgen dem Empfang (Mittel über rund 1,5 s).</summary>
    private static void Subtract(double[] real, double[] imag, Decoded signal)
    {
        var symbols = MessageSymbols(signal.Bits);
        const int length = SymbolCount * SymbolSamples, half = 280;
        var referenceReal = new double[length];
        var referenceImag = new double[length];
        var productReal = new double[length + 1];
        var productImag = new double[length + 1];
        double phase = 0;
        for (var n = 0; n < length; n++)
        {
            referenceReal[n] = Math.Cos(phase);
            referenceImag[n] = Math.Sin(phase);
            var symbol = n / SymbolSamples;
            var hz = signal.Hz + signal.Drift * ((symbol + .5) / SymbolCount - .5) + (symbols[symbol] - 1.5) * ToneSpacing;
            phase = (phase + 2 * Math.PI * hz / BasebandRate) % (2 * Math.PI);
            double x = real[signal.Start + n], y = imag[signal.Start + n];
            productReal[n + 1] = productReal[n] + x * referenceReal[n] + y * referenceImag[n];
            productImag[n + 1] = productImag[n] + y * referenceReal[n] - x * referenceImag[n];
        }
        for (var n = 0; n < length; n++)
        {
            int from = Math.Max(0, n - half), to = Math.Min(length, n + half + 1);
            double a = (productReal[to] - productReal[from]) / (to - from), b = (productImag[to] - productImag[from]) / (to - from);
            real[signal.Start + n] -= a * referenceReal[n] - b * referenceImag[n];
            imag[signal.Start + n] -= a * referenceImag[n] + b * referenceReal[n];
        }
    }

    private static readonly ComplexSample[] Twiddles = Enumerable.Range(0, SymbolSamples)
        .Select(k => new ComplexSample(Math.Cos(-Math.PI * k / SymbolSamples), Math.Sin(-Math.PI * k / SymbolSamples))).ToArray();

    private static void Fft(ComplexSample[] data)
    {
        var j = 0;
        for (var i = 1; i < data.Length; i++)
        {
            var bit = data.Length >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j) (data[i], data[j]) = (data[j], data[i]);
        }
        for (var length = 2; length <= data.Length; length <<= 1)
        {
            var stride = 2 * Twiddles.Length / length;
            for (var offset = 0; offset < data.Length; offset += length)
                for (var k = 0; k < length / 2; k++)
                {
                    var twiddle = Twiddles[k * stride];
                    var even = data[offset + k];
                    var odd = data[offset + k + length / 2] * twiddle;
                    data[offset + k] = even + odd;
                    data[offset + k + length / 2] = even - odd;
                }
        }
    }

    private static double[] Deinterleave(double[] symbols)
    {
        var result = new double[SymbolCount];
        var p = 0;
        for (var i = 0; p < SymbolCount; i++)
        {
            var j = ReverseByte((byte)i);
            if (j < SymbolCount) result[p++] = symbols[j];
        }
        return result;
    }

    private static byte ReverseByte(byte value)
    {
        value = (byte)((value >> 4) | (value << 4));
        value = (byte)(((value & 0xcc) >> 2) | ((value & 0x33) << 2));
        return (byte)(((value & 0xaa) >> 1) | ((value & 0x55) << 1));
    }

    /// <summary>
    /// Faltungscode (Gedächtnis 32): die besten Pfade parallel verfolgen. quality = Übereinstimmung des Ergebnisses
    /// mit den weichen Bits (1 = alle passen, 0 = so viele dagegen wie dafür).
    /// </summary>
    private static bool DecodeConvolutional(double[] soft, out ulong message, out double quality)
    {
        var states = new uint[2 * Paths]; var bits = new ulong[2 * Paths]; var scores = new double[2 * Paths];
        var nextStates = new uint[2 * Paths]; var nextBits = new ulong[2 * Paths]; var nextScores = new double[2 * Paths];
        var order = new double[2 * Paths];
        var count = 1;
        for (var index = 0; index < 81; index++)
        {
            double a = soft[index * 2], b = soft[index * 2 + 1];
            var next = 0;
            var branches = index < 50 ? 2 : 1;            // danach nur noch Nullen (Endbits)
            for (var p = 0; p < count; p++)
                for (var bit = 0; bit < branches; bit++)
                {
                    var state = (states[p] << 1) | (uint)bit;
                    nextStates[next] = state;
                    nextBits[next] = index < 50 ? (bits[p] << 1) | (uint)bit : bits[p];
                    nextScores[next++] = scores[p] + (Parity(state & Polynomial1) == 1 ? a : -a) + (Parity(state & Polynomial2) == 1 ? b : -b);
                }
            if (next > Paths)
            {
                Array.Copy(nextScores, order, next);
                Array.Sort(order, 0, next);
                var limit = order[next - Paths];
                // Gleichstände an der Grenze nur so weit zulassen, dass kein besserer Pfad verdrängt wird
                var ties = 0;
                for (var i = next - Paths; i < next && order[i] == limit; i++) ties++;
                var kept = 0;
                for (var p = 0; p < next; p++)
                {
                    if (nextScores[p] < limit || nextScores[p] == limit && ties-- <= 0) continue;
                    nextScores[kept] = nextScores[p];
                    nextStates[kept] = nextStates[p];
                    nextBits[kept++] = nextBits[p];
                }
                next = kept;
            }
            (states, nextStates) = (nextStates, states);
            (bits, nextBits) = (nextBits, bits);
            (scores, nextScores) = (nextScores, scores);
            count = next;
        }
        var best = 0;
        for (var p = 1; p < count; p++) if (scores[p] > scores[best]) best = p;
        message = bits[best];
        var sum = 0.0;
        foreach (var value in soft) sum += Math.Abs(value);
        quality = sum > 0 ? scores[best] / sum : 0;
        return sum > 0;
    }

    private static int Parity(uint value)
    {
        value ^= value >> 16;
        value ^= value >> 8;
        value ^= value >> 4;
        value &= 0xf;
        return (0x6996 >> (int)value) & 1;
    }

    private static bool UnpackMessage(ulong bits, out string message)
    {
        var n = (uint)(bits >> 22);
        var m = (uint)(bits & 0x3fffff);
        var call = UnpackCall(n) is { } raw && PlausibleCall(raw) ? raw : null;
        var type = (int)(m & 127) - 64;
        if (call is null || type < 0 || type > 62 || type % 10 is not (0 or 3 or 7))
        {
            message = "";
            return false;
        }
        var locator = UnpackGrid(m);
        if (locator is null) { message = ""; return false; }
        message = $"{call} {locator} {type} dBm";
        return true;
    }

    /// <summary>Rufzeichenform: Buchstabe im Präfix und keine Lücken; das sortiert die meisten Zufallsergebnisse aus.</summary>
    private static bool PlausibleCall(string call) =>
        call.Length >= 3 && !call.Contains(' ') && (char.IsAsciiLetter(call[0]) || char.IsAsciiLetter(call[1]));

    private static string? UnpackCall(uint value)
    {
        if (value >= 262177560) return null;
        const string characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ ";
        Span<char> result = stackalloc char[6];
        result[5] = characters[(int)(value % 27) + 10]; value /= 27;
        result[4] = characters[(int)(value % 27) + 10]; value /= 27;
        result[3] = characters[(int)(value % 27) + 10]; value /= 27;
        result[2] = characters[(int)(value % 10)]; value /= 10;
        result[1] = characters[(int)(value % 36)]; value /= 36;
        result[0] = characters[(int)value];
        return new string(result).Trim();
    }

    private static string? UnpackGrid(uint value)
    {
        const string characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var gridValue = value >> 7;
        if (gridValue >= 32400) return null;
        var latitude = (int)(gridValue % 180) - 90;
        var longitude = (int)(gridValue / 180) * 2 - 178;
        if (longitude < -180) longitude += 360;
        if (longitude > 180) longitude += 360;
        var nlong = (int)(60.0 * (180.0 - longitude) / 5.0);
        var nlat = (int)(60.0 * (latitude + 90) / 2.5);
        return string.Concat(characters[10 + nlong / 240], characters[10 + nlat / 240],
            characters[(nlong % 240) / 24], characters[(nlat % 240) / 24]);
    }

    private sealed class Biquad
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;
        internal Biquad(int sampleRate, double cutoff, double q)
        {
            var omega = 2 * Math.PI * cutoff / sampleRate;
            var cosine = Math.Cos(omega); var alpha = Math.Sin(omega) / (2 * q); var a0 = 1 + alpha;
            _b0 = _b2 = (1 - cosine) / (2 * a0); _b1 = (1 - cosine) / a0;
            _a1 = -2 * cosine / a0; _a2 = (1 - alpha) / a0;
        }
        internal double Process(double x)
        { var y = _b0 * x + _z1; _z1 = _b1 * x - _a1 * y + _z2; _z2 = _b2 * x - _a2 * y; return y; }
    }
    private readonly record struct ComplexSample(double Real, double Imaginary)
    {
        public static ComplexSample operator +(ComplexSample a, ComplexSample b) => new(a.Real + b.Real, a.Imaginary + b.Imaginary);
        public static ComplexSample operator -(ComplexSample a, ComplexSample b) => new(a.Real - b.Real, a.Imaginary - b.Imaginary);
        public static ComplexSample operator *(ComplexSample a, ComplexSample b) =>
            new(a.Real * b.Real - a.Imaginary * b.Imaginary, a.Real * b.Imaginary + a.Imaginary * b.Real);
    }
}
