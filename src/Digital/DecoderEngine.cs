// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für TRX-Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace Ft991aBackup.Digital;

internal enum DecodeMode { CW, RTTY, FAX, SSTV, WSPR, Auto, SpectrumOnly, PSK31, FT8, FT4, JS8, MFSK, Olivia }

internal sealed record DecoderSettings(
    DecodeMode Mode,
    int SampleRate,
    double CwTone,
    int CwWpm,
    double CwThreshold,
    double RttyMark,
    double RttyShift,
    double RttyBaud,
    bool RttyReverse,
    double FaxCarrier,
    int FaxLpm,
    int FaxIoc,
    string SstvMode = "Auto (VIS)",
    int SstvSyncTolerance = 160,
    int SstvFrequencyCorrection = 0,
    int SstvSlantPpm = 0,
    int WsprCenterFrequency = 1500,
    int WsprSearchWidth = 200,
    int WsprMinimumSync = 20,
    int WsprStartToleranceMs = 2000,
    bool FaxAutoStart = true,
    bool CwAutoTune = false,
    double PskCarrier = 1000,
    double WideCenter = 1500,
    string Variant = "");

internal sealed class DecoderEngine
{
    private DecoderSettings _settings;
    private CwReceiver? _cw;
    private int _cwReportedWpm;
    private double _cwReportedTone, _cwStatusSeconds;
    private RttyDecoder? _rttyDecoder;
    private bool _rttyLetters = true;
    private FaxReceiver? _faxReceiver;
    private SstvDecoder? _sstv;
    private WsprDecoder? _wspr;
    private Psk31Decoder? _psk;
    private MfskDecoder? _mfsk;
    private OliviaDecoder? _olivia;
    private FtxDecoder? _ftx;
    /// <summary>JS8: je Geschwindigkeit ein Decoder, alle gleichzeitig.</summary>
    private FtxDecoder[]? _js8;
    private DisplaySpectrum? _display;
    private AutoModeDetector? _autoDetector;
    private DecoderEngine? _autoDecoder;
    private double? _autoCwFrequency;
    private readonly Queue<(short[] Samples, double StartSeconds)> _autoPreroll = new();
    private int _autoPrerollSamples;
    private bool _autoReplayedCurrentBlock;

    public event Action<string>? TextDecoded;
    public event Action<float[], float>? SpectrumReady;
    public event Action<byte[]>? FaxLineReady;
    public event Action<int>? FaxImageStarted;
    public event Action<string>? FaxStatusChanged;
    public event Action<string>? SstvStatusChanged;
    public event Action<string, int, int>? SstvImageStarted;
    public event Action<int, byte[]>? SstvLineReady;
    /// <summary>Das zuletzt begonnene Bild (Wetterfax oder SSTV) ist ein echtes und kein Fehlstart; einmal je Bild.</summary>
    public event Action? ImageProven;
    public event Action<string>? WsprStatusChanged;
    public event Action<WsprSpot>? WsprSpotDecoded;
    public event Action<string>? FtxStatusChanged;
    public event Action<FtxSpot>? FtxSpotDecoded;
    public event Action<DateTimeOffset, bool>? FtxSlotDecoded;
    public event Action<double>? FtxClockSuspect;
    public event Action<string>? AutoStatusChanged;
    public event Action<AutoDetectionResult>? AutoModeDetected;

    /// <summary>FT8/FT4: gehörte Rufzeichen, siehe FtxDecoder.</summary>
    internal FtxCallHash? FtxCalls { get; init; }

    public DecoderEngine(DecoderSettings settings) => _settings = settings;

    public void Configure(DecoderSettings settings)
    {
        _settings = settings;
        Reset();
    }

    public void Reset()
    {
        _cw = null;
        _cwReportedWpm = 0;
        _cwReportedTone = _cwStatusSeconds = 0;
        _rttyDecoder = null;
        _rttyLetters = true;
        _faxReceiver = null;
        _sstv = null;
        _wspr = null;
        _psk = null;
        _mfsk = null;
        _olivia = null;
        _ftx = null;
        _js8 = null;
        _display = null;
        _autoDetector = null;
        _autoDecoder = null;
        _autoPreroll.Clear();
        _autoPrerollSamples = 0;
        _autoReplayedCurrentBlock = false;
    }

    public void Process(short[] samples)
        => ProcessCore(samples, true);

    public void ProcessDecodedAudio(short[] samples)
        => ProcessCore(samples, false);

