// Suchlauf über die Speicherkanäle der Liste im Live-Betrieb (Wunsch DG1MLK 2027-01-02).
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Wie lange der Suchlauf auf einem belegten Kanal bleibt (wählbar, Entscheidung DG1MLK 2027-01-02).</summary>
    public static class ScanHold
    {
        /// <summary>Bleibt, solange der Kanal belegt ist; jeder andere Wert ist eine feste Zeit in Sekunden.</summary>
        public const int UntilClear = 0;
        /// <summary>Feste Zeiten zur Auswahl; Knöpfe, Texte und Datei richten sich danach (DG1MLK 2027-01-02).</summary>
        public static readonly int[] Seconds = { 3, 15, 30 };
    }

    /// <summary>Ein Kanal des Suchlaufs; Command = Aufruf in der Zwischensprache (RigProfile.MemoryRecall).</summary>
    public sealed record ScanChannel(string Key, string Label, string Command, long Hz);

    /// <summary>Stand des Suchlaufs für die Anzeige. Active = false: beendet, Ended nennt den Grund (null = vom Benutzer beendet).</summary>
    public sealed record ScanState(bool Active, bool Held, string? Key, int Index, int Count, string? Ended);

    /// <summary>
    /// Ablauf eines Suchlaufs, ohne Gerät und ohne Oberfläche. Der CAT-Thread fragt vor jedem Kanalwechsel <see cref="TryLeave"/>; danach kann
    /// <see cref="End"/> (Senden, Klick, Esc) den Wechsel nicht mehr überholen: Entweder steht das Gerät fest auf dem gehaltenen Kanal, oder es suchte noch.
    /// </summary>
    internal sealed class ChannelScan
    {
        /// <summary>So lange bleibt er nach dem Ende des Signals (ms).</summary>
        internal const int HoldMs = 3000;

        private readonly object gate = new();
        private readonly IReadOnlyList<ScanChannel> channels;
        private readonly HashSet<string> stale = new();
        private HashSet<string> skipped;
        private int pos;
        private bool ended, held, next;
        private Deadline until;

        internal int Hold;
        /// <summary>Haltezeit ab dem Anhalten.</summary>
        internal int HoldTime { get { return Hold == ScanHold.UntilClear ? HoldMs : Hold * 1000; } }
        /// <summary>Kanal, auf dem das Gerät bestätigt steht; null = noch keiner.</summary>
        internal ScanChannel? At;
        /// <summary>Aufeinanderfolgende Runden ohne brauchbare Antwort bzw. mit abweichender Frequenz. Nur CAT-Thread.</summary>
        internal int Silent, Moved;

        internal ChannelScan(IReadOnlyList<ScanChannel> channels, string? after, IEnumerable<string> skipped, int hold)
        {
            this.channels = channels;
            this.skipped = new HashSet<string>(skipped);
            Hold = hold;
            pos = after == null ? -1 : channels.ToList().FindIndex(c => c.Key == after); // -1: beginnt mit dem ersten
        }

        internal bool Ended { get { lock (gate) return ended; } }
        internal bool Held { get { lock (gate) return held; } }

        private bool Usable(ScanChannel c) { return !skipped.Contains(c.Key) && !stale.Contains(c.Key); }

        internal ScanState State
        {
            get
            {
                lock (gate)
                {
                    var usable = channels.Where(Usable).ToList();
                    return new ScanState(!ended, held, pos >= 0 ? channels[pos].Key : null, pos >= 0 ? usable.IndexOf(channels[pos]) + 1 : 0, usable.Count, null);
                }
            }
        }

        /// <summary>Nächster Kanal, oder null: gehalten, beendet oder keiner übrig (<see cref="Empty"/>).</summary>
        internal ScanChannel? TryLeave()
        {
            lock (gate)
            {
                if (ended || held && !next && !until.Passed) return null;
                held = next = false;
                for (int i = 1; i <= channels.Count; i++)
                {
                    int p = (pos + i) % channels.Count;
                    if (!Usable(channels[p])) continue;
                    pos = p;
                    return channels[p];
                }
                return null;
            }
        }

        internal bool Empty { get { lock (gate) return !channels.Any(Usable); } }

        /// <summary>Kanal ist belegt: anhalten. false = inzwischen beendet oder weitergeschaltet.</summary>
        internal bool Stay()
        {
            lock (gate)
            {
                if (ended || next) return false;
                held = true;
                until = Deadline.After(HoldTime);
                return true;
            }
        }

        /// <summary>Rauschsperre des gehaltenen Kanals: Bis zum Signalende beginnt die Haltezeit mit jedem „offen“ neu.</summary>
        internal void Heard(bool open) { lock (gate) if (open && Hold == ScanHold.UntilClear) until = Deadline.After(HoldMs); }

        /// <summary>Haltewahl während des Suchlaufs geändert: gilt ab jetzt.</summary>
        internal void SetHold(int hold) { lock (gate) { if (Hold == hold) return; Hold = hold; if (held) until = Deadline.After(HoldTime); } }

        internal void Next() { lock (gate) next = true; }

        internal void Skip(IEnumerable<string> keys)
        {
            lock (gate)
            {
                skipped = new HashSet<string>(keys);
                if (pos >= 0 && skipped.Contains(channels[pos].Key)) next = true;
            }
        }

        /// <summary>Am Gerät steht auf diesem Platz etwas anderes als in der Liste: in diesem Lauf auslassen.</summary>
        internal void MarkStale(string key) { lock (gate) { stale.Add(key); held = false; } }

        /// <summary>Beenden. first = dieser Aufruf hat ihn beendet; Ergebnis: Er hielt gerade auf einem Kanal.</summary>
        internal bool End(out bool first)
        {
            lock (gate) { first = !ended; ended = true; return held; }
        }
    }

    public sealed partial class LiveController
    {
        /// <summary>So lange hat die Rauschsperre nach dem Kanalwechsel Zeit zu öffnen; danach gilt der Kanal als frei. // ungeprüft am Gerät</summary>
        private const int SettleMs = 160;
        /// <summary>Zweite Abfrage, bevor ein Kanal als belegt gilt: Direkt nach dem Umschalten kann noch der Stand des vorigen Kanals gemeldet werden.</summary>
        private const int ConfirmMs = 80;

        /// <summary>Stand des Suchlaufs. Aus dem CAT-Thread oder dem Thread, der ihn beendet.</summary>
        public event Action<ScanState>? ScanChanged;

        private ChannelScan? Scan { get { var s = session; return s?.Scan; } }
        public bool Scanning { get { return Scan != null; } }
        /// <summary>Der Suchlauf wechselt gerade die Kanäle (hält nicht).</summary>
        public bool Seeking { get { return Scan is { Held: false }; } }

        /// <summary>
        /// Suchlauf beginnen, mit dem Kanal nach <paramref name="after"/>. Gesendet, gespeichert und am Gerät eingestellt wird dabei nichts, es werden nur Kanäle
        /// aufgerufen. Er endet mit <see cref="StopScan"/>, mit jedem Befehl, der das Gerät verstellt, beim Senden und wenn am Gerät gedreht wird.
        /// </summary>
        public bool StartScan(IReadOnlyList<ScanChannel> channels, string? after, IEnumerable<string> skipped, int hold)
        {
            var s = Active;
            if (s == null || Volatile.Read(ref s.Tx) != null) return false;
            var scan = new ChannelScan(channels, after, skipped, hold);
            if (scan.Empty) return false;
            EndScan(s, null);
            s.Scan = scan;
            log("→ " + L.F("Suchlauf über {0} Speicherkanäle", scan.State.Count));
            Report(s, scan.State);
            s.Wake.Set();
            return true;
        }

        public void StopScan() { var s = session; if (s != null) EndScan(s, null); }
        /// <summary>Sofort weiter, auch wenn der Kanal belegt ist.</summary>
        public void ScanNext() { var s = session; s?.Scan?.Next(); s?.Wake.Set(); }
        public void SetScanSkipped(IEnumerable<string> keys) { var s = session; s?.Scan?.Skip(keys); s?.Wake.Set(); }
        public void SetScanHold(int hold) { Scan?.SetHold(hold); }

        private void Report(Session s, ScanState state) { if (s == session) ScanChanged?.Invoke(state); }

        /// <summary>Suchlauf beenden, falls einer läuft. Ergebnis: Das Gerät steht fest auf einem Kanal (kein Suchlauf, oder er hielt gerade).</summary>
        private bool EndScan(Session s, string? why)
        {
            var scan = s.Scan;
            if (scan == null) return true;
            bool held = scan.End(out bool first);
            if (!first) return held;
            s.Scan = null;
            log(L.T("Suchlauf beendet") + (why == null ? "" : ": " + why));
            Report(s, scan.State with { Ended = why });
            return held;
        }

        /// <summary>Befehle, die das Gerät auf eine andere Frequenz stellen oder mit VOX senden lassen: Dann hat der Suchlauf nichts mehr zu sagen.</summary>
        private static bool EndsScan(string command)
        {
            return command.Split(';').Any(c => c.Length > 2 && (c.StartsWith("FA", StringComparison.Ordinal) || c.StartsWith("MC", StringComparison.Ordinal) || c.StartsWith("MD0", StringComparison.Ordinal) && c.Length > 3
                || c.StartsWith("CH", StringComparison.Ordinal) || c.StartsWith("BK0", StringComparison.Ordinal) && c.Length > 3 || c == "VX1") || c == "MA");
        }

        /// <summary>BY; = Rauschsperre offen? null = keine Antwort. refused: Das Gerät kennt die Abfrage nicht.</summary>
        private static bool? SquelchOpen(Ft991a radio, out bool refused)
        {
            string? a = radio.QueryFast("BY;", "BY");
            refused = a == "?;";
            return a == null || refused || a.Length < 4 ? null : a[2] == '1';
        }

        /// <summary>
        /// Einen Kanal weiter. true = jetzt die normale Abfrage machen (kein Suchlauf, gehalten oder Gerät stumm), false = gleich der nächste Kanal.
        /// </summary>
        private bool ScanStep(Session s, Ft991a radio, int powerW)
        {
            var scan = s.Scan;
            if (scan == null) return true;
            // Nie den Kanal wechseln, während das Gerät sendet (Mikrofontaste, VOX)
            if (rig.CanTransmit)
            {
                bool? air = OnAir(radio.QueryFast("TX;", "TX"));
                if (air == true) { EndScan(s, L.T("Das Gerät sendet.")); return true; }
                if (air == null) { Unanswered(s, scan); return true; }
            }
            var from = scan.At;
            var to = scan.TryLeave();
            if (to == null)
            {
                if (scan.Empty) EndScan(s, L.T("kein Kanal übrig."));
                return true;
            }
            Report(s, scan.State);
            bool quick = from != null && rig is IcomProfile { HasMemoryGroups: true };
            radio.SendCommand(quick ? QuickRecall + to.Command.Substring(2) : to.Command); // gleiche Gruppe: nur die Kanalnummer
            bool? open = null;
            for (var settle = Deadline.After(SettleMs); ;)
            {
                open = SquelchOpen(radio, out bool refused);
                if (refused) { EndScan(s, L.T("Das Gerät meldet nicht, ob die Rauschsperre offen ist.")); return true; }
                if (open == true)
                {
                    Thread.Sleep(ConfirmMs);
                    if (SquelchOpen(radio, out _) != false) break;
                    open = false;
                }
                if (settle.Passed) break;
                Thread.Sleep(15);
            }
            var st = radio.ReadIf();
            if (!st.Valid || open == null) { scan.At = null; Unanswered(s, scan); return true; }
            scan.Silent = 0;
            if (st.FrequencyHz != to.Hz || st.State == '0')
            {
                long wrong = st.FrequencyHz;
                if (scan.Ended) return true;
                radio.SendCommand(to.Command); // vollständig, mit Speicherbetrieb und Gruppe
                Thread.Sleep(60);
                st = radio.ReadIf();
                if (!st.Valid) { scan.At = null; Unanswered(s, scan); return true; }
                if (st.FrequencyHz != to.Hz)
                {
                    log("⚠ " + L.F("Kanal {0} passt am Gerät nicht zur Liste und wird ausgelassen.", to.Label));
                    scan.MarkStale(to.Key);
                    scan.At = null;
                    if (scan.Empty) EndScan(s, L.T("Die Kanäle am Gerät passen nicht zur Liste. Bitte neu lesen."));
                    return false;
                }
                // Weder der alte noch der neue Kanal: Jemand hat am Gerät gedreht. Sonst war nur ein Befehl verloren gegangen
                if (from != null && wrong != from.Hz) { EndScan(s, L.T("Das Gerät wurde verstellt.")); return true; }
                open = SquelchOpen(radio, out _) == true;
            }
            scan.At = to;
            scan.Moved = 0;
            txShift = null; nextDataMod = default; // Ablage des Kanals: beim Halten sofort neu lesen
            st.PowerW = powerW; st.DataMod = dataMod;
            if (s == session && !scan.Ended) StatusChanged?.Invoke(st);
            if (open != true || !scan.Stay()) return false;
            Report(s, scan.State);
            return true;
        }

        /// <summary>Bleiben die Antworten aus, hört der Suchlauf auf, statt blind weiterzuschalten.</summary>
        private void Unanswered(Session s, ChannelScan scan) { if (++scan.Silent >= 5) EndScan(s, L.T("Das Gerät antwortet nicht.")); }

        /// <summary>Gehaltener Kanal, nach der normalen Abfrage: Sendet jemand, wurde gedreht, ist das Signal noch da?</summary>
        private void ScanHeld(Session s, Ft991a radio, RadioStatus st)
        {
            if (s.Scan is not { Held: true, At: { } at } scan) return;
            if (st.Transmitting) { EndScan(s, L.T("Das Gerät sendet.")); return; }
            // Eine einzelne abweichende Antwort kann gestört sein
            scan.Moved = st.FrequencyHz != at.Hz || st.State == '0' ? scan.Moved + 1 : 0;
            if (scan.Moved >= 2) { EndScan(s, L.T("Das Gerät wurde verstellt.")); return; }
            bool? open = SquelchOpen(radio, out _);
            if (open == null) Unanswered(s, scan);
            else { scan.Silent = 0; scan.Heard(open.Value); }
        }

        /// <summary>Kanalaufruf für den Suchlauf, nur IC-705/IC-7110: Steht die Gruppe schon, geht nur die Kanalnummer ans Gerät.</summary>
        internal const string QuickRecall = "ZK";
    }
}
