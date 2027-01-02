using System;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Gemeinsame Gerätesteuerung für DX-Cluster, Digital-Reiter usw.
    /// Alle Befehle laufen über den LiveController (er besitzt den COM-Port) – niemals selbst den Port öffnen.
    /// </summary>
    public sealed class RigControl
    {
        private readonly Func<LiveController> live;
        private RadioStatus last;

        /// <summary>Laufender Gerätestatus (Frequenz, Mode, S-Meter); wird im UI-Thread ausgelöst.</summary>
        public event Action<RadioStatus> StatusChanged;

        /// <summary>Meldungen für das Protokoll bzw. die Statuszeile.</summary>
        public event Action<string> Info;

        public RigControl(Func<LiveController> liveController)
        {
            live = liveController;
        }

        /// <summary>true, wenn der Live-Betrieb läuft und Befehle ans Gerät gehen.</summary>
        public bool Connected { get { var l = live(); return l != null && l.Running; } }

        /// <summary>Ein Sendedurchgang (digitale Betriebsarten) läuft; das Gerät nimmt dann keine anderen Befehle an.</summary>
        public bool Transmitting { get { var l = live(); return l != null && l.Transmitting; } }

        /// <summary>Sendeweg über einen Satelliten einrichten (Split, anderer VFO) bzw. mit null zurückstellen. false = geht gerade nicht.</summary>
        internal bool SetSatTx(Satellites.SatTxLink link) { var l = live(); return l != null && l.SetSatTx(link); }
        internal Satellites.SatTxState SatTx { get { var l = live(); return l == null ? Satellites.SatTxState.Off : l.SatTx; } }
        /// <summary>Warum der Sendeweg nicht steht (MainForm leitet es vom LiveController hierher), im UI-Thread.</summary>
        internal event Action<string> SatTxFailed;
        internal void OnSatTxFailed(string text) { SatTxFailed?.Invoke(text); }

        /// <summary>RIT mitlesen (RadioStatus.RitHz), siehe LiveController.WatchRit.</summary>
        public void WatchRit(bool on) { var l = live(); if (l != null) l.WatchRit = on; }

        /// <summary>Einen Sendedurchgang ausführen (siehe TxJob). Der Task endet immer mit einem Ergebnis.</summary>
        public System.Threading.Tasks.Task<TxResult> TransmitAsync(TxJob job)
        {
            var l = live();
            if (l != null) return l.TransmitAsync(job);
            job.Complete(new TxResult { Error = L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.") });
            return job.Completion;
        }

        /// <summary>Icom: DATA MOD auf den Netzwerk-Eingang bzw. USB stellen – nur auf Knopfdruck. Das Ergebnis kommt mit dem nächsten Status (DataMod).</summary>
        public bool SetDataMod(bool network)
        {
            var l = live();
            string cmd = DataMod.SetCommand(RigProfiles.Current, network);
            if (l == null || !l.Running || l.Transmitting || cmd == null) return false;
            l.Enqueue(cmd, "DATA MOD");
            return true;
        }

        /// <summary>Icom: Ablage (DUP) bzw. Split ausschalten – nur auf Knopfdruck, nie von selbst. Das Ergebnis kommt mit dem nächsten Status (Shift).</summary>
        public bool ClearShift()
        {
            var l = live();
            if (l == null || !l.Running || l.Transmitting || !TxShift.CanClear(RigProfiles.Current)) return false;
            l.Enqueue(TxShift.Command + "0;", L.T("DUP und Split ausschalten"));
            return true;
        }

        /// <summary>Vom Programm geänderte Menüeinstellungen des laufenden Geräts, ohne Verbindung die gespeicherten.</summary>
        public MenuChanges MenuChanges { get { var l = live(); return l != null && l.Running ? l.MenuChanges : SavedMenuChanges(); } }
        /// <summary>Quelle ohne laufende Verbindung (setzt MainForm); ohne sie leer.</summary>
        public Func<MenuChanges> SavedMenuChanges = () => new MenuChanges(null, "");

        /// <summary>Menüeinstellung aus RigProfile.MenuSwitches schreiben – nur auf Knopfdruck. Gemerkt und zurückgelesen wird im LiveController.</summary>
        public bool SetMenu(string key, string raw)
        {
            var l = live();
            var p = RigProfiles.Current;
            if (l == null || !l.Running || l.Transmitting || !MenuSwitch.Valid(p, key, raw)) return false;
            l.Enqueue(MenuSwitch.SetCommand(key, raw), MenuSwitch.Name(p, key) + " → " + MenuSwitch.Text(p, key, raw));
            return true;
        }

        /// <summary>Werte frisch vom Gerät lesen (hält MenuChanges aktuell).</summary>
        public void ReadMenus(System.Collections.Generic.IEnumerable<string> keys)
        {
            var l = live();
            if (l == null || !l.Running) return;
            foreach (var k in keys) l.Enqueue(MenuSwitch.ReadCommand(k), LiveController.Quiet);
        }

        /// <summary>Gemerkte Filterwerte und Haken „Filter automatisch“ des laufenden Geräts, ohne Verbindung die gespeicherten.</summary>
        public FilterMemory Filters { get { var l = live(); return l != null && l.Running ? l.Filters : SavedFilters; } }
        /// <summary>Ohne laufende Verbindung (setzt MainForm).</summary>
        public FilterMemory SavedFilters = new FilterMemory(null, "");
        /// <summary>Ergebnis von FitFilter und RestoreFilter, im UI-Thread.</summary>
        public event Action<FilterResult> FilterChanged;
        public void OnFilter(FilterResult r) { var h = FilterChanged; if (h != null) h(r); }

        /// <summary>Filterbandbreite an den Decoder anpassen; decoder leer = gemerkte Werte zurück. false = geht gerade nicht (nicht verbunden, Senden, Lesen).</summary>
        public bool FitFilter(string decoder)
        {
            var l = live();
            if (l == null || !l.AcceptsCommands || l.Transmitting) return false;
            if (decoder.Length > 0) l.FitFilter(decoder); else l.RestoreFilter();
            return true;
        }

        /// <summary>Laufende Verbindung (wechselt mit jedem Verbinden), null = keine.</summary>
        internal object Session { get { var l = live(); return l != null && l.AcceptsCommands ? l : null; } }
        /// <summary>Ergebnis von FitTxBand, im UI-Thread.</summary>
        public event Action<TxBandState> TxBandChanged;
        public void OnTxBand(TxBandState r) { var h = TxBandChanged; if (h != null) h(r); }

        /// <summary>Sendebandbreite für eine DXpedition einstellen (on) oder zurückstellen. false = geht gerade nicht (nicht verbunden, Senden, Lesen).</summary>
        public bool FitTxBand(bool on)
        {
            var l = live();
            if (l == null || !l.AcceptsCommands || l.Transmitting) return false;
            l.FitTxBand(on);
            return true;
        }

        public RadioStatus LastStatus { get { return last; } }
        public long CurrentFrequencyHz { get { return last != null && last.Valid ? last.FrequencyHz : 0; } }

        /// <summary>Vom Hauptfenster aufgerufen, sobald ein neuer Status vorliegt (UI-Thread).</summary>
        public void OnStatus(RadioStatus st)
        {
            last = st;
            if (pendingHz > 0 && st != null && st.Valid && (st.FrequencyHz == pendingHz || (DateTime.Now - pendingAt).TotalSeconds >= 1.5)) pendingHz = 0;
            var h = StatusChanged; if (h != null) h(st);
        }

        /// <summary>
        /// Stellt Frequenz und Betriebsart ein. Ist ein Speicherkanal aktiv, wird zuerst mit „MA“
        /// (Speicher → VFO-A) auf VFO umgeschaltet – dabei wird nichts gespeichert.
        /// mode: "LSB", "USB", "CW", "CW-U", "CW-L", "FM", "FM-N", "AM", "RTTY", "RTTY-LSB", "RTTY-USB",
        /// "DATA", "DATA-USB", "DATA-LSB", "DATA-FM", "DATA-AM", "C4FM", "WFM", "DV" oder null/"" (Betriebsart unverändert).
        /// Icom: Die Ablage eines vorher aufgerufenen Speicherkanals bleibt sonst eingeschaltet (DG1MLK 2026-12-30), daher außerhalb von FM und DV DUP
        /// ausschalten, Split nur aus einem Speicherkanal heraus oder für den Digitalbetrieb (digital). In FM und DV bleibt alles (Relais).
        /// </summary>
        public bool Tune(long hz, string mode, string reason = null, bool digital = false)
        {
            var l = live();
            if (l == null || !l.Running)
            {
                Say(L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken."));
                return false;
            }
            if (l.Transmitting) { Say(L.T("Während des Sendens lässt sich das Gerät nicht umstellen.")); return false; }
            if (!InRxRange(hz))
            {
                Say(RigProfiles.Current.OutOfRangeText + FormatMHz(hz) + " MHz");
                return false;
            }
            char code = RigProfiles.Current.MapMode(ModeCode(mode, hz)); // FT-991A: unverändert
            string what = FormatMHz(hz) + " MHz" + (code != '\0' ? " " + RigProfiles.ModeName(code) : "") + (string.IsNullOrEmpty(reason) ? "" : " (" + reason + ")");
            // Als eine Einheit senden: der CAT-Thread schickt MA/MD/FA direkt hintereinander und liest danach zurück.
            // Reihenfolge wichtig: erst Betriebsart, dann Frequenz. Der FT-991A verschiebt beim Moduswechsel
            // (z. B. CW-U -> USB) die VFO-Frequenz um die CW-Ablage (~700 Hz) – mit FA zuletzt bleibt die Frequenz exakt.
            bool fromMemory = last != null && last.Valid && last.State != '0';
            char target = code != '\0' ? code : last != null && last.Valid ? last.Mode : '\0';
            bool icom = TxShift.CanClear(RigProfiles.Current), fm = target == '\0' || "4ABEVW".IndexOf(target) >= 0;
            // Icom immer in den VFO-Betrieb (07): Einen am Gerät aufgerufenen Speicherkanal meldet es nicht
            string cmd = (fromMemory || icom ? "MA;" : "") + (code != '\0' ? "MD0" + code + ";" : "") + "FA" + hz.ToString("D9") + ";" + (icom && !fm ? TxShift.Command + (fromMemory || digital ? "0;" : "1;") : "");
            l.Enqueue(cmd, (fromMemory ? L.F("Speicher → VFO-A (für {0})", what) : "QSY " + what));
            Commanded?.Invoke(hz);
            return true;
        }

        // ------------------------------------------------------------ Abstimmen (Kopfanzeige, Live-Reiter)

        private long pendingHz;
        private DateTime pendingAt;
        private System.Windows.Forms.Timer sendTimer;

        /// <summary>Neue Zielfrequenz zum sofortigen Anzeigen (vor der Rückmeldung des Geräts); 0 = keine.</summary>
        public event Action<long> FrequencyPreview;

        /// <summary>Das Programm hat eine Frequenz eingestellt (Tune, SetFrequencyQuick), egal aus welchem Reiter. Kommt vor der Rückmeldung des Geräts.</summary>
        internal event Action<long> Commanded;

        /// <summary>Der Suchlauf über die Speicherkanäle beginnt oder ein Kanal wird aufgerufen: Abläufe, die selbst abstimmen (Satelliten), geben das Gerät ab.</summary>
        internal void ScanStarting(long hz) { pendingHz = 0; Commanded?.Invoke(hz); }

        /// <summary>Angezeigte Frequenz: beim schnellen Abstimmen das Ziel, sonst der Gerätestand.</summary>
        public long DisplayFrequencyHz
        {
            get { return pendingHz > 0 && (DateTime.Now - pendingAt).TotalSeconds < 1.5 ? pendingHz : CurrentFrequencyHz; }
        }

        /// <summary>
        /// Schnelles Abstimmen (Mausrad, −/+): nur die Frequenz, ohne Protokollzeile und Rücklesen; mehrere Schritte kurz
        /// hintereinander werden zusammengefasst (es geht nur der letzte an das Gerät). Im Speicherbetrieb wie Tune (erst VFO).
        /// </summary>
        public bool SetFrequencyQuick(long hz)
        {
            var l = live();
            if (l == null || !l.Running) { Say(L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.")); return false; }
            if (l.Transmitting || !InRxRange(hz)) return false;
            if (last != null && last.Valid && last.State != '0') return Tune(hz, null, L.T("Abstimmen"));
            pendingHz = hz; pendingAt = DateTime.Now;
            if (sendTimer == null)
            {
                sendTimer = new System.Windows.Forms.Timer { Interval = 60 };
                sendTimer.Tick += (s, e) =>
                {
                    sendTimer.Stop();
                    var lc = live();
                    if (lc != null && lc.Running && pendingHz > 0) lc.Enqueue("FA" + pendingHz.ToString("D9") + ";", LiveController.Quiet + "QSY");
                };
            }
            sendTimer.Stop(); sendTimer.Start();
            var h = FrequencyPreview; if (h != null) h(pendingHz);
            Commanded?.Invoke(hz);
            return true;
        }

        /// <summary>Um delta Hz abstimmen, ausgehend von der angezeigten Frequenz.</summary>
        public bool StepFrequency(long deltaHz)
        {
            long f = DisplayFrequencyHz;
            return f > 0 && SetFrequencyQuick(f + deltaHz);
        }

        /// <summary>Nur die Betriebsart wechseln; die Frequenz bleibt exakt (FA wird nach MD0 erneut gesetzt).</summary>
        public bool SetMode(string mode)
        {
            long f = DisplayFrequencyHz;
            if (f <= 0) { Say(L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.")); return false; }
            return Tune(f, mode, L.T("Betriebsart"));
        }

        /// <summary>Empfangsbereich des aktiven Geräts (FT-991A: 30 kHz–56 MHz, 118–164 MHz, 420–470 MHz).</summary>
        public static bool InRxRange(long hz)
        {
            return RigProfiles.Current.InRxRange(hz);
        }

        /// <summary>Weit über jedem Gerät; schützt vor Überlauf bei überlangen Eingaben.</summary>
        private const long MaxInputHz = 1_000_000_000_000;

        /// <summary>
        /// Frequenzeingabe in Hz umrechnen, 0 = ungültig. Ohne Einheit gilt: bis 999 = MHz („7“, „145,5“, „7.074“),
        /// ab 1000 = kHz („7074“, „14230,5“, „14.230,5“), ab 1 000 000 = Hz. „145.600.00“ wie am Gerät angezeigt.
        /// Mit Einheit: „7074 kHz“, „7,074 MHz“, „7074000 Hz“. Ab 1 THz gilt die Eingabe als ungültig.
        /// </summary>
        public static long ParseFrequency(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            string s = text.Trim().ToLowerInvariant().Replace(" ", "").Replace(" ", "");
            double unit = 0;
            if (s.EndsWith("mhz")) { unit = 1e6; s = s.Substring(0, s.Length - 3); }
            else if (s.EndsWith("khz")) { unit = 1e3; s = s.Substring(0, s.Length - 3); }
            else if (s.EndsWith("hz")) { unit = 1; s = s.Substring(0, s.Length - 2); }
            if (s.Length == 0 || s.Any(c => !char.IsAsciiDigit(c) && c != '.' && c != ',')) return 0;
            int dots = s.Count(c => c == '.'), commas = s.Count(c => c == ',');
            if (commas > 1) return 0;
            if (dots >= 2 && commas == 0 && unit == 0)
            {
                // Geräteformat MHz.kHz.10Hz, z. B. 145.600.00, oder mit einzelnen Hz 145.600.000 (FormatDial)
                var p = s.Split('.');
                if (p.Length != 3 || p[1].Length != 3 || p[2].Length > 3 || p[0].Length == 0) return 0;
                if (!long.TryParse(p[0], out long mhz) || mhz >= MaxInputHz / 1000000) return 0;
                return mhz * 1000000 + long.Parse(p[1]) * 1000 + long.Parse(p[2].PadRight(3, '0'));
            }
            if (commas == 1) s = s.Replace(".", "").Replace(',', '.'); // deutsch: Punkt = Tausender, Komma = Dezimal
            else if (dots > 1) return 0;
            double v;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) || v <= 0) return 0;
            if (unit == 0) unit = v < 1000 ? 1e6 : v < 1000000 ? 1e3 : 1;
            if (v * unit >= MaxInputHz) return 0;
            return (long)Math.Round(v * unit / 10) * 10; // Gerät stimmt in 10-Hz-Schritten ab
        }

        /// <summary>CAT-Modecode (MD0x) zur Betriebsart; '\0' = nicht ändern.</summary>
        public static char ModeCode(string mode, long hz)
        {
            if (string.IsNullOrEmpty(mode)) return '\0';
            switch (mode.Trim().ToUpperInvariant())
            {
                case "LSB": return '1';
                case "USB": return '2';
                case "SSB": return hz < 10000000 ? '1' : '2';
                case "CW": case "CW-U": return '3';
                case "CW-L": return '7';
                case "FM": return '4';
                case "FM-N": return 'B';
                case "AM": return '5';
                case "AM-N": return 'D';
                case "RTTY": case "RTTY-LSB": return '6';
                case "RTTY-USB": return '9';
                case "DATA": case "DATA-USB": case "DIGI": return 'C';
                case "DATA-LSB": return '8';
                case "DATA-FM": return 'A';
                case "C4FM": return 'E';
                case "WFM": return 'W';     // IC-R8500, IC-705, IC-7110
                case "DV": return 'V';      // IC-705, IC-7110
                case "DATA-AM": return 'Z'; // IC-7300, IC-705, IC-7110
                default: return '\0';
            }
        }

        /// <summary>Wie am Gerät: MHz.kHz.10 Hz, z. B. 145.625.00. Einzelne Hz stehen als dritte Ziffer dahinter, damit beim Einstellen nichts verloren geht.</summary>
        public static string FormatDial(long hz)
        {
            long rest = hz % 1000;
            return hz / 1000000 + "." + (hz / 1000 % 1000).ToString("000") + "." + (rest % 10 == 0 ? (rest / 10).ToString("00") : rest.ToString("000"));
        }

        public static string FormatMHz(long hz)
        {
            return (hz / 1000000.0).ToString("0.000###", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        }

        internal void Say(string s)
        {
            var h = Info; if (h != null) h(s);
        }
    }
}
