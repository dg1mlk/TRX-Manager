using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Ablage (DUP−/DUP+) und Split, wie das Gerät sie meldet: Gesendet wird dann nicht auf der angezeigten Frequenz. Digital wird so nie
    /// gesendet; für Knopf TX und VOX gelten die Bandgrenzen auf der wirklichen Sendefrequenz (Relaisbetrieb).
    /// Icom (CI-V): 0F lesen (00/10 = aus, 01 = Split, 11 = DUP−, 12 = DUP+), 0C = Ablage, 1C 03 = Sendefrequenz. FT-991A: FT, FB, IF P10 und
    /// Menü 080–083. TS-590S: IF (Split) bzw. FR/FT. // ungeprüft am Gerät
    /// </summary>
    public sealed class TxShift
    {
        /// <summary>
        /// Unknown: Das Gerät hat nicht oder unverständlich geantwortet. NotReported: Es hat Split und DUP, beantwortet die Abfrage aber grundsätzlich
        /// nicht (IC-910H). Beides zählt nie als „aus“.
        /// </summary>
        public enum Kind { None, Split, Minus, Plus, Unknown, NotReported }

        public readonly Kind State;
        /// <summary>Wirkliche Sendefrequenz, -1 = unbekannt.</summary>
        public readonly long TxHz;
        private readonly bool icom;

        public TxShift(Kind state, long txHz, bool icom) { State = state; TxHz = txHz > 0 ? txHz : -1; this.icom = icom; }

        public static readonly TxShift NoAnswer = new TxShift(Kind.Unknown, -1, false);

        /// <summary>Ablage oder Split ist sicher eingeschaltet. false heißt nicht „aus“, siehe Known.</summary>
        public bool Active { get { return Known && State != Kind.None; } }
        public bool Known { get { return State != Kind.Unknown && State != Kind.NotReported; } }

        /// <summary>„Split“, „DUP−“ (Icom) bzw. „Ablage −“.</summary>
        public string Name
        {
            get { return State == Kind.Split ? "Split" : State == Kind.Minus ? (icom ? "DUP−" : L.T("Ablage −")) : State == Kind.Plus ? (icom ? "DUP+" : L.T("Ablage +")) : ""; }
        }

        /// <summary>Kurz für die Frequenzanzeige: „SPLIT“, „DUP−“, „DUP+“.</summary>
        public string Sign { get { return State == Kind.Split ? "SPLIT" : State == Kind.Minus ? "DUP−" : State == Kind.Plus ? "DUP+" : ""; } }

        /// <summary>Warum so nicht digital gesendet wird; null = sicher keine Ablage, kein Split.</summary>
        public string Problem
        {
            get
            {
                return State == Kind.NotReported ? L.T("Dieses Gerät meldet nicht, ob Ablage (DUP) oder Split eingeschaltet ist. Die Sendefrequenz ist damit unbekannt, deshalb sendet das Programm nicht. Die Sprechtaste am Gerät geht wie immer.")
                    : !Known ? L.T("Das Gerät meldet gerade nicht, ob Ablage (DUP) oder Split eingeschaltet ist. Die Sendefrequenz ist damit unbekannt, bitte gleich noch einmal versuchen.")
                    : !Active ? null
                    : TxHz > 0 ? L.F("{0} ist am Gerät eingeschaltet, gesendet würde auf {1} MHz. Digital wird so nicht gesendet: bitte {0} ausschalten.", Name, RigControl.FormatMHz(TxHz))
                    : L.F("{0} ist am Gerät eingeschaltet, gesendet würde auf einer anderen Frequenz. Digital wird so nicht gesendet: bitte {0} ausschalten.", Name);
            }
        }

        /// <summary>Hinweis nach dem Ausschalten.</summary>
        public static string ClearedText(TxShift was) { return L.F("{0} ist jetzt aus, gesendet wird auf der angezeigten Frequenz.", was.Name); }

        /// <summary>Zum Vergleichen und Anzeigen, "" = aus.</summary>
        public static string Key(TxShift s) { return s == null ? "" : !s.Known ? "?" : s.Active ? s.Name + s.TxHz : ""; }

        /// <summary>Zwischensprache: „ZD;“ = lesen, „ZD0;“ = ausschalten (nur auf Klick, siehe RigControl.ClearShift und Tune), „ZD1;“ = nur DUP, nicht Split (nur in LiveController).</summary>
        public const string Command = "ZD";

        /// <summary>Zwischensprache: Sendefrequenz laut Gerät (Icom 1C 03) bzw. Antwort dazu, „?;“ = kennt das Gerät nicht.</summary>
        public const string SentCommand = "ZE";

        /// <summary>
        /// Gleich nach dem Tasten mit Ablage oder Split: die Sendefrequenz, falls das Gerät eindeutig auf einer anderen sendet, sonst 0. Gefragt wird nach
        /// der Sendefrequenz (1C 03) und der angezeigten (03, beim Senden ebenfalls die Sendefrequenz); stimmt eine davon, ist alles gut.
        /// </summary>
        internal static long WrongSent(Ft991a radio, long wantedHz, out bool confirmed)
        {
            long wrong = 0;
            confirmed = false;
            for (int i = 0; i < 2; i++) // zweimal, falls die Anzeige dem Tasten nachhinkt
            {
                wrong = 0;
                foreach (string c in new[] { SentCommand, "FA" })
                {
                    string a = radio.QueryFast(c + ";", c);
                    long hz;
                    if (a == null || a.Length < 4 || !long.TryParse(a.Substring(2).TrimEnd(';'), NumberStyles.None, CultureInfo.InvariantCulture, out hz) || hz <= 0) { if (c == SentCommand) return 0; continue; }
                    if (Math.Abs(hz - wantedHz) < 1000) { confirmed = true; return 0; }
                    if (c == SentCommand) wrong = hz;
                }
                System.Threading.Thread.Sleep(30);
            }
            return wrong;
        }

        /// <summary>Kann das Programm Ablage und Split auf Knopfdruck ausschalten? Nur bei Icom belegt (0F 00 bzw. 0F 10).</summary>
        public static bool CanClear(RigProfile rig) { return rig.Protocol == RigProtocol.IcomCiv && rig.CanTransmit; }

        /// <summary>Antwort der Brücken: ZD + Zustand (0–5) + Sendefrequenz (9 Ziffern, --------- = unbekannt).</summary>
        public static string Answer(Kind state, long txHz) { return Command + (int)state + (txHz > 0 ? txHz.ToString("D9", CultureInfo.InvariantCulture) : "---------") + ";"; }

        public static TxShift Parse(RigProfile rig, string answer)
        {
            var m = answer == null ? null : Regex.Match(answer, @"^ZD([0-5])(\d{9}|-{9});$");
            if (m == null || !m.Success) return null;
            long hz;
            return new TxShift((Kind)(m.Groups[1].Value[0] - '0'), long.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out hz) ? hz : -1, rig.Protocol == RigProtocol.IcomCiv);
        }

        /// <summary>
        /// Zustand lesen (nur Abfragen). Keine oder eine unverständliche Antwort ist Unknown. null = Empfänger, oder das Icom lehnt 0F ab: Ob es den
        /// Befehl nicht kennt oder nur gerade nicht ausführt, entscheidet der LiveController.
        /// </summary>
        public static TxShift Read(RigProfile rig, Ft991a radio)
        {
            if (!rig.CanTransmit) return null;
            if (rig.Protocol == RigProtocol.YaesuCat) return ReadYaesu(radio);
            string a = radio.QueryFast(Command + ";", Command);
            return a == "?;" && rig.Protocol == RigProtocol.IcomCiv ? null : Parse(rig, a) ?? NoAnswer;
        }

        private static TxShift ReadYaesu(Ft991a radio)
        {
            string a = radio.QueryFast("IF;", "IF");
            if (a == null || a.Length < 27) return NoAnswer;
            // von hinten: P10 Ablage, P9 (2 Stellen), P8, P7 Speicher/VFO, P6 Betriebsart
            char shift = a[a.Length - 2], state = a[a.Length - 6], mode = a[a.Length - 7];
            long hz;
            if (!long.TryParse(a.Substring(5, 9), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) return NoAnswer;
            string ft = state == '0' ? radio.QueryFast("FT;", "FT") : "FT0;";
            if (ft != "FT0;" && ft != "FT1;") return NoAnswer;
            if (ft == "FT1;")
            {
                string b = radio.QueryFast("FB;", "FB");
                long tx;
                return new TxShift(Kind.Split, b != null && b.Length == 12 && long.TryParse(b.Substring(2, 9), NumberStyles.None, CultureInfo.InvariantCulture, out tx) ? tx : -1, false);
            }
            // Die Ablage wirkt nur in FM
            bool fm = mode == '4' || mode == 'A' || mode == 'B' || mode == 'E';
            if (fm && (shift < '0' || shift > '2')) return NoAnswer;
            if (!fm || shift == '0') return new TxShift(Kind.None, hz, false);
            string menu = hz < 30000000 ? "EX080" : hz < 60000000 ? "EX081" : hz < 200000000 ? "EX082" : "EX083";
            string v = radio.QueryFast(menu + ";", menu);
            int khz;
            bool known = v != null && v.Length > 6 && int.TryParse(v.Substring(5).TrimEnd(';'), NumberStyles.None, CultureInfo.InvariantCulture, out khz) && khz > 0;
            khz = known ? int.Parse(v.Substring(5).TrimEnd(';'), CultureInfo.InvariantCulture) : 0;
            return new TxShift(shift == '1' ? Kind.Plus : Kind.Minus, known ? hz + (shift == '1' ? 1000L : -1000L) * khz : -1, false);
        }
    }
}