    public void SetAutoCwFrequency(double? frequency)
    {
        if (_settings.Mode != DecodeMode.Auto && !_settings.CwAutoTune) return;
        _autoCwFrequency = frequency;
        _autoDetector?.SetCwFrequencyHint(frequency);
    }

    /// <summary>SSTV: Verfahren von Hand für Bilder ohne Kopf, sonst automatisch; ein laufendes Bild bleibt erhalten.</summary>
    internal void SelectSstv(string mode)
    {
        if (_settings.SstvMode == mode) return;
        _settings = _settings with { SstvMode = mode };
        _sstv?.Select(mode);
    }

    private void ProcessCore(short[] samples, bool publishSpectrum)
    {
        if (samples.Length == 0) return;
        var rms = AnalyzeRms(samples);
        if (publishSpectrum)
        {
            _display ??= new DisplaySpectrum(_settings.SampleRate);
            SpectrumReady?.Invoke(_display.Process(samples), rms);
        }
        // Die Automatik ist auf die Werte je Audioblock abgestimmt; die Anzeige rechnet getrennt davon
        var spectrum = _settings.Mode == DecodeMode.Auto ? AnalyzeSpectrum(samples, _settings.SampleRate) : [];
        switch (_settings.Mode)
        {
            case DecodeMode.CW: ProcessCw(samples); break;
            case DecodeMode.RTTY: ProcessRtty(samples); break;
            case DecodeMode.FAX: ProcessFax(samples); break;
            case DecodeMode.SSTV: ProcessSstv(samples); break;
            case DecodeMode.WSPR: ProcessWspr(samples); break;
            case DecodeMode.PSK31: ProcessPsk(samples); break;
            case DecodeMode.MFSK: ProcessMfsk(samples); break;
            case DecodeMode.Olivia: ProcessOlivia(samples); break;
            case DecodeMode.FT8: ProcessFtx(samples, FtxProtocol.Ft8); break;
            case DecodeMode.FT4: ProcessFtx(samples, FtxProtocol.Ft4); break;
            case DecodeMode.JS8: ProcessJs8(samples); break;
            case DecodeMode.Auto: ProcessAuto(samples, spectrum, rms); break;
        }
    }

    private void ProcessAuto(short[] samples, float[] spectrum, float rms)
    {
        if (_autoDecoder is null)
        {
            var retained = samples[Math.Max(0, samples.Length - _settings.SampleRate * 8)..];
            _autoPreroll.Enqueue((retained,
                TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - retained.Length / (double)_settings.SampleRate));
            _autoPrerollSamples += retained.Length;
            while (_autoPrerollSamples > _settings.SampleRate * 8 && _autoPreroll.Count > 1)
                _autoPrerollSamples -= _autoPreroll.Dequeue().Samples.Length;
        }
        _autoReplayedCurrentBlock = false;
        if (_autoDetector is null)
        {
            _autoDetector = new AutoModeDetector(_settings.SampleRate, _settings);
            _autoDetector.SetCwFrequencyHint(_autoCwFrequency);
            _autoDetector.StatusChanged += text => AutoStatusChanged?.Invoke(text);
            _autoDetector.ModeDetected += ApplyAutomaticMode;
        }
        _autoDetector.Process(samples, spectrum, Math.Min(5000, _settings.SampleRate / 2.0), rms);
        if (!_autoReplayedCurrentBlock) _autoDecoder?.ProcessDecodedAudio(samples);
    }

