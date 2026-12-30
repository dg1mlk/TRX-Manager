#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>Mehrere Programmfenster: Sperre je Funkgerät, gemeinsame Geräteliste, gleichzeitiges Schreiben. Nur in einem Testordner.</summary>
    internal static class MultiWindowSelfTest
    {
        private static bool ok;

        private static void Check(bool good, string what)
        {
            if (!good) { Console.WriteLine("  Mehrere Fenster FEHLER: " + what); ok = false; }
        }

        public static bool Run(TextWriter o)
        {
            ok = true;
            string dir = Path.Combine(Path.GetTempPath(), "trx-fenster-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Locks(Path.Combine(dir, "sperren"));
                Writers(Path.Combine(dir, "viele.txt"));
                Merged(Path.Combine(dir, "zeilen.txt"));
                Changes(Path.Combine(dir, "aenderungen.txt"));
                if (!Stations.Loaded) StationList(Path.Combine(dir, "geraete.txt"));
            }
            catch (Exception ex) { Check(false, ex.ToString()); }
            finally { try { Directory.Delete(dir, true); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { } }
            o.WriteLine("Mehrere Fenster: " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static Station Wlan(string id, string host) { return new Station { Id = id, Name = id, RigId = "IC-705", Port = PortItem.NetworkName, Net = new IcomNetSettings { Host = host, User = "u" } }; }

        private static void Locks(string dir)
        {
            var a = new RadioLock(dir); var b = new RadioLock(dir);
            Station s1 = Wlan("eins", "10.0.0.1"), s2 = Wlan("zwei", "10.0.0.2"), same = Wlan("kopie", "10.0.0.1"), usb = new Station { Id = "usb", Port = "COM5" }, usb2 = new Station { Id = "usb2", Port = "COM5" };
            Check(a.TryClaimMain() && a.TryClaimMain() && !b.TryClaimMain(), "erstes Fenster");
            Check(!a.OtherWindows() && a.TryClaim(s1) && a.TryClaim(s1) && !a.InUseElsewhere(s1) && b.InUseElsewhere(s1) && !b.TryClaim(s1), "Gerät zweimal belegt");
            Check(!b.TryClaim(same) && !b.InUseElsewhere(new Station { Id = "kopie" }), "gleiche WLAN-Adresse unter anderem Namen");
            Station plain = Wlan("IC-705", "10.0.0.1"), unnamed = Wlan("", "10.0.0.1"), named = Wlan("Shack", "10.0.0.1");
            Check(plain.MenuText == "IC-705 · " + plain.ConnectionText && unnamed.MenuText == plain.MenuText
                && named.MenuText == "Shack    IC-705 · " + named.ConnectionText, "Gerätemenü: Modell nur einmal, wenn der Name gleich ist");
            Check(b.TryClaim(s2) && a.OtherWindows() && b.OtherWindows() && !a.TryClaim(s2) && b.InUseElsewhere(s1), "zweites Gerät");
            Check(a.TryClaim(usb) && !b.InUseElsewhere(s1) && !b.TryClaim(usb2) && a.InUseElsewhere(s2), "Wechsel gibt das alte Gerät frei, misslungener behält das eigene");
            a.ReleaseAll();
            Check(!b.OtherWindows() && b.TryClaimMain() && b.TryClaim(usb2), "Freigabe");
            b.ReleaseAll();
            Check(a.TryClaim(s1), "liegen gebliebene Dateien sperren nicht");
            a.ReleaseAll();
        }

        /// <summary>Lesen–Ändern–Schreiben aus vielen Threads: Jede Zeile bleibt erhalten, keine Zwischendatei bleibt liegen.</summary>
        private static void Writers(string file)
        {
            Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => SafeFile.Exclusive(file, () =>
            {
                SafeFile.WriteAllLines(file, SafeFile.ReadLinesOrEmpty(file).Append("z" + i).ToList());
                return true;
            }));
            Check(SafeFile.ReadLinesOrEmpty(file).Distinct().Count() == 40, "Zeilen beim gleichzeitigen Schreiben verloren");
            // ohne Absprache: der letzte gewinnt, die Datei ist aber immer vollständig
            Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => SafeFile.WriteAllText(file, new string((char)('a' + i % 20), 5000), new UTF8Encoding(false)));
            string end = File.ReadAllText(file);
            Check(end.Length == 5000 && end.Distinct().Count() == 1 && !Directory.GetFiles(Path.GetDirectoryName(file)!, "*.tmp").Any(), "Datei vermischt oder Zwischendatei übrig: " + end.Length + " Zeichen, " + end.Distinct().Count() + " verschiedene, " + string.Join(" ", Directory.GetFiles(Path.GetDirectoryName(file)!).Select(Path.GetFileName)));
        }

        private static void Merged(string file)
        {
            var start = new[] { "cluster", "", "0", "0" };
            SafeFile.WriteAllLines(file, start);
            var a = new[] { "cluster", "N0CALL", "0", "0" }; // Fenster A trägt das Rufzeichen ein, Fenster B ändert danach nur den Filter
            var b = new[] { "cluster", "", "3", "0" };
            SafeFile.MergeLines(file, start, a);
            SafeFile.MergeLines(file, start, b);
            SafeFile.MergeLines(file, b, new[] { "cluster", "", "3", "2" });
            Check(string.Join("|", File.ReadAllLines(file)) == "cluster|N0CALL|3|2", "Zeilen eines anderen Fensters überschrieben");
        }

        /// <summary>Gemerkte Werte zum Zurücksetzen gehören zum jeweiligen Gerät.</summary>
        private static void Changes(string file)
        {
            var a = new MenuChanges(file, "IC-7110/a"); var b = new MenuChanges(file, "IC-705/b");
            Parallel.Invoke(() => { for (int i = 1; i <= 9; i++) a.Record("019" + i, "00", "01"); }, () => { for (int i = 1; i <= 9; i++) b.Record("017" + i, "02", "03"); });
            var a2 = new MenuChanges(file, "IC-7110/a").Entries; var b2 = new MenuChanges(file, "IC-705/b").Entries;
            Check(a2.Count == 9 && a2.All(e => e.Before == "00") && b2.Count == 9 && b2.All(e => e.Before == "02"), "Menüänderungen vermischt oder verloren");
        }

        private static void StationList(string file)
        {
            string head = "Aktiv=a\r\n[Gerät]\r\nId=a\r\nName=A\r\nModell=IC-7110\r\n[Gerät]\r\nId=b\r\nName=B\r\nModell=IC-705\r\n[Gerät]\r\nId=c\r\nName=C\r\nModell=IC-7300\r\n";
            var keep = Stations.All.ToList(); string keepActive = Stations.ActiveId;
            Stations.TestFile = file;
            try
            {
                File.WriteAllText(file, head);
                Stations.Load(null!);
                Check(Stations.All.Count == 3 && Stations.ActiveId == "a", "Geräteliste laden");
                // anderes Fenster: B umbenannt, C gelöscht, D neu; hier: A geändert, E neu
                File.WriteAllText(file, head.Replace("Name=B", "Name=B2").Replace("Id=c\r\nName=C", "Id=d\r\nName=D"));
                Stations.Find("a").Name = "A2";
                Stations.All.Add(new Station { Id = "e", Name = "E", RigId = "IC-705" });
                Stations.Save();
                Check(string.Join(",", Stations.All.Select(s => s.Id + s.Name)) == "aA2,bB2,dD,eE", "Geräteliste zusammenführen: " + string.Join(",", Stations.All.Select(s => s.Id + s.Name)));
                var stamp = File.ReadAllText(file);
                Stations.Save();
                Check(File.ReadAllText(file) == stamp, "ohne Änderung neu geschrieben");
                Stations.All.RemoveAll(s => s.Id == "b");
                Stations.Save(); Stations.Load(null!);
                Check(string.Join(",", Stations.All.Select(s => s.Id + s.Name)) == "aA2,dD,eE" && Stations.ActiveId == "a", "Gerät löschen");
                // Gerät aus einer neueren Programmfassung: hier nicht benutzbar, bleibt aber in der Datei
                const string future = "[Gerät]\r\nId=z\r\nName=Z\r\nModell=IC-9999\r\nNeues Feld=1\r\n";
                File.AppendAllText(file, future);
                Stations.Load(null!); Stations.Find("e").Name = "E2"; Stations.Save();
                Check(File.ReadAllText(file).Contains(future) && File.ReadAllText(file).Contains("Name=E2") && Stations.All.Count == 3, "unbekanntes Gerät beim Speichern verloren");
                Stations.Find("e").Name = "E"; Stations.Save();
                // Inhalt unlesbar: Kopie bleibt liegen
                string saved = File.ReadAllText(file);
                File.WriteAllText(file, new string('\0', 200)); Stations.Load(null!); Stations.Save();
                var kept = Directory.GetFiles(Path.GetDirectoryName(file)!, "geraete-beschaedigt-*.txt");
                Check(kept.Length == 1 && new FileInfo(kept[0]).Length == 200 && File.ReadAllText(file).Contains("Aktiv="), "unlesbare Geräteliste ohne Kopie überschrieben");
                File.WriteAllText(file, saved); Stations.Load(null!);
                File.WriteAllText(file, File.ReadAllText(file).Replace("Name=D", "Name=D2"));
                Stations.Refresh();
                Check(Stations.Find("d").Name == "D2", "Änderung eines anderen Fensters übernehmen");
                // Datei beim Start nicht lesbar: nie mit einer leeren Liste überschreiben
                stamp = File.ReadAllText(file);
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Stations.Load(null!);
                bool refused = false;
                try { Stations.Save(); } catch (IOException) { refused = true; }
                Check(refused && File.ReadAllText(file) == stamp, "nicht lesbare Geräteliste überschrieben");
            }
            finally
            {
                Stations.TestFile = null; Stations.Loaded = false;
                Stations.All.Clear(); Stations.All.AddRange(keep); Stations.ActiveId = keepActive;
            }
        }
    }
}
