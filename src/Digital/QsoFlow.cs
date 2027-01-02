// Ablauf eines Funkkontakts: Gegenstation aus einer angeklickten Meldung, die üblichen Meldungen und der jeweils nächste Schritt.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ft991aBackup.Digital;

/// <summary>Meldungen eines Kontakts in der üblichen Reihenfolge; Cq = eigener allgemeiner Anruf.</summary>
internal enum QsoStep { Call, Report, RogerReport, Rr73, Bye, Cq }

/// <summary>
/// Merkt sich die Gegenstation und wählt die nächste Meldung. Sendet nichts: Das Ergebnis ist nur Text für das Sendefeld.
/// FT8/FT4: Anruf mit Locator → Rapport → R-Rapport → RR73 → 73. CW, RTTY, PSK31: Anruf, Rapport, Verabschiedung als Klartext.
/// </summary>
internal sealed class QsoFlow
{
    private int snr;
    private bool reportSent;

    internal string Mode { get; private set; } = "";
    internal string Partner { get; private set; } = "";
    internal string Locator { get; private set; } = "";
    /// <summary>Rapport der Gegenstation über das eigene Signal, z. B. „-12“.</summary>
    internal string Received { get; private set; } = "";
    internal QsoStep Step { get; private set; } = QsoStep.Cq;
    /// <summary>73 gesendet oder empfangen.</summary>
    internal bool Done { get; private set; }
    /// <summary>
    /// Anruf bei einer DXpedition mit Fox/Hound: Anruf, R+Rapport, fertig mit dem RR73 der DXpedition. Ein 73 wird nicht gesendet.
    /// </summary>
    internal bool Dxpedition { get; set; }

    /// <summary>Schritte, deren Meldung an diese Gegenstation schon gesendet wurde.</summary>
    internal HashSet<QsoStep> SentSteps { get; } = [];
    /// <summary>Der eigene Rapport ist hinausgegangen und bleibt bis zum Ende des Kontakts gleich.</summary>
    internal bool ReportSent => reportSent;

    /// <summary>„Kontakt mit K1ABC beendet“, dazu die bekannten Rapporte.</summary>
    internal string Summary
    {
        get
        {
            string text = L.F("Kontakt mit {0} beendet.", Partner);
            if (!ReportSent && Received.Length == 0) return text;
            text = text.TrimEnd('.');
            if (ReportSent) text += "  ·  " + L.T("gegeben") + " " + SentReport;
            if (Received.Length > 0) text += "  ·  " + L.T("erhalten") + " " + Received;
            return text;
        }
    }

    private bool Ftx => IsFtx(Mode);
    internal static bool IsFtx(string mode) => mode is "FT8" or "FT4";
    internal string SentReport => Math.Clamp(snr, -30, 49).ToString("+00;-00;+00", CultureInfo.InvariantCulture);

    internal static QsoStep[] StepsFor(string mode) => IsFtx(mode)
        ? [QsoStep.Call, QsoStep.Report, QsoStep.RogerReport, QsoStep.Rr73, QsoStep.Bye, QsoStep.Cq]
        : [QsoStep.Call, QsoStep.Report, QsoStep.Bye, QsoStep.Cq];

    /// <summary>Schritte des laufenden Ablaufs.</summary>
    internal QsoStep[] Steps => Dxpedition ? [QsoStep.Call, QsoStep.RogerReport, QsoStep.Rr73] : StepsFor(Mode);

    internal void Reset(string mode)
    {
        Mode = mode;
        Clear();
    }

    private void Clear()
    {
        Partner = Locator = Received = "";
        Step = QsoStep.Cq;
        Done = reportSent = false;
        snr = 0;
        SentSteps.Clear();
    }

    private void SetPartner(string call)
    {
        if (call == Partner) return;
        Clear();
        Partner = call;
    }