    private void ApplyAutomaticMode(AutoDetectionResult result)
    {
        if (result.Mode == DecodeMode.SSTV && _autoDecoder is not null &&
            _autoDecoder._settings.Mode == DecodeMode.SSTV)
        {
            // The existing VIS receiver has already seen the next header.
            // Replacing it here would discard that header and its line state.
            AutoModeDetected?.Invoke(result);
            return;
        }
        var firstDetection = _autoDecoder is null;
        var detectedSettings = _settings with
        {
            Mode = result.Mode,
            CwAutoTune = false,
            CwTone = result.Mode == DecodeMode.CW ? result.PrimaryFrequency : _settings.CwTone,
            CwWpm = result.Mode == DecodeMode.CW && result.CwWpm > 0 ? result.CwWpm : _settings.CwWpm,
            RttyMark = result.Mode == DecodeMode.RTTY ? result.PrimaryFrequency : _settings.RttyMark,
            RttyShift = result.Mode == DecodeMode.RTTY ? result.PrimaryFrequency - result.SecondaryFrequency : _settings.RttyShift,
            RttyBaud = result.Mode == DecodeMode.RTTY && result.RttyBaud > 0 ? result.RttyBaud : _settings.RttyBaud,
            RttyReverse = result.Mode == DecodeMode.RTTY ? result.RttyReverse : _settings.RttyReverse,
            FaxCarrier = result.Mode == DecodeMode.FAX ? result.PrimaryFrequency : _settings.FaxCarrier,
            SstvMode = result.Mode == DecodeMode.SSTV ? "Auto (VIS)" : _settings.SstvMode,
            WsprCenterFrequency = result.Mode == DecodeMode.WSPR ? (int)Math.Round(result.PrimaryFrequency) : _settings.WsprCenterFrequency
        };
        if (result.Mode == DecodeMode.CW && _autoDecoder is { _settings.Mode: DecodeMode.CW } cw &&
            Math.Abs(cw._settings.CwTone - detectedSettings.CwTone) <= 75)
        {
            cw._settings = detectedSettings;
            AutoModeDetected?.Invoke(result);
            return;
        }

        var decoder = new DecoderEngine(detectedSettings) { FtxCalls = FtxCalls };
        decoder.TextDecoded += text => TextDecoded?.Invoke(text);
        decoder.FaxLineReady += line => FaxLineReady?.Invoke(line);
        decoder.FaxImageStarted += width => FaxImageStarted?.Invoke(width);
        decoder.FaxStatusChanged += text => FaxStatusChanged?.Invoke(text);
        decoder.SstvStatusChanged += text => SstvStatusChanged?.Invoke(text);
        decoder.SstvImageStarted += (mode, width, height) => SstvImageStarted?.Invoke(mode, width, height);
        decoder.SstvLineReady += (line, pixels) => SstvLineReady?.Invoke(line, pixels);
        decoder.ImageProven += () => ImageProven?.Invoke();
        decoder.WsprStatusChanged += text => WsprStatusChanged?.Invoke(text);
        decoder.WsprSpotDecoded += spot => WsprSpotDecoded?.Invoke(spot);
        _autoDecoder = decoder;
        AutoModeDetected?.Invoke(result);
        if (firstDetection)
        {
            // Recover the text/VIS prefix used to decide the mode, exactly once.
            // WSPR keeps the original capture timestamps during this fast replay.
            var history = _autoPreroll.ToArray();
            _autoPreroll.Clear(); _autoPrerollSamples = 0;
            foreach (var block in history)
                if (result.Mode == DecodeMode.WSPR) decoder.ProcessWspr(block.Samples, block.StartSeconds);
                else decoder.ProcessDecodedAudio(block.Samples);
            _autoReplayedCurrentBlock = history.Length > 0;
        }
    }

    private void ProcessWspr(short[] samples, double? unixStartSeconds = null)
    {
        if (_wspr is null)
        {
            _wspr = new WsprDecoder(_settings.SampleRate,
                new WsprSettings(_settings.WsprCenterFrequency, _settings.WsprSearchWidth,
                    _settings.WsprMinimumSync, _settings.WsprStartToleranceMs));
            _wspr.TextDecoded += text => TextDecoded?.Invoke(text);
            _wspr.StatusChanged += text => WsprStatusChanged?.Invoke(text);
            _wspr.SpotDecoded += spot => WsprSpotDecoded?.Invoke(spot);
        }
        if (unixStartSeconds.HasValue) _wspr.ProcessAt(samples, unixStartSeconds.Value);
        else _wspr.Process(samples);
    }

    private void ProcessFtx(short[] samples, FtxProtocol protocol)
    {
        if (_ftx is null)
        {
            _ftx = new FtxDecoder(_settings.SampleRate, protocol, FtxCalls);
            _ftx.TextDecoded += text => TextDecoded?.Invoke(text);
            _ftx.StatusChanged += text => FtxStatusChanged?.Invoke(text);
            _ftx.SpotDecoded += spot => FtxSpotDecoded?.Invoke(spot);
            _ftx.SlotDecoded += (time, final) => FtxSlotDecoded?.Invoke(time, final);
            _ftx.ClockSuspect += dt => FtxClockSuspect?.Invoke(dt);
            FtxStatusChanged?.Invoke(L.F("{0}: warte auf den nächsten Takt …", protocol.Name));
        }
        _ftx.Process(samples);
    }

