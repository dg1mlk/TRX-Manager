#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>Betriebsart eines Speicherkanals, unabhängig vom Gerät (Datenmodus steht getrennt daneben).</summary>
    public enum ChannelMode { Unknown, Lsb, Usb, Am, Cw, CwR, Rtty, RttyR, Fm, Wfm, Dv }

    /// <summary>Ton-Einstellung eines Speicherkanals; Reihenfolge wie im CI-V Reference Guide des IC-7110 (S. 22, Byte 14).</summary>
    public enum ChannelTone { Off, Tone, Tsql, Dtcs, DtcsTx, ToneTxDtcsRx, DtcsTxTsqlRx, ToneTxTsqlRx }

    /// <summary>Eine Seite eines Speicherkanals. Ohne Split gilt sie für Empfang und Senden, mit Split gibt es zwei. -1 = im Datensatz nicht lesbar.</summary>
    public sealed class ChannelSide
    {
        public long Hz;
        public ChannelMode Mode;
        public bool Data;
        public int Filter = 1;
        /// <summary>Relais-Ablage: 0 = aus, -1 = minus, +1 = plus.</summary>
        public int Duplex;
        public long OffsetHz;
        public ChannelTone Tone;
        /// <summary>Tonfrequenzen in 0,1 Hz.</summary>
        public int RepeaterTone = 885, SquelchTone = 885;
        public int Dtcs = 23;
        public bool DtcsTxReverse, DtcsRxReverse;
        /// <summary>DV: 0 = aus, 1 = Rufzeichen-Squelch (DSQL), 2 = Code-Squelch (CSQL).</summary>
        public int DigitalSquelch;
        public int DigitalCode;
        public string Ur = "", R1 = "", R2 = "";

        public ChannelSide Clone() { return (ChannelSide)MemberwiseClone(); }

        public bool UsesRepeaterTone { get { return Tone == ChannelTone.Tone || Tone == ChannelTone.ToneTxDtcsRx || Tone == ChannelTone.ToneTxTsqlRx; } }
        public bool UsesSquelchTone { get { return Tone == ChannelTone.Tsql || Tone == ChannelTone.DtcsTxTsqlRx || Tone == ChannelTone.ToneTxTsqlRx; } }
        public bool UsesDtcs { get { return Tone == ChannelTone.Dtcs || Tone == ChannelTone.DtcsTx || Tone == ChannelTone.ToneTxDtcsRx || Tone == ChannelTone.DtcsTxTsqlRx; } }

        /// <summary>Gleich in allem, was der Kanal benutzt; unbenutzte Werte (z. B. Tonfrequenz bei Ton aus) zählen nicht.</summary>
        public bool SameAs(ChannelSide b)
        {
            return Hz == b.Hz && Mode == b.Mode && Data == b.Data && Filter == b.Filter && Duplex == b.Duplex && Tone == b.Tone
                && (Duplex == 0 || OffsetHz == b.OffsetHz)
                && (!UsesRepeaterTone || RepeaterTone == b.RepeaterTone) && (!UsesSquelchTone || SquelchTone == b.SquelchTone)
                && (!UsesDtcs || Dtcs == b.Dtcs && DtcsTxReverse == b.DtcsTxReverse && DtcsRxReverse == b.DtcsRxReverse)
                && (Mode != ChannelMode.Dv || Ur == b.Ur && R1 == b.R1 && R2 == b.R2 && DigitalSquelch == b.DigitalSquelch && (DigitalSquelch != 2 || DigitalCode == b.DigitalCode));
        }
    }

    /// <summary>
    /// Speicherkanal im gemeinsamen Format: Jedes Gerät übersetzt seinen Datensatz hierher und von hier zurück.
    /// Ein weiteres Quellgerät braucht nur einen Leser, der diese Klasse füllt.
    /// </summary>
    public sealed class MemoryChannel
    {
        public string Name = "";
        /// <summary>Auswahlspeicher ★1–★3, 0 = keiner.</summary>
        public int Select;
        public bool Split;
        public ChannelSide Rx = new();
        /// <summary>Sendeseite; nur bei Split von Bedeutung.</summary>
        public ChannelSide Tx = new();
        /// <summary>Die Ton-Einstellung der Quelle ist in deren Handbuch nicht erklärt und wurde deshalb auf „aus“ gesetzt.</summary>
        public bool ToneUnknown;

        public MemoryChannel Clone()
        {
            var c = (MemoryChannel)MemberwiseClone();
            c.Rx = Rx.Clone(); c.Tx = Tx.Clone();
            return c;
        }

        public bool SameAs(MemoryChannel? b)
        {
            return b != null && Name == b.Name && Select == b.Select && Split == b.Split && Rx.SameAs(b.Rx) && (!Split || Tx.SameAs(b.Tx));
        }

        // ------------------------------------------------------------ Anzeige

        public string FrequencyText { get { return (Rx.Hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture); } }

        public string ModeText { get { return Text(Rx.Mode) + (Rx.Data ? "-D" : ""); } }

        /// <summary>Kurz, was über Frequenz, Betriebsart und Name hinausgeht: Ablage, Ton, Split.</summary>
        public string Extras
        {
            get
            {
                var p = new List<string>();
                if (Rx.Duplex != 0) p.Add((Rx.Duplex > 0 ? "+" : "−") + (Rx.OffsetHz / 1e6).ToString("0.0###", CultureInfo.CurrentCulture));
                if (Split) p.Add("Split " + (Tx.Hz / 1e6).ToString("0.000###", CultureInfo.InvariantCulture));
                if (Rx.UsesRepeaterTone) p.Add("TONE " + Hertz(Rx.RepeaterTone));
                if (Rx.UsesSquelchTone) p.Add("TSQL " + Hertz(Rx.SquelchTone));
                if (Rx.UsesDtcs) p.Add("DTCS " + Rx.Dtcs.ToString("000", CultureInfo.InvariantCulture));
                return string.Join(" · ", p);
            }
        }

        /// <summary>Eine Zeile für Tabelle und Protokoll.</summary>
        public string Summary
        {
            get { return FrequencyText + " " + ModeText + (Name.Length > 0 ? " „" + Name + "“" : "") + (Extras.Length > 0 ? " · " + Extras : ""); }
        }

        private static string Hertz(int tenths) { return (tenths / 10.0).ToString("0.0", CultureInfo.CurrentCulture); }

        private static string Text(ChannelMode m)
        {
            return m switch
            {
                ChannelMode.Lsb => "LSB", ChannelMode.Usb => "USB", ChannelMode.Am => "AM", ChannelMode.Cw => "CW", ChannelMode.CwR => "CW-R",
                ChannelMode.Rtty => "RTTY", ChannelMode.RttyR => "RTTY-R", ChannelMode.Fm => "FM", ChannelMode.Wfm => "WFM", ChannelMode.Dv => "DV", _ => "?"
            };
        }
    }

    /// <summary>
    /// Datensatz 1A 00 von IC-705 und IC-7110 (Bytes nach der Kanaladresse) ↔ <see cref="MemoryChannel"/>.
    /// Beide Handbücher beschreiben denselben Aufbau mit 111 Byte: IC-705 CI-V Reference Guide S. 17 (dazu 16, 18, 21, 22),
    /// IC-7110 CI-V Reference Guide S. 22 (dazu 21, 23, 27, 28).
    ///   [0]       Split (oberes Halbbyte), Auswahlspeicher (unteres)
    ///   [1–47]    Empfangsseite: Frequenz 5, Mode 1, Filter 1, Daten 1, Ablage/Ton 1, DV-Squelch 1, Tonfrequenz 3, Tonsquelch 3,
    ///             DTCS 3, DV-Code 1, Ablagefrequenz 3, UR 8, R1 8, R2 8
    ///   [48–94]   Sendeseite, gleicher Aufbau (nur bei Split benutzt; ohne Split empfiehlt Icom dieselben Daten)
    ///   [95–110]  Name, 16 Zeichen
    /// Einziger Unterschied: Der IC-7110 nennt acht Ton-Einstellungen (0–7), das Handbuch des IC-705 nur 0–3. // ungeprüft am Gerät
    /// </summary>
    public static class IcomMemoryCodec
    {
        public const int SideLength = 47, NameLength = 16, RecordLength = 1 + 2 * SideLength + NameLength;

        private static readonly (byte Civ, ChannelMode Mode)[] Modes =
        {
            (CivMode.Lsb, ChannelMode.Lsb), (CivMode.Usb, ChannelMode.Usb), (CivMode.Am, ChannelMode.Am), (CivMode.Cw, ChannelMode.Cw), (CivMode.Rtty, ChannelMode.Rtty),
            (CivMode.Fm, ChannelMode.Fm), (CivMode.Wfm, ChannelMode.Wfm), (CivMode.CwR, ChannelMode.CwR), (CivMode.RttyR, ChannelMode.RttyR), (CivMode.Dv, ChannelMode.Dv)
        };

        public static bool IsEmpty(byte[]? d) { return d == null || d.Length == 0 || d[0] == 0xFF; }

        /// <summary>null, wenn der Datensatz nicht den Aufbau aus dem Handbuch hat (Länge, Frequenz).</summary>
        public static MemoryChannel? Parse(byte[]? d, IcomProfile rig)
        {
            if (IsEmpty(d) || d!.Length != RecordLength) return null;
            var c = new MemoryChannel { Split = d[0] >> 4 == 1, Select = d[0] & 0x0F };
            if (d[0] >> 4 > 1 || c.Select > 3) return null;
            int tones = rig.IsIc7110 ? 7 : 3;
            c.Rx = Side(d, 1, tones, ref c.ToneUnknown);
            bool txTone = false;
            c.Tx = Side(d, 1 + SideLength, tones, ref txTone);
            c.ToneUnknown |= c.Split && txTone;
            if (c.Rx.Hz <= 0) return null;
            // Zeichen außerhalb der Tabelle im Handbuch bleiben erkennbar, der Umsetzer ersetzt und meldet sie
            c.Name = new string(d.Skip(RecordLength - NameLength).Select(x => x >= 0x20 && x < 0x7F ? (char)x : x == 0 ? ' ' : '\uFFFD').ToArray()).TrimEnd();
            return c;
        }

        private static ChannelSide Side(byte[] d, int o, int lastTone, ref bool toneUnknown)
        {
            int tone = d[o + 8] & 0x0F, duplex = d[o + 8] >> 4, dtcs = Bcd.FromBcd(d, o + 17, 2);
            int o0 = Bcd.FromBcd(d, o + 20, 1), o1 = Bcd.FromBcd(d, o + 21, 1), o2 = Bcd.FromBcd(d, o + 22, 1);
            byte mode = d[o + 5];
            if (tone > lastTone) { toneUnknown = true; tone = 0; }
            return new ChannelSide
            {
                Hz = Bcd.BcdToFrequency(d, o, 5),
                Mode = Modes.FirstOrDefault(m => m.Civ == mode).Mode,
                Filter = d[o + 6], Data = d[o + 7] == 0x01,
                Duplex = duplex == 1 ? -1 : duplex == 2 ? 1 : 0,
                Tone = (ChannelTone)tone,
                DigitalSquelch = d[o + 9] >> 4,
                RepeaterTone = Bcd.FromBcd(d, o + 10, 3), SquelchTone = Bcd.FromBcd(d, o + 13, 3),
                DtcsTxReverse = d[o + 16] >> 4 == 1, DtcsRxReverse = (d[o + 16] & 0x0F) == 1, Dtcs = dtcs,
                DigitalCode = Bcd.FromBcd(d, o + 19, 1),
                OffsetHz = o0 < 0 || o1 < 0 || o2 < 0 ? -1 : (o0 + o1 * 100 + o2 * 10000) * 100L,
                Ur = Ascii(d, o + 23, 8), R1 = Ascii(d, o + 31, 8), R2 = Ascii(d, o + 39, 8)
            };
        }

        /// <summary>Datensatz bauen. Die Werte müssen vorher geprüft sein (<see cref="MemoryConverter"/>).</summary>
        public static byte[] Build(MemoryChannel c)
        {
            var d = new List<byte>(RecordLength) { (byte)((c.Split ? 0x10 : 0x00) | c.Select) };
            d.AddRange(Side(c.Rx));
            d.AddRange(Side(c.Split ? c.Tx : c.Rx));
            d.AddRange(Ascii(c.Name, NameLength));
            return d.ToArray();
        }

        private static IEnumerable<byte> Side(ChannelSide s)
        {
            var d = new List<byte>(SideLength);
            d.AddRange(Bcd.FrequencyToBcd(s.Hz));
            d.Add(Modes.First(m => m.Mode == s.Mode).Civ);
            d.Add((byte)s.Filter);
            d.Add((byte)(s.Data ? 0x01 : 0x00));
            d.Add((byte)((s.Duplex < 0 ? 0x10 : s.Duplex > 0 ? 0x20 : 0x00) | (int)s.Tone));
            d.Add((byte)(s.DigitalSquelch << 4));
            d.AddRange(Bcd.ToBcd(s.RepeaterTone, 3));
            d.AddRange(Bcd.ToBcd(s.SquelchTone, 3));
            d.Add((byte)((s.DtcsTxReverse ? 0x10 : 0x00) | (s.DtcsRxReverse ? 0x01 : 0x00)));
            d.AddRange(Bcd.ToBcd(s.Dtcs, 2));
            d.AddRange(Bcd.ToBcd(s.DigitalCode, 1));
            int units = (int)(s.OffsetHz / 100);
            d.AddRange(Bcd.ToBcd(units % 100, 1)); d.AddRange(Bcd.ToBcd(units / 100 % 100, 1)); d.AddRange(Bcd.ToBcd(units / 10000, 1));
            d.AddRange(Ascii(s.Ur, 8)); d.AddRange(Ascii(s.R1, 8)); d.AddRange(Ascii(s.R2, 8));
            return d;
        }

        private static string Ascii(byte[] d, int o, int n) { return new string(d.Skip(o).Take(n).Select(x => x >= 0x20 && x < 0x7F ? (char)x : ' ').ToArray()).TrimEnd(); }
        private static byte[] Ascii(string s, int n) { return Encoding.ASCII.GetBytes(s.PadRight(n).Substring(0, n)); }
    }

    /// <summary>Ampel der Vorschau.</summary>
    public enum TransferLevel { Ok, Adjusted, Impossible }

    /// <summary>Passt einen Kanal an das Zielgerät an und nennt, was sich dabei ändert oder nicht geht.</summary>
    public static class MemoryConverter
    {
        /// <summary>Angepasste Kopie; notes nennt jede Anpassung bzw. den Grund, warum es nicht geht.</summary>
        public static MemoryChannel Convert(MemoryChannel source, IcomProfile target, List<string> notes, out TransferLevel level)
        {
            var c = source.Clone();
            var worst = TransferLevel.Ok;
            void Note(TransferLevel l, string text) { if (l > worst) worst = l; if (!notes.Contains(text)) notes.Add(text); }

            if (c.ToneUnknown) Note(TransferLevel.Adjusted, L.T("Ton-Einstellung nicht im Handbuch erklärt, wird ohne Ton übertragen"));
            Side(c.Rx, target, Note);
            if (c.Split) Side(c.Tx, target, Note); else c.Tx = c.Rx.Clone();

            string name = new string(c.Name.Select(x => x >= ' ' && x <= '~' ? x : '_').ToArray());
            if (name != c.Name) Note(TransferLevel.Adjusted, L.T("Name: unbekannte Zeichen ersetzt"));
            if (name.Length > IcomMemoryCodec.NameLength) { name = name.Substring(0, IcomMemoryCodec.NameLength); Note(TransferLevel.Adjusted, L.F("Name auf {0} Zeichen gekürzt", IcomMemoryCodec.NameLength)); }
            c.Name = name.TrimEnd();
            level = worst;
            return c;
        }

        private static void Side(ChannelSide s, IcomProfile target, Action<TransferLevel, string> note)
        {
            if (!target.InRxRange(s.Hz)) note(TransferLevel.Impossible, L.F("Frequenz kann der {0} nicht", target.Name));
            if (s.Mode == ChannelMode.Unknown) note(TransferLevel.Impossible, L.F("Betriebsart kennt der {0} nicht", target.Name));
            if (s.Filter < 1 || s.Filter > 3) { s.Filter = 1; note(TransferLevel.Adjusted, L.T("Filter auf FIL1 gesetzt")); }
            bool dataMode = s.Mode == ChannelMode.Lsb || s.Mode == ChannelMode.Usb || s.Mode == ChannelMode.Am || s.Mode == ChannelMode.Fm;
            if (s.Data && !dataMode) { s.Data = false; note(TransferLevel.Adjusted, L.T("Datenmodus gibt es in dieser Betriebsart nicht")); }

            // Benutzte Werte müssen stimmen; unbenutzte, die der Datensatz nicht hergibt, bekommen einen gültigen Platzhalter
            if (s.OffsetHz < 0 || s.OffsetHz >= 10000000) { if (s.Duplex != 0) note(TransferLevel.Impossible, L.T("Relais-Ablage nicht lesbar")); s.OffsetHz = 0; }
            if (!Ctcss(s.RepeaterTone)) { if (s.UsesRepeaterTone) note(TransferLevel.Impossible, L.T("Tonfrequenz nicht lesbar")); s.RepeaterTone = 885; }
            if (!Ctcss(s.SquelchTone)) { if (s.UsesSquelchTone) note(TransferLevel.Impossible, L.T("Tonfrequenz nicht lesbar")); s.SquelchTone = 885; }
            if (s.Dtcs < 0 || s.Dtcs > 777 || s.Dtcs % 10 > 7 || s.Dtcs / 10 % 10 > 7) { if (s.UsesDtcs) note(TransferLevel.Impossible, L.T("DTCS-Code nicht lesbar")); s.Dtcs = 23; }
            if (s.DigitalSquelch > 2 || s.DigitalCode < 0) { if (s.Mode == ChannelMode.Dv) note(TransferLevel.Adjusted, L.T("DV-Squelch ausgeschaltet")); s.DigitalSquelch = 0; s.DigitalCode = 0; }
        }

        private static bool Ctcss(int tenths) { return tenths >= 670 && tenths <= 2541; }
    }
}