    /// <summary>Absender, Empfänger („CQ“ oder Rufzeichen) und Inhalt einer FT8/FT4-Meldung; null bei freiem Text.</summary>
    internal static (string From, string To, string Last)? Parse(string message)
    {
        var p = message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim('<', '>')).ToArray();
        if (p.Length < 2) return null;
        if (p[0] == "CQ")
        {
            // „CQ DX CALL LOC“ und „CQ CALL“: Rufzeichen ist das erste gültige nach CQ
            int i = Array.FindIndex(p, 1, Digital.Ftx.IsCall);
            return i < 0 ? null : (p[i], "CQ", i + 1 < p.Length ? p[i + 1] : "");
        }
        return Digital.Ftx.IsCall(p[0]) && Digital.Ftx.IsCall(p[1]) ? (p[1], p[0], p.Length > 2 ? p[2] : "") : null;
    }

    /// <summary>
    /// Doppelmeldung einer DXpedition „K1ABC RR73; W9XYZ &lt;T88XYZ&gt; -12“ als zwei Meldungen: „K1ABC &lt;T88XYZ&gt; RR73“ und „W9XYZ &lt;T88XYZ&gt; -12“.
    /// Alles andere bleibt, wie es ist.
    /// </summary>
    internal static string[] Split(string message)
    {
        int at = message.IndexOf(" RR73; ", StringComparison.Ordinal);
        if (at <= 0) return [message];
        string next = message[(at + 7)..];
        var p = next.Split(' ');
        return p.Length == 3 && p[1].StartsWith('<') ? [$"{message[..at]} {p[1]} RR73", next] : [message];
    }

    /// <summary>Der Teil einer Meldung, der mich betrifft; ohne einen solchen der erste.</summary>
    private static string Mine(string message, string myCall)
    {
        var parts = Split(message);
        return Array.Find(parts, p => myCall.Length > 0 && Parse(p) is { } m && m.To == myCall && m.From != myCall) ?? parts[0];
    }

    internal static bool IsFor(string message, string myCall) => myCall.Length > 0 && Parse(Mine(message, myCall)) is { } m && m.To == myCall && m.From != myCall;
    internal static bool IsFrom(string message, string call) => call.Length > 0 && Parse(Split(message)[0])?.From == call;

    /// <summary>
    /// Angeklickte Meldung: Gegenstation übernehmen und den passenden Schritt wählen. CQ oder Meldung an andere → Anruf,
    /// Meldung an das eigene Rufzeichen → was darauf folgt. false = nichts zu beantworten (freier Text, eigene Sendung).
    /// </summary>
    internal bool Click(FtxSpot spot, string myCall)
    {
        if (myCall.Length == 0 || Parse(Mine(spot.Message, myCall)) is not { } m || m.From == myCall) return false;
        SetPartner(m.From);
        Take(spot, m.Last);
        Done = false;
        Step = m.To == myCall ? Next(m.Last) : QsoStep.Call;
        if (Dxpedition && Step is QsoStep.Report or QsoStep.Bye) Step = QsoStep.Call; // ohne Rapport der DXpedition gibt es nur den Anruf
        return true;
    }

    /// <summary>Neue Meldung der Gegenstation an das eigene Rufzeichen führt den Ablauf weiter. true = Schritt oder eigener Rapport geändert, Sendetext erneuern.</summary>
    internal bool Receive(FtxSpot spot, string myCall)
    {
        if (Partner.Length == 0 || spot.Mode != Mode || Parse(Mine(spot.Message, myCall)) is not { } m || m.From != Partner || m.To != myCall) return false;
        var (before, report) = (Step, SentReport);
        Take(spot, m.Last);
        if (Dxpedition && Next(m.Last) is QsoStep.Bye or QsoStep.Report)
        {
            // RR73 zählt nur nach dem eigenen R+Rapport; darauf folgt nichts mehr
            if (Next(m.Last) == QsoStep.Report || !SentSteps.Contains(QsoStep.RogerReport)) return false;
            Step = QsoStep.Rr73;
            SentSteps.Add(QsoStep.Rr73);
            Done = true;
            return false;
        }
        if (m.Last == "73") { Done = true; return false; }
        Step = Next(m.Last);
        if (Step != QsoStep.Bye) Done = false;
        return Step != before || Step is QsoStep.Report or QsoStep.RogerReport && SentReport != report;
    }

    private void Take(FtxSpot spot, string last)
    {
        if (!reportSent) snr = spot.Snr; // ein schon gesendeter Rapport bleibt bei Wiederholungen gleich
        if (IsGrid(last)) Locator = last;
        else if (Report(last) is { } r) Received = r.Value;
    }

    private static bool IsGrid(string t) => t.Length == 4 && t != "RR73" && TxSignal.Grid4(t) == t;

    private static (bool Rogered, string Value)? Report(string t)
    {
        bool rogered = t.StartsWith('R');
        string number = rogered ? t[1..] : t;
        return number.Length >= 2 && number[0] is '+' or '-' && number[1..].All(char.IsAsciiDigit) ? (rogered, number) : null;
    }

    private static QsoStep Next(string last) => last is "RR73" or "RRR" or "73" ? QsoStep.Bye
        : Report(last) is { } r ? (r.Rogered ? QsoStep.Rr73 : QsoStep.RogerReport) : QsoStep.Report;

    /// <summary>Schritt von Hand wählen. Ohne Gegenstation geht nur CQ.</summary>
    internal bool Choose(QsoStep step)
    {
        if (step != QsoStep.Cq && Partner.Length == 0) return false;
        if (Dxpedition && step is not (QsoStep.Call or QsoStep.RogerReport)) return false;
        Step = step;
        return true;
    }

    /// <summary>Nach RR73 kam nichts mehr: Kontakt gilt als beendet.</summary>
    internal void Finish() => Done = Partner.Length > 0;

    /// <summary>
    /// Eine Meldung des aktuellen Schritts geht mit einem anderen Rapport hinaus (vorgemerkt, bevor die Gegenstation neu gemessen wurde, oder von
    /// Hand geändert): Dieser gilt dann für den Kontakt. true = übernommen.
    /// </summary>
    internal bool AdoptReport(string text, string myCall)
    {
        if (reportSent || !Ftx || Partner.Length == 0 || Step is not (QsoStep.Report or QsoStep.RogerReport)) return false;
        string head = $"{Partner} {myCall} " + (Step == QsoStep.RogerReport ? "R" : "");
        if (!text.StartsWith(head, StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(text[head.Length..], "^[+-][0-9]{2}$")) return false;
        int value = int.Parse(text[head.Length..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (value == snr) return false;
        snr = value;
        return true;
    }

    /// <summary>Eigene Sendung: CQ beendet den Bezug zur bisherigen Gegenstation, 73 den Kontakt.</summary>
    internal void Sent(string text, string myCall, string? locator)
    {
        if (text.StartsWith("CQ ", StringComparison.OrdinalIgnoreCase)) { Clear(); return; }
        if (Partner.Length == 0) return;
        SentSteps.UnionWith(Steps.Where(Is));
        if (Is(QsoStep.Report) || Is(QsoStep.RogerReport)) reportSent = true;
        else if (Is(QsoStep.Bye)) Done = true;

        bool Is(QsoStep step) => string.Equals(text, Text(step, myCall, locator), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sendetext eines Schritts.</summary>
    internal string Text(QsoStep step, string myCall, string? locator)
    {
        string grid = TxSignal.Grid4(locator);
        if (step == QsoStep.Cq) return TxSignal.Template(Mode, myCall, locator, -1);
        if (Ftx)
            return Digital.Ftx.Compose(Partner, myCall, step switch
            {
                QsoStep.Call => grid,
                QsoStep.Report => SentReport,
                QsoStep.RogerReport => "R" + SentReport,
                QsoStep.Rr73 => "RR73",
                _ => "73"
            });
        string head = $"{Partner} DE {myCall} ";
        return head + step switch
        {
            QsoStep.Call => $"{myCall} {myCall} PSE K",
            QsoStep.Report => $"UR RST 599 599{(grid.Length > 0 ? $" LOC {grid} {grid}" : "")} HW? K",
            _ => "TNX QSO 73 73"
        };
    }

    // ---------------------------------------------------------------- Rufzeichen im Klartext (CW, RTTY, PSK31)

    private static readonly Regex NoCall = new("^([0-9]+[A-Z]+|[A-R]{2}[0-9]{2}[A-X]{2})$", RegexOptions.CultureInvariant); // „599K“, „JO31AB“

    /// <summary>Rufzeichen an einer Textstelle, "" wenn dort keines steht.</summary>
    internal static string CallAt(string text, int index)
    {
        if (index < 0 || index >= text.Length || !Part(text[index])) return "";
        int from = index, to = index;
        while (from > 0 && Part(text[from - 1])) from--;
        while (to + 1 < text.Length && Part(text[to + 1])) to++;
        if (to - from > 14) return "";
        string word = text[from..(to + 1)].Trim('/').ToUpperInvariant();
        return TxGuard.IsValidTxCall(word) && !NoCall.IsMatch(word) ? word : "";

        static bool Part(char c) => char.IsAsciiLetterOrDigit(c) || c == '/';
    }

    /// <summary>Angeklicktes Rufzeichen übernehmen. Ruft die Station gerade das eigene Rufzeichen („DG1ABC DE K1ABC“), folgt der Rapport, sonst der Anruf.</summary>
    internal bool ClickText(string text, int index, string myCall)
    {
        string call = CallAt(text, index);
        if (call.Length == 0 || myCall.Length == 0 || call == myCall) return false;
        SetPartner(call);
        Done = false;
        int start = Math.Max(0, index - 60);
        string before = text[start..index].ToUpperInvariant();
        Step = Regex.IsMatch(before, $@"\b{Regex.Escape(myCall)}\s+DE\s+({Regex.Escape(call)}\s+)*[A-Z0-9/]*$") ? QsoStep.Report : QsoStep.Call;
        return true;
    }
}
