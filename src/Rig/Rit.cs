using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// RIT bzw. Clarifier beim Empfang, nur gelesen: Dann empfängt das Gerät neben der angezeigten Frequenz, und die Frequenzkontrolle würde
    /// falsch messen. FT-991A und TS-590S: aus der IF-Antwort. Icom: 21 01 (ein/aus) und 21 00 (Ablage), siehe CI-V-Handbuch IC-705, S. 25.
    /// // ungeprüft am Gerät
    /// </summary>
    public static class Rit
    {
        /// <summary>Zwischensprache der Brücken: „ZT;“ → „ZT“ + 0/1 + Vorzeichen + 4 Ziffern.</summary>
        public const string Command = "ZT";

        public static string Answer(bool on, int hz) { return Command + (on ? "1" : "0") + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000", CultureInfo.InvariantCulture) + ";"; }

        /// <summary>Wirksame Ablage in Hz, 0 = aus; null = das Gerät gibt keine Auskunft.</summary>
        public static int? Parse(string answer)
        {
            var m = answer == null ? null : Regex.Match(answer, @"^ZT([01])([+-]\d{4});$");
            return m == null || !m.Success ? (int?)null : m.Groups[1].Value == "0" ? 0 : int.Parse(m.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        public static int? Read(RigProfile rig, Ft991a radio)
        {
            if (rig.Protocol != RigProtocol.YaesuCat) return Parse(radio.QueryFast(Command + ";", Command));
            var m = Regex.Match(radio.QueryFast("IF;", "IF") ?? "", @"^IF\d{3}\d{9,10}([+-]\d{4})([01])[01]");
            return !m.Success ? (int?)null : m.Groups[2].Value == "0" ? 0 : int.Parse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }
    }
}
