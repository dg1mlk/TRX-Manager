#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ft991aBackup
{
    /// <summary>
    /// Zuletzt gelesene Speicherkanäle eines gespeicherten Geräts, für die Liste im Live-Betrieb nach dem Programmstart.
    /// Bewusst keine Sicherung: ohne Rohdaten und nie in den Tabellen, damit ein alter Stand weder gespeichert noch ins Gerät
    /// geschrieben oder übertragen werden kann. Die Datei gehört zum Gerät und nicht zum Fenster (Entscheidung DG1MLK 2026-12-29).
    /// </summary>
    public sealed class LastChannels
    {
        private const string FormatName = "TRX-Manager-Kanalstand";
        /// <summary>Eigene Kennung, damit die Datei nicht als Sicherung durchgeht.</summary>
        public string Format { get; set; } = FormatName;
        public string RadioId { get; set; } = "";
        /// <summary>Zeitpunkt des Lesens (ISO, Ortszeit).</summary>
        public string Read { get; set; } = "";
        /// <summary>Kanäle, auf deren Abfrage das Gerät nicht geantwortet hat.</summary>
        public int Missing { get; set; }
        /// <summary>Gruppen (IC-705, IC-7110), in denen schon einmal etwas stand: „Schnell lesen“ fragt nur diese ab. Ältere Dateien nennen sie nicht.</summary>
        public List<int> Groups { get; set; } = new List<int>();
        /// <summary>Nach „Schnell lesen“: Zeitpunkt des letzten vollständigen Lesens, sonst leer.</summary>
        public string FullRead { get; set; } = "";
        public List<MemItem> Channels { get; set; } = new List<MemItem>();

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { IncludeFields = true, IgnoreReadOnlyProperties = true, WriteIndented = true };

        public static string FileFor(string stationId)
        {
            return AppPaths.DataFile("kanaele-" + string.Concat(stationId.Split(Path.GetInvalidFileNameChars())) + ".json");
        }

        /// <summary>Bekannte Gruppen 0–99 für „Schnell lesen“, aufsteigend.</summary>
        internal static List<int> GroupsOf(IEnumerable<MemItem> channels)
        {
            return channels.Select(m => m.Key.Split('-')).Where(p => p.Length == 2).Select(p => int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out int g) ? g : 100).Where(g => g <= 99).Distinct().OrderBy(g => g).ToList();
        }

        /// <summary>
        /// Aus frisch gelesenen Daten; null, wenn das Lesen der Kanäle abgebrochen wurde (dann gilt der frühere Stand weiter). Nach „Schnell lesen“ bleiben die
        /// Gruppen aus <paramref name="before"/> bekannt, auch wenn sie jetzt leer sind.
        /// </summary>
        public static LastChannels? From(BackupData data, RigProfile rig, LastChannels? before = null)
        {
            if (data.MemoriesIncomplete && (!data.QuickRead || before == null)) return null;
            int menusMissing = data.MenuGaps == null ? 0 : data.MenuGaps.Values.Count(g => g == MenuGap.NoAnswer); // NoAnswer zählt Menüs und Kanäle
            var d = new LastChannels
            {
                RadioId = rig.Id, Read = data.Created ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                Missing = Math.Max(0, data.NoAnswer - menusMissing), Channels = data.Memories.Select(MemItem.From).Where(m => m != null).ToList()
            };
            d.Groups = GroupsOf(d.Channels);
            if (!data.QuickRead) return d;
            d.Groups = d.Groups.Union(before!.Groups).OrderBy(g => g).ToList();
            d.FullRead = before.FullRead.Length > 0 ? before.FullRead : before.Read;
            return d;
        }

        /// <summary>Stand nach dem Zurückschreiben: vorher gelesene Kanäle, ersetzt durch die geschriebenen (gelöscht wird dabei nie).</summary>
        public static BackupData AfterWrite(BackupData before, BackupData written)
        {
            var keys = new HashSet<string>(written.Memories.Select(m => m.Channel));
            return new BackupData { RadioId = before.RadioId, Created = before.Created, Memories = before.Memories.Where(m => !keys.Contains(m.Channel)).Concat(written.Memories).ToList() };
        }

        public void Save(string path) { SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false)); }

        /// <summary>null, wenn nichts gemerkt ist, die Datei nicht lesbar ist oder zu einem anderen Modell gehört.</summary>
        public static LastChannels? Load(string path, RigProfile rig)
        {
            try
            {
                string text = string.Join("\n", SafeFile.ReadLinesOrEmpty(path));
                var d = text.Length == 0 ? null : JsonSerializer.Deserialize<LastChannels>(text, Options);
                if (d == null || d.Format != FormatName || d.RadioId != rig.Id || d.Channels == null) return null;
                d.Channels.RemoveAll(m => m == null || string.IsNullOrEmpty(m.Key) || m.FrequencyHz <= 0);
                foreach (var m in d.Channels) { m.Label ??= m.Key; m.Mode ??= ""; }
                d.FullRead ??= ""; d.Read ??= "";
                if (d.Groups == null || d.Groups.Count == 0) d.Groups = GroupsOf(d.Channels);
                return d;
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex) || ex is JsonException) { return null; }
        }

        internal static string Date(string iso) { return DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture) : "?"; }

        /// <summary>„Zuletzt gelesen am 29.12.2026, 19:30“, bei Lücken mit deren Zahl.</summary>
        public string Note
        {
            get
            {
                string when = Date(Read);
                if (FullRead.Length > 0 && Missing == 0) return L.F("Schnell gelesen am {0}", when);
                return Missing > 0 ? L.F("Zuletzt gelesen am {0}, {1} ohne Antwort", when, Missing) : L.F("Zuletzt gelesen am {0}", when);
            }
        }
    }
}
