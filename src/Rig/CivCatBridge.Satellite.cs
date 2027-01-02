using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Sendeweg für Satelliten am IC-7110 und IC-705 (Auftrag DG1MLK 2027-01-02): Der gewählte VFO empfängt, der andere bekommt Frequenz, Betriebsart und
    /// CTCSS des Sendewegs, dazu Split. Einzige Stelle, an der das Programm Split einschaltet; der alte Stand des anderen VFO kommt danach zurück.
    /// CI-V laut Reference Guide IC-7110 S. 19, 20, 32 und IC-705: 25 01 und 26 01 = Frequenz und Betriebsart des nicht gewählten VFO, 0F 01 = Split ein.
    /// Zwischensprache: „ZG1“ + Betriebsart (1 LSB, 2 USB, 4 FM) + CTCSS (4 Ziffern, Zehntel Hertz, 0000 = aus) + Hz (9) = einschalten, Antwort „ZG1“ + alter Stand;
    /// „ZG0“ + alter Stand = zurück; „ZGF“ + Hz = Sendefrequenz; „ZGT“ + CTCSS = Ton; „ZGD0/1“ = Datenmodus des Sendewegs. Antwort jeweils mit „;“, „?;“ = ging nicht.
    /// // ungeprüft am Gerät
    /// </summary>
    public sealed partial class CivCatBridge
    {
        internal const string SatCommand = "ZG";

        private string HandleSatellite(string c)
        {
            if (!profile.HasSplitVfo || c.Length < 4) return "?;";
            string head = c.Substring(0, 3), rest = c.Substring(3);
            bool good = TxGuard.WithSplitWrite(() =>
            {
                switch (head)
                {
                    case "ZG1":
                        {
                            int tone; long hz;
                            return rest.Length == 14 && int.TryParse(rest.Substring(1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out tone)
                                && long.TryParse(rest.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out hz) && (rest = ArmSatellite(rest[0], tone, hz)) != null;
                        }
                    case "ZG0": return ReleaseSatellite(rest);
                    case "ZGF": { long hz; return rest.Length == 9 && long.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out hz) && SetOther(hz); }
                    case "ZGT": { int tone; rest = ""; return int.TryParse(c.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out tone) && OnOther(OwnVfo(), () => SetTone(tone)); }
                    case "ZGD":
                        {
                            var m = QueryTwice(0x26, 0x01);
                            return m != null && m.Length >= 3 && (m[1] != 0) == (rest == "1") || m != null && m.Length >= 3 && SetTwice(0x26, 0x01, m[0], rest == "1" ? (byte)1 : (byte)0, m[2]);
                        }
                    default: return false;
                }
            });
            return good ? head + (head == "ZG1" ? rest : "") + ";" : "?;";
        }

        /// <summary>Frequenz des nicht gewählten VFO setzen und zurücklesen.</summary>
        private bool SetOther(long hz)
        {
            if (!SetTwice(Cat(new byte[] { 0x25, 0x01 }, Bcd.FrequencyToBcd(hz)))) return false;
            var d = QueryTwice(0x25, 0x01);
            return d != null && d.Length >= 5 && Bcd.BcdToFrequency(d, 0, 5) == hz;
        }

        /// <summary>0 = VFO A ist gewählt, 1 = VFO B. Melden kann das Gerät es nicht: A wählen und nachsehen, ob sich die Frequenz ändert.</summary>
        private byte OwnVfo()
        {
            if (ownVfo != null) return ownVfo.Value;
            long here = ReadFrequency();
            var d = QueryTwice(0x25, 0x01);
            long other = d != null && d.Length >= 5 ? Bcd.BcdToFrequency(d, 0, 5) : -1;
            if (here < 0 || other < 0 || !SetTwice(0x07, 0x00)) throw new ArgumentOutOfRangeException();
            bool wasB = here != other && ReadFrequency() == other;
            if (wasB) SetTwice(0x07, 0x01);
            ownVfo = wasB ? (byte)1 : (byte)0;
            return ownVfo.Value;
        }
        /// <summary>Nur gültig, solange der Sendeweg eingerichtet ist.</summary>
        private byte? ownVfo;

        /// <summary>Kurz den anderen VFO wählen, dort etwas einstellen und zurück. Scheitert der Rückweg, scheitert alles.</summary>
        private bool OnOther(byte own, Func<bool> work)
        {
            bool done = false;
            try { done = SetTwice(0x07, (byte)(1 - own)) && work(); }
            finally { done &= SetTwice(0x07, own); }
            return done;
        }

        private bool SetTone(int tone)
        {
            return tone == 0 ? SetTwice(0x16, 0x5D, 0x00) : SetTwice(Cat(new byte[] { 0x1B, 0x00 }, Bcd.ToBcd(tone, 3))) && SetTwice(0x16, 0x5D, 0x01);
        }

        /// <summary>Ergebnis: alter Stand als Hex (gewählter VFO, Frequenz 5, Betriebsart 3, Tonart 1, Ton 3, Ablage 1), null = nicht eingerichtet und alles zurückgestellt, mit „!“ davor = nicht eingerichtet und noch zurückzustellen.</summary>
        private string ArmSatellite(char mode, int tone, long hz)
        {
            ownVfo = null;
            byte own = OwnVfo();
            byte[] hzWas = QueryTwice(0x25, 0x01), modeWas = QueryTwice(0x26, 0x01), split = QueryTwice(0x0F);
            byte civ; bool data;
            if (hzWas == null || hzWas.Length < 5 || modeWas == null || modeWas.Length < 3 || split == null || split.Length < 1 || !CivMode.ToCiv(mode, out civ, out data) || data) return null;
            byte[] kind = null, freq = null, shift = null;
            // Erst vollständig lesen: Was sich nicht zurückstellen lässt, wird nicht verändert
            if (!OnOther(own, () => (kind = QueryTwice(0x16, 0x5D)) is { Length: >= 1 } && (freq = QueryTwice(0x1B, 0x00)) is { Length: >= 3 } && (shift = QueryTwice(0x0F)) is { Length: >= 1 })) return null;
            string was = IcomBackup.ToHex(new[] { own }.Concat(hzWas.Take(5)).Concat(modeWas.Take(3)).Concat(kind.Take(1)).Concat(freq.Take(3)).Concat(shift.Take(1)).ToArray());
            bool ready = SetTwice(0x26, 0x01, civ, 0x00, 0x01) && SetOther(hz)
                && OnOther(own, () => (shift[0] != 0x11 && shift[0] != 0x12 || SetTwice(0x0F, 0x10)) && SetTone(mode == '4' ? tone : 0))
                && SetTwice(0x0F, 0x01);
            if (ready)
            {
                // Die Betriebsart und die wirkliche Sendefrequenz müssen stimmen, nicht nur die Quittungen
                byte[] on = QueryTwice(0x0F), now = QueryTwice(0x26, 0x01), sends = QueryTwice(0x1C, 0x03);
                ready = on != null && on.Length >= 1 && on[0] == 0x01 && now != null && now.Length >= 2 && now[0] == civ && now[1] == 0x00
                    && (sends == null || sends.Length >= 5 && Bcd.BcdToFrequency(sends, 0, 5) == hz);
            }
            if (ready) return was;
            return ReleaseSatellite(was) ? null : "!" + was;
        }

        /// <summary>Split aus, anderer VFO wie vorher. Jeder Schritt wird versucht, auch wenn einer davor scheitert; Split zuerst.</summary>
        private bool ReleaseSatellite(string was)
        {
            byte[] w;
            try { w = Convert.FromHexString(was); } catch (FormatException) { return false; }
            if (w.Length != 14 || w[0] > 1) return false;
            bool done = SetTwice(0x0F, 0x00);
            done &= OnOther(w[0], () => SetTwice(0x1B, 0x00, w[10], w[11], w[12]) & SetTwice(0x16, 0x5D, w[9]));
            done &= SetTwice(0x26, 0x01, w[6], w[7], w[8] is >= 1 and <= 3 ? w[8] : (byte)0x01);
            done &= SetTwice(Cat(new byte[] { 0x25, 0x01 }, w.Skip(1).Take(5).ToArray()));
            if (w[13] == 0x11 || w[13] == 0x12) done &= OnOther(w[0], () => SetTwice(0x0F, w[13]));
            var now = QueryTwice(0x0F);
            ownVfo = null;
            return done && now != null && now.Length >= 1 && now[0] != 0x01;
        }
    }
}
