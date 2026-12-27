using System;
using System.IO;

namespace Ft991aBackup
{
    /// <summary>
    /// Ordner des Programms: Einstellungen in %AppData%\TRX-Manager, Sicherungen in Dokumente\TRX-Manager.
    /// Bis Version 0.0.10 hießen beide „FT991A-Backup“ (Programmname „FT-991A Manager“). Beim ersten Zugriff werden
    /// fehlende Dateien aus dem alten Ordner einmalig herüberkopiert; der alte Ordner bleibt als Reserve liegen.
    /// </summary>
    public static class AppPaths
    {
        public const string Folder = "TRX-Manager";
        public const string OldFolder = "FT991A-Backup";
        private const string Marker = ".uebernommen-aus-FT991A-Backup";
        private static readonly object gate = new object();
        private static string data, docs;

        /// <summary>%AppData%\TRX-Manager (Einstellungen, Bandstapel, WLAN-Zugang …).</summary>
        public static string Data
        {
            get { lock (gate) return data ?? (data = Migrate(Environment.SpecialFolder.ApplicationData)); }
        }

        /// <summary>Dokumente\TRX-Manager (Sicherungsdateien).</summary>
        public static string Documents
        {
            get { lock (gate) return docs ?? (docs = Migrate(Environment.SpecialFolder.MyDocuments)); }
        }

        public static string DataFile(string name) { return Path.Combine(Data, name); }

        private static string Migrate(Environment.SpecialFolder root)
        {
            string baseDir = Environment.GetFolderPath(root);
            string neu = Path.Combine(baseDir, Folder), alt = Path.Combine(baseDir, OldFolder);
            try
            {
                if (Directory.Exists(alt) && !File.Exists(Path.Combine(neu, Marker)))
                {
                    CopyMissing(alt, neu);
                    File.WriteAllText(Path.Combine(neu, Marker), "Dateien aus " + alt + " übernommen am " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                }
            }
            catch { } // Übernahme ist Komfort; ohne sie startet das Programm mit Standardwerten
            return neu;
        }

        /// <summary>Alles aus src nach dst kopieren, was dort noch nicht liegt (vorhandene Dateien bleiben unberührt).</summary>
        private static void CopyMissing(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
            {
                string target = Path.Combine(dst, Path.GetFileName(f));
                if (!File.Exists(target)) File.Copy(f, target);
            }
            foreach (var d in Directory.GetDirectories(src)) CopyMissing(d, Path.Combine(dst, Path.GetFileName(d)));
        }
    }
}
