// Zeitzeichen- und Normalfrequenzsender auf Kurzwelle für den KW-Hörplan.
// Quellen: BIPM, Annual Report on Time Activities 2025, „Time signals“ (Meldungen der Betreiber von Februar/März 2026): Sender, Frequenzen,
// Sendezeiten, Koordinaten, Genauigkeit der Träger. Ablauf von RWM innerhalb der halben Stunde: Signal Identification Wiki und Wikipedia.
// Geprüft am 30.12.2026. Nicht enthalten: CHU (Kanada), am 22.06.2026 abgeschaltet, im BIPM-Bericht aber noch genannt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    public static class StandardStations
    {
        /// <summary>Anzeige bei eingestelltem Sender: so viele Hz unter dem Träger, in USB. Der Träger ist dann als Ton dieser Höhe zu hören.</summary>
        public const int ToneHz = 1000;
        public const string Source = "BIPM 2025";

        private static List<Broadcast> all;

        public static List<Broadcast> All { get { return all ?? (all = Create()); } }

        private static List<Broadcast> Create()
        {
            var l = new List<Broadcast>();
            Action<string, string, string, double, double, string, double, int, int, string> add = (call, itu, place, lat, lon, power, khz, from, to, days) =>
                l.Add(new Broadcast
                {
                    IsStandard = true, Station = call, Itu = itu, Khz = khz, StartMin = from, EndMin = to, Days = days, Persistence = 1,
                    FixedSite = new TxSite { Country = itu, Name = place, Lat = lat, Lon = lon, HasPosition = true, Power = power }
                });
            const int Day = 1440;
            add("RWM", "RUS", "Moskau", 56.733, 37.633, "5 kW", 4996, 0, Day, "");
            add("RWM", "RUS", "Moskau", 56.733, 37.633, "8 kW", 9996, 0, Day, "");
            add("RWM", "RUS", "Moskau", 56.733, 37.633, "8 kW", 14996, 0, Day, "");
            foreach (int khz in new[] { 2500, 5000, 10000, 15000, 20000, 25000 })
                add("WWV", "USA", "Fort Collins", 40.683, -105.05, khz == 25000 ? "" : khz == 2500 || khz == 20000 ? "2,5 kW" : "10 kW", khz, 0, Day, "");
            foreach (int khz in new[] { 2500, 5000, 10000, 15000 })
                add("WWVH", "HWA", "Kauai", 21.983, -159.767, khz == 2500 ? "5 kW" : "10 kW", khz, 0, Day, "");
            add("BPM", "CHN", "Pucheng", 35.0, 109.517, "", 2500, 450, 60, "");
            add("BPM", "CHN", "Pucheng", 35.0, 109.517, "", 5000, 0, Day, "");
            add("BPM", "CHN", "Pucheng", 35.0, 109.517, "", 10000, 0, Day, "");
            add("BPM", "CHN", "Pucheng", 35.0, 109.517, "", 15000, 60, 540, "");
            add("HLA", "KOR", "Daejeon", 36.383, 127.367, "", 5000, 0, Day, "");
            add("LOL", "ARG", "Buenos Aires", -34.617, -58.35, "", 10000, 660, 720, "Mo-Fr");
            add("LOL", "ARG", "Buenos Aires", -34.617, -58.35, "", 15000, 660, 720, "Mo-Fr");
            add("MIKES", "FIN", "Espoo", 60.183, 24.833, "", 25000, 0, Day, "");
            return l.OrderBy(b => b.Khz).ThenBy(b => b.Station == "RWM" ? 0 : 1).ToList();
        }

        /// <summary>
        /// Sekunden, die der Träger noch durchgehend steht; 0 = gerade nicht. Nur RWM tastet den Träger: Minute 0 bis 7:55 und 30 bis 37:55
        /// Dauerträger, danach Pause, Rufzeichen und Impulse. Impulse ergeben Linien im Abstand von 1 bzw. 10 Hz, daraus lässt sich die
        /// Trägerfrequenz nicht eindeutig ablesen. Die übrigen Sender lassen den Träger stehen.
        /// </summary>
        public static int SteadySeconds(Broadcast b, DateTime utc)
        {
            if (b.Station != "RWM") return int.MaxValue;
            int s = utc.Minute % 30 * 60 + utc.Second;
            return s < 7 * 60 + 50 ? 7 * 60 + 50 - s : 0;
        }

        /// <summary>Minuten bis zum nächsten Dauerträger (aufgerundet), 0 = steht gerade.</summary>
        public static int MinutesToSteady(Broadcast b, DateTime utc)
        {
            if (SteadySeconds(b, utc) > 0) return 0;
            return (30 * 60 - (utc.Minute % 30 * 60 + utc.Second) + 59) / 60;
        }

        /// <summary>Andere Sender, die laut Plan jetzt auf derselben Frequenz laufen.</summary>
        public static List<string> SameFrequency(Broadcast b, DateTime utc)
        {
            return All.Where(x => x.Khz == b.Khz && x.Station != b.Station && x.OnAir(utc)).Select(x => x.Station).ToList();
        }

        /// <summary>
        /// Wo man die Referenz am Gerät von Hand abgleicht. Belege: FT-991A Menü 039 (Bedienungsanleitung), IC-7300 Full Manual S. 13-4,
        /// IC-705 und IC-7110 Menüliste im CI-V-Handbuch (src\Data\menues), TS-590S Bedienungsanleitung „Reference Frequency Calibration“.
        /// null = kein Beleg (IC-R8500). Das Programm stellt hier nie etwas um.
        /// </summary>
        public static string AdjustText(string rigId)
        {
            switch (rigId)
            {
                case "FT-991A": return L.T("Abgleich von Hand: Menü 039 (REF FREQ ADJ), Werkswert 0.");
                case "IC-7300": case "IC-705": case "IC-7110": return L.T("Abgleich von Hand: SET > Function > REF Adjust.");
                case "TS-590S": return L.T("Abgleich nur am Trimmer im geöffneten Gerät (siehe Handbuch).");
                default: return null;
            }
        }
    }
}
