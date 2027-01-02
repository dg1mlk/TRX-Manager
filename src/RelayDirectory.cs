// Relaisliste von 12db.de: welche FM-Relais auf einer Frequenz senden und wo sie stehen.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>Ein Relais. Lat/Lon: Mitte des Locators, null = Standort nicht als Koordinate bekannt.</summary>
    internal sealed record Relay(string Call, string Place, double? Lat, double? Lon)
    {
        /// <summary>Entfernung und Richtung vom eigenen Locator; false = einer der Standorte fehlt.</summary>
        internal bool Path(out double km, out double deg)
        {
            km = deg = 0;
            if (Lat is not { } lat || Lon is not { } lon || !ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out double la, out double lo)) return false;
            ShortwaveInfo.DistanceBearing(la, lo, lat, lon, out km, out deg);
            return true;
        }
    }

    /// <summary>
    /// Abfrage bei 12db.de (Nutzungsbedingungen gelesen am 2027-01-02: ohne Schlüssel, Antworten bis zu einer Stunde aufheben und mit ETag erneuern,
    /// höchstens 120 Abfragen je Minute und 600 je Stunde, sichtbarer Hinweis „Relaisdaten bereitgestellt von 12db.de“, die ganze Liste darf nicht
    /// mitgeliefert werden). Übertragen wird nur die Frequenz, nie Rufzeichen oder Standort; die Entfernung rechnet das Programm selbst.
    /// </summary>
    internal sealed class RelayDirectory
    {
        internal const string Address = "https://www.12db.de/api/v1/relaisverzeichnis";
        internal static readonly TimeSpan Fresh = TimeSpan.FromHours(1), Retry = TimeSpan.FromMinutes(5);
        internal const double ToleranceKhz = 3;
        private const int PageSize = 50, MaxPages = 4;    // mehr als 200 Treffer gibt die Schnittstelle nicht heraus

        private sealed class Entry
        {
            public IReadOnlyList<Relay>? Relays;
            public string?[] Tags = [];
            public string[] Pages = [];
            public DateTime Loaded, NextTry;
            public bool Loading;
        }

        private readonly Dictionary<long, Entry> entries = [];
        private readonly HttpClient http;

        internal RelayDirectory(HttpMessageHandler? handler = null)
        {
            http = handler is null ? new HttpClient() : new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(15);
            http.MaxResponseContentBufferSize = 2 << 20;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TRX-Manager/" + AppInfo.Version);
        }

        private static long Key(long hz) => (hz + 500) / 1000;    // auf 1 kHz, damit kleines Nachstimmen nicht neu fragt

        /// <summary>Relais auf dieser Frequenz; null = (noch) nicht bekannt.</summary>
        internal IReadOnlyList<Relay>? On(long hz, DateTime now) =>
            entries.TryGetValue(Key(hz), out var e) && now - e.Loaded < Fresh ? e.Relays : null;

        /// <summary>Die letzte Abfrage schlug fehl.</summary>
        internal bool Failed(long hz, DateTime now) => On(hz, now) == null && entries.TryGetValue(Key(hz), out var e) && !e.Loading && e.NextTry > now;

        /// <summary>Fragt ab, wenn für die Frequenz nichts Aktuelles da ist. true = es gibt etwas Neues oder einen neuen Fehler.</summary>
        internal async Task<bool> Load(long hz, DateTime now)
        {
            if (On(hz, now) != null) return false;
            long key = Key(hz);
            if (!entries.TryGetValue(key, out var e)) entries[key] = e = new Entry();
            if (e.Loading || now < e.NextTry) return false;
            e.Loading = true;
            try
            {
                var relays = new List<Relay>();
                var tags = new List<string?>();
                var pages = new List<string>();
                int count = 1;
                for (int page = 1; page <= count && page <= MaxPages; page++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, Query(key, page));
                    bool known = page <= e.Pages.Length && e.Tags[page - 1] != null;
                    if (known && EntityTagHeaderValue.TryParse(e.Tags[page - 1], out var tag)) request.Headers.IfNoneMatch.Add(tag);
                    using var answer = await http.SendAsync(request);
                    string text;
                    if (answer.StatusCode == HttpStatusCode.NotModified && known) text = e.Pages[page - 1];
                    else
                    {
                        if (answer.StatusCode == HttpStatusCode.TooManyRequests) e.NextTry = now + Later(answer.Headers.RetryAfter?.Delta);
                        answer.EnsureSuccessStatusCode();
                        text = await answer.Content.ReadAsStringAsync();
                    }
                    relays.AddRange(Parse(text, key / 1000.0, out count));
                    pages.Add(text);
                    tags.Add(answer.Headers.ETag?.ToString() ?? (known ? e.Tags[page - 1] : null));
                }
                (e.Relays, e.Pages, e.Tags, e.Loaded) = (relays.DistinctBy(r => r.Call).ToList(), [.. pages], [.. tags], now);
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or FormatException)
            {
                if (e.NextTry < now + Retry) e.NextTry = now + Retry;
                return true;
            }
            finally { e.Loading = false; }
        }

        private static TimeSpan Later(TimeSpan? wanted) => wanted is { } w && w > Retry ? (w < Fresh ? w : Fresh) : Retry;

        internal static Uri Query(long khz, int page) => new(Address + "?frequenz=" + (khz / 1000.0).ToString("0.000", CultureInfo.InvariantCulture)
            + "&toleranz_khz=" + ToleranceKhz.ToString(CultureInfo.InvariantCulture) + "&betriebsart=FM&pro_seite=" + PageSize + (page > 1 ? "&seite=" + page : ""));

        /// <summary>FM-Relais, die auf mhz senden (die Abfrage findet auch Eingaben). Abgeschaltete fehlen.</summary>
        /// <exception cref="FormatException">Die Antwort hat nicht das erwartete Format.</exception>
        internal static List<Relay> Parse(string json, double mhz, out int pages)
        {
            var found = new List<Relay>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                pages = doc.RootElement.TryGetProperty("seiten", out var p) && p.TryGetInt32(out int n) ? n : 1;
                foreach (var r in doc.RootElement.GetProperty("relais").EnumerateArray())
                {
                    string call = Text(r, "rufzeichen").ToUpperInvariant();
                    if (call.Length is < 3 or > 12 || !call.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/') || Text(r, "status") == "ausser_betrieb") continue;
                    if (!r.GetProperty("kanaele").EnumerateArray().Any(k => Number(k, "ausgabe_mhz") is { } f && Math.Abs(f - mhz) * 1000 <= ToleranceKhz + .01
                        && !(k.TryGetProperty("ausser_betrieb", out var off) && off.ValueKind == JsonValueKind.True)
                        && k.GetProperty("betriebsarten").EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && m.GetString() == "FM"))) continue;
                    string place = Text(r, "ort_kurz");
                    if (place.Length == 0) place = Text(r, "ort");
                    double? lat = Number(r, "lat"), lon = Number(r, "lon");
                    if (!(lat is >= -90 and <= 90 && lon is >= -180 and <= 180)) lat = lon = null;
                    found.Add(new Relay(call, Clean(place), lat, lon));
                }
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { throw new FormatException(ex.Message, ex); }
            return found;
        }

        private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        private static double? Number(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : null;
        internal static string Clean(string s) => new string([.. s.Where(c => !char.IsControl(c)).Take(60)]).Trim();
    }

    /// <summary>
    /// Sicher gehörte Relais je Frequenz, damit sie beim nächsten Mal gleich erscheinen. Gespeichert werden nur Frequenz, Rufzeichen, Ort und Tag,
    /// für alle Fenster gemeinsam.
    /// </summary>
    internal sealed class HeardRelays(string file)
    {
        private const int Keep = 300;
        internal static string DefaultFile => AppPaths.DataFile("relais-gehoert.txt");

        internal (Relay Relay, DateTime Day)? On(long hz)
        {
            foreach (string line in Lines().Reverse())
                if (Read(line) is { } r && Math.Abs(r.Khz - hz / 1000.0) <= RelayDirectory.ToleranceKhz) return (r.Relay, r.Day);
            return null;
        }

        internal void Remember(long hz, Relay relay, DateTime day)
        {
            long khz = (hz + 500) / 1000;
            string N(double? v) => v?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
            string line = string.Join(';', khz.ToString(CultureInfo.InvariantCulture), relay.Call, relay.Place.Replace(';', ','), N(relay.Lat), N(relay.Lon), day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            try
            {
                SafeFile.Exclusive(file, () =>
                {
                    var rest = Lines().Where(l => Read(l) is { } r && r.Khz != khz).ToList();
                    rest.Add(line);
                    SafeFile.WriteAllLines(file, rest.Skip(Math.Max(0, rest.Count - Keep)));
                    return true;
                });
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex) || ex is TimeoutException) { } // nur Komfort
        }

        private string[] Lines()
        {
            try { return SafeFile.ReadLinesOrEmpty(file); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return []; }
        }

        private static (long Khz, Relay Relay, DateTime Day)? Read(string line)
        {
            var p = line.Split(';');
            if (p.Length != 6 || !long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out long khz) || p[1].Length == 0
                || !DateTime.TryParseExact(p[5], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return null;
            double? N(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
            return (khz, new Relay(p[1], p[2], N(p[3]), N(p[4])), day);
        }
    }
}
