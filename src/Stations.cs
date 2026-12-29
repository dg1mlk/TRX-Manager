using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Ein gespeichertes Gerät („Station“): Modell, CI-V-Adresse und Verbindung (USB-Port oder WLAN mit eigenen Zugangsdaten).
    /// Mehrere Einträge desselben Modells sind erlaubt (z. B. IC-705 Shack und IC-705 Portabel).
    /// </summary>
    public sealed class Station
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name = "";
        public string RigId = "FT-991A";
        /// <summary>CI-V-Adresse hex, leer = Standard des Modells.</summary>
        public string Civ = "";
        /// <summary>COM-Port („COM5“), „WLAN“, „tcp://host:port“ (seriell über TCP) oder leer (= automatisch).</summary>
        public string Port = "";
        public string Baud = "";
        public string Stop = "1";
        public IcomNetSettings Net = new IcomNetSettings();

        public RigProfile Rig { get { return RigProfiles.ById(RigId) ?? RigProfiles.Ft991a; } }
        public bool UsesNetwork { get { return Port == PortItem.NetworkName; } }
        /// <summary>Seriell über TCP (ser2net).</summary>
        public bool UsesTcp { get { return TcpAddress.IsTcp(Port); } }

        /// <summary>„WLAN 192.168.1.20“, „USB · COM5“, „USB (automatisch)“.</summary>
        public string ConnectionText
        {
            get
            {
                if (UsesNetwork) return L.T("WLAN") + " " + (Net.Host.Length > 0 ? Net.Host : L.T("(nicht eingerichtet)"));
                if (UsesTcp) return TcpAddress.Text(Port);
                return Port.Length > 0 ? "USB · " + Port : L.T("USB (automatisch)");
            }
        }

        /// <summary>Anzeige im Auswahlknopf und in der Liste: „IC-7110 · Shack“ (Name = Modell: nur der Name).</summary>
        public string Title { get { return Name.Trim().Length == 0 ? Rig.Name : Name.Trim(); } }

        public override string ToString() { return Title; }

        public Station Clone()
        {
            var c = (Station)MemberwiseClone();
            c.Net = new IcomNetSettings { Host = Net.Host, ControlPort = Net.ControlPort, SerialPort = Net.SerialPort, AudioPort = Net.AudioPort, User = Net.User, Password = Net.Password };
            return c;
        }
    }

    /// <summary>
    /// Liste der gespeicherten Geräte in geraete.txt (Kennwörter für das Windows-Konto verschlüsselt).
    /// Beim Wechsel schreibt MainForm die Werte des aktiven Geräts in die bisherigen Dateien (settings.txt, wlan.txt),
    /// so dass der übrige Code unverändert bleibt.
    /// </summary>
    public static class Stations
    {
        public static readonly List<Station> All = new List<Station>();
        public static string ActiveId = "";
        /// <summary>Nur im normalen Programmstart geladen (nicht im Selbsttest) – sonst wird nichts gespeichert.</summary>
        public static bool Loaded;

        public static string FilePath { get { return AppPaths.DataFile("geraete.txt"); } }

        public static Station Active
        {
            get { return All.FirstOrDefault(s => s.Id == ActiveId) ?? All.FirstOrDefault(); }
        }

        /// <summary>Lädt die Liste; fehlt sie, entsteht ein erstes Gerät aus den bisherigen Einstellungen.</summary>
        public static void Load(string[] settingsLines)
        {
            All.Clear();
            ActiveId = "";
            try { if (File.Exists(FilePath)) Parse(File.ReadAllLines(FilePath)); }
            catch { All.Clear(); }
            if (All.Count == 0) All.Add(FromOldSettings(settingsLines));
            if (Active != null) ActiveId = Active.Id;
            Loaded = true;
        }

        /// <summary>Übernahme: Gerät, CI-V-Adresse, Port, Baud, Stoppbits aus settings.txt und WLAN aus wlan.txt.</summary>
        public static Station FromOldSettings(string[] lines)
        {
            var s = new Station();
            if (lines != null)
            {
                if (lines.Length >= 3) { s.Port = lines[0]; s.Baud = lines[1]; s.Stop = lines[2]; }
                if (lines.Length >= 11 && RigProfiles.ById(lines[10]) != null) s.RigId = RigProfiles.ById(lines[10]).Id;
                if (lines.Length >= 12) s.Civ = lines[11].Trim();
            }
            s.Net = IcomNetSettings.Load();
            s.Name = s.Rig.Name;
            return s;
        }

        private static void Parse(string[] lines)
        {
            Station cur = null;
            foreach (var raw in lines)
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line == "[Gerät]") { cur = new Station(); All.Add(cur); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1);
                if (cur == null) { if (k == "Aktiv") ActiveId = v.Trim(); continue; }
                int n;
                switch (k)
                {
                    case "Id": cur.Id = v.Trim(); break;
                    case "Name": cur.Name = v; break;
                    case "Modell": cur.RigId = v.Trim(); break;
                    case "CI-V": cur.Civ = v.Trim(); break;
                    case "Port": cur.Port = v.Trim(); break;
                    case "Baud": cur.Baud = v.Trim(); break;
                    case "Stoppbits": cur.Stop = v.Trim(); break;
                    case "WLAN-Adresse": cur.Net.Host = v.Trim(); break;
                    case "WLAN-Benutzer": cur.Net.User = v; break;
                    case "WLAN-Kennwort": try { cur.Net.Password = v.Length > 0 ? Dpapi.Unprotect(v) : ""; } catch { cur.Net.Password = ""; } break;
                    case "UDP-Steuerung": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > 0 && n < 65536) cur.Net.ControlPort = n; break;
                    case "UDP-CI-V": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > 0 && n < 65536) cur.Net.SerialPort = n; break;
                    case "UDP-Audio": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > 0 && n < 65536) cur.Net.AudioPort = n; break;
                }
            }
            All.RemoveAll(s => RigProfiles.ById(s.RigId) == null);
        }

        public static void Save()
        {
            if (!Loaded) return;
            var o = new List<string> { "# TRX-Manager – gespeicherte Geräte (Kennwörter verschlüsselt für dieses Windows-Konto)", "Aktiv=" + ActiveId };
            foreach (var s in All)
            {
                o.Add("");
                o.Add("[Gerät]");
                o.Add("Id=" + s.Id);
                o.Add("Name=" + s.Name.Replace("\r", " ").Replace("\n", " "));
                o.Add("Modell=" + s.RigId);
                o.Add("CI-V=" + s.Civ);
                o.Add("Port=" + s.Port);
                o.Add("Baud=" + s.Baud);
                o.Add("Stoppbits=" + s.Stop);
                o.Add("WLAN-Adresse=" + s.Net.Host);
                o.Add("WLAN-Benutzer=" + s.Net.User);
                o.Add("WLAN-Kennwort=" + (s.Net.Password.Length > 0 ? Dpapi.Protect(s.Net.Password) : ""));
                o.Add("UDP-Steuerung=" + s.Net.ControlPort.ToString(CultureInfo.InvariantCulture));
                o.Add("UDP-CI-V=" + s.Net.SerialPort.ToString(CultureInfo.InvariantCulture));
                o.Add("UDP-Audio=" + s.Net.AudioPort.ToString(CultureInfo.InvariantCulture));
            }
            SafeFile.WriteAllLines(FilePath, o);
        }

        /// <summary>Aktives Gerät für den Programmstart: Modell und CI-V-Adresse setzen, WLAN-Daten nach wlan.txt.</summary>
        public static void ApplyActiveAtStartup()
        {
            var s = Active;
            if (s == null) return;
            ApplyRig(s);
            try { s.Net.Save(); } catch { }
        }

        /// <summary>Modell und CI-V-Adresse des Geräts übernehmen (gilt für Current und Selected).</summary>
        public static void ApplyRig(Station s)
        {
            RigProfiles.Current = RigProfiles.Selected = s.Rig;
            var icom = s.Rig as IcomProfile;
            if (icom != null)
            {
                int adr = RigProfiles.ParseAddress(s.Civ);
                icom.Address = adr > 0 ? (byte)adr : icom.DefaultAddress;
            }
        }
    }
}
