// CW-Empfang: sucht den getasteten Ton, bestimmt das Tempo und liest den Text.
// Statt jede Flanke einzeln zu entscheiden, wird die wahrscheinlichste Folge aus Punkten, Strichen und Pausen
// gesucht (Viterbi über Abschnitte mit erwarteter Länge). Kurze Störungen und Aussetzer zerlegen so keine Zeichen.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Digital;

internal sealed class CwReceiver
{
    private const double StepSeconds = .005;          // Raster der Hüllkurve
    private const int HistorySeconds = 8;             // so weit wird beim Einrasten zurückgelesen
    private const double FrameSeconds = .04;          // Raster der Tonsuche
    private const int Frames = 75;                    // 3 s
    private const double BinHz = 12.5, SearchLowHz = 250, SearchHighHz = 1500;
    private const double AcquireScore = 45;           // Mindestgüte zum Einrasten (Rauschen bleibt in Tests unter 30)

    private readonly int _decimation;
    private readonly double _rate;                    // Rate nach der Dezimierung
    private readonly double? _hint;
    private readonly double _hintWidth;
    private double _sum;
    private int _sumCount;

    // Rohton der letzten Sekunden (dezimiert), damit nach dem Finden des Tons von vorn gelesen werden kann
    private readonly float[] _audio;
    private long _audioCount;

    // Tonsuche
    private readonly double[] _bins;
    private readonly double[][] _framePower;
    private readonly int _frameHop, _frameLength;
    private readonly float[] _frameWindow;
    private long _nextFrame, _frameIndex;
    private double _rivalHz;
    private int _rivalCount;

    // Hüllkurve des gewählten Tons
    private double _tone;
    private readonly List<(double I, double Q)> _steps = [];
    private long _firstStep;                          // laufende Nummer von _steps[0]
    private double _phase, _accI, _accQ, _stepPosition;
    private readonly double _samplesPerStep;

    // Lesen
    private bool _locked;
    private double _unit;                             // Punktlänge in Rasterschritten
    private long _boundary;                           // bis hierhin ist der Text ausgegeben
    private bool _afterMark;                          // _boundary liegt am Ende eines Zeichenelements
    private string _code = "";
    private double _codeQuality;
    private bool _spacePending;
    private long _lastMark;
    private double _markLevel;
    private double _sigma;                            // zuletzt ohne Dauerträger gemessenes Rauschen je Rasterschritt
    private int _sinceCheck, _sinceDecode;

    // Dauerträger (Baken senden zwischen den Texten sekundenlang durch)
    private bool _inCarrier;                          // _boundary liegt in einem Dauerträger
    private readonly List<(long Start, long End)> _carriers = [];
    private bool _holding;                            // nach einem Träger: Text erst ausgeben, wenn wieder getastet wird
    private readonly System.Text.StringBuilder _held = new();
    private int _heldDots;
    private bool _wordOpen;                           // zuletzt ausgegeben: ein Zeichen, keine Wortpause
    private int _dashOnly;                            // Zeichen ohne Punkt in Folge

    public event Action<string>? TextDecoded;
    /// <summary>Eingerastet oder nachgeführt: Tonfrequenz (Hz), Tempo (WPM), Güte 0–1.</summary>
    public event Action<double, int, double>? Locked;

    public bool IsLocked => _locked;
    /// <summary>Gerade steht ein Dauerträger, es kommt also kein Text.</summary>
    public bool InCarrier => _locked && _inCarrier;
    public double ToneHz => _tone;
    public int Wpm => _unit > 0 ? (int)Math.Round(1.2 / (_unit * StepSeconds)) : 0;

