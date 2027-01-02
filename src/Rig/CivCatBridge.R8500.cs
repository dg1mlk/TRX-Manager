using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ft991aBackup
{
    /// <summary>
    /// Übersetzung für den Empfänger IC-R8500. Befehle nach der CI-V-Tabelle im Instruction Manual. Was dort nicht steht, wird ohne
    /// Busverkehr mit „?;“ beantwortet. Lautstärke, Squelch, IF-Shift, APF, AGC, NB, ATT und Speicherbank lassen sich nur setzen,
    /// nicht lesen: gemeldet wird der zuletzt von hier gesetzte Wert, vorher „?;“ (Anzeige „–“).
    /// // ungeprüft am Gerät (alles in dieser Datei)
    /// </summary>
    public sealed partial class CivCatBridge
    {
        /// <summary>IC-R8500: zuletzt erfolgreich gesetzte Werte der nicht lesbaren Funktionen (Präfix → Wert).</summary>
        private readonly Dictionary<string, string> known = new Dictionary<string, string>();
        /// <summary>WFM gibt es erst ab 30 MHz: Wechsel aus der Kurzwelle nach dem Setzen der Frequenz nachholen.</summary>
        private bool pendingWfm;
        private char lastMode = '4';

        /// <summary>CI-V-Betriebsart + Filter des IC-R8500 → interner Modecode ('0' = unbekannt).</summary>
        public static char R8500Mode(byte mode, byte filter)
        {
            switch (mode)
            {
                case CivMode.Lsb: return '1';
                case CivMode.Usb: return '2';
                case CivMode.Am: return filter == 0x01 ? 'D' : '5'; // 01 schmal, 02 normal, 03 breit
                case CivMode.Cw: return '3';                         // 01 normal, 02 schmal
                case CivMode.Fm: return filter == 0x02 ? 'B' : '4'; // 01 normal, 02 schmal
                case CivMode.Wfm: return 'W';
                default: return '0';
            }
        }

        private string HandleR8500(string c)
        {
            switch (c)
            {
                case "ID":
                    {
                        // zweimal: bei „CIV BAUD AUTO“ kann der erste Rahmen der Baudratenerkennung dienen
                        var d = Query(0x19, 0x00) ?? Query(0x19, 0x00);
                        return d != null && d.Length >= 1 ? "ID" + d[0].ToString("X2") + ";" : null;
                    }
                case "AI": return "AI0;";
                case "AI0": case "AI1": return null;
                case "TX": return "TX0;"; // reiner Empfänger
                case "FA": { long hz = ReadR8500Frequency(); return hz > 0 ? "FA" + hz.ToString("D9") + ";" : hz == 0 ? "?;" : null; }
                case "IF": return ReadR8500If();
                case "MD0": { var m = ReadModeRaw(); return m == null ? null : m.Length < 2 ? "?;" : "MD0" + R8500Mode(m[0], m[1]) + ";"; }
                case "BY": return ReadSquelch();
                case "SM0": return Meter("SM0", 0x02, IcomMeter.SRaw); // Skala wie IC-7300 angenommen, im Handbuch nicht angegeben
                case "MA": memoryMode = false; return null; // kein VFO-Befehl: eine neue Frequenz (05) verlässt den Speicherinhalt, ohne ihn zu ändern
                case "CH0": return StepR8500Channel(1) ? null : "?;";
                case "CH1": return StepR8500Channel(-1) ? null : "?;";
                case "FL0": return ReadR8500Filter();
            }
            if (c.StartsWith("FA") && (c.Length == 11 || c.Length == 12))
            {
                long hz;
                if (!long.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out hz) || !profile.InRxRange(hz)) return "?;";
                bool wfm = pendingWfm; pendingWfm = false;
                if (!Set(Cat(new byte[] { 0x05 }, Bcd.FrequencyToBcd(hz)))) return "?;";
                lastHz = hz;
                if (wfm) Set(0x06, CivMode.Wfm, 0x01);
                return null;
            }
            if (c.StartsWith("MD0") && c.Length == 4) return SetR8500Mode(c[3]) ? null : "?;";
            if (c.StartsWith("FL0") && c.Length == 4) return SetR8500Filter(c[3]) ? null : "?;";
            if (c.StartsWith("MC") && c.Length == 5)
            {
                int ch;
                if (!int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out ch) || ch >= IcomBackup.R8500Channels) return "?;";
                return SelectR8500Channel(ch) == Result.Ok ? null : "?;";
            }
            if (c.StartsWith("MC") && c.Length == 8) // MC<Bank 3><Kanal 3>
            {
                int bank, ch;
                if (!int.TryParse(c.Substring(2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out bank) || !int.TryParse(c.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out ch)
                    || bank >= IcomBackup.R8500Banks || ch >= IcomBackup.R8500MaxChannels) return "?;";
                var a = HandleR8500("BK0" + bank.ToString("00"));
                return a ?? (SelectR8500Channel(ch) == Result.Ok ? null : "?;");
            }

            // nur setzbare Funktionen
            foreach (var prefix in SetOnly)
            {
                if (!c.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string v = c.Substring(prefix.Length);
                if (v.Length == 0) return known.TryGetValue(prefix, out v) ? prefix + v + ";" : "?;";
                var cmd = SetOnlyCommand(prefix, v);
                if (cmd == null || !Set(cmd)) return "?;";
                known[prefix] = v;
                if (prefix == "BK0") { memoryMode = false; memoryChannel = "000"; } // ▲/▼ beginnen in der neuen Bank von vorn
                return null;
            }
            return "?;";
        }

        private static readonly string[] SetOnly = { "AG0", "SQ0", "CO03", "CO02", "IS0", "GT0", "NB0", "RA0", "BK0" };

        /// <summary>Set-Befehl einer nicht lesbaren Funktion; null = ungültiger Wert.</summary>
        private static byte[] SetOnlyCommand(string prefix, string s)
        {
            int v;
            if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) return null;
            switch (prefix)
            {
                case "AG0": return Level14(0x01, v);
                case "SQ0": return Level14(0x03, v);
                case "CO03": return Level14(0x05, v); // APF-Lage, 0128 = Mitte
                // IF-Shift 0128 = Mitte; ±1200 Hz am Anschlag sind angenommen, das Handbuch nennt nur 0000–0255
                case "IS0": return Level14(0x04, 128 + (int)Math.Round(Math.Max(-1200, Math.Min(1200, v)) * 127 / 1200.0));
                case "CO02": return v == 0 || v == 1 ? new byte[] { 0x16, (byte)(0x30 + v) } : null;
                case "NB0": return v == 0 || v == 1 ? new byte[] { 0x16, (byte)(0x20 + v) } : null;
                case "GT0": return v == 1 ? new byte[] { 0x16, 0x11 } : v == 3 ? new byte[] { 0x16, 0x10 } : null; // schnelle AGC ein/aus
                case "RA0": return v >= 0 && v <= 3 ? new byte[] { 0x11, (byte)(v << 4) } : null; // 0/10/20/30 dB
                case "BK0": return v >= 0 && v < IcomBackup.R8500Banks ? new byte[] { 0x08, 0xA0, Bcd.ToBcd(v, 1)[0] } : null;
                default: return null;
            }
        }

        private static byte[] Level14(byte sub, int v)
        {
            return v >= 0 && v <= 255 ? Cat(new byte[] { 0x14, sub }, Bcd.ToBcd(v, 2)) : null;
        }

        /// <summary>Frequenz lesen: 0 = leerer Speicherkanal (Antwort FF), -1 = keine Antwort.</summary>
        private long ReadR8500Frequency()
        {
            var d = Query(0x03);
            if (d == null) return -1;
            long hz = d.Length >= 5 ? Bcd.BcdToFrequency(d, 0, 5) : d.Length >= 1 && d[0] == 0xFF ? 0 : -1;
            if (hz > 0) lastHz = hz;
            return hz;
        }

        private string ReadR8500If()
        {
            long hz = ReadR8500Frequency();
            if (hz < 0) return null;
            var m = hz > 0 ? ReadModeRaw() : null;
            char mode = m != null && m.Length >= 2 ? R8500Mode(m[0], m[1]) : '0';
            if (mode != '0') lastMode = mode;
            return "IF" + memoryChannel + hz.ToString("D9") + "+000000" + lastMode + (memoryMode ? "1" : "0") + "0000;";
        }

        /// <summary>Betriebsart setzen: 06 &lt;Mode&gt; &lt;Filter&gt;. AM breit und CW schmal bleiben, wenn sie schon eingestellt sind.</summary>
        private bool SetR8500Mode(char code)
        {
            pendingWfm = false;
            switch (code)
            {
                case '1': return Set(0x06, CivMode.Lsb, 0x01);
                case '2': return Set(0x06, CivMode.Usb, 0x01);
                case '4': return Set(0x06, CivMode.Fm, 0x01);
                case 'B': return Set(0x06, CivMode.Fm, 0x02);
                case 'D': return Set(0x06, CivMode.Am, 0x01);
                case '3':
                case '5':
                    {
                        byte mode = code == '3' ? CivMode.Cw : CivMode.Am, fil = code == '3' ? (byte)0x01 : (byte)0x02, keep = code == '3' ? (byte)0x02 : (byte)0x03;
                        var cur = ReadModeRaw();
                        if (cur != null && cur.Length >= 2 && cur[0] == mode && cur[1] == keep) fil = keep;
                        return Set(0x06, mode, fil);
                    }
                case 'W':
                    if (Set(0x06, CivMode.Wfm, 0x01)) return true;
                    pendingWfm = true; // unter 30 MHz abgelehnt: mit der nächsten Frequenz noch einmal
                    return false;
                default: return false;
            }
        }

        /// <summary>FIL: 1 = schmal, 2 = normal, 3 = breit (nur AM). In SSB und WFM gibt es keine Wahl.</summary>
        private string ReadR8500Filter()
        {
            var m = ReadModeRaw();
            if (m == null) return null;
            if (m.Length < 2) return "?;";
            if (m[0] == CivMode.Am) return m[1] >= 1 && m[1] <= 3 ? "FL0" + m[1] + ";" : "?;";
            if (m[0] == CivMode.Cw || m[0] == CivMode.Fm) return m[1] == 0x02 ? "FL01;" : "FL02;";
            return "?;";
        }

        private bool SetR8500Filter(char f)
        {
            var m = ReadModeRaw();
            if (m == null || m.Length < 2 || f < '1' || f > '3') return false;
            if (m[0] == CivMode.Am) return Set(0x06, m[0], (byte)(f - '0'));
            if ((m[0] == CivMode.Cw || m[0] == CivMode.Fm) && f != '3') return Set(0x06, m[0], f == '1' ? (byte)0x02 : (byte)0x01);
            return false;
        }

        /// <summary>Kanal der eingestellten Bank aufrufen (08). Es wird nichts gespeichert.</summary>
        private Result SelectR8500Channel(int ch)
        {
            byte[] data;
            var r = Exchange(Cat(new byte[] { 0x08 }, Bcd.ToBcd(ch, 2)), false, out data);
            if (r == Result.Ok)
            {
                string bank;
                memoryMode = true; memoryChannel = ch.ToString("D3");
                MemoryKey = known.TryGetValue("BK0", out bank) ? int.Parse(bank, CultureInfo.InvariantCulture).ToString("00") + "-" + ch.ToString("00") : null;
            }
            return r;
        }

        /// <summary>▲/▼: nächster belegter Kanal der Bank (00–39), leere werden übersprungen. Ist die Bank leer, bleibt die bisherige Frequenz.</summary>
        private bool StepR8500Channel(int dir)
        {
            const int n = IcomBackup.R8500Channels;
            int start = int.Parse(memoryChannel, CultureInfo.InvariantCulture);
            long before = memoryMode ? -1 : lastHz;
            for (int i = memoryMode ? 1 : 0, k = 0; k < n; i++, k++)
            {
                int ch = ((start + dir * i) % n + n) % n;
                var r = SelectR8500Channel(ch);
                if (r == Result.Ng) continue; // Bank mit weniger Kanälen
                if (r != Result.Ok) return false;
                long hz = ReadR8500Frequency();
                if (hz > 0) return true;
                if (hz < 0) return false;
            }
            memoryMode = false;
            if (before > 0) Set(Cat(new byte[] { 0x05 }, Bcd.FrequencyToBcd(before)));
            return false;
        }
    }
}
