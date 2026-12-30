// Selbsttest „Logbuch“: ADIF lesen und schreiben, Kontakte erkennen, Datei mit mehreren Fenstern, Reiter. Benutzt nur Dateien im Temp-Ordner.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Ft991aBackup.Digital;

namespace Ft991aBackup.Logbook;

internal static class LogbookSelfTest
{
    private const string Me = "W9XYZ";
    private static readonly DateTime T0 = new(2026, 12, 29, 18, 0, 0, DateTimeKind.Utc);
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        if (!condition) { ok = false; log.WriteLine("  Logbuch FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        string keep = TxGuard.Callsign, dir = Path.Combine(Path.GetTempPath(), "trx-logbuch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            TxGuard.SetCallsign(Me);
            Format();
            Tracker();
            Store(dir);
            if (OperatingSystem.IsWindows()) { Page(dir); Digital(); Worked(dir); }
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally
        {
            TxGuard.SetCallsign(keep);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
        log.WriteLine("Logbuch: ADIF, Kontakte erkennen, gemeinsame Datei, Ausgabe und Einlesen " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static QsoRecord Q(string call, int minute = 0, string mode = "FT8", long hz = 14075240)
        => new() { Call = call, Start = T0.AddMinutes(minute), FrequencyHz = hz, Mode = mode };

    private static void Format()
    {
        var r = Q("K1ABC", mode: "FT4");
        r["COMMENT"] = "Grüße aus Köln – André <73>";
        r["RST_SENT"] = "-09";
        string own = Adif.Format([r], false), other = Adif.Format([r], true);
        var back = Adif.Parse(own, out int damaged);
        Check(damaged == 0 && back.Count == 1 && back[0]["COMMENT"] == r["COMMENT"] && back[0].Start == T0 && back[0].FrequencyHz == 14075240 && back[0].Mode == "FT4", "eigene Datei");
        Check(other.All(c => c < 127) && Adif.Parse(other, out _)[0]["COMMENT"] == "Gruesse aus Koeln ? Andre <73>", "Ausgabe nur ASCII");
        Check(other.Contains("<MODE:4>MFSK <SUBMODE:3>FT4 ") && other.Contains("<BAND:3>20m <FREQ:8>14.07524 ") && other.Contains("<QSO_DATE:8>20261229 <TIME_ON:6>180000 ") && other.Contains("<EOH>"), "ADIF-Felder");
        r.Id = "abc"; r[QsoRecord.ExportedField] = "x";
        Check(!Adif.Format([r], true).Contains("APP_TRX") && Adif.Format([r], false).Contains("<APP_TRXMANAGER_ID:3>abc"), "eigene Felder nur im Logbuch");
        foreach (var mode in Adif.Modes) Check(new QsoRecord { Mode = mode }.Mode == mode, "Betriebsart " + mode);
        // Länge in Bytes statt Zeichen, ohne Kopf, kleine Buchstaben, Typangabe, kurze Zeit, fremdes Feld
        var foreign = Adif.Parse("<call:5>g4abc<qso_date:8:D>20261229<time_on:4>1805<band:3>40M<mode:2>CW<name:6>Jürg <x_test:1>1<eor>", out damaged);
        Check(damaged == 0 && foreign.Count == 1 && foreign[0]["NAME"] == "Jürg" && foreign[0].Start == T0.AddMinutes(5) && foreign[0].Band == "40m" && foreign[0]["X_TEST"] == "1", "fremde Datei");
        var latin = Adif.Decode(Encoding.Latin1.GetBytes("<name:4>Jürg<eor>"));
        Check(Adif.Parse(latin, out _)[0]["NAME"] == "Jürg", "Latin-1");
        Check(Adif.Parse("Kopf ohne Ende <call:5>K1ABC<eor>", out damaged).Count == 0 && damaged == 1, "Kopf ohne Ende");
        Check(Adif.Parse("<call:5>K1ABC<eor><call:99>G4ABC", out damaged).Count == 1 && damaged == 1, "abgeschnitten");
        Check(Adif.Parse("<call:5>K1ABC<eor><call:5>G4ABC", out damaged).Count == 1 && damaged == 1, "letzter Kontakt ohne Ende");
        Check(Adif.BandOf(7074000) == "40m" && Adif.BandOf(145500000) == "2m" && Adif.BandOf(433500000) == "70cm" && Adif.BandOf(6000000) == "", "Bänder");
        Check(Adif.FromRigMode("CW-U") == "CW" && Adif.FromRigMode("USB") == "USB" && Adif.FromRigMode("RTTY-LSB") == "RTTY" && Adif.FromRigMode("DATA-USB") == "", "Betriebsart vom Gerät");
    }

    private static void Tracker()
    {
        var done = new List<QsoRecord>();
        int s = 0;
        var t = new ContactTracker();
        t.Completed += done.Add;
        void Tx(string m, long hz = 14075500) => t.Ftx("FT8", m, true, T0.AddSeconds(s += 15), hz, Me);
        void Rx(string m, long hz = 14074000) => t.Ftx("FT8", m, false, T0.AddSeconds(s += 15), hz, Me);
        // Ich antworte auf CQ
        Rx("CQ K1ABC FN42"); Tx("K1ABC W9XYZ JO31"); Rx("W9XYZ K1ABC -12"); Rx("G4ABC K1ABC RR73"); Tx("K1ABC W9XYZ R-09");
        Check(done.Count == 0, "vor der Bestätigung kein Eintrag");
        Rx("W9XYZ K1ABC RR73");
        Check(done.Count == 1 && done[0] is { Call: "K1ABC", Band: "20m", Mode: "FT8", FrequencyHz: 14075500 } a && a["RST_SENT"] == "-09" && a["RST_RCVD"] == "-12" && a["GRIDSQUARE"] == "FN42"
            && a.Start == T0.AddSeconds(30) && a.End == T0.AddSeconds(90), "Antwort auf CQ");
        Tx("K1ABC W9XYZ 73"); Rx("W9XYZ K1ABC RR73"); Rx("W9XYZ K1ABC 73"); Tx("K1ABC W9XYZ 73");
        Check(done.Count == 1, "Wiederholungen zählen nicht");
        // Ich werde gerufen; mein RR73 genügt
        Rx("W9XYZ G4ABC IO91"); Tx("G4ABC W9XYZ +03"); Rx("W9XYZ G4ABC R-05"); Tx("G4ABC W9XYZ RR73");
        Check(done.Count == 2 && done[1]["RST_SENT"] == "+03" && done[1]["RST_RCVD"] == "-05" && done[1]["GRIDSQUARE"] == "IO91", "gerufen worden");
        Rx("W9XYZ G4ABC R-05"); Tx("G4ABC W9XYZ RR73");
        Check(done.Count == 2, "wiederholtes RR73");
        // Abbruch, fremde Kontakte, freier Text
        Tx("OH8XYZ W9XYZ JO31"); Tx("OH8XYZ W9XYZ JO31"); Rx("W9XYZ SP2WMU JO92"); Rx("EA8XYZ SP2WMU RR73"); Tx("TNX BOB 73"); Tx("SP2WMU W9XYZ 73");
        Check(done.Count == 2, "unvollständige Kontakte");
        // dieselbe Station auf einem anderen Band
        Tx("K1ABC W9XYZ JO31", 7075000); Rx("W9XYZ K1ABC -01", 7074000); Tx("K1ABC W9XYZ R+01", 7075000); Tx("K1ABC W9XYZ 73", 7075000);
        Check(done.Count == 3 && done[2] is { Band: "40m" }, "anderes Band");
        // Klartext
        t.Text("PSK31", "OH8XYZ DE W9XYZ W9XYZ PSE K", "OH8XYZ", T0, 7070000);
        t.Text("PSK31", "OH8XYZ DE W9XYZ UR RST 579 579", "OH8XYZ", T0.AddMinutes(1), 7070000);
        t.Text("PSK31", "CQ DE W9XYZ 73", "OH8XYZ", T0.AddMinutes(1), 7070000);
        Check(done.Count == 3, "Klartext vor 73");
        t.Text("PSK31", "OH8XYZ DE W9XYZ TNX QSO 73 73", "OH8XYZ", T0.AddMinutes(2), 7070000);
        t.Text("PSK31", "OH8XYZ DE W9XYZ 73", "OH8XYZ", T0.AddMinutes(3), 7070000);
        Check(done.Count == 4 && done[3] is { Mode: "PSK31", Band: "40m" } p && p["RST_SENT"] == "579" && p["RST_RCVD"] == "", "Klartext mit 73");
    }

    private static void Store(string dir)
    {
        var a = new LogStore(Path.Combine(dir, "logbuch.adi"));
        var b = new LogStore(a.FilePath); // zweites Fenster
        Check(a.Load().Count == 0 && a.Add(Q("K1ABC")) && !b.Add(Q("k1abc", 5)) && b.Add(Q("K1ABC", 11)) && b.Add(Q("K1ABC", 0, "FT4")) && a.Load().Count == 3, "eintragen, doppelte erkennen");
        Parallel.For(0, 40, i => (i % 2 == 0 ? a : b).Add(Q("G" + i + "ABC")));
        Check(a.Load().Count == 43 && a.Load().Select(r => r.Id).Distinct().Count() == 43, "zwei Fenster gleichzeitig");
        var one = b.Load()[0];
        a.MarkExported(a.Load());
        Check(b.Load().All(r => r.Exported), "als ausgegeben gekennzeichnet");
        var first = one.Clone(); // Stand beim Öffnen des Dialogs, in beiden Fenstern
        one["NAME"] = "Jürgen";
        Check(a.Update(one, first).Result == UpdateResult.Saved && b.Load().Count(r => !r.Exported) == 1 && b.Load().Single(r => r.Id == one.Id)["NAME"] == "Jürgen", "geändert: wieder neu");
        // das zweite Fenster hatte denselben Kontakt noch im alten Stand offen
        var late = first.Clone();
        late["COMMENT"] = "aus Fenster 2";
        var (clash, kept) = b.Update(late, first);
        Check(clash == UpdateResult.Conflict && kept?["NAME"] == "Jürgen" && a.Load().Single(r => r.Id == one.Id) is { } still && still["NAME"] == "Jürgen" && still["COMMENT"] == "", "gleichzeitig geändert: nichts überschrieben");
        a.MarkExported(a.Load().Where(r => r.Id == one.Id));
        Check(b.Update(one, first).Result == UpdateResult.Saved && b.Update(late, one).Result == UpdateResult.Saved, "gleiche Korrektur und bloßes Ausgeben sind kein Konflikt");
        a.MarkExported([Q("X")]);
        Check(a.Delete([one.Id]) == 1 && b.Update(one, late).Result == UpdateResult.Deleted && b.Load().Count == 42, "gelöscht");
        Check(File.Exists(a.BackupPath), "Tagessicherung");
        // beschädigte Datei: Kopie behalten, lesbaren Rest weiterführen
        var c = new LogStore(Path.Combine(dir, "defekt.adi"));
        File.WriteAllText(c.FilePath, "Kopf<EOH><CALL:5>K1ABC<EOR><CALL:50>G4");
        Check(c.Add(Q("OH8XYZ")) && c.Load().Count == 2 && Directory.GetFiles(dir, "defekt-beschaedigt-*.adi").Length == 1, "beschädigte Datei");
        // leere Datei (Absturz beim Schreiben): Tagessicherung bleibt und füllt das Logbuch wieder; ebenso eine Datei voller Nullen und eine abgeschnittene
        foreach (var (name, content) in new[] { ("leer", ""), ("nullen", new string('\0', 500)), ("halb", "Kopf<EOH><CALL:5>EA8XY") })
        {
            var x = new LogStore(Path.Combine(dir, name + ".adi"));
            x.Add(Q("K1ABC")); x.Add(Q("G4ABC"));
            string good = File.ReadAllText(x.FilePath);
            File.WriteAllText(x.BackupPath, good);
            File.WriteAllText(x.FilePath, content);
            Check(x.Load().Count == 2 && x.Damage is { Unreadable: > 0, Recovered: 2 }, "verlorener Inhalt aus der Tagessicherung: " + name);
            Check(x.Add(Q("OH8XYZ")) && x.Load().Count == 3 && x.Damage == default && File.ReadAllText(x.BackupPath) == good, "Tagessicherung nicht durch beschädigte Datei ersetzt: " + name);
            Check(Directory.GetFiles(dir, name + "-beschaedigt-*.adi").Length == (content.Length > 0 ? 1 : 0), "beschädigte Fassung aufgehoben: " + name);
        }
        // Band fehlt, Frequenz steht da: trotzdem derselbe Kontakt
        var f = new LogStore(Path.Combine(dir, "ohneband.adi"));
        File.WriteAllText(f.FilePath, "<CALL:5>K1ABC<QSO_DATE:8>20261229<TIME_ON:6>180000<FREQ:8>14.07524<MODE:3>FT8<EOR>");
        Check(f.Load() is [{ Band: "20m" }] && !f.Add(Q("K1ABC")), "Band aus der Frequenz");
        // ohne Kennung: stabil über mehrere Lesevorgänge
        var e = new LogStore(Path.Combine(dir, "fremd.adi"));
        File.WriteAllText(e.FilePath, "<CALL:5>K1ABC<EOR><CALL:5>K1ABC<EOR>");
        Check(e.Load().Select(r => r.Id).SequenceEqual(e.Load().Select(r => r.Id)) && e.Load().Select(r => r.Id).Distinct().Count() == 2, "Kennungen");
    }

    private static void Page(string dir)
    {
        bool simulated = false;
        var store = new LogStore(Path.Combine(dir, "reiter.adi"));
        using var page = new LogbookPage(new RigControl(() => null), () => simulated, store) { Width = 1100, Height = 500 };
        var messages = new List<string>();
        page.Info += (text, problem) => messages.Add((problem ? "!" : "") + text);
        page.ApplyTheme();
        page.Record(Q("K1ABC"));
        simulated = true;
        page.Record(Q("G4ABC"));
        simulated = false;
        Check(store.Load() is [{ Call: "K1ABC" } r] && r["STATION_CALLSIGN"] == Me && r["MY_RIG"].Length > 0 && messages.Count == 2 && !messages.Any(m => m[0] == '!'), "Eintrag aus Digital, Simulation nicht");
        page.Record(Q("OH8XYZ", 20));
        Check(page.TestList("") == (2, "OH8XYZ") && page.TestList("k1a 20m") == (1, "K1ABC") && page.TestList("xx") == (0, ""), "Liste und Suche");
        page.TestList("");
        // Konflikt beim Bearbeiten: Nachfrage nennt beide Fassungen; „Nein“ lässt das Logbuch, „Ja“ überschreibt
        var opened = store.Load()[0]; var there = opened.Clone(); var mine = opened.Clone();
        there["NAME"] = "Anna"; mine["NAME"] = "Hanna";
        store.Update(there, opened);
        string asked = "";
        Check(page.SaveEdit(mine, opened, text => { asked = text; return false; }) == UpdateResult.Conflict && asked.Contains("Anna") && asked.Contains("Hanna") && !asked.Contains("QTH") && store.Load()[0]["NAME"] == "Anna", "Konflikt: Fassung im Logbuch behalten");
        Check(page.SaveEdit(mine, opened, _ => true) == UpdateResult.Saved && store.Load()[0]["NAME"] == "Hanna", "Konflikt: überschreiben");
        string file = Path.Combine(dir, "aus.adi");
        Check(page.ExportTo(file, true) == 2 && page.ExportTo(Path.Combine(dir, "leer.adi"), true) == 0 && page.ExportTo(Path.Combine(dir, "alle.adi"), false) == 2, "ausgeben: neue, alle");
        try { page.ExportTo(store.FilePath, false); Check(false, "Logbuchdatei überschrieben"); } catch (IOException) { }
        Check(page.ImportFrom(file) == (0, 2, 0), "einlesen: schon vorhanden");
        var other = new LogStore(Path.Combine(dir, "anderer.adi"));
        using var second = new LogbookPage(new RigControl(() => null), () => false, other);
        File.AppendAllText(file, "<CALL:5>G4ABC<EOR>");
        Check(second.ImportFrom(file) == (2, 0, 1) && other.Load().All(x => !x.Exported), "einlesen in leeres Logbuch, unvollständige übergangen");

        // Datei gesperrt: nichts geht verloren
        messages.Clear();
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) page.Record(Q("EA8XYZ"));
        Check(messages is [{ } m1] && m1[0] == '!' && store.Load().Count == 2, "gesperrte Datei gemeldet");
        page.Record(Q("SP2WMU"));
        Check(store.Load().Count == 4, "nach der Sperre nachgetragen");

        var source = Q("K1ABC");
        source.End = T0.AddMinutes(2);
        source.Start = T0.AddSeconds(17);
        using var d = new LogEntryDialog(source, false);
        Check(d.TestRead("K1ABC", "29.12.2026 18:00", (14.07524m).ToString("0.000###", System.Globalization.CultureInfo.CurrentCulture), "FT8", out _) is { } same && same.Start == source.Start && same.FrequencyHz == source.FrequencyHz, "Dialog: Unverändertes bleibt");
        Check(d.TestRead("DL/K1ABC", "29.12.2026 19:00", "7,1", "LSB", out _) is { Band: "40m", Mode: "LSB", Call: "DL/K1ABC" } moved && moved.End == T0.AddHours(1).AddSeconds(103), "Dialog: geändert");
        Check(d.TestRead("ABC", "29.12.2026 19:00", "7,1", "LSB", out var p1) is null && p1.Length > 0 && d.TestRead("K1ABC", "gestern", "7,1", "LSB", out _) is null && d.TestRead("K1ABC", "29.12.2026 19:00", "6,1", "LSB", out _) is null, "Dialog: ungültige Angaben");
    }

    /// <summary>Warnung beim Anruf einer Station, die vor Kurzem auf demselben Band im Logbuch steht.</summary>
    private static void Worked(string dir)
    {
        var store = new LogStore(Path.Combine(dir, "gearbeitet.adi"));
        var now = DateTime.UtcNow;
        foreach (var (call, days, hz, mode) in new[] { ("K1ABC", 2.0, 7075000L, "FT4"), ("K1ABC", 5, 7075000, "FT8"), ("G4ABC", 1, 14075000, "FT8"), ("OH8XYZ", 7.1, 7075000, "FT8"), ("EA8XYZ", 6.9, 7050000, "LSB") })
            store.Add(new QsoRecord { Call = call, Start = now.AddDays(-days), FrequencyHz = hz, Mode = mode });
        var rig = new RigControl(() => null);
        using var book = new LogbookPage(rig, () => false, store);
        Check(book.WorkedBefore("K1ABC", "40m") is { Mode: "FT4" }, "schon gearbeitet: jüngster Kontakt");
        Check(book.WorkedBefore("G4ABC", "40m") is null && book.WorkedBefore("OH8XYZ", "40m") is null && book.WorkedBefore("EA8XYZ", "40m") is { Mode: "LSB" }, "schon gearbeitet: Band und sieben Tage");
        using var page = new DigitalPage(rig) { Width = 1460, Height = 700 };
        page.WorkedBefore = book.WorkedBefore;
        page.TestSelect("FT8");
        bool Warns(string message)
        {
            page.TestClick(new FtxSpot("FT8", DateTimeOffset.UtcNow, -9, 0, 1500, message));
            return page.TransmitBar.StatusText.StartsWith(L.F("Schon gearbeitet: {0} am {1} UTC auf {2} in {3}. „Senden“ ruft trotzdem an.", "|", "", "", "").Split('|')[0], StringComparison.Ordinal);
        }
        Check(!Warns("CQ K1ABC FN42"), "ohne bekanntes Band keine Warnung");
        rig.OnStatus(new RadioStatus { Valid = true, FrequencyHz = 7074000, Mode = 'C' });
        Check(Warns("CQ K1ABC FN42") && page.TransmitBar.StatusText.Contains("40m") && page.TransmitBar.StatusText.Contains("FT4") && page.TransmitBar.Prepared.Text.StartsWith("K1ABC W9XYZ", StringComparison.Ordinal), "Warnung beim Klick auf CQ, Antwort trotzdem vorbereitet");
        Check(!Warns("CQ G4ABC IO91") && !Warns("CQ OH8XYZ KP34"), "keine Warnung: anderes Band, länger her");
        Check(!Warns("W9XYZ K1ABC -12"), "keine Warnung, wenn die Station mich ruft");
        new LogStore(store.FilePath).Add(new QsoRecord { Call = "G4ABC", Start = now, FrequencyHz = 7075000, Mode = "FT8" });
        File.SetLastWriteTimeUtc(store.FilePath, DateTime.UtcNow.AddSeconds(2)); // grobe Zeitstempel mancher Dateisysteme
        Check(Warns("CQ G4ABC IO91"), "Kontakt aus dem anderen Fenster zählt");
    }

    /// <summary>Durchgang im Reiter Digital bis zum fertigen Kontakt. Es wird nie gesendet.</summary>
    private static void Digital()
    {
        using var page = new DigitalPage(new RigControl(() => null)) { Width = 1460, Height = 700 };
        var done = new List<QsoRecord>();
        page.Contacts.Completed += done.Add;
        page.TestSelect("FT8");
        void Rx(string m, int s) => page.TestReceive(new FtxSpot("FT8", new DateTimeOffset(DateTime.UtcNow.AddSeconds(s)), -9, 0, 1500, m));
        Rx("CQ K1ABC FN42", -60);
        page.TestSent("K1ABC W9XYZ R-09");
        Rx("W9XYZ K1ABC -12", 0);
        Check(done.Count == 0, "Reiter Digital: noch nicht fertig");
        Rx("W9XYZ K1ABC RR73", 0);
        page.TestSent("K1ABC W9XYZ 73");
        Check(done is [{ Call: "K1ABC", Mode: "FT8" } r] && r["GRIDSQUARE"] == "FN42" && r["RST_SENT"] == "-09" && r["RST_RCVD"] == "-12", "Reiter Digital: fertiger Kontakt");
    }
}
