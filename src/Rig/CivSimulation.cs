using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Einfaches simuliertes Icom-Gerät (IC-7300/IC-705/IC-7110) auf CI-V-Ebene – zum Ausprobieren ohne Funkgerät und für Selbsttests.
    /// Arbeitet Byte für Byte wie am USB-Port: Rahmen rein, Echo (wenn eingeschaltet) und Antwortrahmen raus.
    /// </summary>
    public sealed class SimulatedCivRadio : ICivPort
    {
        public readonly byte Address;
        /// <summary>Echo des gesendeten Rahmens zurückgeben (wie „CI-V USB Echo Back“ ON bzw. am CI-V-Bus).</summary>
        public bool Echo = true;
        /// <summary>Alle Rahmen, die beim Gerät angekommen sind (nach TxGuard).</summary>
        public readonly List<byte[]> Received = new List<byte[]>();
        /// <summary>Gesendete Set-Befehle (Payload als Hex) – für den Selbsttest.</summary>
        public readonly List<string> Written = new List<string>();

        public long FrequencyHz = 14074000;
        public byte Mode = CivMode.Usb, Filter = 1;
        public bool Data = true;
        public int Width = 34;
        public bool Transmitting;
        /// <summary>WFM nur im UKW-Bereich annehmen (ob das Gerät das so macht, ist nicht geprüft).</summary>
        public bool WfmBandOnly;
        /// <summary>Po-Messwert beim Senden (15 11): 143 = 50 %, 0 = keine Leistung.</summary>
        public int PoMeter = 143;
        /// <summary>Messwerte beim Senden je Unterbefehl (0x11 Po, 0x12 SWR, 0x13 ALC) selbst bestimmen; null = feste Werte.</summary>
        public Func<byte, int> TxMeter;
        public bool MemoryMode;
        /// <summary>Stand des VFO beim Wechsel in den Speicherbetrieb: 07 holt ihn zurück, samt Betriebsart.</summary>
        private (long Hz, byte Mode, byte Filter, bool Data)? vfo;
        private void EnterMemory() { if (!MemoryMode) vfo = (FrequencyHz, Mode, Filter, Data); MemoryMode = true; }
        /// <summary>So oft kommt nach einem Kanalaufruf noch ein alter Befehl an: Die Frequenz stimmt, die Betriebsart ist die vorige (USB-D).</summary>
        public int LateModeAfterRecall;
        /// <summary>Befehle, die das Gerät beim Senden mit NG ablehnt (Anfang der Payload als Hex).</summary>
        public string RefuseWhileSending;
        /// <summary>Antwort auf 0F: 00 = aus, 01 = Split, 11 = DUP−, 12 = DUP+; -1 = lehnt den Befehl ab, -2 = keine Antwort.</summary>
        public int Shift;
        /// <summary>Ablage, die ein aufgerufener Speicherkanal einschaltet; bleibt danach im VFO-Betrieb stehen (IC-7110, DG1MLK 2026-12-30). 0 = keine.</summary>
        public int RecallShift;
        /// <summary>Ablage bzw. Sendefrequenz bei Split; SplitHz -1 = 1C 03 nicht bekannt, 0 = Frequenz des anderen VFO.</summary>
        public long OffsetHz = 600000, SplitHz = -1;
        /// <summary>Für Tests: Der Datenmodus schaltet die Ablage aus, bzw. das Gerät sendet trotz Ablage auf der angezeigten Frequenz.</summary>
        public bool DataDropsShift, IgnoresShift;
        /// <summary>Der nicht gewählte VFO (25 01, 26 01) mit eigenem Ton und eigener Ablage; Split sendet darauf, solange SplitHz nicht gesetzt ist.</summary>
        public sealed class Vfo { public long Hz = 146520000; public byte Mode = CivMode.Fm, Filter = 1, Tone; public bool Data; public byte[] ToneHz = Bcd.ToBcd(885, 3); public int Shift; }
        public Vfo Other = new Vfo();
        /// <summary>Gewählt ist VFO B.</summary>
        public bool OnB;
        /// <summary>Betriebsart, Datenmodus und Ton (Zehntel Hertz, 0 = keiner) beim letzten Tasten.</summary>
        public string KeyedWith = "";
        /// <summary>Für Tests: lehnt 25 01 beim Senden ab bzw. nimmt Split nie an.</summary>
        public bool NoSplit, StuckSplit;

        private void SwapVfos()
        {
            var o = Other;
            Other = new Vfo { Hz = FrequencyHz, Mode = Mode, Filter = Filter, Data = Data, Shift = Shift == 1 ? 0 : Shift, Tone = values.ContainsKey("16 5D") ? values["16 5D"][0] : (byte)0, ToneHz = values.ContainsKey("1B 00") ? values["1B 00"] : Bcd.ToBcd(885, 3) };
            FrequencyHz = o.Hz; Mode = o.Mode; Filter = o.Filter; Data = o.Data;
            if (Shift != 1) Shift = o.Shift;
            if (values.ContainsKey("16 5D")) { values["16 5D"] = new[] { o.Tone }; values["1B 00"] = o.ToneHz; }
            OnB = !OnB;
        }

        private long SentHz { get { return IgnoresShift ? FrequencyHz : Shift == 0x11 ? FrequencyHz - OffsetHz : Shift == 0x12 ? FrequencyHz + OffsetHz : Shift == 0x01 ? (SplitHz > 0 ? SplitHz : Other.Hz) : FrequencyHz; } }
        /// <summary>Eingestellte Speichergruppe (IC-705/IC-7110).</summary>
        public int MemoryGroup;

        private readonly Dictionary<string, byte[]> values = new Dictionary<string, byte[]>();
        /// <summary>Eingestellter Wert, z. B. „14 07“ = Twin PBT innen.</summary>
        /// <summary>RIT-Ablage, 0 = aus.</summary>
        public int RitHz;
        public byte[] Value(string key) { return values[key]; }
        /// <summary>Speicherkanäle (1A 00): Adresse hex → Datensatz nach der Adresse. Fehlt ein Eintrag, ist der Kanal leer (FF).</summary>
        public readonly Dictionary<string, byte[]> Memories = new Dictionary<string, byte[]>();
        /// <summary>Set-Menü (1A 05): Nummer → Wert.</summary>
        public readonly SortedDictionary<int, byte[]> Menus = new SortedDictionary<int, byte[]>();
        /// <summary>Länge der Kanaladresse: 2 (IC-7300) oder 4 Byte (IC-705/IC-7110: Gruppe + Kanal).</summary>
        public readonly int MemoryAddressBytes;
        /// <summary>Eigenheiten des IC-7110: eigene Menünummern, Abschwächer 20 dB bis 70 MHz, 10 dB auf VHF/UHF.</summary>
        public readonly bool Ic7110;

        /// <summary>Simulierter Speichersatz: Split/Select, Frequenz, Mode, Filter, Daten, Ton …, Name (wie IC-7300/IC-705 aufgebaut).</summary>
        public byte[] MakeMemory(long hz, byte mode, string name)
        {
            int nameLen = MemoryAddressBytes == 4 ? 16 : 10, block = MemoryAddressBytes == 4 ? 47 : 15;
            var one = new byte[block];
            Bcd.FrequencyToBcd(hz).CopyTo(one, 0);
            one[5] = mode; one[6] = 0x01;
            var d = new List<byte> { 0x00 };
            d.AddRange(one);
            d.AddRange(one); // Sendeseite; IC-705 und IC-7110: 111 Byte nach der Adresse (Reference Guide S. 17 bzw. 22: 5, 6–52, nochmals 6–52, 53–68)
            d.AddRange(Encoding.ASCII.GetBytes((name ?? "").PadRight(nameLen).Substring(0, nameLen)));
            return d.ToArray();
        }
        /// <summary>Rauschsperre offen auf dieser Frequenz; null = immer zu.</summary>
        public Func<long, bool> SquelchOpen;
        /// <summary>Gerät kennt die Abfrage 15 01 nicht.</summary>
        public bool NoSquelch;
        private readonly Queue<byte> output = new Queue<byte>();
        private readonly Random rnd = new Random();

        public SimulatedCivRadio(byte address, int memoryAddressBytes = 2, bool ic7110 = false)
        {
            Address = address;
            Ic7110 = ic7110;
            MemoryAddressBytes = memoryAddressBytes;
            var a1 = MemoryAddressBytes == 4 ? "00000001" : "0001";
            var a2 = MemoryAddressBytes == 4 ? "00020005" : "0005";
            var a3 = MemoryAddressBytes == 4 ? "00990099" : "0100";
            Memories[a1] = MakeMemory(7074000, CivMode.Usb, "FT8 40m");
            Memories[a2] = MakeMemory(145500000, CivMode.Fm, "S20");
            Memories[a3] = MakeMemory(14060000, CivMode.Cw, "QRP CW");
            for (int i = 1; i <= 140; i++) if (i % 7 != 0) Menus[i] = i % 5 == 0 ? Bcd.ToBcd(i * 3 % 256, 2) : new[] { (byte)(i % 3) };
            if (MemoryAddressBytes == 4)
            {
                // MOD Input wie ab Werk: DATA MOD = USB, Pegel 50 %
                Menus[Ic7110 ? 128 : 119] = new byte[] { 0x01 };
                Menus[22] = new byte[] { (byte)(Ic7110 ? 0x14 : 0x12) }; // SSB-D TX bandwidth: 300 – 2700 Hz
                Menus[Ic7110 ? 196 : 178] = new byte[] { 0x00 }; // Averaging
                if (Ic7110) foreach (var e in ScopeEdges.Switches) Menus[int.Parse(e.Key)] = Convert.FromHexString(e.Factory); // feste Scope-Grenzen No.4 ab Werk
                foreach (int n in Ic7110 ? new[] { 124, 126 } : new[] { 116, 117 }) Menus[n] = Bcd.ToBcd(128, 2);
            }
            values["14 01"] = Bcd.ToBcd(80, 2);
            values["14 02"] = Bcd.ToBcd(255, 2);
            values["14 03"] = Bcd.ToBcd(0, 2);
            values["14 06"] = Bcd.ToBcd(128, 2);
            values["14 12"] = Bcd.ToBcd(128, 2);
            values["14 0A"] = Bcd.ToBcd(128, 2);
            values["14 0B"] = Bcd.ToBcd(128, 2);
            values["14 0E"] = Bcd.ToBcd(128, 2);
            values["14 07"] = Bcd.ToBcd(128, 2);
            values["14 08"] = Bcd.ToBcd(128, 2);
            values["16 02"] = new byte[] { 0x01 };
            values["16 12"] = new byte[] { 0x02 };
            values["16 22"] = new byte[] { 0x00 };
            values["16 40"] = new byte[] { 0x00 };
            values["16 41"] = new byte[] { 0x00 };
            values["16 44"] = new byte[] { 0x00 };
            values["16 46"] = new byte[] { 0x00 };
            values["16 48"] = new byte[] { 0x00 };
            values["11"] = new byte[] { 0x00 };
            if (MemoryAddressBytes == 4)
            {
                values["16 5D"] = new byte[] { 0x00 };
                values["1B 00"] = values["1B 01"] = Bcd.ToBcd(885, 3);
            }
        }

        public bool IsSimulation { get { return true; } }

        /// <summary>Ausgeschaltet (18 00): keine Antworten, bis 18 01 mit Weckzeichen kommt.</summary>
        public bool PoweredOff;
        /// <summary>Verbindungsverlust gleich nach dem Schreiben eines Speicherkanals: Der Kanal ist geschrieben, die Antwort fehlt.</summary>
        public bool OffAfterMemoryWrite;

        public bool WriteWake(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false;
            var f = CivFrame.Parse(frame);
            if (f != null && f.To == Address && f.Payload.Length == 2 && f.Payload[0] == 0x18 && f.Payload[1] == 0x01) PoweredOff = false;
            return true;
        }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre wie an der echten Schnittstelle
            if (PoweredOff) return true; // 18 01 ohne Weckzeichen reicht nicht
            Received.Add(frame);
            if (Echo) foreach (var b in frame) output.Enqueue(b);
            var f = CivFrame.Parse(frame);
            if (f == null || f.To != Address) return true;
            var reply = Process(f.Payload);
            if (reply != null) foreach (var b in CivFrame.Build(f.From, Address, reply)) output.Enqueue(b);
            return true;
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            int n = 0;
            while (n < buffer.Length && output.Count > 0) buffer[n++] = output.Dequeue();
            return n;
        }

        public void DiscardInput() { output.Clear(); }
        public void Dispose() { }

        private static readonly byte[] Ok = { CivFrame.Ok }, Ng = { CivFrame.Ng };

        private static byte[] Join(byte[] a, params byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0); b.CopyTo(r, a.Length);
            return r;
        }

        private byte[] Done(byte[] p) { Written.Add(CivFrame.Hex(p)); return Ok; }

        private byte[] Process(byte[] p)
        {
            byte cmd = p[0];
            int len = p.Length;
            if (Transmitting && len > 2 && RefuseWhileSending != null && CivFrame.Hex(p).StartsWith(RefuseWhileSending, StringComparison.Ordinal)) return Ng;
            switch (cmd)
            {
                case 0x03: return len == 1 ? Join(p, Bcd.FrequencyToBcd(Transmitting ? SentHz : FrequencyHz)) : Ng; // beim Senden die Sendefrequenz wie im Display
                case 0x04: return len == 1 ? Join(p, Mode, Filter) : Ng;
                case 0x05:
                    {
                        long hz = len == 6 ? Bcd.BcdToFrequency(p, 1, 5) : -1;
                        if (hz < 30000 || hz > 470000000) return Ng;
                        FrequencyHz = hz; MemoryMode = false; vfo = null;
                        return Done(p);
                    }
                case 0x06:
                    {
                        if (len < 2 || len > 3) return Ng;
                        byte m = p[1];
                        if (m > 0x08 && m != CivMode.Dv) return Ng;
                        if (WfmBandOnly && m == CivMode.Wfm && (FrequencyHz < 74800000 || FrequencyHz > 107999999)) return Ng;
                        Mode = m;
                        Filter = len == 3 ? p[2] : (byte)1; // ohne Filterbyte: FIL1
                        if (!CivMode.HasDataMode(m)) Data = false;
                        return Done(p);
                    }
                case 0x07:
                    if (MemoryMode && vfo is { } v0) (FrequencyHz, Mode, Filter, Data) = v0;
                    MemoryMode = false; vfo = null;
                    if (len == 2 && p[1] <= 0x01 && (p[1] == 0x01) != OnB) SwapVfos();
                    return Done(p);
                case 0x25:
                    if (MemoryAddressBytes != 4 || len < 2 || p[1] > 0x01 || MemoryMode) return Ng;
                    if (len == 2) return Join(p, Bcd.FrequencyToBcd(p[1] == 0x00 ? FrequencyHz : Other.Hz));
                    if (len != 7 || p[1] != 0x01 || Transmitting) return Ng;
                    Other.Hz = Bcd.BcdToFrequency(p, 2, 5);
                    return Done(p);
                case 0x26:
                    if (MemoryAddressBytes != 4 || len < 2 || p[1] > 0x01 || MemoryMode) return Ng;
                    if (len == 2) return p[1] == 0x00 ? Join(p, Mode, Data ? (byte)1 : (byte)0, Filter) : Join(p, Other.Mode, Other.Data ? (byte)1 : (byte)0, Other.Filter);
                    if (len != 5 || p[1] != 0x01 || Transmitting) return Ng;
                    Other.Mode = p[2]; Other.Data = p[3] != 0; Other.Filter = p[4];
                    return Done(p);
                case 0x08:
                    {
                        if (len == 1) { EnterMemory(); return Done(p); }
                        bool groups = MemoryAddressBytes == 4;
                        if (groups && len == 4 && p[1] == 0xA0) // Speichergruppe, 0100 = Anrufkanäle
                        {
                            int g = Bcd.FromBcd(p, 2, 2);
                            if (g < 0 || g > 100) return Ng;
                            MemoryGroup = g;
                            return Done(p);
                        }
                        int ch = len == 3 ? Bcd.FromBcd(p, 1, 2) : -1;
                        if (ch < (groups ? 0 : 1) || ch > (groups ? (MemoryGroup == 100 ? 3 : 99) : 101)) return Ng;
                        if (RecallShift != 0) Shift = RecallShift;
                        byte[] mem;
                        if (Memories.TryGetValue(groups ? IcomBackup.ToHex(Bcd.ToBcd(MemoryGroup, 2)) + IcomBackup.ToHex(Bcd.ToBcd(ch, 2)) : IcomBackup.ToHex(Bcd.ToBcd(ch, 2)), out mem))
                        {
                            EnterMemory(); FrequencyHz = Bcd.BcdToFrequency(mem, 1, 5); Mode = mem[6]; Filter = mem[7]; Data = mem[8] != 0;
                            if (LateModeAfterRecall > 0) { LateModeAfterRecall--; Mode = CivMode.Usb; Data = true; }
                            if (groups && mem.Length >= 17 && (mem[9] & 0x0F) <= 3) // aus, TONE, TSQL, DTCS: im Kanal und bei 16 5D gleich
                            {
                                values["16 5D"] = new[] { (byte)(mem[9] & 0x0F) };
                                values["1B 00"] = mem.Skip(11).Take(3).ToArray();
                                values["1B 01"] = mem.Skip(14).Take(3).ToArray();
                            }
                            return Done(p);
                        }
                        EnterMemory(); FrequencyHz = 7000000 + ch * 1000; Mode = CivMode.Lsb; Data = false;
                        return Done(p);
                    }
                case 0x15:
                    if (len != 2) return Ng;
                    if (p[1] == 0x01) return NoSquelch ? Ng : Join(p, SquelchOpen != null && SquelchOpen(FrequencyHz) ? (byte)1 : (byte)0);
                    if (p[1] == 0x02) return Join(p, Bcd.ToBcd(rnd.Next(0, 242), 2));
                    if (p[1] == 0x11 || p[1] == 0x12 || p[1] == 0x13) return Join(p, Bcd.ToBcd(Transmitting ? TxMeter != null ? TxMeter(p[1]) : p[1] == 0x11 ? PoMeter : 30 : 0, 2));
                    return Ng;
                case 0x18: if (len != 2 || p[1] > 0x01) return Ng; if (p[1] == 0x00) PoweredOff = true; return Done(p);
                case 0x19: return len == 2 && p[1] == 0x00 ? Join(p, Address) : Ng;
                case 0x1A:
                    if (len >= 2 && p[1] == 0x00)
                    {
                        int al = MemoryAddressBytes;
                        if (len < 2 + al) return Ng;
                        string key = string.Concat(p.Skip(2).Take(al).Select(x => x.ToString("X2")));
                        if (len == 2 + al) { byte[] m; return Memories.TryGetValue(key, out m) ? Join(p, m) : Join(p, 0xFF); }
                        if (len == 3 + al && p[2 + al] == 0xFF) { Memories.Remove(key); return Done(p); }
                        Memories[key] = p.Skip(2 + al).ToArray();
                        if (OffAfterMemoryWrite) { PoweredOff = true; Written.Add(CivFrame.Hex(p)); return null; }
                        return Done(p);
                    }
                    if (len >= 4 && p[1] == 0x05)
                    {
                        int n = Bcd.FromBcd(p, 2, 2);
                        byte[] v;
                        if (!Menus.TryGetValue(n, out v)) return Ng;
                        if (len == 4) return Join(p, v);
                        if (len - 4 != v.Length) return Ng;
                        Menus[n] = p.Skip(4).ToArray();
                        return Done(p);
                    }
                    if (len >= 2 && p[1] == 0x03)
                    {
                        if (len == 2) return Join(p, Bcd.ToBcd(Width, 1));
                        int w = Bcd.FromBcd(p, 2, 1);
                        int max = Mode == CivMode.Rtty || Mode == CivMode.RttyR ? 31 : Mode == CivMode.Am ? 49 : 40;
                        if (len != 3 || w < 0 || w > max || Mode == CivMode.Fm || Mode == CivMode.Wfm || Mode == CivMode.Dv) return Ng;
                        if (w != Width) { values["14 07"] = Bcd.ToBcd(128, 2); values["14 08"] = Bcd.ToBcd(128, 2); } // neue Breite stellt Twin PBT auf Mitte (Handbuch IC-9700, S. 34)
                        Width = w; return Done(p);
                    }
                    if (len >= 2 && p[1] == 0x06)
                    {
                        if (len == 2) return Join(p, Data ? (byte)0x01 : (byte)0x00, Data ? Filter : (byte)0x00);
                        if (len != 4 || !CivMode.HasDataMode(Mode) || p[2] > 0x01) return Ng;
                        Data = p[2] == 0x01;
                        if (Data && DataDropsShift) Shift = 0;
                        if (Data && p[3] >= 1 && p[3] <= 3) Filter = p[3];
                        return Done(p);
                    }
                    return Ng;
                case 0x0C: return len == 1 ? Join(p, Bcd.FrequencyToBcd(OffsetHz / 100, 3)) : Ng;
                case 0x0F:
                    if (Shift == -2) return null;
                    if (Shift < 0 || len > 2) return Ng;
                    if (len == 1) return Join(p, (byte)Shift);
                    if (NoSplit && p[1] == 0x01 || StuckSplit && p[1] == 0x00) return Ng;
                    Shift = p[1] == 0x10 ? 0 : p[1];
                    return Done(p);
                case 0x1C:
                    if (len == 2 && p[1] == 0x03) return Shift == 0x01 && SplitHz < 0 ? Ng : Join(p, Bcd.FrequencyToBcd(SentHz));
                    if (len == 2 && p[1] == 0x00) return Join(p, Transmitting ? (byte)0x01 : (byte)0x00);
                    if (len == 3 && p[1] == 0x00) 
                    {
                        if (p[2] != 0x00 && !Transmitting)
                        {
                            bool other = Shift == 0x01;
                            byte kind = other ? Other.Tone : values.ContainsKey("16 5D") ? values["16 5D"][0] : (byte)0;
                            KeyedWith = CivMode.FromCiv(other ? Other.Mode : Mode, other ? Other.Data : Data) + " " + (kind == 0 ? 0 : Bcd.FromBcd(other ? Other.ToneHz : values["1B 00"], 0, 3)) + " " + SentHz;
                        }
                        Transmitting = p[2] != 0x00;
                        return Done(p);
                    } // 01 nur mit Rufzeichen (TxGuard)
                    return Ng;
                case 0x11:
                case 0x14:
                case 0x16:
                case 0x1B:
                    {
                        string key = cmd == 0x11 ? "11" : len >= 2 ? CivFrame.Hex(new[] { p[0], p[1] }) : null;
                        int head = cmd == 0x11 ? 1 : 2;
                        byte[] v;
                        if (key == null || !values.TryGetValue(key, out v)) return Ng;
                        if (len == head) return Join(p, v);
                        if (len != head + v.Length) return Ng;
                        if (Ic7110 && cmd == 0x11 && p[1] != 0x00 && p[1] != (FrequencyHz >= 100000000 ? 0x10 : 0x20)) return Ng;
                        values[key] = p.Skip(head).ToArray();
                        return Done(p);
                    }
                case 0x21: // RIT nur lesen: 00 = Ablage, 01 = ein/aus
                    if (len != 2 || p[1] > 0x01) return Ng;
                    if (p[1] == 0x01) return Join(p, RitHz != 0 ? (byte)0x01 : (byte)0x00);
                    var rit = Bcd.ToBcd(Math.Abs(RitHz), 2);
                    return Join(p, rit[1], rit[0], RitHz < 0 ? (byte)0x01 : (byte)0x00);
                case 0x27: // Scope-Einstellungen: setzen und (17/19/1A/1D) zurücklesen
                    {
                        if (len < 3) return Ng;
                        string key = "27 " + p[1].ToString("X2");
                        if (len == 3 && (p[1] == 0x16 || p[1] == 0x17 || p[1] == 0x19 || p[1] == 0x1A || p[1] == 0x1D))
                        {
                            byte[] cur;
                            if (!values.TryGetValue(key, out cur)) cur = p[1] == 0x19 ? new byte[] { 0x00, 0x00, 0x00 } : p[1] == 0x1A || p[1] == 0x16 ? new byte[] { 0x01 } : new byte[] { 0x00 };
                            return Join(p, cur);
                        }
                        if (p[1] == 0x10 || p[1] == 0x11 || p[1] == 0x14 || p[1] == 0x15 || p[1] == 0x16 || p[1] == 0x17 || p[1] == 0x19 || p[1] == 0x1A || p[1] == 0x1D)
                        {
                            if (len > 3) values[key] = p.Skip(3).ToArray();
                            return Done(p);
                        }
                        return Ng;
                    }
                default: return Ng;
            }
        }
    }
}
