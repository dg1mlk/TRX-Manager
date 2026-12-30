// Bandbreite des Geräts passend zur digitalen Betriebsart (Wunsch DG1MLK 2026-12-29): einmal je Betriebsart setzen, vorherige Werte merken.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    public enum FilterOutcome { Set, Unchanged, WrongMode, Unsupported, Failed, Restored, NothingStored }

    /// <summary>Ergebnis von LiveController.FitFilter bzw. RestoreFilter. Hz ≤ 0 = nicht bekannt.</summary>
    public sealed class FilterResult
    {
        public FilterOutcome Outcome;
        public string Decoder = "";
        public int OldHz, NewHz;
    }

    /// <summary>
    /// Vor der Anpassung gemerkte Filterwerte, je Betriebsart und (Icom, Kenwood) Filterwahl, denn so merkt sie sich auch das Gerät.
    /// Außerdem der Haken „Filter automatisch“. Datei: eine Zeile je Wert, getrennt nach Gerät. path null = nur im Speicher.
    /// </summary>
    public sealed class FilterMemory
    {
        /// <summary>Restore: Befehle für den Stand davor („SH011;ZB128128;“). Applied: Werte, die das Programm eingestellt hat.</summary>
        public sealed class Entry { public string Restore, Applied; public int Hz; }

        private readonly string path, device;
        private readonly object gate = new object();
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private bool auto = true;

        public FilterMemory(string path, string device)
        {
            this.path = path; this.device = device;
            if (path == null) return;
            foreach (var line in SafeFile.ReadLinesOrEmpty(path))
            {
                var c = line.Split('¦');
                if (c.Length < 3 || c[0] != device) continue;
                if (c[1] == "auto") { auto = c[2] != "0"; continue; }
                int hz;
                if (c.Length == 5 && int.TryParse(c[4], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out hz)) entries[c[1]] = new Entry { Restore = c[2], Applied = c[3], Hz = hz };
            }
        }

        public bool Auto { get { lock (gate) return auto; } set { lock (gate) { if (auto == value) return; auto = value; Save(); } } }
        public bool Any { get { lock (gate) return entries.Count > 0; } }
        public Entry Get(string key) { lock (gate) { Entry e; return entries.TryGetValue(key, out e) ? e : null; } }

        /// <summary>false = ließ sich nicht dauerhaft merken.</summary>
        public bool Put(string key, Entry e) { lock (gate) { entries[key] = e; return Save(); } }
        public void Remove(string key) { lock (gate) { if (entries.Remove(key)) Save(); } }

        private bool Save()
        {
            if (path == null) return true;
            try
            {
                SafeFile.Exclusive(path, () =>
                {
                    var lines = SafeFile.ReadLinesOrEmpty(path).Where(l => !l.StartsWith(device + "¦", StringComparison.Ordinal)).ToList();
                    lines.Add(device + "¦auto¦" + (auto ? "1" : "0"));
                    foreach (var e in entries) lines.Add(string.Join("¦", device, e.Key, e.Value.Restore, e.Value.Applied, e.Value.Hz.ToString(CultureInfo.InvariantCulture)));
                    SafeFile.WriteAllLines(path, lines);
                    return true;
                });
                return true;
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return false; }
        }
    }

    /// <summary>Was eingestellt wird, und der Ablauf am Gerät (läuft im CAT-Thread des LiveControllers).</summary>
    public static class DigitalFilter
    {
        /// <summary>Icom: Twin PBT innen und außen, je 000–255, 128 = Mitte. Getrennt gelesen, damit sich beide zurücksetzen lassen.</summary>
        public const string Pbt = "ZB";

        /// <summary>Gebrauchte Bandbreite; 0 = Betriebsart des Geräts passt nicht zum Decoder (dort nichts verstellen).</summary>
        public static int WantedHz(string decoder, char rigMode)
        {
            bool upper = rigMode == '2' || rigMode == 'C', ssb = upper || rigMode == '1' || rigMode == '8';
            switch (decoder)
            {
                case "FT8": case "FT4": case "JS8": return upper ? 3000 : 0;             // ausgewertet werden 200–3000 Hz
                case "AUTO": return ssb ? 3000 : 0;                          // Betriebsart noch unbekannt
                case "WSPR": return upper ? 2400 : 0;                        // 1400–1600 Hz, der Rest hilft beim Einordnen im Spektrum
                case "MFSK": case "OLIVIA": return upper ? 2400 : 0;         // immer oberes Seitenband, Mitte meist bei 1500 Hz
                case "PSK31": case "RTTY": case "SSTV": case "FAX": return ssb ? 2400 : 0; // Töne zwischen 500 und 2300 Hz
                case "CW": return rigMode == '3' || rigMode == '7' ? 500 : 0;
                default: return 0;
            }
        }

        /// <summary>Kleinste Stufe, die reicht, sonst die breiteste; -1 = keine Stufen (AM/FM, IC-R8500).</summary>
        public static int Step(RigProfile rig, char rigMode, int hz)
        {
            var t = rig.Filters;
            if (rig.Protocol == RigProtocol.KenwoodCat && t.Group(rigMode) == "SSB") hz += 300; // dort ist es die obere Grenzfrequenz
            var steps = t.Steps(rigMode, false);
            if (steps.Length == 0) return -1;
            foreach (int s in steps) if (t.Hz(rigMode, false, s) >= hz) return s;
            return steps[steps.Length - 1];
        }

        private static string Read(Ft991a radio, string prefix)
        {
            string a = radio.QueryFast(prefix + ";", prefix);
            return a == null || a == "?;" || a.Length <= prefix.Length + 1 ? null : a.Substring(prefix.Length).TrimEnd(';');
        }

        private static string Key(RigProfile rig, Ft991a radio, out char mode)
        {
            string m = Read(radio, "MD0");
            mode = m != null && m.Length == 1 ? m[0] : '\0';
            if (mode == '\0') return null;
            if (rig.Protocol == RigProtocol.YaesuCat) return mode.ToString();
            string fil = Read(radio, "FL0");
            return fil == null ? null : mode + "/" + fil;
        }

        /// <summary>Verschiebung des Durchlasses in dieser Betriebsart: Befehl; null = keiner.</summary>
        private static string ShiftPrefix(RigProfile rig, char mode)
        {
            if (rig.Protocol == RigProtocol.IcomCiv) return Pbt;
            if (rig.Protocol == RigProtocol.YaesuCat) return "IS0";
            string g = rig.Filters.Group(mode);
            return g == "DATA" ? "IS0" : g == "SSB" ? "SL0" : null; // CW: Mitte folgt dem Mithörton, nicht anfassen
        }

        private static string Centered(string prefix, string now)
        {
            if (prefix == Pbt) return "128128";
            if (prefix == "IS0") return "+0000";
            return string.CompareOrdinal(now, "03") > 0 ? "03" : now; // SL: untere Grenze höchstens 200 Hz
        }

        private static int Hz(RigProfile rig, char mode, bool narrow, string step)
        {
            int i;
            return step != null && int.TryParse(step, NumberStyles.None, CultureInfo.InvariantCulture, out i) ? rig.Filters.Hz(mode, narrow, i) : -1;
        }

        /// <summary>
        /// Bandbreite anpassen: lesen, merken, setzen, zurücklesen. Lässt sich ein Wert nicht lesen, bleibt alles, wie es ist.
        /// log: Protokoll.
        /// </summary>
        public static FilterResult Fit(RigProfile rig, Ft991a radio, FilterMemory memory, string decoder, Action<string> log)
        {
            var r = new FilterResult { Decoder = decoder, Outcome = FilterOutcome.Failed };
            char mode;
            if (rig.Filters is FixedFilters) { r.Outcome = FilterOutcome.Unsupported; return r; }
            string key = Key(rig, radio, out mode);
            if (key == null) return Unreadable(r, log);
            int wanted = WantedHz(decoder, mode);
            if (wanted == 0) { r.Outcome = FilterOutcome.WrongMode; return r; }
            int step = Step(rig, mode, wanted);
            if (step < 0) { r.Outcome = FilterOutcome.Unsupported; return r; }

            string shiftPrefix = ShiftPrefix(rig, mode), nar = "", width = Read(radio, "SH0"), shift = "";
            if (width == null || shiftPrefix != null && (shift = Read(radio, shiftPrefix)) == null) return Unreadable(r, log);
            if (rig.Filters.UsesNarrow && (nar = Read(radio, "NA0")) == null) return Unreadable(r, log);
            bool narrow = nar == "1";
            string now = Signature(nar, width, shift), want = step.ToString("00", CultureInfo.InvariantCulture), center = shiftPrefix == null ? "" : Centered(shiftPrefix, shift);
            r.OldHz = Hz(rig, mode, narrow, width);
            string restore = "SH0" + width + ";" + (shiftPrefix != null ? shiftPrefix + shift + ";" : "");
            // FT-991A, Stufe 00 = Grundeinstellung: nicht in eine andere Stufe gleicher Breite verwandeln
            if (!narrow && shift == center && (width == want || r.OldHz == rig.Filters.Hz(mode, false, step))) { r.NewHz = r.OldHz; r.Outcome = FilterOutcome.Unchanged; return r; }
            if (narrow)
            {
                // Die breite Stufe ist erst nach dem Umschalten lesbar; auch sie muss wieder stimmen
                radio.SendCommand("NA00;");
                string wide = Read(radio, "SH0");
                if (wide == null) { radio.SendCommand("NA01;"); return Unreadable(r, log); }
                restore = "SH0" + wide + ";NA01;" + restore;
            }
            var known = memory.Get(key);
            // Hat der Nutzer seit unserer letzten Einstellung nichts geändert, bleibt der ältere Stand der gemerkte
            var entry = known != null && known.Applied == now ? new FilterMemory.Entry { Restore = known.Restore, Hz = known.Hz } : new FilterMemory.Entry { Restore = restore, Hz = r.OldHz };
            entry.Applied = Signature(nar.Length > 0 ? "0" : "", want, center);
            if (!memory.Put(key, entry)) log("⚠ " + L.T("Die vorherige Filterbandbreite ließ sich nicht speichern; sie ist nur bis zum Beenden gemerkt."));

            string commands = "SH0" + want + ";" + (shiftPrefix != null ? shiftPrefix + center + ";" : ""); // erst Breite: Icom setzt dabei PBT zurück
            Send(radio, commands);
            string after = Read(radio, "SH0"), afterShift = shiftPrefix != null ? Read(radio, shiftPrefix) : "";
            r.NewHz = Hz(rig, mode, false, after);
            if (after != null && afterShift != null) { entry.Applied = Signature(nar.Length > 0 ? "0" : "", after, afterShift); memory.Put(key, entry); }
            log("→ " + L.F("Filter für {0}: {1} (vorher {2})", Name(decoder), Text(rig.Filters.Hz(mode, false, step)), Text(r.OldHz)) + "   (" + (narrow ? "NA00;" : "") + commands + ")");
            r.Outcome = after == want && afterShift == center ? FilterOutcome.Set : FilterOutcome.Failed;
            log(r.Outcome == FilterOutcome.Set ? "✓ " + L.T("Gerät bestätigt") : "⚠ " + L.T("Das Gerät hat die Filterbandbreite nicht übernommen."));
            return r;
        }

        /// <summary>Gemerkte Werte der jetzigen Betriebsart wieder einstellen.</summary>
        public static FilterResult Restore(RigProfile rig, Ft991a radio, FilterMemory memory, Action<string> log)
        {
            var r = new FilterResult { Outcome = FilterOutcome.Failed };
            char mode;
            string key = Key(rig, radio, out mode);
            if (key == null) return Unreadable(r, log);
            var e = memory.Get(key);
            if (e == null) { r.Outcome = FilterOutcome.NothingStored; return r; }
            Send(radio, e.Restore);
            r.NewHz = e.Hz;
            log("→ " + L.F("Filter wie vorher: {0}", Text(e.Hz)) + "   (" + e.Restore + ")");
            // der letzte SH0-Befehl gilt
            string want = e.Restore.Split(';').Last(c => c.StartsWith("SH0", StringComparison.Ordinal)).Substring(3), after = Read(radio, "SH0");
            if (after != want) { log("⚠ " + L.T("Das Gerät hat die Filterbandbreite nicht übernommen.")); return r; }
            memory.Remove(key);
            log("✓ " + L.T("Gerät bestätigt"));
            r.Outcome = FilterOutcome.Restored;
            return r;
        }

        private static FilterResult Unreadable(FilterResult r, Action<string> log)
        {
            log("⚠ " + L.T("Filterbandbreite nicht geändert: Das Gerät hat die jetzigen Werte nicht gemeldet."));
            return r;
        }

        private static string Name(string decoder) { var m = DigitalPresets.Modes.FirstOrDefault(x => x[0] == decoder); return m == null ? decoder : L.T(m[1]); }

        /// <summary>Kurze Meldung für die Statuszeile; null = nichts zu melden.</summary>
        public static string Message(FilterResult r)
        {
            switch (r.Outcome)
            {
                case FilterOutcome.Set: return L.F("Filter für {0}: {1} (vorher {2})", Name(r.Decoder), Text(r.NewHz), Text(r.OldHz));
                case FilterOutcome.Restored: return L.F("Filter wie vorher: {0}", Text(r.NewHz));
                case FilterOutcome.Failed: return L.T("Filterbandbreite nicht angepasst, Näheres im Protokoll.");
                default: return null;
            }
        }

        private static void Send(Ft991a radio, string commands)
        {
            foreach (var c in commands.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) radio.SendCommand(c + ";");
        }

        private static string Signature(string narrow, string width, string shift) { return narrow + "/" + width + "/" + shift; }
        public static string Text(int hz) { return hz > 0 ? hz.ToString(CultureInfo.InvariantCulture) + " Hz" : L.T("Standard"); }
    }
}
