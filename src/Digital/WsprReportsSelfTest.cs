// Selbsttest der WSPR-Rapporte: Abfrage, Antwort lesen, Zeitplan, Anzeige. Ohne Internet, die Antworten sind nachgestellt.
#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Ft991aBackup.Satellites;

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
            Map(Check);
            Filters(Check);
            if (OperatingSystem.IsWindows()) { Panel(Check); MapPanel(Check); FilterPanel(Check); }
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

    /// <summary>Weltkarte, gerechneter Teil: Stationen, Großkreise, Datumsgrenze, Ausschnitt, Nachtseite.</summary>
    private static void Map(Action<bool, string> check)
    {
        var at = new DateTime(2027, 1, 2, 10, 16, 0, DateTimeKind.Utc);
        WsprReport R(string call, string locator, int snr, int back = 0, string sent = "JO31") => new(at.AddMinutes(-back), call, locator, sent, 18106100, 40, snr, 0);
        WsprReport[] reports = [R("VK7XYZ", "QE37pc", -18), R("VK7XYZ", "QE37pc", -14, 10), R("KH6XYZ", "BL11ch", -25), R("G4ABC", "IO91wm", -3), R("K1ABC", "", -9), R("ZL2XYZ", "RE78jt", -20, 0, "")];
        var all = WsprStation.Of(reports, "");
        check(string.Join(",", all.Select(s => s.Call)) == "KH6XYZ,VK7XYZ,G4ABC", "Karte: je Station einmal, schwache zuerst, ohne Ort keine");
        check(WsprStation.Of(reports, "JO31").Count == 4, "Karte: fehlt der gesendete Locator, gilt der eigene");
        var vk = all.Find(s => s.Call == "VK7XYZ")!;
        check(vk.Count == 2 && vk.Best.Snr == -14 && vk.Last == at, "Karte: bestes SNR und letzter Rapport je Station");

        foreach (var s in all)
        {
            double sum = 0, jump = 0;
            for (int i = 1; i < s.Way.Length; i++) { sum += Globe.Distance(s.Way[i - 1], s.Way[i]) * 6371 * Math.PI / 180; jump = Math.Max(jump, Math.Abs(s.Way[i].Lon - s.Way[i - 1].Lon)); }
            check(Math.Abs(sum - s.Km) < s.Km * 0.002 + 1 && jump < 40 && Globe.Distance(s.Way[^1], s.At) < 0.001, $"Karte: Großkreis nach {s.Call}: {sum:0} statt {s.Km:0} km, Sprung {jump:0}°");
        }
        var across = WsprStation.GreatCircle(new GeoPoint(35, 140), new GeoPoint(37, -122));
        check(across[^1].Lon is > 237 and < 239 && across.Max(p => p.Lat) > 45, "Karte: Japan–Kalifornien läuft über die Datumsgrenze weiter");
        foreach (var (a, b) in new[] { (new GeoPoint(51, 7), new GeoPoint(51, 7)), (new GeoPoint(0, 0), new GeoPoint(0, 180)), (new GeoPoint(51, 7), new GeoPoint(-51, -173)) })
            check(WsprStation.GreatCircle(a, b).All(p => double.IsFinite(p.Lat) && double.IsFinite(p.Lon)), "Karte: gleicher Ort und Gegenpunkt");

        var size = new SizeF(460, 220);
        var world = FlatMap.World(size, 7, all);
        foreach (var s in all)
        {
            var p = world.Nearest(s.At);
            check(p.X >= 0 && p.X <= size.Width && p.Y >= 0 && p.Y <= size.Height, $"Karte: {s.Call} liegt im Bild ({p})");
            var back = world.Back(p);
            check(Globe.Distance(back, s.At) < 0.05, "Karte: Ort und zurück");
        }
        var point = new PointF(300, 90);
        var near = world.Zoom(4, point, WsprMapView.MaxZoom);
        check(Globe.Distance(world.Back(point), near.Back(point)) < 0.01 && world.Zoom(1e6, point, 10).Scale <= world.Scale * 10.001 && Math.Abs(near.Zoom(1e-6, point, 10).Scale - world.Scale) < 1e-6, "Karte: Mausrad hält die Stelle fest, Grenzen");
        check(near.Copies(-180, 180).Any() && (world with { MidLon = 175 }).Copies(-180, 180).Count() >= 2, "Karte: Wiederholung an der Datumsgrenze");
        var around = FlatMap.Around(size, [.. all.Where(s => s.Call == "G4ABC")], WsprMapView.MaxZoom);
        check(around.Scale > world.Scale * 5 && around.Nearest(all.Find(s => s.Call == "G4ABC")!.At) is { X: > 0, Y: > 0 } g && g.X < size.Width && g.Y < size.Height, "Karte: auf Stationen zoomen");
        check(FlatMap.Around(size, [], 10).Scale == FlatMap.WorldScale(size), "Karte: ohne Stationen die ganze Welt");

        var sun = Globe.Sun(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
        check(FlatMap.Darkness(new GeoPoint(50, 8), sun) == 0 && FlatMap.Darkness(new GeoPoint(-42, 147), sun) > 0.5 && FlatMap.Darkness(new GeoPoint(85, 8), sun) == 1, "Karte: Tag und Nacht am 2. Januar, 12 UTC");

        int full = WsprReportsPanel.FullListWidth;
        check(WsprReportsPanel.MapWidth(full + 299, 250) == 0 && WsprReportsPanel.MapWidth(full + 460, 250) == 460 && WsprReportsPanel.MapWidth(3000, 250) < 600 && WsprReportsPanel.MapWidth(1900, 90) == 0, "Karte: nur neben der vollständigen Liste");
    }

    /// <summary>Karte und Liste zusammen: Platz, gegenseitige Auswahl, neue Abfrage, eigenes Fenster. Nichts wird sichtbar.</summary>
    private static void MapPanel(Action<bool, string> check)
    {
        string rows = Rows;
        TxGuard.SetCallsign("W9XYZ");
        using var host = new System.Windows.Forms.Panel { ClientSize = new Size(1510, 260) }; // kein Fenster: Windows begrenzt es auf den Bildschirm
        using var panel = new WsprReportsPanel(() => false, (_, _) => Task.FromResult(rows)) { Dock = System.Windows.Forms.DockStyle.Fill };
        host.Controls.Add(panel);
        _ = host.Handle;
        host.PerformLayout();
        check(panel.MapView.Stations.Count == 0 && panel.MapWidthNow == 0, "Karte: ohne Rapporte ausgeblendet");
        panel.Load().GetAwaiter().GetResult();
        check(panel.MapWidthNow >= 300 && panel.ListWidthNow >= WsprReportsPanel.FullListWidth, $"Karte: Platz neben der Liste ({panel.MapWidthNow}, Liste {panel.ListWidthNow})");
        check(panel.MapView.Stations.Count == 3, "Karte: Stationen aus der Liste");

        panel.Choose("EA8XYZ", fromList: false);
        check(panel.SelectedCall == "EA8XYZ" && panel.ChosenCall == "EA8XYZ", "Karte: Klick wählt die Zeile");
        rows = Rows.Replace("\"EA8XYZ\",\"IL18rj\",\"JO31\",14097071,23,-12", "\"EA8XYZ\",\"IL18rj\",\"JO31\",14097071,23,-8");
        panel.Load().GetAwaiter().GetResult();
        check(panel.SelectedCall == "EA8XYZ" && panel.Reports.Any(r => r.Snr == -8), "Karte: Auswahl bleibt nach neuer Abfrage");
        panel.Choose(null, fromList: false);
        check(panel.SelectedCall is null && panel.ChosenCall is null, "Karte: Klick daneben hebt die Auswahl auf");

        using (var image = new Bitmap(460, 220)) // jede Ansicht einmal zeichnen
        using (var view = new WsprMapView(large: true) { Size = image.Size })
        {
            view.SetData(panel.Reports, "", "");
            view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            var spot = Point.Round(view.Map.Nearest(view.Stations.First(s => s.Call == "EA8XYZ").At));
            check(view.Hit(spot).SequenceEqual(["EA8XYZ"]) && view.Hit(new Point(5, 215)).Length == 0, "Karte: Station unter dem Mauszeiger");
            check(view.TipText(["EA8XYZ"]).StartsWith("EA8XYZ\n", StringComparison.Ordinal) && view.TipText(["EA8XYZ", "SM0XYZ"]).Split('\n').Length == 2, "Karte: Hinweis am Mauszeiger");
            view.ShowStations();
            view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            view.SetData([], "", "leer");
            view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        }
        host.ClientSize = new Size(1200, 260);
        host.PerformLayout();
        check(panel.MapWidthNow == 0 && panel.ListWidthNow >= WsprReportsPanel.FullListWidth, "Karte: bei wenig Platz bleibt die Liste vollständig");
    }

    private static readonly DateTime FilterNow = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Filter, gerechneter Teil: Zeitraum, Bänder, Merken.</summary>
    private static void Filters(Action<bool, string> check)
    {
        WsprReport R(string call, int minutesAgo, long hz) => new(FilterNow.AddMinutes(-minutesAgo), call, "IO91wm", "JO31", hz, 40, -10, 0);
        WsprReport[] all = [R("A1A", 6, 21_096_100), R("B1B", 16, 21_096_100), R("C1C", 120, 18_106_100), R("D1D", 600, 14_097_100), R("E1E", 1439, 7_040_100)];
        string Calls(int minutes, string band) => string.Concat(new WsprFilter(minutes, band).Apply(all, FilterNow).Select(r => r.Call[0]));
        check(string.Join(",", WsprFilter.Periods.Select(m => Calls(m, ""))) == "A,AB,AB,AB,ABC,ABC,ABCD,ABCDE", "Filter: Zeitraum ab Ende der Sendung");
        check(Calls(60, "17 m") == "" && Calls(180, "17 m") == "C" && Calls(1440, "20 m") == "D" && Calls(1440, "6 m") == "", "Filter: Band");
        check(string.Join(",", WsprFilter.BandsOf(all)) == "40 m,20 m,17 m,15 m", "Filter: nur Bänder mit Rapporten, in Reihenfolge");
        foreach (var (hz, band) in new[] { (137_500L, "2200 m"), (475_700, "630 m"), (1_838_100, "160 m"), (5_288_700, "60 m"), (5_366_200, "60 m"), (50_294_500, "6 m"), (70_092_500, "4 m"), (432_301_500, "70 cm"), (1_296_501_500, "23 cm"), (13_555_400, "14 MHz") })
            check(WsprFilter.BandOf(hz) == band, "Filter: Band zu " + hz + ": " + WsprFilter.BandOf(hz));
        foreach (var f in new[] { WsprFilter.Default, new WsprFilter(15, "70 cm") }) check(WsprFilter.Parse(f.ToLine()) == f, "Filter: merken");
        foreach (string? bad in new[] { null, "", "60", "7;", "x;20 m", "-1;", "60;20 m;1" }) check(WsprFilter.Parse(bad) is null, "Filter: unlesbar " + bad);
    }

    /// <summary>Filter in Liste, Karte und Großansicht, ohne neue Abfrage.</summary>
    private static void FilterPanel(Action<bool, string> check)
    {
        static string Row(string call, string time, string hz) => $"[\"{time}\",\"{call}\",\"IO91wm\",\"JO31\",\"{hz}\",40,-10,0]";
        string rows = "{\"data\":[" + Row("A1AA", "2027-01-02 11:44:00", "21096100") + "," + Row("C1CC", "2027-01-02 09:44:00", "18106100") + "," + Row("D1DD", "2027-01-02 01:44:00", "18106100") + "]}";
        int calls = 0;
        TxGuard.SetCallsign("W9XYZ");
        using var host = new System.Windows.Forms.Panel { ClientSize = new Size(1510, 260) };
        using var panel = new WsprReportsPanel(() => false, (_, _) => { calls++; return Task.FromResult(rows); }) { Dock = System.Windows.Forms.DockStyle.Fill };
        host.Controls.Add(panel);
        panel.MapView.Now = () => FilterNow;
        var bar = panel.FilterBar;
        panel.Load().GetAwaiter().GetResult();
        check(panel.Reports.Count == 3 && bar.Band.Items.Count == 3 && bar.Period.SelectedIndex == 7 && bar.Period.Items.Count == 8, "Filter: Anfang 24 Stunden, alle Bänder");
        bar.Period.SelectedIndex = 4; // 3 Stunden
        check(panel.Reports.Count == 2 && panel.MapView.Stations.Count == 2 && panel.StateText.StartsWith("2 ", StringComparison.Ordinal), "Filter: 3 Stunden, Karte und Zusammenfassung passen");
        bar.Band.SelectedItem = "15 m";
        check(panel.Reports.Count == 1 && panel.Filter == new WsprFilter(180, "15 m"), "Filter: Band");
        bar.Period.SelectedIndex = 0; // 5 Minuten
        check(panel.Reports.Count == 0 && panel.EmptyText.Contains("11:44", StringComparison.Ordinal) && panel.EmptyText.Contains("15 m", StringComparison.Ordinal) && bar.Band.Items.Count == 3 && panel.MapWidthNow == 0, "Filter: nichts gefunden, Grund und letzte Sendung stehen da: " + panel.EmptyText);
        panel.SetFilter(new WsprFilter(60, "17 m"));
        check(panel.Reports.Count == 0 && panel.EmptyText.Contains("09:44", StringComparison.Ordinal), "Filter: letzte Sendung auf dem gewählten Band");
        panel.SetFilter(WsprFilter.Default);
        check(calls == 1 && panel.Reports.Count == 3, "Filter: alles ohne neue Abfrage");
        foreach (int width in new[] { 420, 560, 700, 900, 1510 })
        {
            host.ClientSize = new Size(width, 260);
            host.PerformLayout();
            check(panel.TopFits, $"Filter: Kopfzeile bei {width} abgeschnitten");
        }
        using var window = new WsprMapWindow(remember: false);
        window.Filters.Set(new WsprFilter(15, "6 m"), ["20 m"]);
        check(window.Filters.Band.SelectedItem as string == "6 m" && window.Filters.Period.SelectedIndex == 1 && window.MinimumSize.Width < 1000, "Filter: Großansicht zeigt dieselbe Auswahl");
    }

    private static void Panel(Action<bool, string> check)
    {
        int calls = 0;
        Func<Task<string>> answer = () => Task.FromResult(Rows);
        TxGuard.SetCallsign("");
        using var panel = new WsprReportsPanel(() => false, (_, _) => { calls++; return answer(); });
        void Load() => panel.Load().GetAwaiter().GetResult(); // nachgestellte Antworten sind sofort fertig
        Load();
        check(calls == 0 && panel.EmptyText == L.T("Hier klicken und das eigene Rufzeichen eintragen."), "ohne Rufzeichen keine Abfrage, Grund steht da");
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
