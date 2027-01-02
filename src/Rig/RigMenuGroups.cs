#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>Gruppe von Menüpunkten: deutscher Name (Schlüssel der Übersetzung) und die Nummern darin.</summary>
    public sealed class RigMenuGroup
    {
        private readonly HashSet<int> numbers;
        public readonly string Name;

        public RigMenuGroup(string name, IEnumerable<int> numbers) { Name = name; this.numbers = new HashSet<int>(numbers); }

        public bool Contains(string key) { return int.TryParse(key, out int n) && numbers.Contains(n); }
    }

    /// <summary>Aufteilung der Menüpunkte je Gerät aus src\Data\menues\gruppen.txt (eingebettet).</summary>
    public static class RigMenuGroups
    {
        private static readonly Lazy<Dictionary<string, List<RigMenuGroup>>> all = new(Load);

        /// <summary>Gruppen in der Reihenfolge der Tabs; leer, wenn das Gerät keine hat.</summary>
        public static IReadOnlyList<RigMenuGroup> For(string rigId) { return all.Value.TryGetValue(rigId, out var g) ? g : new List<RigMenuGroup>(); }

        private static Dictionary<string, List<RigMenuGroup>> Load()
        {
            using var s = typeof(RigMenuGroups).Assembly.GetManifestResourceStream("Ft991aBackup.menues.gruppen.txt") ?? throw new InvalidOperationException("gruppen.txt fehlt");
            return Parse(new StreamReader(s, Encoding.UTF8).ReadToEnd());
        }

        public static Dictionary<string, List<RigMenuGroup>> Parse(string text)
        {
            var result = new Dictionary<string, List<RigMenuGroup>>(StringComparer.Ordinal);
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split('¦');
                if (p.Length != 3) throw new FormatException("Menügruppen, falsche Spaltenzahl: " + line);
                if (!result.TryGetValue(p[0], out var groups)) result[p[0]] = groups = new List<RigMenuGroup>();
                groups.Add(new RigMenuGroup(p[1], p[2].Split(',').SelectMany(Range)));
            }
            return result;
        }

        /// <summary>„12-22“ oder „40“.</summary>
        private static IEnumerable<int> Range(string part)
        {
            var ends = part.Split('-').Select(int.Parse).ToArray();
            return Enumerable.Range(ends[0], ends[^1] - ends[0] + 1);
        }
    }
}
