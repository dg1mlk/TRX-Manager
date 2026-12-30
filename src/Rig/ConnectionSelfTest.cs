#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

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

        private static void Check(bool condition, string what)
        {
            if (condition) return;
            ok = false; log.WriteLine("  Verbindung FEHLER: " + what);
        }

        public static bool Run(TextWriter output)
        {
            log = output; ok = true;
            string keep = TxGuard.Callsign;
            try
            {
                TxGuard.SetCallsign("DL1ABC");
                ReleaseAfterLostConnection();
                ReleaseAfterSilence();
                NothingSentLater();
                NothingSentAfterReading();
                VoxNotLater();
                FilterStays();
                KenwoodDataMode();
            }
            catch (Exception ex) { Check(false, ex.ToString()); }
            finally { TxGuard.SetCallsign(keep); }
            log.WriteLine("Verbindung: Rückkehr auf Empfang nach Abriss, kein nachgeholtes Senden, Filter und Datenmodus bei Aussetzern " + (ok ? "OK" : "FEHLER"));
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
            Check(Until(() => !live.Running), "Abriss: Live-Betrieb läuft weiter");
            line.Broken = false;
            var next = Start(line, RigProfiles.Ft991a, release);
            Check(Until(() => !radio.Transmitting && !release.Open, 3000), "Gerät sendet nach dem Wiederverbinden weiter");
            next.Stop();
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
            public bool Write(string command) { return command == Lost || radio.Write(command); }
            public string? Read(int timeoutMs) { return radio.Read(timeoutMs); }
            public void DiscardInput() { radio.DiscardInput(); }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }
    }
}
