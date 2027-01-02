// Selbsttest „Rufe beantworten“: Ablauf eines Kontakts, selbsttätige Folgemeldungen, Rufzeichen im Text, Klicks im Reiter Digital. Sendet nur an ein simuliertes Gerät.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup.Digital;

internal static class QsoSelfTest
{
    private const string Call = "W9XYZ";
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        if (!condition) { ok = false; log.WriteLine("  Rufe beantworten FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        string keep = TxGuard.Callsign;
        try
        {
            TxGuard.SetCallsign(Call);
            Flow();
            Runner();
            if (OperatingSystem.IsWindows()) { OwnTexts(); Callers(); Clicks(); Retune(); Waits(); Follow(); }
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine("Rufe beantworten: Ablauf CQ bis 73, drei Versuche und Rückfrage, Rufzeichen im Text, Klick füllt Text, Ton und Takt " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    /// <summary>Eigener Text: Eingabe beim ersten Klick, danach Einsetzen; gesendet wird nichts, gemerkt wird er für alle Betriebsarten.</summary>
    private static void OwnTexts()
    {
        Check(OwnText.Clean(" a\r\nb\t ") == "a  b" && OwnText.Clean(new string('x', 900)).Length == OwnText.MaxLength, "eigener Text: Bereinigen");
        var rig = new RigControl(() => null);
        using var form = new System.Windows.Forms.Form { ShowInTaskbar = false, Opacity = 0, Size = new System.Drawing.Size(1300, 860) };
        using var page = new DigitalPage(rig) { Automatic = false, Visible = true };
        form.Controls.Add(page);
        form.Show();
        var (insert, edit) = page.Contact.OwnTextButtons;
        var bar = page.TransmitBar;
        try
        {
            OwnText.Save("");
            foreach (string mode in new[] { "CW", "RTTY", "MFSK", "OLIVIA", "PSK31" })
            {
                page.TestSelect(mode);
                Check(insert.Visible && edit.Visible && !insert.Checked && edit.Right <= edit.Parent!.ClientSize.Width, "eigener Text: Schaltfläche in " + mode);
            }
            int asked = 0;
            string? answer = null;
            page.TestOwnText = _ => { asked++; return answer; };
            insert.PerformClick();
            Check(asked == 1 && bar.Prepared.Text == "" && !insert.Checked, "eigener Text: abgebrochen");
            answer = "Rig IC-7110 10 W";
            insert.PerformClick();
            Check(asked == 2 && bar.Prepared.Text == answer && insert.Checked && OwnText.Load() == answer, "eigener Text: eingeben und einsetzen");
            page.TestText("W9XYZ DE G4ABC PSE K");
            page.Flow.ClickText("W9XYZ DE G4ABC PSE K", 10, Call);
            bar.TestType("selbst geschrieben");
            insert.PerformClick();
            Check(asked == 2 && bar.Prepared.Text == answer && page.Flow.Partner == "G4ABC" && !bar.Active, "eigener Text: fragt erneut oder verliert die Gegenstation");
            page.TestSelect("RTTY");
            Check(bar.Prepared.Text == "" && !insert.Checked, "eigener Text: nach Wechsel der Betriebsart");
            answer = "50 € für alle";
            edit.PerformClick();
            Check(asked == 3 && bar.Prepared.Text == "" && OwnText.Load() == answer, "eigener Text: Ändern setzt ungefragt ein");
            insert.PerformClick();
            Check(bar.Prepared.Text == answer && bar.StatusText.Contains('€'), "eigener Text: nicht sendbare Zeichen, " + bar.StatusText);
            using var dialog = new OwnTextDialog("TNX", bar.ProblemOf);
            string hint = dialog.Note;
            dialog.TestType("5 €");
            Check(dialog.Note != hint && dialog.Note.Contains('€'), "eigener Text: Hinweis bei der Eingabe");
            dialog.TestType("TNX");
            Check(dialog.Note == hint && dialog.Value == "TNX", "eigener Text: Hinweis verschwindet");
            page.TestSelect("FT8");
            Check(!insert.Visible, "eigener Text: in FT8 sichtbar");
        }
        finally { OwnText.Save(""); }
    }

    /// <summary>Ablauf eines Kontakts von beiden Seiten, Wiederholungen, Rufzeichen im Klartext.</summary>
    private static void Flow()
    {
        var f = new QsoFlow();
        f.Reset("FT8");
        FtxSpot S(string m, int snr = -7) => new("FT8", DateTimeOffset.UnixEpoch, snr, 0, 1500, m);
        string Now() => f.Text(f.Step, Call, "JO31");
        void Send() => f.Sent(Now(), Call, "JO31");
        // Ich antworte auf CQ
        Check(!f.Choose(QsoStep.Report) && !f.Receive(S("W9XYZ K1ABC -12"), Call), "ohne Gegenstation nur CQ");
        Check(f.Click(S("CQ K1ABC FN42"), Call) && f.Locator == "FN42" && Now() == "K1ABC W9XYZ JO31", "Ablauf: Anruf");
        Send();
        Check(!f.Receive(S("G4ABC K1ABC -12"), Call) && !f.Receive(S("W9XYZ G4ABC -12"), Call) && f.Step == QsoStep.Call, "Ablauf: fremde Meldungen ändern nichts");
        Check(f.Receive(S("W9XYZ K1ABC -12", -9), Call) && Now() == "K1ABC W9XYZ R-09" && f.Received == "-12", "Ablauf: R-Rapport");
        Send();
        Check(!f.Receive(S("W9XYZ K1ABC -12", 4), Call) && Now() == "K1ABC W9XYZ R-09", "Ablauf: Wiederholung mit gleichem Rapport");
        Check(f.Receive(S("W9XYZ K1ABC RR73"), Call) && Now() == "K1ABC W9XYZ 73" && !f.Done, "Ablauf: 73");
        Send();
        Check(f.Done, "Ablauf: beendet");
        // Jemand antwortet auf mein CQ
        f.Sent("CQ W9XYZ JO31", Call, "JO31");
        Check(f.Partner == "" && !f.Done && Now() == "CQ W9XYZ JO31", "Ablauf: eigener CQ-Ruf");
        Check(QsoFlow.IsFor("W9XYZ G4ABC IO91", Call) && QsoFlow.IsFor("<W9XYZ> G4ABC -01", Call) && !QsoFlow.IsFor("CQ G4ABC IO91", Call) && !QsoFlow.IsFor("W9XYZ G4ABC IO91", ""), "Meldung an mich");
        Check(f.Click(S("W9XYZ G4ABC IO91", 3), Call) && Now() == "G4ABC W9XYZ +03", "Ablauf: Rapport");
        Check(f.Receive(S("W9XYZ G4ABC R-05"), Call) && Now() == "G4ABC W9XYZ RR73", "Ablauf: RR73");
        Check(!f.Receive(S("W9XYZ G4ABC 73"), Call) && f.Done && Now() == "G4ABC W9XYZ RR73", "Ablauf: 73 empfangen");

        const string line = "CQ CQ DE K1ABC K1ABC PSE K\nW9XYZ DE DL/G4ABC/P G4ABC UR 599K JO31AB 73";
        int At(string word) => line.IndexOf(word, StringComparison.Ordinal) + 1;
        Check(QsoFlow.CallAt(line, At("K1ABC")) == "K1ABC" && QsoFlow.CallAt(line, At("CQ")) == "" && QsoFlow.CallAt(line, At("599K")) == ""
            && QsoFlow.CallAt(line, At("JO31AB")) == "" && QsoFlow.CallAt(line, At("73")) == "" && QsoFlow.CallAt(line, line.Length) == "" && QsoFlow.CallAt("", -1) == "", "Rufzeichen im Text");
        f.Reset("PSK31");
        Check(f.ClickText(line, line.LastIndexOf("K1ABC", StringComparison.Ordinal), Call) && Now() == "K1ABC DE W9XYZ W9XYZ W9XYZ PSE K", "Text: Anruf");
        Check(!f.ClickText(line, At("W9XYZ"), Call) && f.Partner == "K1ABC", "Text: eigenes Rufzeichen");
        const string toMe = "W9XYZ DE G4ABC G4ABC K";
        Check(f.ClickText(toMe, toMe.LastIndexOf("G4ABC", StringComparison.Ordinal) + 2, Call) && f.Step == QsoStep.Report, "Text: Antwort auf eigenen Ruf");
        foreach (var mode in new[] { "CW", "RTTY", "PSK31", "FT8", "FT4" })
        {
            f.Reset(mode);
            if (mode.StartsWith("FT", StringComparison.Ordinal)) f.Click(S("CQ K1ABC FN42") with { Mode = mode }, Call); else f.ClickText("DE K1ABC", 4, Call);
            foreach (var step in QsoFlow.StepsFor(mode)) Check(TxSignal.Create(new TxRequest(mode, f.Text(step, Call, "JO31"), 1000), Call, out _) != null, $"Meldung sendbar: {mode} {step}");
        }
    }

    /// <summary>Selbsttätiger Ablauf nach dem ersten „Senden“: drei Versuche, Rückfrage, Halt. Eigene Takte gerade, Gegenstation ungerade.</summary>
    private static void Runner()
    {
        QsoFlow f = null!;
        QsoRunner r = null!;
        long slot = 0;
        DateTimeOffset At(long n) => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000 + 15 * n);
        string Now() => f.Text(f.Step, Call, "JO31");
        void Send() { r.Sent(Now(), Now(), At(slot).AddSeconds(0.5)); f.Sent(Now(), Call, "JO31"); r.Ended(true, At(slot).AddSeconds(13)); }
        void Start(string clicked = "CQ K1ABC FN42")
        {
            f = new QsoFlow(); f.Reset("FT8"); r = new QsoRunner(f); slot = 0;
            f.Click(new FtxSpot("FT8", At(-1), -7, 0, 1500, clicked), Call);
            r.Arm(); Send();
        }
        // Takt der Gegenstation mit ihren Meldungen, zweimal ausgewertet; danach der eigene
        QsoAction Hear(params string[] messages)
        {
            foreach (var m in messages) { var s = new FtxSpot("FT8", At(slot + 1), -7, 0, 1500, m); f.Receive(s, Call); r.Heard(s, Call); }
            var action = r.SlotDecoded(At(slot + 1));
            Check(r.SlotDecoded(At(slot + 1)) == QsoAction.None, "Automatik: ein Takt zählt doppelt");
            slot += 2;
            if (action == QsoAction.Send) Send();
            return action;
        }

        // Kontakt ganz durch
        Start();
        Check(r is { Active: true, Attempts: 1, Parity: 0 }, "Automatik: beginnt nicht mit „Senden“");
        Check(r.SlotDecoded(At(0)) == QsoAction.None, "Automatik: eigener Takt zählt");
        Check(Hear("W9XYZ K1ABC -12") == QsoAction.Send && f.Step == QsoStep.RogerReport && r.Attempts == 1, "Automatik: R+Rapport");
        Check(Hear("W9XYZ K1ABC RR73") == QsoAction.Send && f.Step == QsoStep.Bye && f.Done, "Automatik: 73");
        Check(Hear() == QsoAction.Finish && !r.Active && r.Pause is null && Hear() == QsoAction.None, "Automatik: Ende nach 73");
        // Die Gegenstation hat 73 nicht gehört und wiederholt RR73: höchstens drei Mal 73, keine Rückfrage
        Start(); Hear("W9XYZ K1ABC -12"); Hear("W9XYZ K1ABC RR73");
        Check(Hear("W9XYZ K1ABC RR73") == QsoAction.Send && Hear("W9XYZ K1ABC RR73") == QsoAction.Send && Hear("W9XYZ K1ABC RR73") == QsoAction.Finish, "Automatik: 73 wiederholen");

        // Keine Antwort: dreimal, dann still bis zur Antwort des Nutzers
        Start();
        Check(Hear() == QsoAction.Send && Hear("CQ K1ABC FN42") == QsoAction.Send && r.Attempts == 3, "Automatik: drei Versuche");
        Check(Hear("CQ K1ABC FN42") == QsoAction.Ask && r is { Active: false, Pause: QsoPause.NoAnswer }, "Automatik: Rückfrage nach drei Versuchen");
        for (int i = 0; i < 10; i++) Check(Hear() == QsoAction.None && r.Tick(At(slot)) == QsoAction.None, "Automatik: sendet ohne Antwort auf die Rückfrage");
        r.Continue(At(slot));
        Check(r.Active && Hear() == QsoAction.Send && Hear() == QsoAction.Send && Hear() == QsoAction.Send && Hear() == QsoAction.Ask, "Automatik: „Weiter versuchen“ gibt drei Versuche");
        Check(Hear("W9XYZ K1ABC -12") == QsoAction.None && r.AnsweredLate, "Automatik: späte Antwort während der Rückfrage");
        r.Continue(At(slot));
        Check(Hear() == QsoAction.Send && f.Step == QsoStep.RogerReport, "Automatik: weiter mit der späten Antwort");
        r.Stop();
        Check(!r.Active && Hear("W9XYZ K1ABC -12") == QsoAction.None, "Automatik: Stopp");
        r.Continue(At(slot));
        Check(!r.Active, "Automatik: „Weiter“ ohne Rückfrage");
        // Jeder Schritt zählt für sich
        Start(); Hear(); Hear();
        Check(Hear("W9XYZ K1ABC -12") == QsoAction.Send && r.Attempts == 1 && Hear() == QsoAction.Send && Hear() == QsoAction.Send && Hear() == QsoAction.Ask, "Automatik: neue Meldung, neue Versuche");

        // Gegenstation antwortet jemand anderem
        Start();
        Check(Hear("G4ABC K1ABC -12") == QsoAction.Ask && r is { Pause: QsoPause.Busy, BusyWith: "G4ABC" }, "Automatik: Gegenstation beschäftigt");
        FreeAgain();
        Start();
        Check(Hear("G4ABC K1ABC RR73") == QsoAction.Send && Hear("K1ABC G4ABC 73") == QsoAction.Send, "Automatik: Gegenstation wird gerade frei");

        // „Warten, bis Station wieder frei ist“: still, bis sie frei ist
        void FreeAgain()
        {
            void Busy() { Start(); Hear("G4ABC K1ABC -12"); r.Continue(At(slot)); }
            r.Continue(At(slot));
            Check(r is { Waiting: true, Active: false, Pause: null } && r.WaitMinutes(At(slot)) == QsoRunner.MaxWaitMinutes, "Warten: beginnt nicht");
            Check(Hear("G4ABC K1ABC R-12") == QsoAction.None && Hear() == QsoAction.None && Hear("K1ABC G4ABC RR73") == QsoAction.None && r.Waiting, "Warten: ruft dazwischen");
            Check(Hear("G4ABC K1ABC RR73") == QsoAction.Send && r is { Active: true, Waiting: false, Attempts: 1 } && f.Step == QsoStep.Call, "Warten: ruft nach RR73 nicht");
            // Sie nimmt den Nächsten: weiter warten; insgesamt drei Anrufe, dann Rückfrage
            Check(Hear("OH8XYZ K1ABC -03") == QsoAction.Wait && r.Waiting && Hear("OH8XYZ K1ABC RRR") == QsoAction.Send && r.Attempts == 2, "Warten: nächster Kontakt der Station");
            Check(Hear("EA8XYZ K1ABC -03") == QsoAction.Wait && Hear("CQ K1ABC FN42") == QsoAction.Send && r.Attempts == 3, "Warten: ruft nach CQ nicht");
            Check(Hear("I2XYZ K1ABC -03") == QsoAction.Ask && r is { Pause: QsoPause.Busy, AsksToWait: true, Waiting: false }, "Warten: Rückfrage nach drei Anrufen");
            // Antwort nach dem Anruf: normaler Kontakt, dann wieder mit Rückfrage
            Busy(); Hear("G4ABC K1ABC 73");
            Check(Hear("W9XYZ K1ABC -12") == QsoAction.Send && f.Step == QsoStep.RogerReport && Hear("G4ABC K1ABC -12") == QsoAction.Ask, "Warten: Kontakt nach dem Anruf");
            // Sie ruft mich, während gewartet wird
            Busy();
            Check(Hear("W9XYZ K1ABC -12") == QsoAction.Send && f.Step == QsoStep.RogerReport, "Warten: Antwort an mich");
            // Mehrfachsendung: Ende und Nächster im selben Takt, in beiden Reihenfolgen
            Busy();
            Check(Hear("G4ABC K1ABC RR73", "OH8XYZ K1ABC -03") == QsoAction.None && Hear("EA8XYZ K1ABC -03", "OH8XYZ K1ABC RR73") == QsoAction.None && r.Waiting, "Warten: Mehrfachsendung gilt als frei");
            // im anderen Takt: gerufen wird danach
            Busy(); slot++;
            Check(Hear("CQ K1ABC FN42") == QsoAction.Send && r.Parity == slot % 2 && slot % 2 == 1, "Warten: Taktwechsel der Station");
            // während der Rückfrage frei geworden: gleich weiter; lange her: warten
            Start(); Hear("G4ABC K1ABC -12"); Hear("G4ABC K1ABC RR73"); r.Continue(At(slot));
            Check(r is { Active: true, Waiting: false } && Hear() == QsoAction.Send, "Warten: schon frei");
            Start(); Hear("G4ABC K1ABC -12"); Hear("G4ABC K1ABC RR73"); slot += 10; r.Continue(At(slot));
            Check(r.Waiting && Hear() == QsoAction.None, "Warten: alte Meldung gilt als frei");
            // nicht mehr zu lesen, Frist, Stopp
            Busy();
            var since = At(slot);
            Check(r.Tick(since.AddSeconds(179)) == QsoAction.None && r.Tick(since.AddSeconds(181)) == QsoAction.Ask && r is { Pause: QsoPause.Lost, AsksToWait: true }, "Warten: Station nicht mehr zu lesen");
            Check(Hear("CQ K1ABC FN42") == QsoAction.None && !r.Active, "Warten: sendet während der Rückfrage");
            Busy(); since = At(slot);
            var asked = QsoAction.None;
            while (asked == QsoAction.None && slot < 100) { Hear("G4ABC K1ABC -12"); asked = r.Tick(At(slot)); }
            Check(asked == QsoAction.Ask && r.Pause == QsoPause.NotFree && (At(slot) - since).TotalMinutes is >= 10 and < 11, "Warten: Frist");
            Busy(); r.Stop();
            Check(!r.Waiting && Hear("CQ K1ABC FN42") == QsoAction.None, "Warten: Stopp");
            Busy(); r.Arm();
            Check(!r.Waiting, "Warten: „Senden“ beendet das Warten");
            // Sonderrufzeichen, auch mit unbekanntem Kurzcode des anderen
            foreach (string end in new[] { "<YO3AF> EG26XMAS RR73", "<...> EG26XMAS 73", "CQ EG26XMAS" })
            {
                Start("CQ EG26XMAS");
                Check(Hear("YO3AF <EG26XMAS> -05") == QsoAction.Ask && r.BusyWith == "YO3AF", "Warten: Sonderrufzeichen beschäftigt");
                r.Continue(At(slot));
                Check(Hear("<...> G4ABC RR73") == QsoAction.None && Hear(end) == QsoAction.Send, "Warten: Sonderrufzeichen frei nach " + end);
            }
        }

        // Die Gegenstation hat ihren Takt gewechselt und antwortet erst während der Rückfrage: Gesendet wird in dem Takt, in dem sie zuhört
        Start(); Hear(); Hear(); Hear();
        Check(r.Pause == QsoPause.NoAnswer && r.Parity == 0, "Taktwechsel: Rückfrage");
        slot++; Hear("W9XYZ K1ABC -12"); r.Continue(At(slot));
        Check(r.AnsweredLate && r.Parity == 1 && Hear() == QsoAction.Send && slot % 2 == 1 && f.Step == QsoStep.RogerReport, "Taktwechsel: sendet auf der Gegenstation");

        // Vorab-Auswertung: Eine weitere Sendung wird gleich entschieden, Rückfrage und Ende erst am Taktende
        QsoAction Early(params string[] messages)
        {
            foreach (var m in messages) { var s = new FtxSpot("FT8", At(slot + 1), -7, 0, 1500, m); f.Receive(s, Call); r.Heard(s, Call); }
            return r.SlotDecoded(At(slot + 1), false);
        }
        Start();
        Check(Early() == QsoAction.Send, "Vorab: Wiederholung wartet");
        Start(); Hear(); Hear();
        Check(Early() == QsoAction.None && r.Active && Hear("W9XYZ K1ABC -12") == QsoAction.Send, "Vorab: fragt, bevor der Takt zu Ende ist");
        Start("W9XYZ G4ABC IO91"); Hear("W9XYZ G4ABC R-05");
        Check(Early() == QsoAction.None && Hear("W9XYZ G4ABC R-05") == QsoAction.Send && r.Attempts == 2, "Vorab: beendet, bevor der Takt zu Ende ist");
        Check(Early("W9XYZ G4ABC 73") == QsoAction.Finish, "Vorab: Ende mit 73");

        // Zu spät ausgewertet: gleiche Meldung im nächsten Takt, keine Rückfrage „kein Empfang“
        Start("W9XYZ G4ABC IO91"); Hear("W9XYZ G4ABC R-05");
        Early("W9XYZ G4ABC R-05"); r.TooLate(At(slot + 2)); slot += 2;
        Check(r.Tick(At(slot + 3)) == QsoAction.None && r.Active && Hear() == QsoAction.Send && r.Attempts == 2, "Zu spät: Wiederholung bleibt ohne Antwort");

        // Ruf an mich: Rapport, RR73, danach ist Stille das Ende
        Start("W9XYZ G4ABC IO91");
        Check(f.Step == QsoStep.Report && Hear("W9XYZ G4ABC R-05") == QsoAction.Send && f.Step == QsoStep.Rr73, "Automatik: RR73");
        Check(Hear("W9XYZ G4ABC R-05") == QsoAction.Send && r.Attempts == 2, "Automatik: RR73 wiederholen");
        Check(Hear() == QsoAction.Finish, "Automatik: Ende nach RR73");
        f.Finish();
        Check(f is { Done: true, Partner: "G4ABC" }, "Automatik: Kontakt beendet");
        Start("W9XYZ G4ABC IO91"); Hear("W9XYZ G4ABC R-05");
        Check(Hear("W9XYZ G4ABC 73") == QsoAction.Finish, "Automatik: Ende mit 73 der Gegenstation");

        // Kein Empfang, fehlerhafte Sendung, Notbremse
        Start();
        Check(r.Tick(At(3)) == QsoAction.None && r.Tick(At(6)) == QsoAction.Ask && r.Pause == QsoPause.NoReception, "Automatik: ohne Empfang anhalten");
        Start(); r.Ended(false, At(1));
        Check(!r.Active && Hear() == QsoAction.None, "Automatik: nach einem Fehler nicht weitersenden");
        Start();
        int sent = 1;
        while (sent < 50 && Hear(sent % 2 == 0 ? "W9XYZ K1ABC -12" : "W9XYZ K1ABC FN42") == QsoAction.Send) sent++;
        Check(sent == QsoRunner.MaxTotal && r.Pause is not null, $"Automatik: Notbremse nach {sent} Sendungen");

        // Gerät antwortet nicht rechtzeitig: nichts gesendet, zählt nicht als Versuch, weiter im nächsten Takt. Nach drei Ausfällen in Folge Schluss
        void Miss() => r.Missed(Now(), Now(), At(slot).AddSeconds(0.5), At(slot).AddSeconds(2));
        Start(); r.SlotDecoded(At(1)); slot = 2; Miss();
        Check(r is { Active: true, Attempts: 1 } && Hear("W9XYZ K1ABC -12") == QsoAction.Send && f.Step == QsoStep.RogerReport && r.Attempts == 1, "Automatik: steht nach einem Aussetzer");
        slot += 2; Miss(); Miss();
        Check(r.Active, "Automatik: nach zwei Ausfällen beendet");
        Miss();
        Check(!r.Active && Hear() == QsoAction.None, "Automatik: nach drei Ausfällen nicht beendet");
        // schon die erste Meldung nach „Senden“ fällt aus
        f = new QsoFlow(); f.Reset("FT8"); r = new QsoRunner(f); slot = 0;
        f.Click(new FtxSpot("FT8", At(-1), -7, 0, 1500, "CQ K1ABC FN42"), Call);
        Miss();
        Check(!r.Active, "Automatik: beginnt nach einem Ausfall ohne „Senden“");
        r.Arm(); Miss();
        Check(r is { Active: true, Attempts: 0, Parity: 0 } && Hear() == QsoAction.Send && r.Attempts == 1, "Automatik: erste Meldung nach einem Ausfall nicht nachgeholt");

        // Rapport vor dem Senden: folgt der letzten Messung, was hinausgeht gilt (Gerätetest DG1MLK 2026-12-30: Sendefeld R+04, Kontakt R+01)
        Start();
        FtxSpot Report(int snr) => new("FT8", At(1), snr, 0, 1500, "W9XYZ K1ABC -20");
        Check(f.Receive(Report(4), Call) && Now() == "K1ABC W9XYZ R+04" && f.Receive(Report(1), Call) && Now() == "K1ABC W9XYZ R+01" && !f.Receive(Report(1), Call), "Rapport: Sendetext wird nicht erneuert");
        Check(!f.AdoptReport("K1ABC W9XYZ RR73", Call) && f.AdoptReport("K1ABC W9XYZ R+04", Call) && Now() == "K1ABC W9XYZ R+04", "Rapport: vorgemerkter Wert nicht übernommen");
        f.Sent(Now(), Call, "JO31");
        Check(!f.Receive(Report(-9), Call) && Now() == "K1ABC W9XYZ R+04" && !f.AdoptReport("K1ABC W9XYZ R-09", Call), "Rapport: nach dem Senden geändert");

        // CQ und eigener Text gehen genau einmal hinaus; ohne „Senden“ beginnt nichts
        foreach (string own in new[] { "CQ W9XYZ JO31", "TNX BOB 73" })
        {
            f = new QsoFlow(); f.Reset("FT8"); r = new QsoRunner(f); slot = 0;
            if (own[0] != 'C') f.Click(new FtxSpot("FT8", At(-1), -7, 0, 1500, "CQ K1ABC FN42"), Call);
            r.Arm();
            r.Sent(own, Now(), At(0));
            Check(!r.Active && Hear() == QsoAction.None, "Automatik: wiederholt „" + own + "“");
        }
        f.Click(new FtxSpot("FT8", At(-1), -7, 0, 1500, "CQ K1ABC FN42"), Call);
        r.Sent(Now(), Now(), At(0));
        Check(!r.Active, "Automatik: beginnt ohne „Senden“");
    }

    /// <summary>Der Reiter mit simuliertem Gerät im echten FT4-Takt: „Senden“, Antwort, nächste Meldung geht von selbst hinaus, Stopp.</summary>
    private static void Follow()
    {
        using var ui = new UiContext();
        var sim = new SimulatedRadio { SimVfo = true, SimMode = 'C', SimFrequencyHz = 14080000 };
        var line = new MuteTransport(sim);
        var live = new LiveController(() => line, _ => { }, RigProfiles.Ft991a);
        var rig = new RigControl(() => live);
        using var form = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(1200, 600), ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(-5000, 0) };
        bool Pump(Func<bool> done, int ms)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { System.Windows.Forms.Application.DoEvents(); if (done()) return true; }
            return false;
        }
        int Keyed() => sim.WrittenCommands.FindAll(c => c == "TX1;").Count;
        try
        {
            var page = new DigitalPage(rig) { Automatic = false, Visible = true, Dock = System.Windows.Forms.DockStyle.None, Size = new System.Drawing.Size(1200, 760) }; // feste Größe: Auf einem kleinen Bildschirm bliebe sonst nur Platz für eine Kachel
            form.Controls.Add(page);
            form.Show();
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            live.Start();
            Check(Pump(() => rig.LastStatus is { Valid: true, FrequencyHz: 14080000 }, 10000), "Automatik im Reiter: keine Gerätedaten");
            page.TestSelect("FT4");
            var bar = page.TransmitBar;
            bar.OpenSink = _ => new QuietSink();
            // Gegenstation im gerade laufenden Takt
            const double period = 7.5;
            DateTimeOffset SlotStart(long n) => DateTimeOffset.UnixEpoch.AddSeconds(n * period);
            long theirs = TxSignal.SlotIndex(TimeSync.UtcNow, period);
            page.TestClick(new FtxSpot("FT4", SlotStart(theirs), -7, 0, 1200, "CQ K1ABC FN42"));
            string call = bar.Prepared.Text;
            Check(!page.Runner.Active && Keyed() == 0, "Automatik im Reiter: Klick allein sendet");
            bar.TestSend(new AudioOutputDevice(0, "Test"));
            Check(Pump(() => page.Runner.Attempts == 1 && !bar.Active, 20000) && page.Runner.Active && Keyed() == 1, "Automatik im Reiter: erste Meldung, " + bar.StatusText);
            // Antwort kurz vor dem Ende des nächsten Takts der Gegenstation
            Check(Pump(() => page.Contact.LastPower.Length > 0, 2000), "Automatik im Reiter: Leistung der Sendung fehlt");
            theirs = TxSignal.SlotIndex(TimeSync.UtcNow, period) + 1;
            Check(Math.Abs(theirs % 2) != page.Runner.Parity, "Automatik im Reiter: Takt");
            Pump(() => TimeSync.UtcNow > SlotStart(theirs).AddSeconds(6), 20000);
            page.TestReceive(new FtxSpot("FT4", SlotStart(theirs), -9, 0, 1200, "W9XYZ K1ABC -12"));
            Check(bar.Prepared.Text == "K1ABC W9XYZ R-09" && call.StartsWith("K1ABC W9XYZ", StringComparison.Ordinal), "Automatik im Reiter: nächste Meldung");
            page.TestSlot(SlotStart(theirs));
            Check(Pump(() => Keyed() == 2 && !bar.Active, 6000) && page.Runner is { Active: true, Attempts: 1 }, "Automatik im Reiter: zweite Meldung geht nicht von selbst hinaus, " + bar.StatusText);
            Check(bar.SendButton is { Stops: true, Enabled: true }, "Automatik im Reiter: zwischen den Sendungen kein „Stopp“");
            // „Active“ endet einen Moment vor der Meldung in der Statuszeile (anderer Thread), deshalb auf die Meldung selbst warten.
            // Aussetzer der Verbindung genau vor der nächsten Sendung: nichts gesendet, im nächsten Takt geht es weiter
            theirs += 2;
            Pump(() => TimeSync.UtcNow > SlotStart(theirs).AddSeconds(6), 20000);
            page.TestReceive(new FtxSpot("FT4", SlotStart(theirs), -3, 0, 1200, "W9XYZ K1ABC -12"));
            line.Mute = true;
            page.TestSlot(SlotStart(theirs));
            Check(bar.Active && Pump(() => !bar.Active && bar.StatusText == DigitalTransmitPanel.MissedText, 8000) && Keyed() == 2 && page.Runner is { Active: true, Attempts: 1 }, "Automatik im Reiter: Aussetzer beendet den Kontakt, " + bar.StatusText);
            line.Mute = false;
            theirs += 2;
            Pump(() => TimeSync.UtcNow > SlotStart(theirs).AddSeconds(6), 20000);
            page.TestSlot(SlotStart(theirs));
            Check(Pump(() => Keyed() == 3 && !bar.Active && page.Runner.Attempts == 2, 6000) && page.Runner.Active, "Automatik im Reiter: nach dem Aussetzer geht es nicht weiter, " + bar.StatusText);
            // Sie arbeitet mit jemand anderem: warten, dann im anderen Takt und auf ihrer neuen Frequenz von selbst anrufen
            page.TestReceive(new FtxSpot("FT4", SlotStart(theirs + 2), -7, 0, 1200, "G4ABC K1ABC -12"));
            page.TestSlot(SlotStart(theirs + 2));
            Check(page.Runner.Pause == QsoPause.Busy && !bar.SendButton.Stops && page.Contact.ResumeText == L.T("Warten, bis Station wieder frei ist"), "Warten im Reiter: keine Rückfrage");
            page.Contact.TestAnswer(true);
            Check(page.Runner.Waiting && bar.SendButton is { Stops: true, Enabled: true } && bar.StatusText.Contains("K1ABC", StringComparison.Ordinal), "Warten im Reiter: beginnt nicht, " + bar.StatusText);
            theirs += 3;
            Pump(() => TimeSync.UtcNow > SlotStart(theirs).AddSeconds(6), 25000);
            Check(!bar.Active && Keyed() == 3, "Warten im Reiter: sendet, bevor die Station frei ist");
            page.TestReceive(new FtxSpot("FT4", SlotStart(theirs), -7, 0, 1300, "G4ABC K1ABC RR73"));
            page.TestSlot(SlotStart(theirs));
            Check(bar.Prepared.Tone == 1300 && Pump(() => Keyed() == 4 && !bar.Active, 6000) && page.Runner is { Active: true, Attempts: 1 } && page.Runner.Parity == (theirs + 1) % 2, "Warten im Reiter: ruft nicht an, " + bar.StatusText);
            page.TestReceive(new FtxSpot("FT4", SlotStart(theirs + 2), -7, 0, 1300, "OH8XYZ K1ABC -12"));
            page.TestSlot(SlotStart(theirs + 2));
            Check(page.Runner.Waiting && !bar.Active, "Warten im Reiter: nächster Kontakt der Station");
            theirs++;
            Check(page.StopTransmission() && !bar.SendButton.Stops && !page.Runner.Waiting && !page.Runner.Active && !page.StopTransmission(), "Automatik im Reiter: Stopp zwischen den Sendungen");
            page.TestSlot(SlotStart(theirs + 2));
            Check(!Pump(() => bar.Active, 300) && Keyed() == 4, "Automatik im Reiter: sendet nach Stopp");

            // Doppelklick auf eine Kachel ruft an; nicht bei gewechselter Station, nicht nach einer Warnung
            page.SetFtxView(FtxView.Tiles);
            foreach (var cq in new[] { "CQ OH8XYZ KP34", "CQ G4ABC IO91" }) page.TestReceive(new FtxSpot("FT4", TimeSync.UtcNow, -5, 0, 1500, cq));
            var tiles = page.Tiles;
            int Place(string who) => Enumerable.Range(0, 40).First(i => tiles.Shown(i)?.Call == who);
            string language = L.Code;
            L.Set("de");
            Check(tiles.TestTip(Place("OH8XYZ"), true) == "Finnland" && tiles.TestTip(Place("G4ABC"), true) == "England" && tiles.TestTip(Place("G4ABC"), false).StartsWith("Doppelklick", StringComparison.Ordinal), "Kachel: Land zur Flagge");
            L.Set("en");
            Check(tiles.TestTip(Place("OH8XYZ"), true) == "Finland", "Kachel: Land in der eingestellten Sprache");
            L.Set(language);
            tiles.TestClick(Place("OH8XYZ"), true);
            Check(!bar.Active, "Kachel: Doppelklick ohne ersten Klick sendet");
            tiles.TestClick(Place("OH8XYZ"), false);
            Check(!bar.Active && bar.Prepared.Text.StartsWith("OH8XYZ W9XYZ", StringComparison.Ordinal), "Kachel: einfacher Klick bereitet nur vor");
            tiles.TestClick(Place("G4ABC"), true);
            Check(!bar.Active, "Kachel: Station zwischen den Klicks gewechselt");
            tiles.TestClick(Place("OH8XYZ"), false);
            bar.TestType("TNX BOB 73");
            tiles.TestClick(Place("OH8XYZ"), true);
            Check(!bar.Active, "Kachel: Doppelklick sendet einen anderen Text");
            page.WorkedBefore = (who, _) => new Logbook.QsoRecord { Call = who, Start = DateTime.UtcNow, Mode = "FT4" };
            tiles.TestClick(Place("OH8XYZ"), false);
            tiles.TestClick(Place("OH8XYZ"), true);
            Check(!bar.Active && bar.StatusText.Contains("OH8XYZ", StringComparison.Ordinal), "Kachel: Doppelklick trotz Warnung, " + bar.StatusText);
            page.WorkedBefore = (_, _) => null;
            tiles.TestClick(Place("OH8XYZ"), false);
            tiles.TestClick(Place("OH8XYZ"), true);
            Check(bar.Active && page.StopTransmission(), "Kachel: Doppelklick sendet nicht, " + bar.StatusText);
            Pump(() => !bar.Active, 5000);
        }
        finally
        {
            live.Stop();
            form.Close();
        }
    }

    /// <summary>Verbindung, deren Antworten sich abschalten lassen.</summary>
    internal sealed class MuteTransport(ICatTransport inner) : ICatTransport
    {
        public volatile bool Mute;
        public bool IsSimulation => inner.IsSimulation;
        public void Send(string command) => inner.Send(command);
        public void DiscardInput() => inner.DiscardInput();
        public string? ReadAnswer(int timeoutMs) { var a = inner.ReadAnswer(timeoutMs); return Mute ? null : a; }
        public void Dispose() => inner.Dispose();
    }

    /// <summary>Tonausgabe ohne Ton, kurz statt der ganzen Meldung.</summary>
    private sealed class QuietSink : ITxAudioSink
    {
        public int SampleRate => 48000;
        public double LatencySeconds => 0;
        public void Play(TxStream audio, CancellationToken cancel) => cancel.WaitHandle.WaitOne(400);
        public void Dispose() { }
    }

    /// <summary>Klick im Reiter: Sendetext, Ton und Gegentakt, Weiterschalten, eigener Text bleibt, Aufteilung. Es wird nie gesendet.</summary>
    private static void Clicks()
    {
        using var page = new DigitalPage(new RigControl(() => null)) { Dock = System.Windows.Forms.DockStyle.None, Width = 1420, Height = 700, Visible = true };
        page.ApplyTheme();
        page.PerformLayout();
        Check(page.Results.Panel2Collapsed, "Automatik: volle Breite");
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Contact);
        Check(!page.Results.Panel2Collapsed && page.Results.Panel1.Width > 550 && page.Results.Panel2.Width > 700, "Aufteilung links/rechts");
        var bar = page.TransmitBar;
        var even = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var cq = new FtxSpot("FT8", even, -7, 0, 2100, "CQ K1ABC FN42");
        page.TestReceive(cq);
        Check(bar.Prepared.Text == "", "Empfang allein bereitet nichts vor");
        page.TestClick(cq);
        Check(bar.Prepared is { Tone: 2100, Slot: 2 } p && p.Text.StartsWith("K1ABC W9XYZ", StringComparison.Ordinal), "Klick auf CQ");
        page.TestReceive(new FtxSpot("FT8", even.AddSeconds(30), -10, 0, 2100, "W9XYZ K1ABC -12"));
        Check(bar.Prepared.Text == "K1ABC W9XYZ R-10", "nächster Schritt steht bereit");
        bar.TestType("TNX BOB 73");
        page.TestReceive(new FtxSpot("FT8", even.AddSeconds(60), -10, 0, 2100, "W9XYZ K1ABC RR73"));
        Check(bar.Prepared.Text == "TNX BOB 73", "selbst Geschriebenes bleibt");
        page.TestClick(cq with { Message = "CQ EG26XMAS" });
        Check(bar.Prepared.Text.StartsWith("<EG26XMAS> W9XYZ", StringComparison.Ordinal), "Klick auf Sonderrufzeichen");
        page.TestReceive(new FtxSpot("FT8", even.AddSeconds(90), -8, 0, 2100, "W9XYZ <EG26XMAS> -03"));
        Check(bar.Prepared.Text == "<EG26XMAS> W9XYZ R-08", "Sonderrufzeichen: R-Rapport");
        page.TestReceive(new FtxSpot("FT8", even.AddSeconds(120), -8, 0, 2100, "<W9XYZ> EG26XMAS RR73"));
        Check(bar.Prepared.Text == "EG26XMAS <W9XYZ> 73", "Sonderrufzeichen: 73");
        page.TestClick(new FtxSpot("FT8", even.AddSeconds(15), 2, 0, 900, "W9XYZ G4ABC IO91"));
        Check(bar.Prepared is ("G4ABC W9XYZ +02", 2100, 1), "Klick auf Ruf an mich: eigene Sendefrequenz bleibt");
        page.TestClick(cq with { Mode = "FT4" });
        Check(bar.Prepared.Text == "G4ABC W9XYZ +02", "Meldung einer anderen Betriebsart");
        Views(page);
        CqFilter(page);
        page.TestSelect("WSPR");
        Check(page.Results.Panel2Collapsed, "WSPR: volle Breite");
        WideView(page);
        Frames(page);
        SavedLook();
    }

