#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Ein Funkgerät gehört immer nur einem Programmfenster. Jedes Fenster hält für sein Gerät offene Dateien im Ordner „sperren“:
    /// eine für den Eintrag der Geräteliste und eine für die Verbindung (WLAN-Adresse, COM-Port), falls dasselbe Gerät zweimal in der Liste steht.
    /// Windows schließt die Dateien, wenn das Programm endet – auch bei einem Absturz. Eine liegen gebliebene Datei sperrt nichts.
    /// </summary>
    public sealed class RadioLock
    {
        private const string MainKey = "hauptfenster", StationPrefix = "geraet-";
        private readonly string dir;
        private readonly Dictionary<string, FileStream?> held = new Dictionary<string, FileStream?>(); // null = Ordner nicht beschreibbar, dann ohne Sperre
        private FileStream? main;
        private bool isMain;

        public RadioLock(string dir) { this.dir = dir; }

        /// <summary>Sperren dieses Programmlaufs.</summary>
        public static readonly RadioLock Own = new RadioLock(AppPaths.DataFile("sperren"));

        /// <summary>Kennungen eines Geräts: Listeneintrag und, soweit bekannt, die Verbindung.</summary>
        private static List<string> Keys(Station s)
        {
            var k = new List<string> { StationPrefix + s.Id };
            if (s.UsesNetwork) { if (s.Net.Host.Trim().Length > 0) k.Add("wlan-" + s.Net.Host.Trim() + "-" + s.Net.ControlPort); }
            else if (s.Port.Length > 0) k.Add("port-" + s.Port);
            return k.Select(FileName).ToList();
        }

        private static string FileName(string key)
        {
            return new string(key.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '.' ? c : '_').ToArray());
        }

        private string PathOf(string key) { return Path.Combine(dir, key + ".lock"); }

        /// <summary>Erstes Fenster: Es benutzt die gemeinsamen Einstellungen. false = ein solches Fenster läuft schon.</summary>
        public bool TryClaimMain(int waitMs = 0)
        {
            if (!isMain) isMain = Open(MainKey, waitMs, out main);
            return isMain;
        }

        /// <summary>
        /// Gerät für dieses Fenster belegen; ein vorher belegtes wird dabei frei. false = ein anderes Fenster benutzt es, dann bleibt alles, wie es war.
        /// </summary>
        /// <param name="waitMs">So lange auf ein Fenster warten, das sich gerade beendet.</param>
        public bool TryClaim(Station s, int waitMs = 0)
        {
            var want = Keys(s);
            var added = new List<string>();
            foreach (var key in want.Where(k => !held.ContainsKey(k)))
            {
                if (!Open(key, waitMs, out var f))
                {
                    foreach (var a in added) { held[a]?.Dispose(); held.Remove(a); }
                    return false;
                }
                held[key] = f; added.Add(key);
            }
            foreach (var old in held.Keys.Except(want).ToList()) { held[old]?.Dispose(); held.Remove(old); }
            return true;
        }

        /// <summary>Alles freigeben, bevor ein Nachfolger gestartet wird (Neustart beim Gerätewechsel oder Sprachwechsel).</summary>
        public void ReleaseAll()
        {
            foreach (var f in held.Values) f?.Dispose();
            held.Clear();
            main?.Dispose(); main = null; isMain = false;
        }

        /// <summary>Ein anderes Fenster benutzt dieses Gerät.</summary>
        public bool InUseElsewhere(Station s) { return Keys(s).Any(BusyElsewhere); }

        /// <summary>Außer diesem läuft noch ein Fenster mit einem Gerät.</summary>
        public bool OtherWindows()
        {
            try { return Directory.Exists(dir) && Directory.GetFiles(dir, StationPrefix + "*.lock").Any(f => BusyElsewhere(Path.GetFileNameWithoutExtension(f))); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return false; }
        }

        private bool BusyElsewhere(string key)
        {
            if (held.ContainsKey(key) || !File.Exists(PathOf(key))) return false;
            var f = TryOpen(key, out bool busy);
            if (f != null) f.Dispose();
            return busy;
        }

        /// <summary>false = ein anderes Fenster hält die Datei.</summary>
        private bool Open(string key, int waitMs, out FileStream? f)
        {
            var until = Stopwatch.StartNew();
            // mindestens drei Versuche: Virenscanner oder die Abfrage eines anderen Fensters halten die Datei nur einen Augenblick
            for (int i = 1; ; i++)
            {
                f = TryOpen(key, out bool busy);
                if (!busy) return true;
                if (i >= 3 && until.ElapsedMilliseconds >= waitMs) return false;
                Thread.Sleep(50);
            }
        }

        private FileStream? TryOpen(string key, out bool busy)
        {
            busy = false;
            try
            {
                Directory.CreateDirectory(dir);
                // andere dürfen lesen (Prozessnummer), aber nicht zum Schreiben öffnen
                var f = new FileStream(PathOf(key), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                var pid = Encoding.ASCII.GetBytes(Environment.ProcessId.ToString());
                f.SetLength(0); f.Write(pid, 0, pid.Length); f.Flush();
                return f;
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) == 32 || (ex.HResult & 0xFFFF) == 33) { busy = true; return null; } // Freigabe-/Sperrverletzung
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return null; } // Schreibschutz o. ä. darf das Programm nicht aussperren
        }

        /// <summary>Fenster, das dieses Gerät benutzt, nach vorn holen. false = nicht gefunden.</summary>
        public bool ShowOther(Station s)
        {
            foreach (var key in Keys(s).Where(BusyElsewhere))
            {
                try
                {
                    int pid;
                    using (var f = new FileStream(PathOf(key), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var r = new StreamReader(f)) if (!int.TryParse(r.ReadToEnd(), out pid)) continue;
                    using (var p = Process.GetProcessById(pid))
                    {
                        var h = p.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
                        SetForegroundWindow(h);
                        return true;
                    }
                }
                catch (Exception ex) when (SafeFile.IsFileError(ex) || ex is ArgumentException || ex is InvalidOperationException) { } // Fenster inzwischen geschlossen
            }
            return false;
        }

        private const int SW_RESTORE = 9;
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    }
}
