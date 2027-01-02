// WSPR-Rapporte: Wer hat das eigene Signal gehört? Abfrage bei wspr.live (Kopie der Meldungen von wsprnet.org).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Eine Empfangsmeldung des eigenen Signals. Drift in Hz vom Anfang bis zum Ende der Sendung: so rechnet wsprd (WSJT-X), auch wenn manche Anleitung Hz je Minute nennt.</summary>
internal sealed record WsprReport(DateTime Utc, string Call, string Locator, string SentLocator, long Hz, int Dbm, int Snr, int Drift)
{
    /// <summary>Dauer einer Sendung: 162 Symbole.</summary>
    internal const double Seconds = 162 * WsprEncoder.SymbolPeriod;

    /// <summary>Median der gemeldeten Drift, unempfindlich gegen einzelne driftende Empfänger.</summary>
    internal static double MedianDrift(IEnumerable<WsprReport> reports)
    {
        int[] d = [.. reports.Select(r => r.Drift).Order()];
        return d.Length == 0 ? 0 : (d[(d.Length - 1) / 2] + d[d.Length / 2]) / 2.0;
    }

    /// <summary>Entfernung und Richtung vom gesendeten Locator zum Empfänger; false = ein Locator fehlt.</summary>
    internal bool Path(out double km, out double deg)
    {
        km = deg = 0;
        if (!ShortwaveInfo.LocatorToLatLon(SentLocator, out var la, out var lo) || !ShortwaveInfo.LocatorToLatLon(Locator, out var bl, out var bo)) return false;
        ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
        return true;
    }
}

/// <summary>
/// Abfrage bei wspr.live: nur lesend, ohne Anmeldung, übertragen wird nur das eigene Rufzeichen. Der Dienst ist freiwillig betrieben,
/// nur für nicht kommerzielle Nutzung frei und erlaubt höchstens 20 Abfragen je Minute (https://wspr.live, gelesen 2026-12-29).
/// </summary>
internal static class WsprLive
{
    internal const int Hours = 24, MaxRows = 5000;
    private static readonly Regex PlainCall = new("^[A-Z0-9]{3,10}$", RegexOptions.CultureInvariant);
    private static readonly Regex Printable = new("^[A-Z0-9/_-]{1,14}$", RegexOptions.CultureInvariant);
    private static readonly HttpClient http = Client();

    private static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2 << 20 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("TRX-Manager/" + AppInfo.Version);
        return c;
    }

    /// <summary>Adresse der Abfrage, null = kein brauchbares Rufzeichen. Gesendet wird in WSPR ohne Zusatz wie /P.</summary>
    internal static Uri? Query(string call)
    {
        call = call.Trim().ToUpperInvariant().Split('/')[0];
        if (!PlainCall.IsMatch(call)) return null; // nichts anderes darf in die Abfrage
        string sql = "SELECT time, rx_sign, rx_loc, tx_loc, frequency, power, snr, drift FROM wspr.rx"
            + $" WHERE tx_sign = '{call}' AND time >= now() - INTERVAL {Hours} HOUR ORDER BY time DESC, snr DESC LIMIT {MaxRows} FORMAT JSONCompact";
        return new Uri("https://db1.wspr.live/?query=" + Uri.EscapeDataString(sql));
    }

    internal static Task<string> Download(Uri address, CancellationToken stop) => http.GetStringAsync(address, stop);

    /// <summary>Antwort lesen: neueste Sendung zuerst, darin nach Entfernung. Doppelte Meldungen (Sendung und Empfänger gleich) nur einmal, mit dem besten SNR.</summary>
    /// <exception cref="FormatException">Die Antwort hat nicht das erwartete Format.</exception>
    internal static List<WsprReport> Parse(string json) => Parse(json, out _);

    /// <param name="rows">Zeilen der Antwort; <see cref="MaxRows"/> heißt, dass ältere Rapporte fehlen können.</param>
    internal static List<WsprReport> Parse(string json, out int rows)
    {
        rows = 0;
        var all = new List<WsprReport>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var row in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                rows++;
                string call = Text(row[1]);
                if (!Printable.IsMatch(call)) continue;
                var utc = DateTime.ParseExact(row[0].GetString()!, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                all.Add(new WsprReport(utc, call, Grid(row[2]), Grid(row[3]), Number(row[4]), (int)Number(row[5]), (int)Number(row[6]), (int)Number(row[7])));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or ArgumentNullException or OverflowException)
        {
            throw new FormatException(ex.Message, ex);
        }
        return all.GroupBy(r => (r.Utc, r.Call)).Select(g => g.MaxBy(r => r.Snr)!)
            .OrderByDescending(r => r.Utc).ThenByDescending(r => r.Path(out var km, out _) ? km : -1).ThenBy(r => r.Call, StringComparer.Ordinal).ToList();
    }

    private static string Text(JsonElement e) => (e.GetString() ?? "").Trim().ToUpperInvariant();
    private static string Grid(JsonElement e) => Text(e) is var s && ShortwaveInfo.LocatorToLatLon(s, out _, out _) ? s[..4] + s[4..].ToLowerInvariant() : "";
    // Große Ganzzahlen liefert der Dienst je nach Einstellung als Text
    private static long Number(JsonElement e) => e.ValueKind == JsonValueKind.String ? long.Parse(e.GetString()!, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : e.GetInt64();
}

/// <summary>
/// Wann nach einer eigenen Sendung abgefragt wird. Die Empfänger werten erst nach dem Takt aus und melden nach und nach,
/// deshalb dreimal mit wachsendem Abstand und danach nicht mehr. Reine Daten, ohne Oberfläche prüfbar.
/// </summary>
internal sealed class WsprReportPlan
{
    private static readonly double[] MinutesAfterEnd = [2, 5, 10];
    private readonly List<DateTimeOffset> due = [];

    internal DateTimeOffset? Next => due.Count > 0 ? due[0] : null;
    internal void Clear() => due.Clear();

    internal void Sent(DateTimeOffset end)
    {
        // Bei Sendungen dicht hintereinander bleibt der nächste Termin stehen, sonst käme nie eine Abfrage
        if (due.Count > 1) due.RemoveRange(1, due.Count - 1);
        foreach (double m in MinutesAfterEnd) due.Add(end.AddMinutes(m));
        due.Sort();
    }

    /// <summary>true = jetzt abfragen. Mehrere verpasste Termine ergeben eine Abfrage.</summary>
    internal bool Take(DateTimeOffset now) => due.RemoveAll(d => d <= now) > 0;
}
