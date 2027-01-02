#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Contests
{
    /// <summary>Was man im Contest austauscht.</summary>
    internal enum Exchange { Serial, Dok, CqZone, ItuZone, Power, SerialLocator, SerialTime, SerialOnly, ReportGrid, Grid }

    /// <summary>Zusammenhängende Betriebszeit in UTC, Tage ab dem Stichtag. Das Ende steht wie in der Ausschreibung (23:59 oder 12:00).</summary>
    internal sealed record Session(TimeSpan From, TimeSpan To, string Bands = "");

    /// <summary>Ein Contest mit der Regel für seine Termine. Der Name ist ein Eigenname und wird nicht übersetzt.</summary>
    internal sealed record Contest(string Id, string Name, string[] Modes, string[] Bands, Func<int, IEnumerable<DateTime>> Days, Session[] Sessions, Exchange Exchange, string Url)
    {
        /// <summary>Betriebsstunden, die eine Einmannstation höchstens werten darf; 0 = ohne Grenze.</summary>
        public int MaxHours { get; init; }
        /// <summary>Besonderheit, deutscher Text (wird übersetzt).</summary>
        public string Note { get; init; } = "";
        /// <summary>Statt der einzelnen Bänder, zum Beispiel „ab 2 m“ (wird übersetzt).</summary>
        public string BandText { get; init; } = "";
        /// <summary>Abweichende Bereiche (kHz) laut Ausschreibung, Schlüssel „Betriebsart Band“.</summary>
        public Dictionary<string, (double Low, double High)> Ranges { get; init; } = new();
        /// <summary>Abweichende Dial-Frequenzen (kHz) laut Ausschreibung für FT4 und FT8, Schlüssel = Band.</summary>
        public Dictionary<string, double> Dials { get; init; } = new();

        /// <summary>Name in der Cabrillo-Datei und im ADIF-Feld CONTEST_ID. Nur diese Conteste kennt der Contest-Modus (<see cref="RttyContest"/>).</summary>
        public string LogName { get; init; } = "";
        /// <summary>Stationen in den USA und Kanada geben statt der Nummer ihren Staat oder ihre Provinz.</summary>
        public bool States { get; init; }

        public bool Darc => Id.StartsWith("darc-", StringComparison.Ordinal);
        public bool Vhf => Bands.All(b => ContestList.VhfBands.Contains(b));
        public bool Digital => Modes.Any(m => m is "FT4" or "FT8" or "HELL");
    }

    /// <summary>Ein Termin eines Contests, Zeiten in UTC.</summary>
    internal sealed record Occurrence(Contest Contest, DateTime Day)
    {
        public DateTime Start => Day + Contest.Sessions[0].From;
        /// <summary>Ende wie ausgeschrieben, zum Anzeigen.</summary>
        public DateTime End => Day + Contest.Sessions[^1].To;
        /// <summary>Ab hier ist er vorbei: 23:59 heißt bis zum Ende dieser Minute.</summary>
        public DateTime Over => Exact(End);
        public IEnumerable<(DateTime From, DateTime To, string Bands)> Parts => Contest.Sessions.Select(s => (Day + s.From, Exact(Day + s.To), s.Bands));
        public bool Running(DateTime utc) => Parts.Any(p => utc >= p.From && utc < p.To);
        /// <summary>Zwischen zwei Abschnitten.</summary>
        public bool Pause(DateTime utc) => utc >= Start && utc < Over && !Running(utc);

        internal static DateTime Exact(DateTime end) => end.Minute % 10 == 9 ? end.AddMinutes(1) : end;
    }

    /// <summary>
    /// Die Contestliste. Termine rechnet das Programm nach der Regel der Ausschreibung, es lädt nichts aus dem Internet: Der DARC erlaubt die Übernahme seiner Seiten
    /// nur mit Einwilligung, der Kalender WA7BNM die Nutzung in Programmen nur mit Vertrag. Jeder Eintrag ist gegen die Ausschreibung des Veranstalters gelesen,
    /// Stand <see cref="Checked"/>. Einmal im Jahr nachprüfen, Abweichungen eines Jahres in <see cref="Moved"/>.
    /// </summary>
    internal static class ContestList
    {
        internal const string Checked = "01/2027";
        internal static readonly string[] HfBands = { "160 m", "80 m", "40 m", "20 m", "15 m", "10 m" }, VhfBands = { "2 m", "70 cm", "23 cm" };
        private static readonly string[] From80 = HfBands[1..], Low = { "80 m", "40 m" }, CwSsb = { "CW", "SSB" }, Uhf = { "70 cm", "23 cm" };
        private const string Darc = "https://www.darc.de/der-club/referate/conteste/", Ukw = Darc + "ukw/tnukwcontest";

        /// <summary>Termine, die ein Veranstalter in einem Jahr anders gelegt hat als nach seiner Regel: Regeltermin und wirklicher Termin.</summary>
        internal static readonly (string Id, DateTime Rule, DateTime Real)[] Moved =
        {
            ("darc-cwa", D(2027, 9, 14), D(2027, 9, 7)),
            ("darc-cwa", D(2027, 12, 14), D(2027, 12, 7))
        };

        internal static readonly Contest[] All =
        {
            // ---------- DARC, Kurzwelle
            new("darc-10m", "DARC 10-m-Contest", CwSsb, new[] { "10 m" }, Nth(2, DayOfWeek.Sunday, 1), S(0, "09:00", 0, "10:59"), Exchange.Dok, Darc + "darc-10m-contest/regeln/")
                { Ranges = new() { ["CW 10 m"] = (28000, 28190), ["SSB 10 m"] = (28300, 28700) } },
            new("darc-rtty", "DARC RTTY-Kurzcontest", new[] { "RTTY" }, Low, Nth(2, DayOfWeek.Tuesday, 1, 4, 7, 10), S(0, "18:00", 0, "19:29"), Exchange.Dok, Darc + "rtty-kurz/rtty-rules/") { LogName = "RTTY-KURZCONTEST" },
            new("darc-ft4", "DARC FT4-Contest", new[] { "FT4" }, Low, Nth(2, DayOfWeek.Tuesday, 2, 5, 8, 11), S(0, "19:00", 0, "20:29"), Exchange.ReportGrid, Darc + "ft4-contest/ft4-rules/")
                { Dials = new() { ["80 m"] = 3576, ["40 m"] = 7047.5 } },
            new("darc-hell-kurz", "DARC HELL-Kurzcontest", new[] { "HELL" }, Low, Nth(3, DayOfWeek.Tuesday, 2, 5, 8, 11), S(0, "18:00", 0, "18:59"), Exchange.Serial, Darc + "hell-kurz/hell-kurz-regeln/"),
            new("darc-cwa", "DARC CW-Ausbildungscontest", new[] { "CW" }, new[] { "80 m" }, Nth(2, DayOfWeek.Tuesday, 3, 6, 9, 12), S(0, "18:00", 0, "18:59"), Exchange.Dok, Darc + "cwa/darc-cwa-ausschreibung/")
                { Note = "Tempo 12 bis 22 WpM." },
            new("darc-ostern", "DARC Ostercontest", CwSsb, Low, y => new[] { Easter(y).AddDays(1) }, S(0, "15:00", 0, "17:29"), Exchange.Dok, Darc + "ostercontest/regeln/") { Ranges = Short() },
            new("darc-fd-cw", "IARU-Region-1-Fieldday CW", new[] { "CW" }, HfBands, Sat(1, 6), S(0, "15:00", 1, "14:59"), Exchange.Serial, Darc + "iaru-region-1-fieldday/regeln/"),
            new("darc-fd-ssb", "IARU-Region-1-Fieldday SSB", new[] { "SSB" }, HfBands, Sat(1, 9), S(0, "13:00", 1, "12:59"), Exchange.Serial, Darc + "iaru-region-1-fieldday/regeln/"),
            new("darc-wae-cw", "WAE DX Contest CW", new[] { "CW" }, From80, Sat(2, 8), S(0, "00:00", 1, "23:59"), Exchange.Serial, Darc + "wae-dx-contest/regeln/") { MaxHours = 36, Note = Wae },
            new("darc-wae-ssb", "WAE DX Contest SSB", new[] { "SSB" }, From80, Sat(2, 9), S(0, "00:00", 1, "23:59"), Exchange.Serial, Darc + "wae-dx-contest/regeln/") { MaxHours = 36, Note = Wae },
            new("darc-wae-rtty", "WAE DX Contest RTTY", new[] { "RTTY" }, From80, Sat(2, 11), S(0, "00:00", 1, "23:59"), Exchange.Serial, Darc + "wae-dx-contest/regeln/") { MaxHours = 36, LogName = "DARC-WAEDC-RTTY" },
            new("darc-hell", "DARC HELL-Contest", new[] { "HELL" }, Low, Sat(1, 10), new[] { Part(0, "16:00", 0, "18:00", "80 m"), Part(1, "09:00", 1, "11:00", "40 m") }, Exchange.Serial, Darc + "hell-contest/ausschreibung/"),
            new("darc-ac", "DARC Ausbildungscontest", CwSsb, Low, Sat(3, 10), S(0, "12:00", 0, "14:29"), Exchange.Dok, Darc + "ausbildungscontest/ac-ausschreibung/"),
            new("darc-wag", "Worked All Germany Contest", CwSsb, From80, Sat(3, 10), S(0, "15:00", 1, "14:59"), Exchange.Dok, Darc + "wag-contest/regeln/"),
            new("darc-xmas", "DARC Weihnachtswettbewerb", CwSsb, Low, y => new[] { D(y, 12, 26) }, S(0, "08:30", 0, "10:59"), Exchange.Dok, Darc + "weihnachtswettbewerb/regeln/") { Ranges = Short() },

            // ---------- DARC und IARU, UKW
            new("darc-ukw-winter", "DARC UKW-Winter-Fieldday", CwSsb, VhfBands, Sat(1, 2), new[] { Part(0, "09:00", 0, "10:59", "23 cm"), Part(0, "11:00", 0, "13:29", "13, 9, 6 cm"), Part(1, "09:00", 1, "10:59", "70 cm"), Part(1, "11:00", 1, "12:59", "2 m") },
                Exchange.SerialLocator, Ukw + "0070/") { BandText = "2 m bis 6 cm", Note = Portable },
            Ukwc("darc-ukw-03", "DARC UKW-Wettbewerb März", 3, "00700/"),
            new("darc-ukw-04", "DARC UKW-Frühlingswettbewerb", CwSsb, VhfBands, Sat(1, 4), S(0, "12:00", 0, "15:59"), Exchange.SerialLocator, Ukw + "007000/") { BandText = "ab 2 m", Note = "Höchstens 100 W." },
            Ukwc("darc-ukw-05", "DARC UKW-Wettbewerb Mai", 5, "007001/"),
            Ukwc("darc-ukw-06", "DARC Mikrowellenwettbewerb", 6, "007002/") with { Bands = new[] { "23 cm" }, BandText = "ab 23 cm" },
            Ukwc("darc-ukw-07", "DARC UKW-Wettbewerb Juli", 7, "007003/"),
            new("darc-ukw-sommer", "DARC UKW-Sommer-Fieldday", CwSsb, VhfBands, Sat(1, 8), new[] { Part(0, "07:00", 0, "09:29", "23 cm"), Part(0, "09:30", 0, "12:29", "13, 9, 6 cm"), Part(1, "07:00", 1, "09:29", "70 cm"), Part(1, "09:30", 1, "11:59", "2 m") },
                Exchange.SerialLocator, Ukw + "007004/") { BandText = "2 m bis 6 cm", Note = Portable },
            Ukwc("darc-ukw-09", "IARU-Region-1-Contest 145 MHz", 9, "007005/") with { Bands = new[] { "2 m" }, BandText = "" },
            Ukwc("darc-ukw-10", "IARU-Region-1-Contest UHF/Mikrowellen", 10, "007006/") with { Bands = Uhf, BandText = "ab 70 cm" },
            Ukwc("darc-ukw-11", "Marconi Memorial Contest", 11, "007007/") with { Modes = new[] { "CW" }, Bands = new[] { "2 m" }, BandText = "" },

            // ---------- International
            new("arrl-rtty", "ARRL RTTY Roundup", new[] { "RTTY" }, From80, y => new[] { Saturday(y, 1, D(y, 1, 1).DayOfWeek == DayOfWeek.Saturday ? 2 : 1) }, S(0, "18:00", 1, "23:59"), Exchange.Serial, "https://contests.arrl.org/ContestRules/RTTY-RU-Rules.pdf") { MaxHours = 24, LogName = "ARRL-RTTY", States = true },
            // Regel nicht ausgeschrieben, der Veranstalter nennt nur die Termine
            new("ft4-fd", "FT4 Field Day", new[] { "FT4" }, HfBands, y => y == 2027 ? new[] { D(y, 1, 2), D(y, 4, 24), D(y, 7, 3), D(y, 10, 2) } : Array.Empty<DateTime>(), S(0, "12:00", 1, "12:00"), Exchange.ReportGrid, "https://ft4fd.com"),
            new("ha-dx", "HA DX Contest", CwSsb, HfBands, Sat(3, 1), S(0, "12:00", 1, "12:00"), Exchange.Serial, "https://www.ha-dx.com/en/contest-rules"),
            new("bartg-sprint", "BARTG Sprint Contest", new[] { "RTTY" }, From80, Sat(4, 1), S(0, "12:00", 1, "11:59"), Exchange.SerialOnly, "https://bartg.org.uk/?p=137") { LogName = "BARTG-SPRINT" },
            new("cq160-cw", "CQ WW 160-m-Contest CW", new[] { "CW" }, new[] { "160 m" }, LastFull(1), S(-1, "22:00", 1, "22:00"), Exchange.CqZone, "https://www.cq160.com/rules.htm") { MaxHours = 30 },
            new("cq160-ssb", "CQ WW 160-m-Contest SSB", new[] { "SSB" }, new[] { "160 m" }, LastFull(2), S(-1, "22:00", 1, "22:00"), Exchange.CqZone, "https://www.cq160.com/rules.htm") { MaxHours = 30 },
            new("ref-cw", "REF Contest CW", new[] { "CW" }, From80, LastFull(1), S(0, "06:00", 1, "18:00"), Exchange.Serial, Ref),
            new("ref-ssb", "REF Contest SSB", new[] { "SSB" }, From80, LastFull(2), S(0, "06:00", 1, "18:00"), Exchange.Serial, Ref),
            new("uba-ssb", "UBA DX Contest SSB", new[] { "SSB" }, From80, LastSat(1), S(0, "13:00", 1, "13:00"), Exchange.Serial, Uba),
            new("uba-cw", "UBA DX Contest CW", new[] { "CW" }, From80, LastSat(2), S(0, "13:00", 1, "13:00"), Exchange.Serial, Uba),
            new("wpx-rtty", "CQ WPX RTTY Contest", new[] { "RTTY" }, From80, Sat(2, 2), S(0, "00:00", 1, "23:59"), Exchange.Serial, "https://www.cqwpxrtty.com/rules.htm") { LogName = "CQ-WPX-RTTY" },
            new("pacc", "PACC Contest", CwSsb, HfBands, Sat(2, 2), S(0, "12:00", 1, "12:00"), Exchange.Serial, "https://veron.nl/wp-content/uploads/2025/12/PACC_2026_rules_eng.pdf"),
            new("arrl-dx-cw", "ARRL International DX Contest CW", new[] { "CW" }, HfBands, Sat(3, 2), S(0, "00:00", 1, "23:59"), Exchange.Power, "https://www.arrl.org/arrl-dx") { Note = Arrl },
            new("arrl-dx-ssb", "ARRL International DX Contest SSB", new[] { "SSB" }, HfBands, Sat(1, 3), S(0, "00:00", 1, "23:59"), Exchange.Power, "https://www.arrl.org/arrl-dx") { Note = Arrl },
            new("rdxc", "Russian DX Contest", CwSsb, HfBands, Sat(3, 3), S(0, "12:00", 1, "11:59"), Exchange.Serial, "https://rdxc.srr.ru/rules.html"),
            new("bartg", "BARTG HF RTTY Contest", new[] { "RTTY" }, From80, Sat(3, 3), S(0, "02:00", 2, "01:59"), Exchange.SerialTime, "https://bartg.org.uk/?p=154") { MaxHours = 30, LogName = "BARTG-RTTY" },
            new("wpx-ssb", "CQ WPX Contest SSB", new[] { "SSB" }, HfBands, LastFull(3), S(0, "00:00", 1, "23:59"), Exchange.Serial, "https://www.cqwpx.com/rules.htm") { MaxHours = 36 },
            new("sp-dx", "SP DX Contest", CwSsb, HfBands, Sat(1, 4), S(0, "15:00", 1, "14:59"), Exchange.Serial, "https://spdxcontest.pzk.org.pl/2026/rules.php"),
            new("wpx-cw", "CQ WPX Contest CW", new[] { "CW" }, HfBands, LastFull(5), S(0, "00:00", 1, "23:59"), Exchange.Serial, "https://www.cqwpx.com/rules.htm") { MaxHours = 36 },
            new("iaru-hf", "IARU HF World Championship", CwSsb, HfBands, Sat(2, 7), S(0, "12:00", 1, "11:59"), Exchange.ItuZone, "https://contests.arrl.org/ContestRules/IARU-HF-Rules.pdf"),
            new("iota", "RSGB IOTA Contest", CwSsb, From80, LastFull(7), S(0, "12:00", 1, "12:00"), Exchange.Serial, "https://www.rsgbcc.org/hf/rules/2026/riota.shtml"),
            new("ww-digi", "World Wide Digi DX Contest", new[] { "FT4", "FT8" }, HfBands, LastFull(8), S(0, "12:00", 1, "11:59"), Exchange.Grid, "https://ww-digi.com/rules/"),
            new("sac-cw", "Scandinavian Activity Contest CW", new[] { "CW" }, From80, Sat(3, 9), S(0, "12:00", 1, "11:59"), Exchange.Serial, "https://www.sactest.net/blog/rules/"),
            new("sac-ssb", "Scandinavian Activity Contest SSB", new[] { "SSB" }, From80, Sat(2, 10), S(0, "12:00", 1, "11:59"), Exchange.Serial, "https://www.sactest.net/blog/rules/"),
            new("cqww-rtty", "CQ WW RTTY DX Contest", new[] { "RTTY" }, From80, LastFull(9), S(0, "00:00", 1, "23:59"), Exchange.CqZone, "https://www.cqwwrtty.com/rules.htm") { LogName = "CQ-WW-RTTY" },
            new("cqww-ssb", "CQ WW DX Contest SSB", new[] { "SSB" }, HfBands, LastFull(10), S(0, "00:00", 1, "23:59"), Exchange.CqZone, "https://www.cqww.com/rules.htm"),
            new("okom-cw", "OK/OM DX Contest CW", new[] { "CW" }, HfBands, Sat(2, 11), S(0, "12:00", 1, "11:59"), Exchange.Serial, "https://okomdx.crk.cz/index.php?page=CW-rules-english"),
            new("cqww-cw", "CQ WW DX Contest CW", new[] { "CW" }, HfBands, LastFull(11), S(0, "00:00", 1, "23:59"), Exchange.CqZone, "https://www.cqww.com/rules.htm"),
            new("arrl-10m", "ARRL 10-Meter Contest", CwSsb, new[] { "10 m" }, Sat(2, 12), S(0, "00:00", 1, "23:59"), Exchange.Serial, "https://contests.arrl.org/ContestRules/10M-Rules.pdf") { MaxHours = 36 }
        };

        private const string Wae = "Stationen in Europa arbeiten nur Stationen außerhalb Europas.", Arrl = "Gewertet werden nur Verbindungen mit den USA und Kanada.",
            Portable = "Gewertet werden Portabelstationen in Deutschland, höchstens 15 W, ohne Strom aus dem Netz.",
            Ref = "https://concours.r-e-f.org/reglements/actuels/reg_cdfhfdx_en_20250315.pdf", Uba = "https://uba.be/en/hf/contest-rules/uba-dx-contest";

        /// <summary>Alle Termine, die nach from noch laufen oder beginnen und vor to beginnen, der Reihe nach.</summary>
        internal static List<Occurrence> Between(DateTime from, DateTime to) =>
            All.SelectMany(c => Enumerable.Range(from.Year - 1, to.Year - from.Year + 2).SelectMany(y => Dates(c, y)).Select(d => new Occurrence(c, d)))
                .Where(o => o.Over > from && o.Start < to).OrderBy(o => o.Start).ThenBy(o => o.Over).ThenBy(o => o.Contest.Name, StringComparer.Ordinal).ToList();

        internal static IEnumerable<DateTime> Dates(Contest c, int year) => c.Days(year).Select(d => Moved.FirstOrDefault(m => m.Id == c.Id && m.Rule == d) is { Id: not null } m ? m.Real : d);

        // ------------------------------------------------------------ Regeln

        private static DateTime D(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);
        private static DateTime Weekday(int y, int month, int n, DayOfWeek day) { var first = D(y, month, 1); return first.AddDays((day - first.DayOfWeek + 7) % 7 + 7 * (n - 1)); }
        /// <summary>n-tes volles Wochenende; bis zum vierten ist das immer der n-te Samstag.</summary>
        private static DateTime Saturday(int y, int month, int n) => Weekday(y, month, n, DayOfWeek.Saturday);
        private static Func<int, IEnumerable<DateTime>> Nth(int n, DayOfWeek day, params int[] months) => y => months.Select(m => Weekday(y, m, n, day));
        private static Func<int, IEnumerable<DateTime>> Sat(int n, int month) => Nth(n, DayOfWeek.Saturday, month);
        /// <summary>Letztes Wochenende, dessen Sonntag noch im Monat liegt.</summary>
        private static Func<int, IEnumerable<DateTime>> LastFull(int month) => y => { var last = D(y, month, DateTime.DaysInMonth(y, month)); return new[] { last.AddDays(-(int)last.DayOfWeek - 1) }; };
        private static Func<int, IEnumerable<DateTime>> LastSat(int month) => y => { var last = D(y, month, DateTime.DaysInMonth(y, month)); return new[] { last.AddDays(-(((int)last.DayOfWeek + 1) % 7)) }; };

        /// <summary>Ostersonntag (gregorianisch, nach Meeus).</summary>
        internal static DateTime Easter(int y)
        {
            int a = y % 19, b = y / 100, c = y % 100, h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30, l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7, m = (a + 11 * h + 22 * l) / 451;
            int x = h + l - 7 * m + 114;
            return D(y, x / 31, x % 31 + 1);
        }

        private static Session Part(int day, string from, int endDay, string to, string bands = "") =>
            new(TimeSpan.FromDays(day) + TimeSpan.Parse(from, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromDays(endDay) + TimeSpan.Parse(to, System.Globalization.CultureInfo.InvariantCulture), bands);
        private static Session[] S(int day, string from, int endDay, string to) => new[] { Part(day, from, endDay, to) };
        private static Contest Ukwc(string id, string name, int month, string page) => new(id, name, CwSsb, VhfBands, Sat(1, month), S(0, "14:00", 1, "13:59"), Exchange.SerialLocator, Ukw + page) { BandText = "ab 2 m" };
        /// <summary>Oster- und Weihnachtscontest: Bereiche aus der Ausschreibung.</summary>
        private static Dictionary<string, (double, double)> Short() => new() { ["CW 80 m"] = (3510, 3560), ["CW 40 m"] = (7010, 7040), ["SSB 80 m"] = (3700, 3775), ["SSB 40 m"] = (7130, 7200) };
    }

    /// <summary>Wo man im Contest auf einem Band hört: üblicher Bereich (Contestbereiche im IARU-Region-1-Bandplan) und die Stelle, auf die ein Klick stellt.</summary>
    internal sealed record ContestSpot(string Band, string Mode, string RigMode, long TuneHz, long LowHz, long HighHz)
    {
        public bool Dial => Mode is "FT4" or "FT8";
        public bool Contains(long hz) => Dial ? Math.Abs(hz - TuneHz) < 600 : hz >= LowHz && hz <= HighHz;

        private static readonly Dictionary<string, (double Low, double High)> Usual = new()
        {
            ["CW 160 m"] = (1810, 1838), ["CW 80 m"] = (3510, 3560), ["CW 40 m"] = (7000, 7040), ["CW 20 m"] = (14000, 14060), ["CW 15 m"] = (21000, 21070), ["CW 10 m"] = (28000, 28070),
            ["SSB 160 m"] = (1843, 2000), ["SSB 80 m"] = (3600, 3800), ["SSB 40 m"] = (7060, 7200), ["SSB 20 m"] = (14125, 14300), ["SSB 15 m"] = (21151, 21450), ["SSB 10 m"] = (28320, 29000),
            ["RTTY 80 m"] = (3580, 3600), ["RTTY 40 m"] = (7040, 7060), ["RTTY 20 m"] = (14080, 14099), ["RTTY 15 m"] = (21080, 21110), ["RTTY 10 m"] = (28080, 28120),
            ["HELL 80 m"] = (3580, 3600), ["HELL 40 m"] = (7040, 7050),
            ["CW 2 m"] = (144025, 144100), ["CW 70 cm"] = (432000, 432100), ["CW 23 cm"] = (1296000, 1296150),
            ["SSB 2 m"] = (144150, 144400), ["SSB 70 cm"] = (432100, 432400), ["SSB 23 cm"] = (1296150, 1296400)
        };

        /// <summary>null = für diese Betriebsart und dieses Band ist nichts bekannt.</summary>
        internal static ContestSpot? For(Contest c, string mode, string band)
        {
            if (mode is "FT4" or "FT8")
            {
                long dial = c.Dials.TryGetValue(band, out double k) ? Hz(k) : DigitalPresets.Listed(mode, false).FirstOrDefault(p => p.Band == band)?.DialHz ?? 0;
                return dial == 0 ? null : new ContestSpot(band, mode, "DATA-USB", dial, dial, dial);
            }
            if (!c.Ranges.TryGetValue(mode + " " + band, out var r) && !Usual.TryGetValue(mode + " " + band, out r)) return null;
            // SSB im unteren Seitenband liegt unter der angezeigten Frequenz, daher nicht auf den Anfang; auf UKW ist die Mitte die Anruffrequenz
            double at = ContestList.VhfBands.Contains(band) ? (mode == "CW" ? r.Low + 25 : band == "2 m" ? 144300 : band == "70 cm" ? 432200 : 1296200) : mode == "SSB" ? r.Low + 5 : r.Low + (mode == "CW" ? 10 : 3);
            return new ContestSpot(band, mode, mode == "HELL" ? "DATA-USB" : mode, Hz(at), Hz(r.Low), Hz(r.High));
        }

        private static long Hz(double khz) => (long)Math.Round(khz * 1000);
    }
}
