// ADIF (Amateur Data Interchange Format, .adi): Kontakte lesen und schreiben, Bänder, Betriebsarten.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Logbook;

/// <summary>
/// Ein Kontakt als ADIF-Felder (Namen in Großbuchstaben). Unbekannte Felder aus eingelesenen Dateien bleiben erhalten.
/// Zeiten immer UTC, Dezimalzahlen mit Punkt.
/// </summary>
internal sealed class QsoRecord
{
    /// <summary>Eigene Felder des Programms; sie stehen nur im Logbuch, nicht in ausgegebenen Dateien.</summary>
    internal const string IdField = "APP_TRXMANAGER_ID", ExportedField = "APP_TRXMANAGER_EXPORTED";

    internal readonly Dictionary<string, string> Fields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Feldinhalt, "" wenn es fehlt. Leer setzen entfernt das Feld.</summary>
    internal string this[string field]
    {
        get => Fields.TryGetValue(field, out var v) ? v : "";
        set { if (string.IsNullOrWhiteSpace(value)) Fields.Remove(field); else Fields[field] = value.Trim(); }
    }

    internal QsoRecord Clone()
    {
        var copy = new QsoRecord();
        foreach (var (k, v) in Fields) copy.Fields[k] = v;
        return copy;
    }

    internal string Id { get => this[IdField]; set => this[IdField] = value; }
    internal bool Exported => this[ExportedField].Length > 0;
    internal string Call { get => this["CALL"]; set => this["CALL"] = value.ToUpperInvariant(); }

    internal DateTime? Start
    {
        get => Time("QSO_DATE", "TIME_ON");
        set { this["QSO_DATE"] = value?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? ""; this["TIME_ON"] = value?.ToString("HHmmss", CultureInfo.InvariantCulture) ?? ""; }
    }

    internal DateTime? End
    {
        get => Time("QSO_DATE_OFF", "TIME_OFF");
        set { this["QSO_DATE_OFF"] = value?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? ""; this["TIME_OFF"] = value?.ToString("HHmmss", CultureInfo.InvariantCulture) ?? ""; }
    }

    private DateTime? Time(string date, string time)
        => DateTime.TryParseExact(this[date] + this[time].PadRight(6, '0'), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;

    /// <summary>Sendefrequenz in Hz, 0 = unbekannt. Setzt auch das Band.</summary>
    internal long FrequencyHz
    {
        get => decimal.TryParse(this["FREQ"], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var mhz) && mhz < 1_000_000 ? (long)(mhz * 1_000_000) : 0;
        set
        {
            this["FREQ"] = value > 0 ? (value / 1_000_000m).ToString("0.000###", CultureInfo.InvariantCulture) : "";
            if (value > 0) Band = Adif.BandOf(value);
        }
    }

    internal string Band { get => this["BAND"].ToLowerInvariant(); set => this["BAND"] = value; }

    /// <summary>Betriebsart, wie man sie nennt: Unterart, wenn vorhanden (FT4, PSK31, USB), sonst die Hauptart.</summary>
    internal string Mode
    {
        get => (this["SUBMODE"] is { Length: > 0 } sub ? sub : this["MODE"]).ToUpperInvariant();
        set { var (mode, sub) = Adif.ModeFields(value); this["MODE"] = mode; this["SUBMODE"] = sub; }
    }

    /// <summary>Derselbe Kontakt? Rufzeichen, Band und Betriebsart gleich, Beginn höchstens zehn Minuten auseinander.</summary>
    internal bool SameContact(QsoRecord other) => string.Equals(Call, other.Call, StringComparison.OrdinalIgnoreCase) && Band == other.Band && Mode == other.Mode
        && Start is { } a && other.Start is { } b && (a - b).Duration() <= TimeSpan.FromMinutes(10);
}

internal static class Adif
{
    /// <summary>Betriebsarten zur Auswahl.</summary>
    internal static readonly string[] Modes = ["SSB", "LSB", "USB", "CW", "FM", "AM", "RTTY", "PSK31", "MFSK16", "MFSK32", "MFSK64", "OLIVIA", "FT8", "FT4", "JS8", "SSTV", "C4FM", "DSTAR"];

