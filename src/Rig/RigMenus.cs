using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>Ein Menüpunkt des Geräts: Nummer, Menüpfad, Bezeichnung (wie im Gerät) und Deutung des Rohwerts.</summary>
    public sealed class RigMenuItem
    {
        public string Key, Path, Name, Kind, Args;

        /// <summary>„SET > Connectors > MOD Input > DATA MOD“</summary>
        public string FullName { get { return Path.Length > 0 ? Path + " > " + Name : Name; } }
    }

    /// <summary>
    /// Menüliste eines Geräts, aus src\Data\menues\{Geräte-Id}.txt (eingebettet). Ein neues Gerät braucht nur eine solche Datei;
    /// fehlen Datei und Begründung (<see cref="RigProfile.MenusUnavailableText"/>), schlägt der Selbsttest fehl.
    /// Spalten: Nummer ¦ Menüpfad ¦ Bezeichnung ¦ Art ¦ Angaben zur Art. Arten:
    ///   wahl      00=OFF|01=ON …            Auswahl
    ///   zahl      a;b;Stellen;Einheit;Vorsatz|10=HOLD …   Wert = a + b × Rohwert, dahinter feste Sonderwerte
    ///   prozent   Rohwert 0–255 = 0–100 %   skala100  Rohwert 0–255 = 1–100
    ///   text      Zeichen (Icom, hex)       zeichen   Zeichen (Kenwood)
    ///   tbw       Sendebandbreite, Angaben = untere Grenzen 100,200,…
    ///   roh       Bedeutung nicht belegt, nur Rohwert
    ///   datum, zeit, utc, farbe, kanten, position, hpflpf, split, civadr, alarm (Icom, siehe Decode)
    /// </summary>
    public sealed class RigMenuCatalog
    {
        private readonly Dictionary<string, RigMenuItem> items = new Dictionary<string, RigMenuItem>(StringComparer.Ordinal);

        public int Count { get { return items.Count; } }
        public IEnumerable<RigMenuItem> Items { get { return items.Values; } }

        public RigMenuItem Find(string key)
        {
            RigMenuItem i;
            return key != null && items.TryGetValue(key, out i) ? i : null;
        }

        private static readonly Dictionary<string, RigMenuCatalog> cache = new Dictionary<string, RigMenuCatalog>(StringComparer.Ordinal);

        /// <summary>Menüliste des Geräts; leer, wenn es keine gibt.</summary>
        public static RigMenuCatalog For(string rigId)
        {
            lock (cache)
            {
                RigMenuCatalog c;
                if (cache.TryGetValue(rigId, out c)) return c;
                using (var s = typeof(RigMenuCatalog).Assembly.GetManifestResourceStream("Ft991aBackup.menues." + rigId + ".txt"))
                    c = s == null ? new RigMenuCatalog() : Parse(new StreamReader(s, Encoding.UTF8).ReadToEnd());
                return cache[rigId] = c;
            }
        }

        public static RigMenuCatalog Parse(string text)
        {
            var c = new RigMenuCatalog();
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split('¦');
                if (p.Length != 5) throw new FormatException("Menüliste, falsche Spaltenzahl: " + line);
                c.items.Add(p[0], new RigMenuItem { Key = p[0], Path = p[1], Name = p[2], Kind = p[3], Args = p[4] });
            }
            return c;
        }

        // ------------------------------------------------------------ Klartext

        /// <summary>Rohwert (Icom: Datenbytes hex, Kenwood: Zeichen) als Klartext; leer, wenn er sich nicht deuten lässt.</summary>
        public static string Text(RigMenuItem item, string raw)
        {
            if (item == null || string.IsNullOrEmpty(raw)) return "";
            try { return Decode(item, raw) ?? ""; }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is OverflowException || ex is IndexOutOfRangeException) { return ""; }
        }

        private static string Decode(RigMenuItem item, string raw)
        {
            switch (item.Kind)
            {
                case "wahl": return Choice(item.Args.Split('|'), raw);
                case "zahl":
                    {
                        var parts = item.Args.Split('|');
                        string fix = Choice(parts.Skip(1), raw);
                        if (fix != null) return fix;
                        var a = parts[0].Split(';');
                        decimal from = decimal.Parse(a[0], CultureInfo.InvariantCulture), step = decimal.Parse(a[1], CultureInfo.InvariantCulture);
                        decimal v = from + step * Number(raw);
                        string s = v.ToString("F" + a[2], CultureInfo.CurrentCulture);
                        if (from < 0 && v > 0) s = "+" + s;
                        return (a.Length > 4 ? a[4] : "") + s + a[3];
                    }
                case "prozent": return Level(raw, 0, 100) + " %";
                case "skala100": return Level(raw, 1, 100);
                case "text": return Chars(raw);
                case "zeichen": return raw.Trim().Length > 0 ? "„" + raw.TrimEnd() + "“" : "–";
                case "datum": return raw.Length == 8 && Number(raw) > 0 ? raw.Substring(0, 4) + "-" + raw.Substring(4, 2) + "-" + raw.Substring(6, 2) : null;
                case "zeit": return (raw.Length == 4 || raw.Length == 6) && Number(raw) >= 0 ? string.Join(":", Pairs(raw)) : null;
                case "utc": return raw.Length == 6 && Number(raw) >= 0 ? (raw.EndsWith("01") ? "−" : "+") + raw.Substring(0, 2) + ":" + raw.Substring(2, 2) : null;
                case "civadr": return Number(raw) <= 255 ? Number(raw).ToString("X2") + "h" : null;
                case "farbe":
                    if (raw.Length != 12) return null;
                    return "R " + Number(raw.Substring(0, 4)) + "  G " + Number(raw.Substring(4, 4)) + "  B " + Number(raw.Substring(8, 4));
                case "kanten":
                    // je Grenze 4 Byte, beim IC-7300 (bis 74,8 MHz) 3 Byte
                    if (raw.Length != 16 && raw.Length != 12) return null;
                    return Edge(raw.Substring(0, raw.Length / 2)) + " – " + Edge(raw.Substring(raw.Length / 2)) + " MHz";
                case "hpflpf":
                    {
                        if (raw.Length != 4) return null;
                        int h = Number(raw.Substring(0, 2)), l = Number(raw.Substring(2, 2));
                        if (h > 20 || l < 5 || l > 25) return null;
                        return "HPF " + (h == 0 ? "Through" : h * 100 + " Hz") + ", LPF " + (l == 25 ? "Through" : l * 100 + " Hz");
                    }
                case "tbw":
                    {
                        if (raw.Length != 2) return null;
                        string[] low = item.Args.Split(',');
                        int[] high = { 2500, 2700, 2800, 2900 };
                        return low[raw[1] - '0'] + " – " + high[raw[0] - '0'] + " Hz"; // erste Ziffer: obere, zweite: untere Grenze
                    }
                case "split":
                    {
                        // 1 kHz/100 Hz, 100/10 kHz, 10/1 MHz, Richtung
                        if (raw.Length != 8 || Number(raw) < 0) return null;
                        int khz = (raw[4] - '0') * 10000 + (raw[5] - '0') * 1000 + (raw[2] - '0') * 100 + (raw[3] - '0') * 10 + (raw[0] - '0');
                        return (raw.EndsWith("01") ? "−" : "+") + (khz / 1000m).ToString("F3", CultureInfo.CurrentCulture) + " MHz";
                    }
                case "alarm": // Minuten mm.mmm
                    return raw.Length == 6 && Number(raw) >= 0 ? raw.Substring(0, 2) + "." + raw.Substring(2, 3) + "'" : null;
                case "position": return Position(raw);
                default: return null;
            }
        }

        private static string Choice(IEnumerable<string> pairs, string raw)
        {
            foreach (var p in pairs)
            {
                int eq = p.IndexOf('=');
                if (eq > 0 && p.Substring(0, eq) == raw) return p.Substring(eq + 1);
            }
            return null;
        }

        /// <summary>Nur Ziffern (BCD bzw. Kenwood) – sonst FormatException, also kein Klartext.</summary>
        private static int Number(string s) { return int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture); }

        private static string Level(string raw, int min, int max)
        {
            int n = Number(raw);
            if (n > 255) throw new FormatException();
            return ((int)Math.Round(min + n * (max - min) / 255.0, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
        }

        private static IEnumerable<string> Pairs(string raw)
        {
            for (int i = 0; i + 1 < raw.Length; i += 2) yield return raw.Substring(i, 2);
        }

        private static string Chars(string hex)
        {
            var b = IcomBackup.FromHex(hex);
            if (b == null) return null;
            string s = new string(b.Where(x => x != 0 && x != 0xFF).Select(x => x >= 0x20 && x < 0x7F ? (char)x : '?').ToArray()).TrimEnd();
            return s.Length > 0 ? "„" + s + "“" : "–";
        }

        /// <summary>3 oder 4 Byte BCD, niederwertige zuerst: 1 kHz/100 Hz, 100/10 kHz, 10/1 MHz, 1 GHz/100 MHz.</summary>
        private static string Edge(string h)
        {
            Number(h);
            string s = string.Concat(Pairs(h).Reverse()); // 0 1 2 3 4 5 6 0 = 100 Hz-Stellen
            return (Number(s) / 10000m).ToString("F3", CultureInfo.CurrentCulture);
        }

        /// <summary>Breite dd°mm.mmm (5 Byte), Länge ddd°mm.mmm (6 Byte), Höhe in 0,1 m (4 Byte, FF = keine).</summary>
        private static string Position(string r)
        {
            if (r.Length != 30) return null;
            if (r.All(c => c == 'F')) return "–";
            Number(r.Substring(0, 5)); Number(r.Substring(5, 5)); Number(r.Substring(10, 6)); Number(r.Substring(16, 6));
            string s = r.Substring(0, 2) + "°" + r.Substring(2, 2) + "." + r.Substring(4, 3) + "' " + (r[9] == '1' ? "N" : "S") + "  "
                     + r.Substring(11, 3) + "°" + r.Substring(14, 2) + "." + r.Substring(16, 3) + "' " + (r[21] == '1' ? "E" : "W");
            string alt = r.Substring(22);
            if (alt.All(c => c == 'F')) return s;
            return s + "  " + (alt[7] == '1' ? "−" : "") + (Number(alt.Substring(0, 6)) / 10m).ToString("F1", CultureInfo.CurrentCulture) + " m";
        }
    }
}
