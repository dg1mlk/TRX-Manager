using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Simulierter IC-R8500 auf CI-V-Ebene. Kennt nur die Befehle aus dem Instruction Manual; alles andere und das Abfragen der nur
    /// setzbaren Werte beantwortet er mit NG. So fällt im Selbsttest auf, wenn das Programm etwas voraussetzt, was das Gerät nicht kann.
    /// </summary>
    public sealed class SimulatedR8500 : ICivPort
    {
        public readonly byte Address;
        public bool Echo;
        public readonly List<string> Received = new List<string>();
        public long FrequencyHz = 145500000;
        public byte Mode = CivMode.Fm, Filter = 1;
        public int Bank, Channel;
        public bool PoweredOff, BlankChannel;
        /// <summary>Speicher: Bank × 1000 + Kanal → Datensatz.</summary>
        public readonly Dictionary<int, byte[]> Memories = new Dictionary<int, byte[]>();
        /// <summary>Kanäle je Bank (ab Werk 40).</summary>
        public readonly int[] BankSize = Enumerable.Repeat(40, 20).ToArray();
        private readonly Queue<byte> output = new Queue<byte>();
        private readonly Random rnd = new Random();

        public SimulatedR8500(byte address = 0x4A)
        {
            Address = address;
            Memories[0] = MakeMemory(98500000, CivMode.Wfm, 1, "RADIO");
            Memories[3] = MakeMemory(145500000, CivMode.Fm, 1, "S20");
            Memories[1005] = MakeMemory(1296200000, CivMode.Usb, 1, "23CM");
        }

        public static byte[] MakeMemory(long hz, byte mode, byte filter, string name, bool programmableStep = false)
        {
            var d = new List<byte>(Bcd.FrequencyToBcd(hz)) { mode, filter };
            d.AddRange(programmableStep ? new byte[] { 0x13, 0x95, 0x19 } : new byte[] { 0x05 });
            d.Add(0x00); d.Add(0x00);
            d.AddRange(Encoding.ASCII.GetBytes(name.PadRight(8).Substring(0, 8)));
            return d.ToArray();
        }

        public bool IsSimulation { get { return true; } }

        public bool WriteWake(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false;
            var f = CivFrame.Parse(frame);
            if (f != null && f.To == Address && CivFrame.Hex(f.Payload) == "18 01") PoweredOff = false;
            return true;
        }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre wie an der echten Schnittstelle
            Accept(frame);
            return true;
        }

        /// <summary>Rahmen ohne Sperre annehmen (auch vom Netzwerk-Umsetzer im Selbsttest).</summary>
        public void Accept(byte[] frame)
        {
            var f = CivFrame.Parse(frame);
            if (PoweredOff)
            {
                if (f != null && f.To == Address && CivFrame.Hex(f.Payload) == "18 01") PoweredOff = false;
                return;
            }
            if (Echo) foreach (var b in frame) output.Enqueue(b);
            if (f == null || f.To != Address) return;
            Received.Add(CivFrame.Hex(f.Payload));
            foreach (var b in CivFrame.Build(f.From, Address, Process(f.Payload))) output.Enqueue(b);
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

        private void Load(int bank, int ch)
        {
            byte[] m;
            BlankChannel = !Memories.TryGetValue(bank * 1000 + ch, out m);
            if (BlankChannel) return;
            FrequencyHz = Bcd.BcdToFrequency(m, 0, 5); Mode = m[5]; Filter = m[6];
        }

        private byte[] Process(byte[] p)
        {
            int len = p.Length, sub = len > 1 ? p[1] : -1;
            switch (p[0])
            {
                case 0x03: return len != 1 ? Ng : BlankChannel ? new byte[] { 0x03, 0xFF } : p.Concat(Bcd.FrequencyToBcd(FrequencyHz)).ToArray();
                case 0x04: return len != 1 ? Ng : BlankChannel ? new byte[] { 0x04, 0xFF } : new byte[] { 0x04, Mode, Filter };
                case 0x05:
                    {
                        long hz = len == 6 ? Bcd.BcdToFrequency(p, 1, 5) : -1;
                        if (hz < 100000 || hz > 1999999990 || (Mode == CivMode.Wfm && hz < 30000000)) return Ng;
                        FrequencyHz = hz; BlankChannel = false;
                        return Ok;
                    }
                case 0x06:
                    {
                        string[] valid = { "00 01", "01 01", "02 01", "02 02", "02 03", "03 01", "03 02", "05 01", "05 02", "06 01" };
                        if (len != 3 || !valid.Contains(CivFrame.Hex(p.Skip(1).ToArray())) || (p[1] == CivMode.Wfm && FrequencyHz < 30000000)) return Ng;
                        Mode = p[1]; Filter = p[2];
                        return Ok;
                    }
                case 0x08:
                    {
                        if (len != 3) return Ng;
                        int v = sub == 0xA0 ? Bcd.FromBcd(p, 2, 1) : Bcd.FromBcd(p, 1, 2);
                        if (v < 0 || v >= (sub == 0xA0 ? 20 : BankSize[Bank])) return Ng;
                        if (sub == 0xA0) { Bank = v; Channel = 0; } else Channel = v;
                        Load(Bank, Channel);
                        return Ok;
                    }
                case 0x11: return len == 2 && (sub == 0x00 || sub == 0x20 || ((sub == 0x10 || sub == 0x30) && FrequencyHz >= 500000)) ? Ok : Ng;
                case 0x14: return len == 4 && (sub == 0x01 || sub >= 0x03 && sub <= 0x05) && Bcd.FromBcd(p, 2, 2) >= 0 && Bcd.FromBcd(p, 2, 2) <= 255 ? Ok : Ng;
                case 0x15: return len == 2 && sub == 0x02 ? p.Concat(Bcd.ToBcd(rnd.Next(0, 200), 2)).ToArray() : len == 2 && sub == 0x01 ? new byte[] { 0x15, 0x01, SimulatedRadio.Traffic(FrequencyHz) ? (byte)1 : (byte)0 } : Ng;
                case 0x16: return len == 2 && new[] { 0x10, 0x11, 0x20, 0x21, 0x30, 0x31 }.Contains(sub) ? Ok : Ng;
                case 0x18: if (len != 2 || sub > 1) return Ng; PoweredOff = sub == 0; return Ok;
                case 0x19: return len == 2 && sub == 0x00 ? new byte[] { 0x19, 0x00, 0x4A } : Ng; // Modellkennung, unabhängig von der Adresse
                case 0x1A:
                    {
                        if (len < 5 || sub > 1) return Ng;
                        int bank = Bcd.FromBcd(p, 2, 1), ch = Bcd.FromBcd(p, 3, 2);
                        if (bank < 0 || bank >= 20 || ch < 0 || ch >= BankSize[bank]) return Ng;
                        byte[] m;
                        if (sub == 0x01) return len != 5 ? Ng : Memories.TryGetValue(bank * 1000 + ch, out m) ? p.Concat(m).ToArray() : p.Concat(new byte[] { 0xFF }).ToArray();
                        if (len != 23 && len != 25) return Ng;
                        Memories[bank * 1000 + ch] = p.Skip(5).ToArray();
                        return Ok;
                    }
                default: return Ng;
            }
        }
    }
}
