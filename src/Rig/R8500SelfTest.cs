using System;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Selbsttest IC-R8500 (nur dokumentierte Befehle, Speicher, Sicherung) und „Netzwerk (seriell über TCP)“ gegen einen simulierten Umsetzer.</summary>
    public static partial class CivSelfTest
    {
        /// <summary>Verhält sich wie ser2net (raw): eine TCP-Verbindung, Bytes unverändert zum simulierten Gerät und zurück.</summary>
        private sealed class SerialServerSim : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly SimulatedR8500 radio;
            private volatile TcpClient client;
            private volatile bool stop;
            public int Connections;
            public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

            public SerialServerSim(SimulatedR8500 radio)
            {
                this.radio = radio;
                listener.Start();
                new Thread(Run) { IsBackground = true, Name = "Umsetzer-Simulation" }.Start();
            }

            private void Run()
            {
                while (!stop)
                {
                    try
                    {
                        using (var c = listener.AcceptTcpClient())
                        {
                            client = c; Connections++;
                            c.NoDelay = true;
                            var s = c.GetStream();
                            var frame = new System.Collections.Generic.List<byte>();
                            var buf = new byte[256];
                            int b;
                            while ((b = s.ReadByte()) >= 0)
                            {
                                if (b == 0xFE && frame.Count == 2 && frame[1] == 0xFE) continue; // Weckzeichen
                                frame.Add((byte)b);
                                if (b != 0xFD) continue;
                                radio.Accept(frame.ToArray()); frame.Clear();
                                int n;
                                while ((n = radio.Read(buf, 0)) > 0)
                                {
                                    // in zwei Teilen, wie es über eine serielle Leitung vorkommt
                                    int half = n / 2;
                                    s.Write(buf, 0, half); s.Flush(); Thread.Sleep(5); s.Write(buf, half, n - half);
                                }
                            }
                        }
                    }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    catch (SocketException) { }
                }
            }

            public void Drop() { var c = client; if (c != null) try { c.Close(); } catch { } }
            public void Dispose() { stop = true; listener.Stop(); Drop(); }
        }

        private static void R8500SelfTest()
        {
            var rp = RigProfiles.IcR8500;
            byte keep = rp.Address;
            try { R8500Profile(); R8500Commands(); R8500Backup(); SerialTcp(); }
            finally { rp.Address = keep; }
        }

        private static void R8500Profile()
        {
            var rp = RigProfiles.IcR8500;
            Check(RigProfiles.ById("IC-R8500") == rp && rp.Address == 0x4A && rp.Bauds.Last() == "19200" && !rp.SupportsNetwork && rp.SupportsSerialTcp && !rp.HasScope, "IC-R8500 Profil");
            Check(RigProfiles.All.OfType<IcomProfile>().Where(p => p != rp).All(p => !p.SupportsSerialTcp && p.HasScope == (p != RigProfiles.Ic910h) && (p.MapMode('W') == 'W') == p.HasDvAndWfm)
                && RigProfiles.Ft991a.MapMode('W') == '\0' && RigProfiles.Ts590s.MapMode('W') == '\0', "übrige Geräte: kein TCP, WFM nur IC-705 und IC-7110");
            Check(rp.InRxRange(100000) && rp.InRxRange(1296200000) && !rp.InRxRange(50000) && !rp.InRxRange(2000000000), "IC-R8500 Empfangsbereich");
            Check(rp.ModeChoices.All(m => rp.MapMode(RigControl.ModeCode(m, 100000000)) == RigControl.ModeCode(m, 100000000) && MemoryFields.ModeText(RigControl.ModeCode(m, 100000000)) == m)
                && rp.MapMode('C') == '2' && rp.MapMode('6') == '1' && rp.MapMode('7') == '3' && rp.MapMode('E') == '\0', "IC-R8500 Betriebsarten");
            Check(rp.LiveFuncs.All(f => f.Group != LiveFuncs.GSend && f.Key != "MOX"), "IC-R8500: keine Sendefunktionen");
            Check(rp.IsExpectedId("4A") && !rp.IsExpectedId("94"), "IC-R8500 Kennung");
            // Sendesperre: löschen nie, 1A 01 mit Kanal nur während der Sicherung
            Check(TxGuard.CivBlockReason(B(0x1A, 0x00, 0x00, 0x00, 0x05, 0xFF)) == "mem" && TxGuard.CivBlockReason(B(0x1A, 0x01, 0x00, 0x00, 0x05)) == "mem", "IC-R8500: Speicherbefehle gesperrt");
            using (TxGuard.BeginR8500MemoryRead())
            using (TxGuard.BeginCivRestore(null))
                Check(TxGuard.CivBlockReason(B(0x1A, 0x01, 0x00, 0x00, 0x05)) == null && TxGuard.CivBlockReason(B(0x1A, 0x00, 0x00, 0x00, 0x05, 0xFF)) == "mem"
                    && TxGuard.CivBlockReason(B(0x09)) == "mem", "IC-R8500: lesen frei, löschen auch beim Wiederherstellen gesperrt");
            Check(TxGuard.CivBlockReason(B(0x1A, 0x01, 0x00, 0x00, 0x05)) == "mem", "IC-R8500: Lesefreigabe wieder zu");
        }

        private static void R8500Commands()
        {
            var rp = RigProfiles.IcR8500;
            var sim = new SimulatedR8500 { Echo = true };
            using (var r = new Ft991a(new CivCatBridge(sim, rp), s => { }, rp))
            {
                r.Connect();
                Check(r.RadioId == "4A", "IC-R8500 verbinden");
                Check(r.ReadStatus().FrequencyHz == 145500000 && r.ReadIf().Mode == '4', "IC-R8500 Status");
                r.SendCommand("FA1296200000;");
                Check(sim.FrequencyHz == 1296200000 && r.ReadIf().FrequencyHz == 1296200000 && r.ReadStatus().FrequencyHz == 1296200000 && r.QueryFast("FA;", "FA") == "FA1296200000;", "IC-R8500: 1296,2 MHz (zehn Stellen)");
                foreach (char m in "12345BDW")
                {
                    r.SendCommand("MD0" + m + ";");
                    string a = r.QueryFast("MD0;", "MD0");
                    Check(a == "MD0" + m + ";", "IC-R8500 Betriebsart " + m + ": " + a);
                }
                // WFM aus der Kurzwelle: erst ab 30 MHz möglich, nach der Frequenz nachgeholt
                r.SendCommand("MD05;"); r.SendCommand("FA007200000;");
                r.SendCommand("MD0W;"); r.SendCommand("FA098500000;");
                Check(sim.Mode == CivMode.Wfm && sim.FrequencyHz == 98500000, "IC-R8500: KW → WFM");
                r.SendCommand("MD0W;"); r.SendCommand("MD05;"); r.SendCommand("FA007200000;");
                Check(sim.Mode == CivMode.Am && sim.FrequencyHz == 7200000, "IC-R8500: WFM → AM auf KW");
                r.SendCommand("FL03;");
                Check(sim.Filter == 3 && r.QueryFast("FL0;", "FL0") == "FL03;", "IC-R8500: AM breit");
                r.SendCommand("MD05;");
                Check(sim.Filter == 3, "IC-R8500: AM breit bleibt");
                r.SendCommand("FL01;");
                Check(r.QueryFast("MD0;", "MD0") == "MD0D;", "IC-R8500: AM schmal = AM-N");
                r.SendCommand("MD02;"); r.SendCommand("FL01;");
                Check(sim.Mode == CivMode.Usb && sim.Filter == 1 && r.QueryFast("FL0;", "FL0") == "?;", "IC-R8500: SSB ohne Filterwahl");

                string sm = r.QueryFast("SM0;", "SM0");
                Check(sm != null && sm.Length == 7, "IC-R8500 S-Meter 15 02");
                int n = sim.Received.Count;
                Check(r.QueryFast("RM5;", "RM5") == "?;" && r.QueryFast("EX006;", "EX") == "?;" && r.QueryFast("SH0;", "SH0") == "?;" && r.QueryFast("TX;", "TX") == "TX0;" && sim.Received.Count == n,
                    "IC-R8500: nicht vorhandene Funktionen ohne Busverkehr");

                // nur setzbare Werte: vorher unbekannt, danach der gesetzte
                foreach (var f in rp.LiveFuncs.Where(x => x.Key != "FIL"))
                {
                    n = sim.Received.Count;
                    Check(r.QueryFast(f.ReadCmd + ";", f.Prefix) == "?;" && sim.Received.Count == n, "IC-R8500 " + f.Key + ": vor dem Setzen unbekannt");
                    string v = f.Kind == LiveKind.Level ? f.Max.ToString() : f.Options.Last()[0], cmd = f.SetCommand(v);
                    r.SendCommand(cmd);
                    Check(r.QueryFast(f.ReadCmd + ";", f.Prefix) == cmd, "IC-R8500 " + f.Key + " setzen: " + cmd);
                }
                foreach (var w in new[] { "14 01 02 55", "14 03 02 55", "14 04 02 55", "14 05 02 55", "16 10", "16 21", "16 31", "11 30", "08 A0 19" })
                    Check(sim.Received.Contains(w), "IC-R8500 Befehl " + w);
                r.SendCommand("IS0-1200;"); r.SendCommand("IS0+0000;");
                Check(sim.Received.Contains("14 04 00 01") && sim.Received.Contains("14 04 01 28"), "IC-R8500 IF-Shift");
                // abgelehnt: bisheriger Wert bleibt
                r.SendCommand("FA000200000;"); r.SendCommand("RA02;"); r.SendCommand("RA01;");
                Check(r.QueryFast("RA0;", "RA0") == "RA02;", "IC-R8500: abgelehnter Abschwächer nicht übernommen");

                // Speicher: leere Kanäle überspringen, Bank wechseln
                r.SendCommand("BK000;"); r.SendCommand("CH0;");
                Check(r.ReadIf().State == '1' && r.ReadIf().Channel == "000" && sim.FrequencyHz == 98500000 && r.ReadIf().Mode == 'W', "IC-R8500: Bank 00, erster Kanal");
                r.SendCommand("CH0;");
                Check(r.ReadIf().Channel == "003", "IC-R8500: ▲ überspringt leere Kanäle");
                r.SendCommand("CH0;");
                Check(r.ReadIf().Channel == "000", "IC-R8500: ▲ am Ende wieder von vorn");
                r.SendCommand("CH1;");
                Check(r.ReadIf().Channel == "003", "IC-R8500: ▼");
                r.SendCommand("BK001;"); r.SendCommand("CH0;");
                Check(r.ReadIf().Channel == "005" && r.ReadIf().FrequencyHz == 1296200000, "IC-R8500: Bank 01");
                r.SendCommand("MC007;");
                var blank = r.ReadIf();
                Check(blank.Valid && blank.FrequencyHz == 0 && blank.State == '1', "IC-R8500: leerer Kanal gilt nicht als „Gerät aus“");
                r.SendCommand("MA;"); r.SendCommand("FA145500000;");
                Check(r.ReadIf().State == '0' && r.ReadIf().FrequencyHz == 145500000, "IC-R8500: zurück zur Frequenz");
                r.SendCommand("BK005;"); r.SendCommand("FA145500000;"); r.SendCommand("CH0;");
                Check(r.ReadIf().State == '0' && sim.FrequencyHz == 145500000 && !sim.BlankChannel, "IC-R8500: leere Bank, Frequenz bleibt");

                TxGuard.SetCallsign("n0call");
                try
                {
                    n = sim.Received.Count;
                    r.SendCommand("TX1;"); r.SendCommand("MX1;");
                    Check(sim.Received.Count == n, "IC-R8500: auch mit Rufzeichen kein Sendebefehl");
                }
                finally { TxGuard.SetCallsign(""); }
                Check(!sim.Received.Any(w => w.StartsWith("07") || w.StartsWith("09") || w.StartsWith("0B") || w.StartsWith("1A") || w.StartsWith("1C") || w.StartsWith("27")), "IC-R8500: nur eigene Befehle, nie gespeichert");

                r.PowerOff();
                Check(sim.PoweredOff && !r.ReadIf().Valid, "IC-R8500 aus");
                r.PowerOn();
                Check(!sim.PoweredOff && r.ReadIf().Valid && r.QueryFast("AG0;", "AG0") == "?;", "IC-R8500 ein, gesetzte Werte vergessen");
            }
        }

        private static void R8500Backup()
        {
            var rp = RigProfiles.IcR8500;
            var sim = new SimulatedR8500();
            sim.BankSize[2] = 60; sim.BankSize[3] = 20;
            sim.Memories[2055] = SimulatedR8500.MakeMemory(6070000, CivMode.Am, 3, "KW", true);
            sim.Memories[19039] = SimulatedR8500.MakeMemory(118000000, CivMode.Am, 1, "TOWER 12");
            var ib = new IcomBackup(new CivCatBridge(sim, rp), rp, s => { });
            var d = ib.Backup(true, true, (a, b) => { });
            Check(d.RadioId == "IC-R8500" && d.Menus.Count == 0 && d.NoAnswer == 0 && d.Memories.Count == 5, "IC-R8500 Sicherung: " + d.Memories.Count + " Kanäle, " + d.NoAnswer + " ohne Antwort");
            var kw = d.Memories.FirstOrDefault(m => m.Channel == "02-55");
            var tower = d.Memories.FirstOrDefault(m => m.Channel == "19-39");
            var uhf = d.Memories.FirstOrDefault(m => m.Channel == "01-05");
            Check(kw != null && kw.Frequency == "6.070000" && kw.Mode == "AM" && kw.Name == "KW" && kw.Raw.Length == 40, "IC-R8500: Kanal über 40, eigene Schrittweite");
            Check(tower != null && tower.Mode == "AM-N" && tower.Name == "TOWER 12" && uhf != null && uhf.Frequency == "1296.200000", "IC-R8500 Speicher entschlüsselt");

            string file = Path.Combine(Path.GetTempPath(), "icr8500_selftest.json");
            d.Save(file);
            var loaded = BackupData.Load(file);
            try { File.Delete(file); } catch { }
            Check(loaded.RadioId == "IC-R8500" && loaded.Memories.Count == 5, "IC-R8500 Sicherungsdatei");
            var want = sim.Memories.ToDictionary(k => k.Key, k => IcomBackup.ToHex(k.Value));
            sim.Memories.Remove(2055);
            sim.Memories[1005] = SimulatedR8500.MakeMemory(433500000, CivMode.Fm, 1, "FALSCH");
            var rs = ib.RestoreMemories(loaded, (a, b) => { });
            Check(rs.Written == 2 && rs.Unchanged == 3 && rs.Failed == 0 && want.All(k => IcomBackup.ToHex(sim.Memories[k.Key]) == k.Value), "IC-R8500 Kanäle zurückgeschrieben");
            loaded.Memories[0].Raw = "FF"; loaded.Memories[1].Raw = loaded.Memories[1].Raw + "00";
            rs = ib.RestoreMemories(loaded, (a, b) => { });
            Check(rs.Failed == 2 && !sim.Received.Any(w => w.StartsWith("1A 00") && w.EndsWith(" FF")), "IC-R8500: ungültige Datensätze nicht geschrieben");
            Check(IcomBackup.ParseR8500Key("20-00") == null && IcomBackup.ParseR8500Key("00-800") == null && IcomBackup.ParseR8500Key("5") == null, "IC-R8500 Kanaladressen");
        }

        private static void SerialTcp()
        {
            var rp = RigProfiles.IcR8500;
            string h; int p;
            Check(TcpAddress.TryParse("tcp://192.168.1.30:4000", out h, out p) && h == "192.168.1.30" && p == 4000
                && TcpAddress.TryParse(TcpAddress.Join(" fe80::1 ", "4000"), out h, out p) && h == "fe80::1" && p == 4000
                && !TcpAddress.TryParse("tcp://:4000", out h, out p) && !TcpAddress.TryParse("tcp://pi:0", out h, out p) && !TcpAddress.TryParse("tcp://pi:70000", out h, out p)
                && !TcpAddress.TryParse("COM5", out h, out p), "TCP-Adresse prüfen");
            var st = new Station { RigId = "IC-R8500", Port = "tcp://pi:4000" };
            Check(st.UsesTcp && !st.UsesNetwork && st.ConnectionText.EndsWith("pi:4000") && new PortItem { Name = st.Port }.IsTcp && !new PortItem { Name = "COM5" }.IsTcp, "Gerät mit TCP-Verbindung");

            var f = new RadioConnectionFactory(x => null, s => { });
            Func<RigProfile, int, ConnectionOptions> opt = (rig, port) => new ConnectionOptions(rig, "tcp://127.0.0.1:" + port, 19200, StopBits.One, false, null);
            var radio = new SimulatedR8500();
            int lastPort;
            using (var srv = new SerialServerSim(radio))
            {
                lastPort = srv.Port;
                var o1 = opt(rp, srv.Port);
                Check(o1.IsTcp && !o1.IsNetwork && o1.NetworkText != null, "TCP: Verbindungseinstellungen");
                using (var r = new Ft991a(f.Open(o1, false).Transport, s => { }, rp))
                {
                    r.Connect();
                    r.SendCommand("FA1296200000;"); r.SendCommand("MD02;");
                    Check(r.RadioId == "4A" && radio.FrequencyHz == 1296200000 && r.ReadIf().FrequencyHz == 1296200000 && r.ReadIf().Mode == '2', "TCP: Frequenz und Betriebsart");
                    int n = radio.Received.Count;
                    Check(!((CivCatBridge)r.Transport).Port.Write(CivFrame.Build(0x4A, 0xE0, 0x1C, 0x00, 0x01)) && radio.Received.Count == n, "TCP: Sendesperre");
                    r.PowerOff(); Check(radio.PoweredOff, "TCP: ausschalten");
                    r.PowerOn(); Thread.Sleep(200); Check(!radio.PoweredOff && r.ReadIf().Valid, "TCP: einschalten mit Weckzeichen");
                    srv.Drop();
                    bool lost = false;
                    try { for (int i = 0; i < 5; i++) r.ReadIf(); } catch (IOException) { lost = true; }
                    Check(lost, "TCP: Verbindungsabbruch gemeldet");
                }
                // Gerät aus: Live-Betrieb hält die Verbindung, sonst Meldung
                radio.PoweredOff = true;
                bool silent = false;
                try { f.Open(o1, false); } catch (RadioSilentException) { silent = true; }
                var c = f.Open(o1, true);
                Check(silent && !c.Answered, "TCP: Gerät antwortet nicht");
                c.Transport.Dispose();
                radio.PoweredOff = false;

                // Live-Betrieb über TCP
                RigProfiles.Current = rp;
                var lc = new LiveController(ct => f.Open(o1, true, ct).Transport, s => { }, o1.Rig);
                long seen = 0; int sm = -1;
                lc.StatusChanged += x => { seen = x.FrequencyHz; sm = x.SMeter; };
                string verified = null;
                lc.Verified += (w, d, good) => verified = w + good;
                Func<Func<bool>, bool> wait = q => { for (int i = 0; i < 200 && !q(); i++) Thread.Sleep(50); return q(); };
                lc.Start();
                Check(wait(() => seen == 1296200000 && sm >= 0), "TCP: Live-Betrieb liest Frequenz und S-Meter");
                lc.Enqueue("MD0W;FA098500000;", "Test");
                Check(wait(() => verified != null) && verified == "FA098500000;MD0W;True" && wait(() => seen == 98500000), "TCP: Live-Abstimmung bestätigt (" + verified + ")");
                Check(lc.Stop(), "TCP: Live-Betrieb beendet");
            }
            bool refused = false, wrongRig = false;
            try { f.Open(opt(rp, lastPort), true); } catch (RadioSilentException) { } catch (IOException) { refused = true; }
            try { f.Open(opt(RigProfiles.Ic7300, lastPort), true); } catch (IOException) { wrongRig = true; }
            Check(refused && wrongRig, "TCP: kein Umsetzer bzw. nicht freigegebenes Gerät");
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                bool canceled = false;
                try { new TcpCivPort("127.0.0.1", lastPort, cts.Token).Dispose(); } catch (OperationCanceledException) { canceled = true; }
                Check(canceled, "TCP: Abbruch beim Verbinden");
            }
        }
    }
}