    /// <param name="hintHz">Vom Nutzer gewählte Tonfrequenz; null = stärkstes getastetes Signal suchen.</param>
    public CwReceiver(int sampleRate, double? hintHz = null, double hintWidth = 50)
    {
        _decimation = Math.Max(1, sampleRate / 7000);
        _rate = sampleRate / (double)_decimation;
        _hint = hintHz;
        _hintWidth = hintWidth;
        _audio = new float[(int)(_rate * HistorySeconds)];
        _samplesPerStep = _rate * StepSeconds;
        double low = SearchLowHz, high = SearchHighHz;
        if (hintHz is { } h) { low = Math.Max(50, h - 300); high = Math.Min(_rate / 2 - 100, h + 300); }
        _bins = Enumerable.Range(0, (int)((high - low) / BinHz) + 1).Select(i => low + i * BinHz).ToArray();
        _framePower = Enumerable.Range(0, Frames).Select(_ => new double[_bins.Length]).ToArray();
        _frameHop = (int)(_rate * FrameSeconds);
        _frameLength = (int)(_rate * .05);
        _frameWindow = Enumerable.Range(0, _frameLength)
            .Select(i => (float)(.5 - .5 * Math.Cos(2 * Math.PI * (i + .5) / _frameLength))).ToArray();
        _nextFrame = _frameLength;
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
            if (_tone > 0) Mix(value);
            if (_audioCount < _nextFrame) continue;
            _nextFrame += _frameHop;
            AnalyzeFrame();
            _frameIndex++;
            if (_frameIndex % 10 == 0 && _frameIndex >= 50) TrackTone();   // alle 0,4 s
            if (_tone <= 0) continue;
            if (!_locked) { if (++_sinceCheck >= 10) { _sinceCheck = 0; TryLock(); } }
            else
            {
                if (++_sinceDecode >= (_code.Length > 0 ? 1 : 2)) { _sinceDecode = 0; Decode(); }
                if (++_sinceCheck >= 25) { _sinceCheck = 0; CheckLock(); }
            }
        }
    }

    // ------------------------------------------------------------------ Ton suchen

    private void AnalyzeFrame()
    {
        var target = _framePower[_frameIndex % Frames];
        Span<float> data = stackalloc float[_frameLength];
        for (var i = 0; i < _frameLength; i++)
            data[i] = _audio[(_audioCount - _frameLength + i) % _audio.Length] * _frameWindow[i];
        for (var b = 0; b < _bins.Length; b++)
        {
            var c = 2 * Math.Cos(2 * Math.PI * _bins[b] / _rate);
            double q1 = 0, q2 = 0;
            foreach (var x in data) { var q0 = x + c * q1 - q2; q2 = q1; q1 = q0; }
            target[b] = q1 * q1 + q2 * q2 - c * q1 * q2;
        }
    }

    private void TrackTone()
    {
        var count = (int)Math.Min(Frames, _frameIndex);
        var column = new double[count];
        var on = new double[_bins.Length];
        var middle = new double[_bins.Length];
        var strength = new double[_bins.Length];
        for (var b = 0; b < _bins.Length; b++)
        {
            for (var f = 0; f < count; f++) column[f] = _framePower[f][b];
            Array.Sort(column);
            double top = 0;
            var from = count * 7 / 10;
            for (var f = from; f < count; f++) top += column[f];
            top /= count - from;
            middle[b] = column[count / 2];
            strength[b] = top;
            // Ein Dauerträger hat keine Pausen und zählt nicht
            on[b] = top < column[count / 6] * 4 ? 0 : top;
        }
        var sorted = (double[])middle.Clone();
        Array.Sort(sorted);
        // Median über alle Töne; bei schmalem ZF-Filter ist der Rand still, daher zusätzlich an der Spitze gemessen
        var noise = sorted[sorted.Length / 2] / Math.Log(2) + 1e-14;
        var best = -1;
        for (var b = 1; b < _bins.Length - 1; b++)
        {
            if (_hint is { } h && Math.Abs(_bins[b] - h) > _hintWidth) continue;
            if (on[b] < on[b - 1] || on[b] < on[b + 1]) continue;
            if (best < 0 || on[b] > on[best]) best = b;
        }
        if (best < 0 || on[best] < noise * 3.6) { _rivalCount = 0; return; }
        // Spitze zwischen den Bins (Parabel über dem Logarithmus)
        double l = Math.Log(on[best - 1] + 1e-20), m = Math.Log(on[best] + 1e-20), r = Math.Log(on[best + 1] + 1e-20);
        var curve = l - 2 * m + r;
        var hz = _bins[best] + (curve < -1e-9 ? Math.Clamp(.5 * (l - r) / curve, -.5, .5) : 0) * BinHz;
        if (_tone <= 0) { SetTone(hz); return; }
        if (Math.Abs(hz - _tone) < (_locked ? 40 : 8)) { _rivalCount = 0; return; }
        if (_locked)
        {
            // Auf ein anderes Signal erst wechseln, wenn es über 2 s deutlich stärker ist
            var own = 0.0;
            // Das eigene Signal bleibt auch im Dauerträger das eigene, sonst gewänne dort das Rauschen daneben
            var levels = _inCarrier ? strength : on;
            for (var b = 0; b < _bins.Length; b++) if (Math.Abs(_bins[b] - _tone) <= 20) own = Math.Max(own, levels[b]);
            if (on[best] < own * 3) { _rivalCount = 0; return; }
        }
        _rivalCount = Math.Abs(hz - _rivalHz) < 20 ? _rivalCount + 1 : 1;
        _rivalHz = hz;
        if (_rivalCount < (_locked ? 6 : 2)) return;
        FlushCode();
        SetTone(hz);
    }

    /// <summary>Neuen Ton übernehmen und die Hüllkurve aus dem gespeicherten Rohton neu aufbauen.</summary>
    private void SetTone(double hz)
    {
        _tone = hz;
        _locked = false;
        _rivalCount = 0;
        _unit = 0;
        _code = "";
        _spacePending = false;
        ForgetCarrier();
        _steps.Clear();
        _firstStep = 0;
        _phase = _accI = _accQ = _stepPosition = 0;
        var available = Math.Min(_audioCount, _audio.Length);
        for (var i = _audioCount - available; i < _audioCount; i++) Mix(_audio[i % _audio.Length]);
        _sinceCheck = 10;
    }

    private void Mix(double value)
    {
        _accI += value * Math.Cos(_phase);
        _accQ -= value * Math.Sin(_phase);
        _phase += 2 * Math.PI * _tone / _rate;
        if (_phase > Math.PI) _phase -= 2 * Math.PI;
        if (++_stepPosition < _samplesPerStep) return;
        _stepPosition -= _samplesPerStep;
        _steps.Add((_accI, _accQ));
        _accI = _accQ = 0;
        var keep = (int)(HistorySeconds / StepSeconds);
        if (_steps.Count < keep + 200) return;
        _firstStep += _steps.Count - keep;
        _steps.RemoveRange(0, _steps.Count - keep);
    }

    private long LastStep => _firstStep + _steps.Count - 1;

    // ------------------------------------------------------------------ Hüllkurve → Wahrscheinlichkeit

    /// <summary>
    /// Logarithmisches Wahrscheinlichkeitsverhältnis „Ton an“ gegen „nur Rauschen“ je Rasterschritt ab from.
    /// Filterlänge passend zum Tempo; Pegel gleitend mit etwas Vorausschau, damit Schwund mitgeht.
    /// Carrier ist dasselbe für einen Dauerträger: Dort zählt der Pegel der nächsten
    /// Umgebung, er darf also im Schwund fallen, solange er nicht so schnell wie bei einer Tastpause wegbricht.
    /// </summary>
    private (double[] Keyed, double[] Carrier) Likelihood(int from, double unit)
    {
        var filter = Math.Clamp((int)Math.Round(unit * .75), 4, 24);
        // Rauschen über 8 s messen (Striche an Striche wie bei „599“ lassen kürzer kaum Pausen), Pegel nur über 3 s
        var context = Math.Max(0, from - (int)(8 / StepSeconds));
        var n = _steps.Count - context;
        var recent = Math.Max(0, from - (int)(3 / StepSeconds)) - context;
        var level = new double[n];
        // Knackstörungen begrenzen: kein Rasterschritt zählt mehr als die kräftigen Schritte der Umgebung
        var limited = new (double I, double Q)[n];
        var sizes = new double[n];
        for (var i = 0; i < n; i++) { var (a, b) = _steps[context + i]; sizes[i] = Math.Sqrt(a * a + b * b); }
        var ranked = sizes[recent..];
        Array.Sort(ranked);
        var limit = ranked[(int)(ranked.Length * .85)];
        for (var i = 0; i < n; i++)
        {
            var scale = sizes[i] > limit ? limit / sizes[i] : 1;
            limited[i] = (_steps[context + i].I * scale, _steps[context + i].Q * scale);
        }
        double si = 0, sq = 0;
        var half = filter / 2;
        // zentriertes gleitendes Mittel
        for (var i = -half; i < n; i++)
        {
            var add = i + half;
            var remove = add - filter;
            if (add < n) { si += limited[add].I; sq += limited[add].Q; }
            if (remove >= 0) { si -= limited[remove].I; sq -= limited[remove].Q; }
            if (i >= 0) level[i] = Math.Sqrt(si * si + sq * sq);
        }
        var near = level[recent..];
        Array.Sort(near);
        var peak = near[(int)(near.Length * .93)];
        var sorted = WithoutCarrier(level, peak * .5, unit, _firstStep + context);
        var full = sorted.Length == n;
        // Fast nur Dauerträger im Speicher: Rauschwert von vorher
        var sigma = !full && sorted.Length < 1 / StepSeconds && _sigma > 0 ? _sigma * Math.Sqrt(filter)
            : sorted[sorted.Length / 4] / .7585;      // Rayleigh-Verteilung: 25 % liegen unter 0,7585 σ
        if (full) _sigma = sigma / Math.Sqrt(filter);
        sigma = Math.Max(sigma, peak * .07) + 1e-9;

        // Tonpegel: hoher Wert der Umgebung in Blöcken zu 50 ms
        const int block = 10;
        var blocks = (n + block - 1) / block;
        var blockMax = new double[blocks];
        for (var b = 0; b < blocks; b++)
        {
            double sum = 0;
            var end = Math.Min(n, (b + 1) * block);
            for (var i = b * block; i < end; i++) sum = Math.Max(sum, level[i]);
            blockMax[b] = sum;
        }
        int back = Math.Max(20, (int)(unit * 14 / block)), ahead = Math.Max(8, (int)(unit * 7 / block));
        var result = new double[_steps.Count - from];
        var carrier = new double[result.Length];
        var nearby = new SlidingMaximum(level, Math.Max(filter, (int)(unit * 1.2)));
        var weight = 1.0 / filter;
        var window = new List<double>();
        var mark = 0.0;
        for (var i = from - context; i < n; i++)
        {
            if (i % block == 0 || i == from - context)
            {
                window.Clear();
                var b = i / block;
                for (var k = Math.Max(0, b - back); k <= Math.Min(blocks - 1, b + ahead); k++) window.Add(blockMax[k]);
                window.Sort();
                mark = Math.Max(window[(int)((window.Count - 1) * .8)] * .92, Math.Max(3.6 * sigma, peak * .12));
            }
            double a = mark / sigma, x = level[i] / sigma;
            result[i - (from - context)] = Math.Clamp(LogRatio(a, x), -6, 6) * weight;
            var steady = Math.Clamp(LogRatio(Math.Clamp(nearby.At(i) * .92 / sigma, Math.Min(3.6, a), a), x), -6, 6) * weight;
            carrier[i - (from - context)] = steady < 0 ? steady * CarrierGap : steady;
        }
        _markLevel = mark / sigma;
        return (result, carrier);
    }

    /// <summary>Größter Wert im Abstand bis reach um i; i muss je Aufruf steigen.</summary>
    private sealed class SlidingMaximum(double[] values, int reach)
    {
        private readonly LinkedList<int> _order = new();
        private int _next;

        public double At(int i)
        {
            if (_order.Count == 0) _next = Math.Max(0, i - reach);
            for (; _next < values.Length && _next <= i + reach; _next++)
            {
                while (_order.Last is { } last && values[last.Value] <= values[_next]) _order.RemoveLast();
                _order.AddLast(_next);
            }
            while (_order.First!.Value < i - reach) _order.RemoveFirst();
            return values[_order.First.Value];
        }
    }

    /// <summary>
    /// Pegelwerte sortiert, ohne lange Dauerträger: Baken senden zwischen den Rufzeichen sekundenlang durch, und dieser Träger
    /// würde sonst als Rauschen gemessen, das Rufzeichen danach ginge verloren. In normalem CW kommt so ein langer Ton nicht vor.
    /// </summary>
    private double[] WithoutCarrier(double[] level, double threshold, double unit, long first)
    {
        var minimum = (int)Math.Max(.8 / StepSeconds, 8 * unit);
        var rest = new List<double>(level.Length);
        // Schon erkannte Träger ganz weglassen, auch wo sie im Schwund unter die Schwelle fallen
        if (_carriers.Count > 0)
            level = level.Where((_, i) => !_carriers.Exists(c => first + i >= c.Start && first + i < c.End)).ToArray();
        var start = 0;                                // Beginn des laufenden Tons
        for (var i = 0; i <= level.Length; i++)
        {
            if (i < level.Length && level[i] > threshold) continue;
            if (i - start < minimum) for (var k = start; k < i; k++) rest.Add(level[k]);
            if (i < level.Length) rest.Add(level[i]);
            start = i + 1;
        }
        if (rest.Count < 20) return level.Length < 20 ? [_sigma, _sigma, _sigma, _sigma] : Sorted(level);
        return Sorted(rest.ToArray());

        static double[] Sorted(double[] values) { var copy = (double[])values.Clone(); Array.Sort(copy); return copy; }
    }

    /// <summary>Log. Verhältnis „Ton mit Pegel a“ gegen „nur Rauschen“ für den Messwert x (beide in σ).</summary>
    private static double LogRatio(double a, double x)
    {
        // ln I0(ax) ≈ ax − ½ ln(2πax) für große Werte
        var ax = a * x;
        var bessel = ax < 2 ? ax * ax / 4 * (1 - ax * ax / 16 * .6) : ax - .5 * Math.Log(2 * Math.PI * ax) + 1 / (8 * ax);
        return bessel - a * a / 2;
    }

    // ------------------------------------------------------------------ Suche der besten Zeichenfolge

    private enum Kind : byte { Dot, Dash, Gap, Letter, Word, Carrier }
    private readonly record struct Segment(Kind Kind, int Start, int End, double Score);

    private static readonly (double Units, double Low, double High, double Sigma)[] Shapes =
        [(1, .4, 2.2, .42), (3, 1.8, 5, .21), (1, .3, 2.2, .48), (3, 1.8, 5.2, .21)];
    private const double SegmentCost = .9;
    // Dauerträger: Mindestlänge in Punktlängen (Decode wartet 6,5 ab, ein Strich ist höchstens 5 lang). CarrierGap gewichtet Lücken
    // stärker als beim Tasten, sonst gälten Ziffern wie 0 und 9 im Schwund als Träger.
    private const double CarrierUnits = 8, CarrierCost = 10, CarrierGap = 2.5;

    /// <summary>
    /// Beste Folge aus Punkt/Strich/Pausen für llr[0..]. afterMark: davor endete ein Zeichenelement,
    /// sonst beginnt der Abschnitt in einer Pause beliebiger Länge. inCarrier: der Abschnitt beginnt in einem Dauerträger.
    /// </summary>
    private static List<Segment> BestPath((double[] Keyed, double[] Carrier) likelihood, double unit, bool afterMark, out double score,
        bool inCarrier = false, int carrierAtLeast = 0)
    {
        var (llr, steady) = likelihood;
        var n = llr.Length;
        var total = new double[n + 1];
        var held = new double[n + 1];
        for (var i = 0; i < n; i++) { total[i + 1] = total[i] + llr[i]; held[i + 1] = held[i] + steady[i]; }
        const double none = -1e12;
        var best = new double[6][];
        var from = new int[6][];
        for (var k = 0; k < 6; k++)
        {
            best[k] = new double[n + 1];
            from[k] = new int[n + 1];
            Array.Fill(best[k], none);
        }
        // bestes Ende eines Zeichenelements bzw. einer Pause je Zeitpunkt
        var mark = new double[n + 1]; var markKind = new Kind[n + 1];
        var gap = new double[n + 1]; var gapKind = new Kind[n + 1];
        Array.Fill(mark, none);
        Array.Fill(gap, none);
        var carrier = (int)Kind.Carrier;
        if (inCarrier) { mark[0] = best[carrier][0] = 0; markKind[0] = Kind.Carrier; }
        else if (afterMark) mark[0] = 0;
        else { gap[0] = 0; best[(int)Kind.Word][0] = 0; gapKind[0] = Kind.Word; }

        var cost = new double[4][];
        var low = new int[4];
        for (var k = 0; k < 4; k++)
        {
            var s = Shapes[k];
            low[k] = Math.Max(1, (int)Math.Floor(s.Low * unit));
            var high = Math.Max(low[k] + 1, (int)Math.Ceiling(s.High * unit));
            cost[k] = new double[high - low[k] + 1];
            for (var d = low[k]; d <= high; d++)
            {
                var e = (d / unit - s.Units) / (s.Units * s.Sigma);
                cost[k][d - low[k]] = .5 * e * e + SegmentCost;
            }
        }
        var carrierMinimum = Math.Max(carrierAtLeast, (int)Math.Ceiling(CarrierUnits * unit));
        var wordMinimum = Math.Max(2, (int)Math.Round(5 * unit));
        for (var t = 1; t <= n; t++)
        {
            for (var k = 0; k < 4; k++)
            {
                var isMark = k < 2;
                var previous = isMark ? gap : mark;
                var c = cost[k];
                var value = none;
                var start = 0;
                for (int d = low[k], i = 0; i < c.Length && d <= t; d++, i++)
                {
                    var p = previous[t - d];
                    if (p <= none) continue;
                    var v = p - c[i] + (isMark ? total[t] - total[t - d] : 0);
                    if (v > value) { value = v; start = t - d; }
                }
                best[k][t] = value;
                from[k][t] = start;
            }
            // Wortpause: ab fünf Punktlängen, danach beliebig lang
            var word = (int)Kind.Word;
            best[word][t] = best[word][t - 1];
            from[word][t] = from[word][t - 1];
            if (t >= wordMinimum && mark[t - wordMinimum] > none)
            {
                var v = mark[t - wordMinimum] - SegmentCost - .4;
                if (v > best[word][t]) { best[word][t] = v; from[word][t] = t - wordMinimum; }
            }
            if (best[0][t] >= best[1][t]) { mark[t] = best[0][t]; markKind[t] = Kind.Dot; }
            else { mark[t] = best[1][t]; markKind[t] = Kind.Dash; }
            // Dauerträger: länger als jeder Strich, danach beliebig lang
            if (best[carrier][t - 1] > none) best[carrier][t] = best[carrier][t - 1] + steady[t - 1];
            from[carrier][t] = from[carrier][t - 1];
            if (t >= carrierMinimum && gap[t - carrierMinimum] > none)
            {
                var v = gap[t - carrierMinimum] - CarrierCost + held[t] - held[t - carrierMinimum];
                if (v > best[carrier][t]) { best[carrier][t] = v; from[carrier][t] = t - carrierMinimum; }
            }
            if (best[carrier][t] > mark[t]) { mark[t] = best[carrier][t]; markKind[t] = Kind.Carrier; }
            gap[t] = best[2][t]; gapKind[t] = Kind.Gap;
            if (best[3][t] > gap[t]) { gap[t] = best[3][t]; gapKind[t] = Kind.Letter; }
            if (best[4][t] > gap[t]) { gap[t] = best[4][t]; gapKind[t] = Kind.Word; }
        }

        // Ende: angefangene Elemente sind erlaubt (die letzten Schritte bleiben ohnehin unentschieden)
        var end = n;
        var endMark = false;
        score = none;
        var tail = Math.Min(n, (int)(3 * unit));
        for (var t = n; t >= n - tail; t--)
        {
            if (mark[t] > score) { score = mark[t]; end = t; endMark = true; }
            if (t == n && gap[t] > score) { score = gap[t]; end = t; endMark = false; }
        }
        var path = new List<Segment>();
        var position = end;
        while (position > 0 && score > none)
        {
            var kind = endMark ? markKind[position] : gapKind[position];
            var start = from[(int)kind][position];
            if (kind == Kind.Word && start == 0 && !afterMark) break; // Anfangspause
            var sum = kind == Kind.Carrier ? held : total;
            path.Add(new Segment(kind, start, position, sum[position] - sum[start]));
            position = start;
            endMark = !endMark;
        }
        path.Reverse();
        return path;
    }

    // ------------------------------------------------------------------ Einrasten und Lesen

    private static readonly double[] Speeds = [7, 8.2, 9.6, 11.2, 13.1, 15.3, 17.9, 21, 24.5, 28.7, 33.6, 39.3, 46];

    private (double Unit, double Score, int Marks) BestSpeed(double seconds)
    {
        var from = Math.Max(0, _steps.Count - (int)(seconds / StepSeconds));
        var short_ = Likelihood(from, 6 / .75);       // 30 ms: schnell genug für 40 WPM
        var long_ = Likelihood(from, 12 / .75);       // 60 ms: für langsames, leises CW
        (double Unit, double Score, int Marks) best = (0, double.MinValue, 0);
        var top = double.MinValue;
        // Für alle Tempi gleich, sonst gälten Striche von langsamem CW bei einem hohen Tempo als Dauerträger
        const int carrier = (int)(.8 / StepSeconds);
        foreach (var wpm in Speeds)
        {
            var unit = 1.2 / wpm / StepSeconds;
            var path = BestPath(unit >= 16 ? long_ : short_, unit, false, out var score, carrierAtLeast: carrier);
            // Der lange Filter zählt je Rasterschritt nur halb so viel. Zum Vergleich der Tempi daher überall denselben Maßstab nehmen,
            // sonst gewinnt bei langsamem CW ein doppelt so hohes Tempo, und aus Punkten werden Striche.
            var compared = score;
            foreach (var s in path)
            {
                if (s.Kind is not (Kind.Dot or Kind.Dash or Kind.Carrier)) continue;
                if (unit >= 16)
                {
                    var common = s.Kind == Kind.Carrier ? short_.Carrier : short_.Keyed;
                    compared -= s.Score;
                    for (var i = s.Start; i < s.End; i++) compared += common[i];
                }
                // Ein Dauerträger ist kein Grund zum Einrasten
                if (s.Kind == Kind.Carrier) score -= s.Score - CarrierCost;
            }
            if (compared <= top) continue;
            top = compared;
            best = (unit, score, path.Count(s => s.Kind <= Kind.Dash));
        }
        if (best.Marks < 3) return best;
        // Verfeinern aus den gefundenen Längen
        var fine = BestPath(best.Unit >= 16 ? long_ : short_, best.Unit, false, out _, carrierAtLeast: carrier);
        double length = 0, units = 0;
        foreach (var s in fine)
        {
            if (s.Kind is Kind.Word or Kind.Carrier) continue;
            length += s.End - s.Start;
            units += s.Kind is Kind.Dot or Kind.Gap ? 1 : 3;
        }
        if (units > 0) best.Unit = Math.Clamp(length / units, best.Unit * .85, best.Unit * 1.18);
        return best;
    }

    private void TryLock()
    {
        if (_steps.Count < 1.8 / StepSeconds) return;
        var speed = BestSpeed(HistorySeconds);
        if (speed.Marks < 5 || speed.Score < AcquireScore) return;
        _unit = speed.Unit;
        CorrectTone();
        _locked = true;
        _boundary = _firstStep;
        _afterMark = false;
        _code = "";
        _spacePending = false;
        ForgetCarrier();
        _lastMark = LastStep;
        Locked?.Invoke(_tone, Wpm, Math.Clamp(speed.Score / 150, 0, 1));
        Decode();
    }

    private void CheckLock()
    {
        if (LastStep - _lastMark > 12 / StepSeconds)
        {
            // Pause: Tempo und Ton beim nächsten Signal neu bestimmen
            FlushCode();
            SetTone(_tone);
            return;
        }
        CorrectTone();
        var speed = BestSpeed(5);
        if (speed.Marks < 6 || speed.Score < AcquireScore) return;
        var ratio = speed.Unit / _unit;
        if (ratio is > 1.3 or < .77) _unit = speed.Unit;
        else _unit += .3 * (speed.Unit - _unit);
        Locked?.Invoke(_tone, Wpm, Math.Clamp(speed.Score / 150, 0, 1));
    }

    /// <summary>Restablage des Tons aus den letzten 3 s bestimmen und zur Hälfte nachführen.</summary>
    private void CorrectTone()
    {
        var length = Math.Clamp((int)_unit, 8, 24);
        var from = Math.Max(0, _steps.Count - (int)(3 / StepSeconds));
        double bestPower = 0, bestOffset = 0;
        for (var offset = -18.0; offset <= 18; offset += 3)
        {
            var step = -2 * Math.PI * offset * StepSeconds;
            double power = 0;
            for (var start = from; start + length <= _steps.Count; start += length)
            {
                double re = 0, im = 0;
                for (var i = 0; i < length; i++)
                {
                    double c = Math.Cos(step * i), s = Math.Sin(step * i);
                    var (a, b) = _steps[start + i];
                    re += a * c - b * s;
                    im += a * s + b * c;
                }
                power += re * re + im * im;
            }
            if (power > bestPower) { bestPower = power; bestOffset = offset; }
        }
        if (Math.Abs(bestOffset) < 3) return;
        var limit = _hint is { } h ? Math.Clamp(_tone + bestOffset * .5, h - _hintWidth, h + _hintWidth) : _tone + bestOffset * .5;
        _tone = limit;
    }

    private void Decode()
    {
        // Umgebung für die Pegelmessung steht vor _boundary noch im Speicher
        if (_boundary < _firstStep) { _boundary = _firstStep; _afterMark = _inCarrier = false; }
        var from = (int)(_boundary - _firstStep);
        if (_steps.Count - from < 4 * _unit) return;
        var likelihood = Likelihood(from, _unit);
        var llr = likelihood.Keyed;
        var path = BestPath(likelihood, _unit, _afterMark, out _, _inCarrier);
        // Endgültig ist, was weit genug zurückliegt; der Filter braucht am Ende eine halbe Länge Vorlauf
        var settled = llr.Length - (int)(6.5 * _unit);
        var committed = 0;
        var letterEnd = false;
        foreach (var s in path)
        {
            if (s.Kind == Kind.Carrier)
            {
                // Läuft der Träger noch, bis kurz vor das Ende übernehmen und beim nächsten Mal dort weitermachen
                var end = Math.Min(s.End, settled);
                if (end <= s.Start) break;
                FlushCode();
                StartCarrier(_boundary + s.Start, _boundary + end);
                letterEnd = false;
                committed = end;
                if (end < s.End) break;
                continue;
            }
            if (s.Kind == Kind.Word)
            {
                // Wortpause sicher, sobald sie lang genug ist
                if (s.Start + 5.6 * _unit > llr.Length) break;
                FlushCode();
                _spacePending = true;
                _afterMark = _inCarrier = false;
                letterEnd = false;
                committed = s.End < llr.Length ? s.End : Math.Max(s.Start, llr.Length - (int)(2 * _unit));
                continue;
            }
            if (s.End > settled) break;
            // Kurze Pausen gelten erst zusammen mit dem folgenden Zeichenelement
            if (s.Kind is Kind.Gap or Kind.Letter) { letterEnd = s.Kind == Kind.Letter; continue; }
            if (letterEnd) FlushCode();
            letterEnd = false;
            _codeQuality = _code.Length == 0 ? s.Score : Math.Min(_codeQuality, s.Score);
            _code += s.Kind == Kind.Dot ? '.' : '-';
            _afterMark = true;
            _inCarrier = false;
            if (_holding && s.Kind == Kind.Dot && s.Score > 1.2) _heldDots++;
            _lastMark = _boundary + s.End;
            committed = s.End;
        }
        if (path.Count == 0 && !_afterMark) committed = Math.Max(0, llr.Length - (int)(4 * _unit));
        _boundary += committed;
    }

    private void FlushCode()
    {
        if (_code.Length == 0) return;
        var code = _code;
        _code = "";
        // Einzelne schwache Elemente sind Rauschen
        if (_codeQuality < 1.2) return;
        // So viele Striche ohne Punkt gibt es in keinem Text: Schwund zerlegt gerade einen Dauerträger
        _dashOnly = code.Contains('.') ? 0 : _dashOnly + 1;
        if (_dashOnly >= 6 || _dashOnly > 0 && code.Length > 5) { _dashOnly = 0; Hold(); return; }
        var text = CwEncoder.CharOf(code) is { } c ? c.ToString() : code switch
        {
            "...-.-" => "<SK>",
            "-.-.-" => "<KA>",
            ".-..." => "<AS>",
            _ => "?"
        };
        if (_spacePending) Emit(" ");
        _spacePending = false;
        Emit(text);
    }

    // ------------------------------------------------------------------ Dauerträger

    private void StartCarrier(long start, long end)
    {
        if (_inCarrier && _carriers.Count > 0) _carriers[^1] = (_carriers[^1].Start, end);
        else _carriers.Add((start, end));
        _carriers.RemoveAll(c => c.End < _firstStep);
        _inCarrier = _afterMark = true;
        _lastMark = end;
        Hold();
    }

    /// <summary>Text zurückhalten; was schon zurückgehalten ist, liegt zwischen zwei Trägerstücken und stammt vom Schwund.</summary>
    private void Hold()
    {
        // Wortpause gleich melden: Ein Rufzeichen direkt vor dem Träger ist damit vollständig
        if (!_holding && _wordOpen) Output(" ");
        _holding = true;
        _spacePending = false;
        _held.Clear();
        _heldDots = 0;
    }

    private void ForgetCarrier()
    {
        _inCarrier = _holding = false;
        _dashOnly = 0;
        _carriers.Clear();
        _held.Clear();
        _heldDots = 0;
    }

    /// <summary>
    /// Text ausgeben. Nach einem Dauerträger erst, wenn drei Punkte gelesen sind: Schwund zerlegt den Träger in strichähnliche
    /// Stücke, aber nicht in Punkte. Wörter davor, die nur aus Strichen bestehen, fallen weg.
    /// </summary>
    private void Emit(string text)
    {
        if (!_holding) { Output(text); return; }
        _held.Append(text);
        if (_heldDots < 3) return;
        _holding = false;
        var words = _held.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).SkipWhile(w => w.All(c => "TMO0?".Contains(c)));
        _held.Clear();
        Output((_wordOpen ? " " : "") + string.Join(" ", words));
    }

    private void Output(string text)
    {
        if (text.Length == 0) return;
        _wordOpen = text[^1] != ' ';
        TextDecoded?.Invoke(text);
    }
}
