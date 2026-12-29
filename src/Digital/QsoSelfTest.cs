// Selbsttest „Rufe beantworten“: Ablauf eines Kontakts, Rufzeichen im Text, Klicks im Reiter Digital. Sendet nie.
#nullable enable
using System;
using System.IO;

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
            if (OperatingSystem.IsWindows()) Clicks();
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine("Rufe beantworten: Ablauf CQ bis 73, Rufzeichen im Text, Klick füllt Text, Ton und Takt " + (ok ? "OK" : "FEHLER"));
        return ok;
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

    /// <summary>Klick im Reiter: Sendetext, Ton und Gegentakt, Weiterschalten, eigener Text bleibt, Aufteilung. Es wird nie gesendet.</summary>
    private static void Clicks()
    {
        using var page = new DigitalPage(new RigControl(() => null)) { Dock = System.Windows.Forms.DockStyle.None, Width = 1460, Height = 700, Visible = true };
        page.ApplyTheme();
        page.PerformLayout();
        Check(page.Results.Panel2Collapsed, "Automatik: volle Breite");
        page.TestSelect("FT8");
        Check(!page.Results.Panel2Collapsed && page.Results.Panel1.Width > 700 && page.Results.Panel2.Width > 500, "Aufteilung links/rechts");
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
        page.TestClick(new FtxSpot("FT8", even.AddSeconds(15), 2, 0, 900, "W9XYZ G4ABC IO91"));
        Check(bar.Prepared is ("G4ABC W9XYZ +02", 2100, 1), "Klick auf Ruf an mich: eigene Sendefrequenz bleibt");
        page.TestClick(cq with { Mode = "FT4" });
        Check(bar.Prepared.Text == "G4ABC W9XYZ +02", "Meldung einer anderen Betriebsart");
        page.TestSelect("WSPR");
        Check(page.Results.Panel2Collapsed, "WSPR: volle Breite");
    }
}
