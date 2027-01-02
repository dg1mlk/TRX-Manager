using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Vorgeschlagene Frequenz für eine digitale Betriebsart (Reiter Digital).</summary>
    public sealed class DigitalPreset
    {
        /// <summary>"AUTO", "CW", "RTTY", "FAX", "SSTV", "WSPR", "FT8", "FT4", "JS8", "PSK31", "MFSK", "OLIVIA".</summary>
        public string Mode = "";
        public string Band = "";
        /// <summary>Dial-Frequenz, wie sie am Gerät eingestellt wird.</summary>
        public long DialHz;
        /// <summary>Betriebsart für RigControl.Tune ("CW", "LSB", "USB", "DATA-USB").</summary>
        public string RigMode = "";
        /// <summary>Hinweis (deutsch, Anzeige über L.T bzw. L.F mit NoteArg).</summary>
        public string Note = "";
        public string NoteArg;
        public string NoteText { get { return NoteArg == null ? L.T(Note) : L.F(Note, NoteArg); } }
        /// <summary>false = das Programm hat dafür keinen Decoder (nur Abstimmen).</summary>
        public bool Decodable;
        /// <summary>RTTY: Baudrate × 100 (4545 oder 5000), sonst 0.</summary>
        public int RttyBaudX100;
        /// <summary>RTTY: Shift in Hz (170 oder 450), sonst 0.</summary>
        public int RttyShiftHz;
        /// <summary>MFSK: „16“, „32“ oder „64“, Olivia: Töne/Bandbreite, z. B. „8/250“; sonst leer.</summary>
        public string Variant = "";
        /// <summary>Wo das Signal im NF-Spektrum liegt (Hz).</summary>
        public int AudioCenterHz;

        public string Key { get { return Mode + "|" + DialHz; } }
    }

    /// <summary>Frequenzliste je Betriebsart (Quellen: WSJT-X-Standardfrequenzen, IARU-Region-1-Bandplan, DARC-Bandpläne, DWD-Sendeplan).</summary>
    public static class DigitalPresets
    {
        /// <summary>Betriebsarten in der Reihenfolge der Leiste; Anzeige über L.T.</summary>
        public static readonly string[][] Modes =
        {
            new[] { "AUTO", "Automatik" }, new[] { "CW", "CW" }, new[] { "RTTY", "RTTY" }, new[] { "FAX", "Wetterfax" },
            new[] { "SSTV", "SSTV" }, new[] { "WSPR", "WSPR" }, new[] { "FT8", "FT8" }, new[] { "FT4", "FT4" }, new[] { "JS8", "JS8" }, new[] { "PSK31", "PSK31" },
            new[] { "MFSK", "MFSK" }, new[] { "OLIVIA", "Olivia" }
        };

        public static bool IsDecodable(string mode) { return true; }

        /// <summary>Kurzer Hinweis zur Betriebsart (deutsch, Anzeige über L.T).</summary>
        public static string Info(string mode)
        {
            switch (mode)
            {
                case "AUTO": return "Der Decoder erkennt CW, RTTY, Wetterfax, SSTV und WSPR selbst.\nDie Liste zeigt eine Auswahl aus allen Betriebsarten.";
                case "CW": return "CW-Decoder mit automatischer Tonhöhe und Tempo.\nVorschläge: QRP-Frequenzen bzw. Mitte der CW-Bereiche.";
                case "RTTY": return "Amateurfunk 45,45 Baud / 170 Hz, DWD-Wetter 50 Baud / 450 Hz.\nBaudrate und Shift werden mit eingestellt.";
                case "FAX": return "Deutscher Wetterdienst (Pinneberg).\nDie Dial-Frequenz liegt 1,9 kHz unter dem Träger, das Bild bei 1,5–2,3 kHz.";
                case "SSTV": return "Anruffrequenzen.\nUnter 10 MHz LSB, darüber USB, auf 70 cm FM.";
                case "WSPR": return "Dial-Frequenzen in USB.\nSignale bei 1,4–1,6 kHz.";
                case "FT8": return "FT8-Decoder im 15-Sekunden-Takt.\nGanzer Bereich 200–3000 Hz.";
                case "FT4": return "FT4-Decoder im 7,5-Sekunden-Takt.\nGanzer Bereich 200–3000 Hz.";
                case "JS8": return "JS8-Decoder für alle Geschwindigkeiten.\nGanzer Bereich 200–3000 Hz.";
                case "PSK31": return "PSK31-Decoder mit Frequenznachführung.\nSignal im Spektrum anklicken, meist bei 0–2 kHz.";
                case "MFSK": return "Textfunk mit 16 Tönen und Fehlerschutz, der Text kommt einige Sekunden später.\nIm Spektrum die Mitte des Signals anklicken.";
                case "OLIVIA": return "Textfunk für sehr schwache Signale, langsam. Beide Stationen brauchen dieselbe Variante.\nIm Spektrum die Mitte des Signals anklicken.";
                default: return "";
            }
        }

        public static readonly List<DigitalPreset> All = Build();

        /// <summary>
        /// Häufig benutzte Dial-Frequenzen von DXpeditionen mit Fox/Hound (nach den Ankündigungen von 3D2V 2024 und TX9W 2026).
        /// Verbindlich ist immer, was die DXpedition selbst ankündigt.
        /// </summary>
        public static readonly List<DigitalPreset> Dxpedition = new[] { 3567, 7056, 10131, 14090, 18095, 21091, 24911, 28091 }
            .Select(k => new DigitalPreset { Mode = "FT8", Band = HamBand(k * 1000L), DialHz = k * 1000L, RigMode = "DATA-USB", Note = "DXpedition", AudioCenterHz = 1500, Decodable = true }).ToList();
        public const string DxpeditionInfo = "Übliche Frequenzen für DXpeditionen.\nEs gilt, was die DXpedition ankündigt.";

        /// <summary>Vorschläge zur Betriebsart, soweit das Gerät die Frequenz empfängt; bei "AUTO" eine Auswahl aus allen dekodierbaren Betriebsarten.</summary>
        public static List<DigitalPreset> For(string mode, bool dxpedition = false) { return Listed(mode, dxpedition).Where(p => RigControl.InRxRange(p.DialHz)).ToList(); }

        internal static IEnumerable<DigitalPreset> Listed(string mode, bool dxpedition)
        {
            if (dxpedition && mode == "FT8") return Dxpedition;
            if (mode == "AUTO")
                return All.Where(p => p.Decodable && (p.DialHz == 7030000 || p.DialHz == 3590000 || p.DialHz == 7648000 || p.DialHz == 7878100
                                                    || p.DialHz == 14230000 || p.DialHz == 7038600 || p.DialHz == 14095600
                                                    || p.DialHz == 144500000 || p.DialHz == 144489000));
            return All.Where(p => p.Mode == mode);
        }

        /// <summary>
        /// WSPR, FT8, FT4, JS8: Hinweis, wenn der Sendeton außerhalb der üblichen Bereiche der Frequenzliste läge (dort hört kaum jemand zu); null = passt.
        /// WSPR: 1400–1600 Hz über der Dial-Frequenz, FT8/FT4/JS8: 200–3000 Hz.
        /// </summary>
        public static string TxHint(string mode, long dialHz, double toneHz, bool dxpedition = false)
        {
            // Fox/Hound: jede angekündigte Frequenz im Band, nur nicht die normalen FT8-Frequenzen (60 m hat nur einen Kanal)
            if (dxpedition && mode == "FT8" && dialHz > 0 && HamBand(dialHz) is { Length: > 0 } dxBand)
                return dxBand != "60 m" && For(mode).Any(p => Math.Abs(p.DialHz - dialHz) < 1000)
                    ? L.F("{0} MHz ist eine normale FT8-Frequenz, dort ist Fox/Hound nicht vorgesehen.", Mhz(dialHz)) : null;
            if (dialHz <= 0 || (mode != "WSPR" && mode != "FT8" && mode != "FT4" && mode != "JS8")) return null;
            double low = mode == "WSPR" ? 1395 : 195, high = mode == "WSPR" ? 1605 : 3005, rf = dialHz + toneHz;
            var list = For(mode);
            if (list.Any(p => rf >= p.DialHz + low && rf <= p.DialHz + high)) return null;
            string band = HamBand(dialHz);
            var near = band.Length > 0 ? list.FirstOrDefault(p => p.Band == band) : null;
            return near != null ? L.F("{0} läuft auf {1} bei {2} MHz, das Gerät steht auf {3} MHz.", mode, band, Mhz(near.DialHz), Mhz(dialHz))
                : L.F("{0} MHz steht nicht in der Frequenzliste für {1}.", Mhz(dialHz), mode);
        }

        private static string Mhz(long hz) { return (hz / 1e6).ToString("0.000##"); }

        /// <summary>Amateurfunkband zur Frequenz (für den Bandfilter); Rundfunk-/Wetterfrequenzen ergeben "".</summary>
        public static string HamBand(long hz)
        {
            var band = Ft991aBackup.HamBand.Of(hz);
            return band == null ? "" : band.Name;
        }

        private static List<DigitalPreset> Build()
        {
            var l = new List<DigitalPreset>();
            Action<string, double, string, string, int> add = (mode, khz, rig, note, center) =>
            {
                long hz = (long)Math.Round(khz * 1000);
                string band = HamBand(hz);
                l.Add(new DigitalPreset
                {
                    Mode = mode, DialHz = hz, RigMode = rig, Note = note, AudioCenterHz = center,
                    Band = band.Length > 0 ? band : "DWD", Decodable = IsDecodable(mode)
                });
            };
            foreach (var k in new[] { 3560, 7030, 10116, 14060, 18086, 21060, 28060 }) add("CW", k, "CW", "QRP / CW-Bereich", 700);
            foreach (var k in new[] { 3590, 7045, 14085, 21085 }) { add("RTTY", k, "LSB", "Amateurfunk 45,45 Bd, 170 Hz", 2000); Rtty(l, 4545, 170); }
            // DWD-RTTY: angegebene Frequenz = Mitte; in LSB 2,0 kHz darüber einstellen, dann liegt das Signal bei 2000 Hz
            foreach (var k in new[] { 4583.0, 7646.0, 10100.8, 11039.0, 14467.3 })
            {
                add("RTTY", k + 2.0, "LSB", "DWD-Wetter {0} kHz, 50 Bd, 450 Hz", 2000); Rtty(l, 5000, 450);
                l[l.Count - 1].NoteArg = Khz(k);
                l[l.Count - 1].Band = "DWD";
            }
            foreach (var k in new[] { 3855.0, 7880.0, 13882.5 }) { add("FAX", k - 1.9, "USB", "DWD-Wetterfax, Träger {0} kHz", 1900); l[l.Count - 1].Band = "DWD"; l[l.Count - 1].NoteArg = Khz(k); }
            add("SSTV", 3735, "LSB", "SSTV", 1900); add("SSTV", 7165, "LSB", "SSTV", 1900);
            add("SSTV", 14230, "USB", "SSTV-Hauptfrequenz", 1900); add("SSTV", 21340, "USB", "SSTV", 1900); add("SSTV", 28680, "USB", "SSTV", 1900);
            foreach (var k in new[] { 1836.6, 3568.6, 5364.7, 7038.6, 10138.7, 14095.6, 18104.6, 21094.6, 24924.6, 28124.6 }) add("WSPR", k, "USB", "WSPR", 1500);
            foreach (var k in new[] { 1840, 3573, 5357, 7074, 10136, 14074, 18100, 21074, 24915, 28074, 50313 }) add("FT8", k, "DATA-USB", "FT8 (WSJT-X)", 1500);
            foreach (var k in new[] { 3575, 7047.5, 10140, 14080, 18104, 21140, 24919, 28180 }) add("FT4", k, "DATA-USB", "FT4 (WSJT-X)", 1500);
            foreach (var k in new[] { 1842, 3578, 7078, 10130, 14078, 18104, 21078, 24922, 28078, 50318 }) add("JS8", k, "DATA-USB", "JS8 (JS8Call)", 1500);
            foreach (var k in new[] { 3580, 7040, 10142, 14070, 18100, 21070, 28120 }) add("PSK31", k, "DATA-USB", "PSK31 (z. B. fldigi)", 1000);
            // MFSK16 hat keine festgelegten Frequenzen; übliche Bereiche, neben den Plätzen von FT8, FT4 und WSPR
            foreach (var k in new[] { 3580, 7037, 10147, 14072, 21080, 28080 }) { add("MFSK", k, "DATA-USB", "MFSK16, üblicher Bereich", 1500); l[l.Count - 1].Variant = "16"; }
            // Olivia: empfohlene Anruffrequenzen (Wikipedia „Olivia MFSK“), Mitte des Signals 1500 Hz über der Dial-Frequenz
            foreach (var k in new[] { 1837.5, 3581.5, 7038.5, 10141.5, 14071.5, 18097.5, 21071.5, 24921.5, 28121.5 }) { add("OLIVIA", k, "DATA-USB", "Olivia 8/250, Anruf", 1500); l[l.Count - 1].Variant = "8/250"; }
            add("OLIVIA", 14106, "DATA-USB", "Olivia 32/1000", 1500); l[l.Count - 1].Variant = "32/1000";
            // 2 m und 70 cm: WSJT-X (FT8, FT4, WSPR), IARU-Region-1-Bandplan (CW, RTTY, SSTV, 432,088 MHz PSK31, Datenfunk 144,600 MHz), DARC-Bandplan (144,138 MHz PSK31),
            // JS8Call-Handbuch (144,178 MHz; für 70 cm ausdrücklich keine Empfehlung). FT8 auf 432,174 MHz ist üblich, steht aber weder bei WSJT-X noch im Bandplan.
            // FT4, JS8, RTTY, MFSK und Olivia fehlen auf 70 cm: nichts Belegtes gefunden, was das Programm senden kann.
            foreach (var k in new[] { 144050, 432050 }) add("CW", k, "CW", "CW-Anruffrequenz", 700);
            add("RTTY", 144600, "LSB", "Amateurfunk 45,45 Bd, 170 Hz", 2000); Rtty(l, 4545, 170);
            add("SSTV", 144500, "USB", "SSTV", 1900); add("SSTV", 433400, "FM", "SSTV in FM, nur Empfang", 1900);
            foreach (var k in new[] { 144489, 432300 }) add("WSPR", k, "USB", "WSPR", 1500);
            add("FT8", 144174, "DATA-USB", "FT8 (WSJT-X)", 1500); add("FT8", 432174, "DATA-USB", "FT8, üblich auf 70 cm", 1500);
            add("FT4", 144170, "DATA-USB", "FT4 (WSJT-X)", 1500);
            add("JS8", 144178, "DATA-USB", "JS8 (JS8Call)", 1500);
            foreach (var k in new[] { 144138, 432088 }) add("PSK31", k, "DATA-USB", "PSK31 (z. B. fldigi)", 1000);
            add("MFSK", 144600, "DATA-USB", "Treffpunkt für Datenfunk", 1500); l[l.Count - 1].Variant = "16";
            add("OLIVIA", 144600, "DATA-USB", "Treffpunkt für Datenfunk", 1500); l[l.Count - 1].Variant = "8/250";
            return l;
        }

        private static void Rtty(List<DigitalPreset> l, int baudX100, int shift)
        {
            l[l.Count - 1].RttyBaudX100 = baudX100;
            l[l.Count - 1].RttyShiftHz = shift;
        }

        private static string Khz(double k) { return k.ToString(k % 1 == 0 ? "#,##0" : "#,##0.0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")); }
    }
}
