// Erkennt an den gesendeten und empfangenen Meldungen im Reiter „Digital“, wann ein Kontakt vollständig ist.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Ft991aBackup.Digital;

namespace Ft991aBackup.Logbook;

/// <summary>
/// FT8/FT4: vollständig, sobald beide Rapporte ausgetauscht sind und RR73, RRR oder 73 gesendet oder empfangen wurde.
/// JS8: siehe <see cref="Js8"/>.
/// CW, RTTY, PSK31: vollständig mit dem eigenen 73 an die Gegenstation; der erhaltene Rapport ist dort nicht bekannt.
/// Jeder Kontakt wird genau einmal gemeldet, Wiederholungen danach zählen nicht. Unabhängig vom Ablauf in QsoFlow, damit auch von Hand
/// Geschriebenes zählt.
/// </summary>
internal sealed class ContactTracker
{
    private static readonly TimeSpan Forget = TimeSpan.FromMinutes(30);
    private static readonly Regex Report = new(@"^R?([+-]\d{2})$", RegexOptions.CultureInvariant);
    private static readonly Regex Rst = new(@"\b[1-5][1-9][1-9]\b", RegexOptions.CultureInvariant);

    private sealed class Contact
    {
        internal DateTime Start, Last;
        internal string Band = "", Sent = "", Received = "";
        internal long Hz;
        internal bool WeSent, Confirmed, Ended, Logged;
    }

    private readonly Dictionary<(string Mode, string Call), Contact> contacts = [];
    /// <summary>Locatoren aus CQ-Rufen und Anrufen an andere: Wer auf ein CQ antwortet, bekommt den Locator nicht noch einmal.</summary>
    private readonly Dictionary<string, string> locators = [];

    /// <summary>Vollständiger Kontakt mit Rufzeichen, Zeiten, Frequenz, Betriebsart, Rapporten und Locator.</summary>
    internal event Action<QsoRecord>? Completed;

    /// <summary>FT8/FT4-Meldung, gesendet oder empfangen. hz = Sendefrequenz (Gerät plus Ton) bzw. beim Empfang die Gerätefrequenz.</summary>
    internal void Ftx(string mode, string message, bool sent, DateTime utc, long hz, string myCall)
    {
        // Die Doppelmeldung einer DXpedition zählt als zwei Meldungen
        foreach (string part in QsoFlow.Split(message)) FtxPart(mode, part, sent, utc, hz, myCall);
    }

    private void FtxPart(string mode, string message, bool sent, DateTime utc, long hz, string myCall)
    {
        if (myCall.Length == 0 || QsoFlow.Parse(message) is not { } m) return;
        if (!sent && m.Last.Length == 4 && m.Last != "RR73" && TxSignal.Grid4(m.Last) == m.Last)
        {
            if (locators.Count > 5000) locators.Clear();
            locators[m.From] = m.Last;
        }
        if (m.To == "CQ" || (sent ? m.From != myCall : m.To != myCall || m.From == myCall)) return;
        string call = sent ? m.To : m.From, band = Adif.BandOf(hz);
        bool report = Report.Match(m.Last) is { Success: true }, end = m.Last is "RR73" or "RRR" or "73";
        // Anruf (mit Locator oder nur Rufzeichen) nach einem fertigen Kontakt beginnt einen neuen
        var c = Find(mode, call, utc, band, !report && !end);
        if (sent)
        {
            c.WeSent = true;
            if (hz > 0) c.Hz = hz;
            if (report && !c.Logged) c.Sent = m.Last.TrimStart('R');
        }
        else if (report && !c.Logged) c.Received = m.Last.TrimStart('R');
        if (end && c.Sent.Length > 0 && c.Received.Length > 0) c.Confirmed = true;
        if (c.Confirmed) Finish(mode, call, c);
    }

    /// <summary>
    /// JS8: vollständige Meldung, gesendet oder empfangen. Fertig mit einem 73 (von wem auch immer), wenn beide Seiten einander etwas geschickt haben.
    /// call = Gegenstation, hz wie bei FT8.
    /// </summary>
    internal void Js8(string call, string text, string report, string grid, bool sent, DateTime utc, long hz)
    {
        if (call.Length == 0) return;
        bool end = Regex.IsMatch(text, @"(?<![\w+-])73(?!\w)", RegexOptions.CultureInvariant);
        var c = Find("JS8", call, utc, Adif.BandOf(hz), !end);
        if (grid.Length >= 4) locators[call] = grid;
        if (sent) { c.WeSent = true; if (hz > 0) c.Hz = hz; }
        else c.Confirmed = true; // sie hat an mich gerichtet gesendet
        if (!c.Logged && report.Length > 0) { if (sent) c.Sent = report; else c.Received = report; }
        c.Ended |= end;
        if (c is { Ended: true, WeSent: true, Confirmed: true }) Finish("JS8", call, c);
    }

    /// <summary>Eigene Sendung in CW, RTTY oder PSK31 an die gewählte Gegenstation.</summary>
    internal void Text(string mode, string text, string partner, DateTime utc, long hz)
    {
        if (partner.Length == 0 || !Regex.IsMatch(text, $@"(?<![A-Z0-9/]){Regex.Escape(partner)}(?![A-Z0-9/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return;
        bool end = Regex.IsMatch(text, @"\b73\b", RegexOptions.CultureInvariant);
        var c = Find(mode, partner, utc, Adif.BandOf(hz), !end);
        c.WeSent = true;
        if (hz > 0) c.Hz = hz;
        if (!c.Logged && Rst.Match(text) is { Success: true } rst) c.Sent = rst.Value;
        if (end) Finish(mode, partner, c);
    }

    private Contact Find(string mode, string call, DateTime utc, string band, bool opening)
    {
        foreach (var old in contacts.Where(x => utc - x.Value.Last > Forget).Select(x => x.Key).ToList()) contacts.Remove(old);
        if (!contacts.TryGetValue((mode, call), out var c) || c.Logged && opening || c.Band != band && c.Band.Length > 0 && band.Length > 0) contacts[(mode, call)] = c = new Contact { Start = utc };
        if (band.Length > 0) c.Band = band; // ohne Verbindung zum Gerät unbekannt
        c.Last = utc;
        return c;
    }

    private void Finish(string mode, string call, Contact c)
    {
        if (c.Logged || !c.WeSent) return;
        c.Logged = true;
        var r = new QsoRecord { Call = call, Mode = mode, FrequencyHz = c.Hz, Start = c.Start, End = c.Last < c.Start ? c.Start : c.Last };
        r["RST_SENT"] = c.Sent;
        r["RST_RCVD"] = c.Received;
        r["GRIDSQUARE"] = locators.GetValueOrDefault(call, "");
        Completed?.Invoke(r);
    }
}
