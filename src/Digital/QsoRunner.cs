// Selbsttätiger Ablauf eines FT8/FT4-Kontakts nach dem ersten „Senden“: Folgemeldungen bis 73, höchstens drei Versuche je Meldung, dann Rückfrage.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal enum QsoAction { None, Send, Ask, Finish }

/// <summary>Warum der Ablauf steht und fragt.</summary>
internal enum QsoPause { NoAnswer, Busy, NoReception }

/// <summary>
/// Entscheidet nur, was als Nächstes geschieht; sendet nicht selbst. Entschieden wird nach jedem ausgewerteten Takt der Gegenstation:
/// Ohne Empfang wird also nie weitergesendet. Bis zur Antwort auf die Rückfrage bleibt es still.
/// </summary>
internal sealed class QsoRunner(QsoFlow flow)
{
    internal const int MaxAttempts = 3;
    /// <summary>Anrufe bei einer DXpedition je „Senden“: zwei Minuten, dann Rückfrage (Entscheidung DG1MLK 2026-12-30).</summary>
    internal const int MaxDxpeditionCalls = 4;
    /// <summary>Notbremse, falls sich die Schritte im Kreis drehen: so viele Sendungen höchstens bis zur Rückfrage.</summary>
    internal const int MaxTotal = 12;

    private bool armed, insist, answered;
    private QsoStep step;
    private int total, misses;
    /// <summary>So viele Sendungen dürfen hintereinander ausfallen, weil das Gerät nicht antwortet.</summary>
    internal const int MaxMisses = 3;
    private long lastSlot, busySlot, heardSlot, mineSlot;
    private DateTimeOffset lastActivity;
    private double period = 15;

    internal bool Active { get; private set; }
    internal QsoPause? Pause { get; private set; }
    /// <summary>Die Gegenstation hat während der Rückfrage doch noch geantwortet.</summary>
    internal bool AnsweredLate { get; private set; }
    /// <summary>Schritt, zu dem <see cref="Attempts"/> gehört.</summary>
    internal QsoStep Step => step;
    /// <summary>So oft wurde die aktuelle Meldung schon gesendet.</summary>
    internal int Attempts { get; private set; }
    /// <summary>So oft geht die Meldung dieses Schritts höchstens hinaus.</summary>
    internal int LimitFor(QsoStep of) => flow.Dxpedition && of == QsoStep.Call ? MaxDxpeditionCalls : MaxAttempts;
    /// <summary>Gerader (0) oder ungerader (1) eigener Takt.</summary>
    internal int Parity { get; private set; }
    /// <summary>Station, der die Gegenstation gerade antwortet.</summary>
    internal string BusyWith { get; private set; } = "";

    /// <summary>Der Nutzer hat „Senden“ gedrückt. Erst wenn genau die vorbereitete Meldung hinausgeht, beginnt der Ablauf.</summary>
    internal void Arm()
    {
        Stop();
        armed = true;
    }

    internal void Stop()
    {
        Active = armed = false;
        Pause = null;
    }

    /// <summary>Eine Meldung geht hinaus. expected: Text des aktuellen Schritts.</summary>
    internal void Sent(string text, string expected, DateTimeOffset start)
    {
        if (!Begin(text, expected, start)) return;
        Attempts++;
        total++;
        misses = 0;
        lastActivity = start;
    }

    /// <summary>
    /// Die Meldung ist ausgefallen, weil das Gerät nicht (rechtzeitig) geantwortet hat; gesendet wurde nichts. Der Kontakt geht im nächsten
    /// passenden Takt weiter, auch wenn es die erste Meldung nach „Senden“ war. Nach drei Ausfällen hintereinander ist Schluss.
    /// </summary>
    internal void Missed(string text, string expected, DateTimeOffset start, DateTimeOffset now)
    {
        if (!Begin(text, expected, start)) return;
        lastActivity = now;
        if (++misses >= MaxMisses) Stop();
    }

    private bool Begin(string text, string expected, DateTimeOffset start)
    {
        period = TxSignal.PeriodOf(flow.Mode);
        if (!Active)
        {
            if (!armed || period <= 0 || flow.Partner.Length == 0 || flow.Step == QsoStep.Cq || !string.Equals(text, expected, StringComparison.OrdinalIgnoreCase)) { armed = false; return false; }
            armed = false;
            Active = true;
            step = flow.Step;
            Attempts = total = misses = 0;
            answered = insist = false;
            lastSlot = busySlot = heardSlot = mineSlot = long.MinValue;
            Parity = (int)(TxSignal.SlotIndex(start, period) % 2);
        }
        return true;
    }

