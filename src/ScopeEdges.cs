#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Frequenzbereich des Geräts mit eigenen festen Scope-Grenzen und die Menünummer der Grenze, die das Programm dort benutzt.</summary>
    public sealed record ScopeEdgeRange(string Key, long LowHz, long HighHz);

    /// <summary>
    /// Feste Grenzen des Band-Scopes (FIX) beim IC-7110. Das Gerät hat je Frequenzbereich vier Nummern; das Programm ändert nur No.4
    /// (1A 05 0209, 0213 … 0273), No.1 bis 3 gehören dem Nutzer. Geschrieben wird nur nach Klick und rücksetzbar (RigProfile.MenuSwitches,
    /// Entscheidung DG1MLK 2027-01-02). Quellen: CI-V Reference Guide S. 13, 14, 26, 33 und Advanced Manual S. 2-4 (höchstens 1 MHz).
    /// </summary>
    public static class ScopeEdges
    {
        public const int Number = 4;
        public const long MaxWidth = 1000000;
        private const int FirstMenu = 206, RangeCount = 17;

        private static readonly Lazy<ScopeEdgeRange[]> ic7110 = new(() => Enumerable.Range(0, RangeCount)
            .Select(i => (FirstMenu + 4 * i + Number - 1).ToString("0000", CultureInfo.InvariantCulture))
            .Select(key => Span(key, RigMenuCatalog.For("IC-7110").Find(key)!.Path.Split('>').Last(), '-')).ToArray());

        private static readonly Lazy<MenuSwitch[]> switches = new(() => ic7110.Value.Select(r =>
        {
            var factory = Span(r.Key, RigMenuHelp.For("IC-7110")[r.Key].Default.Replace("MHz", ""), '–');
            return new MenuSwitch(r.Key, Raw(factory.LowHz, factory.HighHz));
        }).ToArray());

        /// <summary>Bereiche des Geräts; leer, wenn das Programm dort keine Grenzen setzt.</summary>
        public static IReadOnlyList<ScopeEdgeRange> For(RigProfile rig) { return rig is IcomProfile { IsIc7110: true } ? ic7110.Value : Array.Empty<ScopeEdgeRange>(); }

        /// <summary>Freigegebene Menüpunkte mit Werkswert aus der Beschreibung (Advanced Manual).</summary>
        internal static IReadOnlyList<MenuSwitch> Switches { get { return switches.Value; } }

        public static ScopeEdgeRange? At(RigProfile rig, long hz) { return For(rig).FirstOrDefault(r => hz >= r.LowHz && hz <= r.HighHz); }

        private static ScopeEdgeRange Span(string key, string text, char dash)
        {
            var p = text.Split(dash).Select(x => (long)(decimal.Parse(x.Trim(), CultureInfo.InvariantCulture) * 1000000)).ToArray();
            return new ScopeEdgeRange(key, p[0], p[1]);
        }

        /// <summary>Beide Grenzen wie im Menü: je 4 Byte BCD ab der 100-Hz-Stelle, niedrigste zuerst.</summary>
        public static string Raw(long lowHz, long highHz) { return Hex(lowHz) + Hex(highHz); }

        private static string Hex(long hz) { return Convert.ToHexString(Bcd.FrequencyToBcd(hz), 1, 4); }

        /// <summary>null = kein gültiges Paar.</summary>
        public static (long LowHz, long HighHz)? Parse(string raw)
        {
            if (raw.Length != 16 || !raw.All(char.IsAsciiDigit)) return null;
            var b = Convert.FromHexString("00" + raw.Substring(0, 8) + "00" + raw.Substring(8));
            return (Bcd.BcdToFrequency(b, 0, 5), Bcd.BcdToFrequency(b, 5, 5));
        }

        /// <summary>Volle kHz, im Bereich, untere Grenze zuerst, höchstens 1 MHz.</summary>
        public static bool Valid(ScopeEdgeRange range, long lowHz, long highHz)
        {
            return lowHz % 1000 == 0 && highHz % 1000 == 0 && lowHz < highHz && highHz - lowHz <= MaxWidth && lowHz >= range.LowHz && highHz <= range.HighHz;
        }

        internal static bool Valid(RigProfile rig, string key, string raw)
        {
            return For(rig).FirstOrDefault(r => r.Key == key) is { } range && Parse(raw) is { } e && Valid(range, e.LowHz, e.HighHz);
        }

        /// <summary>Ausschnitt dieser Breite um die Frequenz, auf runde Grenzen gelegt und im Bereich gehalten.</summary>
        public static (long LowHz, long HighHz) Around(ScopeEdgeRange range, long hz, long width)
        {
            width = Math.Min(width, range.HighHz - range.LowHz);
            long step = Math.Max(1000, width / 10000 * 1000);
            long low = (long)Math.Round((hz - width / 2.0) / step) * step;
            low = Math.Max(range.LowHz, Math.Min(range.HighHz - width, low));
            return (low, low + width);
        }
    }

    /// <summary>
    /// Nummer der festen Grenze (1–3), die vor dem ersten Umschalten auf No.4 gewählt war, je Gerät und Bereich. So zeigt „FIX“ danach wieder die eigenen Grenzen.
    /// Zeilen: Gerät, Menünummer, Nummer.
    /// </summary>
    public sealed class ScopeEdgeNumbers(string? file, string rig)
    {
        private readonly object gate = new();
        private Dictionary<string, int>? numbers;

        private Dictionary<string, int> Mine { get { return numbers ??= Read().Where(p => p[0] == rig).GroupBy(p => p[1]).ToDictionary(g => g.Key, g => int.Parse(g.First()[2], CultureInfo.InvariantCulture)); } }

        public int? Get(string key) { lock (gate) return Mine.TryGetValue(key, out int n) ? n : null; }

        public void Set(string key, int? number)
        {
            lock (gate)
            {
                if (number == null ? !Mine.Remove(key) : false) return;
                if (number != null) Mine[key] = number.Value;
                if (file == null) return;
                try
                {
                    SafeFile.WriteAllLines(file, Read().Where(p => p[0] != rig).Concat(Mine.Select(m => new[] { rig, m.Key, m.Value.ToString(CultureInfo.InvariantCulture) }))
                        .Select(p => string.Join('\t', p)).ToArray());
                }
                catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // dann gilt es nur bis zum Programmende
            }
        }

        private List<string[]> Read()
        {
            try { return file != null && File.Exists(file) ? File.ReadAllLines(file).Select(l => l.Split('\t')).Where(p => p.Length == 3 && p[2] is "1" or "2" or "3").ToList() : []; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return []; }
        }
    }
}
