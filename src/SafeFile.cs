using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Dateien sicher schreiben: erst vollständig in eine temporäre Datei im selben Ordner, dann die vorhandene Datei ersetzen.
    /// Bricht das Schreiben ab (voller Datenträger, Absturz), bleibt die bisherige Fassung unverändert erhalten.
    /// Mehrere Programmfenster dürfen gleichzeitig schreiben: Die Zwischendatei gehört immer nur einem Schreibvorgang;
    /// wer eine gemeinsame Datei liest, ändert und zurückschreibt, tut das innerhalb von <see cref="Exclusive"/>.
    /// </summary>
    public static class SafeFile
    {
        private const int Attempts = 20, PauseMs = 25;

        public static void WriteAllText(string path, string text, Encoding encoding) { Write(path, text, encoding, true); }

        /// <summary>Wie <see cref="WriteAllText"/>, aber eine vorhandene Datei bleibt unberührt. false = es gibt sie schon, nichts geschrieben.</summary>
        public static bool TryWriteNew(string path, string text, Encoding encoding) { return Write(path, text, encoding, false); }

        private static bool Write(string path, string text, Encoding encoding, bool replace)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = full + "." + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var w = new StreamWriter(fs, encoding))
                {
                    w.Write(text);
                    w.Flush();
                    fs.Flush(true); // wirklich auf den Datenträger
                }
                // nacheinander ersetzen (Windows lässt sonst eigene Zwischendateien liegen); ein anderes Fenster liest die Datei vielleicht gerade
                bool written = Exclusive(full, () => Retry(() =>
                {
                    if (!File.Exists(full)) File.Move(tmp, full); // ersetzt nie
                    else if (replace) File.Replace(tmp, full, null);
                    else return false;
                    return true;
                }));
                if (!written) File.Delete(tmp);
                return written;
            }
            catch
            {
                try { File.Delete(tmp); } catch (Exception ex) when (IsFileError(ex)) { }
                throw;
            }
        }

        public static void WriteAllLines(string path, IEnumerable<string> lines)
        {
            WriteAllText(path, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
        }

        /// <summary>Alle Zeilen; leer, wenn die Datei fehlt. Wartet kurz, falls ein anderes Fenster sie gerade ersetzt.</summary>
        public static string[] ReadLinesOrEmpty(string path)
        {
            return Retry(() => File.Exists(path) ? File.ReadAllLines(path) : new string[0]);
        }

        /// <summary>
        /// Einstellungen mit festen Zeilen speichern, die sich mehrere Fenster teilen: Nur Zeilen, die dieses Fenster gegenüber
        /// <paramref name="baseline"/> geändert hat, werden ersetzt; die übrigen bleiben, wie sie in der Datei stehen.
        /// </summary>
        public static void MergeLines(string path, string[] baseline, string[] own)
        {
            Exclusive(path, () =>
            {
                var disk = ReadLinesOrEmpty(path);
                var merged = own.Select((v, i) => i < disk.Length && baseline != null && i < baseline.Length && baseline[i] == v ? disk[i] : v).ToArray();
                if (!merged.SequenceEqual(disk)) WriteAllLines(path, merged);
                return true;
            });
        }

        /// <summary>Lesen–Ändern–Schreiben einer gemeinsamen Datei, während kein anderes Fenster dasselbe tut.</summary>
        public static T Exclusive<T>(string path, Func<T> work)
        {
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToLowerInvariant())), 0, 12);
            using (var m = new Mutex(false, @"Local\TRX-Manager-" + id))
            {
                bool mine;
                try { mine = m.WaitOne(5000); }
                catch (AbandonedMutexException) { mine = true; } // das andere Fenster ist abgestürzt; die Datei selbst ist immer vollständig
                if (!mine) throw new IOException(L.F("{0} ist gerade durch ein anderes Fenster belegt.", Path.GetFileName(path)));
                try { return work(); }
                finally { m.ReleaseMutex(); }
            }
        }

        /// <summary>
        /// Beschädigte Datei vor dem Überschreiben beiseitelegen: „name-beschaedigt-JJJJMMTT-HHmmss-fff.ext“ daneben. Nur innerhalb von
        /// <see cref="Exclusive"/> aufrufen. Eine leere Datei enthält nichts, was sich retten ließe.
        /// </summary>
        public static void KeepDamaged(string path)
        {
            if (new FileInfo(path).Length == 0) return;
            File.Copy(path, Path.ChangeExtension(path, null) + "-beschaedigt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + Path.GetExtension(path));
        }

        public static bool IsFileError(Exception ex) { return ex is IOException || ex is UnauthorizedAccessException; }

        private static T Retry<T>(Func<T> work)
        {
            for (int i = 1; ; i++)
            {
                try { return work(); }
                catch (Exception ex) when (IsFileError(ex) && !(ex is DirectoryNotFoundException) && i < Attempts) { Thread.Sleep(PauseMs); }
            }
        }
    }
}
