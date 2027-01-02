// RTTY-Contest-Modus: Austausch, laufende Nummer, Contest-Log und Cabrillo-Datei, ohne Oberfläche und ohne Senden.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ft991aBackup.Digital;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Contests
{
    /// <summary>Austausch nach der Ausschreibung: was man gibt, was man erwartet und wie es im Log steht.</summary>
    internal static class RttyContest
    {
        internal const string Report = "599";
        /// <summary>Log-Eintrag, wenn die Gegenstation keine Nummer gibt (Ausschreibung des DARC).</summary>
        internal const string NoNumber = "000";

        internal static readonly Contest[] All = ContestList.All.Where(c => c.LogName.Length > 0).ToArray();

        internal static bool HasReport(Contest c) => c.Exchange != Exchange.SerialOnly;
        internal static bool HasNumber(Contest c) => c.Exchange is Exchange.Serial or Exchange.SerialOnly or Exchange.SerialTime;

        /// <summary>Laufender Contest, sonst der zuletzt beendete, sonst der nächste. hasContacts: Zu diesem Termin stehen Kontakte im Logbuch.</summary>
        internal static Occurrence Current(Contest c, DateTime utc, Func<Occurrence, bool> hasContacts)
        {
            var near = ContestList.Between(utc.AddDays(-KeepDays - 3), utc.AddYears(2)).Where(o => o.Contest.Id == c.Id).ToList();
            return near.FirstOrDefault(o => o.Start <= utc && utc < o.Over)
                ?? near.LastOrDefault(o => o.Over <= utc && utc - o.Over < TimeSpan.FromDays(KeepDays) && hasContacts(o))
                ?? near.First(o => o.Start > utc);
        }
        /// <summary>So lange nach dem Ende bleibt das Log des Contests stehen, zum Abgeben.</summary>
        private const int KeepDays = 14;

        /// <summary>Vorschlag beim Einschalten: der laufende, sonst der nächste Contest.</summary>
        internal static Contest Suggested(DateTime utc) => ContestList.Between(utc, utc.AddYears(1)).First(o => o.Contest.LogName.Length > 0).Contest;

        /// <summary>Was ich gebe, ohne Rapport: „038“, „038 1749“, DOK oder Zone. Leer = eigene Angabe fehlt.</summary>
        internal static string Given(Contest c, int number, DateTime utc, string own) => c.Exchange switch
        {
            Exchange.SerialTime => Number(number) + " " + utc.ToString("HHmm", CultureInfo.InvariantCulture),
            Exchange.Dok or Exchange.CqZone => own,
            _ => Number(number)
        };

        internal static string Number(int n) => n.ToString("000", CultureInfo.InvariantCulture);

        /// <summary>So geht es hinaus: Rapport einmal, der Rest zweimal.</summary>
        internal static string OnAir(Contest c, string given) => given.Length == 0 ? "" : (HasReport(c) ? Report + " " : "") + given + " " + given;

        /// <summary>Kurz für die Kopfzeile, z. B. „599 + Nr.“.</summary>
        internal static string Sample(Contest c) => c.Exchange switch
        {
            Exchange.SerialOnly => L.T("nur Nr."),
            Exchange.SerialTime => Report + " + " + L.T("Nr. + UTC"),
            Exchange.Dok => Report + " + DOK",
            Exchange.CqZone => Report + " + " + L.T("CQ-Zone"),
            _ => Report + " + " + L.T("Nr.")
        };

        /// <summary>Was die Gegenstation gibt, kurz.</summary>
        internal static string Expected(Contest c, string call) => c.Exchange switch
        {
            Exchange.SerialTime => L.T("erwartet: Nummer und Zeit, z. B. 156 1749"),
            Exchange.Dok => L.T("erwartet: DOK, NM oder Nummer, ohne Nummer 000"),
            Exchange.CqZone => NorthAmerica(call) ? L.T("erwartet: Zone und Staat, z. B. 05 MA") : L.T("erwartet: CQ-Zone, z. B. 14"),
            _ => c.States && NorthAmerica(call) ? L.T("erwartet: Staat oder Provinz, z. B. MA") : L.T("erwartet: Nummer, z. B. 042")
        };

        /// <summary>Nur für den Hinweis; angenommen wird immer beides, Nummer und Staat.</summary>
        internal static bool NorthAmerica(string call) => Countries.Of(call)?.Iso is "us" or "ca" or "US" or "CA";

        private static readonly Regex NumberOnly = new("^[0-9]{1,5}$", RegexOptions.CultureInvariant), State = new("^[A-Z]{2,3}$", RegexOptions.CultureInvariant),
            DokText = new("^[A-Z0-9]{1,10}$", RegexOptions.CultureInvariant), Zone = new("^([0-9]{1,2})( [A-Z]{2,3})?$", RegexOptions.CultureInvariant),
            Timed = new("^[0-9]{1,5} ([01][0-9]|2[0-3])[0-5][0-9]$", RegexOptions.CultureInvariant);

        /// <summary>Erhaltenes prüfen und vereinheitlichen. Leer = nicht brauchbar.</summary>
        internal static string Received(Contest c, string typed)
        {
            string s = Regex.Replace(typed.Trim().ToUpperInvariant(), @"[\s/+-]+", " ");
            if (NumberOnly.IsMatch(s) && c.Exchange is (Exchange.Serial or Exchange.SerialOnly or Exchange.Dok)) return s.PadLeft(3, '0');
            return c.Exchange switch
            {
                Exchange.Serial => c.States && State.IsMatch(s) ? s : "",
                Exchange.SerialTime => Timed.IsMatch(s) ? s : "",
                Exchange.Dok => DokText.IsMatch(s) ? s : "",
                Exchange.CqZone => Zone.Match(s) is { Success: true } z && int.Parse(z.Groups[1].Value, CultureInfo.InvariantCulture) is >= 1 and <= 40 ? z.Groups[1].Value.PadLeft(2, '0') + z.Groups[2].Value : "",
                _ => ""
            };
        }

        /// <summary>
        /// Angeklicktes Wort als erhaltenen Austausch übernehmen. now = bisheriger Inhalt des Felds: Uhrzeit und Staat ergänzen ihn. null = passt nicht.
        /// </summary>
        internal static string? Take(Contest c, string word, string now)
        {
            word = word.ToUpperInvariant();
            if (c.Exchange == Exchange.SerialTime)
            {
                if (!NumberOnly.IsMatch(word)) return null;
                return NumberOnly.IsMatch(now) && Received(c, now + " " + word).Length > 0 ? now + " " + word : word;
            }
            if (c.Exchange == Exchange.CqZone && State.IsMatch(word)) return Zone.Match(now) is { Success: true } z ? z.Groups[1].Value + " " + word : null;
            return Received(c, word) is { Length: > 0 } ok ? ok : null;
        }

        /// <summary>Platzhalter ersetzen. missing = was fehlt („{CALL}“, „{EXCH}“), dann wird nicht gesendet.</summary>
        internal static string Fill(string text, string myCall, string call, string exchange, out List<string> missing)
        {
            var lacking = missing = new List<string>();
            string Put(string s, string name, string value)
            {
                if (!s.Contains(name, StringComparison.OrdinalIgnoreCase)) return s;
                if (value.Length == 0) lacking.Add(name);
                return s.Replace(name, value, StringComparison.OrdinalIgnoreCase);
            }
            return Regex.Replace(Put(Put(Put(text, "{MYCALL}", myCall), "{CALL}", call), "{EXCH}", exchange), @"\s+", " ").Trim();
        }

        // ---------------------------------------------------------------- Logbuch

        /// <summary>Kontakt für das Logbuch. counts = zählt für den Contest und trägt seine Kennung.</summary>
        internal static QsoRecord Record(Contest c, bool counts, string call, string rst, string given, string received, long hz, DateTime utc)
        {
            var r = new QsoRecord { Call = call, Mode = "RTTY", FrequencyHz = hz, Start = utc, End = utc };
            if (HasReport(c)) { r["RST_SENT"] = Report; r["RST_RCVD"] = rst; }
            if (counts) r["CONTEST_ID"] = c.LogName;
            Part(r, "STX", given);
            Part(r, "SRX", received);
            return r;
        }

        /// <summary>ADIF: STX und SRX nehmen nur Zahlen, alles andere steht in STX_STRING und SRX_STRING.</summary>
        private static void Part(QsoRecord r, string field, string value)
        {
            string first = value.Split(' ')[0];
            if (NumberOnly.IsMatch(first)) r[field] = int.Parse(first, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            r[field + "_STRING"] = value;
        }

        internal static string Sent(QsoRecord r) => Value(r, "STX");
        internal static string Got(QsoRecord r) => Value(r, "SRX");
        private static string Value(QsoRecord r, string field) => r[field + "_STRING"] is { Length: > 0 } s ? s : int.TryParse(r[field], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Number(n) : "";

        /// <summary>Kontakte eines Termins, der Reihe nach.</summary>
        internal static List<QsoRecord> Of(Occurrence o, IEnumerable<QsoRecord> log) =>
            log.Where(r => r["CONTEST_ID"] == o.Contest.LogName && r.Mode == "RTTY" && r.Start is { } at && at >= o.Start && at < o.Over).OrderBy(r => r.Start).ToList();

        /// <summary>Nächste laufende Nummer: eine mehr als die höchste vergebene, auch wenn zwischendurch ein Kontakt gelöscht wurde.</summary>
        internal static int Next(Contest c, IEnumerable<QsoRecord> log) => !HasNumber(c) ? log.Count() + 1
            : log.Select(r => int.TryParse(r["STX"], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0).DefaultIfEmpty().Max() + 1;

        // ---------------------------------------------------------------- Cabrillo

        /// <summary>
        /// Cabrillo 3.0. Aufbau nach den Beispielen der Veranstalter (CQ WPX RTTY, BARTG, gelesen 02.01.2027): Betriebsart RY, Frequenz in kHz, Zeit in UTC.
        /// </summary>
        internal static string Cabrillo(Contest c, ContestSetup setup, string myCall, string locator, IEnumerable<QsoRecord> log)
        {
            var s = new StringBuilder();
            void Line(string tag, string value) { if (value.Length > 0) s.Append(tag).Append(": ").Append(Adif.Ascii(value).Replace('\r', ' ').Replace('\n', ' ')).Append("\r\n"); }
            Line("START-OF-LOG", "3.0");
            Line("CONTEST", c.LogName);
            Line("CALLSIGN", myCall);
            Line("LOCATION", "DX");
            Line("CATEGORY-OPERATOR", "SINGLE-OP");
            Line("CATEGORY-ASSISTED", setup.Assisted);
            Line("CATEGORY-BAND", "ALL");
            Line("CATEGORY-POWER", setup.Power);
            Line("CATEGORY-MODE", "RTTY");
            Line("CATEGORY-TRANSMITTER", "ONE");
            if (c.Exchange == Exchange.Dok) Line("SPECIFIC", setup.Dok);
            Line("GRID-LOCATOR", locator);
            Line("OPERATORS", myCall);
            Line("NAME", setup.Name);
            Line("CREATED-BY", "TRX-Manager " + AppInfo.Version);
            foreach (var r in log.Where(r => r.Start is not null).OrderBy(r => r.Start))
            {
                string Side(string call, string rst, string value) => call.PadRight(13) + " " + (HasReport(c) ? (rst.Length > 0 ? rst : Report).PadRight(3) + " " : "") + value.PadRight(9);
                string own = Sent(r), other = Got(r) is { Length: > 0 } got ? got : NoNumber;
                // CQ WW: Nach der Zone steht der Staat, außerhalb der USA und Kanadas „DX“
                if (c.Exchange == Exchange.CqZone) { own += " DX"; if (!other.Contains(' ')) other += " DX"; }
                Line("QSO", $"{Kilohertz(r).ToString(CultureInfo.InvariantCulture),5} RY {r.Start!.Value.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)} "
                    + (Side(r["STATION_CALLSIGN"] is { Length: > 0 } then ? then : myCall, r["RST_SENT"], own) + " " + Side(r.Call, r["RST_RCVD"], other)).TrimEnd());
            }
            s.Append("END-OF-LOG:\r\n");
            return s.ToString();
        }

        /// <summary>Ohne Frequenz im Logbuch genügt der Anfang des Bandes.</summary>
        private static long Kilohertz(QsoRecord r) => r.FrequencyHz > 0 ? r.FrequencyHz / 1000 : r.Band switch { "80m" => 3500, "40m" => 7000, "20m" => 14000, "15m" => 21000, "10m" => 28000, _ => 0 };
    }

    /// <summary>Eine Taste F1 bis F8: Name, Text mit Platzhaltern und ob der Kontakt danach ins Log geht.</summary>
    internal sealed record ContestKey(int Number, string Title, string Text, bool Logs);

    /// <summary>
    /// Eigene Angaben für Conteste und Texte der Tasten, gemeinsam für alle Fenster. Nichts ist vorbelegt, was der Nutzer selbst angeben muss.
    /// </summary>
    internal sealed class ContestSetup
    {
        private readonly string path;
        private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

        internal ContestSetup(string? path = null)
        {
            this.path = path ?? AppPaths.DataFile("rtty-contest.txt");
            try { Read(values); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        private void Read(Dictionary<string, string> into)
        {
            foreach (string line in SafeFile.ReadLinesOrEmpty(path))
                if (line.IndexOf('=') is > 0 and var at) into[line[..at]] = line[(at + 1)..];
        }

        private string Get(string key) => values.GetValueOrDefault(key, "");

        /// <summary>Ändern und gleich speichern; Änderungen anderer Fenster bleiben erhalten. null entfernt den Eintrag.</summary>
        internal void Set(params (string Key, string? Value)[] changes)
        {
            static void Apply(Dictionary<string, string> to, (string Key, string? Value)[] all)
            {
                foreach (var (key, value) in all) if (value is null) to.Remove(key); else to[key] = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            }
            Apply(values, changes);
            try
            {
                SafeFile.Exclusive(path, () =>
                {
                    var disk = new Dictionary<string, string>(StringComparer.Ordinal);
                    Read(disk);
                    Apply(disk, changes);
                    SafeFile.WriteAllLines(path, disk.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Key + "=" + v.Value));
                    return true;
                });
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // gilt dann nur bis zum Beenden
        }

        internal string Dok => Get("dok");
        internal string Zone => Get("zone");
        /// <summary>Cabrillo: HIGH, LOW, QRP oder leer.</summary>
        internal string Power => Get("leistung");
        /// <summary>Cabrillo: ASSISTED, NON-ASSISTED oder leer.</summary>
        internal string Assisted => Get("hilfe");
        internal string Name => Get("name");
        internal string Contest => Get("contest");
        /// <summary>Angaben für die Cabrillo-Datei vollständig?</summary>
        internal bool ReadyForFile => Power.Length > 0 && Assisted.Length > 0;
        /// <summary>Eigene Angabe, die der Contest braucht: DOK oder CQ-Zone, sonst leer.</summary>
        internal string Own(Contest c) => c.Exchange switch { Exchange.Dok => Dok, Exchange.CqZone => Zone, _ => "" };

        private static readonly (string Title, string Call, string Search)[] Defaults =
        {
            ("CQ", "CQ TEST {MYCALL} {MYCALL} CQ", "CQ TEST {MYCALL} {MYCALL} CQ"),
            ("Austausch", "{CALL} {EXCH} {CALL}", "{CALL} TU {EXCH} {MYCALL}"),
            ("TU + ins Log", "{CALL} TU {MYCALL} CQ", ""),
            ("Mein Rufzeichen", "{MYCALL} {MYCALL}", "{MYCALL} {MYCALL}"),
            ("Nochmal?", "AGN AGN", "AGN AGN"),
            ("Nummer?", "NR? NR?", "NR? NR?"),
            ("Schon gearbeitet", "{CALL} QSO B4 {MYCALL}", "{CALL} QSO B4 {MYCALL}"),
            ("Frei", "", "")
        };

        internal static string Default(int number, bool search) => search ? Defaults[number - 1].Search : Defaults[number - 1].Call;
        private static string TextKey(int number, bool search) => (search ? "suche" : "ruf") + number.ToString(CultureInfo.InvariantCulture);

        internal ContestKey Key(int number, bool search)
        {
            string text = values.TryGetValue(TextKey(number, search), out var own) ? own : Default(number, search);
            bool logs = number == 3;
            return new ContestKey(number, logs && text.Length == 0 ? L.T("Ins Log") : L.T(Defaults[number - 1].Title), text, logs);
        }

        internal void SetKeys(bool search, IReadOnlyList<string> texts) =>
            Set(texts.Select((t, i) => (TextKey(i + 1, search), t.Trim() == Default(i + 1, search) ? null : (string?)t.Trim())).ToArray());

        /// <summary>Warum sich der Text nicht verwenden lässt; leer = in Ordnung.</summary>
        internal static string Problem(string text)
        {
            string plain = RttyContest.Fill(text, "", "", "", out _);
            if (plain.IndexOfAny(new[] { '{', '}' }) >= 0) return L.T("Platzhalter sind nur {MYCALL}, {CALL} und {EXCH}.");
            return RttyEncoder.Unsupported(plain) is { Length: > 0 } bad ? L.F("In RTTY nicht möglich: {0}", bad) : "";
        }
    }

    /// <summary>
    /// Stand des gewählten Contests. Während des Contests kommt alles aus dem Logbuch, so stimmt die Nummer auch nach einem Neustart und mit mehreren Fenstern.
    /// Davor, danach und mit simuliertem Gerät sind es Übungskontakte: Sie zählen nur bis zum Beenden und tragen keine Contest-Kennung.
    /// </summary>
    internal sealed class ContestState
    {
        /// <summary>Kontakte aus dem Logbuch ab einem Zeitpunkt.</summary>
        internal Func<DateTime, IEnumerable<QsoRecord>> Logbook = _ => Array.Empty<QsoRecord>();
        /// <summary>Ins Logbuch eintragen.</summary>
        internal Action<QsoRecord> Save = _ => { };
        internal Func<bool> Simulation = () => false;
        internal Func<DateTime> Now = () => TimeSync.UtcNow.UtcDateTime;
        private readonly List<QsoRecord> practice = new();

        internal Contest Contest { get; private set; } = RttyContest.All[0];
        internal Occurrence Occurrence { get; private set; } = null!;
        /// <summary>Kontakte des Contests bzw. der Übung, der Reihe nach.</summary>
        internal List<QsoRecord> Contacts { get; private set; } = new();
        /// <summary>Kontakte zählen jetzt für den Contest.</summary>
        internal bool Counts => !Simulation() && Occurrence.Running(Now());
        /// <summary>Gezeigt wird das Log eines echten Contests, nicht die Übung.</summary>
        internal bool Real { get; private set; }

        internal void Choose(Contest c) { Contest = c; practice.Clear(); Refresh(); }

        internal void Refresh()
        {
            var now = Now();
            bool sim = Simulation();
            var log = sim ? new List<QsoRecord>() : Logbook(now.AddDays(-20)).Where(r => r["CONTEST_ID"] == Contest.LogName).ToList();
            Occurrence = RttyContest.Current(Contest, now, o => RttyContest.Of(o, log).Count > 0);
            Contacts = RttyContest.Of(Occurrence, log);
            Real = !sim && (Contacts.Count > 0 || Occurrence.Running(now));
            if (!Real) Contacts = practice.ToList();
        }

        internal int Next => RttyContest.Next(Contest, Contacts);

        /// <summary>Jede Station zählt je Band einmal.</summary>
        internal QsoRecord? Worked(string call, string band) => band.Length == 0 ? null : Contacts.LastOrDefault(r => r.Band == band && string.Equals(r.Call, call, StringComparison.OrdinalIgnoreCase));

        internal void Add(QsoRecord r)
        {
            if (!Counts) practice.Add(r);
            Save(r);
            Refresh();
        }
    }
}
