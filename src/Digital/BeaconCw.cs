// Mitlesen der gewählten Dauerbake: Empfangston über den gemeinsamen Eingang, Text aus dem CW-Decoder des Reiters Digital.
// Nur Empfang – der COM-Port wird nicht berührt.
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ft991aBackup.Digital;

/// <summary>Mitgelesener Text einer Bake. Als gehört gilt sie erst, wenn ihr ganzes Rufzeichen darin steht.</summary>
internal sealed class BeaconText
{
    /// <summary>Darüber wird vorn gekürzt.</summary>
    internal const int MaxLength = 4000;
    private readonly Regex? _call;
    private readonly StringBuilder _text = new();
    private DateTime _appended;
    private int _searched;                            // bis hierhin ist das Rufzeichen gesucht

    /// <summary>Fundstellen in <see cref="Text"/>.</summary>
    public List<(int Start, int Length)> Matches { get; } = [];
    public string Text => _text.ToString();
    public int Length => _text.Length;
    public int Count { get; private set; }
    public DateTime LastUtc { get; private set; }

    public BeaconText(string call)
    {
        // „F5SN/B“ ruft auch als „F5SN“; der Decoder setzt manchmal eine Wortpause mitten ins Rufzeichen
        var main = call.Split('/').OrderByDescending(p => p.Length).First();
        // Nur ganze Rufzeichen: Daneben darf kein Zeichen stehen, auch kein unlesbares („?“); fehlt die Wortpause, darf es sich selbst folgen.
        // Das Zeichen dahinter muss schon da sein, sonst könnte das Rufzeichen noch weitergehen.
        const string part = @"\p{L}\p{Nd}?";
        if (main.Length >= 3) _call = new Regex($"(?<![{part}])(?:(?<call>{string.Join(" ?", main.Select(c => Regex.Escape(c.ToString())))}))+(?=[^{part}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public void Append(string text, DateTime utc)
    {
        if (_text.Length == 0) text = text.TrimStart();
        _text.Append(text);
        _appended = utc;
        Search();
        if (_text.Length <= MaxLength) return;
        int cut = _text.Length - MaxLength / 2;
        while (cut < _text.Length && !char.IsWhiteSpace(_text[cut])) cut++; // nicht mitten im Wort, sonst bliebe von „XHB9F“ „HB9F“ übrig
        _text.Remove(0, cut);
        _searched = Math.Max(0, _searched - cut);
        for (int i = 0; i < Matches.Count; i++) Matches[i] = (Matches[i].Start - cut, Matches[i].Length);
        Matches.RemoveAll(m => m.Start < 0);
    }

    private void Search()
    {
        if (_call?.Matches(Text, _searched) is not { } found) return;
        foreach (Match m in found)
        {
            foreach (Capture c in m.Groups["call"].Captures) { Matches.Add((c.Index, c.Length)); Count++; }
            _searched = m.Index + m.Length;
            LastUtc = _appended;
        }
    }

    /// <summary>Nach einer Empfangspause in einer neuen Zeile weiter; ein Rufzeichen am Ende ist damit vollständig.</summary>
    public void Break()
    {
        if (_text.Length == 0 || _text[^1] == '\n') return;
        _text.Append('\n');
        Search();
    }
}

/// <summary>Liest CW vom Empfangston, unabhängig vom Decoder im Reiter Digital: Beide hören am selben Eingang.</summary>
internal sealed class BeaconCwReader
{
    /// <summary>Ton vom Umschalten (WLAN kommt verzögert an) gehört noch zur vorigen Frequenz.</summary>
    private const double SkipSeconds = .6;
    /// <summary>So lange ohne Ton: „kein Ton“.</summary>
    private const int SilenceMs = 3000;

    private sealed class Session
    {
        public readonly CancellationTokenSource Stop = new();
        public readonly ConcurrentQueue<string> Text = new();
        public required AudioInputDevice Device;
        public long LastSamples = Environment.TickCount64;
        public volatile bool Locked, InCarrier, Ended;
        public volatile int Wpm, ToneHz;
        public volatile string? Problem;
    }

    private Session? _session;

    public bool Running => _session is { Ended: false };
    public AudioInputDevice? Device => _session?.Device;
    /// <summary>CW-Signal eingerastet (das kann auch eine andere Station sein).</summary>
    public bool Locked => _session is { Locked: true, Ended: false };
    /// <summary>Die Bake sendet gerade ihren Dauerträger, es kommt also kein Text.</summary>
    public bool InCarrier => Locked && _session is { InCarrier: true };
    public int Wpm => _session?.Wpm ?? 0;
    public int ToneHz => _session?.ToneHz ?? 0;
    public bool Silent => _session is { } s && Environment.TickCount64 - Interlocked.Read(ref s.LastSamples) > SilenceMs;
    public string? Problem => _session?.Problem;
    /// <summary>Für den Selbsttest.</summary>
    internal CancellationTokenSource? Source => _session?.Stop;

    public void Start(AudioInputDevice device)
    {
        Stop();
        var session = _session = new Session { Device = device };
        new Thread(() => Run(session)) { IsBackground = true, Name = "Baken mitlesen" }.Start();
    }

    /// <summary>Beenden; noch nicht abgeholter Text verfällt.</summary>
    public void Stop()
    {
        if (_session is { } s) lock (s) if (!s.Ended) s.Stop.Cancel();
        _session = null;
    }

    /// <summary>Neuer Text seit dem letzten Aufruf; "\n" = das Signal war zwischendurch weg.</summary>
    public IEnumerable<string> Take()
    {
        while (_session is { } s && s.Text.TryDequeue(out var text)) yield return text;
    }

    private static void Run(Session session)
    {
        try
        {
            CwReceiver receiver = null!;
            int skip = 0;
            SharedAudioInput.Read(session.Device, session.Stop.Token, rate =>
            {
                skip = (int)(rate * SkipSeconds);
                receiver = new CwReceiver(rate);
                receiver.TextDecoded += session.Text.Enqueue;
                receiver.Locked += (tone, wpm, _) => { session.ToneHz = (int)Math.Round(tone); session.Wpm = wpm; };
            }, samples =>
            {
                Interlocked.Exchange(ref session.LastSamples, Environment.TickCount64);
                if (skip > 0) { skip -= samples.Length; return; }
                receiver.Process(samples);
                if (session.Locked && !receiver.IsLocked) session.Text.Enqueue("\n");
                session.Locked = receiver.IsLocked;
                session.InCarrier = receiver.InCarrier;
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { session.Problem = ex.Message; } // z. B. USB-Kabel gezogen
        finally { lock (session) { session.Ended = true; session.Stop.Dispose(); } }
    }
}
