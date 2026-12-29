#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Inhalt von settings.txt als Daten – ohne Oberfläche. Zeilen (unverändertes Format, ältere Versionen lesen nur die ersten):
    /// 0 Port, 1 Baud, 2 Stoppbits, 3 Design, 4 Display-Farbe, 5 Favoriten (Komma), 6 S-Meter-Ansicht, 7 Wasserfall aus (1/0),
    /// 8 Scope-Modus, 9 Scope-Zeitbasis, 10 Gerät, 11 CI-V-Adresse (hex, leer = Standard),
    /// 12 Protokoll aufgeklappt (1; zugeklappt = Zeile fehlt).
    /// Fehlende oder ungültige Werte bleiben null bzw. „nicht vorhanden“, damit die Oberfläche ihre Vorgaben behält.
    /// </summary>
    public sealed class AppSettings
    {
        /// <summary>Datei hatte die drei Verbindungszeilen (Port, Baud, Stoppbits).</summary>
        public bool HasConnection;
        public string Port = "";
        public string Baud = "4800";
        public string Stop = "1";
        public string Theme = "radio";
        public int? DisplayColor;
        /// <summary>null = Zeile fehlt oder ist leer (Favoriten der Oberfläche bleiben).</summary>
        public List<string>? Favorites;
        public int? MeterStyle;
        public bool WaterfallOff;
        public int? ScopeMode;
        public int? ScopeTimeBase;
        /// <summary>Zeilen 11/12 (Gerät, CI-V-Adresse); werden wie gelesen zurückgeschrieben, wenn die Oberfläche nichts anderes setzt.</summary>
        public string[] RigLines = new string[0];
        /// <summary>Protokoll unten aufgeklappt.</summary>
        public bool LogOpen;

        private static int? Int(string[] l, int i)
        {
            int v;
            return l.Length > i && int.TryParse(l[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
        }

        public static AppSettings Parse(string[] l)
        {
            var s = new AppSettings();
            if (l.Length >= 3) { s.HasConnection = true; s.Port = l[0]; s.Baud = l[1]; s.Stop = l[2]; }
            if (l.Length >= 4 && l[3].Length > 0) s.Theme = l[3];
            s.DisplayColor = Int(l, 4);
            if (l.Length >= 6 && l[5].Length > 0) s.Favorites = l[5].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            s.MeterStyle = Int(l, 6);
            s.WaterfallOff = l.Length >= 8 && l[7] == "1";
            s.ScopeMode = Int(l, 8);
            s.ScopeTimeBase = Int(l, 9);
            s.RigLines = l.Skip(10).Take(2).ToArray();
            s.LogOpen = l.Length >= 13 && l[12] == "1";
            return s;
        }

        /// <summary>Zeilen in derselben Reihenfolge und Schreibweise wie bisher.</summary>
        public string[] ToLines()
        {
            return new[]
            {
                Port, Baud, Stop, Theme,
                (DisplayColor ?? 0).ToString(CultureInfo.InvariantCulture),
                string.Join(",", Favorites ?? new List<string>()),
                (MeterStyle ?? 0).ToString(CultureInfo.InvariantCulture),
                WaterfallOff ? "1" : "0",
                (ScopeMode ?? 0).ToString(CultureInfo.InvariantCulture),
                (ScopeTimeBase ?? 0).ToString(CultureInfo.InvariantCulture)
            }.Concat(RigLines).Concat(LogOpen ? Enumerable.Repeat("", Math.Max(0, 2 - RigLines.Length)).Append("1") : Enumerable.Empty<string>()).ToArray();
        }
    }
}
