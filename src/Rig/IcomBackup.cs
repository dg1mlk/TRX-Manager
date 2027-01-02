using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Sicherung und Wiederherstellung für IC-7300/IC-705/IC-7110 über CI-V (USB):
    /// Speicherkanäle mit 1A 00 (Inhalt lesen/setzen), Set-Menü mit 1A 05 nnnn (Einstellung lesen/setzen).
    /// Gespeichert werden die Rohdaten des Geräts (hex); Frequenz, Betriebsart und Name werden nur zur Anzeige ausgelesen.
    /// Geschrieben wird nur beim Wiederherstellen, nur was sich unterscheidet, und nie die Einstellungen der
    /// CI-V-/USB-Verbindung und der Sendetastung (siehe DeniedMenus), beim IC-7110 auch nicht Datum und Uhrzeit. Speicher werden hier nie gelöscht (0B, 1A 00 … FF).
    /// // ungeprüft am Gerät: Datensatzlänge 1A 00 beim IC-7300, Menünummern IC-7300, leerer Kanal beim IC-7110 (Antwort FF)
    /// </summary>
    public sealed class IcomBackup : IRigBackup
    {
        private readonly CivCatBridge bridge;
        private readonly IcomProfile profile;
        private readonly Action<string> log;
        private readonly Func<bool> cancel;

        public IcomBackup(CivCatBridge bridge, IcomProfile profile, Action<string> logger, Func<bool> cancelRequested = null)
        {
            this.bridge = bridge;
            this.profile = profile;
            log = logger ?? (s => { });
            cancel = cancelRequested ?? (() => false);
        }

        // ------------------------------------------------------------ Gerätedaten

        /// <summary>Höchste abgefragte Menünummer (1A 05 0001 … ); nicht vorhandene Nummern antworten mit NG.</summary>
        public int MenuLast { get { return profile.IsR8500 || profile.IsIc910 ? 0 : profile.IsIc7110 ? 440 : profile.IsIc705 ? 400 : 250; } }

        /// <summary>
        /// Menüs der Verbindung (CI-V, USB) – werden beim Wiederherstellen nie geschrieben, sonst reißt die Verbindung ab.
        /// IC-705 laut CI-V Reference Guide: 0131/0132 CI-V, 0133/0134 USB (B). IC-7300: 0071–0077 CI-V und USB. // ungeprüft am Gerät (IC-7300)
        /// IC-7110 laut CI-V Reference Guide (Dez. 2026): 0136–0140 CI-V, 0141 USB Connect (Controller), 0142 USB Serialport (Power OFF), 0143 USB (B).
        /// </summary>
        public HashSet<int> ConnectionMenus
        {
            get
            {
                return new HashSet<int>(profile.IsIc7110 ? Enumerable.Range(136, 8)
                                      : profile.IsIc705 ? Enumerable.Range(131, 4) : Enumerable.Range(71, 7));
            }
        }

        /// <summary>Datum und Uhrzeit (IC-7110: 0181/0182) – nie zurückschreiben, sonst stünde die Uhr auf dem Zeitpunkt der Sicherung.</summary>
        public HashSet<int> ClockMenus { get { return profile.IsIc7110 ? new HashSet<int> { 181, 182 } : new HashSet<int>(); } }

        /// <summary>
        /// Menüs, mit denen der PC bzw. Zubehör das Gerät tasten kann: IC-705 0125–0127 USB SEND/Keying, 0128–0130 externe Tastatur;
        /// IC-7300 0035 PTT Tune, 0068–0070 externe Tastatur, 0078–0080 USB SEND/Keying. // ungeprüft am Gerät (IC-7300)
        /// IC-7110: 0049 Tuner PTT Start, 0130–0132 USB SEND/Keying, 0133–0135 externe Tastatur, 0148 PTT Port Function.
        /// Werden nur geschrieben, wenn die Sendesperre mit einem Rufzeichen aufgehoben ist.
        /// </summary>
        public HashSet<int> KeyingMenus
        {
            get
            {
                return new HashSet<int>(profile.IsIc7110 ? Enumerable.Range(130, 6).Concat(new[] { 49, 148 })
                                      : profile.IsIc705 ? Enumerable.Range(125, 6) : new[] { 35, 68, 69, 70, 78, 79, 80 });
            }
        }

        /// <summary>Beim Wiederherstellen übersprungen: Verbindung und Uhr immer, Tastung ohne Rufzeichen.</summary>
        public HashSet<int> DeniedMenus
        {
            get
            {
                var d = ConnectionMenus;
                d.UnionWith(ClockMenus);
                if (!TxGuard.TxEnabled) d.UnionWith(KeyingMenus);
                return d;
            }
        }

        /// <summary>Länge des Namens am Ende eines Speichersatzes (IC-7300: 10, IC-705/IC-7110: 16 Zeichen).</summary>
        public int NameLength { get { return profile.IsR8500 ? 8 : profile.HasMemoryGroups ? 16 : 10; } }

        /// <summary>Adressen aller Speicherkanäle: IC-7300 0001–0099, 0100/0101 (P1/P2); IC-705/IC-7110 Gruppe 00–99 × Kanal 00–99, dazu Gruppe 100 (Anrufkanäle 00–03; IC-705 CI-V Guide S. 17, IC-7110 S. 22).</summary>
        public IEnumerable<byte[]> MemoryAddresses()
        {
            if (profile.IsR8500)
            {
                for (int b = 0; b < R8500Banks; b++)
                    for (int c = 0; c < R8500Channels; c++) yield return R8500Address(b, c);
            }
            else if (profile.HasMemoryGroups)
            {
                for (int g = 0; g <= 99; g++)
                    for (int c = 0; c <= 99; c++)
                        yield return Bcd.ToBcd(g, 2).Concat(Bcd.ToBcd(c, 2)).ToArray();
                for (int c = 0; c < CallLabels.Length; c++)
                    yield return Bcd.ToBcd(100, 2).Concat(Bcd.ToBcd(c, 2)).ToArray();
            }
            else for (int c = 1; c <= 101; c++) yield return Bcd.ToBcd(c, 2);
        }

        public string ChannelKey(byte[] adr)
        {
            if (adr.Length == 3) return Bcd.FromBcd(adr, 0, 1).ToString("00") + "-" + Bcd.FromBcd(adr, 1, 2).ToString("00"); // IC-R8500
            return adr.Length == 4 ? Bcd.FromBcd(adr, 0, 2).ToString("00") + "-" + Bcd.FromBcd(adr, 2, 2).ToString("00")
                                   : Bcd.FromBcd(adr, 0, 2).ToString("000");
        }

        // ---- IC-R8500: normale Speicherbänke 00–19 mit ab Werk je 40 Kanälen (je Bank änderbar); Adresse = Bank 1 Byte, Kanal 2 Byte BCD
        public const int R8500Banks = 20, R8500Channels = 40, R8500MaxChannels = 800;

        public static byte[] R8500Address(int bank, int channel) { return Bcd.ToBcd(bank, 1).Concat(Bcd.ToBcd(channel, 2)).ToArray(); }

        public static byte[] ParseR8500Key(string key)
        {
            var p = (key ?? "").Split('-');
            int b, c;
            return p.Length == 2 && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out b) && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out c)
                && b < R8500Banks && c < R8500MaxChannels ? R8500Address(b, c) : null;
        }

        /// <summary>Datensatz des IC-R8500: Frequenz 5, Betriebsart 1, Filter 1, Schrittweite 1 (bei 13 zwei weitere), ATT 1, Suchlauf 1, Name 8 Byte.</summary>
        private static bool IsR8500Record(byte[] d)
        {
            return d != null && d.Length >= 18 && d[0] != 0xFF && d.Length == (d[7] == 0x13 ? 20 : 18) && Bcd.BcdToFrequency(d, 0, 5) > 0;
        }

        private MemoryEntry DecodeR8500(string key, byte[] d)
        {
            if (!IsR8500Record(d)) return null;
            char m = CivCatBridge.R8500Mode(d[5], d[6]);
            return new MemoryEntry
            {
                Channel = key, Label = key,
                Frequency = (Bcd.BcdToFrequency(d, 0, 5) / 1e6).ToString("0.000000", CultureInfo.InvariantCulture),
                Mode = m != '0' ? MemoryFields.ModeText(m) : d[5].ToString("X2"),
                Name = new string(d.Skip(d.Length - 8).Select(x => x >= 0x20 && x < 0x7F ? (char)x : ' ').ToArray()).TrimEnd(), Shift = "", Raw = ToHex(d)
            };
        }

        /// <summary>Lesebefehl: 1A 00 + Adresse; IC-R8500 1A 01 (dort ist 1A 00 das Setzen).</summary>
        private byte[] ReadCommand(byte[] adr) { return new byte[] { 0x1A, profile.IsR8500 ? (byte)0x01 : (byte)0x00 }.Concat(adr).ToArray(); }
        private IDisposable ReadScope() { return profile.IsR8500 ? TxGuard.BeginR8500MemoryRead() : null; }

        public static byte[] ParseChannelKey(string key)
        {
            var p = (key ?? "").Split('-');
            int a, b;
            if (p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out b) && a >= 0 && b >= 0 && (a <= 99 && b <= 99 || a == 100 && b < CallLabels.Length)) return Bcd.ToBcd(a, 2).Concat(Bcd.ToBcd(b, 2)).ToArray();
            if (p.Length == 1 && int.TryParse(p[0], out a) && a >= 1 && a <= 101) return Bcd.ToBcd(a, 2);
            return null;
        }

        /// <summary>Anrufkanäle von IC-705 und IC-7110 (Gruppe 100, Kanal 00–03).</summary>
        private static readonly string[] CallLabels = { "144 C1", "144 C2", "430 C1", "430 C2" };

        private static string Label(string key)
        {
            int c;
            if (key.StartsWith("100-") && int.TryParse(key.Substring(4), out c) && c >= 0 && c < CallLabels.Length) return CallLabels[c];
            return key == "100" ? "P1" : key == "101" ? "P2" : key;
        }

        public static string ToHex(byte[] b) { return string.Concat(b.Select(x => x.ToString("X2"))); }

        public static byte[] FromHex(string s)
        {
            if (s == null || s.Length % 2 != 0) return null;
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++)
                if (!byte.TryParse(s.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b[i])) return null;
            return b;
        }

        /// <summary>Anzeige aus dem Speichersatz (nach der Kanaladresse): [0] Split/Select, [1–5] Frequenz, [6] Mode, [7] Filter, [8] Datenmodus (IC-7300: oberes Halbbyte, das untere ist die Tonart) … Name am Ende.</summary>
        public MemoryEntry Decode(string key, byte[] d)
        {
            if (profile.IsR8500) return DecodeR8500(key, d);
            if (d == null || d.Length < 9 || d[0] == 0xFF) return null; // FF = leerer Kanal
            long hz = Bcd.BcdToFrequency(d, 1, 5);
            if (hz <= 0) return null;
            char m = CivMode.FromCiv(d[6], profile.HasMemoryGroups ? d[8] == 0x01 : d[8] >> 4 == 1, d[7]);
            string mode = m != '0' ? MemoryFields.ModeText(m) : d[6].ToString("X2");
            string name = "";
            if (d.Length >= 9 + NameLength)
                name = new string(d.Skip(d.Length - NameLength).Select(x => x >= 0x20 && x < 0x7F ? (char)x : ' ').ToArray()).TrimEnd();
            return new MemoryEntry
            {
                Channel = key, Label = Label(key),
                Frequency = (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture),
                Mode = mode, Name = name, Shift = "", Raw = ToHex(d)
            };
        }

        private void CheckCancel()
        {
            if (cancel()) throw new OperationCanceledException(L.T("Vom Benutzer abgebrochen."));
        }

        // ------------------------------------------------------------ Sicherung

        /// <summary>
        /// Mehr Kanäle fassen IC-7110 und IC-705 in den Gruppen 00–99 zusammen nicht (Handbuch, Technische Daten: „500 Kanäle in 100 Gruppen“).
        /// Sind sie alle gefunden, müssen die übrigen Plätze leer sein. Welche Gruppen belegt sind, verrät kein CI-V-Befehl.
        /// </summary>
        public const int GroupChannelsMax = 500;

        public BackupFeed Feed { get; set; }

        /// <summary>
        /// „Schnell lesen“ (Wunsch DG1MLK 2027-01-02): nur diese Gruppen 00–99, dazu immer die Anrufkanäle. null = alle. Das Ergebnis ist als
        /// unvollständig gekennzeichnet und lässt sich weder sichern noch zurückschreiben. Vorab-Sicherungen lesen immer alles.
        /// </summary>
        public IReadOnlyCollection<int> OnlyGroups { get; set; }

        public BackupData Backup(bool menus, bool memories, Action<int, int> progress)
        {
            var data = new BackupData { RadioId = profile.Id };
            data.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            var adrs = memories ? MemoryAddresses().ToList() : new List<byte[]>();
            bool quick = memories && OnlyGroups != null && profile.HasMemoryGroups;
            if (quick) adrs.RemoveAll(a => Bcd.FromBcd(a, 0, 2) is var g && g <= 99 && !OnlyGroups.Contains(g));
            int total = (menus ? MenuLast : 0) + adrs.Count, done = 0;
            var feed = Feed ?? new BackupFeed();
            feed.Start(data.RadioId, data.Created);
            if (quick) { feed.Quick(); data.QuickRead = data.MemoriesIncomplete = true; }
            var silence = new SilenceGuard(() => bridge.RawQuery(new byte[] { 0x03 }, out bool refused) != null || refused);

            if (menus && MenuLast > 0)
            {
                data.MenuGaps = new Dictionary<string, MenuGap>();
                feed.StepMenus(0, MenuLast);
                log(L.T("Lese Menü-Einstellungen ..."));
                for (int i = 1; i <= MenuLast; i++)
                {
                    CheckCancel();
                    bool ng;
                    var d = bridge.RawQuery(new byte[] { 0x1A, 0x05 }.Concat(Bcd.ToBcd(i, 2)).ToArray(), out ng);
                    string key = i.ToString("0000");
                    if (d != null && d.Length > 0) { data.Menus[key] = ToHex(d); feed.Menu(key, data.Menus[key]); }
                    else
                    {
                        var gap = d != null ? MenuGap.Empty : ng ? MenuGap.Refused : MenuGap.NoAnswer;
                        if (gap == MenuGap.NoAnswer) data.NoAnswer++; // NG = Menüpunkt gibt es nicht, kein Fehler
                        data.MenuGaps[key] = gap; feed.Gap(key, gap);
                    }
                    silence.Count(d != null || ng);
                    feed.StepMenus(i, MenuLast);
                    progress(++done, total);
                }
                log(data.Menus.Count + L.T(" Menüpunkte gelesen."));
            }

            if (memories)
            {
                log(quick ? L.F("Lese Speicherkanäle, nur die {0} bekannten Gruppen und die Anrufkanäle ...", OnlyGroups.Count) : L.T("Lese Speicherkanäle ..."));
                int memDone = 0, inGroups = 0;
                feed.StepMemories(0, adrs.Count);
                using (ReadScope())
                foreach (var adr in adrs)
                {
                    bool inGroup = profile.HasMemoryGroups && Bcd.FromBcd(adr, 0, 2) <= 99;
                    if (inGroup && inGroups >= GroupChannelsMax) { done++; memDone++; continue; } // Speicher voll: Rest ist leer
                    CheckCancel();
                    bool ng;
                    var d = bridge.RawQuery(ReadCommand(adr), out ng);
                    silence.Count(d != null || ng);
                    if (d == null && !ng) data.NoAnswer++; // leere Kanäle antworten mit Daten, nicht vorhandene mit NG
                    var m = Decode(ChannelKey(adr), d);
                    if (m == null && profile.IsR8500 && d != null && d[0] != 0xFF) { data.NoAnswer++; log(L.T("  Lese Kanal ") + ChannelKey(adr) + L.T(" … Antwort nicht erkannt: ") + ToHex(d)); }
                    if (m != null) { data.Memories.Add(m); feed.Memory(m); log(L.T("  Lese Kanal ") + m.Label + ": " + m.Frequency + " MHz " + m.Mode + (m.Name.Length > 0 ? " \"" + m.Name + "\"" : "")); }
                    if (m != null && inGroup && ++inGroups == GroupChannelsMax) log(L.F("Alle {0} Speicherplätze gefunden, die übrigen Kanalnummern sind leer.", GroupChannelsMax));
                    progress(++done, total);
                    if (profile.IsR8500 && d != null && Bcd.FromBcd(adr, 1, 2) == R8500Channels - 1) ReadMoreR8500(data, Bcd.FromBcd(adr, 0, 1), feed);
                    feed.StepMemories(++memDone, adrs.Count);
                }
                progress(total, total);
                feed.StepMemories(adrs.Count, adrs.Count);
                log(data.Memories.Count + L.T(" belegte Speicherkanäle gelesen."));
            }
            return data;
        }

        /// <summary>IC-R8500: Bank mit mehr als 40 Kanälen weiterlesen, bis das Gerät keinen Kanal mehr meldet.</summary>
        private void ReadMoreR8500(BackupData data, int bank, BackupFeed feed)
        {
            for (int c = R8500Channels; c < R8500MaxChannels; c++)
            {
                CheckCancel();
                bool ng;
                var adr = R8500Address(bank, c);
                var d = bridge.RawQuery(ReadCommand(adr), out ng);
                if (d == null) { if (!ng) data.NoAnswer++; return; } // abgelehnt = Ende der Bank, ohne Antwort = Lücke
                var m = Decode(ChannelKey(adr), d);
                if (m != null) { data.Memories.Add(m); feed.Memory(m); log(L.T("  Lese Kanal ") + m.Label + ": " + m.Frequency + " MHz " + m.Mode + (m.Name.Length > 0 ? " \"" + m.Name + "\"" : "")); }
            }
        }

        // ------------------------------------------------------------ Wiederherstellung

        public RestoreResult RestoreMenus(BackupData data, ISet<string> skip, Action<int, int> progress)
        {
            var r = new RestoreResult();
            var keys = data.Menus.Keys.OrderBy(k => k).ToList();
            var denied = DeniedMenus;
            log(L.F("Schreibe {0} Menüpunkte ...", keys.Count));
            using (TxGuard.BeginCivRestore(denied))
                for (int i = 0; i < keys.Count; i++)
                {
                    CheckCancel();
                    string key = keys[i];
                    progress(i + 1, keys.Count);
                    int n; byte[] want = FromHex(data.Menus[key]);
                    string label = L.T("  Menü ") + key;
                    if (!int.TryParse(key, out n) || n < 1 || n > 9999 || want == null || want.Length == 0) { r.Failed++; log(label + L.T(" … ungültiger Eintrag")); continue; }
                    if (ClockMenus.Contains(n)) { r.Skipped++; log(label + L.T(" … übersprungen (Datum/Uhrzeit)")); continue; }
                    if (denied.Contains(n) || (skip != null && skip.Contains(key))) { r.Skipped++; log(label + L.T(" … übersprungen (CI-V/USB-Verbindung oder Sendetastung)")); continue; }
                    var cmd = new byte[] { 0x1A, 0x05 }.Concat(Bcd.ToBcd(n, 2)).ToArray();
                    bool ng;
                    var before = bridge.RawQuery(cmd, out ng);
                    if (before != null && before.SequenceEqual(want)) { r.Unchanged++; continue; }
                    log(label + L.T(": schreibe ") + (before != null ? ToHex(before) : "?") + " → " + ToHex(want) + " …");
                    bridge.RawSet(cmd.Concat(want).ToArray());
                    var now = bridge.RawQuery(cmd, out ng);
                    if (now != null && now.SequenceEqual(want)) { r.Written++; log(label + " = " + ToHex(want) + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(label + L.T(" FEHLER, Gerät meldet ") + (now != null ? ToHex(now) : L.T("nichts"))); }
                }
            return r;
        }

        public RestoreResult RestoreMemories(BackupData data, Action<int, int> progress)
        {
            var r = new RestoreResult();
            log(L.F("Schreibe {0} Speicherkanäle ...", data.Memories.Count));
            using (ReadScope())
            using (TxGuard.BeginCivRestore(DeniedMenus))
                for (int i = 0; i < data.Memories.Count; i++)
                {
                    CheckCancel();
                    var m = data.Memories[i];
                    progress(i + 1, data.Memories.Count);
                    var adr = profile.IsR8500 ? ParseR8500Key(m.Channel) : ParseChannelKey(m.Channel);
                    var want = FromHex(m.Raw);
                    if (adr == null || adr.Length != (profile.IsR8500 ? 3 : profile.HasMemoryGroups ? 4 : 2) || (profile.IsR8500 && !IsR8500Record(want)) || want == null || want.Length < 9 || want[0] == 0xFF)
                    { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(": ungültiger Eintrag in der Datei")); continue; }
                    var cmd = new byte[] { 0x1A, 0x00 }.Concat(adr).ToArray();
                    var read = ReadCommand(adr);
                    bool ng;
                    var before = bridge.RawQuery(read, out ng);
                    if (before != null && before.SequenceEqual(want)) { r.Unchanged++; log(L.T("  Kanal ") + m.Label + L.T(" (unverändert)")); continue; }
                    log(L.T("  Schreibe Kanal ") + m.Label + ": " + m.Frequency + " MHz " + m.Mode + " …");
                    bridge.RawSet(cmd.Concat(want).ToArray());
                    var now = bridge.RawQuery(read, out ng);
                    if (now != null && now.SequenceEqual(want)) { r.Written++; log(L.T("  Kanal ") + m.Label + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(" FEHLER, Gerät meldet ") + (now != null ? ToHex(now) : L.T("nichts"))); }
                }
            return r;
        }
    }
}
