// Land und Ortszeit einer Station aus Rufzeichen und Locator. Daten: src\Data\laender.txt, src\Data\zeitzonen.txt (erzeugt mit build\laender-daten.py).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ft991aBackup;

/// <summary>Land eines Rufzeichens. Iso = "-", wenn keine Zeitzone bekannt ist.</summary>
internal sealed record Country(string[] Names, string Iso)
{
    internal string Name => Names[Math.Max(0, Array.IndexOf(L.Codes, L.Code))];
    /// <summary>Code der Flagge, leer = keine. Iso gilt für die Ortszeit und passt bei Organisationen nicht zur Flagge.</summary>
    internal string FlagCode => Names[1] switch
    {
        "United Nations (New York)" => "UN",
        "Order of Malta" or "ITU (Geneva)" => "",
        _ => Iso == "-" ? "" : Iso
    };
}

/// <summary>Was sich nicht sicher bestimmen lässt, bleibt null: nichts raten.</summary>
internal static class Countries
{
    private sealed record Zone(TimeZoneInfo Info, (double Lat, double Lon)[] Places);

    private const RegexOptions Plain = RegexOptions.CultureInvariant;
    private static readonly Regex Call = new("^(?=.*[A-Z])[A-Z0-9]{1,3}[0-9][A-Z0-9]{0,4}[A-Z]$", Plain), Extra = new("-[0-9]{1,2}$", Plain);
    /// <summary>Zusätze ohne Bedeutung für das Land.</summary>
    private static readonly HashSet<string> Ignored = ["QRP", "QRPP", "LH", "LGT", "KIWI", "SDR", "RX"];
    private static readonly Lazy<(Dictionary<string, Country> Prefixes, Dictionary<string, Country> Calls)> table = new(LoadCountries);
    private static readonly Lazy<Dictionary<string, List<Zone>>> zones = new(LoadZones);

    private static IEnumerable<string[]> Rows(string name)
    {
        using var stream = typeof(Countries).Assembly.GetManifestResourceStream("Ft991aBackup." + name) ?? throw new InvalidOperationException(name);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line) if (line.Length > 0 && line[0] != '#') yield return line.Split('¦');
    }

    private static (Dictionary<string, Country>, Dictionary<string, Country>) LoadCountries()
    {
        Dictionary<string, Country> prefixes = [], calls = [];
        foreach (var c in Rows("laender.txt"))
        {
            var country = new Country(c[..5], c[5]);
            foreach (var p in c[6].Split(' ', StringSplitOptions.RemoveEmptyEntries)) prefixes[p] = country;
            foreach (var p in c[7].Split(' ', StringSplitOptions.RemoveEmptyEntries)) calls[p] = country;
        }
        return (prefixes, calls);
    }

    private static Dictionary<string, List<Zone>> LoadZones()
    {
        var all = new Dictionary<string, List<Zone>>();
        var missing = new HashSet<string>();
        foreach (var c in Rows("zeitzonen.txt"))
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(c[1], out var info) && !TimeZoneInfo.TryFindSystemTimeZoneById(c[2], out info))
            {
                missing.Add(c[0]); // unbekannte Zone: im ganzen Land lieber keine Zeit
                continue;
            }
            var places = c.Length < 4 ? [] : c[3].Split(' ').Select(p => p.Split(',')).Select(p => (double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[1], CultureInfo.InvariantCulture))).ToArray();
            if (!all.TryGetValue(c[0], out var list)) all[c[0]] = list = [];
            list.Add(new Zone(info, places));
        }
        foreach (var iso in missing) all.Remove(iso);
        return all;
    }

    /// <summary>Land zu einem Rufzeichen, auch EA8/DL1ABC, DL1ABC/P oder VK2ABC-20. null = kein gültiges Rufzeichen, auf See oder unbekannt.</summary>
    internal static Country? Of(string call)
    {
        call = Extra.Replace(call.Trim().ToUpperInvariant(), "");
        if (table.Value.Calls.TryGetValue(call, out var known)) return known;
        var parts = call.Split('/');
        if (parts.Contains("MM") || parts.Contains("AM")) return null;
        string? main = parts.Where(p => Call.IsMatch(p)).MaxBy(p => p.Length);
        if (main is null) return null;
        // Ein zweiter Teil wie EA8 nennt das Land, in dem gefunkt wird; einzelne Zeichen und Ziffern (/P, /M, /3) nicht
        var abroad = parts.Where(p => p != main && p.Length > 1 && !Ignored.Contains(p) && !p.All(char.IsAsciiDigit)).ToArray();
        if (abroad.Length > 1) return null;
        if (abroad.Length == 1) return ByPrefix(abroad[0]);
        return table.Value.Calls.TryGetValue(main, out known) ? known : ByPrefix(main);
    }

    private static Country? ByPrefix(string call)
    {
        for (int n = call.Length; n > 0; n--) if (table.Value.Prefixes.TryGetValue(call[..n], out var country)) return country;
        return null;
    }

    /// <summary>
    /// Ortszeit am Locator im angegebenen Land, mit Sommerzeit. In Ländern mit mehreren Zonen gilt die des nächsten bekannten Orts;
    /// sure = false nahe einer Zonengrenze. null = nicht bestimmbar.
    /// </summary>
    internal static DateTime? LocalTime(Country? country, string locator, DateTime utc, out bool sure)
    {
        sure = true;
        if (country is null || !zones.Value.TryGetValue(country.Iso, out var list) || list.Count == 0) return null;
        bool located = ShortwaveInfo.LocatorToLatLon(locator, out var lat, out var lon);
        var zone = list[0].Info;
        if (list.Count > 1)
        {
            if (!located) return null;
            var near = list.Select(z => (z.Info, Km: z.Places.Min(p => Km(lat, lon, p.Lat, p.Lon)))).OrderBy(z => z.Km).ToArray();
            zone = near[0].Info;
            var offset = zone.GetUtcOffset(utc);
            // Ein 4-stelliger Locator reicht rund 100 km weit, ein 6-stelliger wenige km; dazu Reserve für den Verlauf der Grenze zwischen den Orten
            double reserve = locator.Length < 6 ? 260 : 50;
            sure = near.All(z => z.Info.GetUtcOffset(utc) == offset || z.Km - near[0].Km > reserve);
        }
        // Locator weit weg vom Land des Rufzeichens (Station im Ausland oder falscher Locator): keine Zeit statt einer falschen
        if (located && Math.Abs(Math.IEEERemainder(zone.GetUtcOffset(utc).TotalHours - lon / 15, 24)) > 3.6) return null;
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    /// <summary>Ortszeit als Text: „21:02“, „ca. 21:02“ nahe einer Zonengrenze, „08:02 (+1)“ am nächsten Tag, sonst leer.</summary>
    internal static string LocalTimeText(Country? country, string locator, DateTime utc)
    {
        if (LocalTime(country, locator, utc, out bool sure) is not { } local) return "";
        int days = (local.Date - utc.Date).Days;
        string text = local.ToString("HH:mm", CultureInfo.InvariantCulture) + (days > 0 ? " (+1)" : days < 0 ? " (-1)" : "");
        return sure ? text : L.F("ca. {0}", text);
    }

    private static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        ShortwaveInfo.DistanceBearing(lat1, lon1, lat2, lon2, out var km, out _);
        return km;
    }
}
