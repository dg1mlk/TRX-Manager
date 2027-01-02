using System;
using Ft991aBackup.Satellites;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    public enum LiveKind { Choice, Level, Fixed }

    /// <summary>Eine Funktion des Funktionsmenüs (Taste F(M-LIST)), die per CAT gelesen und gesetzt wird.</summary>
    public sealed class LiveFunc
    {
        public string Key, Label, Hint, Group;
        /// <summary>Lesebefehl ohne ';', z. B. "PC" oder "GT0".</summary>
        public string ReadCmd;
        /// <summary>Präfix der Antwort und des Set-Befehls, z. B. "PC" oder "AC00".</summary>
        public string Prefix;
        public LiveKind Kind;
        /// <summary>Auswahl: Wert → Anzeige.</summary>
        public string[][] Options;
        public int Min, Max, Digits;
        /// <summary>Schrittweite für Regler und Mausrad (IF-Shift: 20 Hz).</summary>
        public int Step = 1;
        /// <summary>Mit Vorzeichen senden (IF-Shift: IS0+0120;).</summary>
        public bool Signed;
        /// <summary>Wert vor dem Senden auf eine gültige Stufe bringen (Bandbreite je Betriebsart).</summary>
        public Func<int, int> Clamp;
        public Func<int, string> Format;
        /// <summary>Gelesenen Wert vereinheitlichen (z. B. AGC AUTO-FAST → AUTO).</summary>
        public Func<string, string> Normalize;
        /// <summary>Wert, den die Simulation anfangs liefert.</summary>
        public string SimDefault;
        /// <summary>Nicht in den Spalten des Live-Reiters zeigen (eigene Bedienung, z. B. im Band-Scope).</summary>
        public bool Hidden;
        /// <summary>Funktionen, die das Gerät beim Einschalten dieser Funktion abschaltet (z. B. ATT ↔ P.AMP).</summary>
        public string[] Excludes;
        public LiveFunc Exclusive(params string[] keys) { Excludes = keys; return this; }

        /// <summary>Stufen, die das Gerät auf der Frequenz kennt (0 = Frequenz unbekannt: alle).</summary>
        public string[][] OptionsAt(long hz)
        {
            return hz <= 0 ? Options : Options.Where(o => RigProfiles.Current.Offers(Key, o[0], hz)).ToArray();
        }

        /// <summary>Anzeige auf der Frequenz: Gibt es dort nur eine Vorverstärkerstufe, heißt sie „P.AMP“ statt „P.AMP1“.</summary>
        public string DisplayAt(string value, long hz)
        {
            return Key == "AMP" && value == "1" && Options.Length > 2 && OptionsAt(hz).Length == 2 ? Label : Display(value);
        }

        public string Display(string value)
        {
            if (value == null) return "…";
            if (value == "?") return "–";
            if (Kind == LiveKind.Choice)
            {
                var o = Options.FirstOrDefault(x => x[0] == value);
                return o != null ? o[1] : value;
            }
            int v;
            if (int.TryParse(value.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                return Format != null ? Format(v) : v.ToString(CultureInfo.InvariantCulture);
            return value;
        }

        /// <summary>
        /// Nächster Wert der Tasten − und + am Regler (direction ±1): so weit, dass sich die Anzeige um einen Schritt ändert.
        /// Gehören mehrere Gerätewerte zum selben Text (0–255 als Prozent), der mittlere davon, damit das Gerät beim Runden nicht zurückfällt.
        /// </summary>
        public int Next(int value, int direction)
        {
            if (Key == "WIDTH") return FilterWidth.Next(value, direction);
            int step = direction * Math.Max(1, Step);
            Func<int, string> text = v => Display(v.ToString(CultureInfo.InvariantCulture));
            string now = text(value);
            int first = value;
            do first += step; while (first >= Min && first <= Max && text(first) == now);
            if (first < Min) return Min;
            if (first > Max) return Max;
            int last = first;
            while (last + step >= Min && last + step <= Max && text(last + step) == text(first)) last += step;
            if (last + step < Min) return Min;
            if (last + step > Max) return Max;
            return first + (last - first) / step / 2 * step;
        }

        public string SetCommand(string value)
        {
            if (Kind == LiveKind.Level)
            {
                int v = Math.Max(Min, Math.Min(Max, int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)));
                if (Step > 1) v = (int)Math.Round(v / (double)Step) * Step;
                if (Clamp != null) v = Clamp(v);
                string digits = Math.Abs(v).ToString(new string('0', Digits), CultureInfo.InvariantCulture);
                value = Signed ? (v < 0 ? "-" : "+") + digits : v.ToString(new string('0', Digits), CultureInfo.InvariantCulture);
            }
            return Prefix + value + ";";
        }

        public bool IsOn(string value)
        {
            if (Kind != LiveKind.Choice || value == null) return false;
            var o = Options.FirstOrDefault(x => x[0] == value);
            return o != null && o[1] != "OFF" && o[1] != "AUS" && Options.Length <= 2;
        }
    }

    public static class LiveFuncs
    {
        public static readonly string[] Tones =
        {
            "67,0", "69,3", "71,9", "74,4", "77,0", "79,7", "82,5", "85,4", "88,5", "91,5", "94,8", "97,4", "100,0", "103,5", "107,2",
            "110,9", "114,8", "118,8", "123,0", "127,3", "131,8", "136,5", "141,3", "146,2", "151,4", "156,7", "159,8", "162,2", "165,5",
            "167,9", "171,3", "173,8", "177,3", "179,9", "183,5", "186,2", "189,9", "192,8", "196,6", "199,5", "203,5", "206,5", "210,7",
            "218,1", "225,7", "229,1", "233,6", "241,8", "250,3", "254,1"
        };

        private static string[][] OnOff(string off, string on) { return new[] { new[] { off, "OFF" }, new[] { on, "ON" } }; }

        private static LiveFunc Toggle(string group, string key, string label, string hint, string cmd, string off = "0", string on = "1", string prefix = null)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = prefix ?? cmd, Kind = LiveKind.Choice, Options = OnOff(off, on), SimDefault = off };
        }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int min, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = min, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        public const string GSend = "Senden", GRx = "Empfang und Filter", GFm = "FM, Relais und Anzeige", GCw = "CW";

        /// <summary>Funktionen des aktiven Geräts (RigProfiles.Current); beim FT-991A genau die Liste unten.</summary>
        public static List<LiveFunc> All { get { return RigProfiles.Current.LiveFuncs; } }

        /// <summary>Alle Funktionen des FT-991A; Befehle laut FT-991A CAT Operation Reference Manual.</summary>
        public static readonly List<LiveFunc> Ft991a = new List<LiveFunc>
        {
            Level(GSend, "PWR", "RF PWR", "Sendeleistung", "PC", 5, 100, 3, v => v + " W", 50),
            Level(GSend, "MICG", "MIC GAIN", "Mikrofonverstärkung", "MG", 0, 100, 3, null, 30),
            // Handbuch: 1 = OFF, 2 = ON – das Gerät antwortet und erwartet aber 0 = OFF, 1 = ON (bekannter Fehler im CAT-Handbuch)
            Toggle(GSend, "PROC", "PROC", "Sprachprozessor", "PR0"),
            Level(GSend, "PROCL", "PROC-Pegel", "Pegel des Sprachprozessors", "PL", 0, 100, 3, null, 50),
            Toggle(GSend, "MICEQ", "MIC-EQ", "Mikrofon-Equalizer", "PR1"),
            Toggle(GSend, "VOX", "VOX", "Sprachsteuerung", "VX"),
            Toggle(GSend, "MONI", "MONI", "Mithören", "ML0", "000", "001"),
            Level(GSend, "MONIL", "MONI-Pegel", "Mithörlautstärke", "ML1", 0, 100, 3, null, 50),

            // AF GAIN = Lautstärke (Knopf AF am Gerät), CAT AG0 000–255; angezeigt in Prozent
            Level(GRx, "AF", "AF GAIN", "Lautstärke", "AG0", 0, 255, 3, v => (int)Math.Round(v * 100.0 / 255) + " %", 80),
            Choice(GRx, "AGC", "AGC", "Regelzeit", "GT0",
                new[] { new[] { "4", "AUTO" }, new[] { "1", "FAST" }, new[] { "2", "MID" }, new[] { "3", "SLOW" }, new[] { "0", "OFF" } }, "4"),
            Toggle(GRx, "DNR", "DNR", "Rauschminderung", "NR0"),
            Level(GRx, "DNRL", "DNR-Stufe", "1–15", "RL0", 1, 15, 2, null, 5),
            Toggle(GRx, "DNF", "DNF", "Auto-Notch", "BC0"),
            Toggle(GRx, "NB", "NB", "Störaustaster", "NB0"),
            Level(GRx, "NBL", "NB-Stufe", "0–10", "NL0", 0, 10, 3, null, 5),
            Toggle(GRx, "NOTCH", "NOTCH", "manueller Notch", "BP00", "000", "001"),
            Toggle(GRx, "CONT", "CONT", "Contour", "CO00", "0000", "0001"),
            Toggle(GRx, "APF", "APF", "Audio-Peak-Filter (CW)", "CO02", "0000", "0001"),
            Toggle(GRx, "NAR", "NAR", "schmales Filter", "NA0"),
            new LiveFunc { Group = GRx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                Min = 0, Max = 21, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "00" },
            new LiveFunc { Group = GRx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                Min = -1200, Max = 1200, Digits = 4, Step = 20, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
            Choice(GRx, "AMP", "IPO / AMP", "Vorverstärker", "PA0", new[] { new[] { "0", "IPO" }, new[] { "1", "AMP1" }, new[] { "2", "AMP2" } }, "1"),
            Toggle(GRx, "ATT", "ATT", "Abschwächer", "RA0"),

            Level(GFm, "SQL", "SQL", "Rauschsperre", "SQ0", 0, 100, 3, null, 20),
            Choice(GFm, "TONE", "TONE / DCS", "Ton-Modus", "CT0",
                new[] { new[] { "0", "OFF" }, new[] { "2", "ENC" }, new[] { "1", "TSQ" }, new[] { "4", "DCS-ENC" }, new[] { "3", "DCS" } }, "2"),
            Choice(GFm, "TFREQ", "Tonfrequenz", "CTCSS", "CN00",
                Tones.Select((t, i) => new[] { i.ToString("000", CultureInfo.InvariantCulture), t + " Hz" }).ToArray(), "008"),
            Choice(GFm, "RPT", "Ablage", "nur FM", "OS0", new[] { new[] { "0", "SIMP" }, new[] { "1", "+" }, new[] { "2", "−" } }, "0"),
            Choice(GFm, "METER", "METER", "Anzeige", "MS",
                new[] { new[] { "3", "SWR" }, new[] { "2", "PO" }, new[] { "1", "ALC" }, new[] { "0", "COMP" }, new[] { "4", "ID" }, new[] { "5", "VDD" } }, "3"),
            new LiveFunc { Group = GFm, Key = "TUNER", Label = "TUNER", Hint = L.T("Antennentuner"), ReadCmd = "AC", Prefix = "AC00", Kind = LiveKind.Choice, Options = OnOff("0", "1"), SimDefault = "0" },
            new LiveFunc { Group = GFm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – mit dem Knopf TX oben rechts"), Kind = LiveKind.Fixed },

            Toggle(GCw, "KEYER", "KEYER", "Elbug", "KR"),
            Toggle(GCw, "BKIN", "BK-IN", "Break-in", "BI"),
            Level(GCw, "SPEED", "SPEED", "Tempo", "KS", 4, 60, 3, v => v + " WPM", 20),
            Level(GCw, "PITCH", "PITCH", "Tonhöhe", "KP", 0, 75, 2, v => (300 + v * 10) + " Hz", 40),
        };

        static LiveFuncs()
        {
            // AGC: gelesen werden auch AUTO-FAST/-MID/-SLOW (4–6)
            Ft991a.First(f => f.Key == "AGC").Normalize = v => v == "5" || v == "6" ? "4" : v;
        }

        public static LiveFunc ByKey(string key) { return All.FirstOrDefault(f => f.Key == key); }
    }

    /// <summary>
    /// Hält im Live-Betrieb die CAT-Verbindung offen: liest regelmäßig Zustand und Funktionen und führt Befehle aus der Warteschlange aus.
    /// Jeder Lauf ist eine eigene Sitzung mit eigenem Abbruchsignal, eigener Warteschlange und eigenem Abschluss; eine neue Sitzung
    /// startet erst, wenn die vorige wirklich beendet ist und ihre Verbindung freigegeben hat.
    /// </summary>
    public sealed partial class LiveController
    {
        /// <summary>Ein Live-Lauf. Befehle, Reglerwerte und Ein-/Ausschaltwünsche gehören zur Sitzung und gehen mit ihr verloren.</summary>
        private sealed class Session
        {
            public readonly int Id;
            public volatile bool Stop;
            public readonly CancellationTokenSource Cancel = new CancellationTokenSource();
            public readonly ConcurrentQueue<string> Commands = new ConcurrentQueue<string>();
            /// <summary>Neueste Reglerwerte beim Ziehen (je Funktion nur der letzte) – gehen vor der Warteschlange raus.</summary>
            public readonly Dictionary<string, string> LiveLatest = new Dictionary<string, string>();
            /// <summary>Ein Befehl ging ans Gerät: Filter gleich neu lesen (nur CAT-Thread).</summary>
            public bool FilterStale;
            /// <summary>Betriebsart oder Kanal wurde umgestellt: Die zuletzt gelesene Betriebsart gilt nicht mehr als Ersatz für eine verlorene Antwort.</summary>
            public bool ModeStale;
            public readonly Dictionary<string, Deadline> HoldUntil = new Dictionary<string, Deadline>();
            /// <summary>Weckt die Leseschleife, sobald etwas zu senden ist (statt bis zu 120 ms zu warten).</summary>
            public readonly AutoResetEvent Wake = new AutoResetEvent(false);
            /// <summary>Wird gesetzt, wenn der Thread beendet und die Verbindung freigegeben ist.</summary>
            public readonly TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            /// <summary>Sendebandbreite ist für eine DXpedition eingestellt: am Ende der Sitzung zurück. Nur aus dem Thread der Sitzung.</summary>
            public bool TxBandOn;
            public volatile bool PowerOnRequested, PowerOffRequested;
            public volatile bool LiveOk;
            /// <summary>VOX wurde beim Senden eingeschaltet: geht erst nach dem Durchgang ans Gerät, nach der Prüfung der Sendefrequenz.</summary>
            public volatile bool VoxAfterTx;
            /// <summary>Exklusive Geräteoperationen (Lesen, Schreiben, Verbindungsprüfung), ausgeführt vom Thread der Sitzung.</summary>
            public readonly ConcurrentQueue<Exclusive> Exclusives = new ConcurrentQueue<Exclusive>();
            /// <summary>Eine exklusive Operation läuft: keine Befehle aus den Reitern annehmen.</summary>
            public volatile bool ExclusiveActive;
            /// <summary>Sendedurchgang (höchstens einer), ausgeführt vom Thread der Sitzung.</summary>
            public TxJob Tx;
            /// <summary>Suchlauf über die Speicherkanäle, null = keiner.</summary>
            public volatile ChannelScan Scan;
            /// <summary>Sitzung nur für eine exklusive Operation (ohne Live-Betrieb): danach Verbindung schließen.</summary>
            public Exclusive OneShot;
            public Thread Thread;
            public Session(int id) { Id = id; }
            public bool Ended { get { return Done.Task.IsCompleted; } }
        }

        /// <summary>Exklusive Geräteoperation: läuft auf dem Thread, dem die Verbindung gehört; Polling ruht währenddessen.</summary>
        private sealed class Exclusive
        {
            public Action<Ft991a> Work;
            public Action<string> Log;
            /// <summary>Abbruch dieser Operation (auch schon vor oder während des Verbindungsaufbaus angefordert).</summary>
            public volatile bool Canceled;
            public readonly CancellationTokenSource OpenCancel = new CancellationTokenSource();
            /// <summary>Verbundene Sitzung der Operation, sobald vorhanden (für Abbruch zwischen Protokollschritten).</summary>
            public volatile Ft991a Radio;
            public void ThrowIfCanceled() { if (Canceled) throw new OperationCanceledException(L.T("Vom Benutzer abgebrochen.")); }
            public readonly TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private readonly Func<CancellationToken, ICatTransport> open;
        private readonly Action<string> log;
        private readonly object gate = new object();
        private volatile Session session;
        private int sessionIds;
        private int next;

        public event Action<RadioStatus> StatusChanged;
        public event Action<string, string> ValueChanged;
        public event Action<bool, string> StateChanged;
        /// <summary>Gerät ein (true) oder aus bzw. stumm (false). Aus dem CAT-Thread.</summary>
        public event Action<bool> PowerChanged;

        /// <summary>Letzter bekannter Zustand: true = Gerät antwortet, false = aus oder stumm, null = noch unbekannt.</summary>
        public bool? RadioOn { get; private set; }

        /// <summary>Kennung der aktuellen (oder zuletzt gelaufenen) Sitzung; 0 = noch keine.</summary>
        public int SessionId { get { var s = session; return s == null ? 0 : s.Id; } }

        /// <summary>Gerät einschalten (Weckzeichen und Einschaltbefehl des Geräts). Geht nur, solange der Live-Betrieb den Port hält.</summary>
        public void RequestPowerOn() { var s = Active; if (s == null) return; s.PowerOnRequested = true; s.Wake.Set(); }

        /// <summary>Gerät ausschalten.</summary>
        public void RequestPowerOff() { var s = Active; if (s == null) return; s.PowerOffRequested = true; s.Wake.Set(); }

        private void SetPower(Session s, bool on)
        {
            if (RadioOn == on) return;
            RadioOn = on;
            if (s != session) return;
            var h = PowerChanged; if (h != null) h(on);
        }

        /// <summary>Das Gerät hat die letzte Rückkehr auf Empfang noch nicht bestätigt. MainForm setzt hier den Stand des Geräts ein, der auch neue Verbindungen überdauert.</summary>
        public PendingRelease Release = new PendingRelease();

        /// <summary>
        /// Nach einem Abriss beim Senden kann das Gerät noch auf Sendung sein: bei Kontakt als Erstes zurück auf Empfang, bis es das bestätigt.
        /// false = weiterhin offen.
        /// </summary>
        private bool SettleRelease(Session s, Ft991a radio, int tries)
        {
            if (!Release.Open) return true;
            if (!Unkey(radio, tries)) return false;
            Release.Set(false);
            log("▼ " + L.T("Das Gerät hat die Rückkehr auf Empfang jetzt bestätigt."));
            Raise(s, true, "Live"); // Anzeige des Knopfs TX zurücksetzen
            return true;
        }

        /// <summary>Kurz prüfen, ob das Gerät antwortet, und dann wie beim Start verbinden (Auto-Information aus).</summary>
        private static bool TryConnect(Ft991a radio)
        {
            if (radio.QueryFast("ID;", "ID") == null) return false;
            try { radio.Connect(); return true; }
            catch (System.IO.IOException) { return false; }
        }

        /// <summary>Laufende, nicht zum Beenden aufgeforderte Sitzung (sonst null).</summary>
        private Session Active { get { var s = session; return s != null && !s.Ended && !s.Stop && !s.ExclusiveActive && s.OneShot == null ? s : null; } }

        /// <summary>Eine Sitzung läuft oder beendet sich noch (dann ist die Verbindung noch nicht frei).</summary>
        public bool Running { get { var s = session; return s != null && !s.Ended; } }

        public LiveController(Func<ICatTransport> opener, Action<string> logger, RigProfile rig = null) : this(ct => opener(), logger, rig) { }

        /// <param name="opener">baut die Verbindung auf; das Abbruchsignal wird bei <see cref="StopAsync"/> ausgelöst</param>
        /// <param name="logger">Protokoll</param>
        /// <param name="rig">Geräteprofil der Verbindung (Funktionen, Ein-/Ausschalten, Portverhalten); fest für alle Sitzungen dieses
        /// Controllers. Standard: das beim Erzeugen aktive Profil (eingefroren).</param>
        public LiveController(Func<CancellationToken, ICatTransport> opener, Action<string> logger, RigProfile rig = null)
        {
            open = opener;
            log = logger;
            this.rig = rig ?? RigProfiles.Current.Freeze();
            ValueChanged += (key, value) => { lock (known) known[key] = value; };
        }

        private readonly RigProfile rig;

        /// <summary>Geräteprofil, mit dem dieser Controller arbeitet.</summary>
        public RigProfile Rig { get { return rig; } }

        /// <summary>Profil für die Meldungen der CAT-Sitzung: bei Icom das der Verbindung; sonst wie bisher der Standard von Ft991a
        /// (Protokolltexte unverändert).</summary>
        private string SilentText { get { return rig.CanSwitchPower ? L.T("Das Gerät antwortet nicht – vermutlich ausgeschaltet. Mit ⏻ oben rechts lässt es sich einschalten.") : rig.NoAnswerText; } }
        private RigProfile MessageProfile { get { return rig is IcomProfile ? rig : null; } }

        private LiveFunc FuncByKey(string key) { return rig.LiveFuncs.FirstOrDefault(f => f.Key == key); }

        public void Start()
        {
            lock (gate)
            {
                if (Running) return; // läuft noch oder beendet sich noch: kein zweiter Thread
                var s = new Session(++sessionIds);
                s.Thread = new Thread(() => Loop(s)) { IsBackground = true, Name = "CAT-Live" };
                session = s;
                s.Thread.Start();
            }
        }

        /// <summary>
        /// Exklusive Geräteoperation in der laufenden Live-Sitzung: die laufende Befehlsgruppe wird abgeschlossen, das Polling ruht,
        /// <paramref name="work"/> läuft auf dem Thread der Sitzung mit eigener, verbundener Sitzung über dieselbe Verbindung
        /// (Protokoll <paramref name="opLog"/>), danach geht der Live-Betrieb weiter. Befehle aus den Reitern werden währenddessen
        /// nicht angenommen. Antwortet das Gerät nicht, endet der Task mit <see cref="RadioSilentException"/>.
        /// </summary>
        public Task RunExclusiveAsync(Action<Ft991a> work, Action<string> opLog)
        {
            var s = session;
            if (s == null || s.Ended || s.Stop || s.OneShot != null) return Task.FromException(new InvalidOperationException(L.T("Live-Betrieb läuft nicht.")));
            EndScan(s, L.T("Das Gerät wird gelesen oder beschrieben."));
            var x = new Exclusive { Work = work, Log = opLog };
            currentOp = x;
            s.Exclusives.Enqueue(x);
            s.Wake.Set();
            if (s.Ended) FailPending(s); // gerade beendet: nicht ewig warten
            return x.Done.Task;
        }

        /// <summary>
        /// Exklusive Geräteoperation ohne Live-Betrieb: Verbindung über den Opener aufbauen, verbinden, <paramref name="work"/>
        /// ausführen und die Verbindung wieder schließen – alles auf einem eigenen Thread des Controllers. Läuft bereits eine
        /// Sitzung, endet der Task mit InvalidOperationException.
        /// </summary>
        public Task RunOnceAsync(Action<Ft991a> work, Action<string> opLog)
        {
            lock (gate)
            {
                if (Running) return Task.FromException(new InvalidOperationException(L.T("Live-Betrieb läuft noch.")));
                var x = new Exclusive { Work = work, Log = opLog };
                currentOp = x;
                var s = new Session(++sessionIds) { OneShot = x };
                s.Thread = new Thread(() => OneShotLoop(s)) { IsBackground = true, Name = "CAT-Vorgang" };
                session = s;
                s.Thread.Start();
                return x.Done.Task;
            }
        }

        /// <summary>
        /// Bricht die zuletzt angeforderte exklusive Operation ab (Knopf „Abbrechen“): vor dem Verbindungsaufbau, währenddessen
        /// (Abbruchsignal an den Opener) oder zwischen zwei Protokollschritten. Die Live-Sitzung selbst läuft weiter; spätere
        /// Operationen sind nicht betroffen.
        /// </summary>
        public void CancelExclusive()
        {
            var x = currentOp;
            if (x == null) return;
            x.Canceled = true;
            try { x.OpenCancel.Cancel(); } catch (ObjectDisposedException) { }
            var r = x.Radio; if (r != null) r.CancelRequested = true;
        }
        private volatile Exclusive currentOp;

        /// <summary>Verbundene Sitzung einer Operation setzen; ein schon angeforderter Abbruch wirkt sofort.</summary>
        private static void Attach(Exclusive x, Ft991a radio)
        {
            x.Radio = radio;
            if (x.Canceled) radio.CancelRequested = true;
        }

        // ------------------------------------------------------------ Senden (digitale Betriebsarten, Knopf „TX“)

        /// <summary>Beim Senden mit dem Knopf „TX“ weiter einstellbar (alles andere wartet auf Empfang).</summary>
        private bool processorWarned;

        /// <summary>Digital senden mit eingeschaltetem Sprachprozessor: einmal ins Protokoll, ausschalten muss ihn der Nutzer. Meldet das Gerät den Stand nicht, bleibt es still.</summary>
        private void WarnProcessor(Ft991a radio, char mode)
        {
            if (!rig.ShowsProcessor(mode, true)) return;
            bool on = radio.QueryFast("PR0;", "PR0") == "PR01;";
            if (on && !processorWarned) log("⚠ " + L.T("Der Sprachprozessor ist eingeschaltet und verzerrt digitale Signale. Bitte oben in der Leiste ausschalten."));
            processorWarned = on;
        }

        private static readonly HashSet<string> WhileManualTx = new HashSet<string> { "MICG", "VOX", "PWR", "PROC", "PROCL", "MONI", "MONIL", "AF", "SQL" };

        /// <summary>Beim digitalen Senden einstellbar (Wunsch DG1MLK 2026-12-30).</summary>
        private static readonly HashSet<string> WhileDigitalTx = new HashSet<string> { "MICG", "PWR" };

        /// <summary>Sitzung, wenn gerade gesendet wird und f dabei einstellbar ist; sonst null.</summary>
        private Session TxSession(LiveFunc f)
        {
            var s = session;
            if (s == null || s.Ended || s.Stop || !s.ExclusiveActive) return null;
            var job = Volatile.Read(ref s.Tx);
            return job != null && !job.FixedPower && (job.Manual ? WhileManualTx : WhileDigitalTx).Contains(f.Key) ? s : null;
        }

        /// <summary>
        /// Beim Senden eingestellte Werte (z. B. RF PWR, Mic Gain) ans Gerät geben. Kommt kurz danach nichts Neues mehr, wird zurückgelesen: Die Anzeige
        /// zeigt dann, was wirklich eingestellt ist, und ein abgelehnter Wert steht im Protokoll.
        /// </summary>
        private void SendLiveValues(Session s, Ft991a radio, Dictionary<string, string> sent, ref Deadline checkAt, ref int powerW)
        {
            KeyValuePair<string, string>[] values;
            lock (s.LiveLatest) { values = s.LiveLatest.ToArray(); s.LiveLatest.Clear(); }
            foreach (var v in values)
            {
                if (v.Value == "VX1;")
                {
                    // Wirkt ohnehin erst nach dem Durchgang. Jetzt lässt sich die Sendefrequenz nicht sicher prüfen: Icom zeigt beim Senden schon die verschobene an
                    if (!s.VoxAfterTx) log(L.T("VOX wird nach dem Senden eingeschaltet, wenn die Sendefrequenz dann passt."));
                    s.VoxAfterTx = true;
                    continue;
                }
                if (v.Value == "VX0;") s.VoxAfterTx = false;
                radio.SendCommand(v.Value);
                sent[v.Key] = v.Value;
                checkAt = Deadline.After(500);
            }
            if (sent.Count == 0 || !checkAt.Passed) return;
            foreach (var v in sent)
            {
                var f = FuncByKey(v.Key);
                string a = f == null ? null : radio.QueryFast(f.ReadCmd + ";", f.Prefix);
                if (a == null || !a.StartsWith(f.Prefix, StringComparison.Ordinal)) continue; // keine Auskunft beim Senden: nach dem Durchgang liest die Abfrage weiter
                string got = a.Substring(f.Prefix.Length).TrimEnd(';'), wanted = v.Value.Substring(f.Prefix.Length).TrimEnd(';');
                int g, w;
                bool numbers = int.TryParse(got, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out g) & int.TryParse(wanted, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out w);
                if (numbers && f.Key == "PWR") powerW = g;
                if (f.Normalize != null) got = f.Normalize(got);
                bool taken = numbers && f.Kind == LiveKind.Level ? Math.Abs(g - w) <= 1 : got == (f.Normalize != null ? f.Normalize(wanted) : wanted);
                if (!taken) log("⚠ " + L.F("{0}: Das Gerät hat den Wert beim Senden nicht übernommen, eingestellt ist {1}.", f.Label, f.Display(got)));
                if (s == session) { var h = ValueChanged; if (h != null) h(f.Key, got); }
            }
            sent.Clear();
        }

        /// <summary>Ein Sendedurchgang ist angefordert oder läuft; Befehle aus den Reitern werden dann nicht angenommen.</summary>
        public bool Transmitting { get { var s = session; return s != null && !s.Ended && Volatile.Read(ref s.Tx) != null; } }

        /// <summary>Einen Sendedurchgang ausführen. Der Task endet immer mit einem Ergebnis, nie mit einer Ausnahme.</summary>
        public Task<TxResult> TransmitAsync(TxJob job)
        {
            var s = Active;
            string error = s == null ? L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.")
                : !rig.CanTransmit ? L.T("Dieses Gerät ist ein reiner Empfänger.")
                : !TxGuard.TxEnabled ? L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben.")
                : !EndScan(s, L.T("Senden")) ? L.T("Nicht gesendet: Der Suchlauf war gerade zwischen zwei Kanälen. Er ist jetzt beendet, zum Senden noch einmal drücken.")
                : Interlocked.CompareExchange(ref s.Tx, job, null) != null ? L.T("Es wird bereits gesendet.") : null;
            if (error != null) { job.Complete(new TxResult { Error = error }); return job.Completion; }
            s.Wake.Set();
            if (s.Ended) FailTransmit(s); // gerade beendet: nicht ewig warten
            return job.Completion;
        }

        /// <summary>Vorgemerkten Durchgang ablehnen, statt ihn später unerwartet nachzuholen.</summary>
        private static void FailTransmit(Session s, string error = null)
        {
            var job = Interlocked.Exchange(ref s.Tx, null);
            if (job != null) job.Complete(new TxResult { Error = error ?? L.T("Abgebrochen."), Missed = error != null });
        }

        /// <summary>Verbindung weg: nichts, was senden würde, für später aufheben (vorgemerkter Durchgang, VOX nach dem Senden).</summary>
        private void DropTransmit(Session s)
        {
            string error = L.T("Nicht gesendet: Das Gerät antwortet gerade nicht. Bitte Verbindung prüfen und noch einmal „Senden“ drücken.");
            FailTransmit(s, error);
            if (s.VoxAfterTx) RefuseVox(s, L.T("Das Gerät antwortet gerade nicht."));
        }

        /// <summary>Sendet das Gerät? null = nicht feststellbar. TX2 heißt beim FT-991A: am Gerät getastet, nicht vom Programm.</summary>
        private static bool? QueryKeyed(Ft991a radio)
        {
            string a = radio.QueryFast("TX;", "TX");
            return a == null || a.Length < 4 ? (bool?)null : a[2] == '1' ? true : a[2] == '0' || a[2] == '2' ? false : (bool?)null;
        }

        /// <summary>
        /// Sendezustand für die Anzeige, egal wer getastet hat (TX1 = Programm, TX2 = am Gerät: PTT, VOX). null = nicht feststellbar.
        /// </summary>
        private static bool? OnAir(string answer)
        {
            return answer == null || answer.Length < 4 || !answer.StartsWith("TX", StringComparison.Ordinal) ? (bool?)null
                : answer[2] == '1' || answer[2] == '2' ? true : answer[2] == '0' ? false : (bool?)null;
        }

        /// <summary>
        /// Zurück auf Empfang: mehrfach versuchen, bis das Gerät es bestätigt. false = nicht bestätigt.
        /// Kann das Gerät die Abfrage nicht beantworten („?;“), genügen zwei fehlerfrei gesendete Befehle.
        /// </summary>
        private static bool Unkey(Ft991a radio, int tries = 6)
        {
            int sent = 0;
            for (int i = 0; i < tries; i++)
            {
                if (i > 0) Thread.Sleep(80 * i);
                try
                {
                    radio.SendCommand("TX0;");
                    string a = radio.QueryFast("TX;", "TX");
                    if (a != null && a.Length >= 4 && (a[2] == '0' || a[2] == '2')) return true;
                    if (a == "?;" && ++sent >= 2) return true;
                }
                catch (Exception) { } // Verbindung gestört: weiter versuchen
            }
            return false;
        }

        /// <summary>
        /// Sendedurchgang auf dem Thread der Verbindung. Was auch passiert (Fehler, Stop, Zeitablauf, Rufzeichen gelöscht,
        /// Programmende): Sobald getastet wurde, folgt der Befehl zurück auf Empfang.
        /// </summary>
        /// <returns>zuletzt gelesene Sendeleistung in W</returns>
        private int RunTransmit(Session s, Ft991a radio, ref bool connected, bool off, TxJob job, int powerW)
        {
            var adjusted = new Dictionary<string, string>();
            var checkAt = default(Deadline);
            s.ExclusiveActive = true;
            var result = new TxResult();
            RadioStatus before = null;
            bool changed = false;
            TxMeters measured = null;
            SatTxLink sat = null;
            // Anzeige „TX“ sofort mit dem Tasten und mit dem Ende umschalten, nicht erst bei der nächsten Abfrage
            Action<bool, bool> report = (on, unconfirmed) =>
            {
                if (s != session || before == null) return;
                var h = StatusChanged;
                if (h != null) h(new RadioStatus { Valid = true, Channel = before.Channel, MemoryKey = before.MemoryKey, FrequencyHz = before.FrequencyHz, Mode = before.Mode, State = before.State, SMeter = 0, PowerW = powerW, DataMod = dataMod, Shift = txShift, Transmitting = on, TxUnconfirmed = unconfirmed });
            };
            var finished = new ManualResetEvent(false);
            // Programm endet oder stürzt ab, während gesendet wird: kurz warten, bis das Gerät wieder auf Empfang ist
            EventHandler onExit = (o, e) => { job.Release(); finished.WaitOne(3000); };
            UnhandledExceptionEventHandler onCrash = (o, e) => { job.Release(); finished.WaitOne(3000); };
            AppDomain.CurrentDomain.ProcessExit += onExit;
            AppDomain.CurrentDomain.UnhandledException += onCrash;
            try
            {
                try
                {
                    if (!connected && off) throw new RadioSilentException(SilentText);
                    if (!connected && !(connected = Reconnect(s, radio, job)))
                    {
                        if (Ending(s, job)) return powerW;
                        throw new TxMissedException(L.T("Nicht gesendet: Das Gerät antwortet gerade nicht. Bitte Verbindung prüfen und noch einmal „Senden“ drücken."));
                    }
                    if (!SettleRelease(s, radio, 6)) throw new InvalidOperationException(L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!"));
                    Drain(s, radio); // vorher angeforderte Befehle (z. B. Frequenz) noch ausführen
                    var reading = System.Diagnostics.Stopwatch.StartNew();
                    var st = ReadIfSure(radio);
                    CheckRead(st);
                    if (!s.LiveOk) Raise(s, true, "Live"); // die Schleife, die das sonst meldet, kommt erst nach der Sendung wieder dran
                    if (job.ExpectedHz > 0 && st.FrequencyHz != job.ExpectedHz) throw new InvalidOperationException(L.T("Nicht gesendet: Die Frequenz wurde inzwischen geändert."));
                    sat = satActive;
                    txShift = sat != null ? PrepareSatellite(radio, sat, job) : ReadShift(radio, 3);
                    if (txShift is { Known: false }) nextDataMod = default; // gleich danach neu lesen
                    double readMs = reading.ElapsedMilliseconds;
                    // Satellit: Empfang bleibt, wie er ist; Band, Horizont und Umsetzer sind schon geprüft
                    var plan = sat != null ? new TxPlan { Mode = st.Mode, DialHz = st.FrequencyHz, Lsb = sat.Mode == "LSB" } : TxPlan.For(st, job, txShift);
                    if (plan.Error != null && txShift is { State: TxShift.Kind.Unknown }) throw new TxMissedException(plan.Error);
                    if (plan.Error != null) throw new InvalidOperationException(plan.Error);
                    before = st;
                    job.Ssb = job.PcMicrophone && !job.ToneBurst && (sat != null ? sat.Mode is "USB" or "LSB" : st.Mode is '1' or '2');
                    if (sat == null && (!job.Manual || job.PcMicrophone)) plan.Mode = rig.MapMode(plan.Mode); // IC-910H: kein Datenmodus, gesendet wird in USB bzw. LSB
                    if (plan.Mode != st.Mode || plan.DialHz != st.FrequencyHz)
                    {
                        changed = true;
                        if (!Prepare(radio, job, plan.Mode, plan.DialHz))
                            throw new TxMissedException(L.F("Nicht gesendet: Das Gerät hat {0} nicht übernommen.", RigProfiles.ModeName(plan.Mode) + " " + RigControl.FormatMHz(plan.DialHz) + " MHz"));
                        // PTT und Rufton gehen mit Ablage hinaus (Relais): Hat das Gerät sie mit dem Datenmodus verstellt, nicht auf der falschen Frequenz senden
                        if (job.PcMicrophone && txShift != null)
                        {
                            var kept = ReadShift(radio, 3);
                            if (kept == null || kept.State == TxShift.Kind.Unknown) throw new TxMissedException(L.F("Nicht gesendet: {0}", TxShift.NoAnswer.Problem));
                            if (TxShift.Key(kept) != TxShift.Key(txShift))
                                throw new InvalidOperationException(L.F("Nicht gesendet: Beim Umschalten auf {0} hat das Gerät die Ablage geändert, vorher {1}, jetzt {2}.", RigProfiles.ModeName(plan.Mode), ShiftInWords(txShift), ShiftInWords(kept)));
                        }
                    }
                    reading.Restart();
                    var mod = job.Manual && !job.PcMicrophone ? null : ReadDataMod(radio);
                    if (!job.Manual) WarnProcessor(radio, plan.Mode);
                    readMs += reading.ElapsedMilliseconds;
                    string wrongInput = mod != null && job.NetworkAudio ? mod.Problem(true) : null;
                    if (wrongInput != null) throw new InvalidOperationException(L.F("Nicht gesendet: {0}", wrongInput));
                    double limit = Math.Max(0, job.Prepare == null ? 0 : job.Prepare(plan.Lsb));
                    if (limit > job.MaxSeconds)
                        throw new InvalidOperationException(L.F("Nicht gesendet: Der Durchgang würde {0:0} s dauern, erlaubt sind {1:0} s.", limit, job.MaxSeconds));
                    // Beim Berechnen des Tons und beim Warten auf den Takt kann am Gerät jemand gedreht haben: vor jedem digitalen Tasten alles noch
                    // einmal lesen, auch wenn sofort gesendet wird. Im Takt beginnt das so, dass die Abfragen (Dauer wie eben gemessen) vorher fertig
                    // sind. Knopf TX rechnet und wartet nicht, die Prüfung oben liegt dort direkt vor dem Tasten
                    double early = Math.Min(readMs, 1500) + 100;
                    bool again = !job.Manual;
                    double answerMs = 0;
                    while (!Ending(s, job))
                    {
                        double ms = (job.KeyAtUtc - DateTime.UtcNow).TotalMilliseconds;
                        if (again && ms <= early)
                        {
                            again = false;
                            reading.Restart();
                            var now = ReadIfSure(radio);
                            CheckRead(now);
                            if (now.FrequencyHz != plan.DialHz || now.Mode != plan.Mode || now.State != '0')
                            {
                                changed = false; // die neue Einstellung des Nutzers nicht wieder verstellen
                                throw new InvalidOperationException(L.T("Nicht gesendet: Frequenz oder Betriebsart wurden inzwischen geändert."));
                            }
                            txShift = ReadShift(radio, 3);
                            if (txShift is { State: TxShift.Kind.Unknown, Problem: { } silent }) throw new TxMissedException(L.F("Nicht gesendet: {0}", silent));
                            if (txShift is { Problem: { } moved }) throw new InvalidOperationException(L.F("Nicht gesendet: {0}", moved));
                            mod = ReadDataMod(radio) ?? mod;
                            if (mod != null && job.NetworkAudio && mod.Problem(true) is { } input) throw new InvalidOperationException(L.F("Nicht gesendet: {0}", input));
                            answerMs = reading.ElapsedMilliseconds;
                            RefuseIfTooLate(job, answerMs);
                            continue;
                        }
                        if (ms <= 0) break;
                        WaitForEnd(s, job, (int)Math.Max(1, Math.Min(again ? ms - early + 1 : ms + 1, 1000)));
                    }
                    if (!Ending(s, job) && limit > 0)
                    {
                        RefuseIfTooLate(job, answerMs); // das Warten kann länger gedauert haben als geplant
                        result.WasKeyed = true; // ab hier gilt das Gerät als sendend, auch wenn der Befehl scheitert
                        Release.Set(true);
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        radio.SendCommand(job.Manual ? rig.ManualKeyCommand : "TX1;");
                        var keyState = QueryKeyed(radio);
                        if (keyState == false && !Ending(s, job) && DateTime.UtcNow <= job.LatestKeyUtc)
                        {
                            radio.SendCommand(job.Manual ? rig.ManualKeyCommand : "TX1;"); // der Befehl kann verloren gegangen sein
                            keyState = QueryKeyed(radio);
                        }
                        if (keyState == false) throw new InvalidOperationException(L.T("Das Gerät hat nicht auf Senden geschaltet (Sendesperre am Gerät?)."));
                        if (!job.Manual && rig.Protocol == RigProtocol.IcomCiv) CheckSentFrequency(radio, plan.DialHz);
                        bool confirmed = false;
                        if (job.Manual && rig.Protocol == RigProtocol.IcomCiv && txShift is { Active: true, TxHz: > 0 } && !Ending(s, job)
                            && TxShift.WrongSent(radio, txShift.TxHz, out confirmed) is var sentHz && sentHz > 0)
                            throw new InvalidOperationException(L.F("Abgebrochen: Das Gerät sendet auf {0} MHz, mit {1} müssten es {2} MHz sein. Bitte am Gerät prüfen.", RigControl.FormatMHz(sentHz), txShift.Name, RigControl.FormatMHz(txShift.TxHz)));
                        keyingMs = clock.ElapsedMilliseconds;
                        log("▲ " + L.F("Senden: {0}", job.Name + "  " + RigControl.FormatMHz(plan.DialHz) + " MHz" + (txShift is { Active: true } ? "  ·  " + txShift.Name + " " + RigControl.FormatMHz(txShift.TxHz) + " MHz" + (confirmed ? " (" + L.T("vom Gerät bestätigt") + ")" : "") : "")) + (mod == null ? "" : "  ·  " + mod.Text));
                        if (job.Keyed != null) job.Keyed();
                        report(true, false);
                        int released = 0;
                        int watch = 0;
                        if (job.Manual) measured = new TxMeters(job, plan.Mode);
                        while (!Ending(s, job))
                        {
                            double left = limit * 1000 - clock.ElapsedMilliseconds;
                            if (left <= 0) { result.TimedOut = true; break; }
                            WaitForEnd(s, job, (int)Math.Min(left + 1, 200));
                            if (Ending(s, job)) break;
                            SendLiveValues(s, radio, adjusted, ref checkAt, ref powerW);
                            if (sat != null && sat.Now().Refuse is { } gone) { log(L.F("Senden beendet: {0}", gone)); break; } // z. B. untergegangen
                            string keyed = radio.QueryFast("TX;", "TX");
                            if (job.Manual)
                            {
                                // am Gerät beendet (Sendezeitbegrenzung, Taste): nicht weiter „Senden“ anzeigen
                                released = keyed == "TX0;" ? released + 1 : 0;
                                if (released >= 2) { log(L.T("Das Gerät hat das Senden selbst beendet.")); break; }
                            }
                            else
                            {
                                // Während des Durchgangs am Gerät verstellt? Je Runde nur eine der drei Abfragen, damit die Messwerte (Einmessen) dicht genug folgen
                                if (Moved(radio, plan, watch) && !Ending(s, job) && Moved(radio, plan, watch))
                                {
                                    changed = false;
                                    throw new InvalidOperationException(L.T("Abgebrochen: Frequenz, Betriebsart oder Split wurden während des Sendens geändert."));
                                }
                                watch = (watch + 1) % 3;
                                if (Ending(s, job)) break;
                            }
                            var tx = new RadioStatus { Valid = true, Channel = st.Channel, MemoryKey = st.MemoryKey, FrequencyHz = st.FrequencyHz, Mode = st.Mode, State = st.State, SMeter = 0, PowerW = powerW, Transmitting = OnAir(keyed) ?? true, DataMod = mod, Shift = txShift };
                            tx.PoRaw = ReadMeter(radio, "RM5");
                            if (measured != null && tx.PoRaw < 0 && !Ending(s, job)) tx.PoRaw = ReadMeter(radio, "RM5"); // über WLAN geht gelegentlich eine Antwort verloren
                            if (!Ending(s, job)) tx.SwrRaw = ReadMeter(radio, "RM6");
                            if (!Ending(s, job)) tx.AlcRaw = ReadMeter(radio, "RM4");
                            if (measured != null && !Ending(s, job) && measured.Feed(tx) is { } hint) log("⚠ " + hint);
                            // nach einem Aussetzer beim Senden wieder grün, sobald eine Antwort kommt
                            if (!s.LiveOk && (OnAir(keyed).HasValue || tx.PoRaw >= 0 || tx.SwrRaw >= 0 || tx.AlcRaw >= 0)) Raise(s, true, "Live");
                            if (s == session) { var sh = StatusChanged; if (sh != null) sh(tx); }
                        }
                    }
                }
                catch (Exception ex) { result.Error = ex.Message; result.Missed = ex is TxMissedException && !result.WasKeyed; }
                finally
                {
                    if (result.WasKeyed)
                    {
                        result.MayStillTransmit = !Unkey(radio);
                        Release.Set(result.MayStillTransmit);
                        if (result.MayStillTransmit) log("⚠ " + L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!"));
                        else log("▼ " + L.T("Senden beendet, Empfang.") + (measured == null ? "" : "  ·  " + measured.Summary));
                        report(result.MayStillTransmit, result.MayStillTransmit);
                        if (result.MayStillTransmit && s.VoxAfterTx) RefuseVox(s, L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!"));
                    }
                }
                if (sat != null && result.MayStillTransmit) satWanted = null; // zurückstellen, sobald das Gerät wieder empfängt
                if (sat != null && !result.MayStillTransmit)
                    try { AfterSatellite(radio, sat, job); }
                    catch (Exception ex) { if (result.Error == null) result.Error = ex.Message; }
                if (changed && !result.MayStillTransmit)
                    try
                    {
                        if (!Prepare(radio, job, before.Mode, before.FrequencyHz) && job.PcMicrophone && result.Error == null)
                            result.Error = L.F("Das Gerät ist nicht auf {0} zurückgegangen. Bitte die Betriebsart prüfen.", RigProfiles.ModeName(before.Mode));
                    }
                    catch (Exception ex) { if (result.Error == null) result.Error = ex.Message; }
            }
            catch (Exception ex) { if (result.Error == null) result.Error = ex.Message; } // z. B. Fehler im Protokoll
            finally
            {
                finished.Set();
                AppDomain.CurrentDomain.ProcessExit -= onExit;
                AppDomain.CurrentDomain.UnhandledException -= onCrash;
                s.ExclusiveActive = false;
                Volatile.Write(ref s.Tx, null);
                job.Complete(result);
            }
            return powerW;
        }

        /// <summary>
        /// Frequenz und Betriebsart vor dem Tasten: Bleibt eine Antwort aus, bis zu dreimal fragen. Ohne vollständige Antwort wird nicht getastet
        /// (Valid = false bzw. Betriebsart '0').
        /// </summary>
        private static RadioStatus ReadIfSure(Ft991a radio)
        {
            var st = radio.ReadIf();
            for (int i = 1; i < 3 && (!st.Valid || st.Mode == '0'); i++) { Thread.Sleep(40); st = radio.ReadIf(); }
            return st;
        }

        /// <summary>Ohne lesbare Frequenz und Betriebsart nicht weiter. Eine unbekannte Betriebsart ('0') kann auch eine verlorene Antwort sein.</summary>
        private static void CheckRead(RadioStatus st)
        {
            if (!st.Valid) throw new TxMissedException(L.T("Nicht gesendet: Das Gerät meldet Frequenz und Betriebsart nicht."));
            if (st.Mode == '0') throw new TxMissedException(L.T("Nicht gesendet: Das Gerät hat keine bekannte Betriebsart gemeldet."));
        }

        /// <summary>
        /// Das Gerät hat zuletzt nicht geantwortet (z. B. Aussetzer im WLAN): vor dem Senden kurz selbst nachsehen, statt gleich abzulehnen.
        /// Höchstens 3 s, beim Knopf TX 1,5 s, nie über die späteste Startzeit hinaus.
        /// </summary>
        private bool Reconnect(Session s, Ft991a radio, TxJob job)
        {
            var end = Deadline.After(job.Manual ? 1500 : 3000);
            while (!Ending(s, job))
            {
                if (TryConnect(radio))
                {
                    SetPower(s, true); Raise(s, true, "Live");
                    log(L.T("Gerät antwortet wieder – Live-Betrieb läuft."));
                    return true;
                }
                if (end.Passed || DateTime.UtcNow >= job.LatestKeyUtc) return false;
                WaitForEnd(s, job, 200);
            }
            return false;
        }

        /// <summary>
        /// Reicht die Zeit im Takt noch zum Umschalten? Getastet wird frühestens zu KeyAtUtc. Das Umschalten dauert so lange wie beim letzten Mal
        /// gemessen, mindestens rund halb so lange wie die Abfragen davor (answerMs).
        /// </summary>
        private void RefuseIfTooLate(TxJob job, double answerMs)
        {
            var now = DateTime.UtcNow;
            var keyAt = job.KeyAtUtc > now ? job.KeyAtUtc : now;
            if (keyAt.AddMilliseconds(Math.Max(keyingMs, answerMs / 2)) <= job.LatestKeyUtc) return;
            keyingMs = 0; // ein einzelner Ausreißer soll nicht jede weitere Sendung sperren: nächstes Mal neu messen
            throw new TxMissedException(TxJob.TooLateText);
        }

        private static string ShiftInWords(TxShift shift) => shift.Active ? shift.Name + (shift.TxHz > 0 ? " " + RigControl.FormatMHz(shift.TxHz) + " MHz" : "") : L.T("keine");

        /// <summary>
        /// Zweites Netz gleich nach dem Tasten, noch ohne Ton: Icom zeigt beim Senden die Sendefrequenz an. Weicht sie ab (DUP, Split oder ∂TX
        /// zwischen der Prüfung und dem Takt eingeschaltet), sofort zurück auf Empfang.
        /// </summary>
        private static void CheckSentFrequency(Ft991a radio, long wantedHz)
        {
            long hz = 0;
            for (int i = 0; i < 2; i++)
            {
                string a = radio.QueryFast("FA;", "FA");
                if (a == null || !long.TryParse(a.Substring(2).TrimEnd(';'), out hz) || Math.Abs(hz - wantedHz) < 1000) return;
            }
            throw new InvalidOperationException(L.F("Abgebrochen: Das Gerät sendet auf {0} MHz statt auf {1} MHz. Bitte DUP, Split und ∂TX am Gerät ausschalten.", RigControl.FormatMHz(hz), RigControl.FormatMHz(wantedHz)));
        }

        /// <summary>VOX sendet von selbst: Einschalten nur, wenn die wirkliche Sendefrequenz in einem Amateurfunkband liegt.</summary>
        private bool VoxAllowed(Session s, Ft991a radio)
        {
            var st = ReadIfSure(radio);
            string error = OnAir(radio.QueryFast("TX;", "TX")) == true ? L.T("Das Gerät sendet gerade, bitte danach einschalten.")
                : st.Valid ? TxPlan.For(st, TxJob.Voice(), ReadShift(radio, 3)).Error : L.T("Nicht gesendet: Das Gerät meldet Frequenz und Betriebsart nicht.");
            if (error == null) return true;
            RefuseVox(s, error);
            return false;
        }

        private void RefuseVox(Session s, string error)
        {
            s.VoxAfterTx = false;
            log("⚠ " + L.F("VOX bleibt aus. {0}", error));
            if (s == session) { var h = ValueChanged; if (h != null) h("VOX", "0"); }
        }

        /// <summary>
        /// Beim digitalen Senden: Weicht das Gerät sicher vom Durchgang ab? Ohne Antwort false. 0 und 1: Frequenz (ab 1 kHz), Betriebsart und
        /// VFO-Betrieb, 2: Ablage und Split. Immer die Antwort IF nehmen, FA meldet auf einem Speicherkanal weiter den VFO. Nur Icom braucht für IF
        /// mehrere Abfragen, daher dort bei 0 nur die Frequenz (sie gilt bei Icom auch auf einem Speicherkanal). Den Speicherbetrieb kann Icom nicht
        /// melden: Bekannt ist nur, ob das Programm selbst zuletzt einen Kanal aufgerufen hat.
        /// </summary>
        private bool Moved(Ft991a radio, TxPlan plan, int what)
        {
            if (what == 2) return TxShift.Read(rig, radio) is { Active: true };
            if (what == 0 && rig.Protocol == RigProtocol.IcomCiv)
            {
                string a = radio.QueryFast("FA;", "FA");
                return a != null && a != "?;" && long.TryParse(a.Substring(2).TrimEnd(';'), NumberStyles.None, CultureInfo.InvariantCulture, out long hz) && Math.Abs(hz - plan.DialHz) >= 1000;
            }
            var now = radio.ReadIf();
            return now.Valid && (Math.Abs(now.FrequencyHz - plan.DialHz) >= 1000 || now.Mode != '0' && now.Mode != plan.Mode || now.State != '0');
        }

        /// <summary>
        /// Ablage und Split lesen, bei ausbleibender Antwort bis zu tries-mal. null nur, wenn das Gerät die Abfrage ablehnt und sie noch nie beantwortet
        /// hat: Dann kennt es sie nicht und wird deswegen nicht gesperrt. Hat es sie schon einmal beantwortet, ist der Zustand unbekannt.
        /// </summary>
        private TxShift ReadShift(Ft991a radio, int tries)
        {
            if (!rig.CanTransmit) return null;
            TxShift got = null;
            for (int i = 0; i < tries; i++)
            {
                if (i > 0) Thread.Sleep(40);
                got = TxShift.Read(rig, radio);
                if (got is { Known: true }) { shiftAnswered = true; return got; }
            }
            return got ?? (shiftAnswered ? TxShift.NoAnswer : null);
        }

        /// <summary>Für die laufende Anzeige: Eine einzelne fehlende Antwort ändert nichts, erst die dritte in Folge. Vor jedem Tasten wird ohnehin neu gelesen.</summary>
        private void PollShift(Ft991a radio)
        {
            var got = ReadShift(radio, 1);
            shiftMisses = got is { Known: false } ? shiftMisses + 1 : 0;
            if (shiftMisses == 0 || shiftMisses >= 3) txShift = got;
        }
        private bool shiftAnswered;
        /// <summary>Dauer des letzten Umschaltens auf Senden samt Bestätigung in ms, 0 = noch nicht gemessen.</summary>
        private double keyingMs;
        private int shiftMisses;

        /// <summary>Ablage bzw. Split ausschalten (Knopf im Reiter Digital) und zurücklesen.</summary>
        private void ClearShift(Ft991a radio, string text)
        {
            radio.SendCommand(TxShift.Command + "0;");
            log("→ " + text);
            var now = ReadShift(radio, 3);
            log(now is { State: TxShift.Kind.None } ? "✓ " + L.T("Gerät bestätigt") : "⚠ " + L.T("Das Gerät hat DUP bzw. Split nicht ausgeschaltet. Bitte am Gerät ausschalten."));
            nextDataMod = default; // Anzeige sofort auffrischen
        }

        /// <summary>Beim Einstellen einer Frequenz: noch eingeschaltete Ablage (z. B. vom Speicherkanal davor) ausschalten, mit split auch Split.</summary>
        private void ClearLeftover(Ft991a radio, bool split)
        {
            var was = ReadShift(radio, 3);
            if (was == null || !was.Active || !split && was.State == TxShift.Kind.Split) return;
            radio.SendCommand(TxShift.Command + "0;");
            var now = ReadShift(radio, 3);
            log(now is { State: TxShift.Kind.None } ? "✓ " + TxShift.ClearedText(was) : "⚠ " + L.T("Das Gerät hat DUP bzw. Split nicht ausgeschaltet. Bitte am Gerät ausschalten."));
            nextDataMod = default;
        }

        private static bool Ending(Session s, TxJob job) { return s.Stop || job.Released || !TxGuard.TxEnabled; }

        /// <summary>Warten, bis der Durchgang enden soll oder die Zeit um ist.</summary>
        private static void WaitForEnd(Session s, TxJob job, int ms) { WaitHandle.WaitAny(new WaitHandle[] { job.ReleaseSignal, s.Wake }, Math.Max(1, ms)); }

        /// <summary>Erst Betriebsart, dann Frequenz (wie RigControl.Tune: der Moduswechsel kann die Frequenz verschieben).</summary>
        private static void SetModeAndFrequency(Ft991a radio, char mode, long hz)
        {
            radio.SendCommand("MD0" + mode + ";");
            radio.SendCommand("FA" + hz.ToString("D9") + ";");
            Thread.Sleep(100);
        }

        /// <summary>Wie SetModeAndFrequency, dann zurücklesen. Ein Befehl kann verloren gehen, daher ein zweiter Versuch. false = nicht übernommen.</summary>
        private static bool SetAndCheck(Ft991a radio, char mode, long hz)
        {
            for (int i = 0; i < 2; i++)
            {
                SetModeAndFrequency(radio, mode, hz);
                var now = ReadIfSure(radio);
                if (now.Valid && now.Mode == mode && now.FrequencyHz == hz) return true;
            }
            return false;
        }

        /// <summary>
        /// Betriebsart für den Durchgang einstellen bzw. danach zurück. Taste PTT: nur die Betriebsart, die Frequenz ändert sich durch den Datenmodus
        /// nicht; so bleibt auch ein aufgerufener Speicherkanal, wie er ist.
        /// </summary>
        private static bool Prepare(Ft991a radio, TxJob job, char mode, long hz)
        {
            if (!job.PcMicrophone) return SetAndCheck(radio, mode, hz);
            for (int i = 0; i < 2; i++)
            {
                radio.SendCommand("MD0" + mode + ";");
                Thread.Sleep(50);
                var now = ReadIfSure(radio);
                if (now.Valid && now.Mode == mode && now.FrequencyHz == hz) return true;
            }
            return false;
        }

        private void OneShotLoop(Session s)
        {
            var x = s.OneShot;
            Exception error = null;
            try
            {
                x.ThrowIfCanceled();
                using (var both = CancellationTokenSource.CreateLinkedTokenSource(s.Cancel.Token, x.OpenCancel.Token))
                using (var radio = new Ft991a(open(both.Token), x.Log, MessageProfile))
                {
                    Attach(x, radio);
                    x.ThrowIfCanceled(); // während des Verbindungsaufbaus abgebrochen
                    radio.Connect();
                    SettleRelease(s, radio, 6);
                    x.ThrowIfCanceled();
                    x.Work(radio);
                }
            }
            catch (OperationCanceledException) when (x.Canceled) { error = new OperationCanceledException(L.T("Vom Benutzer abgebrochen.")); }
            catch (Exception ex) { error = ex; }
            finally
            {
                x.Radio = null;
                if (currentOp == x) currentOp = null;
                s.Done.TrySetResult(true); // erst Sitzung beenden (Verbindung frei), dann melden – sonst startet Live danach nicht
            }
            if (error == null) x.Done.TrySetResult(true); else x.Done.TrySetException(error);
        }

        /// <summary>Exklusive Operation auf der Verbindung der Live-Sitzung (eigene Ft991a-Sitzung, die den Transport nicht schließt).</summary>
        private void RunExclusive(Session s, Ft991a radio, ref bool connected, Exclusive x)
        {
            s.ExclusiveActive = true;
            // Lesen und Schreiben dauert bis zu Minuten: ein kurz vorher angeforderter Durchgang würde sonst danach unerwartet gesendet
            string busy = L.T("Nicht gesendet: Das Gerät wird gerade gelesen oder beschrieben.");
            FailTransmit(s, busy);
            try
            {
                x.ThrowIfCanceled();
                if (!connected) connected = TryConnect(radio);
                if (!connected) throw new RadioSilentException(SilentText);
                SettleRelease(s, radio, 2);
                Drain(s, radio); // laufende Befehlsgruppe abschließen
                x.ThrowIfCanceled();
                var op = new Ft991a(radio.Transport, x.Log, MessageProfile) { OwnsTransport = false };
                Attach(x, op);
                try { op.Connect(); x.ThrowIfCanceled(); x.Work(op); }
                finally { x.Radio = null; try { op.Dispose(); } catch { } }
                x.Done.TrySetResult(true);
            }
            catch (Exception ex) { x.Done.TrySetException(ex); }
            finally { FailTransmit(s, busy); s.ExclusiveActive = false; if (currentOp == x) currentOp = null; }
        }

        private static void FailPending(Session s, Func<Exception> error = null)
        {
            Exclusive x;
            while (s.Exclusives.TryDequeue(out x)) x.Done.TrySetException(error != null ? error() : new OperationCanceledException(L.T("Abgebrochen.")));
        }

        /// <summary>
        /// Live-Betrieb beenden. Der Task endet erst, wenn der Thread beendet und die Verbindung freigegeben ist (Ergebnis true).
        /// Es wird kein Port von einem anderen Thread aus geschlossen; ein hängender Verbindungsaufbau wird über das
        /// Abbruchsignal beendet, Lesevorgänge enden mit ihrer Zeitbegrenzung.
        /// </summary>
        public Task<bool> StopAsync()
        {
            var s = session;
            if (s == null) return Task.FromResult(true);
            s.Stop = true;
            try { s.Cancel.Cancel(); } catch (ObjectDisposedException) { }
            s.Wake.Set();
            return s.Done.Task;
        }

        /// <summary>
        /// Wie <see cref="StopAsync"/>, wartet aber höchstens <paramref name="timeoutMs"/>. true = beendet, Verbindung frei.
        /// false = der Thread beendet sich noch – dann gilt der Live-Betrieb weiter als laufend (<see cref="Running"/>), und der
        /// Port darf noch nicht anderweitig geöffnet werden. Kein Start einer neuen Sitzung, bevor die alte beendet ist.
        /// </summary>
        public bool Stop(int timeoutMs = 8000)
        {
            return StopAsync().Wait(timeoutMs);
        }

        /// <summary>
        /// Wert beim Ziehen eines Reglers sofort ans Gerät (ohne Protokoll und Rücklesen). Zwischenwerte werden zusammengefasst:
        /// gesendet wird jeweils der neueste. Beim Loslassen folgt Set() mit Protokolleintrag.
        /// </summary>
        public void SetLive(LiveFunc f, string value)
        {
            var s = Active ?? TxSession(f);
            if (s == null) return;
            lock (s.HoldUntil) s.HoldUntil[f.Key] = Deadline.After(1500);
            lock (s.LiveLatest) s.LiveLatest[f.Key] = f.SetCommand(value);
            s.Wake.Set();
        }

        /// <summary>Es wird gesendet und f ist dabei nicht einstellbar: sagen statt still verwerfen, die Anzeige geht auf den Gerätewert zurück.</summary>
        private bool RefusedWhileSending(LiveFunc f)
        {
            var s = session;
            if (s == null || s.Ended || !s.ExclusiveActive) return false;
            var job = Volatile.Read(ref s.Tx);
            if (job == null) return false;
            log(job.FixedPower && WhileDigitalTx.Contains(f.Key) ? L.F("{0} bleibt während des Einmessens gleich.", f.Label) : L.F("{0} lässt sich beim Senden nicht verstellen.", f.Label));
            string old;
            lock (known) known.TryGetValue(f.Key, out old);
            var h = ValueChanged; if (h != null && old != null) h(f.Key, old);
            return true;
        }

        /// <summary>Zuletzt gemeldete Werte, zum Zurückstellen der Anzeige.</summary>
        private readonly Dictionary<string, string> known = new Dictionary<string, string>();

        public void Set(LiveFunc f, string value)
        {
            // VOX schaltet das Gerät von selbst auf Senden: Einschalten nur mit Rufzeichen (gesperrt wird es außerdem in TxGuard)
            if (f.Key == "VOX" && f.IsOn(value) && !TxGuard.TxEnabled) { log(L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben.")); return; }
            var tx = TxSession(f);
            if (tx != null)
            {
                lock (tx.HoldUntil) tx.HoldUntil[f.Key] = Deadline.After(1500);
                lock (tx.LiveLatest) tx.LiveLatest[f.Key] = f.SetCommand(value);
                tx.Wake.Set();
                log("→ " + f.Label + " → " + f.Display(value) + "   (" + f.SetCommand(value) + ")");
                var changed = ValueChanged; if (changed != null) changed(f.Key, value);
                return;
            }
            if (RefusedWhileSending(f)) return;
            var s = Active;
            if (s != null)
            {
                lock (s.LiveLatest) s.LiveLatest.Remove(f.Key);
                lock (s.HoldUntil) s.HoldUntil[f.Key] = Deadline.After(1500);
            }
            Enqueue(f.SetCommand(value), f.Label + " → " + f.Display(value));
            var h = ValueChanged; if (h != null) h(f.Key, value);
            if (f.Excludes != null && value.Trim('0').Length > 0)
                foreach (var k in f.Excludes)
                {
                    var o = FuncByKey(k);
                    if (o == null || o.Options == null) continue;
                    if (s != null) lock (s.HoldUntil) s.HoldUntil[k] = Deadline.After(1500); // nicht vom alten Wert der Abfrage überschreiben lassen
                    if (h != null) h(k, o.Options[0][0]);
                }
        }

        /// <summary>
        /// Beliebigen Set-Befehl senden (z. B. MC010;). Mehrere Befehle („MA;FA…;MD0C;“) gehen als Einheit
        /// ohne Unterbrechung hintereinander raus; nach FA/MD0 wird zurückgelesen.
        /// </summary>
        /// <summary>Text-Präfix für Enqueue: nicht protokollieren und nicht zurücklesen (schnelles Abstimmen mit dem Mausrad).</summary>
        public const string Quiet = "\u0002";

        /// <summary>false: Enqueue verwirft Befehle, weil kein Live-Betrieb läuft oder das Gerät gerade gelesen wird bzw. sendet.</summary>
        public bool AcceptsCommands { get { return Active != null; } }

        public void Enqueue(string command, string text) { Enqueue(command, text, null); }

        /// <summary>Speicherkanal aufrufen. Frequenz und Betriebsart aus der Liste werden danach mit dem Gerät verglichen (Verify).</summary>
        public void Recall(string command, string text, long hz, string mode) { Enqueue(command, text, hz.ToString(CultureInfo.InvariantCulture) + "/" + mode); }

        private void Enqueue(string command, string text, string expected)
        {
            var s = Active;
            if (s == null) return; // nichts für eine spätere Sitzung aufheben
            if (s.Scan != null && EndsScan(command)) EndScan(s, L.T("Das Gerät wurde verstellt."));
            s.Commands.Enqueue(command + "\u0001" + text + (expected == null ? "" : "\u0001" + expected));
            s.Wake.Set();
        }

        /// <summary>Ergebnis einer Abstimmung nach dem Rücklesen: (gesendet, Abweichungen, ok). Aus dem CAT-Thread.</summary>
        public event Action<string, string, bool> Verified;

        private static void ClearQueue(Session s)
        {
            lock (s.LiveLatest) s.LiveLatest.Clear();
            string dummy;
            while (s.Commands.TryDequeue(out dummy)) { }
        }

        /// <summary>Nach FA/MD0 die Werte vom Gerät zurücklesen und vergleichen.</summary>
        private void Verify(Session s, Ft991a radio, string[] sent, string expected)
        {
            string fa = sent.LastOrDefault(x => x.StartsWith("FA") && (x.Length == 11 || x.Length == 12)); // 12: ab 1 GHz (IC-R8500)
            string md = sent.LastOrDefault(x => x.StartsWith("MD0") && x.Length == 4);
            string mc = rig.Protocol == RigProtocol.YaesuCat ? null : sent.LastOrDefault(x => x.StartsWith("MC") && x.Length >= 5);
            if (mc != null)
            {
                // Icom/Kenwood: Lehnt das Gerät den Kanal ab, kennt die Brücke danach keinen aufgerufenen Kanal
                Thread.Sleep(150);
                VerifyRecall(s, radio, mc, expected);
            }
            if (fa == null && md == null) return;
            Thread.Sleep(150); // dem Gerät Zeit zum Umschalten geben
            var wrong = new List<string>();
            if (fa != null)
            {
                string a = radio.QueryFast("FA;", "FA");
                if (a == null || a.TrimEnd(';') != fa) wrong.Add((a ?? "–") + " ≠ " + fa + ";");
            }
            if (md != null)
            {
                string a = radio.QueryFast("MD0;", "MD0");
                if (a == null || a.TrimEnd(';') != md) wrong.Add((a ?? "–") + " ≠ " + md + ";");
            }
            string want = string.Join(";", new[] { fa, md }.Where(x => x != null)) + ";";
            if (wrong.Count == 0) log("✓ " + L.T("Gerät bestätigt") + "   (" + want + ")");
            else log("⚠ " + L.T("Gerät meldet andere Werte") + ": " + string.Join(", ", wrong));
            if (s != session) return;
            var h = Verified; if (h != null) h(want, string.Join(", ", wrong), wrong.Count == 0);
        }

        /// <summary>
        /// Kanalaufruf prüfen (Icom, Kenwood): Steht das Gerät auf Frequenz und Betriebsart aus der Liste? Über WLAN kann ein Befehl verloren gehen oder ein
        /// älterer zu spät ankommen (DG1MLK 2027-01-02: Frequenz vom Kanal, Betriebsart noch USB vom FT8-Betrieb). Dann den Kanal einmal neu aufrufen, über
        /// den VFO, damit das Gerät ihn neu lädt. Bleibt es dabei, nur melden: Die Liste kann veraltet sein, das Gerät hat recht.
        /// </summary>
        private void VerifyRecall(Session s, Ft991a radio, string mc, string expected)
        {
            long hz = 0; char mode = '\0'; string name = "";
            int slash = expected == null ? -1 : expected.IndexOf('/');
            if (slash > 0 && long.TryParse(expected.Substring(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out hz))
            {
                name = expected.Substring(slash + 1);
                mode = rig.MapMode(RigControl.ModeCode(name, hz));
            }
            // unbekannte Betriebsart ('0') ist keine Abweichung; FM und FM-N unterscheiden ältere Listen nicht
            bool Recalled(RadioStatus r) => r.Valid && r.State != '0' && rig.MemoryRecall(r.MemoryKey) == mc + ";";
            bool Same(RadioStatus r) => (hz == 0 || r.FrequencyHz == hz) && (mode == '\0' || r.Mode == '0' || r.Mode == mode || (mode == '4' || mode == 'B') && (r.Mode == '4' || r.Mode == 'B'));
            string Text(RadioStatus r) => RigControl.FormatMHz(r.FrequencyHz) + " MHz" + (r.Mode == '0' ? "" : " " + RigProfiles.ModeName(r.Mode));

            var st = ReadIfSure(radio);
            // Nur wenn nichts Neueres ansteht: Sonst gilt schon der nächste Klick
            if ((!Recalled(st) || !Same(st)) && expected != null && s.Commands.IsEmpty && !s.Stop)
            {
                if (Recalled(st)) log("⚠ " + L.F("Nach dem Aufruf meldet das Gerät {0}. Der Kanal wird noch einmal aufgerufen.", Text(st)));
                radio.SendCommand("MA;");
                radio.SendCommand(mc + ";");
                s.FilterStale = s.ModeStale = true;
                Thread.Sleep(150);
                st = ReadIfSure(radio);
            }
            if (!Recalled(st)) log("⚠ " + L.T("Das Gerät hat den Kanal nicht aufgerufen."));
            else if (Same(st)) log("✓ " + L.T("Gerät bestätigt") + "   (" + Text(st) + ")");
            else log("⚠ " + L.F("In der Liste steht {0}, das Gerät meldet {1}. Wurde der Kanal am Gerät geändert, bitte die Kanäle neu lesen.",
                RigControl.FormatMHz(hz) + " MHz " + RigProfiles.ModeName(name), Text(st)));
        }

        /// <summary>
        /// Speicher → VFO ohne neue Betriebsart (Mausrad, Eingabe, Band-Scope): Icom und Kenwood holen mit dem VFO auch dessen alte Betriebsart zurück, z. B. USB
        /// statt FM vom Kanal. Die bisherige Betriebsart daher mitnehmen. Liefert den zusätzlichen Befehl „MD0x“ oder null.
        /// </summary>
        private static string LeaveMemory(Ft991a radio)
        {
            string Mode() => radio.QueryFast("MD0;", "MD0") ?? radio.QueryFast("MD0;", "MD0");
            string before = Mode();
            radio.SendCommand("MA;");
            if (before is not { Length: 5 } || Mode() == before) return null;
            radio.SendCommand(before);
            return before.TrimEnd(';');
        }

        private bool KeepsMode(string[] sent)
        {
            return rig.Protocol != RigProtocol.YaesuCat && rig != RigProfiles.IcR8500 && sent.Contains("MA") && sent.Any(x => x.StartsWith("FA", StringComparison.Ordinal)) && !sent.Any(x => x.StartsWith("MD0", StringComparison.Ordinal));
        }

        /// <summary>RMn; lesen, Antwort RMnNNN; → 0–255, sonst -1.</summary>
        private DataMod dataMod;
        /// <summary>RIT mitlesen; nur an, solange die Frequenzkontrolle misst (sonst bleibt die Abfrage so schnell wie bisher).</summary>
        public volatile bool WatchRit;
        private int? rit;
        private Deadline nextRit;
        private TxShift txShift;
        private long shiftHz;
        private Deadline nextDataMod;

        /// <summary>Icom: Modulationseingang für den Datenmodus lesen; null = Gerät ohne belegte Menünummer oder keine Antwort.</summary>
        private DataMod ReadDataMod(Ft991a radio) { return DataMod.Menu(rig) == 0 ? null : DataMod.Parse(rig, radio.QueryFast("ZQ;", "ZQ")); }

        private static int ReadMeter(Ft991a radio, string cmd)
        {
            string a = radio.QueryFast(cmd + ";", cmd);
            int v;
            return a != null && a.Length >= cmd.Length + 3 && int.TryParse(a.Substring(cmd.Length, 3), out v) ? v : -1;
        }

        /// <summary>
        /// Reglerwerte beim Ziehen und Befehle aus der Warteschlange senden. Nach Stop beginnt keine weitere Gruppe mehr;
        /// eine bereits begonnene Gruppe (z. B. MA;FA…;MD0…;) wird vollständig gesendet, damit das Gerät nicht halb umgeschaltet bleibt.
        /// </summary>
        /// <summary>Betriebsart, Filter, Breite oder Speicherkanal: Danach kann ein anderer Filter gelten.</summary>
        private static bool TouchesFilter(string cmd) { return FilterPrefixes.Any(p => cmd.StartsWith(p, StringComparison.Ordinal)); }
        private static readonly string[] FilterPrefixes = { "MD", "FL", "SH", "NA", "MA", "MC", "CH" };

        private void Drain(Session s, Ft991a radio)
        {
            if (s.Stop) return;
            List<string> live = null;
            lock (s.LiveLatest) { if (s.LiveLatest.Count > 0) { live = s.LiveLatest.Values.ToList(); s.LiveLatest.Clear(); } }
            if (live != null && live.Any(x => x.StartsWith("VX", StringComparison.Ordinal))) s.VoxAfterTx = false; // die neuere Wahl gilt
            if (s.VoxAfterTx)
            {
                s.VoxAfterTx = false;
                if (VoxAllowed(s, radio)) radio.SendCommand("VX1;");
            }
            if (live != null)
                foreach (var cmd in live)
                {
                    if (s.Stop) break; // jeder Reglerwert ist eine eigene Operation: nach Stop keinen weiteren beginnen (Rest verfällt)
                    if (cmd != "VX1;" || VoxAllowed(s, radio)) radio.SendCommand(cmd);
                    s.FilterStale |= TouchesFilter(cmd);
                }
            string item;
            while (!s.Stop && s.Commands.TryDequeue(out item))
            {
                var parts = item.Split('\u0001');
                var sent = parts[0].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (sent.Length == 1 && sent[0].StartsWith(MenuSwitch.Prefix, StringComparison.Ordinal)) { SwitchMenu(s, radio, sent[0], parts[1]); continue; }
                if (sent.Length == 1 && sent[0].StartsWith(EdgeCommand, StringComparison.Ordinal)) { ChangeEdges(radio, s, sent[0]); continue; }
                if (sent.Length == 1 && sent[0].StartsWith(TxBandCommand, StringComparison.Ordinal)) { ChangeTxBand(s, radio, sent[0].EndsWith("1", StringComparison.Ordinal)); continue; }
                if (sent.Length == 1 && sent[0].StartsWith(FilterCommand, StringComparison.Ordinal)) { ChangeFilter(s, radio, sent[0].Substring(FilterCommand.Length)); continue; }
                if (sent.Length == 1 && sent[0] == TxShift.Command + "0") { ClearShift(radio, parts[1]); continue; }
                if (sent.Contains("VX1") && !VoxAllowed(s, radio)) continue;
                if (sent.Any(x => x.StartsWith("VX", StringComparison.Ordinal))) s.VoxAfterTx = false;
                bool keep = KeepsMode(sent);
                string kept = null;
                foreach (var cmd in sent)
                    if (keep && cmd == "MA") kept = LeaveMemory(radio);
                    else if (cmd.Length == 3 && cmd.StartsWith(TxShift.Command, StringComparison.Ordinal)) ClearLeftover(radio, cmd[2] == '0');
                    else radio.SendCommand(cmd + ";");
                if (kept != null) sent = sent.Append(kept).ToArray(); // mit prüfen
                if (sent.Any(TouchesFilter)) s.FilterStale = s.ModeStale = true;
                if (parts[1].StartsWith(Quiet, StringComparison.Ordinal)) continue;
                log("→ " + parts[1] + "   (" + parts[0] + ")");
                Verify(s, radio, sent, parts.Length > 2 ? parts[2] : null);
            }
        }

        /// <summary>Interner Auftrag, geht nicht ans Gerät: „ZWFT8“ = Filter für FT8 anpassen, „ZW“ = gemerkten Filter zurück.</summary>
        private const string FilterCommand = "ZW";
        /// <summary>Gemerkte Filterwerte. MainForm setzt hier den dauerhaften Speicher ein.</summary>
        public FilterMemory Filters = new FilterMemory(null, "");
        /// <summary>Ergebnis von FitFilter und RestoreFilter. Aus dem CAT-Thread.</summary>
        public event Action<FilterResult> FilterChanged;

        /// <summary>Filterbandbreite für diesen Decoder einstellen (nach den schon wartenden Befehlen, z. B. einer Abstimmung).</summary>
        public void FitFilter(string decoder) { Enqueue(FilterCommand + decoder, ""); }
        public void RestoreFilter() { Enqueue(FilterCommand, ""); }

        private void ChangeFilter(Session s, Ft991a radio, string decoder)
        {
            Action<string> say = x => log(x);
            var r = decoder.Length > 0 ? DigitalFilter.Fit(rig, radio, Filters, decoder, say) : DigitalFilter.Restore(rig, radio, Filters, say);
            if (s != session) return;
            if (r.Outcome == FilterOutcome.Set || r.Outcome == FilterOutcome.Restored || r.Outcome == FilterOutcome.Failed)
                foreach (var f in rig.LiveFuncs.Where(x => x.Key == "NAR" || x.Key == "WIDTH" || x.Key == "SHIFT" || x.Key == "LOCUT"))
                {
                    string a = radio.QueryFast(f.ReadCmd + ";", f.Prefix);
                    if (a == null || a == "?;") continue;
                    string v = a.Substring(f.Prefix.Length).TrimEnd(';');
                    var vh = ValueChanged; if (vh != null) vh(f.Key, f.Normalize != null ? f.Normalize(v) : v);
                }
            var h = FilterChanged; if (h != null) h(r);
        }

        /// <summary>Vom Programm geänderte Menüeinstellungen (zum Zurücksetzen). MainForm setzt hier den dauerhaften Speicher ein.</summary>
        public MenuChanges MenuChanges = new MenuChanges(null, "");

        private static string ReadMenu(Ft991a radio, string key)
        {
            string a = radio.QueryFast(MenuSwitch.ReadCommand(key), MenuSwitch.Prefix + key);
            return a != null && a.Length > 8 && a.Length % 2 == 1 ? a.Substring(6, a.Length - 7) : null;
        }

        /// <summary>
        /// Menüeinstellung lesen („ZXnnnn“) oder ändern („ZXnnnnww“). Vor jeder Änderung wird der alte Wert gelesen und gemerkt, danach
        /// zurückgelesen. Lässt sich der alte Wert nicht lesen, wird nichts geändert – sonst ginge er verloren.
        /// </summary>
        private void SwitchMenu(Session s, Ft991a radio, string cmd, string text)
        {
            if (cmd.Length < 6) return;
            string key = cmd.Substring(2, 4), wanted = cmd.Substring(6), name = MenuSwitch.Name(rig, key);
            string now = ReadMenu(radio, key);
            if (wanted.Length == 0) { if (now != null) MenuChanges.Observe(key, now); return; }
            if (!MenuSwitch.Valid(rig, key, wanted)) return;
            if (now == null) log("⚠ " + L.F("{0} lässt sich nicht lesen und bleibt deshalb unverändert.", name));
            else
            {
                MenuChanges.Record(key, now, wanted);
                radio.SendCommand(cmd + ";");
                log("→ " + text + "   (" + cmd + ";)");
                string after = ReadMenu(radio, key);
                if (after != null) MenuChanges.Observe(key, now = after);
                log(after == wanted ? "✓ " + L.T("Gerät bestätigt") + "   (" + name + " " + MenuSwitch.Text(rig, key, after) + ")" : "⚠ " + L.F("Das Gerät hat {0} nicht übernommen.", name));
            }
            nextDataMod = default; // Anzeige DATA MOD sofort auffrischen
            var f = rig.LiveFuncs.FirstOrDefault(x => x.Prefix == MenuSwitch.Prefix + key);
            if (f != null && s == session) { var h = ValueChanged; if (h != null) h(f.Key, now ?? "?"); }
        }

        /// <summary>Interner Auftrag, geht nicht ans Gerät: „ZU1“ = Sendebandbreite für eine DXpedition, „ZU0“ = vorherige zurück.</summary>
        private const string TxBandCommand = "ZU";
        /// <summary>Ergebnis von FitTxBand. Aus dem CAT-Thread.</summary>
        public event Action<TxBandState> TxBandChanged;

        /// <summary>
        /// Sendebandbreite im Datenbetrieb für eine DXpedition einstellen bzw. zurückstellen (siehe TxBand). „Zurück“ räumt auch auf, was nach einem
        /// Absturz oder Verbindungsabbruch stehen geblieben ist; ohne gemerkten Wert geht dabei nichts ans Gerät.
        /// </summary>
        public void FitTxBand(bool on) { Enqueue(TxBandCommand + (on ? "1" : "0"), ""); }

        private void ChangeTxBand(Session s, Ft991a radio, bool on)
        {
            var r = TxBandNow(s, radio, on);
            var h = TxBandChanged; if (h != null && s == session) h(r);
        }

        private TxBandState TxBandNow(Session s, Ft991a radio, bool on)
        {
            string key = rig.TxBandKey;
            if (key == null) return new TxBandState(on, on ? TxBandOutcome.Failed : TxBandOutcome.Released);
            var saved = MenuChanges.Entries.FirstOrDefault(x => x.Key == key);
            if (!on && saved == null) { s.TxBandOn = false; return new TxBandState(false, TxBandOutcome.Released); }
            if (OnAir(radio.QueryFast("TX;", "TX")) == true) return new TxBandState(on, TxBandOutcome.Busy);
            string raw = ReadMenu(radio, key), high = rig.TxBandHighKey != null ? ReadMenu(radio, rig.TxBandHighKey) : null;
            var now = TxBand.Parse(rig, raw, high);
            string wide = TxBand.Widen(rig, raw);
            if (now == null || wide == null) return new TxBandState(on, TxBandOutcome.Failed);
            // Steht noch genau der Wert da, den das Programm gesetzt hat? Sonst hat ihn jemand geändert, und der gilt
            bool ours = saved != null && saved.Before != raw && TxBand.Widen(rig, saved.Before) == raw;
            string name = MenuSwitch.Name(rig, key);
            if (!on)
            {
                s.TxBandOn = false;
                if (!ours) { MenuChanges.Observe(key, raw); return new TxBandState(false, TxBandOutcome.Released, now.Value.Low, now.Value.High); }
                SwitchMenu(s, radio, MenuSwitch.SetCommand(key, saved.Before).TrimEnd(';'), name + " → " + MenuSwitch.Text(rig, key, saved.Before));
                bool back = ReadMenu(radio, key) == saved.Before;
                return new TxBandState(false, back ? TxBandOutcome.Released : TxBandOutcome.Failed);
            }
            s.TxBandOn = true;
            if (raw == wide) return new TxBandState(true, ours ? TxBandOutcome.Widened : TxBandOutcome.Fits, now.Value.Low, now.Value.High, ours ? TxBand.Parse(rig, saved.Before)?.Low ?? 0 : 0);
            if (saved != null) MenuChanges.Observe(key, saved.Before); // inzwischen am Gerät geändert: dieser Wert ist jetzt der, der zurückkommt
            SwitchMenu(s, radio, MenuSwitch.SetCommand(key, wide).TrimEnd(';'), name + " → " + MenuSwitch.Text(rig, key, wide));
            var after = TxBand.Parse(rig, ReadMenu(radio, key), high);
            return after is { } a && a.Low <= TxBand.NeededLow ? new TxBandState(true, TxBandOutcome.Widened, a.Low, a.High, now.Value.Low) : new TxBandState(true, TxBandOutcome.Failed, now.Value.Low, now.Value.High);
        }

        /// <summary>Fehler, wie sie ein verschwundener USB-COM-Port auslöst.</summary>
        private static bool IsPortGone(Exception ex)
        {
            return ex is System.IO.IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException || ex is TimeoutException;
        }

        /// <summary>
        /// Port verschwunden (Kabel, WLAN; manche Icom-/Kenwood-Geräte nehmen ihn beim Aus-/Einschalten mit): neu öffnen, sobald er wieder
        /// da ist. null = noch nicht da.
        /// </summary>
        private Ft991a Reopen(Session s, int waitMs)
        {
            s.Wake.WaitOne(waitMs);
            if (s.Stop) return null;
            try { var r = new Ft991a(open(s.Cancel.Token), x => { }, MessageProfile); if (s.Stop) { r.Dispose(); return null; } return r; }
            catch (OperationCanceledException) when (s.Stop) { return null; }
            catch (Exception ex) { if (!IsPortGone(ex) || ex is IcomNetException { Refused: true }) throw; return null; }
        }

        /// <summary>Wert einer Funktion; "" = in dieser Betriebsart nicht verfügbar, null = keine Antwort.</summary>
        private static string ReadValue(Ft991a radio, LiveFunc f)
        {
            string a = radio.QueryFast(f.ReadCmd + ";", f.Prefix);
            return a == null ? null : a == "?;" ? "" : a.Substring(f.Prefix.Length).TrimEnd(';');
        }

        /// <summary>Einstellbare Breite des gewählten Filters in Hz; 0 = fest, nicht je Filter oder nicht gelesen.</summary>
        private int ReadFilterWidth(Ft991a radio, char mode)
        {
            var f = rig.WidthPerFilter && rig.Filters.Group(mode) != null ? FuncByKey("WIDTH") : null;
            int step;
            return f != null && int.TryParse(ReadValue(radio, f), NumberStyles.None, CultureInfo.InvariantCulture, out step) ? Math.Max(0, rig.Filters.Hz(mode, false, step)) : 0;
        }

        private void Loop(Session s)
        {
            string ended = null; // Grund, wenn die Sitzung von selbst endet
            Ft991a radio = null;
            try
            {
                radio = new Ft991a(open(s.Cancel.Token), x => { }, MessageProfile);
                if (s.Stop) return; // während des Verbindens beendet (finally räumt auf)
                RadioOn = null;
                bool connected = TryConnect(radio), offSent = false;
                int misses = 0, modeMisses = 0, reopens = 0;
                // je Durchlauf reihum abgefragte Funktionen (das Profil der Sitzung ändert sich nicht)
                var readable = rig.LiveFuncs.Where(f => f.Kind != LiveKind.Fixed).ToList();
                char lastMode = '0';
                // Ton fürs Relais: nach Kanal-, Band- oder Betriebsartwechsel sofort lesen, nicht erst, wenn er an der Reihe ist
                var toneFuncs = readable.Where(f => f.Prefix == "CT0" || f.Prefix == "CN0").ToArray();
                object toneAt = null;
                int toneNext = 0;
                if (connected) { SetPower(s, true); Raise(s, true, "Live"); log(L.T("Live-Betrieb gestartet – Werte werden laufend vom Gerät gelesen.")); }
                else
                {
                    SetPower(s, false); Raise(s, false, "Gerät aus");
                    log(SilentText);
                }
                var filterFunc = rig.FilterFunc;
                string lastFilter = null; int lastFilterHz = 0;
                char filterMode = '0';
                var nextFilter = Deadline.After(0);
                var pcFunc = FuncByKey("PWR");
                int lastPower = -1;
                long powerMHz = -1;
                while (!s.Stop)
                {
                    try
                    {
                    if (radio == null && !s.Exclusives.IsEmpty)
                        FailPending(s, () => new RadioSilentException(SilentText));
                    if (radio == null)
                    {
                        EndScan(s, L.T("Die Verbindung ist unterbrochen."));
                        DropTransmit(s); ClearQueue(s);
                        // anfangs alle 1,5 s, nach einer halben Minute seltener
                        if ((radio = Reopen(s, ++reopens <= 20 ? 1500 : 5000)) == null) continue;
                        reopens = 0;
                    }
                    Exclusive ex1;
                    if (s.Exclusives.TryDequeue(out ex1)) { RunExclusive(s, radio, ref connected, ex1); if (connected) { misses = 0; SetPower(s, true); } continue; }
                    var txJob = Volatile.Read(ref s.Tx);
                    if (txJob != null) { lastPower = RunTransmit(s, radio, ref connected, offSent, txJob, lastPower); if (connected) misses = 0; continue; }
                    if (s.PowerOffRequested)
                    {
                        s.PowerOffRequested = false;
                        offSent = true; connected = false;
                        radio.PowerOff();
                        Release.Set(false);
                        log("→ " + L.T("Gerät ausschalten") + "   (" + rig.PowerCommandText(false) + ")");
                        SetPower(s, false); Raise(s, false, "Gerät aus");
                    }
                    if (s.PowerOnRequested)
                    {
                        s.PowerOnRequested = false;
                        log("→ " + L.T("Gerät einschalten") + "   (" + rig.PowerCommandText(true) + ")");
                        radio.PowerOn();
                        offSent = false;
                    }
                    if (!connected)
                    {
                        // ausgeschaltet oder stumm: Befehle verwerfen, ab und zu nachsehen, ob es wieder antwortet
                        ClearQueue(s);
                        EndScan(s, L.T("Das Gerät antwortet nicht."));
                        if (s.VoxAfterTx) RefuseVox(s, L.T("Das Gerät antwortet gerade nicht."));
                        connected = TryConnect(radio);
                        if (!connected) { s.Wake.WaitOne(1500); continue; }
                        misses = 0; offSent = false;
                        SetPower(s, true); Raise(s, true, "Live");
                        log(L.T("Gerät antwortet wieder – Live-Betrieb läuft."));
                    }
                    SettleRelease(s, radio, 2);
                    Drain(s, radio);
                    StepSatellite(radio);
                    if (!ScanStep(s, radio, lastPower)) continue;

                    var st = radio.ReadIf();
                    if (!st.Valid)
                    {
                        // nach drei Fehlversuchen gilt das Gerät als aus (auch am Gerät selbst ausgeschaltet)
                        if (++misses >= 3) { connected = false; SetPower(s, false); }
                        // Ein einzelner Aussetzer ändert die Anzeige nicht: Sonst wäre der Wasserfall jedes Mal leer
                        if (offSent || misses >= 2) Raise(s, false, offSent || misses >= 3 ? "Gerät aus" : "keine Antwort");
                        s.Wake.WaitOne(misses == 1 ? 50 : 500); continue;
                    }
                    misses = 0;
                    if (s.ModeStale) { s.ModeStale = false; lastMode = '0'; } // nicht die Betriebsart von vor dem Umstellen zeigen
                    // Betriebsart fehlt: erst beim dritten Mal in Folge als unbekannt anzeigen, eine Antwort kann verloren gehen
                    if (st.Mode == '0' && lastMode != '0' && ++modeMisses < 3) st.Mode = lastMode;
                    else { lastMode = st.Mode; modeMisses = 0; }
                    if (!s.LiveOk) Raise(s, true, "Live"); // nach kurzer Funkstille wieder grün
                    Drain(s, radio); // Regler beim Ziehen nicht auf die Statusabfrage warten lassen
                    string sm = radio.QueryFast("SM0;", "SM0");
                    int smv;
                    if (sm != null && sm.Length >= 7 && int.TryParse(sm.Substring(3, 3), out smv)) st.SMeter = smv;
                    // Messinstrument: Ausgangsleistung immer, SWR nur beim Senden (beides reine Lesebefehle)
                    // Sendezustand vom Gerät (auch PTT, VOX). Zusätzlich die Leistung: gilt auch, wenn das Gerät die Abfrage nicht beantwortet
                    st.PoRaw = ReadMeter(radio, "RM5");
                    st.Transmitting = rig.CanTransmit && (OnAir(radio.QueryFast("TX;", "TX")) == true || st.PoRaw > 8);
                    if (st.Transmitting) { st.SwrRaw = ReadMeter(radio, "RM6"); st.AlcRaw = ReadMeter(radio, "RM4"); }
                    if (nextDataMod.Passed) { dataMod = ReadDataMod(radio); if (!st.Transmitting) PollShift(radio); nextDataMod = Deadline.After(2000); }
                    // Ablage: Beim Abstimmen wandert die Sendefrequenz mit
                    if (txShift is { Active: true } && !st.Transmitting && st.FrequencyHz != shiftHz) PollShift(radio);
                    shiftHz = st.FrequencyHz;
                    st.DataMod = dataMod;
                    if (!WatchRit) nextRit = default;
                    else
                    {
                        // steht eine Sendung an, keine zusätzliche Abfrage davor
                        if (nextRit.Passed && Volatile.Read(ref s.Tx) == null) { rit = Rit.Read(rig, radio); nextRit = Deadline.After(2000); }
                        st.RitHz = rit;
                    }
                    st.Shift = txShift;
                    // anderes Band: Leistung sofort neu lesen, der alte Wert gilt dort nicht unbedingt
                    if (pcFunc != null && st.FrequencyHz / 1000000 != powerMHz)
                    {
                        string pw = radio.QueryFast(pcFunc.ReadCmd + ";", pcFunc.Prefix);
                        int watts;
                        lastPower = pw != null && pw.StartsWith(pcFunc.Prefix, StringComparison.Ordinal) && int.TryParse(pw.Substring(pcFunc.Prefix.Length).TrimEnd(';'), out watts) ? watts : -1;
                        powerMHz = st.FrequencyHz / 1000000;
                    }
                    st.PowerW = lastPower;
                    // Filter für die Anzeige im Kopf: nach einem Wechsel der Betriebsart sofort, sonst zweimal je Sekunde
                    if (filterFunc != null && Volatile.Read(ref s.Tx) == null && (s.FilterStale || st.Mode != filterMode || nextFilter.Passed))
                    {
                        s.FilterStale = false;
                        string now = ReadValue(radio, filterFunc);
                        int hz = now == null ? 0 : ReadFilterWidth(radio, st.Mode);
                        // hat jemand am Gerät gerade umgeschaltet, gehört die Breite vielleicht schon zum anderen Filter
                        if (hz > 0 && (now != lastFilter || hz != lastFilterHz) && ReadValue(radio, filterFunc) != now) hz = 0;
                        if (now != null || st.Mode != filterMode) { lastFilter = now; lastFilterHz = hz; }
                        filterMode = st.Mode; nextFilter = Deadline.After(500);
                    }
                    st.Filter = lastFilter; st.FilterHz = lastFilterHz;
                    if (s == session) { var sh = StatusChanged; if (sh != null) sh(st); }
                    ScanHeld(s, radio, st);

                    object here = (st.State, st.Channel, st.MemoryKey, st.Mode, st.FrequencyHz / 1000000);
                    if (!here.Equals(toneAt)) { toneAt = here; toneNext = toneFuncs.Length; }
                    // pro Durchlauf drei Funktionen lesen (rundum)
                    for (int i = 0; i < 3 && !s.Stop && s.Commands.IsEmpty && Volatile.Read(ref s.Tx) == null; i++)
                    {
                        Drain(s, radio);
                        var f = toneNext > 0 ? toneFuncs[toneFuncs.Length - toneNext--] : readable[next++ % readable.Count];
                        bool hold;
                        lock (s.HoldUntil) { Deadline until; hold = s.HoldUntil.TryGetValue(f.Key, out until) && !until.Passed; }
                        if (hold) continue;
                        string a = radio.QueryFast(f.ReadCmd + ";", f.Prefix);
                        string v = a == null ? null : a == "?;" ? "?" : a.Substring(f.Prefix.Length).TrimEnd(';');
                        if (v == null) continue;
                        if (v != "?" && f.Prefix.StartsWith(MenuSwitch.Prefix, StringComparison.Ordinal)) MenuChanges.Observe(f.Prefix.Substring(2), v);
                        if (f.Normalize != null) v = f.Normalize(v);
                        if (f == pcFunc) { int p; if (int.TryParse(v, out p)) lastPower = p; }
                        if (s == session) { var vh = ValueChanged; if (vh != null) vh(f.Key, v); }
                    }
                    s.Wake.WaitOne(120); // früher weiter, sobald etwas zu senden ist
                    }
                    catch (Exception ex)
                    {
                        if (s.Stop || !IsPortGone(ex) || ex is IcomNetException { Refused: true }) throw;
                        if (radio != null) try { radio.Dispose(); } catch { }
                        radio = null;
                        SetPower(s, false);
                        // Kabel gezogen oder WLAN weg: von selbst wieder verbinden, bis der Live-Betrieb angehalten wird
                        if (!offSent) log(L.F("Verbindung unterbrochen: {0} Das Programm verbindet sich von selbst wieder, sobald es geht.", ex.Message));
                        Raise(s, false, offSent ? "Gerät aus" : "getrennt");
                        connected = false; misses = 0;
                    }
                }
                // Beenden mit eingeschaltetem DXpedition-Modus: Sendebandbreite zurück. Gelingt es nicht, holt es die nächste Verbindung nach
                if (connected && radio != null) SettleRelease(s, radio, 6);
                if (s.TxBandOn && connected && radio != null) TxBandNow(s, radio, false);
                EndSatellite(connected ? radio : null);
            }
            catch (OperationCanceledException) when (s.Stop) { } // Verbindungsaufbau wegen Stop abgebrochen
            catch (UnauthorizedAccessException)
            {
                log(L.T("Live-Betrieb: COM-Port ist belegt – läuft ein anderes CAT-Programm (WSJT-X, Log)?"));
                s.LiveOk = false; ended = "Port belegt";
            }
            catch (Exception ex)
            {
                log(L.T("Live-Betrieb beendet: ") + ex.Message);
                s.LiveOk = false; ended = "getrennt";
            }
            finally
            {
                EndSatellite(null); // nur noch der Hinweis, falls die Verbindung vorher abgerissen ist
                if (radio != null) try { radio.Dispose(); } catch { }
                EndScan(s, null);
                ClearQueue(s); // Befehle dieser Sitzung verfallen mit ihr
                if (s.Stop) Raise(s, false, "pausiert");
                FailPending(s);
                s.Done.TrySetResult(true);
                FailTransmit(s);
                if (ended != null && !s.Stop) Raise(s, false, ended); // erst jetzt: Running ist dann schon false, die Taste „Live“ zeigt „starten“
            }
        }

        private void Raise(Session s, bool ok, string text)
        {
            s.LiveOk = ok;
            if (s != session) return;
            var h = StateChanged; if (h != null) h(ok, text);
        }
    }
}