    /// <summary>Drehen am Abstimmknopf: Rufer der alten Frequenz verschwinden, nach einem Bandwechsel auch die vorbereitete Antwort; keine Leerzeilen im Text.</summary>
    private static void Retune()
    {
        var rig = new RigControl(() => null);
        using var page = new DigitalPage(rig) { Automatic = false, Dock = System.Windows.Forms.DockStyle.None, Width = 1420, Height = 700, Visible = true };
        void Tune(long hz) => rig.OnStatus(new RadioStatus { Valid = true, FrequencyHz = hz, Mode = 'C', State = '0' });
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Tiles);
        var bar = page.TransmitBar;
        var cq = new FtxSpot("FT8", TimeSync.UtcNow.AddSeconds(-15), -7, 0, 2100, "CQ K1ABC FN42");
        Tune(14074000);
        page.TestReceive(cq);
        page.TestClick(cq);
        Tune(14074010);
        Check(page.Tiles.Callers.Count == 1, "Abstimmen: Kacheln verschwinden schon bei 10 Hz");
        Tune(14090000);
        Check(page.Tiles.Callers.Count == 0 && bar.Prepared.Text.StartsWith("K1ABC W9XYZ", StringComparison.Ordinal), "Abstimmen: andere Frequenz im Band");
        Tune(7074000);
        Check(bar.Prepared.Text == "" && page.Flow.Partner == "", "Abstimmen: vorbereitete Antwort bleibt nach dem Bandwechsel: " + bar.Prepared.Text);
        page.TestClick(cq);
        Check(bar.Prepared.Text == "", "Abstimmen: alte Meldung von einem anderen Band lässt sich beantworten");
        page.TestClick(cq with { Time = TimeSync.UtcNow.AddSeconds(1) });
        Check(bar.Prepared.Text.StartsWith("K1ABC W9XYZ", StringComparison.Ordinal), "Abstimmen: neue Meldung lässt sich nicht beantworten");

