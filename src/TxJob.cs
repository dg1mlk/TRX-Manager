#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>
    /// Ein einzelner Sendedurchgang (digitale Betriebsarten oder Knopf „TX“, siehe Voice). Er läuft auf dem Thread des LiveControllers, dem die Verbindung gehört:
    /// Betriebsart/Frequenz vorbereiten, tasten, auf das Ende warten, zurück auf Empfang, Betriebsart wiederherstellen.
    /// Der Ton kommt von außen (Keyed → Ton abspielen → Release). Unabhängig davon endet das Senden spätestens nach der in
    /// Prepare genannten Dauer; diese Grenze überwacht der Thread der Verbindung selbst.
    /// </summary>
    public sealed class TxJob
    {
        /// <summary>Längste erlaubte Sendezeit eines Durchgangs (WSPR braucht 111 s).</summary>
        public const double HardLimitSeconds = 125;
        /// <summary>SSTV: ein ganzes Bild in PD 120 dauert 127 s.</summary>
        public const double PictureLimitSeconds = 135;
        /// <summary>Knopf „TX“: Nach dieser Zeit geht das Gerät von selbst zurück auf Empfang.</summary>
        public const double VoiceLimitSeconds = 180;

        /// <summary>Von Hand getastet: Betriebsart und Frequenz bleiben, der Ton kommt vom Mikrofon bzw. dem am Gerät gewählten Eingang.</summary>
        public bool Manual;
        /// <summary>
        /// Taste PTT: wie Manual, aber der Ton kommt vom Mikrofon am PC über WLAN. Dafür geht das Gerät während des Sendens in den Datenmodus derselben
        /// Betriebsart (USB → USB-D), denn nur dort hört es auf DATA MOD. Das Gerätemenü bleibt unverändert, das Handmikrofon auch.
        /// </summary>
        public bool PcMicrophone;
        /// <summary>Taste PTT: Es wird SSB gesendet, der Sprachprozessor des Programms darf arbeiten. Setzt der LiveController vor dem Tasten.</summary>
        internal volatile bool Ssb;
        /// <summary>Rufton 1750 Hz oder DTMF-Folge für Relais: nur in FM.</summary>
        public bool ToneBurst;
        /// <summary>Satellit: Umsetzer mit diesem CTCSS-Ton einschalten (Zehntel Hertz, SO-50), 0 = normales Senden.</summary>
        internal int ArmTone;
        /// <summary>Träger mit Ton zum Einschalten eines Umsetzers; endet von selbst.</summary>
        internal const double ArmSeconds = 2;
        internal static TxJob SatelliteArm(int tone) { var job = Voice(); job.Name = "CTCSS"; job.ArmTone = tone; job.Prepare = _ => ArmSeconds; return job; }
        /// <summary>SSTV-Bild: etwas längere Zeitgrenze.</summary>
        public bool Picture;
        internal double MaxSeconds { get { return Manual ? VoiceLimitSeconds : Picture ? PictureLimitSeconds : HardLimitSeconds; } }

        /// <summary>Durchgang für den Knopf „TX“: sendet bis Release, höchstens VoiceLimitSeconds.</summary>
        public static TxJob Voice() { return new TxJob { Name = "TX", Manual = true, Prepare = _ => VoiceLimitSeconds }; }

        /// <summary>Durchgang für die Taste „PTT“ im Live-Reiter.</summary>
        public static TxJob PcVoice() { return new TxJob { Name = "PTT", Manual = true, PcMicrophone = true, NetworkAudio = true, Prepare = _ => VoiceLimitSeconds }; }

        /// <summary>Durchgang für den Knopf „Rufton 1750 Hz“: derselbe Weg wie PTT, endet von selbst; die Grenze greift nur, falls der Ton hängt.</summary>
        public static TxJob RepeaterCall() { var job = PcVoice(); job.Name = "1750 Hz"; job.ToneBurst = true; job.Prepare = _ => 5; return job; }

        /// <summary>Durchgang für eine DTMF-Folge dieser Länge: wie der Rufton; die Grenze greift nur, falls der Ton hängt.</summary>
        public static TxJob Dtmf(double seconds) { var job = PcVoice(); job.Name = "DTMF"; job.ToneBurst = true; job.Prepare = _ => seconds + 4; return job; }

        /// <summary>Kurzname für das Protokoll, z. B. „FT8“.</summary>
        public string Name = "";
        /// <summary>Tonbereich des Signals in Hz (für die Prüfung der Bandgrenzen).</summary>
        public double LowHz, HighHz;
        /// <summary>Nur oberes Seitenband zulassen (FT8, FT4, WSPR).</summary>
        public bool UsbOnly;
        /// <summary>Der Ton kommt über WLAN: Meldet das Gerät einen anderen Modulationseingang, wird nicht getastet.</summary>
        public bool NetworkAudio;
        /// <summary>Einmessen: Leistung und Mic Gain bleiben bis zum Ende gleich, sonst passt der gefundene Pegel nicht.</summary>
        public bool FixedPower;
        /// <summary>CW: Tonhöhe. Steht das Gerät in CW, wird so umgestellt, dass der Ton genau auf der angezeigten Frequenz liegt.</summary>
        public int CwToneHz;
        /// <summary>Frühester Zeitpunkt zum Tasten (PC-Uhr, UTC); DateTime.MinValue = sofort.</summary>
        public DateTime KeyAtUtc = DateTime.MinValue;
        /// <summary>Angezeigte Frequenz, für die der Durchgang vorgemerkt wurde; steht das Gerät inzwischen woanders, wird nicht getastet. 0 = nicht prüfen.</summary>
        public long ExpectedHz;
        /// <summary>FT8, FT4: spätester Zeitpunkt zum Tasten (PC-Uhr, UTC); danach fehlte zu viel vom Anfang, es wird nicht mehr getastet.</summary>
        public DateTime LatestKeyUtc = DateTime.MaxValue;
        /// <summary>Es war zu spät für den Takt.</summary>
        internal static string TooLateText { get { return L.T("Nicht gesendet: Für diesen Takt war es zu spät. Bitte noch einmal „Senden“ drücken."); } }
        /// <summary>Zu spät erst durch das Umschalten: Das Gerät war schon auf Senden, ohne Ton.</summary>
        internal static string SlowKeyingText { get { return L.T("Abgebrochen: Das Umschalten auf Senden hat zu lange gedauert. Das Gerät war kurz ohne Ton auf Senden. Bitte noch einmal „Senden“ drücken."); } }
        /// <summary>Vor dem Tasten: Signal für dieses Seitenband bereitstellen (true = unteres). Ergebnis: höchste Sendezeit in Sekunden.</summary>
        public Func<bool, double>? Prepare;
        /// <summary>Gerät ist auf Senden. Darf nicht warten (läuft auf dem Thread der Verbindung).</summary>
        public Action? Keyed;

        /// <summary>Hinweis während des Sendens (Gerät meldet keine Leistung), null = erledigt. Darf nicht warten.</summary>
        internal Action<string?>? Notice;

        internal readonly ManualResetEvent ReleaseSignal = new ManualResetEvent(false);
        private readonly TaskCompletionSource<TxResult> done = new TaskCompletionSource<TxResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Senden beenden (Ton zu Ende oder Abbruch). Vor dem Tasten: gar nicht erst senden.</summary>
        public void Release() { ReleaseSignal.Set(); }
        internal bool Released { get { return ReleaseSignal.WaitOne(0); } }

        /// <summary>Endet, wenn das Gerät wieder auf Empfang ist bzw. der Durchgang nicht zustande kam.</summary>
        public Task<TxResult> Completion { get { return done.Task; } }
        internal void Complete(TxResult r) { done.TrySetResult(r); }
    }

    /// <summary>Vor dem Tasten fehlte eine Antwort des Geräts, oder sie kam zu spät.</summary>
    internal sealed class TxMissedException : InvalidOperationException { internal TxMissedException(string message) : base(message) { } }

    /// <summary>Ergebnis eines Sendedurchgangs.</summary>
    public sealed class TxResult
    {
        /// <summary>Das Gerät war (vermutlich) auf Senden.</summary>
        public bool WasKeyed;
        /// <summary>null = ohne Fehler beendet.</summary>
        public string? Error;
        /// <summary>true: Das Gerät hat die Rückkehr auf Empfang nicht bestätigt – am Gerät nachsehen!</summary>
        public bool MayStillTransmit;
        /// <summary>Nicht getastet, weil das Gerät nicht oder nicht rechtzeitig geantwortet hat: Ein neuer Versuch im nächsten Takt kann gelingen.</summary>
        public bool Missed;
        /// <summary>Durch die Zeitbegrenzung beendet.</summary>
        public bool TimedOut;
    }

    /// <summary>Was vor dem Senden am Gerät einzustellen ist. Digital wird nur im Datenmodus gesendet: sonst käme der Ton vom Mikrofon.</summary>
    public sealed class TxPlan
    {
        public char Mode;
        public long DialHz;
        public bool Lsb;
        public string? Error;

        /// <summary>Amateurfunkbänder (Hz), IARU-Region 1 bzw. deutscher Frequenzplan. Außerhalb wird nicht gesendet.</summary>
        private static readonly double[,] Bands =
        {
            { 135700, 137800 }, { 472000, 479000 }, { 1810000, 2000000 }, { 3500000, 3800000 }, { 5351500, 5366500 }, { 7000000, 7200000 },
            { 10100000, 10150000 }, { 14000000, 14350000 }, { 18068000, 18168000 }, { 21000000, 21450000 }, { 24890000, 24990000 },
            { 28000000, 29700000 }, { 50000000, 52000000 }, { 144000000, 146000000 }, { 430000000, 440000000 }
        };

        public static bool InHamBand(double lowHz, double highHz)
        {
            for (int i = 0; i < Bands.GetLength(0); i++)
                if (lowHz >= Bands[i, 0] && highHz <= Bands[i, 1]) return true;
            return false;
        }

        /// <summary>
        /// Knopf „TX“: nichts umstellen, nur prüfen, ob das Signal in dieser Betriebsart ganz in einem Amateurfunkband liegt.
        /// Geprüft wird die angezeigte Frequenz; bei Ablage oder Split die wirkliche Sendefrequenz. Speicherkanäle (Relais) sind erlaubt.
        /// </summary>
        private static TxPlan ForManual(RadioStatus st, TxShift? shift)
        {
            var p = new TxPlan { DialHz = st.FrequencyHz, Mode = st.Mode };
            double below, above;
            switch (st.Mode)
            {
                case '1': case '6': case '8': below = 3000; above = 0; break;    // LSB, RTTY-LSB, DATA-LSB
                case '2': case '9': case 'C': below = 0; above = 3000; break;    // USB, RTTY-USB, DATA-USB
                case '3': case '7': below = above = 250; break;                  // CW
                case '5': case 'D': case 'Z': below = above = 3000; break;       // AM, DATA-AM
                case '4': case 'A': below = above = 8000; break;                 // FM, DATA-FM
                case 'B': case 'E': case 'V': below = above = 6250; break;       // FM-N, C4FM, DV
                default:
                    p.Error = L.F("Nicht gesendet: Betriebsart {0}.", RigProfiles.ModeName(st.Mode));
                    return p;
            }
            bool shifted = shift is { Active: true };
            long hz = shifted ? shift!.TxHz : st.FrequencyHz;
            if (shift is { Known: false }) p.Error = L.F("Nicht gesendet: {0}", shift.Problem!);
            else if (hz <= 0) p.Error = L.F("Nicht gesendet: {0} ist am Gerät eingeschaltet, und die Sendefrequenz lässt sich nicht lesen.", shift!.Name);
            else if (!InHamBand(hz - below, hz + above))
                p.Error = L.F("Nicht gesendet: {0} MHz liegt nicht vollständig in einem Amateurfunkband.", RigControl.FormatMHz(hz)) + (shifted ? " (" + shift!.Name + ")" : "");
            return p;
        }

        /// <summary>Taste PTT: zur Betriebsart den passenden Datenmodus; nur in SSB und FM.</summary>
        private static TxPlan WithDataMode(TxPlan p)
        {
            switch (p.Mode)
            {
                case '1': case '8': p.Mode = '8'; p.Lsb = true; break;
                case '2': case 'C': p.Mode = 'C'; break;
                case '4': case 'B': case 'A': p.Mode = 'A'; break; // FM-N: der Filter und damit der schmale Hub bleibt
                default: p.Error = L.F("Nicht gesendet: Mit dem Mikrofon am PC geht das nur in SSB und FM, nicht in {0}.", RigProfiles.ModeName(p.Mode)); break;
            }
            return p;
        }

        /// <summary>Aus dem Stand des Geräts (Betriebsart, Frequenz) den Sendezustand bestimmen.</summary>
        public static TxPlan For(RadioStatus st, TxJob job, TxShift? shift = null)
        {
            if (job.Manual)
            {
                var manual = ForManual(st, shift);
                if (job.ToneBurst && manual.Error == null && manual.Mode != '4' && manual.Mode != 'B' && manual.Mode != 'A') manual.Error = L.F("Nicht gesendet: {0} gibt es nur in FM, nicht in {1}.", job.Name, MemoryFields.ModeText(manual.Mode));
                return job.PcMicrophone && manual.Error == null ? WithDataMode(manual) : manual;
            }
            var p = new TxPlan { DialHz = st.FrequencyHz };
            if (st.State != '0') { p.Error = L.T("Zum Senden bitte in den VFO-Betrieb wechseln (das Gerät steht auf einem Speicherkanal)."); return p; }
            if (shift?.Problem is { } moved) { p.Error = L.F("Nicht gesendet: {0}", moved); return p; }
            switch (st.Mode)
            {
                case '2': case 'C': p.Mode = 'C'; break;                 // USB, DATA-USB
                case '1': case '8': p.Mode = '8'; p.Lsb = true; break;   // LSB, DATA-LSB
                case '3': case '7':                                       // CW: Anzeige = Trägerfrequenz
                    if (job.CwToneHz > 0) { p.Mode = 'C'; p.DialHz = st.FrequencyHz - job.CwToneHz; }
                    break;
            }
            if (p.Mode == '\0' || (p.Lsb && job.UsbOnly))
            {
                p.Error = L.F("{0} lässt sich in der Betriebsart {1} nicht senden – bitte USB bzw. DATA-USB einstellen.", job.Name, RigProfiles.ModeName(st.Mode)).Replace("DATA-USB", RigProfiles.ModeName("DATA-USB"), StringComparison.Ordinal);
                return p;
            }
            double lo = p.Lsb ? p.DialHz - job.HighHz : p.DialHz + job.LowHz, hi = p.Lsb ? p.DialHz - job.LowHz : p.DialHz + job.HighHz;
            if (!InHamBand(lo, hi)) p.Error = L.F("Nicht gesendet: {0} MHz liegt nicht vollständig in einem Amateurfunkband.", RigControl.FormatMHz((long)Math.Round((lo + hi) / 2)));
            return p;
        }
    }
}
