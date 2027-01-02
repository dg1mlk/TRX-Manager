// Selbsttest des RTTY-Contest-Modus: Austausch, Nummer, Log, Cabrillo, Tasten. Gesendet wird nur an ein simuliertes Gerät ohne Tonausgabe.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Ft991aBackup.Digital;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Contests
{
    internal static class RttyContestSelfTest
    {
        private static TextWriter log = TextWriter.Null;
        private static bool ok;
        private static void Check(bool good, string message) { if (good) return; ok = false; log.WriteLine("FEHLER RTTY-Contest: " + message); }
        private static void Same(string now, string want, string what) => Check(now == want, $"{what}: „{now}“ statt „{want}“");
        private static Contest C(string id) => RttyContest.All.Single(c => c.Id == id);
        private static DateTime Utc(int month, int day, int hour, int minute) => new(2027, month, day, hour, minute, 0, DateTimeKind.Utc);

        public static bool Run(TextWriter output)
        {
            (log, ok) = (output, true);
            string keep = TxGuard.Callsign;
            try
            {
                TxGuard.SetCallsign("W9XYZ");
                Exchanges(); Texts(); Numbers(); File_(); Setup();
                if (OperatingSystem.IsWindows()) Window();
            }
            catch (Exception ex) { Check(false, ex.ToString()); }
            finally { TxGuard.SetCallsign(keep); }
            log.WriteLine("RTTY-Contest: Austausch, Nummer, Log, Cabrillo, F-Tasten " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Exchanges()
        {
            Check(RttyContest.All.Length == 7, $"{RttyContest.All.Length} Conteste statt 7");
            string Give(string id, string own = "") => RttyContest.OnAir(C(id), RttyContest.Given(C(id), 38, Utc(1, 2, 17, 49), own));
            Same(Give("arrl-rtty"), "599 038 038", "ARRL gegeben");
            Same(Give("bartg-sprint"), "038 038", "BARTG Sprint gegeben (ohne Rapport)");
            Same(Give("bartg"), "599 038 1749 038 1749", "BARTG HF gegeben");
            Same(Give("darc-rtty", "C12"), "599 C12 C12", "DARC gegeben");
            Same(Give("darc-rtty"), "", "DARC ohne DOK");
            Same(Give("cqww-rtty", "14"), "599 14 14", "CQ WW gegeben");
            foreach (var (id, typed, want) in new[]
            {
                ("arrl-rtty", "87", "087"), ("arrl-rtty", "ma", "MA"), ("arrl-rtty", "K1ABC", ""), ("wpx-rtty", "1234", "1234"), ("wpx-rtty", "MA", ""), ("bartg", "156 1749", "156 1749"), ("bartg", "156-1749", "156 1749"),
                ("bartg", "156", ""), ("bartg", "156 2560", ""), ("darc-rtty", "C12", "C12"), ("darc-rtty", "nm", "NM"), ("darc-rtty", "7", "007"), ("cqww-rtty", "5 MA", "05 MA"), ("cqww-rtty", "14", "14"), ("cqww-rtty", "41", ""), ("bartg-sprint", "", "")
            }) Same(RttyContest.Received(C(id), typed), want, $"{id} erhalten „{typed}“");
            Same(RttyContest.Take(C("bartg"), "1749", "156") ?? "-", "156 1749", "Uhrzeit ergänzt die Nummer");
            Same(RttyContest.Take(C("cqww-rtty"), "MA", "05") ?? "-", "05 MA", "Staat ergänzt die Zone");
            Check(RttyContest.Take(C("wpx-rtty"), "TEST", "") is null, "„TEST“ als Austausch angenommen");
            Check(RttyContest.NorthAmerica("K1ABC") && RttyContest.NorthAmerica("VE3XYZ") && !RttyContest.NorthAmerica("DL1ABC"), "USA und Kanada nicht erkannt");
        }

        private static void Texts()
        {
            Same(RttyContest.Fill("{CALL} {EXCH} {call}", "W9XYZ", "G4ABC", "599 001 001", out var missing), "G4ABC 599 001 001 G4ABC", "Platzhalter");
            Check(missing.Count == 0, "Platzhalter: fehlt angeblich etwas");
            RttyContest.Fill("{CALL} {EXCH}", "W9XYZ", "", "", out missing);
            Check(missing.SequenceEqual(new[] { "{CALL}", "{EXCH}" }), "fehlende Angaben nicht genannt");
            Same(ContestSetup.Problem("CQ {MYCALL}"), "", "gültiger Text");
            Check(ContestSetup.Problem("{NR}").Length > 0 && ContestSetup.Problem("Grüße €").Length > 0, "ungültiger Text angenommen");
            foreach (bool search in new[] { false, true }) for (int i = 1; i <= 8; i++) Same(ContestSetup.Problem(ContestSetup.Default(i, search)), "", $"Standardtext F{i}");
            Same(ContestFeed.CallIn("G4ABC."), "G4ABC", "Rufzeichen mit Punkt");
            Same(ContestFeed.CallIn("W9XYZ") + ContestFeed.CallIn("CQ") + ContestFeed.CallIn("087"), "", "eigenes Rufzeichen oder Text als Gegenstation");
        }

        /// <summary>Nummer und Doppelte kommen aus dem Logbuch; Übung und Simulation tragen keine Contest-Kennung.</summary>
        private static void Numbers()
        {
            var book = new List<QsoRecord>();
            var now = Utc(1, 2, 20, 0);
            bool simulation = false;
            ContestState New() => new() { Logbook = from => book.Where(r => r.Start >= from), Save = r => { if (!simulation) book.Add(r); }, Now = () => now, Simulation = () => simulation };
            QsoRecord Qso(ContestState s, string call, long hz = 14085000) => RttyContest.Record(s.Contest, s.Counts, call, "599", RttyContest.Number(s.Next), "042", hz, now);
            var state = New();
            state.Choose(C("arrl-rtty"));
            Check(state.Counts && state.Real && state.Next == 1, "laufender Contest beginnt nicht bei 1");
            state.Add(Qso(state, "G4ABC")); now = now.AddMinutes(1);
            state.Add(Qso(state, "DL1ABC")); now = now.AddMinutes(1);
            Check(state.Next == 3 && book[1]["CONTEST_ID"] == "ARRL-RTTY" && book[1]["STX"] == "2" && book[1]["STX_STRING"] == "002" && book[1]["SRX"] == "42", "Nummer oder ADIF-Felder falsch");
            Check(state.Worked("g4abc", "20m") is not null && state.Worked("G4ABC", "40m") is null && state.Worked("G4ABC", "") is null, "doppelte Station je Band falsch erkannt");
            book.RemoveAt(0);
            state = New(); state.Choose(C("arrl-rtty"));
            Check(state.Next == 3, "nach Löschen und Neustart wird eine Nummer doppelt vergeben");
            Check(New() is { } other && Chosen(other, "wpx-rtty").Next == 1, "Nummern verschiedener Conteste vermischt");
            now = Utc(1, 5, 10, 0);
            state.Refresh();
            Check(state.Real && !state.Counts && state.Contacts.Count == 1, "Log nach dem Ende nicht mehr da");
            now = Utc(1, 19, 10, 0);
            state.Refresh();
            Check(!state.Real && state.Contacts.Count == 0 && state.Occurrence.Start.Year == 2028, "altes Log bleibt für den nächsten Termin stehen");
            // Übung
            now = Utc(1, 2, 10, 0); book.Clear();
            state = New(); state.Choose(C("arrl-rtty"));
            state.Add(Qso(state, "G4ABC"));
            Check(!state.Real && state.Next == 2 && book.Single()["CONTEST_ID"].Length == 0, "Übung zählt für den Contest");
            now = Utc(1, 2, 18, 0);
            state.Refresh();
            Check(state.Counts && state.Next == 1, "Contest beginnt nach der Übung nicht bei 1");
            simulation = true;
            state.Refresh();
            Check(!state.Counts, "Simulation zählt");
        }
        private static ContestState Chosen(ContestState s, string id) { s.Choose(C(id)); return s; }

        private static void File_()
        {
            string dir = Directory.CreateTempSubdirectory("rtty-contest").FullName;
            try
            {
                var setup = new ContestSetup(Path.Combine(dir, "c.txt"));
                setup.Set(("leistung", "LOW"), ("hilfe", "NON-ASSISTED"), ("dok", "C12"), ("name", "Jörg"));
                var at = Utc(1, 2, 20, 6);
                string Of(string id, string given, string got, string call = "G4ABC", long hz = 14085300) => RttyContest.Cabrillo(C(id), setup, "W9XYZ", "JN58", new[] { RttyContest.Record(C(id), true, call, "589", given, got, hz, at) });
                string Qso(string text) => text.Split("\r\n").Single(l => l.StartsWith("QSO:", StringComparison.Ordinal));
                string arrl = Of("arrl-rtty", "012", "087");
                Check(arrl.StartsWith("START-OF-LOG: 3.0\r\nCONTEST: ARRL-RTTY\r\nCALLSIGN: W9XYZ\r\n", StringComparison.Ordinal) && arrl.EndsWith("END-OF-LOG:\r\n", StringComparison.Ordinal) && arrl.Contains("CATEGORY-POWER: LOW\r\n") && arrl.All(c => c < 128), "Kopf der Cabrillo-Datei falsch:\n" + arrl);
                string[] Fields(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                void Line(string id, string given, string got, string want) => Same(string.Join(' ', Fields(Qso(Of(id, given, got)))), want, "Cabrillo " + id);
                Line("arrl-rtty", "012", "087", "QSO: 14085 RY 2027-01-02 2006 W9XYZ 599 012 G4ABC 589 087");
                Line("bartg-sprint", "012", "087", "QSO: 14085 RY 2027-01-02 2006 W9XYZ 012 G4ABC 087");
                Line("bartg", "012 2006", "087 2005", "QSO: 14085 RY 2027-01-02 2006 W9XYZ 599 012 2006 G4ABC 589 087 2005");
                Line("darc-rtty", "C12", "NM", "QSO: 14085 RY 2027-01-02 2006 W9XYZ 599 C12 G4ABC 589 NM");
                Line("cqww-rtty", "14", "05 MA", "QSO: 14085 RY 2027-01-02 2006 W9XYZ 599 14 DX G4ABC 589 05 MA");
                Check(Of("darc-rtty", "C12", "NM").Contains("\r\nSPECIFIC: C12\r\n"), "DOK fehlt in der Datei des DARC");
            }
            finally { Directory.Delete(dir, true); }
        }

        private static void Setup()
        {
            string dir = Directory.CreateTempSubdirectory("rtty-contest").FullName;
            try
            {
                string path = Path.Combine(dir, "c.txt");
                var one = new ContestSetup(path);
                Check(!one.ReadyForFile && one.Dok.Length == 0 && one.Key(1, false).Text == "CQ TEST {MYCALL} {MYCALL} CQ" && one.Key(3, false).Logs && one.Key(3, true).Text.Length == 0, "Vorgaben falsch");
                var two = new ContestSetup(path);
                one.Set(("dok", "C12"));
                var texts = Enumerable.Range(1, 8).Select(i => ContestSetup.Default(i, false)).ToArray();
                texts[7] = "73 DE {MYCALL}"; texts[4] = "";
                two.SetKeys(false, texts);
                var read = new ContestSetup(path);
                Check(read.Dok == "C12" && read.Key(8, false).Text == "73 DE {MYCALL}" && read.Key(5, false).Text.Length == 0 && read.Key(5, true).Text.Length > 0, "Einstellungen zweier Fenster gehen verloren");
            }
            finally { Directory.Delete(dir, true); }
        }

        // ---------------------------------------------------------------- Fenster und Senden

        private static void Window()
        {
            using var ui = new UiContext();
            bool network = IcomNetAudio.Selected;
            var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14085000 };
            sim.Menus[128] = new byte[] { 5 };
            var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            var rig = new RigControl(() => live);
            using var form = new Form { ClientSize = new System.Drawing.Size(1200, 760), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-5000, 0) };
            bool Pump(Func<bool> done, int ms)
            {
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { Application.DoEvents(); if (done()) return true; }
                return false;
            }
            try
            {
                IcomNetAudio.Selected = true;
                var page = new DigitalPage(rig) { Automatic = false, Visible = true };
                form.Controls.Add(page);
                form.Show();
                live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
                live.Start();
                if (!Pump(() => rig.LastStatus is { Valid: true, DataMod: not null }, 10000)) { Check(false, "keine Gerätedaten"); return; }
                var spectrum = page.Spectrum.Parent;
                Check(!page.ContestKey(Keys.F1, false), "F1 gehört ohne Contest nicht der Hilfe");
                page.DemoRttyContest();
                Pump(() => rig.CurrentFrequencyHz == 14085000, 2000);
                var book = page.Contest.Contacts;
                var view = page.ContestView!;
                Check(page.ContestOn && page.Spectrum.Parent != spectrum, "Contest-Ansicht erscheint nicht");
                Check(view.Call.Text == "G4ABC" && view.Received.Text == "087" && view.GivenShown == "012", $"Klick übernimmt nicht: {view.Call.Text} {view.Received.Text} {view.GivenShown}");
                Check(view.Feed.Shown.SequenceEqual(new[] { "RX RYRY CQ TEST K1ABC K1ABC CQ", "RX CQ TEST G4ABC G4ABC CQ", "TX W9XYZ W9XYZ", "RX W9XYZ 599 087 087 G4ABC" }), "Empfang: " + string.Join(" / ", view.Feed.Shown));
                view.FeedClick("599");
                Check(view.Rst.Text == "599" && view.Received.Text == "087", "Rapport als Nummer übernommen");

                int sends = 0;
                string sent = "";
                page.TransmitBar.Transmitted += s => { sends++; sent = s.Text; };
                var hold = new ManualResetEventSlim(true);
                page.TransmitBar.OpenSink = _ => new TransmitSelfTest.FakeSink { OnPlay = cancel => WaitHandle.WaitAny(new[] { hold.WaitHandle, cancel.WaitHandle }, 15000) };
                bool Idle() => !page.TransmitBar.Active;

                // F2: Austausch, noch kein Log. Gehaltene Taste und Taste während der Sendung senden nicht noch einmal
                int before = page.Contest.Contacts.Count;
                hold.Reset();
                Check(page.ContestKey(Keys.F2, false) && page.TransmitBar.Active && view.Tile(2).On, "F2 sendet nicht sofort");
                Check(page.ContestKey(Keys.F2, true) && page.ContestKey(Keys.F1, false), "Taste nicht verbraucht");
                Check(Pump(() => sends == 1, 8000), "F2 kam nicht hinaus: " + page.TransmitBar.StatusText);
                hold.Set();
                Check(Pump(Idle, 8000) && sends == 1 && sent == "G4ABC 599 012 012 G4ABC" && page.Contest.Contacts.Count == before, $"F2: {sends} Sendungen, „{sent}“");
                Pump(() => false, 300);
                Check(sends == 1 && page.TransmitBar.Prepared.Text.Length == 0, "nach der Sendung ging noch etwas hinaus oder blieb stehen");

                // F3 mit Esc: nicht im Log, Angaben bleiben
                hold.Reset();
                page.ContestKey(Keys.F3, false);
                Check(Pump(() => sends == 2, 8000), "F3 kam nicht hinaus: " + page.TransmitBar.StatusText);
                page.StopTransmission();
                Check(Pump(Idle, 8000) && page.Contest.Contacts.Count == before && view.Call.Text == "G4ABC", "angehaltene Sendung steht im Log");

                // F3 ganz gesendet: einmal im Log, Felder leer, Nummer weiter
                hold.Set();
                page.ContestKey(Keys.F3, false);
                Check(Pump(() => sends == 3 && Idle(), 10000) && Pump(() => page.Contest.Contacts.Count == before + 1, 2000), $"F3 trägt nicht ein: {page.TransmitBar.StatusText}");
                var done = page.Contest.Contacts.Last();
                Check(done.Call == "G4ABC" && RttyContest.Sent(done) == "012" && RttyContest.Got(done) == "087" && done.Band == "20m" && done["CONTEST_ID"] == "ARRL-RTTY", "Kontakt falsch eingetragen");
                Check(view.Call.TextLength == 0 && view.Received.TextLength == 0 && view.GivenShown == "013", "Felder nach dem Kontakt nicht frei");

                // Ohne Angaben geht nichts hinaus
                page.ContestKey(Keys.F2, false); page.ContestKey(Keys.F3, false); page.ContestKey(Keys.F8, false);
                view.Call.Text = "DL1ABC";
                page.ContestKey(Keys.F3, false);
                Pump(() => false, 200);
                Check(sends == 3 && Idle() && page.Contest.Contacts.Count == before + 1, "gesendet, obwohl Angaben fehlen");

                // Strg + Enter trägt ohne Sendung ein, aber nicht zweimal
                view.Received.Text = "9";
                page.ContestKey(Keys.Control | Keys.Enter, false);
                view.Call.Text = "DL1ABC"; view.Received.Text = "9";
                Check(view.AboutShown.StartsWith('⚠'), "keine Warnung vor doppelter Station");
                page.ContestKey(Keys.Control | Keys.Enter, false);
                Check(sends == 3 && page.Contest.Contacts.Count == before + 2, $"Strg + Enter: {page.Contest.Contacts.Count - before} statt 2 neue Kontakte");

                // Andere Betriebsart beendet den Contest, alles steht wieder am alten Platz
                page.ModeBar.Mode = "FT8";
                page.TestSelect("FT8");
                Check(!page.ContestOn && page.Spectrum.Parent == spectrum && page.Spectrum.Width > 100 && !page.ContestKey(Keys.F1, false), "Contest bleibt nach dem Wechsel der Betriebsart an");
                page.ModeBar.Mode = "RTTY";
                page.TestSelect("RTTY");
                Check(!page.ContestOn, "Contest geht von selbst wieder an");
            }
            finally
            {
                live.Stop();
                form.Close();
                IcomNetAudio.Selected = network;
            }
        }
    }
}