    private void ProcessJs8(short[] samples)
    {
        if (_js8 is null)
        {
            _js8 = Array.ConvertAll(FtxProtocol.Js8All, speed => new FtxDecoder(_settings.SampleRate, speed));
            foreach (var decoder in _js8)
            {
                decoder.SpotDecoded += spot => FtxSpotDecoded?.Invoke(spot);
                decoder.SlotDecoded += (time, final) => FtxSlotDecoded?.Invoke(time, final);
                decoder.ClockSuspect += dt => FtxClockSuspect?.Invoke(dt);
            }
            FtxStatusChanged?.Invoke(L.F("{0}: warte auf den nächsten Takt …", "JS8"));
        }
        foreach (var decoder in _js8) decoder.Process(samples);
    }

    private void ProcessSstv(short[] samples)
    {
        if (_sstv is null)
        {
            _sstv = new SstvDecoder(_settings.SampleRate,
                new SstvSettings(_settings.SstvMode, _settings.SstvSyncTolerance,
                    _settings.SstvFrequencyCorrection, _settings.SstvSlantPpm));
            _sstv.StatusChanged += text => SstvStatusChanged?.Invoke(text);
            _sstv.ImageStarted += (mode, width, height) => SstvImageStarted?.Invoke(mode, width, height);
            _sstv.LineReady += (line, pixels) => SstvLineReady?.Invoke(line, pixels);
            _sstv.ImageProven += () => ImageProven?.Invoke();
        }
        _sstv.Process(samples);
    }

    private void ProcessCw(short[] samples)
    {
        if (_cw is null)
        {
            // Automatik: stärkstes getastetes Signal bzw. angeklickte Frequenz; sonst eng um den vorgegebenen Ton
            _cw = _settings.CwAutoTune
                ? new CwReceiver(_settings.SampleRate, _autoCwFrequency)
                : new CwReceiver(_settings.SampleRate, _settings.CwTone, 40);
            _cw.TextDecoded += text => TextDecoded?.Invoke(text);
            if (_settings.CwAutoTune) _cw.Locked += ReportCw;
        }
        _cw.Process(samples);
        if (!_settings.CwAutoTune) return;
        _cwStatusSeconds += samples.Length / (double)_settings.SampleRate;
        if (_cwStatusSeconds < 1) return;
        _cwStatusSeconds = 0;
        AutoStatusChanged?.Invoke(_cw.IsLocked
            ? L.F("CW aktiv · {0:0} Hz · {1} WPM · automatische Nachführung", _cw.ToneHz, _cw.Wpm)
            : L.T("Analysiere Audiosignal · warte auf verwertbares Signal"));
    }

    private void ReportCw(double tone, int wpm, double quality)
    {
        if (Math.Abs(tone - _cwReportedTone) < 15 && Math.Abs(wpm - _cwReportedWpm) < 2) return;
        _cwReportedTone = tone;
        _cwReportedWpm = wpm;
        AutoModeDetected?.Invoke(new AutoDetectionResult(DecodeMode.CW, (int)Math.Round(72 + quality * 24),
            L.F("CW erkannt · Ton {0:0} Hz · Tempo {1} WPM", tone, wpm), tone, 0, "Auto (VIS)", wpm));
    }

    private void ProcessPsk(short[] samples)
    {
        if (_psk is null)
        {
            _psk = new Psk31Decoder(_settings.SampleRate, _settings.PskCarrier);
            _psk.TextDecoded += text => TextDecoded?.Invoke(text);
        }
        _psk.Process(samples);
    }

    private void ProcessMfsk(short[] samples)
    {
        if (_mfsk is null)
        {
            _mfsk = new MfskDecoder(_settings.SampleRate, _settings.WideCenter, MfskVariant.Find(_settings.Variant));
            _mfsk.TextDecoded += text => TextDecoded?.Invoke(text);
        }
        _mfsk.Process(samples);
    }

    private void ProcessOlivia(short[] samples)
    {
        if (_olivia is null)
        {
            _olivia = new OliviaDecoder(_settings.SampleRate, _settings.WideCenter, OliviaVariant.Find(_settings.Variant));
            _olivia.TextDecoded += text => TextDecoded?.Invoke(text);
        }
        _olivia.Process(samples);
    }

