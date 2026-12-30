#nullable enable
using System;
using System.IO;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Dateizugriff für Sicherungen: Laden (mit Prüfung), sicheres Speichern und automatische Vorab-Sicherungen
    /// (Dokumente\TRX-Manager\Automatisch). Format und Dateinamen wie bisher.
    /// </summary>
    public sealed class BackupFileStore
    {
        private readonly Func<string> folder;

        /// <param name="folder">Ordner für Sicherungen (Standard: Dokumente\TRX-Manager)</param>
        public BackupFileStore(Func<string> folder) { this.folder = folder; }

        public string Folder { get { return folder(); } }

        public BackupData Load(string path) { return ReadFile(path); }

        public void Save(BackupData data, string path) { WriteFile(data, path); }

        public void SaveCsv(BackupData data, string path) { WriteCsvFile(data, path); }

        /// <summary>
        /// Filter für den Öffnen-Dialog: zuerst nur Sicherungen dieses Geräts (am Dateinamen, auch „vor-Schreiben_…“), als zweite Auswahl alle.
        /// Der Name ist nur eine Vorauswahl, maßgeblich bleibt die Gerätekennung im Inhalt (<see cref="BackupData.RadioId"/>).
        /// </summary>
        public static string OpenFilter(RigProfile rig)
        {
            return L.F("{0}-Sicherungen", rig.Name) + "|" + NamePatterns(rig) + "|" + L.T("Alle Sicherungen") + "|*.json";
        }

        /// <summary>Dateinamen der Sicherungen eines Geräts, durch „;“ getrennt.</summary>
        public static string NamePatterns(RigProfile rig)
        {
            // Vorab-Sicherungen des FT-991A tragen keinen Gerätenamen: „vor-Schreiben_2026-…“
            if (rig.Protocol == RigProtocol.YaesuCat) return rig.Name + "*.json;" + rig.Name.Replace("-", "") + "*.json;vor-Schreiben_2*.json;vor-Schreiben_" + rig.Name + "*.json";
            return rig.Name + "*.json;vor-Schreiben_" + rig.Name + "*.json";
        }

        /// <summary>Gerätename zur Kennung in der Sicherung; ohne Kennung oder mit CAT-Kennung 0670: FT-991A.</summary>
        public static string RigNameOf(BackupData data)
        {
            if (string.IsNullOrWhiteSpace(data.RadioId) || data.RadioId == Ft991aBackup.Ft991a.Ft991aId) return RigProfiles.Ft991a.Name;
            var rig = RigProfiles.ById(data.RadioId);
            return rig != null ? rig.Name : data.RadioId;
        }

        /// <summary>Sicherung lesen und prüfen (UTF-8, Format und Inhalt wie bisher).</summary>
        public static BackupData ReadFile(string path) { return BackupData.FromJson(File.ReadAllText(path, Encoding.UTF8)); }

        /// <summary>Sicherung geschützt speichern (Zwischendatei im selben Ordner, dann ersetzen; UTF-8 ohne BOM).</summary>
        public static void WriteFile(BackupData data, string path)
        {
            data.RequireFullyRead(); // abgebrochenes Lesen nie als Sicherung ablegen
            SafeFile.WriteAllText(path, data.ToJson(), new UTF8Encoding(false));
        }

        /// <summary>Kanalliste als CSV (UTF-8 mit BOM für Excel).</summary>
        public static void WriteCsvFile(BackupData data, string path) { SafeFile.WriteAllText(path, data.MemoriesCsv(), new UTF8Encoding(true)); }

        /// <summary>
        /// Vorab-Sicherung vor dem Schreiben speichern und den Pfad liefern: „vor-Schreiben_JJJJ-MM-TT_HHmmss.json“ (FT-991A)
        /// bzw. „vor-Schreiben_&lt;Gerät&gt;_…“ (<paramref name="rigName"/> gesetzt).
        /// Eine vorhandene Sicherung wird nie ersetzt: Bei gleicher Sekunde folgt „_2“, „_3“ …
        /// </summary>
        public string SaveSafetyCopy(BackupData data, string? rigName) { return SaveSafetyCopy(data, rigName, DateTime.Now); }

        internal string SaveSafetyCopy(BackupData data, string? rigName, DateTime time)
        {
            data.RequireFullyRead(); // abgebrochenes Lesen nie als Sicherung ablegen
            string dir = Path.Combine(Folder, "Automatisch");
            Directory.CreateDirectory(dir);
            string name = Path.Combine(dir, "vor-Schreiben_" + (rigName != null ? rigName + "_" : "") + time.ToString("yyyy-MM-dd_HHmmss"));
            string json = data.ToJson(), safety = name + ".json";
            for (int n = 2; !SafeFile.TryWriteNew(safety, json, new UTF8Encoding(false)); n++) safety = name + "_" + n + ".json";
            return safety;
        }
    }
}
