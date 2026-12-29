#nullable enable
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Nichtvisuelle Abläufe der gespeicherten Geräte: aktives Gerät wechseln (Dateien speichern, Einstellungen für den Neustart
    /// vorbereiten) und Werte der Oberfläche ins aktive Gerät übernehmen. Menüs, Dialoge, Rückfragen und der Neustart bleiben im Fenster.
    /// </summary>
    public sealed class StationCoordinator
    {
        private readonly AppSettingsStore settings;

        public StationCoordinator(AppSettingsStore settings) { this.settings = settings; }

        /// <summary>
        /// <paramref name="st"/> wird aktiv; Geräte- und WLAN-Datei werden gespeichert (Fehler gehen an den Aufrufer).
        /// Anderes Modell als <paramref name="current"/>: Einstellungen für den Neustart schreiben (Verbindung und Gerät des neuen
        /// Eintrags, übrige Werte aus <paramref name="uiSnapshot"/>) und true liefern – das Fenster startet dann neu.
        /// Gleiches Modell: Werte des Eintrags übernehmen, false.
        /// </summary>
        public bool Activate(Station st, RigProfile current, AppSettings uiSnapshot)
        {
            Stations.ActiveId = st.Id;
            Stations.Save();
            st.Net.Save();
            if (st.Rig != current)
            {
                var icom = st.Rig as IcomProfile;
                int adr = RigProfiles.ParseAddress(st.Civ);
                uiSnapshot.Port = st.Port;
                uiSnapshot.Baud = st.Baud.Length > 0 ? st.Baud : st.Rig.Bauds.Last();
                uiSnapshot.Stop = st.Stop;
                uiSnapshot.RigLines = new[] { st.Rig.Id, icom != null && adr > 0 && adr != icom.DefaultAddress ? ((byte)adr).ToString("X2") : "" };
                try { settings.Save(uiSnapshot); } catch { } // wie bisher: Einstellungen best effort
                return true;
            }
            Stations.ApplyRig(st);
            return false;
        }

        /// <summary>
        /// Port, Baudrate, Stoppbits und CI-V-Adresse der Oberfläche ins aktive Gerät übernehmen (z. B. nach automatischer Baudrate).
        /// <paramref name="noSerialSettings"/>: Verbindung übers Netzwerk, Baudrate und Stoppbits gelten nicht.
        /// false = kein passendes aktives Gerät (anderes Modell oder keins).
        /// </summary>
        public bool Sync(Station? st, RigProfile current, string? portName, bool noSerialSettings, string? baud, string? stop)
        {
            if (st == null || st.Rig != current) return false;
            if (portName != null) st.Port = portName;
            if (portName == null || !noSerialSettings) { st.Baud = baud ?? st.Baud; st.Stop = stop ?? st.Stop; }
            var icom = current as IcomProfile;
            st.Civ = icom != null && icom.Address != icom.DefaultAddress ? icom.Address.ToString("X2") : "";
            try { Stations.Save(); } catch { }
            return true;
        }
    }
}
