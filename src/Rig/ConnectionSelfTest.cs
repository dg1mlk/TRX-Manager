#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>
    /// Selbsttest „Verbindung und Senden“: Nach einem Abriss beim Senden kommt das Gerät beim nächsten Kontakt zurück auf Empfang, ein vorgemerkter
    /// Durchgang wird nie später nachgeholt, und eine fehlende Antwort verstellt nichts. Nur simulierte Geräte.
    /// </summary>
    internal static class ConnectionSelfTest
    {
        private static TextWriter log = TextWriter.Null;
        private static bool ok;
        private static readonly object gate = new();

        private static void Check(bool condition, string what)
        {
            if (condition) return;
            lock (gate) { ok = false; log.WriteLine("  Verbindung FEHLER: " + what); }
        }

        public static bool Run(TextWriter output)
        {
            log = output; ok = true;
            string keep = TxGuard.Callsign;
            try
            {
                TxGuard.SetCallsign("DL1ABC");
                // je eigene Geräte: gleichzeitig
                Action[] tests = [ReleaseAfterLostConnection, ReconnectAlone, ReleaseAfterSilence, NothingSentLater, NothingSentAfterReading, VoxNotLater, FilterStays, KenwoodDataMode, Network, BackupWithGaps, PcAudio];
                Task.WaitAll(tests.Select(test => Task.Factory.StartNew(test, TaskCreationOptions.LongRunning)).ToArray());
            }
            catch (Exception ex) { Check(false, ex.ToString()); }
            finally { TxGuard.SetCallsign(keep); }
            log.WriteLine("Verbindung: Rückkehr auf Empfang nach Abriss, kein nachgeholtes Senden, Filter und Datenmodus bei Aussetzern, WLAN mit Verlust und Funkloch " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static bool Until(Func<bool> done, int ms = 8000) { return SpinWait.SpinUntil(() => { if (done()) return true; Thread.Sleep(5); return false; }, ms); }

        /// <summary>FT-991A an einer Leitung, die abreißt (Fehler) oder verstummt.</summary>
        private sealed class Line(SimulatedRadio radio) : ICatTransport
        {
            public volatile bool Broken, Silent;
            public void Send(string command)
            {
                if (Broken) throw new IOException("Verbindung unterbrochen");
                if (!Silent) lock (radio) radio.Send(command);
            }
            public string? ReadAnswer(int timeoutMs) { if (Broken) throw new IOException("Verbindung unterbrochen"); return Silent ? null : radio.ReadAnswer(timeoutMs); }
            public void DiscardInput() { radio.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        private static TxJob Job(Action? keyed = null) { return new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 30, Keyed = keyed }; }

        private static LiveController Start(ICatTransport line, RigProfile rig, PendingRelease release)
        {
            var live = new LiveController(() => line, _ => { }, rig) { Release = release };
            live.Start();
            Check(Until(() => live.RadioOn == true), "Live-Betrieb startet nicht");
            return live;
        }

        /// <summary>Verbindung reißt beim Senden ab, das Gerät sendet weiter: Die nächste Verbindung schickt es als Erstes auf Empfang.</summary>
        private static void ReleaseAfterLostConnection()
        {
            var radio = new SimulatedRadio { SimVfo = true };
            var line = new Line(radio);
            var release = new PendingRelease();
            var live = Start(line, RigProfiles.Ft991a, release);
            using var keyed = new ManualResetEventSlim();
            var sending = live.TransmitAsync(Job(keyed.Set));
            Check(keyed.Wait(5000), "Abriss: vorher nicht auf Senden");
            line.Broken = true;
            Check(sending.Wait(8000) && sending.Result.MayStillTransmit && radio.Transmitting && release.Open, "Abriss beim Senden: nicht als offen gemerkt");
            live.Stop();
            line.Broken = false;
            var next = Start(line, RigProfiles.Ft991a, release);
            Check(Until(() => !radio.Transmitting && !release.Open, 3000), "Gerät sendet nach dem Wiederverbinden weiter");
            next.Stop();
        }

        /// <summary>Kabel gezogen und wieder gesteckt: Der Live-Betrieb läuft von selbst weiter, auch die Rückkehr auf Empfang kommt an.</summary>
        private static void ReconnectAlone()
        {
            var radio = new SimulatedRadio { SimVfo = true };
            var line = new Line(radio);
            var release = new PendingRelease();
            var live = Start(line, RigProfiles.Ft991a, release);
            var states = new System.Collections.Concurrent.ConcurrentQueue<string>();
            live.StateChanged += (_, text) => states.Enqueue(text);
            using var keyed = new ManualResetEventSlim();
            var sending = live.TransmitAsync(Job(keyed.Set));
            Check(keyed.Wait(5000), "Kabel gezogen: vorher nicht auf Senden");
            line.Broken = true;
            Check(sending.Wait(8000) && Until(() => states.Contains("getrennt")) && live.Running, "Kabel gezogen: nicht gemeldet oder Live-Betrieb beendet");
            line.Broken = false;
            Check(Until(() => live.RadioOn == true && !radio.Transmitting && !release.Open), "Kabel wieder gesteckt: nicht von selbst verbunden");
            live.Stop();
        }

        /// <summary>
        /// WLAN gegen ein simuliertes Gerät: Jede fünfte Antwort geht verloren und wird nachgefordert, ohne dass die Abfrage scheitert. Schließt das Gerät
        /// seinen Port, stürzt nichts ab. Nach einem Funkloch verbindet sich der Live-Betrieb von selbst.
        /// </summary>
        private static void Network()
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true);
            var server = new IcomNetSimServer(sim, "dg1test", "geheim1", "IC-7110");
            var settings = new IcomNetSettings { Host = "127.0.0.1", ControlPort = server.ControlPort, SerialPort = server.SerialPort, AudioPort = server.AudioPort, User = "dg1test", Password = "geheim1" };
            try
            {
                using (var port = new IcomNetCivPort(settings, "IC-7110"))
                {
                    var bridge = new CivCatBridge(port, RigProfiles.Ic7110);
                    server.LoseEvery = 5;
                    int missing = 0;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < 40; i++) if (bridge.RawQuery([0x15, 0x02], out _) == null) missing++;
                    server.LoseEvery = 0;
                    Check(missing == 0 && server.CivRequests > 0, $"WLAN: {missing} von 40 Antworten fehlen trotz Nachforderung ({server.CivRequests} Anfragen, {watch.ElapsedMilliseconds} ms)");
                }
                int opened = 0;
                var states = new System.Collections.Concurrent.ConcurrentQueue<string>();
                var live = new LiveController(ct => { Interlocked.Increment(ref opened); return RigProfiles.Ic7110.OpenNetwork(settings, ct); }, _ => { }, RigProfiles.Ic7110);
                live.StateChanged += (_, text) => states.Enqueue(text);
                live.Start();
                Check(Until(() => live.RadioOn == true, 12000), "WLAN: Live-Betrieb startet nicht");
                server.Mute = true;
                Check(Until(() => states.Contains("getrennt"), 15000) && live.Running, "WLAN: Funkloch nicht bemerkt");
                server.Mute = false;
                Check(Until(() => live.RadioOn == true, 15000) && opened >= 2, "WLAN: nach dem Funkloch nicht von selbst verbunden");
                server.Mute = true;
                Check(Until(() => live.RadioOn == false, 15000), "WLAN: zweites Funkloch nicht bemerkt");
                Thread.Sleep(2000); // mitten im neuen Verbindungsaufbau
                var stop = System.Diagnostics.Stopwatch.StartNew();
                Check(live.Stop(5000) && stop.ElapsedMilliseconds < 2500, $"WLAN: Beenden beim Verbinden dauert {stop.ElapsedMilliseconds} ms");
            }
            finally { server.Dispose(); }

            // Gegenstelle weg: Senden meldet „Port nicht erreichbar“, das darf den Kanal nicht abbrechen
            using var peer = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            int peerPort = ((System.Net.IPEndPoint)peer.Client.LocalEndPoint!).Port;
            using var stream = new IcomNetStream("Test", "127.0.0.1", peerPort);
            var answering = new Thread(() =>
            {
                var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                try
                {
                    while (true)
                    {
                        var p = peer.Receive(ref from);
                        ushort type = IcomNet.Type(p);
                        if (type == IcomNet.TAreYouThere || type == IcomNet.TReady) peer.Send(IcomNet.Header(16, type == IcomNet.TReady ? type : IcomNet.TIAmHere, 1, [1, 2, 3, 4], p[8..12]), 16, from);
                    }
                }
                catch (System.Net.Sockets.SocketException) { }
                catch (ObjectDisposedException) { }
            }) { IsBackground = true };
            answering.Start();
            stream.Open(3000);
            peer.Close();
            try { for (int i = 0; i < 5; i++) { stream.SendTracked(IcomNet.Header(16, IcomNet.TData, 0, stream.MyId, stream.PeerId)); Thread.Sleep(30); } }
            catch (System.Net.Sockets.SocketException ex) { Check(false, "WLAN: Sendefehler bricht die Verbindung ab: " + ex.SocketErrorCode); }

            var asked = new List<ushort>();
            var gaps = new IcomGaps(asked.Add);
            foreach (ushort seq in new ushort[] { 65533, 65534, 1, 65535, 0, 2, 2, 40, 41 }) gaps.Add(seq);
            Check(asked.SequenceEqual(new ushort[] { 65535, 0 }), "WLAN: Lücken falsch erkannt: " + string.Join(" ", asked));
        }

        /// <summary>Wie eben, aber die Leitung bleibt nur stumm (WLAN-Aussetzer): dieselbe Sitzung holt es nach.</summary>
        private static void ReleaseAfterSilence()
        {
            var radio = new SimulatedRadio { SimVfo = true };
            var line = new Line(radio);
            var release = new PendingRelease();
            var live = Start(line, RigProfiles.Ft991a, release);
            using var keyed = new ManualResetEventSlim();
            var job = Job(keyed.Set);
            var sending = live.TransmitAsync(job);
            Check(keyed.Wait(5000), "Aussetzer: vorher nicht auf Senden");
            line.Silent = true;
            job.Release();
            Check(sending.Wait(8000) && sending.Result.MayStillTransmit && radio.Transmitting, "Aussetzer beim Senden: Testaufbau");
            line.Silent = false;
            Check(Until(() => !radio.Transmitting && !release.Open, 5000), "Gerät sendet nach dem Aussetzer weiter");
            live.Stop();
        }

        /// <summary>COM-Port verschwunden (Gerät aus): Ein Klick auf Senden wird gleich abgelehnt und nicht beim Einschalten nachgeholt.</summary>
        private static void NothingSentLater()
        {
            var civ = new SimulatedCivRadio(0x94) { FrequencyHz = 14070000, Mode = CivMode.Usb, Data = true };
            bool gone = false;
            var port = new GonePort(civ, () => Volatile.Read(ref gone));
            var live = new LiveController(() => Volatile.Read(ref gone) ? throw new IOException("Port weg") : new CivCatBridge(port, RigProfiles.Ic7300) { TimeoutMs = 20 }, _ => { }, RigProfiles.Ic7300);
            live.Start();
            Check(Until(() => live.RadioOn == true), "IC-7300: Live-Betrieb startet nicht");
            live.RequestPowerOff();
            Check(Until(() => live.RadioOn == false), "IC-7300: nicht aus");
            Volatile.Write(ref gone, true);
            Thread.Sleep(1800);
            var sending = live.TransmitAsync(Job());
            Check(sending.Wait(5000) && !sending.Result.WasKeyed && sending.Result.Error != null, "Port weg: Senden bleibt vorgemerkt");
            civ.PoweredOff = false;
            Volatile.Write(ref gone, false);
            Thread.Sleep(2500);
            Check(!civ.Written.ToArray().Contains("1C 00 01"), "Port wieder da: altes Senden nachgeholt");
            sending.ContinueWith(_ => { });
            live.Stop();
        }

        private sealed class GonePort(SimulatedCivRadio radio, Func<bool> gone) : ICivPort
        {
            private void Test() { if (gone()) throw new IOException("Port weg"); }
            public bool Write(byte[] frame) { Test(); return radio.Write(frame); }
            public bool WriteWake(byte[] frame) { Test(); return radio.WriteWake(frame); }
            public int Read(byte[] buffer, int timeoutMs) { Test(); return radio.Read(buffer, timeoutMs); }
            public void DiscardInput() { Test(); radio.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        /// <summary>Senden gleich nach dem Start einer Sicherung: nicht erst nach deren Ende (Minuten später) auf Sendung gehen.</summary>
        private static void NothingSentAfterReading()
        {
            var radio = new SimulatedRadio { SimVfo = true };
            var live = Start(new Line(radio), RigProfiles.Ft991a, new PendingRelease());
            var reading = live.RunExclusiveAsync(_ => Thread.Sleep(600), _ => { });
            var sending = live.TransmitAsync(Job());
            Check(reading.Wait(5000) && sending.Wait(2000) && !sending.Result.WasKeyed && !radio.WrittenCommands.Contains("TX1;"), "nach dem Lesen nachträglich gesendet");
            live.Stop();
        }

        /// <summary>VOX beim Senden gewählt, dann fällt das Gerät aus: nicht viel später einschalten.</summary>
        private static void VoxNotLater()
        {
            var radio = new SimulatedRadio { SimVfo = true, SimMode = '2' };
            var line = new Line(radio);
            var live = Start(line, RigProfiles.Ft991a, new PendingRelease());
            using var keyed = new ManualResetEventSlim();
            var job = TxJob.Voice();
            job.Keyed = keyed.Set;
            var sending = live.TransmitAsync(job);
            Check(keyed.Wait(5000), "VOX: vorher nicht auf Senden");
            live.Set(RigProfiles.Ft991a.LiveFuncs.First(f => f.Key == "VOX"), "1");
            Thread.Sleep(400);
            string? Vox() { lock (radio) return radio.LiveValue("VOX"); }
            line.Silent = true;
            job.Release();
            Check(sending.Wait(8000) && Until(() => live.RadioOn == false), "VOX: Ausfall nicht bemerkt");
            line.Silent = false;
            Check(Until(() => live.RadioOn == true), "VOX: Gerät nicht wieder da");
            Thread.Sleep(600);
            Check(Vox() is null or "0", "VOX nach dem Ausfall von selbst eingeschaltet");
            live.Stop();
        }

        /// <summary>Bleibt die Antwort auf die Filterabfrage aus, darf die Betriebsart nicht mit FIL1 gesetzt werden.</summary>
        private static void FilterStays()
        {
            var civ = new SimulatedCivRadio(0x94) { FrequencyHz = 14070000, Mode = CivMode.Usb, Filter = 2 };
            var port = new DropPort(civ) { Drop = p => p.Length == 1 && p[0] == 0x04 };
            var bridge = new CivCatBridge(port, RigProfiles.Ic7300) { TimeoutMs = 5 };
            bridge.Send("MD01;");
            Check(civ.Filter == 2 && civ.Mode == CivMode.Usb, "Filter unbekannt: auf FIL" + civ.Filter + " verstellt");
            port.Drop = null;
            bridge.Send("MD01;");
            Check(civ.Filter == 2 && civ.Mode == CivMode.Lsb, "Betriebsart setzen: Filter nicht beibehalten");
        }

        private sealed class DropPort(SimulatedCivRadio radio) : ICivPort
        {
            public Func<byte[], bool>? Drop;
            public bool Write(byte[] frame) { return Drop != null && CivFrame.Parse(frame) is { } f && Drop(f.Payload) || radio.Write(frame); }
            public bool WriteWake(byte[] frame) { return radio.WriteWake(frame); }
            public int Read(byte[] buffer, int timeoutMs) { return radio.Read(buffer, timeoutMs); }
            public void DiscardInput() { radio.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        /// <summary>TS-590S: ohne Antwort auf DA ist die Betriebsart unbekannt; ohne Status im Datenmodus bleiben die Messwerte beim Senden.</summary>
        private static void KenwoodDataMode()
        {
            var radio = new SimulatedKenwoodRadio { FrequencyHz = 14070000, Mode = '2', Data = true };
            var port = new KenwoodDrop(radio);
            var bridge = new KenwoodCatBridge(port, RigProfiles.Ts590s) { TimeoutMs = 5 };
            string? Ask(string c) { bridge.DiscardInput(); bridge.Send(c); return bridge.ReadAnswer(5); }
            Check(Ask("MD0;") == "MD0C;", "TS-590S: Datenmodus nicht gelesen");
            port.Lost = "DA;";
            Check(Ask("MD0;") == null, "TS-590S: ohne Antwort auf DA als USB gemeldet");
            port.Lost = "IF;";
            bridge.Send("TX1;");
            Check(Ask("IF;") != null && Ask("RM5;") is { } po && po != "RM5000;", "TS-590S: Leistung beim Senden im Datenmodus 0");
            bridge.Send("TX0;");
            Check(Ask("IF;") != null && Ask("RM5;") == "RM5000;", "TS-590S: nach dem Senden noch Leistung");
        }

        private sealed class KenwoodDrop(SimulatedKenwoodRadio radio) : IKenwoodPort
        {
            public string Lost = "";
            /// <summary>So viele der Befehle Lost gehen verloren.</summary>
            public int Times = int.MaxValue;
            public bool Dead;
            public string? Late;
            public int Asked;
            public bool Write(string command) { Asked++; return Dead || (command == Lost && Times-- > 0) || radio.Write(command); }
            public string? Read(int timeoutMs) { if (Late is { } late) { Late = null; return late; } return radio.Read(timeoutMs); }
            public void DiscardInput() { radio.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        /// <summary>Sicherung TS-590S: Eine verlorene Antwort wird nachgefragt; fehlt sie ganz, gilt die Sicherung als unvollständig und nichts Falsches steht darin.</summary>
        private static void BackupWithGaps()
        {
            var radio = new SimulatedKenwoodRadio();
            string rx = SimulatedKenwoodRadio.MakeMemory(145600000, '4', false, "SPLIT"), tx = SimulatedKenwoodRadio.MakeMemory(145000000, '4', false, "SPLIT");
            radio.Memories[20] = [rx, tx];
            var port = new KenwoodDrop(radio);
            BackupData Read() => new KenwoodBackup(new KenwoodCatBridge(port, RigProfiles.Ts590s) { TimeoutMs = 5 }, RigProfiles.Ts590s, s => { }).Backup(false, true, (a, b) => { });
            string? Raw(BackupData d, string channel) => d.Memories.FirstOrDefault(m => m.Channel == channel)?.Raw;

            var whole = Read();
            Check(whole.NoAnswer == 0 && Raw(whole, "020") == rx + "|" + tx, "Sicherung: Split-Kanal nicht vollständig gelesen");
            (port.Lost, port.Times) = ("MR1020;", 1);
            var once = Read();
            Check(once.NoAnswer == 0 && Raw(once, "020") == rx + "|" + tx, "Sicherung: verlorene Antwort nicht nachgefragt");
            port.Times = int.MaxValue;
            var gap = Read();
            Check(gap.NoAnswer == 1 && Raw(gap, "020") == null, "Sicherung: Split-Kanal ohne zweite Hälfte als Simplex gesichert");
            (port.Lost, port.Late) = ("", "MR0 20" + rx + ";"); // verspätet, kommt bei Kanal 00 an
            var late = Read();
            Check(late.NoAnswer == 0 && Raw(late, "000") == Raw(whole, "000"), "Sicherung: verspätete Antwort unter falscher Kanalnummer gesichert");

            port.Dead = true; port.Asked = 0;
            bool stopped = false;
            try { Read(); } catch (IOException) { stopped = true; }
            Check(stopped && port.Asked < 30, $"Sicherung: läuft bei verstummtem Gerät weiter ({port.Asked} Abfragen)");
        }

        /// <summary>Ton am PC: abgezogenes Wiedergabegerät, später wieder da.</summary>
        private static void PcAudio()
        {
            var keep = WlanAudioPlayer.Open;
            int retry = WlanAudioPlayer.RetryMs;
            FakeOutput? device = null;
            int opened = 0, closed = 0;
            bool present = false;
            FakeOutput Opened() { Interlocked.Increment(ref opened); return new FakeOutput(() => Interlocked.Increment(ref closed)); }
            WlanAudioPlayer.RetryMs = 20;
            WlanAudioPlayer.Open = _ => !Volatile.Read(ref present) ? null : device = Opened();
            bool Plays() => Until(() => { IcomNetAudio.Publish(new short[960]); return device is { Written: > 2 }; }, 3000);
            try
            {
                WlanAudioPlayer.Start();
                Check(Until(() => WlanAudioPlayer.Silent, 2000) && WlanAudioPlayer.Running, "Ton am PC: fehlendes Wiedergabegerät nicht gemeldet");
                Volatile.Write(ref present, true);
                Check(Plays() && !WlanAudioPlayer.Silent, "Ton am PC: läuft nicht an, wenn das Wiedergabegerät da ist");
                device!.Failed = true;
                Check(Until(() => { IcomNetAudio.Publish(new short[960]); return opened == 2; }, 3000) && Plays(), "Ton am PC: nach abgezogenem Wiedergabegerät stumm");
            }
            finally
            {
                WlanAudioPlayer.Stop();
                WlanAudioPlayer.Open = keep; WlanAudioPlayer.RetryMs = retry;
            }
            Check(!WlanAudioPlayer.Running && opened == closed, $"Ton am PC: {opened} mal geöffnet, {closed} mal geschlossen");
        }

        private sealed class FakeOutput(Action onClose) : IPcmOutput
        {
            public volatile int Written;
            public bool Ready => true;
            public bool Failed { get; set; }
            public void Write(short[] chunk) { Written++; }
            public void Dispose() { onClose(); }
        }
    }
}
