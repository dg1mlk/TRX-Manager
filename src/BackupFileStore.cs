#nullable enable
using System;
using System.IO;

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

        public BackupData Load(string path) { return BackupData.Load(path); }

        public void Save(BackupData data, string path) { data.Save(path); }

        /// <summary>
        /// Vorab-Sicherung vor dem Schreiben speichern und den Pfad liefern: „vor-Schreiben_JJJJ-MM-TT_HHmmss.json“ (FT-991A)
        /// bzw. „vor-Schreiben_&lt;Gerät&gt;_…“ (<paramref name="rigName"/> gesetzt).
        /// </summary>
        public string SaveSafetyCopy(BackupData data, string? rigName)
        {
            string dir = Path.Combine(Folder, "Automatisch");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            string safety = Path.Combine(dir, "vor-Schreiben_" + (rigName != null ? rigName + "_" : "") + stamp + ".json");
            Save(data, safety);
            return safety;
        }
    }
}
