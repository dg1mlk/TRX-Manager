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
                Help();
                Groups();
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
            Check(row.Length == 7 && row[1] == "DATA MOD" && row[2].Contains("FT8") && row[3] == "USB" && row[4] == "USB" && row[5].EndsWith("MOD Input") && row[6] == "01", "Menüzeile");
            Check(RigDataView.MenuRow(RigProfiles.Ic7110, "0439", "01")[1] == "(im Handbuch nicht genannt)", "unbekannte Nummer");
            Check(RigDataView.MenuRow(RigProfiles.Ic7110, "0439", "01")[4] == "nicht belegt", "Werkseinstellung einer unbekannten Nummer");
            Check(RigDataView.Matches(string.Join(" ", row), "mod usb") && !RigDataView.Matches(string.Join(" ", row), "mod drucker"), "Suche");
        }

        /// <summary>Beschreibungen und Werkseinstellungen (src\Data\menues\&lt;Id&gt;.hilfe.txt): vollständig, kurz und zur Menüliste passend.</summary>
        private static void Help()
        {
            foreach (var rig in RigProfiles.All.Where(r => r.Menus.Count > 0))
            {
                var help = RigMenuHelp.For(rig.Id);
                foreach (var k in help.Keys) Check(rig.Menus.Find(k) != null, rig.Id + " " + k + ": Beschreibung ohne Menüpunkt");
                foreach (var i in rig.Menus.Items)
                {
                    // Regel für neue Geräte: zu jedem Menüpunkt eine Beschreibung; ein unbekannter Werkswert bleibt leer
                    if (!help.TryGetValue(i.Key, out var h)) { Check(false, rig.Id + " " + i.Key + ": Beschreibung fehlt"); continue; }
                    foreach (var t in new[] { h.German, h.English }) Check(t.Length > 10 && t.Length <= 170 && t == t.Trim() && t.EndsWith("."), rig.Id + " " + i.Key + ": Beschreibung leer, zu lang oder ohne Punkt");
                    Check(h.Default == h.Default.Trim(), rig.Id + " " + i.Key + ": Werkseinstellung mit Leerzeichen");
                    if (i.Kind == "wahl") Check(h.Default.Length == 0 || i.Args.Split('|').Any(p => p.Substring(p.IndexOf('=') + 1) == h.Default), rig.Id + " " + i.Key + ": Werkseinstellung „" + h.Default + "“ steht nicht zur Wahl");
                }
            }
            Factory(RigProfiles.Ic7110, "0128", "01", false); Factory(RigProfiles.Ic7110, "0128", "03", true);
            Factory(RigProfiles.Ic7110, "0126", "0128", false); Factory(RigProfiles.Ic7110, "0126", "0140", true);
            Factory(RigProfiles.Ic7110, "0419", "0128", false); // 51 statt 50, kein Unterschied
            Factory(RigProfiles.Ic7110, "0046", "00000000", false); Factory(RigProfiles.Ic7110, "0186", "000000", false); Factory(RigProfiles.Ic7110, "0186", "010000", true);
            Factory(RigProfiles.Ic7110, "0206", "0050000000500100", false); Factory(RigProfiles.Ic7110, "0294", "30", false); Factory(RigProfiles.Ic7110, "0425", "02", false);
            Factory(RigProfiles.Ic7110, "0198", "017201910191", false); Factory(RigProfiles.Ic7110, "0408", "002500", false); Factory(RigProfiles.Ic7110, "0204", "07", false);
            Factory(RigProfiles.Ic7110, "0350", "4150493731312C44535441522A", false); Factory(RigProfiles.Ic7110, "0019", "30", false);
            Factory(RigProfiles.Ic705, "0247", "02", false); Factory(RigProfiles.Ic705, "0119", "03", true); Factory(RigProfiles.Ic705, "0356", "0128", false);
            Factory(RigProfiles.Ic7300, "0032", "00500001", false); Factory(RigProfiles.Ic7300, "0067", "03", true); Factory(RigProfiles.Ic7300, "0002", "05", false);
            Factory(RigProfiles.Ts590s, "034", "10", false); Factory(RigProfiles.Ts590s, "079", "200", false); Factory(RigProfiles.Ts590s, "070", "10", false); Factory(RigProfiles.Ts590s, "057", "10", false);
            Factory(RigProfiles.Ic7110, "0151", "0128", null); Factory(RigProfiles.Ts590s, "001", "1", null); // Werkswert bzw. Wert nicht belegt
            foreach (var rig in RigProfiles.All)
                foreach (var s in rig.MenuSwitches.Where(s => s.Factory != null))
                    Check(RigMenuHelp.For(rig.Id)[MenuSwitch.Item(rig, s.Key).Key].Default == MenuSwitch.Text(rig, s.Key, s.Factory).Replace(',', '.'), rig.Id + " " + s.Key + ": Werkswert im Geräteprofil und in der Beschreibung verschieden");
        }

        /// <summary>Tabs (src\Data\menues\gruppen.txt): jeder Menüpunkt in genau einer Gruppe, Suche über alle Gruppen, Zahlen und Rücksprung.</summary>
        private static void Groups()
        {
            foreach (var rig in RigProfiles.All)
            {
                var groups = RigMenuGroups.For(rig.Id);
                var keys = rig.Protocol == RigProtocol.YaesuCat ? MenuData.Items.Select(i => i[0]).ToArray() : rig.Menus.Items.Select(i => i.Key).ToArray();
                // Regel für neue Geräte: Wer Menüs hat, hat auch Gruppen
                Check((groups.Count > 0) == (keys.Length > 0), rig.Id + ": Gruppen fehlen oder gehören zu keiner Menüliste");
                foreach (var k in keys) { int n = groups.Count(g => g.Contains(k)); Check(groups.Count == 0 || n == 1, rig.Id + " " + k + ": in " + n + " Gruppen statt in einer"); }
                foreach (var g in groups) Check(keys.Any(g.Contains), rig.Id + ": Gruppe „" + g.Name + "“ ist leer");
                Check(groups.Select(g => g.Name).Distinct().Count() == groups.Count, rig.Id + ": Gruppenname doppelt");
            }

            using (var menus = new System.Windows.Forms.DataGridView { AllowUserToAddRows = false })
            using (var memories = new System.Windows.Forms.DataGridView { AllowUserToAddRows = false })
            {
                var view = new RigDataView(RigProfiles.Ts590s, menus, memories);
                Func<string> shown = () => string.Join(",", menus.Rows.Cast<System.Windows.Forms.DataGridViewRow>().Where(r => r.Visible).Select(r => r.Cells[0].Value));
                var data = new BackupData();
                data.Menus["025"] = "0"; data.Menus["060"] = "0"; data.Menus["063"] = "1"; data.Menus["999"] = "0";
                view.Show(data);
                Check(shown() == "025,060,063,999" && !view.Groups.Filtering, "Tab Alle zeigt " + shown());
                view.Groups.Select(1); Check(shown() == "025", "Tab Ton & Filter zeigt " + shown());
                view.Show(data); Check(shown() == "025", "Tab nach neuem Lesen zeigt " + shown());
                view.FilterMenus("modulation"); Check(shown() == "063", "Suche aus einem anderen Tab zeigt " + shown());
                view.FilterMenus(""); Check(shown() == "025", "nach der Suche zeigt der Tab " + shown());
                view.FilterMenus("modulation"); view.Groups.Select(4); view.FilterMenus("");
                Check(shown() == "063", "beim Suchen gewählter Tab zeigt danach " + shown());
                view.Groups.Select(0); Check(shown() == "025,060,063,999", "zurück auf Alle zeigt " + shown());
                view.MenuPanel.Dispose(); view.Groups.Dispose();
            }
        }

        private static void Factory(RigProfile rig, string key, string raw, bool? differs)
        {
            var i = rig.Menus.Find(key);
            string text = RigMenuCatalog.Text(i, raw);
            Check(RigMenuHelp.For(rig.Id)[key].Differs(i, text) == differs, rig.Id + " " + key + ": „" + text + "“ gegen Werkseinstellung „" + RigMenuHelp.For(rig.Id)[key].Default + "“");
        }
    }
}
