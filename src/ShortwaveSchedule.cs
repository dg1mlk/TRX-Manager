using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>Eine Rundfunksendung aus dem EiBi-Sendeplan.</summary>
    public sealed class Broadcast
    {
        public double Khz;
        public int StartMin, EndMin;          // Minuten UTC, EndMin 1440 = 24:00
        public string Days = "", Itu = "", Station = "", Languages = "", Target = "", Site = "";
        /// <summary>Sendung enthält diese Sprache (EiBi-Code, z. B. „D“); null = jede.</summary>
        public bool HasLanguage(string code) { return code == null || Languages.Split(',').Any(x => x.Trim() == code); }
        public int Persistence;
        public string StartDate = "", StopDate = ""; // ddmm, nur bei befristeten Sendungen
        /// <summary>Zahlensender oder Kuriosität („The Buzzer“, „The Pip“) statt Rundfunk.</summary>
        public bool IsNumbers;
        /// <summary>Zeitzeichen- und Normalfrequenzsender (StandardStations), nicht aus EiBi.</summary>
        public bool IsStandard;
        /// <summary>Senderstandort, wenn er nicht aus der EiBi-Liste kommt.</summary>
        public TxSite FixedSite;
        /// <summary>Zuletzt gehört laut EiBi („[1026]“ → 10/2026), leer = keine Angabe.</summary>
        public string Heard = "";

        /// <summary>
        /// Betriebsart zum Einstellen: Rundfunk in AM. Zahlensender in USB, das ist bei EiBi die Vorgabe für Sprechfunk außerhalb des Rundfunks
        /// (README, Abschnitt C) und stimmt mit den Angaben von priyom.org zu E07, E11, S06, S11a, V07, Buzzer, Pip und FGKT überein (Stand 29.12.2026).
        /// </summary>
        public string Mode
        {
            get
            {
                if (IsStandard) return "USB"; // 1 kHz unter dem Träger, siehe DialHz
                if (!IsNumbers) return "AM";
                if (Languages.Split(',').Any(x => x.Trim() == "-CW")) return "CW";
                return Days.Trim() == "LSB" ? "LSB" : "USB";
            }
        }

        /// <summary>In den letzten 24 Monaten gehört (oder ohne Angabe)? Gleiche Regel wie auf dg1mlk.de.</summary>
        public bool HeardRecently(DateTime utc)
        {
            var m = Regex.Match(Heard, "^(\\d{2})/(\\d{4})$");
            return !m.Success || (utc.Year - int.Parse(m.Groups[2].Value)) * 12 + utc.Month - int.Parse(m.Groups[1].Value) <= 24;
        }

        /// <summary>Beginnt die Frequenz in kHz so? Mit Punkt oder Komma, wie es in der Liste steht.</summary>
        public bool KhzStartsWith(string text) { return Khz.ToString(CultureInfo.InvariantCulture).StartsWith(text.Replace(',', '.'), StringComparison.Ordinal); }

        public long Hz { get { return (long)Math.Round(Khz * 1000); } }
        /// <summary>Anzeige am Gerät: bei Normalfrequenzsendern unter dem Träger, damit er als Ton zu hören ist.</summary>
        public long DialHz { get { return IsStandard ? Hz - StandardStations.ToneHz : Hz; } }
        public string Key { get { return Khz.ToString(CultureInfo.InvariantCulture) + "|" + StartMin + "|" + Station; } }

        public string TimeText
        {
            get { return Hhmm(StartMin) + "–" + Hhmm(EndMin); }
        }

        public static string Hhmm(int min) { return (min / 60).ToString("00") + ":" + (min % 60).ToString("00"); }

        /// <summary>Rundfunkband (Meterband) zur Frequenz, leer außerhalb der Rundfunkbänder.</summary>
        public string Band { get { return ShortwaveSchedule.BandOf(Khz); } }

        /// <summary>Läuft die Sendung zum angegebenen Zeitpunkt (UTC)?</summary>
        public bool OnAir(DateTime utc)
        {
            int now = utc.Hour * 60 + utc.Minute;
            bool inTime;
            DateTime day = utc.Date;
            if (AroundTheClock) inTime = true;
            else if (StartMin < EndMin) inTime = now >= StartMin && now < EndMin;
            else
            {
                // über Mitternacht: nach Mitternacht zählt der Sendetag vom Vortag
                inTime = now >= StartMin || now < EndMin;
                if (now < EndMin) day = day.AddDays(-1);
            }
            return inTime && ActiveInSeason(utc) && DayMatches(day) && DateMatches(day);
        }

        /// <summary>Sendung läuft rund um die Uhr (0000–2400)?</summary>
        public bool AroundTheClock { get { return StartMin == EndMin || (StartMin == 0 && EndMin >= 1440); } }

        /// <summary>Minuten bis zum Ende der laufenden Sendung (aufgerundet); null, wenn sie nicht läuft oder rund um die Uhr sendet.</summary>
        public int? MinutesLeft(DateTime utc)
        {
            if (AroundTheClock || !OnAir(utc)) return null;
            int now = utc.Hour * 60 + utc.Minute;
            DateTime end = utc.Date.AddMinutes(EndMin);
            if (StartMin > EndMin && now >= StartMin) end = end.AddDays(1); // über Mitternacht
            return (int)Math.Ceiling((end - utc).TotalMinutes);
        }

        /// <summary>Minuten bis zum nächsten Beginn (aufgerundet, höchstens 8 Tage voraus); null, wenn keiner absehbar ist.</summary>
        public int? MinutesUntilStart(DateTime utc)
        {
            if (AroundTheClock) return null;
            for (int d = 0; d <= 8; d++)
            {
                DateTime start = utc.Date.AddDays(d).AddMinutes(StartMin);
                if (start > utc && OnAir(start)) return (int)Math.Ceiling((start - utc).TotalMinutes);
            }
            return null;
        }

        /// <summary>Persistenz 4 = nur im Winter, 5 = nur im Sommer aktiv.</summary>
        public bool ActiveInSeason(DateTime utc)
        {
            bool summer = ShortwaveSchedule.SeasonFor(utc)[0] == 'a';
            return !(Persistence == 4 && summer) && !(Persistence == 5 && !summer);
        }

        /// <summary>Befristete Sendung (Persistenz 6) schon vorbei?</summary>
        public bool Expired(DateTime utc)
        {
            if (Persistence != 6) return false;
            int stop = DayOfYear(StopDate, utc.Year), start = DayOfYear(StartDate, utc.Year);
            if (stop < 0) return false;
            int doy = utc.DayOfYear;
            return start >= 0 && start <= stop ? doy > stop : false;
        }

        /// <summary>Gilt die Tagesangabe für den Sendetag? Unbekannte Angaben (irr, alt, test …) gelten als „möglich“.</summary>
        public bool DayMatches(DateTime day)
        {
            string d = Days.Trim();
            if (d.Length == 0) return true;
            if (d.IndexOf(',') >= 0) return new Broadcast { Days = d.Replace(",", "") }.DayMatches(day); // „Mo,We“ = „MoWe“
            int dow = ((int)day.DayOfWeek + 6) % 7 + 1; // 1 = Montag … 7 = Sonntag
            if (Regex.IsMatch(d, "^[1-7]+$")) return d.IndexOf((char)('0' + dow)) >= 0;
            // „24Dec“ – einzelnes Datum
            var m = Regex.Match(d, "^(\\d{1,2})(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)$");
            if (m.Success) return day.Day == int.Parse(m.Groups[1].Value) && day.Month == MonthIndex(m.Groups[2].Value);
            // „1.Su“ – n-ter Wochentag im Monat
            m = Regex.Match(d, "^([1-5])\\.(Mo|Tu|We|Th|Fr|Sa|Su)$");
            if (m.Success) return dow == DayIndex(m.Groups[2].Value) && (day.Day - 1) / 7 + 1 == int.Parse(m.Groups[1].Value);
            // „Mo-Fr“, „SaSu“, „MoWeFr“
            m = Regex.Match(d, "^(Mo|Tu|We|Th|Fr|Sa|Su)-(Mo|Tu|We|Th|Fr|Sa|Su)$");
            if (m.Success)
            {
                int a = DayIndex(m.Groups[1].Value), b = DayIndex(m.Groups[2].Value);
                return a <= b ? dow >= a && dow <= b : dow >= a || dow <= b;
            }
            if (Regex.IsMatch(d, "^((Mo|Tu|We|Th|Fr|Sa|Su))+$"))
            {
                for (int i = 0; i + 1 < d.Length; i += 2) if (DayIndex(d.Substring(i, 2)) == dow) return true;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Liegt der Tag im Datumsfenster? Bei Rundfunk nur für befristete Sendungen (Persistenz 6), sonst sind die Daten bloß Zusatzangaben.
        /// Bei Zahlensendern immer: Sie wechseln die Frequenz monatlich, EiBi führt je Monat eine Zeile mit Persistenz 1.
        /// </summary>
        public bool DateMatches(DateTime day)
        {
            int start = DayOfYear(StartDate, day.Year), stop = DayOfYear(StopDate, day.Year);
            if ((Persistence != 6 && !IsNumbers) || start < 0 || stop < 0) return true;
            int doy = day.DayOfYear;
            return start <= stop ? doy >= start && doy <= stop : doy >= start || doy <= stop; // Saison über Jahreswechsel
        }

        private static int DayOfYear(string ddmm, int year)
        {
            if (ddmm == null || !Regex.IsMatch(ddmm, "^\\d{4}$")) return -1;
            int dd = int.Parse(ddmm.Substring(0, 2)), mm = int.Parse(ddmm.Substring(2, 2));
            if (mm < 1 || mm > 12 || dd < 1 || dd > DateTime.DaysInMonth(year, mm)) return -1;
            return new DateTime(year, mm, dd).DayOfYear;
        }

        private static int DayIndex(string s) { return Array.IndexOf(new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }, s) + 1; }
        private static int MonthIndex(string s) { return Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, s) + 1; }
    }

    /// <summary>
    /// Deutschsprachige Kurzwellensendungen aus dem EiBi-Sendeplan (eibispace.de, frei nutzbar mit Quellenangabe).
    /// Im Programm liegt ein Stand bei; „Aktualisieren“ lädt den Plan der laufenden Saison und speichert die
    /// deutschsprachigen Einträge in %APPDATA%\TRX-Manager\kw-hoerplan.csv.
    /// </summary>
    public static class ShortwaveSchedule
    {
        public const double MinKhz = 2300, MaxKhz = 30000; // Kurzwelle (ab 120-m-Band)
        private const int MaxDownload = 8 * 1024 * 1024;

        private static readonly (string Name, double From, double To)[] Bands =
        {
            ("120 m", 2300, 2495), ("90 m", 3200, 3400), ("75 m", 3900, 4000), ("60 m", 4750, 5060),
            ("49 m", 5900, 6200), ("41 m", 7200, 7450), ("31 m", 9400, 9900), ("25 m", 11600, 12100),
            ("22 m", 13570, 13870), ("19 m", 15100, 15800), ("16 m", 17480, 17900), ("15 m", 18900, 19020),
            ("13 m", 21450, 21850), ("11 m", 25670, 26100)
        };

        public static string[] BandNames { get { return Bands.Select(b => b.Name).ToArray(); } }

        public static string BandOf(double khz)
        {
            foreach (var b in Bands) if (khz >= b.From && khz <= b.To) return b.Name;
            return "";
        }

        /// <summary>EiBi-Saison: A = Sommer (Ende März bis Ende Oktober), B = Winter. Beispiel: Dezember 2026 → „b26“, Februar 2027 → „b26“.</summary>
        public static string SeasonFor(DateTime utc)
        {
            bool summer = utc > LastSunday(utc.Year, 3).AddHours(1) && utc < LastSunday(utc.Year, 10).AddHours(1);
            int year = utc.Year;
            if (!summer && utc.Month <= 3) year--;
            return (summer ? "a" : "b") + (year % 100).ToString("00");
        }

        private static DateTime LastSunday(int year, int month)
        {
            var d = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(-1);
            return d;
        }

        public static string DownloadUrl(string season) { return "http://www.eibispace.de/dx/sked-" + season + ".csv"; }

        public static string CacheFile
        {
            get { return AppPaths.DataFile("kw-hoerplan.csv"); }
        }

        /// <summary>Sprachauswahl im KW-Hörplan: EiBi-Sprachcode und deutscher Name (Anzeige über L.T).</summary>
        public static readonly string[][] LanguageChoices =
        {
            new[] { "D", "Deutsch" }, new[] { "E", "Englisch" }, new[] { "F", "Französisch" }, new[] { "S", "Spanisch" }, new[] { "I", "Italienisch" },
            new[] { "P", "Portugiesisch" }, new[] { "NL", "Niederländisch" }, new[] { "R", "Russisch" }, new[] { "UI", "Ukrainisch" },
            new[] { "RO", "Rumänisch" }, new[] { "TU", "Türkisch" }, new[] { "A", "Arabisch" }, new[] { "FS", "Persisch" },
            new[] { "M", "Chinesisch" }, new[] { "J", "Japanisch" }, new[] { "K", "Koreanisch" }, new[] { "VN", "Vietnamesisch" },
            new[] { "HI", "Hindi" }, new[] { "IN", "Indonesisch" }, new[] { "HA", "Hausa" }, new[] { "AM", "Amharisch" }
        };

        /// <summary>Standardsprache passend zur Oberfläche (de→D, en→E, fr→F, es→S, it→I).</summary>
        public static string DefaultLanguage()
        {
            switch (L.Code) { case "en": return "E"; case "fr": return "F"; case "es": return "S"; case "it": return "I"; default: return "D"; }
        }

        /// <summary>Kennzeichen in der Kopfzeile: Datei enthält alle Sprachen (ältere Stände nur deutsch).</summary>
        public const string AllLanguagesMark = "alle Sprachen";
        /// <summary>Kennzeichen in der Kopfzeile: Datei enthält auch Buzzer und Pip (ohne Sprache, in älteren Ständen weggelassen).</summary>
        public const string NumbersMark = ", Zahlensender";

        /// <summary>Kurzwellen-Einträge aller Sprachen aus einer EiBi-CSV (Spalten durch „;“ getrennt); ohne reine Zeitzeichen/CW/RTTY („-TS“, „-CW“ …).</summary>
        /// <remarks>DRM-Sendungen (Programmname endet auf „DIGITAL“) werden nicht angezeigt – das FT-991A kann DRM nicht dekodieren.
        /// Mit <paramref name="withDrm"/> = true bleiben sie erhalten (zum Speichern der unveränderten Rohdaten).</remarks>
        public static List<Broadcast> Parse(IEnumerable<string> lines, bool withDrm = false) { return Sorted(Rows(lines, withDrm).Where(b => !b.IsNumbers)); }

        /// <summary>Zahlensender und Kuriositäten aus derselben EiBi-Datei (gleiche Auswahl wie die Seite „Zahlensender“ auf dg1mlk.de), doppelte Zeilen nur einmal.</summary>
        public static List<Broadcast> ParseNumbers(IEnumerable<string> lines)
        {
            return DistinctNumbers(Rows(lines, false)); }

        private static List<Broadcast> DistinctNumbers(IEnumerable<Broadcast> rows)
        {
            return Sorted(rows.Where(b => b.IsNumbers)).GroupBy(b => b.Key + "|" + b.Days + "|" + b.StartDate + "|" + b.StopDate).Select(g => g.First()).ToList();
        }

        /// <summary>Zahlensender am Namen erkennen („E11 Polish Spy Numbers“, „The Buzzer“, „The Pip (Kaplya) Rostov“).</summary>
        public static bool IsNumbersStation(string station) { return Regex.IsMatch(station ?? "", "\\b(Numbers|Buzzer|Pip)\\b"); }

        private static List<Broadcast> Sorted(IEnumerable<Broadcast> rows) { return rows.OrderBy(b => b.StartMin).ThenBy(b => b.Khz).ToList(); }

        private static IEnumerable<Broadcast> Rows(IEnumerable<string> lines, bool withDrm) { return lines.Select(l => Row(l, withDrm)).Where(b => b != null); }

        /// <summary>Eine Zeile der EiBi-Datei; null = keine Sendung oder eine, die der Reiter nicht zeigt.</summary>
        private static Broadcast Row(string raw, bool withDrm)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("kHz", StringComparison.OrdinalIgnoreCase) || raw[0] == '#') return null;
            var c = raw.Split(';');
            if (c.Length < 9) return null;
            double khz;
            if (!double.TryParse(c[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out khz) || khz < MinKhz || khz > MaxKhz) return null;
            bool numbers = IsNumbersStation(c[4]);
            if (!numbers && !c[5].Split(',').Select(x => x.Trim()).Any(x => x.Length > 0 && x[0] != '-')) return null; // Buzzer und Pip haben keine Sprache
            var tm = Regex.Match(c[1].Trim(), "^([0-9]{2})([0-9]{2})-([0-9]{2})([0-9]{2})$");
            if (!tm.Success) return null;
            int s = int.Parse(tm.Groups[1].Value) * 60 + int.Parse(tm.Groups[2].Value);
            int e = int.Parse(tm.Groups[3].Value) * 60 + int.Parse(tm.Groups[4].Value);
            if (s > 1440 || e > 1440) return null;
            int p; int.TryParse(c[8].Trim(), out p);
            if (p % 90 == 8 || (p >= 90 && !numbers)) return null; // inaktiv bzw. Versorgungsfunk
            if (!withDrm && IsDrm(c[4])) return null;
            return new Broadcast
            {
                Khz = khz, StartMin = s, EndMin = e,
                Days = Clean(c[2], 12), Itu = Clean(c[3], 6), Station = Clean(c[4], 60), Languages = Clean(c[5], 20),
                Target = Clean(c[6], 12), Site = Clean(c[7], 20), Persistence = p,
                StartDate = c.Length > 9 ? Clean(c[9], 4) : "", StopDate = c.Length > 10 ? Clean(c[10], 4) : "",
                IsNumbers = numbers, Heard = numbers && c.Length > 10 ? HeardText(c[10]) : ""
            };
        }

        /// <summary>„3110[0924]“ → „09/2024“, ohne Angabe leer.</summary>
        private static string HeardText(string stop)
        {
            var m = Regex.Match(stop ?? "", "\\[(0[1-9]|1[0-2])(\\d{2})\\]");
            return m.Success ? m.Groups[1].Value + "/20" + m.Groups[2].Value : "";
        }

        /// <summary>DRM-Ausstrahlung? EiBi kennzeichnet sie mit „DIGITAL“ am Ende des Programmnamens, teils ohne Leerzeichen („China Radio Int.DIGITAL“).</summary>
        public static bool IsDrm(string station)
        {
            string s = Clean(station, 200);
            return s.EndsWith("DIGITAL", StringComparison.Ordinal);
        }

        private static string Clean(string s, int max)
        {
            s = Regex.Replace(s ?? "", "[\\x00-\\x1F]", "").Trim();
            int br = s.IndexOf('['); // „[0826]“ = zuletzt gehört – nicht anzeigen
            if (br >= 0) s = s.Substring(0, br).Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        /// <summary>Plan laden: gespeicherter Stand aus dem Internet, sonst der im Programm enthaltene.</summary>
        public static List<Broadcast> Load(out string source, out List<Broadcast> numbers)
        {
            var lines = new string[0];
            try { if (File.Exists(CacheFile)) lines = File.ReadAllLines(CacheFile, Encoding.UTF8); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            return Choose(lines, BuiltIn(), out source, out numbers);
        }

        /// <summary>
        /// Gespeicherten Plan nehmen, außer er enthält nur deutsche Sendungen (ältere Fassung), ist leer oder älter als der mitgelieferte
        /// (Programm aktualisiert, seither kein Internet).
        /// </summary>
        internal static List<Broadcast> Choose(string[] saved, string[] builtIn, out string source, out List<Broadcast> numbers)
        {
            string head = saved.FirstOrDefault() ?? "";
            if (head.Contains(AllLanguagesMark) && string.CompareOrdinal(LoadedOn(head), LoadedOn(builtIn.FirstOrDefault(l => l.StartsWith("# EiBi ")))) >= 0)
            {
                var list = Read(saved, out source, out numbers);
                if (list.Count > 0) return list;
            }
            return Read(builtIn, out source, out numbers);
        }

        private static List<Broadcast> Read(string[] lines, out string source, out List<Broadcast> numbers)
        {
            var rows = Rows(lines, false).ToList();
            source = SourceText(lines);
            numbers = DistinctNumbers(rows);
            return Sorted(rows.Where(b => !b.IsNumbers));
        }

        /// <summary>Tag aus der Kopfzeile („2026-12-13“), "" ohne Angabe.</summary>
        private static string LoadedOn(string head) { return Regex.Match(head ?? "", "geladen ([0-9]{4}-[0-9]{2}-[0-9]{2})").Groups[1].Value; }

        public static string[] BuiltIn()
        {
            using (var s = typeof(ShortwaveSchedule).Assembly.GetManifestResourceStream("Ft991aBackup.kw-hoerplan.csv"))
            {
                if (s == null) return new string[0];
                using (var r = new StreamReader(s, Encoding.UTF8))
                    return r.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            }
        }

        /// <summary>Kopfzeile „# EiBi b26, geladen 2026-12-13“ → „EiBi B26, Stand 13.12.2026“.</summary>
        internal static string SourceText(string[] lines)
        {
            var head = lines.FirstOrDefault(l => l.StartsWith("# EiBi ")) ?? "";
            var m = Regex.Match(head, "^# EiBi ([ab]\\d\\d), geladen (\\d{4})-(\\d{2})-(\\d{2})");
            return m.Success ? "EiBi " + m.Groups[1].Value.ToUpperInvariant() + ", " + L.T("Stand") + " " + m.Groups[4].Value + "." + m.Groups[3].Value + "." + m.Groups[2].Value : "EiBi";
        }

        /// <summary>Plan der laufenden Saison laden und die Kurzwellen-Einträge speichern. Liefert die Anzahl.</summary>
        public static async Task<int> DownloadAsync()
        {
            string season = SeasonFor(DateTime.UtcNow);
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxDownload })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("TRX-Manager/" + AppInfo.Version);
                var resp = await http.GetAsync(DownloadUrl(season)).ConfigureAwait(false);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // neue Saison noch nicht veröffentlicht -> vorherige
                    season = PreviousSeason(season);
                    resp = await http.GetAsync(DownloadUrl(season)).ConfigureAwait(false);
                }
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                var text = Encoding.Latin1.GetString(bytes); // EiBi-Dateien sind ISO-8859-1
                var all = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                if (all.Length == 0 || !all[0].StartsWith("kHz", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Unerwartetes Dateiformat"));
                var german = all.Where(l => Row(l, true) != null).ToList(); // Rohdaten samt DRM speichern, ausgeblendet wird beim Lesen
                if (german.Count == 0) throw new InvalidDataException(L.T("Keine Sendungen gefunden"));
                german.Insert(0, "# EiBi " + season + ", geladen " + DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " – Quelle: www.eibispace.de – " + AllLanguagesMark + NumbersMark);
                SafeFile.WriteAllLines(CacheFile, german);
                await ShortwaveInfo.DownloadAsync(http).ConfigureAwait(false); // Standorte und Ländernamen (Fehler egal)
                return german.Count - 1;
            }
        }

        public static string PreviousSeason(string season)
        {
            int yy = int.Parse(season.Substring(1));
            return season[0] == 'b' ? "a" + yy.ToString("00") : "b" + ((yy + 99) % 100).ToString("00");
        }

        /// <summary>Gespeicherter Stand älter als eine Woche oder aus einer anderen Saison?</summary>
        public static bool CacheOutdated()
        {
            try
            {
                if (!File.Exists(CacheFile)) return true;
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile)).TotalDays > 7) return true;
                var head = File.ReadLines(CacheFile).FirstOrDefault() ?? "";
                if (!head.Contains(AllLanguagesMark + NumbersMark)) return true;
                string season = SeasonFor(DateTime.UtcNow);
                return !head.StartsWith("# EiBi " + season) && !head.StartsWith("# EiBi " + PreviousSeason(season));
            }
            catch { return true; }
        }
    }
}