    // Bandgrenzen in kHz nach der ADIF-Aufzählung „Band“
    private static readonly (string Name, double From, double To)[] Bands =
    [
        ("2190m", 135.7, 137.8), ("630m", 472, 479), ("560m", 501, 504), ("160m", 1800, 2000), ("80m", 3500, 4000), ("60m", 5060, 5450), ("40m", 7000, 7300),
        ("30m", 10100, 10150), ("20m", 14000, 14350), ("17m", 18068, 18168), ("15m", 21000, 21450), ("12m", 24890, 24990), ("10m", 28000, 29700),
        ("6m", 50000, 54000), ("4m", 70000, 71000), ("2m", 144000, 148000), ("1.25m", 222000, 225000), ("70cm", 420000, 450000), ("33cm", 902000, 928000),
        ("23cm", 1240000, 1300000), ("13cm", 2300000, 2450000), ("9cm", 3300000, 3500000), ("6cm", 5650000, 5925000), ("3cm", 10000000, 10500000)
    ];

    internal static string BandOf(long hz)
    {
        foreach (var b in Bands) if (hz >= b.From * 1000 && hz <= b.To * 1000) return b.Name;
        return "";
    }

    /// <summary>ADIF trennt Hauptart und Unterart, z. B. FT4 = MFSK/FT4.</summary>
    internal static (string Mode, string Submode) ModeFields(string mode) => mode.Trim().ToUpperInvariant() switch
    {
        "FT4" => ("MFSK", "FT4"),
        "JS8" => ("MFSK", "JS8"),
        "PSK31" => ("PSK", "PSK31"),
        "MFSK16" or "MFSK32" or "MFSK64" => ("MFSK", mode.Trim().ToUpperInvariant()),
        var olivia when olivia.StartsWith("OLIVIA ", StringComparison.Ordinal) => ("OLIVIA", olivia),
        "LSB" => ("SSB", "LSB"),
        "USB" => ("SSB", "USB"),
        "C4FM" => ("DIGITALVOICE", "C4FM"),
        "DSTAR" => ("DIGITALVOICE", "DSTAR"),
        var other => (other, "")
    };

    /// <summary>Vorschlag für die Betriebsart eines Eintrags aus der Anzeige des Geräts („CW-U“, „RTTY-LSB“, …); "" bei Datenmodus.</summary>
    internal static string FromRigMode(string rigMode) => rigMode switch
    {
        "LSB" or "USB" or "C4FM" => rigMode,
        "DV" => "DSTAR",
        _ => new[] { "CW", "FM", "AM", "RTTY" }.FirstOrDefault(m => rigMode == m || rigMode.StartsWith(m + "-", StringComparison.Ordinal)) ?? ""
    };

    // ---------------------------------------------------------------- Lesen