    /// <summary>Sendung zu Ende. ok = vollständig und ohne Fehler.</summary>
    internal void Ended(bool ok, DateTimeOffset now)
    {
        if (!ok) Stop();
        lastActivity = now;
    }

    /// <summary>Empfangene Meldung, vor <see cref="SlotDecoded"/> desselben Takts und nach QsoFlow.Receive.</summary>
    internal void Heard(FtxSpot spot, string myCall)
    {
        if (!Active && Pause is null) return;
        foreach (string part in QsoFlow.Split(spot.Message)) HeardPart(spot, part, myCall);
    }

    private void HeardPart(FtxSpot spot, string message, string myCall)
    {
        if (QsoFlow.Parse(message) is not { } m || m.From != flow.Partner) return;
        heardSlot = TxSignal.SlotIndex(spot.Time, period);
        if (m.To == myCall) { answered = true; AnsweredLate = Pause is not null; busySlot = long.MinValue; mineSlot = heardSlot; return; }
        // CQ: hat mich nicht gehört. RR73/73 an andere: ist gleich wieder frei. Sonst läuft dort ein Kontakt
        // Eine DXpedition arbeitet immer mit mehreren zugleich, dort ist das kein Grund anzuhalten
        // Steht im selben Takt auch etwas für mich (Doppelmeldung, Mehrfachsendung), gilt das
        if (flow.Dxpedition || m.To == "CQ" || m.Last is "RR73" or "RRR" or "73" || mineSlot == heardSlot) return;
        busySlot = heardSlot;
        BusyWith = m.To;
    }

    /// <summary>Ein Takt ist ausgewertet (die Vorab-Auswertung zählt, die am Taktende danach nicht mehr).</summary>
    internal QsoAction SlotDecoded(DateTimeOffset time)
    {
        if (!Active) return QsoAction.None;
        long slot = TxSignal.SlotIndex(time, period);
        if (slot % 2 == Parity || slot <= lastSlot) return QsoAction.None;
        // DXpedition nur anrufen, solange sie zu lesen ist. Der Takt bleibt offen, vielleicht findet sie erst die Auswertung am Taktende;
        // ist sie eine Minute lang nicht zu lesen, hält Tick an
        if (flow.Dxpedition && flow.Step == QsoStep.Call && heardSlot != slot && Attempts < LimitFor(QsoStep.Call)) return QsoAction.None;
        lastSlot = slot;
        bool heard = answered;
        answered = false;
        if (flow.Step != step) { step = flow.Step; Attempts = 0; }
        // 73 der Gegenstation ist da: nichts mehr zu senden
        if (flow.Done && step != QsoStep.Bye) return Finish();
        // Nach RR73 und 73 ist Stille der Normalfall: nur wiederholen, wenn die Gegenstation ihre Meldung wiederholt
        if (Attempts > 0 && (step is QsoStep.Rr73 or QsoStep.Bye) && !heard) return Finish();
        if (step == QsoStep.Bye && Attempts >= MaxAttempts) return Finish();
        if (busySlot == slot && !insist) return Ask(QsoPause.Busy);
        return Attempts >= LimitFor(step) || total >= MaxTotal ? Ask(QsoPause.NoAnswer) : QsoAction.Send;
    }

    private QsoAction Finish()
    {
        Stop();
        return QsoAction.Finish;
    }

    private QsoAction Ask(QsoPause reason)
    {
        Active = false;
        Pause = reason;
        AnsweredLate = false;
        return QsoAction.Ask;
    }

    /// <summary>Regelmäßig aufrufen: Bleibt die Auswertung aus, anhalten statt blind zu senden.</summary>
    internal QsoAction Tick(DateTimeOffset now) =>
        Active && (now - lastActivity).TotalSeconds > 4 * period ? Ask(QsoPause.NoReception) : QsoAction.None;

    /// <summary>„Weiter versuchen“: wieder drei Versuche. War die Gegenstation beschäftigt, gilt das jetzt trotzdem.</summary>
    internal void Continue(DateTimeOffset now)
    {
        if (Pause is null) return;
        insist = Pause == QsoPause.Busy;
        Pause = null;
        Active = true;
        answered = false;
        Attempts = total = 0;
        lastActivity = now;
    }
}
