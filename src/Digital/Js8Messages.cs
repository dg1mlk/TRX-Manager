// JS8: gelesene Rahmen zu Meldungen zusammensetzen.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Eine JS8-Meldung; sie wächst, solange weitere Teile ankommen.</summary>
internal sealed class Js8Message
{
    internal DateTimeOffset Time { get; init; }
    internal DateTimeOffset LastTime { get; set; }
    internal FtxProtocol Speed { get; init; } = FtxProtocol.Js8Normal;
    internal double AudioHz { get; set; }
    internal int Snr { get; set; }
    /// <summary>Absender, leer = noch nicht bekannt (Anfang verpasst).</summary>
    internal string From { get; set; } = "";
    /// <summary>Empfänger oder Gruppe, leer = an niemanden gerichtet.</summary>
    internal string To { get; set; } = "";
    /// <summary>Befehl ohne Leerzeichen am Rand („SNR“, „HW CPY?“), leer bei freiem Text.</summary>
    internal string Command { get; set; } = "";
    /// <summary>Rapport, den der Absender gibt, sonst leer.</summary>
    internal string Report { get; set; } = "";
    internal string Grid { get; set; } = "";
    internal string Text { get; set; } = "";
    internal bool IsCq { get; set; }
    internal bool IsHeartbeat { get; set; }
    /// <summary>Das Ende ist angekommen, oder es kommt nichts mehr.</summary>
    internal bool Complete { get; set; }
    /// <summary>Mindestens ein Teil fehlt.</summary>
    internal bool Gap { get; set; }
    /// <summary>Nur bei eigenen Sendungen.</summary>
    internal bool Own { get; init; }
    internal TxPowerNote? Power { get; init; }
    /// <summary>Eigene Sendung: laufender Teil, Zahl der Teile und Anteil des Textes, der damit draußen ist (0 … 1).</summary>
    internal int Part { get; set; } = 1;
    internal int Parts { get; set; } = 1;
    internal double Share { get; set; } = 1;

    /// <summary>Wie sie in der Liste steht: Empfänger, Befehl und Text.</summary>
    internal string Line => (To.Length > 0 ? To + " " : "") + Text + (Complete || Own ? "" : " …");
}

/// <summary>
/// Ordnet jeden Rahmen nach Geschwindigkeit und Tonhöhe seiner Meldung zu. Gemeldet wird nach jedem Rahmen dieselbe Meldung erneut.
/// Aus einem Thread benutzen.
/// </summary>
internal sealed class Js8Assembler
{
    /// <summary>So weit darf die Tonhöhe zwischen zwei Teilen abweichen (Drift, Messfehler).</summary>
    private const double ToleranceHz = 8;
    /// <summary>So viele Takte ohne Fortsetzung, dann gilt die Meldung als abgebrochen.</summary>
    private const int MaxMissed = 2;

    private sealed class Open(Js8Message message)
    {
        internal readonly Js8Message Message = message;
        internal string Data = "", Command = "";
    }

    private readonly List<Open> _open = [];

    internal event Action<Js8Message>? Updated;

    internal void Clear() => _open.Clear();

    /// <summary>Takt ausgewertet: Meldungen, die nicht mehr weitergehen, abschließen.</summary>
    internal void Expire(DateTimeOffset now)
    {
        foreach (var open in _open.Where(o => (now - o.Message.LastTime).TotalSeconds > (MaxMissed + 1.5) * o.Message.Speed.SlotSeconds).ToArray()) Close(open, true);
    }

    private void Close(Open open, bool cut)
    {
        _open.Remove(open);
        open.Message.Complete = true;
        open.Message.Gap |= cut;
        Updated?.Invoke(open.Message);
    }

    internal void Add(FtxSpot spot)
    {
        if (spot.Js8 is not { } frame || spot.Js8Speed is not { } speed) return;
        Expire(spot.Time);
        var open = _open.Where(o => o.Message.Speed == speed && Math.Abs(o.Message.AudioHz - spot.AudioHz) <= ToleranceHz && o.Message.LastTime < spot.Time)
            .MinBy(o => Math.Abs(o.Message.AudioHz - spot.AudioHz));
        if (frame.First && open is not null) { Close(open, true); open = null; }
        if (open is null)
        {
            open = new Open(new Js8Message { Time = spot.Time, LastTime = spot.Time, Speed = speed, AudioHz = spot.AudioHz, Snr = spot.Snr, Gap = !frame.First });
            _open.Add(open);
        }
        else if ((spot.Time - open.Message.LastTime).TotalSeconds > 1.5 * speed.SlotSeconds)
        {
            open.Message.Gap = true;
            open.Data += " … ";
        }
        var m = open.Message;
        m.LastTime = spot.Time;
        m.AudioHz = spot.AudioHz;
        m.Snr = spot.Snr;
        Apply(open, frame);
        if (frame.Last) Close(open, false);
        else Updated?.Invoke(m);
    }

    private static void Apply(Open open, Js8Frame frame)
    {
        var m = open.Message;
        if (frame.From.Length > 0 && frame.From != Js8Text.Placeholder) m.From = frame.From;
        if (frame.To.Length > 0 && frame.To != Js8Text.Placeholder) m.To = frame.To;
        if (frame.Grid.Length > 0) m.Grid = frame.Grid;
        switch (frame.Kind)
        {
            case Js8Kind.Cq or Js8Kind.Heartbeat:
                (m.IsCq, m.IsHeartbeat) = (frame.Kind == Js8Kind.Cq, frame.Kind == Js8Kind.Heartbeat);
                open.Command = frame.Text + (frame.Grid.Length > 0 ? " " + frame.Grid : "");
                break;
            case Js8Kind.Directed or Js8Kind.CompoundDirected:
                m.Command = frame.Command.Trim();
                m.Report = m.Command is "SNR" or "HEARTBEAT SNR" ? frame.Number : "";
                open.Command = (frame.Command + (frame.Number.Length > 0 ? " " + frame.Number : "")).Trim();
                break;
            case Js8Kind.Data:
                open.Data += frame.Text;
                break;
        }
        var data = open.Data;
        // Freier Text trägt sein Rufzeichen vorne: „DL1ABC: HALLO“
        if (m.To.Length == 0 && open.Command.Length == 0 && data.IndexOf(": ", StringComparison.Ordinal) is > 2 and < 13 and var colon && Js8Text.IsCall(data[..colon]) && !Js8Text.IsGroup(data[..colon]))
        {
            m.From = data[..colon];
            data = data[(colon + 2)..];
        }
        // Befehle wie MSG hängen eine Prüfsumme an; sie gehört nicht zum Text
        if (frame.Last && data.Length > 4 && Js8Text.HasChecksum(m.Command == ">" ? ">" : " " + m.Command) && data[^4] == ' ')
        {
            if (Js8Text.Checksum(data[..^4]) == data[^3..]) data = data[..^4];
            else m.Gap = true;
        }
        m.Text = (open.Command + (open.Command.Length > 0 && data.Length > 0 ? " " : "") + data).Trim();
    }
}
