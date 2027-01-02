// Kurze Tonangabe je Speicherkanal für die Liste im Live-Betrieb (Wunsch DG1MLK 2027-01-02).
#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// „T 88,5“ = Ton nur beim Senden, „TSQ 88,5“ = Ton beim Senden und als Tonsquelch, „DCS 023“. "" = keiner gespeichert oder nicht lesbar. Nur in FM,
    /// denn nur dort wirkt er.
    /// </summary>
    internal static class ChannelTones
    {
        /// <summary>CTCSS-Nummern 00–41 des TS-590S (PC Control Command Reference, Befehl CN/TN), dazu 42 = 1750 Hz.</summary>
        private static readonly int[] KenwoodTones =
        {
            670, 693, 719, 744, 770, 797, 825, 854, 885, 915, 948, 974, 1000, 1035, 1072, 1109, 1148, 1188, 1230, 1273, 1318, 1365, 1413, 1462, 1514, 1567, 1622, 1679,
            1738, 1799, 1862, 1928, 2035, 2065, 2107, 2181, 2257, 2291, 2336, 2418, 2503, 2541, 17500
        };

        internal static string Of(MemoryEntry m, RigProfile rig)
        {
            if (m.Raw == null || m.Mode == null || !m.Mode.Contains("FM") || m.Mode == "WFM" || m.Mode == "C4FM") return "";
            if (rig.Protocol == RigProtocol.YaesuCat) // der MT-Datensatz nennt nur die Art, nicht die Frequenz
                return MemoryFields.Parse(m.Raw)?.ToneMode switch { '1' => "TSQ", '2' => "T", '3' or '4' => "DCS", _ => "" };
            if (rig.Protocol == RigProtocol.KenwoodCat) return Kenwood(m.Raw);
            return rig is not IcomProfile icom || icom.IsR8500 ? "" : icom.HasMemoryGroups ? Icom(m.Raw, icom) : Ic7300(m.Raw);
        }

        private static string Hz(string kind, int tenths) { return tenths <= 0 ? kind : kind + " " + (tenths / 10.0).ToString(tenths >= 10000 ? "0" : "0.0", CultureInfo.GetCultureInfo("de-DE")); }

        private static string Icom(string raw, IcomProfile rig)
        {
            var c = IcomMemoryCodec.Parse(IcomBackup.FromHex(raw), rig);
            if (c == null) return "";
            // Mit Split steht der Sendeton auf der Sendeseite
            var s = c.Split && c.Rx.Tone == ChannelTone.Off ? c.Tx : c.Rx;
            var p = new List<string>();
            if (s.UsesRepeaterTone) p.Add(Hz("T", s.RepeaterTone));
            if (s.UsesSquelchTone) p.Add(Hz("TSQ", s.SquelchTone));
            if (s.UsesDtcs) p.Add(s.Dtcs < 0 ? "DCS" : "DCS " + s.Dtcs.ToString("000", CultureInfo.InvariantCulture));
            return string.Join(" ", p);
        }

        /// <summary>Datensatz IC-7300: [8] Datenmodus (oberes Halbbyte) und Tonart (unteres), [9–11] Repeaterton, [12–14] Tonsquelch.</summary>
        private static string Ic7300(string raw)
        {
            var d = IcomBackup.FromHex(raw);
            if (d == null || d.Length < 15) return "";
            return (d[8] & 0x0F) switch { 1 => Hz("T", Bcd.FromBcd(d, 9, 3)), 2 => Hz("TSQ", Bcd.FromBcd(d, 12, 3)), _ => "" };
        }

        /// <summary>Datensatz TS-590S: Stelle 13 Tonart (1 Ton, 2 CTCSS, 3 Ton beim Senden und anderer beim Empfang), 14–15 Ton, 16–17 CTCSS.</summary>
        private static string Kenwood(string raw)
        {
            if (raw.Length < 18) return "";
            string t = Hz("T", Tone(raw.Substring(14, 2))), c = Hz("TSQ", Tone(raw.Substring(16, 2)));
            return raw[13] switch { '1' => t, '2' => c, '3' => t + " " + c, _ => "" };
        }

        private static int Tone(string number) { return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < KenwoodTones.Length ? KenwoodTones[n] : 0; }
    }
}
