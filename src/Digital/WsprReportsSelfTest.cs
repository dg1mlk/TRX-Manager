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

            WsprReport[] Drifts(params int[] hz) => Array.ConvertAll(hz, d => list[0] with { Drift = d });
            Check(WsprReport.MedianDrift(Drifts(0, -1, -1, -1, 4)) == -1 && WsprReport.MedianDrift(Drifts(0, 1)) == 0.5 && WsprReport.MedianDrift([]) == 0, "Median der Drift");
            Check(WsprReportsPanel.DriftText(Drifts(-2, -2, 0)) == L.F("Drift: {0:+0.#;-0.#} Hz je Sendung, {1:+0.0;-0.0} Hz/min ({2} von {3} melden eine).", -2.0, -1.1, 2, 3)
                && WsprReportsPanel.DriftText(Drifts(0, 0, 3)) == L.F("Drift: 0 Hz je Sendung ({0} von {1} melden eine).", 1, 3), "Drift in der Zusammenfassung");

            Check(string.Join("|", Array.ConvertAll([0, 10, 23, 27, 33, 37, 40, 50, 60], WsprSpot.PowerText)) ==
                FormattableString.Invariant($"{0.001} W (0 dBm)|{0.01} W (10 dBm)|{0.2} W (23 dBm)|{0.5} W (27 dBm)|2 W (33 dBm)|5 W (37 dBm)|10 W (40 dBm)|100 W (50 dBm)|1000 W (60 dBm)")
                    .Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), "Leistung in Watt und dBm");
            Places(Check);

            var plan = new WsprReportPlan();
            var end = new DateTimeOffset(2026, 12, 29, 19, 4, 0, TimeSpan.Zero);
            Check(plan.Next is null && !plan.Take(end), "ohne Sendung keine Abfrage");
            plan.Sent(end);
            Check(!plan.Take(end.AddMinutes(1)) && plan.Take(end.AddMinutes(2)) && !plan.Take(end.AddMinutes(3)) && plan.Take(end.AddMinutes(30)) && plan.Next is null, "drei Abfragen je Sendung, verpasste zusammen");
            int asked = 0;
            for (int m = 0; m < 60; m++) { if (m % 2 == 0) plan.Sent(end.AddMinutes(m)); if (plan.Take(end.AddMinutes(m))) asked++; }
            Check(asked is > 20 and <= 60, "Dauersendung: Abfragen kommen, höchstens eine je Minute");

            Check(WsprReportsPanel.ColumnsFor(1200).Count == 11 && WsprReportsPanel.ColumnsFor(700).Contains("Land") && WsprReportsPanel.ColumnsFor(700).Contains("Ortszeit") && WsprReportsPanel.ColumnsFor(300) is { Count: 5 } narrow && narrow.Contains("Drift") && narrow.Contains("SNR"), "Spalten je nach Breite");
            if (OperatingSystem.IsWindows()) Panel(Check);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { TxGuard.SetCallsign(keep); }
        log.WriteLine("WSPR-Rapporte: Abfrage, Antwort, Zeitplan und Anzeige ohne Internet " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    /// <summary>Land und Ortszeit der Station: Winter und Sommer, mehrere Zonen, Tageswechsel, unsichere Fälle.</summary>
    private static void Places(Action<bool, string> check)
    {
        foreach (var (call, iso, name) in new[]
        {
            ("DL1ABC", "DE", "Germany"), ("ZL2BBR", "NZ", "New Zealand"), ("K1ABC", "US", "USA"), ("KH6ABC", "US", "Hawaii"), ("EA8/DL1ABC", "ES", "Canary Islands"), ("EA8XYZ", "ES", "Canary Islands"), ("G4ABC/P", "GB", "England"),
            ("VK2AMF-20", "AU", "Australia"), ("W1AW/3", "US", "USA"), ("DP0GVN", "-", "Antarctica"), ("UA9ABC", "RU", "Russia"), ("OE9GHV", "AT", "Austria"), ("HB9ABC", "CH", "Switzerland")
        }) check(Countries.Of(call) is { } c && c.Iso == iso && c.Names[1] == name, "Land von " + call + ": " + Countries.Of(call)?.Names[1]);
        foreach (string call in new[] { "KPH", "KFS/OMNI", "SWL", "", "DL1ABC/MM", "12345", "QQ1ABC" }) check(Countries.Of(call) is null, "kein Land für " + call + ": " + Countries.Of(call)?.Names[1]);

        DateTime winter = new(2026, 12, 29, 19, 2, 0, DateTimeKind.Utc), summer = new(2026, 7, 1, 19, 2, 0, DateTimeKind.Utc);
        void Time(string call, string locator, DateTime utc, string expected)
        {
            string got = Countries.LocalTimeText(Countries.Of(call), locator, utc);
            check(got == expected, $"Ortszeit {call} {locator} {utc:MM-dd}: {got} statt {expected}");
        }
        Time("DL1ABC", "", winter, "20:02"); Time("DL1ABC", "JO31aa", summer, "21:02");
        Time("ZL2BBR", "RF70aa", winter, "08:02 (+1)"); Time("ZL2BBR", "RF70aa", summer, "07:02 (+1)");
        Time("K1ABC", "FN42aa", winter, "14:02"); Time("W6ABC", "CM87wj", summer, "12:02"); Time("KH6ABC", "BL11ch", winter, "09:02"); Time("K7ABC", "DM33xl", summer, "12:02");
        Time("EA8XYZ", "IL18rj", winter, "19:02"); Time("VK6ABC", "OF78wb", winter, "03:02 (+1)"); Time("VK5ABC", "PF95ht", winter, "05:32 (+1)"); Time("VU2ABC", "MK82", winter, "00:32 (+1)");
        Time("K1ABC", "", winter, ""); Time("KPH", "CM88mc", winter, ""); Time("DP0GVN", "IB59uh", winter, ""); Time("DL1ABC", "RF70aa", winter, "");
        Time("K9ABC", "EM68", winter, L.F("ca. {0}", "14:02")); // Indiana, zwei Zonen im selben Feld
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
        check(panel.Reports.Count == 4 && panel.StateText.Length > 0 && panel.PlaceText(panel.Reports[1]) == Countries.Of("EA8XYZ")!.Name + "|18:58", "Rapporte in der Liste, mit Land und Ortszeit");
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
