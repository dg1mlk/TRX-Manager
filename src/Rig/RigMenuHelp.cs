#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Kurze Beschreibung und Werkseinstellung je Menüpunkt, aus src\Data\menues\{Geräte-Id}.hilfe.txt (eingebettet).
    /// Nur aus Handbüchern belegte Angaben; fehlt eine, bleibt sie leer und die Anzeige sagt „nicht belegt“.
    /// Texte auf Deutsch und Englisch, die übrigen Sprachen zeigen Englisch.
    /// </summary>
    public sealed class RigMenuHelp
    {
        public string Default = "", German = "", English = "";
        public string Text { get { return L.Code == "de" ? German : English; } }

        private static readonly Dictionary<string, Dictionary<string, RigMenuHelp>> cache = new Dictionary<string, Dictionary<string, RigMenuHelp>>(StringComparer.Ordinal);

        public static Dictionary<string, RigMenuHelp> For(string rigId)
        {
            lock (cache)
            {
                if (cache.TryGetValue(rigId, out var c)) return c;
                using (var s = typeof(RigMenuHelp).Assembly.GetManifestResourceStream("Ft991aBackup.menues." + rigId + ".hilfe.txt"))
                    c = s == null ? new Dictionary<string, RigMenuHelp>() : Parse(new StreamReader(s, Encoding.UTF8).ReadToEnd());
                return cache[rigId] = c;
            }
        }

        public static Dictionary<string, RigMenuHelp> Parse(string text)
        {
            var c = new Dictionary<string, RigMenuHelp>(StringComparer.Ordinal);
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split('¦');
                if (p.Length != 4) throw new FormatException("Menühilfe, falsche Spaltenzahl: " + line);
                foreach (var key in p[0].Split(',')) c.Add(key, new RigMenuHelp { Default = p[1], German = p[2], English = p[3] });
            }
            return c;
        }

        /// <summary>Weicht der Klartextwert von der Werkseinstellung ab? null = nicht vergleichbar (Wert oder Werkseinstellung unbekannt).</summary>
        public bool? Differs(RigMenuItem? item, string value)
        {
            if (item == null || Default.Length == 0 || Default[0] == '–' || value.Length == 0) return null;
            string a = Plain(value), b = Plain(Default);
            // Pegel: Das Gerät liefert 0–255, umgerechnet kann die letzte Stelle um eins neben der Anzeige am Gerät liegen
            if ((item.Kind == "prozent" || item.Kind == "skala100") && int.TryParse(a.TrimEnd(' ', '%'), out int x) && int.TryParse(b.TrimEnd(' ', '%'), out int y)) return Math.Abs(x - y) > 1;
            return a != b;
        }

        private static string Plain(string s) { return s.Replace(',', '.').TrimStart('+'); }
    }
}
