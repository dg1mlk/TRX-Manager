using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Ft991aBackup
{
    /// <summary>
    /// Liste aller Selbsttests. „--selftest“ führt alle nacheinander aus, „--selftest 2/5“ nur die Prüfungen der Gruppe 2.
    /// Auf GitHub laufen die Gruppen gleichzeitig auf eigenen Rechnern (release.yml). Neue Prüfung: hier eine Zeile mit einer Gruppe,
    /// am besten der bisher schnellsten; die Dauer steht am Ende jedes Laufs.
    /// </summary>
    internal static class SelfTestPlan
    {
        private sealed record Part(int Group, string Name, Func<TextWriter, bool> Run);

        private static readonly Part[] Parts =
        {
            // Datensicherung, Speicherkanäle, Live-Funktionen, KW-Hörplan, Hilfe, Sprachen, Programmsymbol
            new(2, "Grundlagen", o => Program.SelfTestBasics()),
            // DX-Cluster (Parser, Bandplan, Gerätesteuerung, Anmeldung) und digitale Decoder (synthetische Signale)
            new(3, "DX-Cluster", DxSelfTest.Run),
            new(5, "Digital", Digital.DigitalSelfTest.Run),
            // Icom CI-V (IC-7300/IC-705/IC-7110): Rahmen, BCD, Betriebsarten, Sendesperre, Simulation; FT-991A bleibt Standard
            new(4, "CI-V", CivSelfTest.Run),
            // Kenwood TS-590S: Betriebsarten, Messwerte, Sendesperre, Simulation, Sicherung
            new(1, "Kenwood", KenwoodSelfTest.Run),
            // Menülisten aller Geräte (Bezeichnungen und Klartextwerte im Reiter Menü-Einstellungen)
            new(1, "Menülisten", RigMenuSelfTest.Run),
            new(3, "Menüänderungen", MenuChangesSelfTest.Run),
            new(3, "Feste Scope-Bereiche", ScopeEdgeSelfTest.Run),
            new(1, "Filter digital", DigitalFilterSelfTest.Run),
            new(1, "Kanäle übertragen", MemoryTransferSelfTest.Run),
            new(3, "Mehrere Fenster", MultiWindowSelfTest.Run),
            new(1, "Lesen mit Anzeige", BackupFeedSelfTest.Run),
            new(2, "Speicherliste", LiveMemorySelfTest.Run),
            new(1, "Normalfrequenz", FrequencyCheckSelfTest.Run),
            new(4, "Robustheit", RobustSelfTest.Run),
            new(4, "Verbindung und Senden", ConnectionSelfTest.Run),
            new(1, "Betriebsarten", ModesSelfTest.Run),
            new(1, "Relaiskennung", RelaySelfTest.Run),
            new(3, "Zeichnen", RedrawSelfTest.Run),
            new(2, "Statuszeile digital", Digital.StatusTextSelfTest.Run),
            new(2, "Live-Reiter", LiveAudioSelfTest.Run),
            new(2, "Sprachprozessor", ProcessorSelfTest.Run),
            new(5, "Abstimmzeile", TuningSelfTest.Run),
            // Senden in digitalen Betriebsarten: nur simulierte Geräte, nichts geht auf Sendung
            new(3, "Senden", Digital.TransmitSelfTest.Run),
            new(4, "Senden: Takt", Digital.TransmitSelfTest.RunTiming),
            new(1, "Senden: WSPR-Serie", Digital.TransmitSelfTest.RunWsprSeries),
            new(2, "Rufe beantworten", Digital.QsoSelfTest.Run),
            new(1, "Sonderrufzeichen", Digital.SpecialCallSelfTest.Run),
            new(2, "DXpedition", Digital.DxpeditionSelfTest.Run),
            new(5, "Suchlauf", ChannelScanSelfTest.Run),
            new(5, "JS8", Digital.Js8SelfTest.Run),
            new(1, "WSPR-Rapporte", Digital.WsprReportsSelfTest.Run),
            new(1, "Logbuch", Logbook.LogbookSelfTest.Run),
            new(1, "Netz", NetworkSelfTest.Run),
            new(1, "Eigene Station", OwnStationSelfTest.Run),
            new(1, "Fensterlage", WindowPlacementSelfTest.Run),
            new(1, "Wachhalten", KeepAwakeSelfTest.Run),
            // alle Reiter in den üblichen Fenstergrößen und allen Sprachen: nichts abgeschnitten
            new(1, "Fenstergrößen", WindowSizesSelfTest.Run),
            // Satelliten: Bahnrechnung, Dopplerkorrektur, Daten, Seite mit simuliertem Gerät
            new(1, "Satelliten", Satellites.SatelliteSelfTest.Run),
            // Conteste: Termine gegen die Angaben der Veranstalter, Filter, Merkliste, Band einstellen
            new(1, "Conteste", Contests.ContestSelfTest.Run),
            // RTTY-Contest-Modus: Austausch, Nummer, Log, Cabrillo, F-Tasten mit simuliertem Gerät
            new(1, "RTTY-Contest", Contests.RttyContestSelfTest.Run),
            new(1, "Bildfenster", Digital.ImageViewSelfTest.Run),
            new(1, "Bilder ablegen", Digital.ImageArchiveSelfTest.Run),
            // SSTV: Verfahren von Hand, Einstieg mitten im Bild
            new(4, "SSTV-Empfang", Digital.SstvReceiveSelfTest.Run),
            new(5, "Baken mitlesen", Digital.BeaconCwSelfTest.Run)
        };

        /// <summary>which: null = alle, sonst „Gruppe/Anzahl“. Stimmt die Anzahl nicht mit der Liste überein, schlägt der Lauf fehl, damit keine Gruppe unbemerkt fehlt.</summary>
        internal static int Run(string which, TextWriter o)
        {
            int count = Parts.Max(p => p.Group);
            if (Enumerable.Range(1, count).Any(g => Parts.All(p => p.Group != g)) || Parts.Any(p => p.Group < 1) || Parts.Select(p => p.Name).Distinct().Count() != Parts.Length)
            { o.WriteLine("SELFTEST FEHLER: Gruppen in SelfTestPlan nicht lückenlos oder Name doppelt"); return 1; }
            int group = 0;
            if (which != null && (which.Split('/') is not [var g1, var n1] || !int.TryParse(g1, out group) || !int.TryParse(n1, out int n) || n != count || group < 1 || group > count))
            { o.WriteLine("SELFTEST FEHLER: „" + which + "“ passt nicht, es gibt " + count + " Gruppen"); return 1; }

            // Eigene leere Ordner statt der echten: Gespeichertes (Mikrofon, WLAN-Anschluss, Abgleich …) darf kein Ergebnis ändern und der Selbsttest nichts davon überschreiben
            string folder = Path.Combine(Path.GetTempPath(), "trx-selbsttest-" + Guid.NewGuid().ToString("N"));
            foreach (string name in new[] { "data", "docs" })
                typeof(AppPaths).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, Directory.CreateDirectory(Path.Combine(folder, name)).FullName);

            bool ok = true;
            var times = new System.Collections.Generic.List<string>();
            foreach (var part in Parts.Where(p => group == 0 || p.Group == group))
            {
                var watch = Stopwatch.StartNew();
                bool good;
                try { good = part.Run(o); }
                catch (Exception ex) { good = false; o.WriteLine(ex); }
                if (!good) o.WriteLine("SELFTEST FEHLER in: " + part.Name);
                ok &= good;
                times.Add("Dauer " + part.Name + ": " + watch.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s");
            }
            try { Directory.Delete(folder, true); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            foreach (string t in times) o.WriteLine(t);
            // Nur der vollständige Lauf meldet „SELFTEST OK“
            o.WriteLine((group == 0 ? "SELFTEST" : "SELFTEST TEIL " + which) + (ok ? " OK" : " FEHLGESCHLAGEN"));
            return ok ? 0 : 1;
        }
    }
}
