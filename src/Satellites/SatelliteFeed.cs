#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Ft991aBackup.Satellites
{
    /// <summary>Empfangsmeldungen der letzten 24 Stunden: wie oft gehört, wie oft nicht, wie oft nur Telemetrie.</summary>
    internal readonly record struct Heard(int Yes, int No, int Telemetry)
    {
        internal int Asked => Yes + No;
    }

    /// <summary>
    /// Bahndaten und Empfangsmeldungen von AMSAT, für alle Fenster gemeinsam gespeichert. AMSAT erneuert die Bahndaten zweimal am Tag und bittet,
    /// sie nicht öfter und nicht zur vollen Stunde zu holen; die Meldungen kommen höchstens jede halbe Stunde. Geladen wird nur auf Anforderung der Seite.
    /// </summary>
    internal sealed class SatelliteFeed
    {
        internal const string OrbitUrl = "https://orbdata.amsat.org/gpdata/AMSAT-GeneralPerturbations.json";
        internal const string HeardUrl = "https://status.amsat.org/api/v1/summary.php?hours=24";
        internal static readonly TimeSpan OrbitAge = TimeSpan.FromHours(12), HeardAge = TimeSpan.FromMinutes(30), Retry = TimeSpan.FromMinutes(15);
        /// <summary>Auf Knopfdruck nicht öfter als so; AMSAT hat vorher nichts Neues.</summary>
        private static readonly TimeSpan OrbitManual = TimeSpan.FromHours(2), HeardManual = TimeSpan.FromMinutes(5);

        private readonly string orbitFile, heardFile;
        private readonly HttpClient http;
        private DateTime orbitRetry, heardRetry;
        private bool loading;

        internal IReadOnlyDictionary<int, OrbitElements> Orbits { get; private set; } = new Dictionary<int, OrbitElements>();
        internal IReadOnlyDictionary<string, Heard> Reports { get; private set; } = new Dictionary<string, Heard>();
        /// <summary>Wann zuletzt geladen (UTC); MinValue = noch nie.</summary>
        internal DateTime OrbitTime { get; private set; }
        internal DateTime HeardTime { get; private set; }
        /// <summary>Der letzte Versuch, die Bahndaten zu laden, schlug fehl.</summary>
        internal bool Failed { get; private set; }

        internal SatelliteFeed(string folder, HttpMessageHandler? handler = null)
        {
            (orbitFile, heardFile) = (Path.Combine(folder, "satelliten-bahndaten.json"), Path.Combine(folder, "satelliten-gehoert.json"));
            http = handler is null ? new HttpClient() : new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(20);
            http.MaxResponseContentBufferSize = 4 << 20;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TRX-Manager/" + AppInfo.Version);
        }

        /// <summary>Gespeicherten Stand übernehmen, wenn ihn ein anderes Fenster oder ein früherer Lauf erneuert hat.</summary>
        internal bool ReadCache()
        {
            bool news = false;
            if (Stamp(orbitFile) is var o && o > OrbitTime && Text(orbitFile) is { } a && ParseOrbits(a) is { Count: > 0 } orbits) { (Orbits, OrbitTime) = (orbits, o); news = true; }
            if (Stamp(heardFile) is var h && h > HeardTime && Text(heardFile) is { } b && ParseReports(b) is { } reports) { (Reports, HeardTime) = (reports, h); news = true; }
            return news;
        }

        /// <summary>Muss geladen werden? Ohne Bahndaten sofort, sonst nicht rund um die volle Stunde.</summary>
        internal static bool Due(DateTime last, TimeSpan age, DateTime now) =>
            last == DateTime.MinValue || last > now.AddHours(1) || now - last >= age && now.Minute is >= 5 and < 58;

        /// <summary>Lädt, was alt ist. true = es gibt etwas Neues oder eine neue Fehlermeldung.</summary>
        internal async Task<bool> RefreshAsync(DateTime now, bool manual)
        {
            if (loading) return false;
            loading = true;
            try
            {
                bool news = ReadCache();
                if (manual ? now - OrbitTime >= OrbitManual : now >= orbitRetry && Due(OrbitTime, OrbitAge, now))
                {
                    bool good = await Fetch(OrbitUrl, orbitFile, t => ParseOrbits(t).Count > 0);
                    if (!good) orbitRetry = now + Retry;
                    news |= good || !Failed;
                    Failed = !good;
                }
                if (manual ? now - HeardTime >= HeardManual : now >= heardRetry && now - HeardTime >= HeardAge)
                    if (await Fetch(HeardUrl, heardFile, t => ParseReports(t) != null)) news = true; else heardRetry = now + Retry;
                return ReadCache() | news;
            }
            finally { loading = false; }
        }

        private async Task<bool> Fetch(string url, string file, Func<string, bool> usable)
        {
            try
            {
                string text = await http.GetStringAsync(url);
                if (!usable(text)) return false;
                SafeFile.WriteAllText(file, text, new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException || SafeFile.IsFileError(ex)) { return false; }
        }

        private static DateTime Stamp(string file)
        {
            try { return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return DateTime.MinValue; }
        }

        private static string? Text(string file)
        {
            try { return File.ReadAllText(file); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return null; }
        }

        /// <summary>Für Bildschirmfotos und Selbsttest.</summary>
        internal void Use(IEnumerable<OrbitElements> orbits, IReadOnlyDictionary<string, Heard> reports, DateTime time) =>
            (Orbits, Reports, OrbitTime, HeardTime) = (orbits.ToDictionary(e => e.Norad), reports, time, time);

        /// <summary>Bahndaten der Satelliten aus unserer Liste; unlesbare Einträge fehlen einfach.</summary>
        internal static Dictionary<int, OrbitElements> ParseOrbits(string json)
        {
            var found = new Dictionary<int, OrbitElements>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return found;
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    double N(string key) => Number(e, key);
                    double id = N("NORAD_CAT_ID");
                    if (!(id is > 0 and < int.MaxValue) || !SatelliteList.ByNorad.TryGetValue((int)id, out var sat)) continue;
                    if (!DateTime.TryParse(String(e, "EPOCH"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var epoch)) continue;
                    var el = new OrbitElements(sat.Name, sat.Norad, epoch, N("MEAN_MOTION"), N("ECCENTRICITY"), N("INCLINATION"), N("RA_OF_ASC_NODE"), N("ARG_OF_PERICENTER"), N("MEAN_ANOMALY"), N("BSTAR"));
                    if (Sgp4.Supported(el) && (!found.TryGetValue(sat.Norad, out var old) || old.Epoch < epoch)) found[sat.Norad] = el;
                }
            }
            catch (JsonException) { }
            return found;
        }

        /// <summary>Meldungen je Bezeichnung („SO-50_[FM]“); null = Antwort nicht lesbar.</summary>
        internal static Dictionary<string, Heard>? ParseReports(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
                var found = new Dictionary<string, Heard>();
                foreach (var e in data.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    string name = String(e, "name");
                    double count = Number(e, "report_count");
                    if (name.Length == 0 || !(count is > 0 and < 1e6)) continue;
                    found.TryGetValue(name, out var h);
                    int n = (int)count;
                    found[name] = String(e, "report") switch
                    {
                        "Heard" or "Crew Active" => h with { Yes = h.Yes + n },
                        "Not Heard" => h with { No = h.No + n },
                        "Telemetry Only" => h with { Telemetry = h.Telemetry + n },
                        _ => h
                    };
                }
                return found;
            }
            catch (JsonException) { return null; }
        }

        private static string String(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        /// <summary>Zahl oder Zahl in Anführungszeichen (Space-Track liefert Text); NaN = fehlt.</summary>
        private static double Number(JsonElement e, string key) =>
            !e.TryGetProperty(key, out var v) ? double.NaN
            : v.ValueKind == JsonValueKind.Number ? v.GetDouble()
            : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;
    }
}
