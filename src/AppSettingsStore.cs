#nullable enable
using System.IO;

namespace Ft991aBackup
{
    /// <summary>Lesen und Schreiben von settings.txt – nur Dateizugriff und Format, keine Oberfläche, kein Geräteprofil.</summary>
    public sealed class AppSettingsStore
    {
        private readonly string path;

        public AppSettingsStore(string path) { this.path = path; }

        /// <summary>null = Datei fehlt. E/A-Fehler werden weitergegeben (der Aufrufer entscheidet, ob er sie ignoriert).</summary>
        public AppSettings? Load()
        {
            if (!File.Exists(path)) return null;
            return AppSettings.Parse(File.ReadAllLines(path));
        }

        /// <summary>Sicher speichern (Zwischendatei, dann ersetzen).</summary>
        public void Save(AppSettings s)
        {
            SafeFile.WriteAllLines(path, s.ToLines());
        }
    }
}
