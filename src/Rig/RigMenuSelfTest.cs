using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Selbsttest der Menülisten: jedes Gerät hat eine Liste oder eine Begründung, alle Angaben sind lesbar, Rohwerte ergeben den richtigen Klartext.</summary>
    public static class RigMenuSelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  Menülisten FEHLER: " + what); }
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            string lang = L.Code;
            try
            {
                L.Set("de");
                Lists();
                Values();
                Rows();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Menülisten FEHLER: " + ex); }
            finally { L.Set(lang); }
            o.WriteLine("Menülisten: " + string.Join(", ", RigProfiles.All.Where(r => r.Menus.Count > 0).Select(r => r.Id + " " + r.Menus.Count)) + " " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Lists()
        {
            var kinds = new HashSet<string> { "wahl", "zahl", "prozent", "skala100", "text", "zeichen", "roh", "datum", "zeit", "utc", "farbe", "kanten", "position", "hpflpf", "tbw", "split", "civadr", "alarm" };
            foreach (var rig in RigProfiles.All)
            {
                if (rig.Protocol == RigProtocol.YaesuCat) continue; // FT-991A: MenuData
                // Regel für neue Geräte: Menüliste (src\Data\menues\<Id>.txt) oder Begründung, warum es keine gibt
                Check((rig.Menus.Count > 0) != (rig.MenusUnavailableText != null), rig.Id + ": weder Menüliste noch Begründung (oder beides)");
                int last = rig.Protocol == RigProtocol.KenwoodCat ? KenwoodBackup.MenuLast : new IcomBackup(null, (IcomProfile)rig, s => { }).MenuLast;
                foreach (var i in rig.Menus.Items)
                {
                    int n;
                    Check(int.TryParse(i.Key, out n) && n <= last && i.Key.Length == (rig.Protocol == RigProtocol.KenwoodCat ? 3 : 4), rig.Id + " " + i.Key + ": Nummer wird nicht gelesen");
                    Check(i.Name.Trim().Length > 0 && kinds.Contains(i.Kind), rig.Id + " " + i.Key + ": Bezeichnung oder Art");
                    Check((i.Kind == "wahl" || i.Kind == "zahl" || i.Kind == "tbw") == (i.Args.Length > 0), rig.Id + " " + i.Key + ": Angaben");
                    if (i.Kind == "wahl") foreach (var p in i.Args.Split('|')) Check(p.IndexOf('=') > 0 && p.IndexOf('=') < p.Length - 1 && RigMenuCatalog.Text(i, p.Substring(0, p.IndexOf('='))).Length > 0, rig.Id + " " + i.Key + ": " + p);
                    if (i.Kind == "zahl") Check(RigMenuCatalog.Text(i, "05").Length > 0, rig.Id + " " + i.Key + ": Zahl");
                }
            }
        }

        private static void Value(RigProfile rig, string key, string raw, string want)
        {
            string got = RigMenuCatalog.Text(rig.Menus.Find(key), raw);
            Check(got == want, rig.Id + " " + key + " = " + raw + ": „" + got + "“ statt „" + want + "“");
        }

        private static void Values()
        {
            string c = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            var a = RigProfiles.Ic7110; var b = RigProfiles.Ic705; var d = RigProfiles.Ic7300; var k = RigProfiles.Ts590s;
            Value(a, "0128", "01", "USB");
            Value(a, "0001", "0025", "HPF Through, LPF Through");
            Value(b, "0119", "03", "WLAN");
            Value(b, "0019", "30", "100 – 2900 Hz");
            Value(b, "0046", "00500001", "−0" + c + "500 MHz");
            Value(b, "0116", "0128", "50 %");
            Value(b, "0165", "20261229", "2026-12-29");
            Value(b, "0170", "010000", "+01:00");
            Value(b, "0188", "0003000000600100", "0" + c + "030 – 1" + c + "600 MHz");
            Value(b, "0277", "10", "HOLD");
            Value(b, "0297", "5445535420", "„TEST“");
            Value(b, "0286", "4808123001" + "001134567001" + "00520000", "48°08.123' N  011°34.567' E  520" + c + "0 m");
            Value(d, "0002", "00", "-5"); Value(d, "0002", "10", "+5");
            Value(d, "0067", "03", "USB");
            Value(d, "0014", "21", "200 – 2800 Hz");
            Value(d, "0112", "000300006001", "0" + c + "030 – 1" + c + "600 MHz");
            Value(d, "0161", "30", "1:1:3" + c + "0");
            Value(d, "0202", "09", ""); // Handbuch widersprüchlich
            Value(k, "063", "1", "USB"); Value(k, "061", "5", "115200");
            Value(k, "034", "08", "700 Hz"); Value(k, "036", "0", "AUTO"); Value(k, "036", "01", "2" + c + "5");
            Value(k, "079", "255", "OFF"); Value(k, "087", "HELLO", "„HELLO“");
            Value(k, "047", "1", ""); // Zuordnung nicht belegt
            Value(d, "0067", "99", ""); Value(d, "0060", "XY", ""); Value(d, "0060", "0999", ""); // nichts raten
        }

        private static void Rows()
        {
            var row = RigDataView.MenuRow(RigProfiles.Ic7110, "0128", "01");
            Check(row.Length == 5 && row[1].EndsWith("MOD Input") && row[2] == "DATA MOD" && row[3] == "USB" && row[4] == "01", "Menüzeile");
            Check(RigDataView.MenuRow(RigProfiles.Ic7110, "0439", "01")[2] == "(im Handbuch nicht genannt)", "unbekannte Nummer");
            Check(RigDataView.Matches(string.Join(" ", row), "mod usb") && !RigDataView.Matches(string.Join(" ", row), "mod lan"), "Suche");
        }
    }
}
