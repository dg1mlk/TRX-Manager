// Selbsttest der WSPR-Rapporte: Abfrage, Antwort lesen, Zeitplan, Anzeige. Ohne Internet, die Antworten sind nachgestellt.
#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

internal static class WsprReportsSelfTest
{
    private const string Rows = """
        {"meta":[],"data":[
        ["2026-12-29 18:58:00","EA8XYZ","IL18rj","JO31","14097070",23,-17,0],
        ["2026-12-29 18:58:00","EA8XYZ","IL18rj","JO31",14097071,23,-12,-2],
        ["2026-12-29 18:58:00","G4ABC-20","IO91","JO31",14097070,23,-9,1],
        ["2026-12-29 18:58:00","K1ABC","","JO31",14097070,23,-28,0],
        ["2026-12-29 18:58:00","<b>\n","IO91","JO31",14097070,23,-9,1],
        ["2026-12-29 19:02:00","SM0XYZ","JO89wi","JO31",14097070,23,-14,0]],"rows":6}
        """;

    public static bool Run(TextWriter log)
    {
        bool ok = true;
        void Check(bool good, string what) { if (!good) { ok = false; log.WriteLine("  WSPR-Rapporte FEHLER: " + what); } }
        string keep = TxGuard.Callsign;
        try
        {
            string address = WsprLive.Query("w9xyz/p")?.AbsoluteUri ?? "";
            Check(address.StartsWith("https://db1.wspr.live/?query=SELECT%20", StringComparison.Ordinal) && Uri.UnescapeDataString(address).Contains("tx_sign = 'W9XYZ' AND time >=", StringComparison.Ordinal), "Abfrage");
            Check(WsprLive.Query("") is null && WsprLive.Query("X' OR 1=1") is null && WsprLive.Query("W9XYZ'") is null, "nur ein Rufzeichen darf in die Abfrage");

            var list = WsprLive.Parse(Rows);
            Check(list.Count == 4 && list[0].Call == "SM0XYZ" && list[1].Call == "EA8XYZ" && list[2].Call == "G4ABC-20" && list[3].Call == "K1ABC", "Reihenfolge: neueste Sendung, dann Entfernung, ohne Locator zuletzt");
            Check(list.Count == 4 && list[1] is { Snr: -12, Drift: -2, Dbm: 23, Hz: 14097071 }, "doppelte Meldung nur einmal, mit bestem SNR");
            Check(list[1].Path(out var km, out var deg) && km is > 3000 and < 3600 && deg is > 215 and < 240 && !list[3].Path(out _, out _), "Entfernung und Richtung");
            Check(WsprLive.Parse("""{"data":[]}""").Count == 0, "leere Antwort");
            foreach (string bad in new[] { "", "Code: 62. DB::Exception", "[]", "{}", """{"data":[["x"]]}""", """{"data":[["2026-12-29 18:58:00","G4ABC","","",null,1,1,1]]}""" })
            {
                bool refused = false;
                try { WsprLive.Parse(bad); } catch (FormatException) { refused = true; }
                Check(refused, "unlesbare Antwort: " + bad);
            }

            var plan = new WsprReportPlan();
            var end = new DateTimeOffset(2026, 12, 29, 19, 4, 0, TimeSpan.Zero);
            Check(plan.Next is null && !plan.Take(end), "ohne Sendung keine Abfrage");
            plan.Sent(end);
            Check(!plan.Take(end.AddMinutes(1)) && plan.Take(end.AddMinutes(2)) && !plan.Take(end.AddMinutes(3)) && plan.Take(end.AddMinutes(30)) && plan.Next is null, "drei Abfragen je Sendung, verpasste zusammen");
            int asked = 0;
            for (int m = 0; m < 60; m++) { if (m % 2 == 0) plan.Sent(end.AddMinutes(m)); if (plan.Take(end.AddMinutes(m))) asked++; }
            Check(asked is > 20 and <= 60, "Dauersendung: Abfragen kommen, höchstens eine je Minute");

            Check(WsprReportsPanel.ColumnsFor(1200).Count == 9 && WsprReportsPanel.ColumnsFor(300) is { Count: 5 } narrow && narrow.Contains("Drift") && narrow.Contains("SNR"), "Spalten je nach Breite");
            if (OperatingSystem.IsWindows()) Panel(Check);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine("WSPR-Rapporte: Abfrage, Antwort, Zeitplan und Anzeige ohne Internet " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static void Panel(Action<bool, string> check)
    {
        int calls = 0;
        Func<Task<string>> answer = () => Task.FromResult(Rows);
        TxGuard.SetCallsign("");
        using var panel = new WsprReportsPanel(() => false, (_, _) => { calls++; return answer(); });
        void Load() => panel.Load().GetAwaiter().GetResult(); // nachgestellte Antworten sind sofort fertig
        Load();
        check(calls == 0 && panel.EmptyText == L.T("Bitte zuerst im Reiter DX-Cluster das eigene Rufzeichen eintragen."), "ohne Rufzeichen keine Abfrage, Grund steht da");
        TxGuard.SetCallsign("W9XYZ");
        answer = () => Task.FromResult("""{"data":[]}""");
        Load();
        check(calls == 1 && panel.Reports.Count == 0 && panel.EmptyText.Contains("W9XYZ", StringComparison.Ordinal), "keine Rapporte, Grund steht da");
        answer = () => Task.FromResult(Rows);
        Load();
        check(panel.Reports.Count == 4 && panel.StateText.Length > 0, "Rapporte in der Liste");
        answer = () => Task.FromException<string>(new HttpRequestException("aus"));
        Load();
        check(panel.Reports.Count == 4 && panel.StateText == L.T("wspr.live ist nicht erreichbar. Besteht eine Internetverbindung?"), "Ausfall: Liste bleibt, Hinweis steht da");
        answer = () => Task.FromException<string>(new HttpRequestException("viel", null, HttpStatusCode.TooManyRequests));
        Load();
        check(panel.Reports.Count == 4 && panel.StateText.Contains("wspr.live", StringComparison.Ordinal), "zu viele Abfragen");
        answer = () => Task.FromException<string>(new TaskCanceledException());
        Load();
        check(panel.StateText == L.T("wspr.live antwortet nicht. Bitte später wieder versuchen."), "keine Antwort");
        TxGuard.SetCallsign("K1ABC");
        Load();
        check(panel.Reports.Count == 0, "anderes Rufzeichen: alte Rapporte sind weg");
    }
}
