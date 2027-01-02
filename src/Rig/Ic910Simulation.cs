using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Simulierter IC-910H auf CI-V-Ebene, nur mit Befehlen aus der Tabelle im Instruction Manual; alles andere lehnt er ab (NG). Was das Handbuch
    /// offenlässt, ist umschaltbar: ob sich Pegel, Funktionen und Split abfragen lassen, der Code für FM, der Sendebefehl 1C. So muss das Programm
    /// mit jeder Ausführung zurechtkommen.
    /// </summary>
    public sealed class SimulatedIc910 : ICivPort
    {
        public sealed class Band { public long Hz; public byte Mode; }

        public readonly byte Address;
        public bool Echo = true;
        /// <summary>Beantwortet auch Abfragen, die das Handbuch nur als „Set“ nennt.</summary>
        public bool Readable = true;
        /// <summary>FM = 04 wie im Handbuch, sonst 05 wie bei den übrigen Icoms.</summary>
        public byte FmCode = 0x04;
        /// <summary>Kennt 1C 00 (ältere Ausgaben des Handbuchs nennen den Befehl nicht).</summary>
        public bool HasTxCommand = true;
        /// <summary>Nimmt mit 05 auch eine Frequenz des anderen Bands an.</summary>
        public bool AcceptsOtherBand;
        /// <summary>07 B0 tauscht Haupt- und Nebenband.</summary>
        public bool SwapsBands = true;
        public bool Transmitting, Silent;
        public readonly List<string> Received = new List<string>();
        /// <summary>Hauptband (Senden und Empfangen) und Nebenband (nur Empfang).</summary>
        public Band Main = new Band { Hz = 145500000, Mode = 0x04 }, Sub = new Band { Hz = 435000000, Mode = CivMode.Usb };
        /// <summary>Duplex/Split: 00, 01, 10, 11, 12.</summary>
        public byte Duplex = 0x10;
        public long OffsetHz = 600000;
        public int Channel;
        private readonly Dictionary<string, byte[]> values = new Dictionary<string, byte[]>();
        private readonly Queue<byte> output = new Queue<byte>();
        private readonly Random rnd = new Random();

        public SimulatedIc910(byte address = 0x60)
        {
            Address = address;
            foreach (var s in new[] { "14 01=0080", "14 02=0255", "14 03=0000", "14 04=0128", "14 06=0128", "14 09=0128", "14 0A=0128", "14 0B=0128", "14 0C=0128", "14 0E=0000", "14 0F=0000" })
                values[s.Substring(0, 5)] = new[] { Convert.ToByte(s.Substring(6, 2), 16), Convert.ToByte(s.Substring(8, 2), 16) };
            foreach (var s in new[] { "02", "12", "22", "40", "41", "42", "43", "44", "46", "47", "4A" }) values["16 " + s] = new byte[] { 0x00 };
            values["11"] = new byte[] { 0x00 };
        }

        public string Value(string command) { return CivFrame.Hex(values[command]); }
        internal void SetValue(string command, byte value) { values[command] = new[] { value }; }

        public bool IsSimulation { get { return true; } }
        public bool WriteWake(byte[] frame) { return Write(frame); }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre wie an der echten Schnittstelle
            if (Echo) foreach (var b in frame) output.Enqueue(b); // CI-V-Bus: Jeder hört sich selbst, auch bei ausgeschaltetem Gerät
            var f = CivFrame.Parse(frame);
            if (f == null || f.To != Address) return true;
            lock (Received) Received.Add(CivFrame.Hex(f.Payload));
            if (!Silent) foreach (var b in CivFrame.Build(f.From, Address, Process(f.Payload))) output.Enqueue(b);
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

        private static int BandOf(long hz) { return hz >= 136000000 && hz <= 174000000 ? 1 : hz >= 420000000 && hz <= 480000000 ? 2 : hz >= 1240000000 && hz <= 1320000000 ? 3 : 0; }

        private byte[] Process(byte[] p)
        {
            int len = p.Length, sub = len > 1 ? p[1] : -1;
            switch (p[0])
            {
                case 0x03: return len == 1 ? p.Concat(Bcd.FrequencyToBcd(Main.Hz)).ToArray() : Ng;
                case 0x04: return len == 1 ? new byte[] { 0x04, Main.Mode == 0x04 ? FmCode : Main.Mode, 0x01 } : Ng;
                case 0x05:
                    {
                        long hz = len == 6 ? Bcd.BcdToFrequency(p, 1, 5) : -1;
                        if (Transmitting || BandOf(hz) == 0 || BandOf(hz) != BandOf(Main.Hz) && (!AcceptsOtherBand || BandOf(hz) == BandOf(Sub.Hz))) return Ng;
                        Main.Hz = hz;
                        return Ok;
                    }
                case 0x06:
                    if (len != 2 || Transmitting || sub != CivMode.Lsb && sub != CivMode.Usb && sub != CivMode.Cw && sub != FmCode) return Ng;
                    Main.Mode = sub == FmCode ? (byte)0x04 : p[1]; // innen immer 04
                    return Ok;
                case 0x07:
                    if (len == 1) return Ok;
                    if (len != 2 || sub != 0xB0 || Transmitting) return Ng;
                    if (SwapsBands) { var m = Main; Main = Sub; Sub = m; }
                    return Ok;
                case 0x08:
                    if (len == 1) return Ok;
                    int ch = len == 3 ? Bcd.FromBcd(p, 1, 2) : -1;
                    if (ch < 1 || ch > 106) return Ng;
                    Channel = ch;
                    return Ok;
                case 0x0C: return len == 1 ? p.Concat(Bcd.FrequencyToBcd(OffsetHz / 100).Take(3)).ToArray() : Ng;
                case 0x0F:
                    if (len == 1) return Readable ? new byte[] { 0x0F, Duplex } : Ng;
                    if (len != 2 || sub > 1 && (sub < 0x10 || sub > 0x12)) return Ng;
                    Duplex = p[1];
                    return Ok;
                case 0x11:
                    if (len == 2 && sub != 0x00 && sub != 0x10 && sub != 0x20 && sub != 0x30) return Ng;
                    return Store(p, 1, 1);
                case 0x14: return len >= 2 ? Store(p, 2, 2) : Ng;
                case 0x15: return len == 2 && sub == 0x02 ? p.Concat(Bcd.ToBcd(rnd.Next(0, 120), 2)).ToArray() : len == 2 && sub == 0x01 ? new byte[] { 0x15, 0x01, 0x01 } : Ng;
                case 0x16: return len >= 2 ? Store(p, 2, 1) : Ng;
                case 0x19: return len == 2 && sub == 0x00 ? new byte[] { 0x19, 0x00, 0x60 } : Ng;
                case 0x1C:
                    if (!HasTxCommand || sub != 0x00) return Ng;
                    if (len == 2) return new byte[] { 0x1C, 0x00, (byte)(Transmitting ? 1 : 0) };
                    if (len != 3 || p[2] > 1) return Ng;
                    Transmitting = p[2] == 1;
                    return Ok;
                default: return Ng; // auch 1A: Das Programm darf diesen Befehl hier nicht verwenden
            }
        }

        /// <summary>Wert lesen (nur Befehl) oder setzen (Befehl und genau so viele Daten).</summary>
        private byte[] Store(byte[] p, int command, int data)
        {
            string key = CivFrame.Hex(p.Take(command).ToArray());
            byte[] v;
            if (!values.TryGetValue(key, out v)) return Ng;
            if (p.Length == command) return Readable ? p.Concat(v).ToArray() : Ng;
            if (p.Length != command + data) return Ng;
            values[key] = p.Skip(command).ToArray();
            return Ok;
        }
    }
}