    private void ProcessRtty(short[] samples)
    {
        if (_rttyDecoder is null)
        {
            _rttyDecoder = new RttyDecoder(_settings.SampleRate, _settings.RttyMark,
                _settings.RttyShift, _settings.RttyBaud, _settings.RttyReverse);
            _rttyDecoder.CodeDecoded += code =>
            {
                if (code == 31) _rttyLetters = true;
                else if (code == 27) _rttyLetters = false;
                else
                {
                    var table = _rttyLetters ? BaudotLetters : BaudotFigures;
                    if (code < table.Length && table[code] != '\0')
                        TextDecoded?.Invoke(table[code].ToString());
                }
            };
        }
        _rttyDecoder.Process(samples);
    }

    private void ProcessFax(short[] samples)
    {
        _faxReceiver ??= new FaxReceiver(_settings,
            width => FaxImageStarted?.Invoke(width), line => FaxLineReady?.Invoke(line),
            text => FaxStatusChanged?.Invoke(text), () => ImageProven?.Invoke());
        _faxReceiver.Process(samples);
    }

    /// <summary>Längstes Wetterfax in Zeilen; danach beginnt ein neues Bild, damit bei verpasstem Stoppsignal nichts verloren geht.</summary>
    internal const int MaxFaxRows = 8000;

    // Independent fractional sample clock: a sample straddling a pixel boundary
    // contributes to both pixels. Never round each pixel's duration upward.
    private sealed class FaxReceiver
    {
        private readonly DecoderSettings _settings;
        private readonly Action<int> _started;
        private readonly Action<byte[]> _lineReady;
        private readonly Action<string> _status;
        private readonly Action _proven;
        private FaxProof _proof = new(false);
        private int _rows;
        private readonly int _width;
        private readonly double _lineSamples, _pixelSamples;
        private readonly FaxLowPass _i1, _i2, _q1, _q2;
        private double _oscillator, _lastPhase, _pixelWeight, _pixelSum, _skip;
        private long _samples;
        private int _pixel, _validSamples, _windowSamples, _crossings;
        private int _aptKind, _aptWindows, _phaseRows;
        private long _waitingSince;
        private double _controlSum, _controlPower, _controlLastI, _controlLastQ;
        private readonly double[] _controlRe, _controlIm;
        private int _controlPosition;
        private readonly double[] _controlQ1 = new double[3], _controlQ2 = new double[3];
        private readonly double[] _controlCoefficients;
        private double _windowMin = double.PositiveInfinity, _windowMax = double.NegativeInfinity;
        private bool _havePhase, _high, _active, _stopped, _phasing, _awaitPhasing;
        private byte[] _row;
        private readonly Queue<byte[]> _pending = new();

        internal FaxReceiver(DecoderSettings settings, Action<int> started,
            Action<byte[]> lineReady, Action<string> status, Action proven)
        {
            _settings = settings; _started = started; _lineReady = lineReady; _status = status; _proven = proven;
            _width = Math.Max(1, (int)Math.Floor(Math.PI * Math.Clamp(settings.FaxIoc, 288, 576)));
            _lineSamples = settings.SampleRate * 60.0 / Math.Max(30, settings.FaxLpm);
            _pixelSamples = _lineSamples / _width;
            _row = new byte[_width];
            _controlRe = new double[Math.Max(1, (int)(settings.SampleRate * .0006))];
            _controlIm = new double[_controlRe.Length];
            _controlCoefficients = new[] { 300.0, 450.0, 675.0 }
                .Select(frequency => 2 * Math.Cos(2 * Math.PI * frequency / settings.SampleRate)).ToArray();
            // Fourth-order Butterworth complex low-pass rejects the real-input
            // sum-frequency image before phase-difference FM discrimination.
            var cutoff = Math.Min(1000.0, settings.SampleRate * .20);
            _i1 = new(settings.SampleRate, cutoff, .541196100146197);
            _i2 = new(settings.SampleRate, cutoff, 1.306562964876377);
            _q1 = new(settings.SampleRate, cutoff, .541196100146197);
            _q2 = new(settings.SampleRate, cutoff, 1.306562964876377);
        }

