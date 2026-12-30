// Referenzpegel des Band-Scopes automatisch nachführen (Wunsch DG1MLK 2026-12-30).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Stellt REF so nach, dass das Rauschen knapp über dem unteren Rand liegt. Verstellt wird der Wert am Gerät (Entscheidung DG1MLK 2026-12-30):
    /// Das Gerät schneidet alles unter dem Rand ab, bevor die Daten ins Programm kommen, in der Anzeige ließe sich das nicht zurückholen.
    /// Nur Rechnen, ohne Gerät und ohne Oberfläche. Werte in halben dB wie in LiveFunc „SREF“.
    /// </summary>
    internal sealed class ScopeReference
    {
        internal const int Min = -40, Max = 40;
        /// <summary>Lage des Rauschens auf der Skala 0–160: Ziel und Bereich, in dem nichts verstellt wird.</summary>
        internal const int Target = 24, Low = 14, High = 36;
        /// <summary>So lange wird das Rauschen vor jedem Schritt beobachtet.</summary>
        internal const double WatchSeconds = 1.5;
        /// <summary>Zeilen direkt nach einem Schritt sind noch mit dem alten Wert gemessen.</summary>
        internal const double SettleSeconds = 0.5;
        private const int LargestStep = 8, FewestLines = 5;

        private readonly List<int> floors = new();
        private double from = double.NegativeInfinity;
        private long low, high;

        /// <summary>Beobachtung neu beginnen (nach dem Senden, nach einem Schritt, bei geändertem Bereich).</summary>
        internal void Restart(double now) { floors.Clear(); from = now + SettleSeconds; }

        /// <summary>Rauschen einer Zeile: 20 % der Punkte liegen darunter. Signale, auch viele, heben das kaum an.</summary>
        internal static int Floor(byte[] data)
        {
            var count = new int[256];
            foreach (var b in data) count[b]++;
            int seen = 0, limit = data.Length / 5;
            for (int v = 0; v < 256; v++) if ((seen += count[v]) > limit) return v;
            return 0;
        }

        /// <summary>Neue Zeile. Ergebnis: neuer Wert für REF, null = nichts ändern.</summary>
        internal int? Next(ScopeLine line, int current, double now)
        {
            if (line.OutOfRange || line.Data is not { Length: > 20 } data) { Restart(now); return null; }
            long width = Math.Max(1, line.HighHz - line.LowHz);
            if (width != high - low || Math.Abs(line.LowHz - low) > width / 4) { (low, high) = (line.LowHz, line.HighHz); Restart(now); }
            if (now < from) return null;
            floors.Add(Floor(data));
            if (now - from < WatchSeconds || floors.Count < FewestLines) return null;
            floors.Sort();
            int floor = floors[floors.Count / 4]; // Sprechpausen zählen, nicht die lauten Augenblicke
            Restart(now);
            from = now; // ohne Schritt gleich weiter beobachten
            if (floor >= Low && floor <= High) return null;
            // Wie viele Punkte ein dB hoch ist, sagt das Gerät nicht: vorsichtig nähern statt ausrechnen
            int step = floor == 0 ? LargestStep : Math.Clamp((Target - floor) / 2, -LargestStep, LargestStep);
            int next = Math.Clamp(current + step, Min, Max);
            if (next == current) return null;
            Restart(now);
            return next;
        }
    }

    /// <summary>
    /// Schalter „Auto“ und der von Hand eingestellte REF je Gerät. Der Wert steht in einer Datei, damit nach einem Neustart nicht der automatische
    /// Wert für den eigenen gehalten wird. Eine Zeile je Gerät, Spalten mit Tabulator: Gerät, 1 = Automatik an, Wert von Hand in halben dB oder „-“.
    /// </summary>
    internal sealed class ScopeReferenceStore(string? file, string rig)
    {
        internal bool Auto { get; private set; } = true;
        /// <summary>Wert vor dem ersten Eingriff der Automatik; null = sie hat nichts verstellt.</summary>
        internal int? Manual { get; private set; }

        internal void Load()
        {
            foreach (var p in Read())
                if (p[0] == rig)
                {
                    Auto = p[1] != "0";
                    Manual = int.TryParse(p[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) && v is >= ScopeReference.Min and <= ScopeReference.Max ? v : null;
                }
        }

        internal void Save(bool auto, int? manual)
        {
            if (auto == Auto && manual == Manual) return;
            (Auto, Manual) = (auto, manual);
            if (file is null) return;
            try
            {
                var lines = Read().Where(p => p[0] != rig).Append([rig, auto ? "1" : "0", manual?.ToString(CultureInfo.InvariantCulture) ?? "-"]);
                SafeFile.WriteAllLines(file, lines.Select(p => string.Join('\t', p)).ToArray());
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // dann gilt es nur bis zum Programmende
        }

        private List<string[]> Read()
        {
            try { return file is not null && File.Exists(file) ? File.ReadAllLines(file).Select(l => l.Split('\t')).Where(p => p.Length == 3).ToList() : []; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return []; }
        }
    }
}
