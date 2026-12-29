using System;
using System.Globalization;

namespace Ft991aBackup
{
    /// <summary>
    /// Icom: Modulationseingang für den Datenmodus („DATA MOD“) und Pegel dieses Eingangs, wie das Gerät sie meldet. Umgestellt wird
    /// nur auf Knopfdruck, siehe MenuSwitch.
    /// IC-7110 laut CI-V Reference Guide: 1A 05 0128 DATA MOD (00 MIC, 01 USB, 02 ACC, 03 MIC+USB, 04 MIC+ACC, 05 Wi-Fi), 0124 USB MOD Level, 0126 Wi-Fi MOD Level.
    /// IC-705 laut CI-V Reference Guide: 1A 05 0119 DATA MOD (00 MIC, 01 USB, 02 MIC+USB, 03 WLAN), 0116 USB MOD Level, 0117 WLAN MOD Level.
    /// Andere Geräte: nicht belegt, dort wird nichts abgefragt. // ungeprüft am Gerät
    /// </summary>
    public sealed class DataMod
    {
        private static readonly string[] Names7110 = { "MIC", "USB", "ACC", "MIC, USB", "MIC, ACC", "Wi-Fi" }, Names705 = { "MIC", "USB", "MIC, USB", "WLAN" };

        /// <summary>Einstellung wie im Gerätemenü, z. B. „Wi-Fi“.</summary>
        public readonly string Name;
        /// <summary>Name des Netzwerk-Eingangs im Gerätemenü („Wi-Fi“ bzw. „WLAN“).</summary>
        public readonly string NetworkName;
        /// <summary>Pegel des Eingangs in Prozent, -1 = unbekannt.</summary>
        public readonly int LevelPercent;
        public bool Network { get { return Name == NetworkName; } }
        public bool Usb { get { return Name.EndsWith("USB", StringComparison.Ordinal); } }

        private DataMod(string name, string networkName, int percent) { Name = name; NetworkName = networkName; LevelPercent = percent; }

        /// <summary>Menünummer von DATA MOD; 0 = für das Gerät nicht belegt.</summary>
        internal static int Menu(RigProfile rig) { var i = rig as IcomProfile; return i == null ? 0 : i.IsIc7110 ? 128 : i.IsIc705 ? 119 : 0; }

        /// <summary>Menünummer des Pegels zum eingestellten Eingang; 0 = keiner.</summary>
        internal static int LevelMenu(IcomProfile rig, int value)
        {
            var d = Parse(rig, "ZQ" + value + "000;");
            return d == null ? 0 : d.Network ? (rig.IsIc7110 ? 126 : 117) : d.Usb ? (rig.IsIc7110 ? 124 : 116) : 0;
        }

        /// <summary>Befehl zum Umstellen auf den Netzwerk-Eingang bzw. USB (siehe MenuSwitch); null = für das Gerät nicht belegt.</summary>
        public static string SetCommand(RigProfile rig, bool network)
        {
            return Menu(rig) == 0 ? null : MenuSwitch.SetCommand(Menu(rig).ToString("0000", CultureInfo.InvariantCulture), network ? (((IcomProfile)rig).IsIc7110 ? "05" : "03") : "01");
        }

        /// <summary>Antwort der CI-V-Brücke „ZQ“ + Einstellung (1 Ziffer) + Pegel (000–255, --- = unbekannt); null = nicht lesbar.</summary>
        public static DataMod Parse(RigProfile rig, string answer)
        {
            if (Menu(rig) == 0 || answer == null || answer.Length < 6 || !answer.StartsWith("ZQ", StringComparison.Ordinal)) return null;
            var names = ((IcomProfile)rig).IsIc7110 ? Names7110 : Names705;
            int v = answer[2] - '0', level;
            if (v < 0 || v >= names.Length) return null;
            bool known = int.TryParse(answer.Substring(3, 3), NumberStyles.None, CultureInfo.InvariantCulture, out level);
            return new DataMod(names[v], names[names.Length - 1], known ? (int)Math.Round(level * 100 / 255.0) : -1);
        }

        /// <summary>„DATA MOD Wi-Fi · 50 %“.</summary>
        public string Text { get { return "DATA MOD " + Name + (LevelPercent >= 0 ? " · " + LevelPercent + " %" : ""); } }

        /// <summary>Der Eingang selbst passt (unabhängig vom Pegel).</summary>
        public bool Fits(bool network) { return network ? Network : Usb; }

        /// <summary>Warum so kein Sendeton vom PC auf Sendung geht (network: Ton über WLAN, sonst USB); null = passt.</summary>
        public string Problem(bool network)
        {
            string wanted = network ? NetworkName : "USB";
            if (!Fits(network))
                return L.F("DATA MOD steht am Gerät auf {0}, der Sendeton kommt über {1}. Umstellen mit dem Knopf „DATA MOD auf {1}“ oder am Gerät (MENU, SET, Connectors, MOD Input).", Name, wanted);
            return LevelPercent == 0 ? L.F("{0} MOD Level steht am Gerät auf 0 %, so geht kein Ton auf Sendung (MENU, SET, Connectors, MOD Input).", wanted) : null;
        }
    }
}