        internal void Process(short[] samples)
        {
            foreach (var sample in samples)
            {
                _samples++;
                _oscillator += 2 * Math.PI * _settings.FaxCarrier / _settings.SampleRate;
                if (_oscillator >= 2 * Math.PI) _oscillator -= 2 * Math.PI;
                var x = sample / 32768.0;
                var i = _i2.Process(_i1.Process(x * Math.Cos(_oscillator)));
                var q = _q2.Process(_q1.Process(-x * Math.Sin(_oscillator)));
                var phase = Math.Atan2(q, i);
                var delta = Math.IEEERemainder(phase - _lastPhase, 2 * Math.PI);
                _lastPhase = phase;
                if (!_havePhase) { _havePhase = true; continue; }
                // Allow filter transients to settle, retaining a fixed clock thereafter.
                if (_samples <= _settings.SampleRate / 50) continue;
                var frequency = _settings.FaxCarrier + delta * _settings.SampleRate / (2 * Math.PI);
                var valid = i * i + q * q > 1e-12 &&
                    Math.Abs(frequency - _settings.FaxCarrier) < 650;
                AnalyzeControl(SmoothControl(i, q));
                if (_awaitPhasing && !_phasing && _samples - _waitingSince > _settings.SampleRate * 45L)
                {
                    _awaitPhasing = false;
                    _status(L.T("FAX-Phasing nicht erkannt · Einstieg ohne Zeilensynchronisation"));
                }
                if (_skip > 0) { _skip--; continue; }
                if (valid) _validSamples++;
                var remaining = 1.0;
                while (remaining > 1e-10)
                {
                    var weight = Math.Min(remaining, _pixelSamples - _pixelWeight);
                    _pixelSum += frequency * weight;
                    _pixelWeight += weight;
                    remaining -= weight;
                    if (_pixelWeight + 1e-9 < _pixelSamples) continue;
                    // Clamp AFTER averaging the discriminator; otherwise ripple
                    // around black/white endpoints creates a systematic gray bias.
                    _row[_pixel++] = (byte)Math.Clamp(Math.Round(
                        (_pixelSum / _pixelWeight - (_settings.FaxCarrier - 400)) * 255 / 800), 0, 255);
                    _pixelSum = _pixelWeight = 0;
                    if (_pixel == _width) CompleteRow();
                }
            }
        }

        /// <summary>
        /// Frequenzablage über 0,6 ms gemittelt, nach Leistung gewichtet. Start- und Stoppsignal (300/450/675 Hz)
        /// gehen durch, das Rauschen der FM-Demodulation wird weit unterdrückt.
        /// </summary>
        private double SmoothControl(double i, double q)
        {
            var re = i * _controlLastI + q * _controlLastQ;
            var im = q * _controlLastI - i * _controlLastQ;
            (_controlLastI, _controlLastQ) = (i, q);
            var n = _controlPosition;
            _controlPosition = (n + 1) % _controlRe.Length;
            (_controlRe[n], _controlIm[n]) = (re, im);
            double sumRe = 1e-30, sumIm = 0;
            for (var k = 0; k < _controlRe.Length; k++) { sumRe += _controlRe[k]; sumIm += _controlIm[k]; }
            return Math.Atan2(sumIm, sumRe) * _settings.SampleRate / (2 * Math.PI);
        }

        /// <summary>
        /// Bei verrauschtem Empfang über benachbarte Bildpunkte mitteln (1809 Punkte je Zeile sind feiner, als ein
        /// 800-Hz-Hub übertragen kann); bei gutem Signal bleibt die Zeile unverändert.
        /// </summary>
        private byte[] Smooth(byte[] row)
        {
            // Rauschmaß: mittlere Krümmung benachbarter Punkte – Bildkanten sind selten, Rauschen ist überall
            var bend = new int[511];
            for (var n = 1; n < row.Length - 1; n++) bend[Math.Abs(2 * row[n] - row[n - 1] - row[n + 1]) / 2]++;
            var median = 0;
            for (var count = 0; median < bend.Length && (count += bend[median]) < row.Length / 2;) median++;
            var radius = Math.Clamp((median - 4) / 6, 0, Math.Max(1, _width / 600));
            if (radius == 0) return row;
            var result = new byte[row.Length];
            for (var n = 0; n < row.Length; n++)
            {
                int sum = 0, count = 0;
                for (var k = Math.Max(0, n - radius); k <= Math.Min(row.Length - 1, n + radius); k++) { sum += row[k]; count++; }
                result[n] = (byte)(sum / count);
            }
            return result;
        }

