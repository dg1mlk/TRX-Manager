using System;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Selbsttest für die Befunde der Code-Analyse vom 27.12.2026: Standby-Transport je Profil, Stop wartet wirklich,
    /// Vorab-Sicherung ohne Antworten blockiert das Schreiben, Sicherungsdateien werden geprüft, sicheres Speichern.
    /// </summary>
    public static class RobustSelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  Robustheit FEHLER: " + what); }
        }

        /// <summary>Fehlerdatei: gleicher Fehler nur einmal, begrenzte Größe, gesperrte Datei stört nicht.</summary>
        private static void ErrorFile()
        {
            Exception Caught(string text) { try { throw new InvalidOperationException(text); } catch (InvalidOperationException ex) { return ex; } }
            Exception first = Caught("eins"), again = Caught("zwei");
            Check(ErrorReport.IsNew(first) && !ErrorReport.IsNew(again), "Fehlerdatei: gleicher Fehler an gleicher Stelle nur einmal melden");
            string dir = Path.Combine(Path.GetTempPath(), "trx-fehler-" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "fehler.txt");
            try
            {
                ErrorReport.Write(file, first);
                Check(File.ReadAllText(file).Contains("eins") && File.ReadAllText(file).Contains(AppInfo.Version), "Fehlerdatei: Inhalt");
                File.WriteAllText(file, string.Concat(Enumerable.Repeat("alte Zeile\n", 30000)));
                ErrorReport.Write(file, again);
                string text = File.ReadAllText(file);
                Check(text.Length < 120000 && text.StartsWith("alte Zeile\n") && text.Contains("zwei"), "Fehlerdatei: begrenzte Größe");
                using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) ErrorReport.Write(file, first); // darf nicht werfen
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keepCurrent = RigProfiles.Current; var keepSelected = RigProfiles.Selected;
            var keepOpen = SerialProbe.Open;
            try
            {
                StandbyTransport();
                LiveStop();
                IncompleteBackup();
                BackupValidation();
                SafeWrite();
                Settings();
                Factory();
                FrozenConnection();
                Dispatcher();
                QueuedCallbacks();
                LiveSessions();
                ExclusiveBackup();
                CancelBeforeWork();
                StopBetweenGroups();
                StopBetweenSliderValues();
                SliderCoalescing();
                CloseWaitsAsync();
                FilesAndStations();
                ErrorFile();
                SessionProfile();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Robustheit FEHLER: " + ex); }
            finally
            {
                SerialProbe.Open = keepOpen;
                RigProfiles.Current = keepCurrent; RigProfiles.Selected = keepSelected;
            }
            o.WriteLine("Robustheit: Standby-Transport, Live-Stop, Vorab-Sicherung, Dateiprüfung, sicheres Speichern, Einstellungen, Verbindungsaufbau, UI-Rückmeldungen, Live-Sitzungen, exklusive Sicherung, Dateien und Geräte, Sitzungsprofil " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        /// <summary>Transport, der auf „ID;“ nur bei einer bestimmten Baudrate antwortet.</summary>
        private sealed class AnswerAtTransport : ICatTransport
        {
            public int Baud, AnswerBaud; public bool Disposed; private bool asked;
            public void Send(string command) { asked = command == "ID;"; }
            public string ReadAnswer(int timeoutMs) { return asked && Baud == AnswerBaud ? "ID0670;" : null; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { Disposed = true; }
        }

        /// <summary>CI-V-Port, der jeden gesendeten Rahmen mitschreibt und nie antwortet.</summary>
        private sealed class RecordingCivPort : ICivPort
        {
            public readonly System.Collections.Generic.List<byte[]> Frames = new System.Collections.Generic.List<byte[]>();
            public bool Write(byte[] frame) { lock (Frames) Frames.Add(frame); return true; }
            public bool WriteWake(byte[] frame) { return true; }
            public int Read(byte[] buffer, int timeoutMs) { return 0; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        /// <summary>
        /// R2-Korrektur: CI-V-Adresse und WLAN-Daten gelten je Verbindung unveränderlich. Eine spätere Änderung am globalen Profil
        /// oder an den WLAN-Daten beeinflusst weder vorhandene Optionen noch die daraus erzeugte Brücke; neue Optionen übernehmen sie.
        /// </summary>
        private static void FrozenConnection()
        {
            var ic = RigProfiles.Ic705;
            byte keep = ic.Address;
            try
            {
                ic.Address = 0xA4;
                var port = new RecordingCivPort();
                SerialProbe.Open = (r, p, b, s) => new CivCatBridge(port, (IcomProfile)r) { TimeoutMs = 1 };
                IcomProfile netProfile = null;
                var f = new RadioConnectionFactory(r => null, s => { }, (icom, s, ct) => { netProfile = icom; return new CivCatBridge(new RecordingCivPort(), icom) { TimeoutMs = 1 }; });

                var o = new ConnectionOptions(ic, "COM9", 19200, StopBits.One, false, null);
                ic.Address = 0xA5; // z. B. neue CI-V-Adresse eingegeben, gilt erst ab der nächsten Verbindung
                Check(o.CivAddress == 0xA4 && ((IcomProfile)o.Rig).Address == 0xA4, "Verbindung: CI-V-Adresse der Optionen nachträglich geändert");
                var bridge = (CivCatBridge)f.Open(o, true).Transport;
                Check(bridge.Profile.Address == 0xA4, "Verbindung: Brücke übernimmt nachträglich geänderte CI-V-Adresse");
                lock (port.Frames) port.Frames.Clear();
                ic.Address = 0xA6;
                bridge.Send("FA;");
                bool allA4;
                lock (port.Frames) allA4 = port.Frames.Count > 0 && port.Frames.All(fr => fr.Length > 3 && fr[2] == 0xA4);
                Check(allA4, "Verbindung: Brücke sendet an geänderte CI-V-Adresse");
                var o2 = new ConnectionOptions(ic, "COM9", 19200, StopBits.One, false, null);
                Check(o2.CivAddress == 0xA6 && ((CivCatBridge)f.Open(o2, true).Transport).Profile.Address == 0xA6, "Verbindung: neue Optionen übernehmen neue CI-V-Adresse nicht");

                // WLAN: Daten und Adresse eingefroren, abgegebene Kopie nicht rückwirkend veränderbar
                var net = new IcomNetSettings { Host = "192.0.2.1", User = "u", Password = "p" };
                ic.Address = 0xA4;
                var w = new ConnectionOptions(ic, PortItem.NetworkName, 19200, StopBits.One, false, net);
                net.Host = "198.51.100.9"; ic.Address = 0xA5;
                var exposed = w.Network; exposed.Host = "198.51.100.1"; exposed.User = "x";
                Check(w.Host == "192.0.2.1" && w.Network.Host == "192.0.2.1" && w.Network.User == "u", "Verbindung: WLAN-Daten der Optionen veränderbar");
                f.Open(w, true);
                Check(netProfile != null && netProfile.Address == 0xA4, "Verbindung: WLAN-Brücke übernimmt nachträglich geänderte CI-V-Adresse");
            }
            finally { ic.Address = keep; }
        }

        /// <summary>R2: Verbindungsaufbau ohne MainForm – Baudratenfolge, Fehler, USB/WLAN-Auswahl, Simulation bleibt erhalten, Abbruch.</summary>
        private static void Factory()
        {
            var rig = RigProfiles.Ft991a;
            var made = new System.Collections.Generic.List<AnswerAtTransport>();
            SerialProbe.Open = (r, p, b, s) => { var t = new AnswerAtTransport { Baud = b, AnswerBaud = 9600 }; made.Add(t); return t; };
            ICatTransport simInstance = null; int simCalls = 0;
            var logs = new System.Collections.Generic.List<string>();
            int netCalls = 0;
            var f = new RadioConnectionFactory(r => { simCalls++; return simInstance ?? (simInstance = new SimulatedRadio()); }, logs.Add,
                (icom, s, ct) => { netCalls++; return new AnswerAtTransport { Baud = 1, AnswerBaud = 1 }; });

            // Reihenfolge: gewünschte Baudrate zuerst, dann die übrigen; Antwort auf der zweiten
            var c = f.Open(new ConnectionOptions(rig, "COM9", 4800, StopBits.One, false, null), false);
            Check(c.UsedBaud == 9600 && c.Answered && made.Count == 2 && made[0].Baud == 4800 && made[0].Disposed && !made[1].Disposed,
                "Verbindungsaufbau: Baudratenfolge oder Freigabe falsch");
            Check(logs.Count == 1, "Verbindungsaufbau: Hinweis bei fehlender Antwort fehlt");
            // keine Antwort: ohne Standby Fehler, mit Standby Transport des Profils
            made.Clear();
            SerialProbe.Open = (r, p, b, s) => { var t = new AnswerAtTransport { Baud = b, AnswerBaud = -1 }; made.Add(t); return t; };
            bool silent = false;
            try { f.Open(new ConnectionOptions(rig, "COM9", 4800, StopBits.One, false, null), false); } catch (RadioSilentException) { silent = true; }
            Check(silent && made.All(t => t.Disposed), "Verbindungsaufbau: stummes Gerät nicht gemeldet oder Port offen");
            var sb = f.Open(new ConnectionOptions(rig, "COM9", 4800, StopBits.One, false, null), true);
            Check(!sb.Answered && sb.UsedBaud == 4800, "Verbindungsaufbau: Standby-Verbindung falsch");
            // Fehler beim Öffnen wird weitergegeben
            SerialProbe.Open = (r, p, b, s) => { throw new UnauthorizedAccessException(); };
            bool busy = false;
            try { f.Open(new ConnectionOptions(rig, "COM9", 4800, StopBits.One, false, null), false); } catch (UnauthorizedAccessException) { busy = true; }
            Check(busy, "Verbindungsaufbau: belegter Port nicht gemeldet");
            // WLAN nur bei Icom mit WLAN; USB-Profil ohne WLAN abgelehnt
            var net = new IcomNetSettings { Host = "192.0.2.1", User = "u", Password = "p" };
            var w = f.Open(new ConnectionOptions(RigProfiles.Ic705, PortItem.NetworkName, 19200, StopBits.One, false, net), false);
            Check(netCalls == 1 && w.Answered && w.Options.Host == "192.0.2.1", "Verbindungsaufbau: WLAN nicht gewählt");
            bool noNet = false;
            try { f.Open(new ConnectionOptions(rig, PortItem.NetworkName, 4800, StopBits.One, false, net), false); } catch (IOException) { noNet = true; }
            Check(noNet && netCalls == 1, "Verbindungsaufbau: WLAN bei Gerät ohne WLAN nicht abgelehnt");
            // Simulation: dieselbe Instanz über mehrere Verbindungen
            var s1 = f.Open(new ConnectionOptions(rig, null, 4800, StopBits.One, true, null), false).Transport;
            var s2 = f.Open(new ConnectionOptions(rig, null, 4800, StopBits.One, true, null), true).Transport;
            Check(s1 == s2 && simCalls == 2, "Verbindungsaufbau: Simulation nicht erhalten");
            // Abbruch vor dem Öffnen: nichts bleibt offen
            made.Clear();
            SerialProbe.Open = (r, p, b, s) => { var t = new AnswerAtTransport { Baud = b, AnswerBaud = -1 }; made.Add(t); return t; };
            var cts = new CancellationTokenSource(); cts.Cancel();
            bool canceled = false;
            try { f.Open(new ConnectionOptions(rig, "COM9", 4800, StopBits.One, false, null), true, cts.Token); } catch (OperationCanceledException) { canceled = true; }
            Check(canceled && made.Count == 0, "Verbindungsaufbau: Abbruch nicht beachtet");
            // Einstellungen sind ein Schnappschuss: spätere Änderung der WLAN-Daten wirkt nicht
            var o = new ConnectionOptions(RigProfiles.Ic705, PortItem.NetworkName, 19200, StopBits.One, false, net);
            net.Host = "198.51.100.1";
            Check(o.Host == "192.0.2.1", "Verbindungsaufbau: Einstellungen kein Schnappschuss");
        }

        /// <summary>Simulation mit Mitschrift der gesendeten Befehle; zählt, wie oft der Transport freigegeben wird.</summary>
        private sealed class RecordingTransport : ICatTransport
        {
            private readonly SimulatedRadio inner = new SimulatedRadio();
            public readonly System.Collections.Concurrent.ConcurrentQueue<string> Sent = new System.Collections.Concurrent.ConcurrentQueue<string>();
            public int Disposes;
            public Action OnDispose;
            public void Send(string command) { Sent.Enqueue(command); inner.Send(command); }
            public string ReadAnswer(int timeoutMs) { return inner.ReadAnswer(timeoutMs); }
            public void DiscardInput() { inner.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { Interlocked.Increment(ref Disposes); if (OnDispose != null) OnDispose(); }
        }

        /// <summary>R4: eigene Sitzung je Lauf – hängender Aufbau wird abgebrochen, Neustart sofort, höchstens eine aktive Sitzung,
        /// keine Befehle der alten Sitzung in der neuen, Transport genau einmal freigegeben.</summary>
        private static void LiveSessions()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            // hängender Verbindungsaufbau: Stop bricht ihn über das Abbruchsignal ab, ohne Fehlermeldung
            var lc = new LiveController(ct => { ct.WaitHandle.WaitOne(10000); ct.ThrowIfCancellationRequested(); return new SimulatedRadio(); }, s => { });
            string lastState = null; int errors = 0;
            lc.StateChanged += (ok, t) => { lastState = t; if (t == "getrennt") errors++; };
            lc.Start(); Thread.Sleep(100);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Check(lc.StopAsync().Wait(3000) && sw.ElapsedMilliseconds < 2000 && !lc.Running, "Live-Sitzung: hängender Verbindungsaufbau nicht abgebrochen");
            Check(lastState == "pausiert" && errors == 0, "Live-Sitzung: Abbruch des Verbindungsaufbaus als Fehler gemeldet");

            // alte Sitzung mit Befehl in der Warteschlange, dann sofortiger Neustart
            int active = 0, maxActive = 0, opens = 0;
            RecordingTransport rec = null;
            var lc2 = new LiveController(ct =>
            {
                if (Interlocked.Increment(ref opens) == 1) { ct.WaitHandle.WaitOne(10000); ct.ThrowIfCancellationRequested(); }
                int a = Interlocked.Increment(ref active); if (a > maxActive) maxActive = a;
                rec = new RecordingTransport { OnDispose = () => Interlocked.Decrement(ref active) };
                return rec;
            }, s => { });
            int lives = 0;
            lc2.StateChanged += (ok, t) => { if (ok && t == "Live") Interlocked.Increment(ref lives); };
            lc2.Start(); Thread.Sleep(100);
            int first = lc2.SessionId;
            lc2.Enqueue("MC099;", "alt");
            Check(lc2.StopAsync().Wait(3000), "Live-Sitzung: erste Sitzung nicht beendet");
            lc2.Start();
            Check(lc2.SessionId == first + 1, "Live-Sitzung: keine neue Sitzung");
            for (int i = 0; i < 300 && lives == 0; i++) Thread.Sleep(10);
            lc2.Start(); // läuft schon: kein zweiter Thread
            lc2.Enqueue("MC010;", "neu");
            for (int i = 0; i < 300 && (rec == null || !rec.Sent.Contains("MC010;")); i++) Thread.Sleep(10);
            Check(rec != null && rec.Sent.Contains("MC010;"), "Live-Sitzung: Befehl der neuen Sitzung nicht gesendet");
            Check(rec != null && !rec.Sent.Contains("MC099;"), "Live-Sitzung: Befehl der alten Sitzung in der neuen gesendet");
            Check(lc2.Stop(5000) && !lc2.Running, "Live-Sitzung: zweite Sitzung nicht beendet");
            Check(opens == 2 && maxActive == 1, "Live-Sitzung: mehr als eine Sitzung gleichzeitig (" + maxActive + ")");
            Check(rec != null && rec.Disposes == 1, "Live-Sitzung: Transport nicht genau einmal freigegeben (" + (rec == null ? -1 : rec.Disposes) + ")");
            lc2.Enqueue("MC011;", "nach Stop");
            Check(!rec.Sent.Contains("MC011;"), "Live-Sitzung: Befehl nach Stop angenommen");
        }

        /// <summary>R5: Lesen/Schreiben als exklusive Operation – mit und ohne Live, alle Protokolle, Abbruch, Verbindungsfehler.</summary>
        private static void ExclusiveBackup()
        {
            string dir = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                var files = new BackupFileStore(() => dir);
                foreach (var rig in new RigProfile[] { RigProfiles.Ft991a, RigProfiles.Ic7300, RigProfiles.Ts590s })
                {
                    RigProfiles.Current = rig;
                    var sim = rig.CreateSimulation();
                    int opens = 0;
                    var lc = new LiveController(ct => { Interlocked.Increment(ref opens); return sim; }, s => { });
                    var service = new BackupService(rig, files, s => { }, (a, b) => { });

                    // ohne Live: eigene Verbindung nur für die Operation, danach geschlossen und Live bleibt aus
                    BackupData read = null;
                    Check(lc.RunOnceAsync(r => read = service.Read(r, new BackupRequest { Menus = true, Memories = true }).Data, s => { }).Wait(60000), rig.Name + ": Lesen ohne Live hängt");
                    Check(read != null && read.Menus.Count > 0 && read.NoAnswer == 0, rig.Name + ": Lesen ohne Live liefert keine Daten");
                    Check(!lc.Running && opens == 1, rig.Name + ": Verbindung nach Lesen nicht geschlossen oder Live gestartet");

                    // mit Live: Vorab-Sicherung und Schreiben in der laufenden Sitzung, Live läuft danach weiter, kein zweiter Port
                    int lives = 0, paused = 0;
                    lc.StateChanged += (ok, t) => { if (ok && t == "Live") Interlocked.Increment(ref lives); if (t == "pausiert") Interlocked.Increment(ref paused); };
                    lc.Start();
                    for (int i = 0; i < 300 && lives == 0; i++) Thread.Sleep(10);
                    BackupResult w = null;
                    var req = new BackupRequest { Menus = true, Memories = true, Data = read, SkipMenus = rig.Protocol == RigProtocol.YaesuCat ? Ft991a.DefaultSkipMenus : null };
                    bool asked = false;
                    Check(lc.RunExclusiveAsync(r => w = service.Write(r, req, id => { asked = true; return false; }), s => { }).Wait(90000), rig.Name + ": Schreiben in Live hängt");
                    Check(w != null && w.SafetyFile != null && File.Exists(w.SafetyFile) && w.Menus != null && w.Menus.Failed == 0 && w.Memories != null && w.Memories.Failed == 0,
                        rig.Name + ": Schreiben in Live ohne Vorab-Sicherung oder mit Fehlern");
                    Check(!asked, rig.Name + ": Rückfrage trotz passender Geräte-ID");
                    Check(lc.Running && paused == 0 && opens == 2, rig.Name + ": Live nach exklusiver Operation nicht fortgesetzt oder zweiter Port (" + opens + ")");
                    lc.Enqueue("FA014074000;", "nach Operation");
                    // Abbruch zwischen zwei Protokollschritten
                    bool armed = true;
                    var cancelService = new BackupService(rig, files, s => { }, (a, b) => { if (armed) { armed = false; lc.CancelExclusive(); } });
                    bool canceled = false;
                    try { lc.RunExclusiveAsync(r => cancelService.Read(r, new BackupRequest { Menus = true, Memories = true }), s => { }).Wait(60000); }
                    catch (AggregateException ae) { canceled = ae.InnerException is OperationCanceledException; }
                    Check(canceled && lc.Running, rig.Name + ": Abbruch nicht wirksam oder Live beendet");
                    Check(lc.Stop(5000), rig.Name + ": Live nach Operationen nicht beendet");
                }
                // Verbindungsfehler ohne Live: Fehler kommt beim Aufrufer an, kein Controller bleibt aktiv
                var bad = new LiveController(ct => { throw new RadioSilentException("stumm"); }, s => { });
                bool silent = false;
                try { bad.RunOnceAsync(r => { }, s => { }).Wait(5000); } catch (AggregateException ae) { silent = ae.InnerException is RadioSilentException; }
                Check(silent && !bad.Running, "exklusive Operation: Verbindungsfehler nicht weitergegeben");
                // Live läuft nicht: exklusive Operation in Live abgelehnt
                bool refused = false;
                try { bad.RunExclusiveAsync(r => { }, s => { }).Wait(1000); } catch (AggregateException ae) { refused = ae.InnerException is InvalidOperationException; }
                Check(refused, "exklusive Operation ohne Live nicht abgelehnt");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        /// <summary>
        /// Korrektur R5: Abbruch vor dem Öffnen, während des Verbindungsaufbaus, vor Work und während eines Protokollschritts.
        /// Nach Abbruch vor Work läuft der Auftrag nicht mehr (kein Schreiben); der nächste Vorgang funktioniert normal.
        /// </summary>
        private static void CancelBeforeWork()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            var opening = new ManualResetEventSlim(false); var release = new ManualResetEventSlim(false);
            bool block = true;
            var lc = new LiveController(ct =>
            {
                if (block) { opening.Set(); release.Wait(10000); } // Opener hängt (ohne das Abbruchsignal zu beachten)
                return new SimulatedRadio();
            }, s => { });
            // während des Verbindungsaufbaus
            bool ran = false;
            var t = lc.RunOnceAsync(r => ran = true, s => { });
            Check(opening.Wait(3000), "Abbruch: Opener nicht gestartet");
            lc.CancelExclusive();
            release.Set();
            bool canceled = false;
            try { t.Wait(5000); } catch (AggregateException ae) { canceled = ae.InnerException is OperationCanceledException; }
            Check(canceled && !ran, "Abbruch während des Verbindungsaufbaus vergessen – Auftrag lief trotzdem");
            for (int i = 0; i < 100 && lc.Running; i++) Thread.Sleep(10);
            // Abbruch wird nicht auf den nächsten Vorgang übertragen
            block = false; ran = false;
            Check(lc.RunOnceAsync(r => ran = true, s => { }).Wait(5000) && ran, "Abbruch: nächster Vorgang läuft nicht");
            // Opener beachtet das Abbruchsignal: Abbruch vor dem Öffnen bricht den Aufbau sofort ab
            var lc2 = new LiveController(ct => { ct.WaitHandle.WaitOne(10000); ct.ThrowIfCancellationRequested(); return new SimulatedRadio(); }, s => { });
            ran = false;
            var t2 = lc2.RunOnceAsync(r => ran = true, s => { });
            lc2.CancelExclusive();
            canceled = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { t2.Wait(5000); } catch (AggregateException ae) { canceled = ae.InnerException is OperationCanceledException; }
            Check(canceled && !ran && sw.ElapsedMilliseconds < 3000, "Abbruch vor dem Öffnen nicht wirksam");
            // in laufender Live-Sitzung: Abbruch vor Work (Operation wartet hinter einer anderen) – Live läuft weiter, kein Schreiben
            var sim = new RecordingTransport();
            var lc3 = new LiveController(() => sim, s => { });
            int lives = 0; lc3.StateChanged += (ok, s) => { if (ok && s == "Live") lives++; };
            lc3.Start();
            for (int i = 0; i < 300 && lives == 0; i++) Thread.Sleep(10);
            var gate = new ManualResetEventSlim(false);
            var first = lc3.RunExclusiveAsync(r => gate.Wait(5000), s => { });
            bool wrote = false;
            var second = lc3.RunExclusiveAsync(r => { wrote = true; r.SendCommand("MC010;"); }, s => { });
            lc3.CancelExclusive(); // gilt der zuletzt angeforderten (wartenden) Operation
            gate.Set();
            first.Wait(5000);
            canceled = false;
            try { second.Wait(5000); } catch (AggregateException ae) { canceled = ae.InnerException is OperationCanceledException; }
            Check(canceled && !wrote && !sim.Sent.Contains("MC010;") && lc3.Running, "Abbruch vor Work in Live: Auftrag lief oder Live beendet");
            Check(lc3.RunExclusiveAsync(r => { }, s => { }).Wait(5000), "Abbruch in Live: nächster Vorgang läuft nicht");
            lc3.Stop(5000);
            release.Set();
        }

        /// <summary>Transport, der beim ersten gesendeten Befehl mit Präfix <see cref="HoldPrefix"/> anhält, bis er freigegeben wird.</summary>
        private sealed class HoldingTransport : ICatTransport
        {
            private readonly SimulatedRadio inner = new SimulatedRadio();
            public readonly System.Collections.Concurrent.ConcurrentQueue<string> Sent = new System.Collections.Concurrent.ConcurrentQueue<string>();
            public string HoldPrefix; public readonly ManualResetEventSlim Holding = new ManualResetEventSlim(false), Release = new ManualResetEventSlim(false);
            public int Disposes;
            public void Send(string command)
            {
                Sent.Enqueue(command);
                if (HoldPrefix != null && command.StartsWith(HoldPrefix)) { HoldPrefix = null; Holding.Set(); Release.Wait(10000); }
                inner.Send(command);
            }
            public string ReadAnswer(int timeoutMs) { return inner.ReadAnswer(timeoutMs); }
            public void DiscardInput() { inner.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { Interlocked.Increment(ref Disposes); }
        }

        /// <summary>
        /// Korrektur R4: Stop während einer Befehlsgruppe – die begonnene Gruppe wird fertig, die nächste wartende nicht mehr gesendet;
        /// Verbindung genau einmal freigegeben, Neustart ohne alte Befehle.
        /// </summary>
        private static void StopBetweenGroups()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            HoldingTransport tr = null;
            var lc = new LiveController(() => tr = new HoldingTransport(), s => { });
            int lives = 0; lc.StateChanged += (ok, s) => { if (ok && s == "Live") Interlocked.Increment(ref lives); };
            lc.Start();
            for (int i = 0; i < 300 && lives == 0; i++) Thread.Sleep(10);
            tr.HoldPrefix = "FA014074000";
            lc.Enqueue("MA;FA014074000;MD0C;", LiveController.Quiet + "Gruppe 1");
            Check(tr.Holding.Wait(3000), "Stop zwischen Gruppen: erste Gruppe nicht begonnen");
            lc.Enqueue("FA007074000;MD01;", LiveController.Quiet + "Gruppe 2");
            var stop = lc.StopAsync();
            tr.Release.Set();
            Check(stop.Wait(5000) && !lc.Running, "Stop zwischen Gruppen: Stop nicht beendet");
            Check(tr.Sent.Contains("MD0C;"), "Stop zwischen Gruppen: begonnene Gruppe nicht vollständig gesendet");
            Check(!tr.Sent.Contains("FA007074000;") && !tr.Sent.Contains("MD01;"), "Stop zwischen Gruppen: wartende Gruppe nach Stop gesendet");
            Check(tr.Disposes == 1, "Stop zwischen Gruppen: Verbindung nicht genau einmal freigegeben (" + tr.Disposes + ")");
            var old = tr; lives = 0;
            lc.Start();
            for (int i = 0; i < 300 && lives == 0; i++) Thread.Sleep(10);
            Thread.Sleep(300);
            Check(tr != old && !tr.Sent.Contains("FA007074000;"), "Stop zwischen Gruppen: alte Befehle in neuer Sitzung");
            lc.Stop(5000);
        }

        /// <summary>Reglerwerte beim Ziehen: solange das Gerät beschäftigt ist, wird je Funktion nur der neueste Wert gesendet.</summary>
        private static void SliderCoalescing()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            var openGate = new ManualResetEventSlim(false);
            RecordingTransport tr = null;
            var lc = new LiveController(() => { openGate.Wait(5000); return tr = new RecordingTransport(); }, s => { });
            lc.Start();
            Thread.Sleep(100);
            var af = RigProfiles.Ft991a.LiveFuncs.First(f => f.Key == "AF");
            for (int v = 41; v <= 80; v++) lc.SetLive(af, v.ToString()); // 40 Zwischenwerte, Verbindung steht noch nicht
            openGate.Set();
            for (int i = 0; i < 300 && (tr == null || !tr.Sent.Contains("AG0080;")); i++) Thread.Sleep(10);
            int sets = tr == null ? -1 : tr.Sent.Count(x => x.StartsWith("AG0") && x.Length > 4);
            Check(sets == 1 && tr.Sent.Contains("AG0080;"), "Reglerwerte nicht zusammengefasst (" + sets + " Setzbefehle statt 1)");
            lc.Stop(5000);
        }

        /// <summary>
        /// Korrektur R4 (Nachprüfung): zusammengefasste Reglerwerte – der erste begonnene darf fertig werden, weitere nach Stop nicht mehr.
        /// </summary>
        private static void StopBetweenSliderValues()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            var openGate = new ManualResetEventSlim(false);
            HoldingTransport tr = null;
            var lc = new LiveController(() => { openGate.Wait(5000); return tr = new HoldingTransport { HoldPrefix = "PC051" }; }, s => { });
            lc.Start();
            Thread.Sleep(100);
            var pwr = RigProfiles.Ft991a.LiveFuncs.First(f => f.Key == "PWR");
            var micg = RigProfiles.Ft991a.LiveFuncs.First(f => f.Key == "MICG");
            lc.SetLive(pwr, "51");  // beide Werte liegen gesammelt vor, bevor die Verbindung steht
            lc.SetLive(micg, "31");
            openGate.Set();
            for (int i = 0; i < 300 && tr == null; i++) Thread.Sleep(10);
            Check(tr != null && tr.Holding.Wait(3000), "Stop bei Reglerwerten: erster Reglerwert nicht begonnen");
            var stop = lc.StopAsync();
            tr.Release.Set();
            Check(stop.Wait(5000) && !lc.Running, "Stop bei Reglerwerten: Stop nicht beendet");
            Check(tr.Sent.Contains("PC051;"), "Stop bei Reglerwerten: begonnener Wert nicht gesendet");
            Check(!tr.Sent.Contains("MG031;"), "Stop bei Reglerwerten: weiterer Reglerwert nach Stop gesendet");
            Check(tr.Disposes == 1, "Stop bei Reglerwerten: Verbindung nicht genau einmal freigegeben");
        }

        /// <summary>
        /// Korrektur R4: Fenster schließen wartet asynchron auf die Freigabe (UI bleibt bedienbar), schließt danach genau einmal ohne
        /// erneute Rückfrage; bei Zeitüberschreitung bleibt es offen.
        /// </summary>
        private static void CloseWaitsAsync()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            foreach (bool timeout in new[] { false, true })
            {
                var release = new ManualResetEventSlim(false);
                var lc = new LiveController(() => { release.Wait(10000); return new SimulatedRadio(); }, s => { }); // hängt, ohne Abbruch zu beachten
                var f = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), Size = new System.Drawing.Size(100, 100) };
                int asked = 0, finals = 0, timeouts = 0;
                AsyncCloseGuard guard = null;
                guard = new AsyncCloseGuard(f, () => lc.Running,
                    async () => { var t = lc.StopAsync(); return await System.Threading.Tasks.Task.WhenAny(t, System.Threading.Tasks.Task.Delay(timeout ? 400 : 5000)) == t; },
                    () => timeouts++);
                f.FormClosing += (s, e) =>
                {
                    if (!guard.Confirmed && !guard.Waiting) asked++; // hier stünde die Verwerfen-Rückfrage
                    if (!guard.Handle(e)) return;
                    finals++;
                };
                f.Show();
                lc.Start();
                Thread.Sleep(100);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                f.Close();
                long blocked = sw.ElapsedMilliseconds;
                Check(blocked < 300 && !f.IsDisposed && finals == 0, "Schließen: blockiert oder schließt vor der Freigabe (" + blocked + " ms)");
                f.Close(); // zweiter Versuch während des Wartens: keine zweite Rückfrage, kein Schließen
                if (!timeout)
                {
                    Pump(200);
                    Check(!f.IsDisposed && finals == 0, "Schließen: Fenster vor der Freigabe geschlossen");
                    release.Set();
                    Pump(5000, () => f.IsDisposed);
                    Check(f.IsDisposed && finals == 1 && asked == 1 && timeouts == 0, "Schließen: nach Freigabe nicht genau einmal geschlossen (" + finals + "/" + asked + ")");
                }
                else
                {
                    Pump(1500, () => timeouts > 0);
                    Check(!f.IsDisposed && finals == 0 && timeouts == 1, "Schließen: bei Zeitüberschreitung nicht offen geblieben");
                    release.Set();
                    lc.Stop(5000);
                    f.Close();
                    Pump(500, () => f.IsDisposed);
                    Check(f.IsDisposed && finals == 1, "Schließen: nach späterer Freigabe nicht schließbar");
                }
                if (!f.IsDisposed) f.Dispose();
                release.Set(); lc.Stop(5000);
            }
        }

        /// <summary>R6: Sicherungsdateien aller Profile lesbar und unverändert wieder speicherbar, alte Dateien, Vorab-Sicherung, Geräteabgleich.</summary>
        private static void FilesAndStations()
        {
            string dir = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var store = new BackupFileStore(() => dir);
                foreach (var rig in new RigProfile[] { RigProfiles.Ft991a, RigProfiles.Ic7300, RigProfiles.Ic705, RigProfiles.Ic7110, RigProfiles.Ts590s })
                {
                    var d = new BackupData { RadioId = rig.Id, Created = "2026-12-28T01:00:00" };
                    d.Menus["001"] = "07"; d.Menus["002"] = "Ä|;\"";
                    d.Memories.Add(new MemoryEntry { Channel = "001", Label = "001", Frequency = "145,5000", Mode = "FM", Name = "S20", Shift = "", Raw = "x;" });
                    string a = Path.Combine(dir, rig.Id + "-a.json"), b = Path.Combine(dir, rig.Id + "-b.json");
                    store.Save(d, a);
                    var back = store.Load(a);
                    store.Save(back, b);
                    Check(File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)) && back.Menus["002"] == "Ä|;\"" && back.Memories.Count == 1,
                        rig.Name + ": Sicherungsdatei nicht unverändert wieder speicherbar");
                    Check(File.ReadAllText(a).Equals(d.ToJson()) && !Directory.GetFiles(dir, "*.tmp").Any(), rig.Name + ": Dateiformat oder Zwischendatei");
                    // Fassade der bisherigen Methoden liefert dasselbe
                    string c = Path.Combine(dir, rig.Id + "-c.json");
                    back.Save(c);
                    Check(File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(c)) && BackupData.Load(c).RadioId == rig.Id, rig.Name + ": Fassade Save/Load weicht ab");
                }
                // ältere Datei ohne Version wird gelesen
                string old = Path.Combine(dir, "alt.json");
                File.WriteAllText(old, "{\"Format\":\"" + BackupData.FormatName + "\",\"RadioId\":\"0670\",\"Menus\":{\"001\":\"07\"},\"Memories\":[]}", new UTF8Encoding(false));
                var o2 = store.Load(old);
                Check(o2.Version == 1 && o2.Menus.Count == 1, "alte Sicherungsdatei ohne Version nicht lesbar");
                // Vorab-Sicherung: Ordner und Dateinamen wie bisher
                // Öffnen-Dialog: jede Sicherung passt nur zum Filter ihres Geräts, die zweite Auswahl zeigt alle
                Func<RigProfile, string, bool> shown = (rig, name) => BackupFileStore.NamePatterns(rig).Split(';').Any(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, name));
                foreach (var a in RigProfiles.All)
                {
                    string safetyName = Path.GetFileName(store.SaveSafetyCopy(o2, a == RigProfiles.Ft991a ? null : a.Name));
                    foreach (var b in RigProfiles.All)
                        Check(shown(b, a.Name + "_2026-12-29_1737.json") == (a == b) && shown(b, safetyName) == (a == b), "Öffnen-Filter " + b.Name + ": Dateien von " + a.Name);
                    Check(BackupFileStore.OpenFilter(a).Split('|').Length == 4 && BackupFileStore.OpenFilter(a).EndsWith("|*.json"), "Öffnen-Filter " + a.Name + ": zweite Auswahl alle");
                    Check(BackupFileStore.RigNameOf(new BackupData { RadioId = a.Id }) == a.Name, "Gerätename zur Kennung " + a.Id);
                }
                Check(BackupFileStore.RigNameOf(new BackupData()) == "FT-991A" && BackupFileStore.RigNameOf(new BackupData { RadioId = "0670" }) == "FT-991A", "Sicherung ohne Kennung = FT-991A");
                var s1 = store.SaveSafetyCopy(o2, null); var s2 = store.SaveSafetyCopy(o2, "IC-705");
                Check(Path.GetDirectoryName(s1) == Path.Combine(dir, "Automatisch") && Path.GetFileName(s1).StartsWith("vor-Schreiben_20") && Path.GetFileName(s2).StartsWith("vor-Schreiben_IC-705_20") && File.Exists(s2),
                    "Vorab-Sicherung: Ordner oder Dateiname geändert");
                // mehrere Sicherungen in derselben Sekunde: jede bleibt erhalten, auch aus zwei Fenstern gleichzeitig
                var second = new DateTime(2026, 12, 30, 1, 2, 3);
                string Copy(string value) { var d = new BackupData { RadioId = RigProfiles.Ic705.Id }; d.Menus["001"] = value; return store.SaveSafetyCopy(d, "IC-705", second); }
                var c1 = Copy("a"); var c2 = Copy("b");
                Check(Path.GetFileName(c1) == "vor-Schreiben_IC-705_2026-12-30_010203.json" && Path.GetFileName(c2) == "vor-Schreiben_IC-705_2026-12-30_010203_2.json"
                    && store.Load(c1).Menus["001"] == "a" && store.Load(c2).Menus["001"] == "b" && shown(RigProfiles.Ic705, Path.GetFileName(c2)), "zwei Vorab-Sicherungen in derselben Sekunde");
                var many = new string[8];
                System.Threading.Tasks.Parallel.For(0, many.Length, i => many[i] = Copy("n" + i));
                Check(many.Distinct().Count() == many.Length && many.Select((p, i) => store.Load(p).Menus["001"] == "n" + i).All(x => x) && !Directory.GetFiles(Path.GetDirectoryName(c1), "*.tmp").Any(), "gleichzeitige Vorab-Sicherungen");
                // CSV wie bisher (UTF-8 mit BOM)
                string csv = Path.Combine(dir, "k.csv");
                store.SaveCsv(new BackupData { Memories = { new MemoryEntry { Channel = "001", Label = "001", Frequency = "7,1000", Mode = "LSB", Name = "N", Shift = "" } } }, csv);
                var bytes = File.ReadAllBytes(csv);
                Check(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "CSV ohne BOM");
                // Kanäle einer Datei, die die Tabelle des FT-991A nicht zeigen kann
                Check(Ft991a.IsKnown(new MemoryEntry { Raw = new MemoryFields { Channel = 117, FrequencyHz = 7100000 }.ToRaw() })
                    && !Ft991a.IsKnown(new MemoryEntry { Raw = new MemoryFields { Channel = 118, FrequencyHz = 7100000 }.ToRaw() }) && !Ft991a.IsKnown(new MemoryEntry { Raw = "MT001?;" }), "nicht darstellbare Kanäle erkennen");
                Check(MainForm.TryParseMHz("145,60625", out long hz) && hz == 145606250 && !MainForm.TryParseMHz(new string('9', 20), out _), "überlange Frequenz");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }

            // Geräteabgleich ohne Oberfläche (nur ohne geladene Geräteliste – keine echten Dateien anfassen)
            if (!Stations.Loaded)
            {
                var coord = new StationCoordinator(new AppSettingsStore(Path.Combine(Path.GetTempPath(), "trx-unbenutzt.txt")));
                var st = new Station { RigId = RigProfiles.Ic7300.Id, Port = "COM1", Baud = "19200", Stop = "1" };
                byte keep = RigProfiles.Ic7300.Address;
                try
                {
                    RigProfiles.Ic7300.Address = RigProfiles.Ic7300.DefaultAddress;
                    Check(coord.Sync(st, RigProfiles.Ic7300, "COM5", false, "115200", "2") && st.Port == "COM5" && st.Baud == "115200" && st.Stop == "2" && st.Civ == "",
                        "Geräteabgleich: USB-Werte nicht übernommen");
                    RigProfiles.Ic7300.Address = 0x96;
                    Check(coord.Sync(st, RigProfiles.Ic7300, PortItem.NetworkName, true, "4800", "1") && st.Port == PortItem.NetworkName && st.Baud == "115200" && st.Civ == "96",
                        "Geräteabgleich: WLAN überschreibt Baudrate oder CI-V-Adresse fehlt");
                    Check(!coord.Sync(st, RigProfiles.Ic705, "COM7", false, "9600", "1") && st.Port == PortItem.NetworkName, "Geräteabgleich: anderes Modell übernommen");
                }
                finally { RigProfiles.Ic7300.Address = keep; }
            }
        }

        /// <summary>R7: Der Controller arbeitet mit dem Profil der Verbindung – Wechsel des globalen Profils oder der CI-V-Adresse wirkt nicht.</summary>
        private static void SessionProfile()
        {
            var ic = RigProfiles.Ic7300; byte keep = ic.Address;
            try
            {
                RigProfiles.Current = ic;
                var opts = new ConnectionOptions(ic, null, 19200, StopBits.One, true, null);
                var sim = opts.Rig.CreateSimulation();
                var lc = new LiveController(() => sim, s => { }, opts.Rig);
                RigProfiles.Current = RigProfiles.Ft991a; ic.Address = 0x98; // nachträglich anderes Gerät bzw. andere Adresse
                Check(lc.Rig is IcomProfile && ((IcomProfile)lc.Rig).Address == keep && lc.Rig.Id == ic.Id, "Sitzungsprofil: Controller folgt dem globalen Profil");
                var keys = new System.Collections.Concurrent.ConcurrentBag<string>(); int lives = 0;
                lc.ValueChanged += (k, v) => keys.Add(k);
                lc.StateChanged += (ok, t) => { if (ok && t == "Live") Interlocked.Increment(ref lives); };
                lc.Start();
                for (int i = 0; i < 300 && (lives == 0 || keys.Count < 6); i++) Thread.Sleep(10);
                var icomKeys = new System.Collections.Generic.HashSet<string>(opts.Rig.LiveFuncs.Select(f => f.Key));
                Check(lives > 0 && keys.Count > 0 && keys.All(icomKeys.Contains), "Sitzungsprofil: Live liest Funktionen eines anderen Profils");
                lc.Stop(5000);
                Check(new Ft991a(new CivCatBridge(new RecordingCivPort(), (IcomProfile)opts.Rig) { TimeoutMs = 1 }, s => { }) != null, "Sitzungsprofil: Ft991a ohne Profil");
            }
            finally { ic.Address = keep; }
        }

        private static void Pump(int ms, Func<bool> until = null)
        {
            var end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end && (until == null || !until())) { Application.DoEvents(); Thread.Sleep(10); }
            Application.DoEvents();
        }

        /// <summary>
        /// R3-Korrektur: Rückmeldungen, die schon eingereiht sind, werden nach Dispose bzw. bewusstem Stop verworfen
        /// (Status und Werte); der Abschlusszustand „pausiert“ wird beim Stop weiterhin gemeldet.
        /// </summary>
        private static void QueuedCallbacks()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            foreach (bool useStop in new[] { false, true })
            {
                using (var f = new Form())
                {
                    var h = f.Handle;
                    var ui = new UiDispatcher(f);
                    var lc = new LiveController(() => new SimulatedRadio(), s => { });
                    int raw = 0, shown = 0, values = 0, power = 0;
                    var states = new System.Collections.Generic.List<string>();
                    lc.StatusChanged += st => Interlocked.Increment(ref raw); // CAT-Thread, ohne die UI-Warteschlange
                    var b = new LiveEventBinding(lc, ui, c => c == lc, st => shown++, (k, v) => values++, (ok, t) => states.Add(t), on => power++);
                    lc.Start();
                    for (int i = 0; i < 500 && raw == 0; i++) Thread.Sleep(10); // bewusst nicht pumpen: Meldungen bleiben eingereiht
                    string what = useStop ? "Stop" : "Dispose";
                    if (useStop) { b.EndUpdates(); Check(lc.Stop(5000), "eingereihte Rückmeldungen: Stop nicht beendet"); }
                    else { b.Dispose(); lc.Stop(5000); }
                    Check(raw > 0 && shown == 0, "eingereihte Rückmeldungen: Testaufbau (" + what + ")");
                    Pump(300);
                    Check(shown == 0 && values == 0 && power == 0, "eingereihte Rückmeldungen nach " + what + " noch angezeigt (Status " + shown + ", Werte " + values + ", Ein/Aus " + power + ")");
                    if (useStop) Check(states.Count > 0 && states[states.Count - 1] == "pausiert", "Stop: Abschlusszustand „pausiert“ nicht gemeldet");
                    else Check(states.Count == 0, "Dispose: Zustandsmeldung nach Dispose angezeigt");
                    b.Dispose();
                }
            }
            // Wechsel: Meldungen der alten Sitzung, die vor dem Wechsel eingereiht wurden, ändern die neue Anzeige nicht
            using (var f = new Form())
            {
                var h = f.Handle;
                var ui = new UiDispatcher(f);
                var old = new LiveController(() => new SimulatedRadio(), s => { });
                var neu = new LiveController(() => new SimulatedRadio(), s => { });
                LiveController cur = old; int raw = 0, shownOld = 0;
                old.StatusChanged += st => Interlocked.Increment(ref raw);
                var bOld = new LiveEventBinding(old, ui, c => c == cur, st => shownOld++, (k, v) => { }, (ok, t) => { }, on => { });
                old.Start();
                for (int i = 0; i < 500 && raw == 0; i++) Thread.Sleep(10);
                bOld.EndUpdates(); old.Stop(5000);
                cur = neu; bOld.Dispose(); // neue Sitzung übernimmt
                Pump(300);
                Check(shownOld == 0, "Wechsel: alte Sitzung ändert nach dem Wechsel die Anzeige");
            }
        }

        /// <summary>R3: Rückmeldungen nach dem Schließen verworfen, Reihenfolge erhalten, nur aktuelle Sitzung, Handler lösbar.</summary>
        private static void Dispatcher()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            using (var f = new Form())
            {
                var h = f.Handle;
                var ui = new UiDispatcher(f);
                var seen = new System.Collections.Generic.List<int>();
                var worker = new Thread(() => { for (int i = 0; i < 20; i++) { int n = i; ui.Post(() => seen.Add(n)); } });
                worker.Start(); worker.Join();
                Pump(500, () => seen.Count == 20);
                Check(seen.SequenceEqual(Enumerable.Range(0, 20)), "UI-Rückmeldungen: Reihenfolge nicht erhalten");
                int late = 0;
                ui.Post(() => late++);
                ui.Close(); // Fenster schließt, Rückmeldung steht noch aus
                Pump(100);
                Check(late == 0, "UI-Rückmeldungen: nach dem Schließen noch ausgeführt");
            }
            var g = new Form(); var gh = g.Handle; var u2 = new UiDispatcher(g); g.Dispose();
            try { u2.Post(() => { }); } catch (Exception ex) { Check(false, "UI-Rückmeldungen: Ausnahme nach Dispose: " + ex.GetType().Name); }

            // Sitzungen: nur die aktuelle aktualisiert die Anzeige; mehrfaches Start/Stop ohne doppelte Handler
            using (var f = new Form())
            {
                var h = f.Handle;
                var ui = new UiDispatcher(f);
                var sim = new SimulatedRadio();
                var lc1 = new LiveController(() => sim, s => { });
                var lc2 = new LiveController(() => sim, s => { });
                LiveController cur = lc1;
                int status1 = 0, live1 = 0;
                var b = new LiveEventBinding(lc1, ui, c => c == cur, st => status1++, (k, v) => { }, (ok, text) => { if (ok && text == "Live") live1++; }, on => { });
                for (int i = 0; i < 2; i++)
                {
                    lc1.Start();
                    Pump(3000, () => live1 == i + 1 && status1 > 0);
                    Check(lc1.Stop(5000), "Sitzung: Stop nicht beendet");
                    Pump(100);
                }
                Check(live1 == 2, "Sitzung: Handler doppelt oder fehlend (" + live1 + " statt 2)");
                cur = lc2; // abgelöst
                int before = status1;
                lc1.Start(); Pump(800); lc1.Stop(5000); Pump(100);
                Check(status1 == before, "Sitzung: abgelöste Sitzung ändert die Anzeige");
                cur = lc1; b.Dispose();
                before = status1;
                lc1.Start(); Pump(800); lc1.Stop(5000); Pump(100);
                Check(status1 == before, "Sitzung: Handler nach Dispose noch aktiv");
            }
        }

        /// <summary>Transport, der nie antwortet (oder beim Senden einen Fehler wirft) und mitzählt, ob er geschlossen wurde.</summary>
        private sealed class SilentTransport : ICatTransport
        {
            public RigProfile Rig; public int Baud; public bool Disposed, ThrowOnSend;
            public void Send(string command) { if (ThrowOnSend) throw new IOException("Port gestört"); }
            public string ReadAnswer(int timeoutMs) { return null; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { Disposed = true; }
        }

        /// <summary>Befund 1 und 5: auch im Standby entsteht der Transport über das gewählte Profil; Fehlversuche werden geschlossen.</summary>
        private static void StandbyTransport()
        {
            foreach (var rig in new RigProfile[] { RigProfiles.Ic7300, RigProfiles.Ts590s, RigProfiles.Ft991a })
            {
                var made = new System.Collections.Generic.List<SilentTransport>();
                SerialProbe.Open = (r, p, b, s) => { var t = new SilentTransport { Rig = r, Baud = b }; made.Add(t); return t; };
                int used;
                var bauds = rig.Bauds.Select(int.Parse).ToList();
                var standby = SerialProbe.OpenWithAutoBaud(rig, "COM99", bauds[0], bauds, StopBits.One, true, null, out used) as SilentTransport;
                Check(standby != null && standby.Rig == rig && standby.Baud == bauds[0] && used == bauds[0], rig.Name + ": Standby-Transport nicht über das Profil");
                Check(made.Count == bauds.Count + 1 && made.Take(bauds.Count).All(t => t.Disposed) && !standby.Disposed, rig.Name + ": Probe-Transporte nicht geschlossen");
                var none = SerialProbe.OpenWithAutoBaud(rig, "COM99", bauds[0], bauds, StopBits.One, false, null, out used);
                Check(none == null, rig.Name + ": ohne Standby darf kein Transport offen bleiben");
            }
            // Fehler beim Senden: Transport wird trotzdem geschlossen
            SilentTransport broken = null;
            SerialProbe.Open = (r, p, b, s) => broken = new SilentTransport { Rig = r, Baud = b, ThrowOnSend = true };
            try { int used; SerialProbe.OpenWithAutoBaud(RigProfiles.Ic7300, "COM99", 19200, new[] { 19200 }, StopBits.One, true, null, out used); Check(false, "Fehler beim Senden wurde verschluckt"); }
            catch (IOException) { }
            Check(broken != null && broken.Disposed, "Transport nach Fehler beim Senden nicht geschlossen");
        }

        /// <summary>Befund 2: Stop meldet erst dann „beendet“, wenn der Thread wirklich fertig ist; kein zweiter Thread.</summary>
        private static void LiveStop()
        {
            RigProfiles.Current = RigProfiles.Ft991a;
            var release = new ManualResetEvent(false);
            int opens = 0;
            var lc = new LiveController(() =>
            {
                Interlocked.Increment(ref opens);
                release.WaitOne(10000); // Verbindungsaufbau hängt (z. B. WLAN-Anmeldung)
                return new SimulatedRadio();
            }, s => { });
            lc.Start();
            Thread.Sleep(100);
            bool stopped = lc.Stop(1200);
            Check(!stopped && lc.Running, "Stop meldet beendet, obwohl der Live-Thread noch hängt");
            lc.Start();
            Thread.Sleep(100);
            Check(opens == 1, "zweiter Live-Thread gestartet, obwohl der erste noch läuft (" + opens + ")");
            release.Set();
            Check(lc.Stop(5000) && !lc.Running, "Stop nach Freigabe nicht beendet");
        }

        /// <summary>Befund 3: ohne Antworten ist die Sicherung als unvollständig markiert, und Schreiben wird verweigert.</summary>
        private sealed class DeadCivPort : ICivPort
        {
            public bool Write(byte[] frame) { return true; }
            public bool WriteWake(byte[] frame) { return true; }
            public int Read(byte[] buffer, int timeoutMs) { return 0; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        /// <summary>Beantwortet nur die Frequenz (03).</summary>
        private sealed class NoMenusPort : ICivPort
        {
            private byte[] answer;
            public bool Write(byte[] frame)
            {
                answer = frame[4] == 0x03 ? CivFrame.Build(CivFrame.Controller, frame[2], [0x03, 0x00, 0x40, 0x07, 0x14, 0x00]) : null;
                return true;
            }
            public bool WriteWake(byte[] frame) { return true; }
            public int Read(byte[] buffer, int timeoutMs) { if (answer is not { } a) return 0; a.CopyTo(buffer, 0); answer = null; return a.Length; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        private static void IncompleteBackup()
        {
            RigProfiles.Current = RigProfiles.Ic7300;
            var bridge = new CivCatBridge(new DeadCivPort(), RigProfiles.Ic7300) { TimeoutMs = 1 };
            bool stopped = false;
            try { new IcomBackup(bridge, RigProfiles.Ic7300, s => { }).Backup(true, false, (a, b) => { }); } catch (IOException) { stopped = true; }
            Check(stopped, "Sicherung ohne Antworten läuft weiter");
            // lebt noch, beantwortet aber keine Menüs: weiterlesen und als unvollständig erkennen
            bridge = new CivCatBridge(new NoMenusPort(), RigProfiles.Ic7300) { TimeoutMs = 1 };
            var data = new IcomBackup(bridge, RigProfiles.Ic7300, s => { }).Backup(true, false, (a, b) => { });
            Check(data.NoAnswer > 100 && data.Menus.Count == 0, "Sicherung ohne Antworten nicht als unvollständig erkannt");
            bool refused = false;
            try { BackupService.RequireComplete(data); } catch (IOException) { refused = true; }
            Check(refused, "Schreiben trotz unvollständiger Vorab-Sicherung erlaubt");
            try { BackupService.RequireComplete(new BackupData()); } catch (IOException) { Check(false, "vollständige Sicherung abgelehnt"); }
        }

        /// <summary>Befund 4: fehlerhafte Sicherungsdateien werden beim Laden abgelehnt, bevor etwas ins Gerät geht.</summary>
        private static void BackupValidation()
        {
            string dir = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Func<string, bool> rejected = json =>
                {
                    string p = Path.Combine(dir, "t.json");
                    File.WriteAllText(p, json, new UTF8Encoding(false));
                    try { BackupData.Load(p); return false; } catch (InvalidDataException) { return true; }
                };
                Check(rejected("{\"Format\":\"FT991A-CAT-Backup\",\"Version\":999}"), "unbekannte Formatversion angenommen");
                Check(rejected("{\"Format\":\"FT991A-CAT-Backup\",\"Version\":1,\"Memories\":[null]}"), "null-Speicherkanal angenommen");
                Check(rejected("{\"Format\":\"FT991A-CAT-Backup\",\"Version\":1,\"Memories\":[{\"Channel\":\"001\",\"Raw\":\"a\"},{\"Channel\":\"001\",\"Raw\":\"b\"}]}"), "doppelter Kanal angenommen");
                Check(rejected("{\"Format\":\"FT991A-CAT-Backup\",\"Version\":1,\"Memories\":[{\"Channel\":\"001\"}]}"), "Kanal ohne Daten angenommen");
                Check(!rejected("{\"Format\":\"FT991A-CAT-Backup\",\"Memories\":[{\"Channel\":\"001\",\"Raw\":\"MT001\"}]}"), "ältere gültige Datei (ohne Version) abgelehnt");
                var good = new BackupData { RadioId = "IC-7300" };
                good.Menus["0001"] = "01";
                good.Memories.Add(new MemoryEntry { Channel = "0001", Label = "1", Raw = "00" });
                string gp = Path.Combine(dir, "gut.json");
                good.Save(gp);
                var back = BackupData.Load(gp);
                Check(back.Memories.Count == 1 && back.Menus["0001"] == "01", "gültige Sicherung nicht wieder geladen");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        /// <summary>R1: settings.txt ohne Oberfläche lesen und schreiben – Format unverändert, fehlende Werte bleiben „nicht vorhanden“.</summary>
        private static void Settings()
        {
            string dir = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new AppSettingsStore(Path.Combine(dir, "settings.txt"));
                Check(store.Load() == null, "Einstellungen: fehlende Datei nicht als null erkannt");
                // Datei bis 0.0.17 mit Favoriten: Die Zeile wird übergangen und leer zurückgeschrieben, alle anderen bleiben gleich
                var full = new[] { "WLAN", "38400", "1", "radio", "3", "", "4", "1", "2", "5", "IC-705", "A5" };
                var s = AppSettings.Parse(full.Select((x, i) => i == 5 ? "AF,METER,PWR" : x).ToArray());
                Check(s.HasConnection && s.Port == "WLAN" && s.DisplayColor == 3 && s.MeterStyle == 4 && s.WaterfallOff && s.ScopeMode == 2 && s.ScopeTimeBase == 5
                    && s.RigLines.Length == 2 && s.RigLines[1] == "A5", "Einstellungen: vollständige Datei falsch gelesen");
                store.Save(s);
                var back = File.ReadAllLines(Path.Combine(dir, "settings.txt"));
                Check(back.SequenceEqual(full), "Einstellungen: Lesen–Schreiben ändert das Format");
                Check(store.Load().ToLines().SequenceEqual(full), "Einstellungen: Lesen–Schreiben–Lesen nicht gleich");
                // Protokoll: ohne 13. Zeile zu, aufgeklappt bleibt gemerkt, die Gerätezeilen verrutschen nicht
                Check(!s.LogOpen && AppSettings.Parse(full.Append("1").ToArray()).LogOpen, "Einstellungen: Zustand des Protokolls falsch gelesen");
                s.LogOpen = true;
                Check(s.ToLines().SequenceEqual(full.Append("1")), "Einstellungen: aufgeklapptes Protokoll falsch geschrieben");
                var noRig = AppSettings.Parse(new AppSettings { LogOpen = true }.ToLines());
                Check(noRig.LogOpen && noRig.RigLines.All(x => x == ""), "Einstellungen: aufgeklapptes Protokoll ohne Gerätezeilen falsch");
                // Überschrift: nur Störungen melden, Verbindungsstörung nach Rückkehr des Geräts wieder löschen
                using (var h = new LogHeader())
                {
                    h.Report("12:00:00", "✓ " + L.T("Gerät bestätigt") + "   (7,040 MHz)", false);
                    Check(h.Problem == "", "Protokoll: normale Meldung als Störung gezeigt");
                    h.Report("12:00:01", L.T("Live-Betrieb beendet: ") + "x", false);
                    Check(h.Problem.StartsWith("12:00:01"), "Protokoll: Verbindungsabbruch nicht gezeigt");
                    h.Report("12:00:02", L.T("Gerät antwortet wieder – Live-Betrieb läuft."), false);
                    Check(h.Problem == "", "Protokoll: erledigte Verbindungsstörung bleibt stehen");
                    h.Report("12:00:03", "⚠ " + L.T("Gerät meldet andere Werte"), false);
                    h.Report("12:00:04", L.T("Gerät antwortet wieder – Live-Betrieb läuft."), false);
                    Check(h.Problem.StartsWith("12:00:03"), "Protokoll: Warnung ging verloren");
                    h.Open = true;
                    Check(h.Problem == "", "Protokoll: Hinweis bleibt nach dem Aufklappen stehen");
                }
                // alte, kurze Datei: nur Verbindung; alles andere „nicht vorhanden“
                var old = AppSettings.Parse(new[] { "COM4", "4800", "2" });
                Check(old.HasConnection && old.Stop == "2" && old.DisplayColor == null && old.MeterStyle == null && !old.WaterfallOff && old.RigLines.Length == 0,
                    "Einstellungen: alte kurze Datei falsch gelesen");
                Check(!AppSettings.Parse(new[] { "COM4" }).HasConnection, "Einstellungen: unvollständige Verbindungszeilen angenommen");
                // ungültige Zahlen
                var bad = AppSettings.Parse(new[] { "", "4800", "1", "radio", "x", "", "y", "0", "", "z" });
                Check(bad.DisplayColor == null && bad.MeterStyle == null && bad.ScopeMode == null && bad.ScopeTimeBase == null,
                    "Einstellungen: ungültige Zahlen nicht als „nicht vorhanden“ behandelt");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        /// <summary>Befund 6: erst temporär schreiben, dann ersetzen; keine Restdatei.</summary>
        private static void SafeWrite()
        {
            string dir = Path.Combine(Path.GetTempPath(), "trx-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                string p = Path.Combine(dir, "x.txt");
                SafeFile.WriteAllText(p, "eins", new UTF8Encoding(false));
                SafeFile.WriteAllText(p, "zwei", new UTF8Encoding(false));
                Check(File.ReadAllText(p) == "zwei" && !File.Exists(p + ".tmp"), "sicheres Speichern fehlerhaft");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