    /// <summary>Bytes einer Datei als Text: UTF-8, sonst Latin-1 (ältere Programme).</summary>
    internal static string Decode(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    /// <summary>
    /// Alle Kontakte einer ADI-Datei. damaged = Stellen, die sich nicht lesen ließen; der Rest wird trotzdem übernommen.
    /// </summary>
    internal static List<QsoRecord> Parse(string text, out int damaged)
    {
        damaged = 0;
        var result = new List<QsoRecord>();
        int pos = 0;
        // Ein Kopf beginnt mit freiem Text und endet mit <EOH>. Ohne Kopf ist das erste Zeichen „<“.
        if (text.TrimStart() is { Length: > 0 } t && t[0] != '<')
        {
            int end = text.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
            if (end < 0) { damaged++; return result; }
            pos = end + 5;
        }
        var record = new QsoRecord();
        while ((pos = text.IndexOf('<', pos)) >= 0)
        {
            int close = text.IndexOf('>', pos);
            if (close < 0) { damaged++; break; }
            string tag = text[(pos + 1)..close];
            int next = close + 1;
            if (tag.Equals("eoh", StringComparison.OrdinalIgnoreCase)) record = new QsoRecord();
            else if (tag.Equals("eor", StringComparison.OrdinalIgnoreCase))
            {
                if (record.Band.Length == 0 && record.FrequencyHz > 0) record.Band = BandOf(record.FrequencyHz); // das Band darf fehlen, wenn die Frequenz dasteht
                if (record.Fields.Count > 0) result.Add(record);
                record = new QsoRecord();
            }
            else
            {
                var parts = tag.Split(':');
                if (parts.Length is < 2 or > 3 || parts[0].Trim().Length == 0 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length > text.Length - next)
                {
                    damaged++;
                    pos++; // nach dem nächsten „<“ weitersuchen
                    continue;
                }
                length = ValueLength(text, next, length);
                record[parts[0].Trim().ToUpperInvariant()] = text.Substring(next, length);
                next += length;
            }
            pos = next;
        }
        if (record.Fields.Count > 0) damaged++; // letzter Kontakt ohne Ende: Datei abgeschnitten
        return result;
    }

    /// <summary>Manche Programme zählen Zeichen, manche Bytes. Richtig ist die Länge, nach der das nächste Feld folgt.</summary>
    private static int ValueLength(string text, int start, int length)
    {
        if (FieldEnds(text, start + length)) return length;
        int bytes = 0, chars = 0;
        while (chars < length && bytes < length)
        {
            int step = char.IsHighSurrogate(text[start + chars]) && start + chars + 1 < text.Length ? 2 : 1;
            bytes += Encoding.UTF8.GetByteCount(text.AsSpan(start + chars, step));
            chars += step;
        }
        return bytes == length && FieldEnds(text, start + chars) ? chars : length;
    }

    private static bool FieldEnds(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        return at >= text.Length || text[at] == '<';
    }

    // ---------------------------------------------------------------- Schreiben

    private static readonly string[] Order =
        ["CALL", "QSO_DATE", "TIME_ON", "QSO_DATE_OFF", "TIME_OFF", "BAND", "FREQ", "MODE", "SUBMODE", "RST_SENT", "RST_RCVD", "GRIDSQUARE", "NAME", "QTH", "TX_PWR", "STATION_CALLSIGN", "MY_GRIDSQUARE", "MY_RIG", "COMMENT"];

    /// <summary>Inhalt einer ADI-Datei. forOthers: ohne eigene Programmfelder und nur mit ASCII-Zeichen, wie es ADIF verlangt.</summary>
    internal static string Format(IEnumerable<QsoRecord> records, bool forOthers)
    {
        var s = new StringBuilder("TRX-Manager Logbuch\r\n");
        void Field(string name, string value)
        {
            if (forOthers) value = Ascii(value);
            s.Append('<').Append(name).Append(':').Append(value.Length).Append('>').Append(value).Append(' ');
        }
        Field("ADIF_VER", "3.1.5");
        Field("PROGRAMID", "TRX-Manager");
        Field("PROGRAMVERSION", AppInfo.Version);
        s.Append("<EOH>\r\n\r\n");
        foreach (var r in records)
        {
            foreach (var (name, value) in r.Fields.OrderBy(f => Array.IndexOf(Order, f.Key.ToUpperInvariant()) is >= 0 and var i ? i : Order.Length).ThenBy(f => f.Key, StringComparer.Ordinal))
                if (!forOthers || name != QsoRecord.IdField && name != QsoRecord.ExportedField) Field(name, value);
            s.Append("<EOR>\r\n");
        }
        return s.ToString();
    }

    /// <summary>Umlaute umschreiben, Akzente weglassen, übrige Sonderzeichen als „?“.</summary>
    internal static string Ascii(string value)
    {
        if (value.All(c => c < 127)) return value;
        var s = new StringBuilder();
        foreach (char c in value.Normalize(NormalizationForm.FormC))
            switch (c)
            {
                case 'ä': s.Append("ae"); break;
                case 'ö': s.Append("oe"); break;
                case 'ü': s.Append("ue"); break;
                case 'Ä': s.Append("Ae"); break;
                case 'Ö': s.Append("Oe"); break;
                case 'Ü': s.Append("Ue"); break;
                case 'ß': s.Append("ss"); break;
                default:
                    if (c < 127) { s.Append(c); break; }
                    char plain = char.IsSurrogate(c) ? '?' : c.ToString().Normalize(NormalizationForm.FormD)[0];
                    s.Append(plain < 127 ? plain : '?');
                    break;
            }
        return s.ToString();
    }
}