        private void AnalyzeControl(double deviation)
        {
            var valid = Math.Abs(deviation) < 650;
            var frequency = _settings.FaxCarrier + deviation;
            var value = valid ? Math.Clamp(deviation, -600, 600) : 0;
            _controlSum += value; _controlPower += value * value;
            for (var n = 0; n < 3; n++)
            {
                var next = value + _controlCoefficients[n] * _controlQ1[n] - _controlQ2[n];
                _controlQ2[n] = _controlQ1[n]; _controlQ1[n] = next;
            }
            if (valid)
            {
                _windowMin = Math.Min(_windowMin, frequency);
                _windowMax = Math.Max(_windowMax, frequency);
                var high = frequency >= _settings.FaxCarrier;
                if (high != _high) _crossings++;
                _high = high;
            }
            if (++_windowSamples < _settings.SampleRate / 4) return;
            var modulation = _crossings * _settings.SampleRate / (2.0 * _windowSamples);
            var variance = Math.Max(0, _controlPower - _controlSum * _controlSum / _windowSamples);
            var coherence = new double[3];
            for (var n = 0; n < 3; n++)
            {
                var power = _controlQ1[n] * _controlQ1[n] + _controlQ2[n] * _controlQ2[n] -
                    _controlCoefficients[n] * _controlQ1[n] * _controlQ2[n];
                coherence[n] = 2 * Math.Max(0, power) / (_windowSamples * variance + 1e-12);
                _controlQ1[n] = _controlQ2[n] = 0;
            }
            _controlSum = _controlPower = 0;
            // A crossing count alone mistakes chart texture/noise for APT.
            // Require a coherent sustained modulation line as well.
            var kind = _windowMax - _windowMin < 300 ? 0 :
                coherence[0] > .55 && Math.Abs(modulation - 300) < 25 ||
                coherence[2] > .55 && Math.Abs(modulation - 675) < 30 ? 1 :
                coherence[1] > .55 && Math.Abs(modulation - 450) < 25 ? 2 : 0;
            _aptWindows = kind != 0 && kind == _aptKind ? _aptWindows + 1 : 1;
            _aptKind = kind;
            _crossings = _windowSamples = 0;
            _windowMin = double.PositiveInfinity; _windowMax = double.NegativeInfinity;
            if (_aptWindows != 8) return;
            if (kind == 1)
            {
                _active = _stopped = _phasing = false; _phaseRows = 0; _pending.Clear();
                _awaitPhasing = true;
                _waitingSince = _samples;
                _status(L.T("FAX-Startsignal erkannt · warte auf Phasing/Bildinhalt"));
            }
            else if (kind == 2)
            {
                _active = false; _stopped = true; _pending.Clear();
                _status(L.T("FAX-Stoppsignal erkannt"));
            }
        }

        private void CompleteRow()
        {
            var row = Smooth(_row); _row = new byte[_width]; _pixel = 0;
            var validFraction = _validSamples / _lineSamples; _validSamples = 0;
            var white = row.Count(value => value > 210);
            var black = row.Count(value => value < 45);
            // A short spatial average tolerates isolated HF noise speckles in
            // the phasing bar without lowering thresholds for picture startup.
            var phaseValues = new byte[_width];
            var radius = Math.Max(1, _width / 400);
            for (var n = 0; n < _width; n++)
            {
                var sum = 0;
                for (var k = -radius; k <= radius; k++) sum += row[(n + k + _width) % _width];
                phaseValues[n] = (byte)(sum / (radius * 2 + 1));
            }
            var phaseWhite = phaseValues.Count(value => value > 200);
            var phaseBlack = phaseValues.Count(value => value < 55);
            var transitions = 0;
            for (var n = 0; n < row.Length; n++)
                if ((phaseValues[n] > 200) != (phaseValues[(n + 1) % row.Length] > 200)) transitions++;
            var phaseLine = phaseWhite >= _width * .015 && phaseWhite <= _width * .09 &&
                phaseBlack >= _width * .80 && transitions <= 6 && validFraction > .65;
            if (phaseLine)
            {
                if (++_phaseRows >= 5 && !_phasing)
                {
                    _phasing = true; _active = false; _pending.Clear();
                    // The center of the circular 5% white pulse marks the line boundary.
                    double re = 0, im = 0;
                    for (var n = 0; n < row.Length; n++) if (phaseValues[n] > 200)
                    { re += Math.Cos(2 * Math.PI * n / _width); im += Math.Sin(2 * Math.PI * n / _width); }
                    var angle = Math.Atan2(im, re); if (angle < 0) angle += 2 * Math.PI;
                    _skip = Math.Round(angle / (2 * Math.PI) * _lineSamples);
                    _status(L.T("FAX-Phasing erkannt · Zeilenposition synchronisiert"));
                }
                if (_phasing) return;
            }
            else _phaseRows = 0;
            if (_stopped) return;
            if (_settings.FaxAutoStart && (_aptKind != 0 && _aptWindows >= 2 || _awaitPhasing && !_phasing))
            { _pending.Clear(); return; }
            if (_phasing && !phaseLine)
            {
                // Once synchronized, even an all-white/gray first image row
                // is picture content. Do not lose a uniform chart header.
                BeginImage(); Emit(row); return;
            }
            if (!_settings.FaxAutoStart && !_active) BeginImage();
            if (!_active)
            {
                // Also support joining an image in progress, without calling a
                // constant white/black carrier a picture. Preserve the qualifying rows.
                // Isolated HF clicks can span black to white even on an idle
                // carrier. Require contrast across a meaningful area of each
                // qualifying row, rather than trusting its extreme pixels.
                Span<int> histogram = stackalloc int[256];
                foreach (var value in row) histogram[value]++;
                var lower = 0; var upper = 255; var cumulative = 0;
                for (var value = 0; value < histogram.Length; value++)
                {
                    cumulative += histogram[value];
                    if (cumulative >= Math.Ceiling(row.Length * .05)) { lower = value; break; }
                }
                cumulative = 0;
                for (var value = histogram.Length - 1; value >= 0; value--)
                {
                    cumulative += histogram[value];
                    if (cumulative >= Math.Ceiling(row.Length * .05)) { upper = value; break; }
                }
                var varied = upper - lower > 100 && white < _width * .98 && black < _width * .98;
                if (!varied || validFraction < .85) { _pending.Clear(); return; }
                _pending.Enqueue(row);
                if (_pending.Count < 2) return;
                BeginImage();
                while (_pending.Count > 0) Emit(_pending.Dequeue());
                return;
            }
            Emit(row);
        }