        page.TestSelect("CW");
        page.TestDecoder();
        page.TestText("DE K1ABC");
        for (int i = 1; i <= 20; i++) Tune(7030000 + 10 * i);
        Check(page.ReceivedText == "DE K1ABC" + Environment.NewLine, "Abstimmen: Leerzeilen im Text");
    }

    /// <summary>Rückfrage und Wartezustand: passen in jede Breite; was das Warten beendet. Es wird nie gesendet.</summary>
    private static void Waits()
    {
        var rig = new RigControl(() => null);
        using var page = new DigitalPage(rig) { Dock = System.Windows.Forms.DockStyle.None, Width = 1420, Height = 800, Visible = true };
        page.ApplyTheme();
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Contact);
        void Status(long hz, char mode) => rig.OnStatus(new RadioStatus { Valid = true, FrequencyHz = hz, Mode = mode });
        Status(14074000, 'C');
        var bar = page.TransmitBar;
        void Ask()
        {
            var t0 = DateTimeOffset.FromUnixTimeSeconds(TimeSync.UtcNow.ToUnixTimeSeconds() / 15 * 15);
            page.TestClick(new FtxSpot("FT8", t0.AddSeconds(15), -7, 0, 1240, "CQ EG26XMAS")); // neuer als der Bandwechsel dazwischen
            page.Runner.Arm();
            page.TestSent(bar.Prepared.Text);
            // Takt der Station ist der andere als der eben gesendete
            var theirs = t0.AddSeconds(TxSignal.SlotIndex(t0, 15) % 2 == page.Runner.Parity ? 15 : 30);
            page.TestReceive(new FtxSpot("FT8", theirs, -7, 0, 1240, "YO3AF <EG26XMAS> -12"));
            page.TestSlot(theirs);
            Check(page.Runner.Pause == QsoPause.Busy && page.Contact.Question == L.F("{0} arbeitet gerade mit {1}. Danach wieder anrufen?", "EG26XMAS", "YO3AF"), "Warten: Rückfrage im Reiter, " + page.Contact.Question);
        }
        void Wait() { Ask(); page.Contact.TestAnswer(true); Check(page.Runner.Waiting && page.Contact.Question.Contains("EG26XMAS", StringComparison.Ordinal), "Warten: Anzeige"); page.TestTick(); Check(page.Runner.Waiting, "Warten: endet von selbst"); }
        foreach (int width in new[] { 1420, 1514, 1000, 880 })
        {
            page.Width = width;
            page.PerformLayout();
            Ask();
            Check(page.Contact.QuestionFits, $"Rückfrage bei Breite {width} nicht ganz zu sehen");
            page.Contact.TestAnswer(true);
            Check(page.Contact.QuestionFits, $"Wartezustand bei Breite {width} nicht ganz zu sehen");
        }
        page.Contact.TestAnswer(false);
        Check(!page.Runner.Waiting && page.Contact.Question == "", "Warten: Abbrechen");
        Wait(); Check(page.StopTransmission() && !page.Runner.Waiting, "Warten: Esc");
        Wait(); Status(14074000, 'C'); Check(page.Runner.Waiting, "Warten: gleicher Status beendet");
        Status(7074000, 'C'); Check(!page.Runner.Waiting, "Warten: Frequenzwechsel");
        Wait(); Status(7074000, '2'); Check(!page.Runner.Waiting, "Warten: Betriebsart am Gerät gewechselt");
        Wait(); page.TestClick(new FtxSpot("FT8", TimeSync.UtcNow, -7, 0, 900, "CQ K1ABC FN42")); Check(!page.Runner.Waiting, "Warten: anderer Kontakt");
        Wait(); page.TestSelect("FT4"); Check(!page.Runner.Waiting && !bar.Active, "Warten: andere Betriebsart gewählt");
    }

    /// <summary>FT8/FT4 im großen Fenster: Meldungen rechts über die ganze Höhe, Spektrum und Funkverkehr in der Mitte; hin und zurück.</summary>
    private static void WideView(DigitalPage page)
    {
        page.Table.Mode = "FT8";
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Contact);
        (page.Width, page.Height) = (1514 + 2 * DigitalPage.Side, 440);
        page.PerformLayout();
        Check(!page.FtxWide, "niedriges Fenster: Meldungen bleiben unten");
        System.Drawing.Rectangle At(System.Windows.Forms.Control c)
        {
            var r = c.Bounds;
            for (var p = c.Parent; p is not null && p != page; p = p.Parent) r.Offset(p.Location);
            return r;
        }
        foreach (var (width, height) in new[] { (1514, 760), (1900, 900), (1340, 760) })
        {
            (page.Width, page.Height) = (width + 2 * DigitalPage.Side, height);
            page.PerformLayout();
            foreach (var view in new[] { FtxView.Contact, FtxView.Tiles, FtxView.Contact })
            {
                page.SetFtxView(view);
                page.PerformLayout();
                var qso = page.Contact;
                var (list, own, table, spectrum, bar, card) = (At(page.Messages), At(qso), At(page.Table), At(page.Spectrum), At(page.TransmitBar), At(qso.Card));
                string where = $"FT8 groß {width}×{height}, {view}: Liste {list}, Funkverkehr {own}, Spektrum {spectrum}, Tabelle {table}, Karte {card}";
                Check(page.FtxWide && qso.BubblesShown == (view == FtxView.Contact) && page.Tiles.Visible == (view == FtxView.Tiles), where);
                Check(bar.Bottom <= table.Top && table.Right <= spectrum.Left && spectrum.Right <= list.Left && spectrum.Bottom <= own.Top && Math.Abs(own.X - spectrum.X) <= 3, where + ", Anordnung");
                Check(bar.Left == 0 && bar.Right == page.Width && At(page.TopRow) is { Left: 0 } first && first.Right == page.Width && table.Left == DigitalPage.Side, where + $", Bedienzeile {bar} nicht bis zum Fensterrand");
                // ganze Spalte, nicht nur die Liste: über ihr kann die Uhrzeitwarnung stehen
                var column = At(page.Results);
                Check(column.Top <= spectrum.Top && column.Bottom >= own.Bottom && list.Bottom == column.Bottom - Areas.Edge && list.Top < own.Top && list.Width >= 460 && list.Right <= page.Width && list.Bottom <= page.Height, where + ", Liste");
                var under = view == FtxView.Tiles ? At(page.Tiles) : card;
                Check(under.Top >= table.Bottom && under.Right <= spectrum.Left && under.Width > 400 && under.Height >= QsoCard.LadderMinHeight, where + $", links unten {under}");
            }
        }
        // FT4 sieht genauso aus wie FT8
        foreach (var (width, height) in new[] { (1514, 760), (1300, 760), (1000, 620) })
        {
            (page.Width, page.Height) = (width + 2 * DigitalPage.Side, height);
            foreach (var view in new[] { FtxView.Contact, FtxView.Tiles })
            {
                string Layout(string mode)
                {
                    page.Table.Mode = mode;
                    page.TestSelect(mode);
                    page.SetFtxView(view);
                    page.PerformLayout();
                    return $"{page.FtxWide} {page.Tiles.Visible} {page.Contact.BubblesShown} " + string.Join(" ", new System.Windows.Forms.Control[] { page.TransmitBar, page.Table, page.Spectrum, page.Messages, page.Contact, page.Contact.Card }.Select(c => At(c)));
                }
                string ft8 = Layout("FT8"), ft4 = Layout("FT4");
                Check(ft8 == ft4, $"FT4 anders angeordnet als FT8, {width}×{height}, {view}: {ft4} statt {ft8}");
            }
        }
        (page.Width, page.Height) = (1514 + 2 * DigitalPage.Side, 760);
        page.Table.Mode = "FT8";
        // andere Betriebsarten und das kleine Fenster bekommen ihre Anordnung zurück
        page.TestSelect("PSK31");
        page.PerformLayout();
        Check(!page.FtxWide && !page.Results.Panel2Collapsed && page.Contact.Parent == page.Results.Panel2 && page.Contact.Card.Parent == page.Contact && At(page.TransmitBar).Top >= At(page.Table).Bottom, "PSK31 nach FT8: Anordnung wie bisher");
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Tiles);
        Check(page.FtxWide && page.Tiles.Visible, "zurück in FT8: großes Fenster");
        page.Width = 1000 + 2 * DigitalPage.Side;
        page.PerformLayout();
        Check(!page.FtxWide && page.Tiles.Parent == page.Messages.Parent && page.Contact.Parent == page.Results.Panel2 && !page.Results.Panel2Collapsed, "schmaler gezogen: Anordnung wie bisher");
    }

    /// <summary>Runde Flächen: Keine überdeckt eine andere oder reicht aus dem Fenster, und es ist Platz für so viele Kacheln und Zeilen wie in 0.19.</summary>
    private static void Frames(DigitalPage page)
    {
        (page.Width, page.Height) = (1514 + 2 * DigitalPage.Side, 660);
        page.Table.Mode = "FT8";
        page.TestSelect("FT8");
        page.SetFtxView(FtxView.Tiles);
        page.PerformLayout();
        System.Drawing.Rectangle At(System.Windows.Forms.Control c) => page.RectangleToClient(c.Parent!.RectangleToScreen(c.Bounds));
        var tiles = At(page.Tiles);
        var card = At(page.Contact.Card);
        var spectrum = At(page.Spectrum);
        var list = At(page.Messages);
        var bar = At(page.TransmitBar);
        int gap = 2 * Areas.Edge, rows = list.Height / page.Messages.ItemHeight, shown = page.Tiles.Places;
        string where = $"Flächen: Kacheln {tiles}, Karte {card}, Spektrum {spectrum}, Liste {list}, Bedienfläche bis {bar.Top + page.TransmitBar.AreaBottom}, {rows} Zeilen, {shown} Kacheln";
        Check(card.Top - spectrum.Bottom > gap && card.Left - tiles.Right > gap && list.Left - card.Right > gap && tiles.Bottom + Areas.Edge <= page.Height, where);
        Check(spectrum.Top - Areas.Edge > bar.Top + page.TransmitBar.AreaBottom && bar.Top == At(page.TopRow).Bottom, where + ", Bedienfläche");
        Check(rows >= 19 && shown >= 8, where);
    }

    /// <summary>
    /// Start mit einer Darstellung, die 0.19 oder 0.19.1 gespeichert hat: Die Auswahl gibt es nicht mehr, die Datei darf nichts stören. 0.19 stürzte
    /// ihretwegen beim ersten Zugriff ab, deshalb jedes Mal eine frisch geladene Kopie des Programms, die den Reiter Digital wirklich aufbaut.
    /// </summary>
    private static void SavedLook()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "trx-darstellung-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            foreach (var content in new[] { null, "kopfzeilen", "erhaben", "versenkt", "flach", "unbekannt", "" })
            {
                if (content is not null) System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "digital-darstellung.txt"), content);
                string problem = "";
                try { Restart(folder); }
                catch (System.Reflection.TargetInvocationException ex) { problem = ex.GetBaseException().Message; }
                Check(problem.Length == 0, $"Start mit gespeicherter Darstellung „{content}“: {problem}");
            }
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    /// <summary>Reiter Digital in einer frisch geladenen Kopie des Programms aufbauen, deren Datenordner folder ist.</summary>
    private static void Restart(string folder)
    {
        var copy = new System.Runtime.Loader.AssemblyLoadContext("Neustart").LoadFromAssemblyPath(typeof(DigitalPage).Assembly.Location);
        Type Of(Type known) => copy.GetType(known.FullName!)!;
        Of(typeof(AppPaths)).GetField("data", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, folder);
        // new DigitalPage(new RigControl(() => null))
        var none = System.Linq.Expressions.Expression.Lambda(System.Linq.Expressions.Expression.Constant(null, Of(typeof(LiveController)))).Compile();
        var rig = Activator.CreateInstance(Of(typeof(RigControl)), none);
        using var page = (System.Windows.Forms.Control)Activator.CreateInstance(Of(typeof(DigitalPage)), rig)!;
        page.Size = new System.Drawing.Size(1200, 700);
        Of(typeof(DigitalPage)).GetMethod("ApplyTheme")!.Invoke(page, null);
        page.PerformLayout();
    }

    /// <summary>Filter „CQ only“: zeigt CQ-Rufe und Meldungen an mich, verliert nichts und gilt nur bei FT8/FT4.</summary>
    private static void CqFilter(DigitalPage page)
    {
        var list = page.Messages;
        string[] Shown() => [.. list.Items.OfType<FtxSpot>().Select(s => s.Message)];
        void Hear(string message) => page.TestReceive(new FtxSpot("FT8", TimeSync.UtcNow, -5, 0, 1000, message));
        page.TestSelect("FT8");
        page.CqOnly.Checked = false;
        var before = Shown();
        page.CqOnly.Checked = true;
        Check(Shown().All(m => m.StartsWith("CQ ", StringComparison.Ordinal) || QsoFlow.IsFor(m, TxGuard.Callsign)), "CQ only: vorhandene Meldungen gefiltert");
        int kept = list.Items.Count;
        string[] heard = ["CQ OH8XYZ KP34", "CQ POTA K1ABC FN42", "CQ DX SP2WMU JO92", "VK2XYZ F5ABC RR73", TxGuard.Callsign + " I2XYZ -12", "CQF5A DL1XYZ JO31", QsoPanel.SentMark + "I2XYZ " + TxGuard.Callsign + " R-05"];
        foreach (var m in heard) Hear(m);
        Check(Shown()[..^kept].SequenceEqual([heard[4], heard[2], heard[1], heard[0]]), "CQ only: " + string.Join(" | ", Shown()[..^kept]));
        Check(page.MessagesTitle == L.F("Meldungen ({0} von {1})", kept + 4, before.Length + 7), "CQ only: " + page.MessagesTitle);
        string[] all = [.. heard.Reverse(), .. before];
        page.TestSelect("AUTO");
        Check(Shown().SequenceEqual(all), "Automatik: ohne Filter");
        page.TestSelect("FT4");
        Check(list.Items.Count == kept + 4, "CQ only gilt auch bei FT4");
        page.TestSelect("FT8");
        page.CqOnly.Checked = false;
        Check(Shown().SequenceEqual(all) && page.MessagesTitle == L.F("Meldungen ({0})", all.Length), "CQ only aus: alle Meldungen wieder da");
        // Obergrenze: Die ältesten fallen auch bei eingeschaltetem Filter heraus
        page.CqOnly.Checked = true;
        for (int i = 0; i < 1100; i++) Hear(i % 2 == 0 ? "CQ K1ABC FN42" : "VK2XYZ F5ABC RR73");
        Check(list.Items.Count == 500 && page.MessagesTitle == L.F("Meldungen ({0} von {1})", 500, 1000), "CQ only: Obergrenze, " + page.MessagesTitle);
        page.CqOnly.Checked = false;
        Check(list.Items.Count == 1000, "Obergrenze ohne Filter");
        StationFilter(page);
    }

    /// <summary>Filter „nur Station“: alles von und an die Gegenstation, schließt „CQ only“ aus und endet mit dem Kontakt. Dazu die Rapporte in Karte und Statuszeile.</summary>
    private static void StationFilter(DigitalPage page)
    {
        var list = page.Messages;
        string me = TxGuard.Callsign;
        string[] Shown(int count) => [.. list.Items.OfType<FtxSpot>().Take(count).Select(s => s.Message)];
        void Hear(string message) => page.TestReceive(new FtxSpot("FT8", TimeSync.UtcNow, -5, 0, 1000, message));
        page.TestSelect("FT4"); page.TestSelect("FT8"); // ohne Gegenstation
        page.CqOnly.Checked = true;
        page.StationOnly.Checked = true;
        Check(!page.CqOnly.Checked && list.Items.Count == 1000 && page.StationOnly.Text == L.T("nur Station"), "nur Station: ohne Kontakt alles, CQ only aus");
        page.TestClick(new FtxSpot("FT8", TimeSync.UtcNow, -9, 0, 1000, "CQ OH8XYZ KP34"));
        Check(page.StationOnly.Text == L.F("nur {0}", "OH8XYZ") && list.Items.Count < 50, "nur Station: " + page.StationOnly.Text + " " + list.Items.Count);
        string[] heard = ["G4ABC OH8XYZ -12", "OH8XYZ G4ABC R-05", "CQ K1ABC FN42", "VK2XYZ F5ABC RR73", me + " I2XYZ -12", "G4ABC <OH8XYZ> RR73", QsoPanel.SentMark + "K1ABC " + me + " JO31", QsoPanel.SentMark + "OH8XYZ " + me + " JO31"];
        foreach (var m in heard) Hear(m);
        string[] wanted = [heard[7], heard[5], heard[4], heard[1], heard[0]];
        Check(Shown(5).SequenceEqual(wanted), "nur Station: " + string.Join(" | ", Shown(5)));
        Check(page.MessagesTitle == L.F("Meldungen ({0} von {1})", list.Items.Count, 1000), "nur Station: " + page.MessagesTitle);
        page.CqOnly.Checked = true;
        Check(!page.StationOnly.Checked && Shown(20).All(m => m.StartsWith("CQ ", StringComparison.Ordinal) || QsoFlow.IsFor(m, me)), "CQ only schaltet „nur Station“ aus");
        page.CqOnly.Checked = false;
        Check(list.Items.Count == 1000, "nur Station: danach wieder alles");

        // Rapporte: gegeben und erhalten, unabhängig davon, wer CQ gerufen hat
        foreach (var (click, sent, reply, summary) in new[] { ("CQ OH8XYZ KP34", "OH8XYZ {0} R-09", "{0} OH8XYZ -12", "-09 -12"), ("{0} OH8XYZ KP34", "OH8XYZ {0} -09", "{0} OH8XYZ R-12", "-09 -12") })
        {
            var f = new QsoFlow();
            f.Reset("FT8");
            FtxSpot S(string m) => new("FT8", TimeSync.UtcNow, -9, 0, 1000, string.Format(System.Globalization.CultureInfo.InvariantCulture, m, me));
            f.Click(S(click), me);
            using var card = new QsoCard(f, new QsoRunner(f));
            Check(card.TestReports == "", "Rapporte: noch keiner bekannt, " + card.TestReports);
            bool answered = sent.Contains("R-", StringComparison.Ordinal); // er ruft CQ: sein Rapport kommt zuerst
            if (answered) f.Receive(S(reply), me); else f.Sent(S(sent).Message, me, "");
            Check(card.TestReports == (answered ? $"{L.T("gegeben")} – {L.T("erhalten")} -12" : $"{L.T("gegeben")} -09 {L.T("erhalten")} –"), "Rapporte: einer bekannt, " + card.TestReports);
            if (answered) f.Sent(S(sent).Message, me, ""); else f.Receive(S(reply), me);
            f.Finish();
            Check(card.TestReports == $"{L.T("gegeben")} -09 {L.T("erhalten")} -12" && f.Summary.Contains("OH8XYZ", StringComparison.Ordinal) && f.Summary.EndsWith($"{L.T("gegeben")} -09  ·  {L.T("erhalten")} -12", StringComparison.Ordinal), "Rapporte: " + card.TestReports + " / " + f.Summary);
        }
        // Ende des Kontakts: Liste zeigt wieder alles, der Haken bleibt für die nächste Station
        page.StationOnly.Checked = true;
        page.TestClick(new FtxSpot("FT8", TimeSync.UtcNow, -9, 0, 1000, "CQ OH8XYZ KP34"));
        Hear(me + " OH8XYZ 73");
        Check(page.StationOnly.Checked && page.StationOnly.Text == L.T("nur Station") && list.Items.Count == 1000, "nur Station: nach dem Ende, " + page.StationOnly.Text + " " + list.Items.Count);
        page.StationOnly.Checked = false;
    }

    /// <summary>Ansichten „Kontakt“ und „CQ-Kacheln“: Umschalten, Klick auf einen Schritt, schmales Fenster, andere Betriebsarten.</summary>
    private static void Views(DigitalPage page)
    {
        var qso = page.Contact;
        Check(qso.Card.Ladder && qso.BubblesShown && !page.Tiles.Visible, "Ansicht Kontakt: Leiter und Verlauf");
        qso.Card.TestClick(QsoStep.Bye);
        Check(page.TransmitBar.Prepared.Text == "G4ABC W9XYZ 73", "Klick auf einen Schritt der Leiter");
        page.SetFtxView(FtxView.Tiles);
        Check(!qso.Card.Ladder && !qso.BubblesShown && page.Results.Panel1.Width > page.Results.Panel2.Width, "Ansicht CQ-Kacheln: kompakte Karte");
        // Blättern erreicht jeden Rufer genau einmal und endet wieder vorn
        for (int i = 0; i < 30; i++) page.TestReceive(new FtxSpot("FT8", TimeSync.UtcNow, i - 20, 0, 1000, $"CQ N{i % 10}{(char)('A' + i / 10)}BC FN42"));
        var tiles = page.Tiles;
        var paged = new System.Collections.Generic.List<string>();
        do
        {
            for (int i = 0; i < 40; i++) if (tiles.Shown(i) is { } shown) paged.Add(shown.Call);
            tiles.Turn(1);
        }
        while (tiles.Page > 0 && paged.Count < 200);
        Check(tiles.Visible && paged.Count == tiles.Callers.Count && paged.Distinct().Count() == paged.Count, $"CQ-Kacheln blättern: {paged.Count} von {tiles.Callers.Count}");
        qso.Card.TestClick(QsoStep.Report);
        Check(page.TransmitBar.Prepared.Text == "G4ABC W9XYZ +02", "Klick auf einen Schritt der Kette");
        int width = page.Width;
        page.Width = 640 + 2 * DigitalPage.Side;
        page.PerformLayout();
        Check(!page.Tiles.Visible && page.Results.Panel1.Width > 0, "CQ-Kacheln im schmalen Fenster: nur die Liste");
        page.Width = width;
        page.PerformLayout();
        page.SetFtxView(FtxView.Contact);
        page.TestSelect("PSK31");
        Check(!qso.Card.Visible && !qso.BubblesShown, "PSK31: Knöpfe und Liste wie bisher");
        page.TestSelect("FT8");

        Check(CqTiles.ColumnsIn(432) == 2 && CqTiles.ColumnsIn(452) == 2 && CqTiles.ColumnsIn(300) == 1 && CqTiles.ColumnsFor(1400) == 3 && CqTiles.ColumnsFor(950) == 2 && CqTiles.ColumnsFor(600) == 1 && CqTiles.ColumnsFor(500) == 0, "Kacheln je nach Breite");
        for (int w = 200; w < 1200; w += 50)
        {
            var c = FtxColumns.For(w);
            Check(c.TextRight - c.Text >= (w >= 350 ? 160 : 60) && (c.Distance < 0 || c.Distance >= c.TextRight) && (c.Land < 0 ? w < 560 : c.Land >= c.TextRight && c.LandRight - c.Land >= 80 && c.LandRight <= c.Distance), $"Spalten bei Breite {w}");
        }
    }

    /// <summary>CQ-Rufer: feste Plätze, Ablauf, Gegenstation, besetzte Stationen.</summary>
    private static void Callers()
    {
        var t0 = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        FtxSpot S(string m, int snr, int slot) => new("FT8", t0.AddSeconds(15 * slot), snr, 0, 1000, m);
        string Shown(CqCallers c) => string.Join(",", c.Places.Select(p => p?.Call ?? "-"));
        var list = new CqCallers();
        list.Add(S("CQ K1ABC FN42", -10, 0), "W9XYZ");
        list.Add(S("CQ DX G4ABC IO91", -3, 0), "W9XYZ");
        list.Add(S("CQ W9XYZ EN61", 0, 0), "W9XYZ");
        list.Add(S(QsoPanel.SentMark + "CQ W9XYZ EN61", 0, 0), "W9XYZ");
        list.Add(S("K1ABC OH8XYZ KP34", 5, 0), "W9XYZ");
        list.Arrange(3, t0, "");
        Check(Shown(list) == "G4ABC,K1ABC,-", "CQ-Rufer: stärkste zuerst, eigene Rufe nicht, " + Shown(list));
        list.Add(S("CQ OH8XYZ KP34", 9, 2), "W9XYZ");
        list.Add(S("CQ K1ABC FN42", 12, 2), "W9XYZ");
        list.Add(S("CQ EA8XYZ IL18", 1, 2), "W9XYZ");
        list.Arrange(3, t0.AddSeconds(30), "");
        Check(Shown(list) == "G4ABC,K1ABC,OH8XYZ" && list.Count == 4, "CQ-Rufer: Plätze springen nicht, " + Shown(list));
        list.Add(S("VK2XYZ K1ABC -12", 3, 4), "W9XYZ");
        Check(list.Places[1]!.With == "VK2XYZ", "CQ-Rufer: arbeitet mit anderer Station");
        list.Arrange(3, t0.AddSeconds(15 * (CqCallers.KeepSlots + 1) + 1), "");
        Check(Shown(list) == "EA8XYZ,K1ABC,OH8XYZ" && list.Count == 3, "CQ-Rufer: Abgelaufener macht Platz, " + Shown(list));
        list.Arrange(1, t0.AddSeconds(120), "OH8XYZ");
        Check(Shown(list) == "OH8XYZ", "CQ-Rufer: Gegenstation immer sichtbar, " + Shown(list));
        list.Arrange(2, t0.AddSeconds(600), "OH8XYZ");
        Check(Shown(list) == "OH8XYZ,-", "CQ-Rufer: Gegenstation bleibt, übrige laufen ab, " + Shown(list));

        // Volles Band: alle rufen in jedem zweiten Takt weiter, trotzdem kommt jeder an die Reihe
        list.Clear();
        string[] calls = [.. Enumerable.Range(0, 20).Select(i => $"K{i % 10}{(char)('A' + i / 10)}BC")];
        var seen = new HashSet<string>();
        for (int slot = 0; slot < 40; slot++)
        {
            if (slot % 2 == 0) foreach (var c in calls) list.Add(S($"CQ {c} FN42", -10, slot), "W9XYZ");
            string keepCall = list.Places[1]?.Call ?? "";
            list.Arrange(4, t0.AddSeconds(15 * slot + 14), "", 1);
            string at14 = Shown(list);
            Check(keepCall.Length == 0 || list.Places[1]!.Call == keepCall, "CQ-Rufer: Kachel unter der Maus wechselt");
            list.Arrange(4, t0.AddSeconds(15 * slot + 14.9), "");
            Check(Shown(list) == at14, "CQ-Rufer: Wechsel nur am Taktende");
            seen.UnionWith(list.Places.Select(p => p!.Call));
        }
        Check(seen.Count == 20, $"CQ-Rufer: nur {seen.Count} von 20 gezeigt");
        // Neuer Rufer verdrängt gleich eine Station, die schon mit jemand anderem arbeitet
        string leaving = list.Places[2]!.Call;
        list.Add(S("CQ OH8XYZ KP34", -20, 40), "W9XYZ");
        list.Add(S($"VK2XYZ {leaving} -12", -5, 40), "W9XYZ");
        list.Arrange(4, t0.AddSeconds(15 * 40 + 14), "");
        Check(!Shown(list).Contains(leaving) && Shown(list).Contains("OH8XYZ"), "CQ-Rufer: beschäftigte macht dem neuen Platz, " + Shown(list));
        Check(list.Everyone("").Length == list.Count && list.Everyone("").Distinct().Count() == list.Count, "CQ-Rufer: Blättern zeigt alle");

        foreach (var (message, iso) in new[] { ("CQ DX G4ABC IO91", "GB"), ("K1ABC DL1XYZ -12", "DE"), ("CQ QQ1ABC JO31", ""), (QsoPanel.SentMark + "K1ABC DL1XYZ 73", "") })
            Check((FtxLook.Land(S(message, 0, 0))?.Iso ?? "") == iso, "Land des Absenders: " + message + " " + FtxLook.Land(S(message, 0, 0))?.Iso);
        foreach (var (who, flag) in new[] { ("DL1ABC", true), ("OZ7XYZ", true), ("4U1UN", true), ("4U1ITU", false), ("1A0KM", false), ("KH3ABC", false) })
            Check(FtxLook.FlagAt(Countries.Of(who)) is not null == flag, "Flagge für " + who);
        var note = new TxPowerNote();
        Check(note.Text == "", "Leistung während der Sendung");
        note.Set("4,2 W", 4.2, 10);
        Check(note.Text == "4,2 W (36 dBm)", "gemessene Leistung");
        note.Set("0 W", 0, 10);
        Check(note.Text == "0 W", "keine Leistung gemessen");
        note.Set("", 0, 10);
        Check(note.Text == L.F("einst. {0} W", 10) + " (40 dBm)", "eingestellte Leistung");
        note.Set("", 0, 0);
        Check(note.Text == "", "Leistung unbekannt");

        var flow = new QsoFlow();
        flow.Reset("FT8");
        flow.Click(S("CQ K1ABC FN42", -10, 0), "W9XYZ");
        flow.Sent(flow.Text(QsoStep.Call, "W9XYZ", "EN61"), "W9XYZ", "EN61");
        Check(flow.SentSteps.SetEquals([QsoStep.Call]) && !flow.ReportSent, "gesendete Schritte");
        flow.Click(S("CQ G4ABC IO91", -10, 0), "W9XYZ");
        Check(flow.SentSteps.Count == 0, "neue Gegenstation: Schritte leer");
    }
}
