using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Kurze Erklärung und Werkseinstellung je Menüpunkt des FT-991A, aus src\Data\menu-hilfe.txt.
    /// Texte gibt es auf Deutsch und Englisch; die übrigen Sprachen zeigen den englischen Text.
    /// </summary>
    public static class MenuHelp
    {
        private static Dictionary<string, string[]> table;

        /// <summary>Ganze Erklärung zum Menüpunkt (Nummer „001“ … „153“) in der eingestellten Sprache; leer, wenn keine vorhanden.</summary>
        public static string Get(string number) { return Raw(number, L.Code == "de" ? 0 : 1); }

        /// <summary>Erste Zeile der Erklärung: was der Menüpunkt bewirkt.</summary>
        public static string Short(string number) { return Get(number).Split('\n')[0]; }

        /// <summary>Werkseinstellung aus der Erklärung; leer, wenn dort keine steht.</summary>
        public static string Factory(string number) { return Regex.Match(Get(number), @"(?:Werkseinstellung|Default) ([^\n]+)").Groups[1].Value; }

        /// <summary>Roher Text einer Sprache (0 = Deutsch, 1 = Englisch), für den Selbsttest.</summary>
        public static string Raw(string number, int lang)
        {
            string[] row;
            return number != null && Table().TryGetValue(number, out row) && lang >= 0 && lang < row.Length ? row[lang] : "";
        }

        private static Dictionary<string, string[]> Table()
        {
            if (table != null) return table;
            var t = new Dictionary<string, string[]>(StringComparer.Ordinal);
            try
            {
                using (var s = typeof(MenuHelp).Assembly.GetManifestResourceStream("Ft991aBackup.menu-hilfe.txt"))
                    if (s != null)
                        using (var r = new StreamReader(s, Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                if (line.Length == 0 || line[0] == '#') continue;
                                var cols = line.Split('¦');
                                if (cols.Length < 3) continue;
                                t[cols[0].Trim()] = new[] { cols[1].Replace("\\n", "\n").Trim(), cols[2].Replace("\\n", "\n").Trim() };
                            }
                        }
            }
            catch { }
            table = t;
            return t;
        }
    }
}
