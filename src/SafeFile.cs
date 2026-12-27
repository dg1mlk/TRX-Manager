using System.IO;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Dateien sicher schreiben: erst vollständig in eine temporäre Datei im selben Ordner, dann die vorhandene Datei ersetzen.
    /// Bricht das Schreiben ab (voller Datenträger, Absturz), bleibt die bisherige Fassung unverändert erhalten.
    /// </summary>
    public static class SafeFile
    {
        public static void WriteAllText(string path, string text, Encoding encoding)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = full + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new StreamWriter(fs, encoding))
            {
                w.Write(text);
                w.Flush();
                fs.Flush(true); // wirklich auf den Datenträger
            }
            if (File.Exists(full)) File.Replace(tmp, full, null);
            else File.Move(tmp, full);
        }

        public static void WriteAllLines(string path, System.Collections.Generic.IEnumerable<string> lines)
        {
            WriteAllText(path, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
        }
    }
}