        private void Emit(byte[] row)
        {
            if (_rows >= MaxFaxRows) BeginImage();
            _rows++;
            _lineReady(row);
            if (_proof.Add(row)) _proven();
        }

        private void BeginImage()
        { _proof = new(_phasing); _rows = 0; _active = true; _phasing = _awaitPhasing = false; _started(_width); _status(L.F("FAX-Bildempfang · IOC {0} · {1} Pixel · {2} LPM", _settings.FaxIoc, _width, _settings.FaxLpm)); }
    }

    private sealed class FaxLowPass
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;
        internal FaxLowPass(int sampleRate, double cutoff, double q)
        {
            var omega = 2 * Math.PI * cutoff / sampleRate;
            var cosine = Math.Cos(omega); var alpha = Math.Sin(omega) / (2 * q); var a0 = 1 + alpha;
            _b0 = _b2 = (1 - cosine) / (2 * a0); _b1 = (1 - cosine) / a0;
            _a1 = -2 * cosine / a0; _a2 = (1 - alpha) / a0;
        }
        internal double Process(double x)
        { var y = _b0 * x + _z1; _z1 = _b1 * x - _a1 * y + _z2; _z2 = _b2 * x - _a2 * y; return y; }
    }

    internal static float AnalyzeRms(short[] samples) =>
        samples.Length == 0 ? 0 : MathF.Sqrt(samples.Select(value => (float)value * value).Average()) / short.MaxValue;

    internal static float[] AnalyzeSpectrum(short[] samples, int sampleRate)
    {
        const int bins = 256;
        var result = new float[bins];
        var maxFrequency = Math.Min(5000.0, sampleRate / 2.0);
        for (var bin = 0; bin < bins; bin++)
            result[bin] = (float)ToneLevel(samples, sampleRate, (bin + 1) * maxFrequency / bins);
        return result;
    }

    private static double ToneLevel(short[] samples, int sampleRate, double frequency)
    {
        var omega = 2 * Math.PI * frequency / sampleRate;
        var coeff = 2 * Math.Cos(omega);
        double q0, q1 = 0, q2 = 0;
        foreach (var value in samples)
        {
            q0 = value + coeff * q1 - q2;
            q2 = q1;
            q1 = q0;
        }
        var power = q1 * q1 + q2 * q2 - coeff * q1 * q2;
        return Math.Sqrt(Math.Max(0, power)) * 2 / samples.Length / short.MaxValue;
    }

    private static readonly char[] BaudotLetters = "\0E\nA SIU\rDRJNFCKTZLWHYPQOBG\0MXV\0".ToCharArray();
    private static readonly char[] BaudotFigures = "\03\n- '87\r$4\0,!:(5\")2#6019?&\0./;\0".ToCharArray();
}
