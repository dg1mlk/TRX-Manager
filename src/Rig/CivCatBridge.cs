using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Übersetzt die CAT-Zwischensprache (FT-991A-Befehle wie FA, MD0, IF, SM0, AG0 …) in CI-V-Rahmen und die Antworten zurück.
    /// Für das übrige Programm (Ft991a-Sitzung, LiveController, RigControl) sieht ein Icom-Gerät dadurch aus wie ein CAT-Gerät.
    /// Jeder Befehl wird synchron ausgeführt: senden, Echo überspringen, auf Antwort oder OK (FB) / NG (FA) warten.
    /// NG, Zeitüberschreitung, gesperrte und nicht unterstützte Befehle ergeben die Antwort „?;“ (wie beim FT-991A).
    /// </summary>
    public sealed partial class CivCatBridge : ICatTransport, ICatPower, ICatMemory
    {
        /// <summary>Wartezeit je CI-V-Abfrage. Bei 19200 Bd und mehr antwortet das Gerät in wenigen Millisekunden.</summary>
        public int TimeoutMs = 300;

        private readonly ICivPort port;
        private readonly IcomProfile profile;
        private readonly CivParser parser = new CivParser();
        private readonly Queue<string> answers = new Queue<string>();
        private readonly byte[] rx = new byte[256];
        /// <summary>Speicherbetrieb, nachdem das Programm einen Kanal aufgerufen hat (MCnnn → 08); IF meldet dann P7 = 1.</summary>
        private bool memoryMode;
        /// <summary>Filter FIL1–3 vor dem Wechsel nach FM, WFM oder DV (dort hat die Nummer eine andere Bedeutung).</summary>
        private byte filterBefore = 0x01;
        /// <summary>Auf der alten Frequenz abgelehnte Betriebsart (WFM), gilt nur für die unmittelbar folgende Frequenz; '\0' = keine.</summary>
        private char pendingMode;
        private static bool OwnFilter(byte mode) { return mode == CivMode.Fm || mode == CivMode.Wfm || mode == CivMode.Dv; }
        private string memoryChannel = "001";
        /// <summary>Vom Programm eingestellte Speichergruppe (IC-705/IC-7110); -1 = unbekannt, das Gerät meldet sie nicht.</summary>
        private int memoryGroup = -1;
        /// <summary>Zuletzt aufgerufener Kanal wie in der Sicherung („00-01“, „005“); null = unbekannt.</summary>
        public string MemoryKey { get; private set; }
        /// <summary>Zuletzt gelesene oder gesetzte Frequenz (für bandabhängige Werte wie Leistung und Abschwächer); -1 = unbekannt.</summary>
        private long lastHz = -1;

        /// <summary>Letzter gesendeter und empfangener Rahmen (für Selbsttest und Fehlersuche).</summary>
        public byte[] LastSent { get; private set; }
        public CivFrame LastReply { get; private set; }

        public CivCatBridge(ICivPort port, IcomProfile profile)
        {
            this.port = port;
            this.profile = profile;
            if (profile.IsR8500 || profile.IsIc910) TimeoutMs = 600; // älteres Gerät, langsamere Baudraten, Netzwerk dazwischen
        }

        public bool IsSimulation { get { return port.IsSimulation; } }

        /// <summary>Geräteprofil dieser Verbindung (bei neuen Verbindungen mit eingefrorener CI-V-Adresse).</summary>
        public IcomProfile Profile { get { return profile; } }
        public ICivPort Port { get { return port; } }

        public void Send(string command)
        {
            command = TxGuard.Filter(command); // Sendesperre schon in der Zwischensprache (TX1, MX1 …)
            if (string.IsNullOrEmpty(command)) return;
            foreach (var part in command.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string a;
                try { a = Handle(part.Trim()); }
                catch (ArgumentOutOfRangeException) { a = "?;"; }
                if (a != null) answers.Enqueue(a);
            }
        }

        public string ReadAnswer(int timeoutMs) { return answers.Count > 0 ? answers.Dequeue() : null; }

        public void DiscardInput()
        {
            answers.Clear();
            parser.Clear();
            port.DiscardInput();
        }

        public void Dispose() { port.Dispose(); }

        // ------------------------------------------------------------ Gerät ein/aus

        /// <summary>Einschalten: Weckzeichen FE und 18 01. Keine Antwort abwarten, das Gerät startet erst. // ungeprüft am Gerät</summary>
        public void PowerOn()
        {
            if (!profile.CanSwitchPower) return;
            DiscardInput();
            memoryMode = false; memoryGroup = -1; MemoryKey = null; lastHz = -1; known.Clear(); filterBefore = 0x01; pendingMode = '\0';
            var frame = CivFrame.Build(profile.Address, CivFrame.Controller, 0x18, 0x01);
            LastSent = frame;
            port.WriteWake(frame);
        }

        /// <summary>Ausschalten: 18 00. // ungeprüft am Gerät</summary>
        public void PowerOff() { if (!profile.CanSwitchPower) return; memoryMode = false; memoryGroup = -1; MemoryKey = null; known.Clear(); Set(0x18, 0x00); }

        // ------------------------------------------------------------ CI-V-Austausch

        private enum Result { Data, Ok, Ng, NoAnswer, Blocked }

        /// <summary>Rahmen senden und auf die Antwort warten. Bei Abfragen enthält data die Bytes nach dem Befehl.</summary>
        private Result Exchange(byte[] payload, bool query, out byte[] data)
        {
            data = null;
            Drain(); // liegengebliebene Rahmen (Scope-Daten 27 00) auswerten, Rest verwerfen
            var frame = CivFrame.Build(profile.Address, CivFrame.Controller, payload);
            LastSent = frame;
            if (!port.Write(frame)) return Result.Blocked;
            var end = Deadline.After(TimeoutMs);
            while (true)
            {
                int left = end.LeftMs;
                if (left <= 0) return Result.NoAnswer;
                int n = port.Read(rx, left);
                if (n <= 0) { if (port.IsSimulation) return Result.NoAnswer; continue; }
                foreach (var f in parser.Feed(rx, n))
                {
                    if (IsScope(f)) continue; // Scope-Daten kommen laufend dazwischen
                    // Echo des eigenen Befehls (CI-V-Bus bzw. „CI-V USB Echo Back“ ON) und Meldungen an andere überspringen
                    if (f.To != CivFrame.Controller || f.From != profile.Address) continue;
                    LastReply = f;
                    if (f.IsOk) { if (!query) return Result.Ok; continue; }
                    if (f.IsNg) return Result.Ng;
                    if (query && f.StartsWith(payload))
                    {
                        data = f.Payload.Skip(payload.Length).ToArray();
                        return Result.Data;
                    }
                    // sonstige Antworten (z. B. Transceive-Meldungen 00/01) ignorieren
                }
            }
        }

        /// <summary>Was seit dem letzten Befehl angekommen ist, lesen: Scope-Rahmen weitergeben, alles andere verwerfen.</summary>
        private void Drain()
        {
            parser.Clear();
            for (int i = 0; i < 64; i++)
            {
                int n = port.Read(rx, 0);
                if (n <= 0) break;
                foreach (var f in parser.Feed(rx, n)) IsScope(f);
                if (port.IsSimulation) break;
            }
            parser.Clear();
            port.DiscardInput();
        }

        /// <summary>27 00 vom eigenen Gerät (an den PC oder an alle): an IcomScope weitergeben.</summary>
        private bool IsScope(CivFrame f)
        {
            if (f.From != profile.Address || (f.To != CivFrame.Controller && f.To != 0x00)) return false;
            if (f.Payload.Length < 2 || f.Payload[0] != 0x27 || f.Payload[1] != 0x00) return false;
            IcomScope.Feed(f.Payload.Skip(2).ToArray());
            return true;
        }

        private byte[] Query(params byte[] payload)
        {
            byte[] data;
            return Exchange(payload, true, out data) == Result.Data ? data : null;
        }

        /// <summary>
        /// Wie Query, fragt aber noch einmal, wenn die Antwort ausbleibt: Über WLAN geht gelegentlich ein Rahmen verloren oder kommt zu spät. Nur für
        /// Abfragen, von denen das Senden und die Anzeige „ein/aus“ abhängen. Lehnt das Gerät ab (NG), bleibt es dabei.
        /// </summary>
        private Result QueryTwice(byte[] payload, out byte[] data)
        {
            var r = Exchange(payload, true, out data);
            return r == Result.NoAnswer ? Exchange(payload, true, out data) : r;
        }

        private byte[] QueryTwice(params byte[] payload)
        {
            byte[] data;
            return QueryTwice(payload, out data) == Result.Data ? data : null;
        }

        private bool Set(params byte[] payload)
        {
            byte[] data;
            return Exchange(payload, false, out data) == Result.Ok;
        }

        /// <summary>Wie Set, bei ausbleibender Antwort noch einmal. Nur für Frequenz und Betriebsart: Zweimal dasselbe einzustellen ändert nichts.</summary>
        private bool SetTwice(params byte[] payload)
        {
            byte[] data;
            var r = Exchange(payload, false, out data);
            return (r == Result.NoAnswer ? Exchange(payload, false, out data) : r) == Result.Ok;
        }

        private static byte[] Cat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0); b.CopyTo(r, a.Length);
            return r;
        }

        // ------------------------------------------------------------ Zwischensprache → CI-V

        /// <summary>Ein Befehl ohne ';'. Liefert die Antwort in der Zwischensprache oder null (Set-Befehl ohne Antwort).</summary>
        private string Handle(string c)
        {
            if (profile.IsR8500) return HandleR8500(c); // eigener, kleinerer Befehlssatz
            if (profile.IsIc910) return HandleIc910(c); // eigener Befehlssatz, 1A mit anderer Bedeutung
            if (c == "ID")
            {
                var d = QueryTwice(0x19, 0x00); // Geräte-ID = CI-V-Adresse
                return d != null && d.Length >= 1 ? "ID" + d[0].ToString("X2") + ";" : null;
            }
            if (c == "AI") return "AI0;";            // Auto-Information gibt es so nicht (CI-V Transceive bleibt wie am Gerät eingestellt)
            if (c == "AI0" || c == "AI1") return null;
            if (c == "IF") return ReadIf();
            if (c == "FA") { long hz = ReadFrequency(); return hz >= 0 ? "FA" + hz.ToString("D9") + ";" : null; }
            if (c.StartsWith("FA") && c.Length == 11)
            {
                long hz;
                if (!long.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) return "?;";
                if (!SetTwice(Cat(new byte[] { 0x05 }, Bcd.FrequencyToBcd(hz)))) return "?;";
                lastHz = hz;
                if (pendingMode != '\0') SetMode(pendingMode);
                return null;
            }
            if (c == "MD0") { char m = ReadMode(); return m != '\0' ? "MD0" + m + ";" : null; }
            if (c.StartsWith("MD0") && c.Length == 4) return SetMode(c[3]) ? null : "?;";
            // Messwerte in die Skala des Programms umrechnen (S9 = 130 wie beim FT-991A, Po in Watt, SWR)
            if (c == "SM0") return Meter("SM0", 0x02, IcomMeter.SRaw);
            if (c == "BY") return ReadSquelch();
            if (c == "RM4") return Meter("RM4", 0x13, IcomMeter.AlcRaw); // ALC
            if (c == "RM5") return Meter("RM5", 0x11, v => IcomMeter.PoRaw(v, MaxPower(false))); // Po
            if (c == "RM6") return Meter("RM6", 0x12, IcomMeter.SwrRaw); // SWR
            if (c == "ZQ") return ReadDataMod();
            if (c.StartsWith(SatCommand, StringComparison.Ordinal)) return HandleSatellite(c);
            if (c == Rit.Command) return ReadRit();
            if (c == TxShift.Command) return ReadShift();
            if (c == TxShift.SentCommand)
            {
                var d = QueryTwice(0x1C, 0x03);
                long hz = d != null && d.Length >= 5 ? Bcd.BcdToFrequency(d, 0, 5) : -1;
                return hz > 0 ? TxShift.SentCommand + hz.ToString("D9", CultureInfo.InvariantCulture) + ";" : "?;";
            }
            if (c == TxShift.Command + "0")
            {
                var d = Query(0x0F);
                return d == null || d.Length < 1 || !Set(0x0F, d[0] == 0x11 || d[0] == 0x12 ? (byte)0x10 : (byte)0x00) ? "?;" : null;
            }
            if (c.StartsWith(MenuSwitch.Prefix, StringComparison.Ordinal)) return MenuValue(c.Substring(2));
            // Senden (nur mit Rufzeichen, siehe TxGuard): TX1 = ein, TX0 = aus, TX = Zustand (1C 00)
            if (c == "TX") { var d = QueryTwice(0x1C, 0x00); return d != null && d.Length >= 1 ? (d[0] != 0x00 ? "TX1;" : "TX0;") : null; }
            if (c == "TX1") return Set(0x1C, 0x00, 0x01) ? null : "?;";
            if (c == "TX0") return Set(0x1C, 0x00, 0x00) ? null : "?;";
            if (c == "MA")
            {
                // Speicher → VFO: bei Icom einfach VFO-Betrieb wählen (07); dabei wird nichts gespeichert
                if (!Set(0x07)) return "?;";
                memoryMode = false;
                return null;
            }
            if (c.StartsWith("MC") && c.Length == 5)
            {
                int ch;
                if (!int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out ch) || ch < (profile.HasMemoryGroups ? 0 : 1) || ch > (profile.HasMemoryGroups ? 99 : 101)) return "?;";
                return SelectMemory(ch) ? null : "?;";
            }
            if (c.StartsWith("MC") && c.Length == 8) // IC-705/IC-7110: MC<Gruppe 3><Kanal 3>, Gruppe 100 = Anrufkanäle
            {
                int g, ch;
                if (!profile.HasMemoryGroups || !int.TryParse(c.Substring(2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out g) || !int.TryParse(c.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out ch)
                    || g > 100 || ch > LastInGroup(g)) return "?;";
                return SelectMemory(ch, g) ? null : "?;";
            }
            if (c.StartsWith(LiveController.QuickRecall) && c.Length == 8)
            {
                int g, ch;
                if (!memoryMode || !int.TryParse(c.Substring(2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out g) || !int.TryParse(c.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out ch)
                    || g != memoryGroup || ch > LastInGroup(g)) return Handle("MC" + c.Substring(2));
                return SelectChannel(ch) ? null : "?;";
            }
            // Kanal ▲ / ▼ (FT-991A CH0/CH1): bei Icom den nächsten Kanal direkt aufrufen
            if (c == "CH0" || c == "CH1")
            {
                int ch = int.Parse(memoryChannel, CultureInfo.InvariantCulture);
                if (memoryMode) ch += c == "CH0" ? 1 : -1;
                int first = profile.HasMemoryGroups ? 0 : 1, last = LastInGroup(memoryGroup);
                if (ch > last) ch = first; else if (ch < first) ch = last;
                return SelectMemory(ch) ? null : "?;";
            }
            // Menü- und Speichersicherung für Icom gibt es noch nicht: ohne Busverkehr ablehnen
            if (c.StartsWith("EX") || c.StartsWith("MT")) return "?;";

            // Spektrum-Scope (nur Anzeige): ZS1/ZS0 = Scope und Datenausgabe an/aus (27 10, 27 11), ZP<Hz> = Span ± (27 15),
            // ZM0/ZM1 = Center/Fixed (27 14). Die Datenausgabe schaltet das Gerät beim Ausschalten selbst ab.
            if (c == "ZS1") return Set(0x27, 0x10, 0x01) && Set(0x27, 0x11, 0x01) ? null : "?;";
            if (c == "ZS0") return Set(0x27, 0x11, 0x00) ? null : "?;";
            if (c == "ZM0" || c == "ZM1") return Set(0x27, 0x14, 0x00, c == "ZM1" ? (byte)0x01 : (byte)0x00) ? null : "?;";
            if (c.StartsWith("ZP") && c.Length > 2)
            {
                int span;
                if (!int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out span) || Array.IndexOf(IcomScope.Spans, span) < 0) return "?;";
                return Set(Cat(new byte[] { 0x27, 0x15, 0x00 }, Bcd.FrequencyToBcd(span))) ? null : "?;";
            }

            var map = FuncMap.FirstOrDefault(m => c.StartsWith(m.Prefix, StringComparison.Ordinal));
            if (map != null)
            {
                if (c.Length == map.Prefix.Length) return map.Read(this);
                return map.Write(this, c.Substring(map.Prefix.Length)) ? null : "?;";
            }
            return "?;"; // in der Zwischensprache unbekannt bzw. bei Icom nicht vorhanden (z. B. MX, BI)
        }

        private long ReadFrequency()
        {
            var d = QueryTwice(0x03);
            long hz = d != null && d.Length >= 5 ? Bcd.BcdToFrequency(d, 0, 5) : -1;
            if (hz >= 0) lastHz = hz;
            return hz;
        }

        /// <summary>
        /// Höchstleistung auf dem aktuellen Band. fresh: Frequenz vorher am Gerät abfragen (Lesen/Setzen der Leistung, wenn das
        /// Gerät bandabhängige Werte hat), sonst genügt die zuletzt gelesene (Messwerte im laufenden Betrieb).
        /// </summary>
        private double MaxPower(bool fresh) { return profile.MaxPowerWattsAt(CurrentHz(fresh)); }

        private long CurrentHz(bool fresh)
        {
            if ((profile.IsIc7110 || profile.IsIc910) && (fresh || lastHz < 0)) ReadFrequency();
            return lastHz;
        }

        /// <summary>04 lesen: (Mode, Filter 1–3) oder null.</summary>
        private byte[] ReadModeRaw()
        {
            var d = QueryTwice(0x04);
            return d != null && d.Length >= 1 ? d : null;
        }

        /// <summary>1A 06 lesen: Datenmodus ein? false auch, wenn das Gerät ablehnt; null = keine Antwort. // ungeprüft am Gerät (Datenformat IC-705)</summary>
        private bool? ReadDataMode()
        {
            byte[] d;
            var r = QueryTwice(new byte[] { 0x1A, 0x06 }, out d);
            return r == Result.NoAnswer ? (bool?)null : r == Result.Data && d.Length >= 1 && d[0] != 0x00;
        }

        /// <summary>
        /// Freigegebene Menüeinstellung (MenuSwitch) lesen „nnnn“ oder schreiben „nnnnww“. Geschrieben werden nur Einstellungen aus
        /// RigProfile.MenuSwitches und nur Werte, die das Handbuch nennt.
        /// </summary>
        private string MenuValue(string s)
        {
            int menu;
            if (s.Length < 4 || !int.TryParse(s.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out menu)) return "?;";
            string key = s.Substring(0, 4), raw = s.Substring(4);
            if (MenuSwitch.Find(profile, key) == null) return "?;";
            var address = Cat(new byte[] { 0x1A, 0x05 }, Bcd.ToBcd(menu, 2));
            if (raw.Length == 0)
            {
                var d = Query(address);
                return d != null && d.Length is 1 or 8 ? MenuSwitch.SetCommand(key, Convert.ToHexString(d)) : "?;";
            }
            if (!MenuSwitch.Valid(profile, key, raw)) return "?;";
            byte[] value = Convert.FromHexString(raw);
            return TxGuard.WithMenuWrite(menu, value, () => Set(Cat(address, value))) ? null : "?;";
        }

        /// <summary>DATA MOD und Pegel des Eingangs lesen (1A 05 nnnn ohne Daten = nur lesen), siehe DataMod.</summary>
        private string ReadDataMod()
        {
            int menu = DataMod.Menu(profile);
            var d = menu > 0 ? QueryTwice(Cat(new byte[] { 0x1A, 0x05 }, Bcd.ToBcd(menu, 2))) : null;
            if (d == null || d.Length < 1 || d[0] > 9) return "?;";
            int levelMenu = DataMod.LevelMenu(profile, d[0]);
            var l = levelMenu > 0 ? Query(Cat(new byte[] { 0x1A, 0x05 }, Bcd.ToBcd(levelMenu, 2))) : null;
            int level = l != null && l.Length >= 2 ? Bcd.FromBcd(l, 0, 2) : -1;
            return "ZQ" + d[0] + (level >= 0 ? level.ToString("000", CultureInfo.InvariantCulture) : "---") + ";";
        }

        /// <summary>RIT lesen: 21 01 = ein/aus, 21 00 = Ablage (2 Byte BCD, dann 00 = plus, 01 = minus).</summary>
        private string ReadRit()
        {
            var on = Query(0x21, 0x01);
            if (on == null || on.Length < 1) return "?;";
            if (on[0] == 0x00) return Rit.Answer(false, 0);
            var d = Query(0x21, 0x00);
            int hz = d != null && d.Length >= 3 ? Bcd.FromBcd(new[] { d[1], d[0] }, 0, 2) : -1;
            return hz < 0 ? "?;" : Rit.Answer(true, d[2] == 0x01 ? -hz : hz);
        }

        /// <summary>Ablage und Split lesen: 0F, dazu die Sendefrequenz aus der Ablage (0C, 3 Byte BCD ab 100 Hz) bzw. bei Split mit 1C 03.</summary>
        private string ReadShift()
        {
            byte[] d;
            var r = QueryTwice(new byte[] { 0x0F }, out d);
            if (r == Result.Ng) return "?;";
            if (r != Result.Data || d == null || d.Length < 1) return TxShift.Answer(TxShift.Kind.Unknown, -1); // keine Antwort heißt nicht „aus“
            if (d[0] == 0x01)
            {
                var tx = QueryTwice(0x1C, 0x03);
                return TxShift.Answer(TxShift.Kind.Split, tx != null && tx.Length >= 5 ? Bcd.BcdToFrequency(tx, 0, 5) : -1);
            }
            if (d[0] != 0x11 && d[0] != 0x12) return TxShift.Answer(d[0] == 0x00 || d[0] == 0x10 ? TxShift.Kind.None : TxShift.Kind.Unknown, -1);
            var o = QueryTwice(0x0C);
            long shown = ReadFrequency(), offset = o != null && o.Length >= 3 ? Bcd.BcdToFrequency(o, 0, 3) * 100 : -1;
            return TxShift.Answer(d[0] == 0x11 ? TxShift.Kind.Minus : TxShift.Kind.Plus, shown > 0 && offset >= 0 ? shown + (d[0] == 0x11 ? -offset : offset) : -1);
        }

        private char ReadMode()
        {
            var m = ReadModeRaw();
            if (m == null) return '\0';
            var data = CivMode.HasDataMode(m[0]) ? ReadDataMode() : false;
            return data == null ? '\0' : CivMode.FromCiv(m[0], data.Value, m.Length >= 2 ? m[1] : (byte)0); // keine Antwort: unbekannt, nicht „ohne Datenmodus“
        }

        /// <summary>
        /// Betriebsart setzen: 06 &lt;Mode&gt; &lt;Filter&gt; (der eingestellte Filter FIL1–3 bleibt), danach in SSB/AM/FM
        /// den Datenmodus mit 1A 06 &lt;00|01&gt; &lt;Filter&gt; (aus: 00 00). // ungeprüft am Gerät (1A 06 mit Filterbyte)
        /// In FM bestimmt der Filter auch den Hub: FM = FIL1, FM-N = FIL2 (FIL3 bleibt). Danach gilt wieder der Filter von vorher, damit SSB
        /// oder CW nicht schmal bleibt. DV und WFM ohne Filterangabe: Das Gerät nimmt den Standardfilter der Betriebsart.
        /// </summary>
        private bool SetMode(char code)
        {
            byte mode; bool data;
            pendingMode = '\0';
            if (!CivMode.ToCiv(code, out mode, out data)) return false;
            var cur = ReadModeRaw();
            if (cur == null) return false; // Filter unbekannt: lieber nichts umstellen, als FIL2 oder FIL3 auf FIL1 zu verstellen
            byte fil = cur.Length >= 2 && cur[1] >= 1 && cur[1] <= 3 ? cur[1] : (byte)0x01;
            bool ownBefore = OwnFilter(cur[0]);
            if (!ownBefore) filterBefore = fil;
            if (mode == CivMode.Dv || mode == CivMode.Wfm)
            {
                if (cur[0] == mode || SetTwice(0x06, mode)) return true;
                pendingMode = code; // WFM geht womöglich nur im UKW-Bereich: mit der nächsten Frequenz noch einmal
                return false;
            }
            if (code == '4') fil = 0x01;
            else if (code == 'B') fil = CivMode.IsNarrowFm(cur[0], fil) ? fil : (byte)0x02;
            else if (ownBefore && mode != cur[0]) fil = mode == CivMode.Fm ? (byte)0x01 : filterBefore;
            if (!SetTwice(0x06, mode, fil))
            {
                if (cur[0] == CivMode.Wfm) pendingMode = code;
                return false;
            }
            if (!CivMode.HasDataMode(mode)) return true;
            if (data) return SetTwice(0x1A, 0x06, 0x01, fil);
            if (ReadDataMode() == false) return true;
            // „Datenmodus aus“ verlangt 00 als Filter: danach den gewünschten Filter noch einmal setzen, sonst kann das Gerät auf einen anderen springen
            return SetTwice(0x1A, 0x06, 0x00, 0x00) && SetTwice(0x06, mode, fil);
        }

        private string ReadIf()
        {
            long hz = ReadFrequency();
            if (hz < 0) return null;
            char mode = ReadMode();
            if (mode == '\0') mode = '0';
            // Aufbau wie beim FT-991A: IF + Kanal(3) + Frequenz(9) + Clarifier(+0000) + RX/TX-Clar(00) + Mode + P7 + P8 + P9(2) + P10
            return "IF" + memoryChannel + hz.ToString("D9") + "+000000" + mode + (memoryMode ? "1" : "0") + "0000;";
        }

        /// <summary>15 xx: Messwert 0000–0255 (2 Byte BCD), umgerechnet → Antwort prefix + 3 Ziffern.</summary>
        private string Meter(string prefix, byte sub, Func<int, int> convert)
        {
            var d = Query(0x15, sub);
            int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1;
            if (v < 0) return null;
            v = Math.Max(0, Math.Min(255, convert(v)));
            return prefix + v.ToString("000", CultureInfo.InvariantCulture) + ";";
        }

        /// <summary>
        /// Speicherkanal aufrufen: 08 (Speicherbetrieb) und 08 &lt;Kanal 2 Byte BCD&gt;. Es wird nichts gespeichert.
        /// IC-705/IC-7110: vorher die Gruppe mit 08 A0 &lt;Gruppe 2 Byte BCD&gt; (0100 = Anrufkanäle); ohne group gilt die am Gerät
        /// eingestellte. IC-7300: 0100/0101 = P1/P2. // ungeprüft am Gerät
        /// </summary>
        private bool SelectMemory(int ch, int group = -1)
        {
            pendingMode = '\0'; // der Kanal bringt seine eigene Betriebsart mit
            if (!Set(0x08)) return false;
            memoryMode = true; MemoryKey = null; // ab hier Speicherbetrieb, auch wenn das Gerät den Kanal ablehnt
            lastHz = -1; // der Kanal kann auf einem anderen Band liegen
            if (group >= 0)
            {
                if (!Set(Cat(new byte[] { 0x08, 0xA0 }, Bcd.ToBcd(group, 2)))) return false;
                memoryGroup = group;
            }
            return SelectChannel(ch);
        }

        /// <summary>Kanalnummer in der eingestellten Gruppe aufrufen; das Gerät ist schon im Speicherbetrieb.</summary>
        private bool SelectChannel(int ch)
        {
            MemoryKey = null; lastHz = -1;
            if (!Set(Cat(new byte[] { 0x08 }, Bcd.ToBcd(ch, 2)))) return false;
            memoryChannel = ch.ToString("D3");
            MemoryKey = !profile.HasMemoryGroups ? memoryChannel : memoryGroup >= 0 ? memoryGroup.ToString("00") + "-" + ch.ToString("00") : null;
            return true;
        }

        /// <summary>Rauschsperre (15 01): BY1 = offen, wie beim FT-991A.</summary>
        private string ReadSquelch()
        {
            byte[] d;
            var r = Exchange(new byte[] { 0x15, 0x01 }, true, out d);
            return r == Result.Ng ? "?;" : r == Result.Data && d.Length >= 1 ? (d[0] != 0 ? "BY10;" : "BY00;") : null;
        }

        private static int LastInGroup(int group) { return group == 100 ? 3 : 99; }

        // ------------------------------------------------------------ Rohzugriff für Sicherung/Wiederherstellung (IcomBackup)

        private bool rawAnswered = true;

        /// <summary>
        /// Abfrage mit beliebiger Payload: Daten nach der Payload, oder null (NG/keine Antwort). ng = Gerät meldet NG. Bleibt eine Antwort aus, wird
        /// einmal nachgefragt; war das Gerät schon bei der vorigen Abfrage stumm, nicht (das verdoppelt nur die Wartezeit).
        /// </summary>
        public byte[] RawQuery(byte[] payload, out bool ng)
        {
            byte[] data;
            var r = rawAnswered ? QueryTwice(payload, out data) : Exchange(payload, true, out data);
            rawAnswered = r != Result.NoAnswer;
            ng = r == Result.Ng;
            return r == Result.Data ? data : null;
        }

        /// <summary>Set-Befehl mit beliebiger Payload; true bei OK (FB). Läuft wie alles durch TxGuard.</summary>
        public bool RawSet(byte[] payload)
        {
            byte[] data;
            return Exchange(payload, false, out data) == Result.Ok;
        }

        // ------------------------------------------------------------ Live-Funktionen

        private sealed class CivFunc
        {
            public string Prefix;
            public Func<CivCatBridge, string> Read;
            public Func<CivCatBridge, string, bool> Write;
        }

        /// <summary>Pegel 14 xx: 0000–0255 (2 Byte BCD), Zwischensprache 3 Ziffern.</summary>
        private static CivFunc Level(string prefix, byte sub)
        {
            return new CivFunc
            {
                Prefix = prefix,
                Read = b => { var d = b.Query(0x14, sub); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; return v >= 0 ? prefix + v.ToString("000", CultureInfo.InvariantCulture) + ";" : null; },
                Write = (b, s) => { int v; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v <= 255 && b.Set(Cat(new byte[] { 0x14, sub }, Bcd.ToBcd(v, 2))); }
            };
        }

        /// <summary>Ein Byte mit fester Wertetabelle (Zwischensprache ↔ CI-V), z. B. 16 22 00/01.</summary>
        private static CivFunc ByteFunc(string prefix, byte[] cmd, params object[] pairs)
        {
            var toCiv = new Dictionary<string, byte>();
            var fromCiv = new Dictionary<byte, string>();
            for (int i = 0; i < pairs.Length; i += 2) { toCiv[(string)pairs[i]] = (byte)(int)pairs[i + 1]; fromCiv[(byte)(int)pairs[i + 1]] = (string)pairs[i]; }
            return new CivFunc
            {
                Prefix = prefix,
                Read = b => { var d = b.Query(cmd); string v; return d != null && d.Length >= 1 && fromCiv.TryGetValue(d[0], out v) ? prefix + v + ";" : d != null ? "?;" : null; },
                Write = (b, s) => { byte x; return toCiv.TryGetValue(s, out x) && b.Set(Cat(cmd, new[] { x })); }
            };
        }

        /// <summary>Scope-Einstellung 27 &lt;sub&gt; 00 &lt;Wert 0 … max&gt; (Main-Scope).</summary>
        private static CivFunc ScopeByte(string prefix, byte sub, int max)
        {
            return new CivFunc
            {
                Prefix = prefix,
                Read = b => { var d = b.Query(0x27, sub, 0x00); return d == null ? null : d.Length >= 1 && d[0] <= max ? prefix + d[0] + ";" : "?;"; },
                Write = (b, s) => { int v; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= max && b.Set(0x27, sub, 0x00, (byte)v); }
            };
        }

        private static byte ToneSub(byte[] tone) { return tone.Length >= 1 && tone[0] == 0x02 ? (byte)0x01 : (byte)0x00; }

        private static readonly CivFunc[] FuncMap =
        {
            Level("AG0", 0x01),   // AF-Pegel 14 01
            Level("RG0", 0x02),   // RF-Pegel 14 02
            Level("SQ0", 0x03),   // Squelch 14 03
            Level("RL0", 0x06),   // NR-Stufe 14 06
            Level("NL0", 0x12),   // NB-Stufe 14 12 // ungeprüft am Gerät
            Level("MG", 0x0B),    // Mikrofonverstärkung 14 0B // ungeprüft am Gerät
            Level("PL", 0x0E),    // Pegel des Sprachprozessors 14 0E // ungeprüft am Gerät
            ByteFunc("PR0", new byte[] { 0x16, 0x44 }, "0", 0x00, "1", 0x01),               // Sprachprozessor 16 44 // ungeprüft am Gerät
            ByteFunc("VX", new byte[] { 0x16, 0x46 }, "0", 0x00, "1", 0x01),                // VOX (ein nur mit Rufzeichen, siehe TxGuard) // ungeprüft am Gerät
            ByteFunc("NB0", new byte[] { 0x16, 0x22 }, "0", 0x00, "1", 0x01),               // NB
            ByteFunc("NR0", new byte[] { 0x16, 0x40 }, "0", 0x00, "1", 0x01),               // NR
            ByteFunc("BC0", new byte[] { 0x16, 0x41 }, "0", 0x00, "1", 0x01),               // Auto-Notch
            ByteFunc("BP00", new byte[] { 0x16, 0x48 }, "000", 0x00, "001", 0x01),          // manueller Notch
            new CivFunc
            {
                // Scope-Referenzpegel 27 19 00 <10dB 1dB> <0,1dB 0> <Vorzeichen>; Zwischensprache in halben dB (−40 … +40)
                Prefix = "ZF",
                Read = b =>
                {
                    var d = b.Query(0x27, 0x19, 0x00);
                    if (d == null) return null;
                    int whole = d.Length >= 3 ? Bcd.FromBcd(d, 0, 1) : -1;
                    if (whole < 0 || (d[1] >> 4) > 9) return "?;";
                    int half = (whole * 10 + (d[1] >> 4)) / 5;
                    return "ZF" + (d[2] == 0x01 && half != 0 ? "-" : "+") + half.ToString("000", CultureInfo.InvariantCulture) + ";";
                },
                Write = (b, s) =>
                {
                    int half;
                    if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out half) || half < -40 || half > 40) return false;
                    int tenths = Math.Abs(half) * 5;
                    return b.Set(0x27, 0x19, 0x00, Bcd.ToBcd(tenths / 10, 1)[0], (byte)((tenths % 10) << 4), half < 0 ? (byte)0x01 : (byte)0x00);
                }
            },
            ScopeByte("ZV", 0x1A, 2),   // Scope-Geschwindigkeit FAST/MID/SLOW
            ScopeByte("ZW", 0x1D, 1),   // Scope-VBW schmal/breit
            ScopeByte("ZI", 0x16, 4),   // Nummer der festen Scope-Grenzen (1–4)
            ScopeByte("ZH", 0x17, 1),   // Scope HOLD
            // Ton beim Senden und Empfangen 16 5D, Ziffern wie am Gerät (siehe RelayTone) // ungeprüft am Gerät
            ByteFunc("CT0", new byte[] { 0x16, 0x5D }, Enumerable.Range(0, 10).SelectMany(i => new object[] { i.ToString(CultureInfo.InvariantCulture), i }).ToArray()),
            new CivFunc
            {
                // CTCSS-Ton beim Senden in Zehntel Hertz: 1B 00 (Repeater tone), bei TSQL 1B 01 (TSQL tone) // ungeprüft am Gerät
                Prefix = "CN0",
                Read = b =>
                {
                    var t = b.Query(0x16, 0x5D); var d = t == null ? null : b.Query(0x1B, ToneSub(t));
                    int v = d != null && d.Length >= 3 ? Bcd.FromBcd(d, 0, 3) : -1;
                    return d == null ? null : v < 0 ? "?;" : "CN0" + v.ToString("0000", CultureInfo.InvariantCulture) + ";";
                },
                Write = (b, s) =>
                {
                    int v; byte[] t;
                    return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 670 && v <= 2541 && (t = b.Query(0x16, 0x5D)) != null
                        && b.Set(Cat(new byte[] { 0x1B, ToneSub(t) }, Bcd.ToBcd(v, 3)));
                }
            },
            new CivFunc
            {
                // ATT/AMP in einem Knopf: 0 = beides aus, 1 = ATT (11), 2 = P.AMP1, 3 = P.AMP2 (16 02).
                // Auf 144/430 MHz (IC-705/IC-7110) gibt es nur eine Vorverstärkerstufe: P.AMP2 wird dort zu „aus“.
                Prefix = "ZR",
                Read = b =>
                {
                    var a = b.Query(0x11); var p = b.Query(0x16, 0x02);
                    if (a == null || p == null) return null;
                    if (a.Length >= 1 && a[0] != 0x00) return "ZR1;";
                    return p.Length >= 1 && p[0] == 0x01 ? "ZR2;" : p.Length >= 1 && p[0] == 0x02 ? "ZR3;" : "ZR0;";
                },
                Write = (b, s) =>
                {
                    if (s.Length != 1 || s[0] < '0' || s[0] > '3') return false;
                    int v = s[0] - '0';
                    if (v == 3 && b.profile.HasMemoryGroups && b.CurrentHz(true) >= 100000000) v = 0;
                    if (v == 1) return b.Set(0x16, 0x02, 0x00) && b.Set(0x11, b.profile.AttenuatorOn(b.CurrentHz(true)));
                    if (!b.Set(0x11, 0x00)) return false;
                    return b.Set(0x16, 0x02, (byte)(v == 0 ? 0 : v - 1));
                }
            },
            new CivFunc
            {
                // Vorverstärker OFF/P.AMP1/P.AMP2 (16 02). IC-705/IC-7110 auf 144/430 MHz kennen nur OFF/ON: dort wird aus AMP2 wieder OFF.
                Prefix = "PA0",
                Read = b => { var d = b.Query(0x16, 0x02); return d == null ? null : d.Length < 1 || d[0] > 2 ? "?;" : "PA0" + d[0] + ";"; },
                Write = (b, s) =>
                {
                    if (s != "0" && s != "1" && s != "2") return false;
                    byte v = (byte)(s[0] - '0');
                    if (!b.profile.Offers("AMP", s, b.CurrentHz(true))) v = 0;
                    if (v != 0 && !b.Set(0x11, 0x00)) return false; // Vorverstärker an: Abschwächer aus
                    return b.Set(0x16, 0x02, v);
                }
            },
            ByteFunc("GT0", new byte[] { 0x16, 0x12 }, "1", 0x01, "2", 0x02, "3", 0x03),    // AGC FAST/MID/SLOW
            new CivFunc // Abschwächer 11: aus / 20 dB (IC-7110 auf VHF/UHF 10 dB) // ungeprüft am Gerät (IC-705, IC-7110)
            {
                Prefix = "RA0",
                Read = b => { var d = b.Query(0x11); return d == null ? null : d.Length < 1 ? "?;" : d[0] == 0x00 ? "RA00;" : "RA01;"; },
                Write = (b, s) => s == "0" ? b.Set(0x11, 0x00) : s == "1" && b.profile.Offers("ATT", s, b.CurrentHz(true)) && b.Set(0x16, 0x02, 0x00) && b.Set(0x11, b.profile.AttenuatorOn(b.CurrentHz(true))) // Abschwächer an: Vorverstärker aus
            },
            new CivFunc // Sendeleistung 14 0A (0000–0255 = 0–100 % der Höchstleistung) → Watt
            {
                Prefix = "PC",
                Read = b => { var d = b.Query(0x14, 0x0A); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; return v >= 0 ? "PC" + ((int)Math.Round(v * b.MaxPower(true) / 255.0)).ToString("000", CultureInfo.InvariantCulture) + ";" : null; },
                Write = (b, s) =>
                {
                    int w; if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out w) || w > b.profile.MaxPowerWatts) return false;
                    int raw = (int)Math.Round(w * 255.0 / b.MaxPower(true)); // mehr als das Band hergibt → Höchstleistung des Bands
                    return b.Set(Cat(new byte[] { 0x14, 0x0A }, Bcd.ToBcd(Math.Min(255, raw), 2)));
                }
            },
            new CivFunc // IF-Shift = PBT innen (14 07) und außen (14 08) gemeinsam verschoben; 0128 = Mitte, 25 Hz je Schritt (wie Hamlib) // ungeprüft am Gerät
            {
                Prefix = "IS0",
                Read = b => { var d = b.Query(0x14, 0x07); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; if (v < 0) return null; int hz = (v - 128) * 25; return "IS0" + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000", CultureInfo.InvariantCulture) + ";"; },
                Write = (b, s) =>
                {
                    int hz; if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out hz)) return false;
                    var v = Bcd.ToBcd(Math.Max(0, Math.Min(255, 128 + (int)Math.Round(hz / 25.0))), 2);
                    return b.Set(Cat(new byte[] { 0x14, 0x07 }, v)) && b.Set(Cat(new byte[] { 0x14, 0x08 }, v));
                }
            },
            new CivFunc // Twin PBT innen (14 07) und außen (14 08) einzeln, je 000–255; nur für DigitalFilter
            {
                Prefix = DigitalFilter.Pbt,
                Read = b =>
                {
                    var i = b.Query(0x14, 0x07); var o = i != null ? b.Query(0x14, 0x08) : null;
                    int vi = i != null && i.Length >= 2 ? Bcd.FromBcd(i, 0, 2) : -1, vo = o != null && o.Length >= 2 ? Bcd.FromBcd(o, 0, 2) : -1;
                    return vi < 0 || vo < 0 ? null : DigitalFilter.Pbt + vi.ToString("000", CultureInfo.InvariantCulture) + vo.ToString("000", CultureInfo.InvariantCulture) + ";";
                },
                Write = (b, s) =>
                {
                    int i, o;
                    if (s.Length != 6 || !int.TryParse(s.Substring(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out i) || !int.TryParse(s.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out o) || i > 255 || o > 255) return false;
                    return b.Set(Cat(new byte[] { 0x14, 0x07 }, Bcd.ToBcd(i, 2))) && b.Set(Cat(new byte[] { 0x14, 0x08 }, Bcd.ToBcd(o, 2)));
                }
            },
            new CivFunc // ZF-Filterbreite 1A 03 (1 Byte BCD; SSB/CW 00–40, RTTY 00–31, AM 00–49) // ungeprüft am Gerät
            {
                Prefix = "SH0",
                Read = b => { var d = b.Query(0x1A, 0x03); int v = d != null && d.Length >= 1 ? Bcd.FromBcd(d, 0, 1) : -1; return v >= 0 ? "SH0" + v.ToString("00", CultureInfo.InvariantCulture) + ";" : d != null ? "?;" : null; },
                Write = (b, s) => { int v; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v <= 49 && b.Set(0x1A, 0x03, Bcd.ToBcd(v, 1)[0]); }
            },
            new CivFunc // Filter FIL1–3: steht in 04 (Mode, Filter); gesetzt mit 06 <aktueller Mode> <Filter>
            {
                Prefix = "FL0",
                Read = b => { var m = b.ReadModeRaw(); return m != null && m.Length >= 2 && m[1] >= 1 && m[1] <= 3 ? "FL0" + m[1] + ";" : m != null ? "?;" : null; },
                Write = (b, s) =>
                {
                    int fil; var m = b.ReadModeRaw();
                    if (m == null || !int.TryParse(s, out fil) || fil < 1 || fil > 3) return false;
                    if (!b.Set(0x06, m[0], (byte)fil)) return false;
                    // Datenmodus behält den Filter nur, wenn er mitgesetzt wird // ungeprüft am Gerät
                    if (CivMode.HasDataMode(m[0]) && b.ReadDataMode() == true) return b.Set(0x1A, 0x06, 0x01, (byte)fil);
                    return true;
                }
            },
        };
    }
}
