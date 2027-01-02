using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Übersetzung für den IC-910H (2 m, 70 cm, mit UX-910 auch 23 cm). Befehle nach der Tabelle im Instruction Manual, Seite 78/79.
    /// ACHTUNG: Die Unterbefehle von 1A bedeuten hier etwas anderes als bei neueren Icoms (03 = VOX-Verzögerung, 05 = Abschwächer-Pegel,
    /// 06 = RIT, 07 = Satellitenmodus). Datenmodus, Filterbreite und Menüs der anderen Geräte dürfen deshalb nie hierher gelangen.
    /// Lesen nennt das Handbuch nur für 02–04, 0C, 15, 19, 1A 00 und 1C 00, bei Pegeln, Funktionen und Split/DUP steht nur „Set“. Abgefragt wird
    /// trotzdem (ohne Daten, ändert nichts). Lehnt das Gerät ab, gilt der zuletzt von hier gesetzte Wert, vorher „?;“ (Anzeige „–“).
    /// ungeprüft am Gerät (alles in dieser Datei)
    /// </summary>
    public sealed partial class CivCatBridge
    {
        /// <summary>Kanäle je Band: 1–99, 100–105 = Suchlaufgrenzen 1A–3b, 106 = Anrufkanal.</summary>
        private const int Ic910Channels = 99, Ic910LastChannel = 106;

        /// <summary>Funktionen, deren Abfrage das Gerät nicht beantwortet, und solche, die es schon beantwortet hat.</summary>
        private readonly HashSet<string> notReadable = new HashSet<string>(), readable = new HashSet<string>();
        private readonly Dictionary<string, int> silent = new Dictionary<string, int>();
        /// <summary>Code für FM: laut Handbuch 04, bei allen anderen Icoms 05. Es gilt, was das Gerät annimmt oder meldet.</summary>
        private byte fm910 = 0x04;
        /// <summary>Zuletzt eingestellte Betriebsart und die davor: Wechselt die folgende Frequenz das Band, gehört sie dorthin.</summary>
        private byte? newMode, oldMode;
        /// <summary>Das Gerät hat den Sendebefehl 1C schon einmal angenommen. Ältere Ausführungen kennen ihn nach ihrem Handbuch nicht.</summary>
        private bool keyKnown;

        private string HandleIc910(string c)
        {
            byte? mode = newMode, before = oldMode;
            newMode = oldMode = null; // gilt nur für die unmittelbar folgende Frequenz
            switch (c)
            {
                case "ID": { var d = QueryTwice(0x19, 0x00); return d != null && d.Length >= 1 ? "ID" + d[0].ToString("X2") + ";" : null; }
                case "AI": return "AI0;";
                case "AI0": case "AI1": return null;
                case "FA": { long hz = ReadFrequency(); return hz >= 0 ? "FA" + hz.ToString("D9") + ";" : null; }
                case "MD0": { char m = ReadIc910Mode(); return m != '\0' ? "MD0" + m + ";" : null; }
                case "IF":
                    {
                        long hz = ReadFrequency();
                        if (hz < 0) return null;
                        char m = ReadIc910Mode();
                        return "IF" + memoryChannel + hz.ToString("D9") + "+000000" + (m == '\0' ? '0' : m) + (memoryMode ? "1" : "0") + "0000;";
                    }
                case "BY": return ReadSquelch();
                case "SM0": return Meter("SM0", 0x02, IcomMeter.SRaw); // Skala wie IC-7300 angenommen, im Handbuch nicht angegeben
                case "TX":
                    {
                        byte[] d;
                        var r = QueryTwice(new byte[] { 0x1C, 0x00 }, out d);
                        if (r == Result.Ng && !keyKnown) return "TX0;"; // kennt 1C nicht: Von hier wurde auch nicht getastet
                        if (r == Result.Data) keyKnown = true;
                        return r == Result.Data && d.Length >= 1 ? (d[0] != 0x00 ? "TX1;" : "TX0;") : null;
                    }
                case "TX1":
                    {
                        byte[] d;
                        var r = Exchange(new byte[] { 0x1C, 0x00, 0x01 }, false, out d);
                        if (r == Result.Ok || r == Result.NoAnswer) keyKnown = true; // ohne Antwort kann es trotzdem senden
                        return r == Result.Ok ? null : "?;";
                    }
                case "TX0": return Set(0x1C, 0x00, 0x00) ? null : "?;";
                case "MA": if (!Set(0x07)) return "?;"; memoryMode = false; return null;
                case "CH0": case "CH1":
                    {
                        int ch = int.Parse(memoryChannel, CultureInfo.InvariantCulture);
                        if (memoryMode) ch += c == "CH0" ? 1 : -1;
                        return SelectMemory(ch > Ic910Channels ? 1 : ch < 1 ? Ic910Channels : ch) ? null : "?;";
                    }
                case TxShift.Command: return ReadIc910Shift();
                // Was eingeschaltet war, ist nicht sicher bekannt: beides ausschalten
                case TxShift.Command + "0": return Set(0x0F, 0x00) & Set(0x0F, 0x10) ? null : "?;";
            }
            if (c.StartsWith("FA") && (c.Length == 11 || c.Length == 12))
            {
                long hz;
                if (!long.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out hz) || !profile.InRxRange(hz)) return "?;";
                return SetIc910Frequency(hz, mode, before) ? null : "?;";
            }
            if (c.StartsWith("MD0") && c.Length == 4) return SetIc910Mode(c[3]) ? null : "?;";
            if (c.StartsWith("MC") && c.Length == 5)
            {
                int ch;
                return int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out ch) && ch >= 1 && ch <= Ic910LastChannel && SelectMemory(ch) ? null : "?;";
            }
            var f = Ic910Funcs.FirstOrDefault(x => c.StartsWith(x.Prefix, StringComparison.Ordinal));
            if (f == null) return "?;"; // gibt es am Gerät nicht: ohne Busverkehr
            return c.Length == f.Prefix.Length ? ReadIc910Func(f) : SetIc910Func(f, c.Substring(f.Prefix.Length)) ? null : "?;";
        }

        // ------------------------------------------------------------ Frequenz und Betriebsart

        private static int Ic910Band(long hz) { return hz < 300000000 ? 0 : hz < 1000000000 ? 1 : 2; }

        /// <summary>
        /// Frequenz im Hauptband (MAIN) setzen. Haupt- und Nebenband liegen immer auf verschiedenen Bändern; eine Frequenz des Nebenbands nimmt das
        /// Hauptband nach Berichten von Nutzern nicht an. Dann beide tauschen (07 B0, am Gerät die Taste M/S) und nachsehen, ob das Band jetzt stimmt,
        /// sonst zurücktauschen. Nie beim Senden.
        /// </summary>
        private bool SetIc910Frequency(long hz, byte? mode, byte? before)
        {
            var set = Cat(new byte[] { 0x05 }, Bcd.FrequencyToBcd(hz));
            long now = ReadFrequency();
            if (now < 0 || Ic910Band(now) == Ic910Band(hz))
            {
                if (!SetTwice(set)) return false;
                lastHz = hz;
                return true;
            }
            if (SetTwice(set) && ReadFrequency() == hz) return mode == null || Set(0x06, mode.Value) && SetTwice(set);
            byte[] tx;
            var r = QueryTwice(new byte[] { 0x1C, 0x00 }, out tx);
            if (r == Result.NoAnswer || r == Result.Data && (tx.Length < 1 || tx[0] != 0x00)) return false;
            if (mode != null && before != null && before != mode) Set(0x06, before.Value); // das bisherige Band behält seine Betriebsart
            if (!Set(0x07, 0xB0)) return false;
            if (Ic910Band(ReadFrequency()) != Ic910Band(hz)) { Set(0x07, 0xB0); ReadFrequency(); return false; }
            if (mode != null && !Set(0x06, mode.Value) || !SetTwice(set)) return false;
            lastHz = hz;
            return true;
        }

        /// <summary>CI-V-Betriebsart des IC-910H → interner Modecode; '\0' = unbekannt.</summary>
        private char ReadIc910Mode()
        {
            var m = ReadModeRaw();
            if (m == null) return '\0';
            if (m[0] == 0x04 || m[0] == 0x05) { fm910 = m[0]; return '4'; }
            return m[0] == CivMode.Lsb ? '1' : m[0] == CivMode.Usb ? '2' : m[0] == CivMode.Cw ? '3' : '\0';
        }

        /// <summary>06 mit nur einem Byte: Einen Filter nennt das Handbuch nicht.</summary>
        private bool SetIc910Mode(char code)
        {
            var cur = ReadModeRaw();
            byte mode;
            switch (code)
            {
                case '1': mode = CivMode.Lsb; break;
                case '2': mode = CivMode.Usb; break;
                case '3': mode = CivMode.Cw; break;
                case '4':
                    if (cur != null && (cur[0] == 0x04 || cur[0] == 0x05)) fm910 = cur[0];
                    mode = fm910;
                    break;
                default: return false;
            }
            if (!SetTwice(0x06, mode))
            {
                if (code != '4' || !SetTwice(0x06, mode = (byte)(mode == 0x04 ? 0x05 : 0x04))) return false;
                fm910 = mode;
            }
            newMode = mode; oldMode = cur != null ? cur[0] : (byte?)null;
            return true;
        }

        /// <summary>
        /// Split und Ablage (0F). Laut Handbuch nur setzbar: Lehnt das Gerät die Abfrage ab, ist der Zustand unbekannt, nie „aus“ (er lässt sich
        /// jederzeit am Gerät ändern).
        /// </summary>
        private string ReadIc910Shift()
        {
            byte[] d;
            var r = QueryTwice(new byte[] { 0x0F }, out d);
            if (r == Result.Ng) return TxShift.Answer(TxShift.Kind.NotReported, -1);
            byte s = r == Result.Data && d.Length >= 1 ? d[0] : (byte)0xFF;
            if (s == 0x00 || s == 0x10) return TxShift.Answer(TxShift.Kind.None, -1);
            if (s == 0x01) return TxShift.Answer(TxShift.Kind.Split, -1); // die Sendefrequenz nennt das Gerät nicht
            if (s != 0x11 && s != 0x12) return TxShift.Answer(TxShift.Kind.Unknown, -1);
            var o = QueryTwice(0x0C);
            long shown = ReadFrequency(), offset = o != null && o.Length >= 3 ? Bcd.BcdToFrequency(o, 0, 3) * 100 : -1; // Format wie bei den übrigen Icoms angenommen
            return TxShift.Answer(s == 0x11 ? TxShift.Kind.Minus : TxShift.Kind.Plus, shown > 0 && offset >= 0 ? shown + (s == 0x11 ? -offset : offset) : -1);
        }

        // ------------------------------------------------------------ Pegel und Funktionen

        private sealed class Ic910Func
        {
            public string Prefix;
            public byte[] Command;
            /// <summary>Daten vom Gerät → Zwischensprache und zurück; null = ungültig.</summary>
            public Func<CivCatBridge, byte[], string> Decode;
            public Func<CivCatBridge, string, byte[]> Encode;
        }

        private static Ic910Func Level910(string prefix, byte sub, Func<CivCatBridge, int, string> text = null, Func<CivCatBridge, string, int> value = null)
        {
            return new Ic910Func
            {
                Prefix = prefix, Command = new byte[] { 0x14, sub },
                Decode = (b, d) => { int v = d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; return v < 0 || v > 255 ? null : text != null ? text(b, v) : v.ToString("000", CultureInfo.InvariantCulture); },
                Encode = (b, s) =>
                {
                    int v;
                    if (value != null) v = value(b, s);
                    else if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v)) v = -1;
                    return v >= 0 && v <= 255 ? Bcd.ToBcd(v, 2) : null;
                }
            };
        }

        private static Ic910Func Switch910(string prefix, byte[] command, string off, string on, byte onValue = 0x01)
        {
            return new Ic910Func
            {
                Prefix = prefix, Command = command,
                Decode = (b, d) => d.Length >= 1 ? (d[0] == 0x00 ? off : on) : null,
                Encode = (b, s) => s == off ? new byte[] { 0x00 } : s == on ? new[] { onValue } : null
            };
        }

        private static readonly Ic910Func[] Ic910Funcs =
        {
            Level910("AG0", 0x01), Level910("RG0", 0x02), Level910("SQ0", 0x03), Level910("RL0", 0x06), Level910("MG", 0x0B), Level910("PL", 0x0E),
            // IF-Shift 0128 = Mitte; an den Anschlägen sind ±1200 Hz angenommen (technische Daten: mehr als ±1,2 kHz)
            Level910("IS0", 0x04,
                (b, v) => { int hz = (int)Math.Round((v - 128) * 1200 / 127.0 / 20) * 20; return (hz < 0 ? "-" : "+") + Math.Min(1200, Math.Abs(hz)).ToString("0000", CultureInfo.InvariantCulture); },
                (b, s) => { int hz; return int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out hz) ? 128 + (int)Math.Round(Math.Max(-1200, Math.Min(1200, hz)) * 127 / 1200.0) : -1; }),
            // Leistung: Anteil der Höchstleistung des Bands, wie bei den übrigen Icoms. Das Gerät nennt keine Watt
            Level910("PC", 0x0A,
                (b, v) => ((int)Math.Round(v * b.MaxPower(true) / 255.0)).ToString("000", CultureInfo.InvariantCulture),
                (b, s) => { int w; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out w) && w <= b.profile.MaxPowerWatts ? Math.Min(255, (int)Math.Round(w * 255.0 / b.MaxPower(true))) : -1; }),
            Switch910("PA0", new byte[] { 0x16, 0x02 }, "0", "1"),
            Switch910("GT0", new byte[] { 0x16, 0x12 }, "3", "1"),          // 0 = langsam, 1 = schnell
            Switch910("NB0", new byte[] { 0x16, 0x22 }, "0", "1"),
            Switch910("NR0", new byte[] { 0x16, 0x40 }, "0", "1"),          // 1–15 = ein
            Switch910("BC0", new byte[] { 0x16, 0x41 }, "0", "1"),
            Switch910("PR0", new byte[] { 0x16, 0x44 }, "0", "1"),          // Sprachkompressor
            Switch910("VX", new byte[] { 0x16, 0x46 }, "0", "1"),           // ein nur mit Rufzeichen, siehe TxGuard
            Switch910("AF0", new byte[] { 0x16, 0x4A }, "0", "1"),          // AFC
            Switch910("RA0", new byte[] { 0x11 }, "0", "1", 0x10)           // 10, 20 und 30 heißen alle nur „ein“; die Stärke steht am Gerät
        };

        private string ReadIc910Func(Ic910Func f)
        {
            string v;
            if (!notReadable.Contains(f.Prefix))
            {
                byte[] d;
                var r = Exchange(f.Command, true, out d);
                if (r == Result.Data && (v = f.Decode(this, d)) != null)
                {
                    readable.Add(f.Prefix);
                    return f.Prefix + (known[f.Prefix] = v) + ";";
                }
                // Hat das Gerät die Abfrage schon einmal beantwortet, war es nur ein Aussetzer
                if (readable.Contains(f.Prefix)) return null;
                if (r == Result.NoAnswer && ReadFrequency() < 0) return null; // das Gerät schweigt ganz, nicht nur hier
                int n;
                silent.TryGetValue(f.Prefix, out n);
                silent[f.Prefix] = ++n;
                if (r != Result.NoAnswer || n >= 3) notReadable.Add(f.Prefix);
            }
            return known.TryGetValue(f.Prefix, out v) ? f.Prefix + v + ";" : "?;";
        }

        private bool SetIc910Func(Ic910Func f, string s)
        {
            var data = f.Encode(this, s);
            if (data == null || !Set(Cat(f.Command, data))) return false;
            known[f.Prefix] = f.Decode(this, data);
            return true;
        }
    }
}
