using System;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Selbsttest IC-910H: Profil, Bandwechsel über Haupt- und Nebenband, Funktionen mit und ohne Abfrage, Split, Sendeschutz.</summary>
    public static partial class CivSelfTest
    {
        private static void Ic910SelfTest()
        {
            var rp = RigProfiles.Ic910h;
            byte keep = rp.Address;
            try { Ic910Profile(); Ic910Frequency(); Ic910Modes(); Ic910Functions(); Ic910Shift(); Ic910Transmit(); }
            finally { rp.Address = keep; TxGuard.SetCallsign(""); }
        }

        private static Ft991a Ic910Radio(SimulatedIc910 sim)
        {
            var r = new Ft991a(new CivCatBridge(sim, RigProfiles.Ic910h), s => { }, RigProfiles.Ic910h);
            r.Connect();
            return r;
        }

        private static void Ic910Profile()
        {
            var rp = RigProfiles.Ic910h;
            Check(RigProfiles.ById("IC-910H") == rp && rp.Address == 0x60 && rp.Bauds.Last() == "19200" && rp.CanTransmit && !rp.HasScope && !rp.SupportsNetwork && !rp.SupportsSerialTcp, "IC-910H Profil");
            Check(!rp.CanSwitchPower && !rp.SupportsBackup && rp.MemoriesUnavailableText != null && rp.MenusUnavailableText != null && rp.MenuSwitches.Count == 0
                && RigProfiles.All.Where(p => p != rp).All(p => p.CanSwitchPower && p.SupportsBackup && p.MemoriesUnavailableText == null), "IC-910H: ohne Ein/Aus und Sicherung, alle anderen mit");
            Check(rp.InRxRange(145800000) && rp.InRxRange(437550000) && rp.InRxRange(1296200000) && !rp.InRxRange(14200000) && !rp.InRxRange(50100000) && !rp.InRxRange(500000000), "IC-910H Empfangsbereich");
            Check(rp.MaxPowerWattsAt(145500000) == 100 && rp.MaxPowerWattsAt(435000000) == 75 && rp.MaxPowerWattsAt(1296200000) == 10, "IC-910H Leistung je Band");
            Check(new string("123456789ABCDEW".Select(c => rp.MapMode(c) == '\0' ? '-' : rp.MapMode(c)).ToArray()) == "1234-13124" + "42---", "IC-910H Betriebsarten: nur LSB, USB, CW und FM");
            Check(rp.IsExpectedId("60") && !rp.IsExpectedId("94"), "IC-910H Kennung");
        }

        private static void Ic910Frequency()
        {
            // 05 nimmt nur das Band von MAIN: 2 m ↔ 70 cm durch Tauschen mit SUB, jedes Band behält seine Betriebsart
            var sim = new SimulatedIc910();
            using (var r = Ic910Radio(sim))
            {
                Check(r.RadioId == "60" && r.ReadIf().FrequencyHz == 145500000 && r.ReadIf().Mode == '4' && r.ReadStatus().FrequencyHz == 145500000, "IC-910H verbinden und Status");
                r.SendCommand("FA145800000;");
                Check(sim.Main.Hz == 145800000 && sim.Received.All(w => !w.StartsWith("07")), "IC-910H: im selben Band ohne Tausch");
                r.SendCommand("FA437550000;");
                Check(sim.Main.Hz == 437550000 && sim.Main.Mode == CivMode.Usb && sim.Sub.Hz == 145800000 && r.ReadIf().FrequencyHz == 437550000, "IC-910H: nach 70 cm");
                r.SendCommand("MD01;"); r.SendCommand("FA145900000;");
                Check(sim.Main.Hz == 145900000 && sim.Main.Mode == CivMode.Lsb && sim.Sub.Hz == 437550000 && sim.Sub.Mode == CivMode.Usb, "IC-910H: Betriebsart geht mit ins neue Band, das alte behält seine");
                r.SendCommand("MD02;"); r.ReadIf(); r.SendCommand("FA435000000;");
                Check(sim.Main.Hz == 435000000 && sim.Sub.Mode == CivMode.Usb, "IC-910H: frühere Betriebsart wird nicht verschoben");
                // 23 cm ist in keinem der beiden Bänder gewählt: ehrlich abgelehnt, alles bleibt
                var before = (sim.Main.Hz, sim.Sub.Hz);
                Check(r.QueryFast("FA1296200000;", "FA") == "?;" && (sim.Main.Hz, sim.Sub.Hz) == before, "IC-910H: nicht erreichbares Band abgelehnt");
                sim.AcceptsOtherBand = true;
                r.SendCommand("FA1296200000;");
                Check(sim.Main.Hz == 1296200000 && r.ReadIf().FrequencyHz == 1296200000, "IC-910H: 23 cm, wenn das Gerät es annimmt");
                // nicht beim Senden
                sim.AcceptsOtherBand = false; sim.Main.Hz = 145500000; sim.Transmitting = true;
                int swaps = sim.Received.Count(w => w == "07 B0");
                Check(r.QueryFast("FA435100000;", "FA") == "?;" && sim.Received.Count(w => w == "07 B0") == swaps, "IC-910H: Bandtausch beim Senden");
                sim.Transmitting = false; sim.SwapsBands = false;
                Check(r.QueryFast("FA435100000;", "FA") == "?;" && sim.Main.Hz == 145500000, "IC-910H: 07 B0 ohne Wirkung");
                int n = sim.Received.Count;
                Check(r.QueryFast("FA014200000;", "FA") == "?;" && sim.Received.Count == n, "IC-910H: Kurzwelle ohne Busverkehr abgelehnt");
                sim.Silent = true;
                Check(!r.ReadIf().Valid, "IC-910H: nur das eigene Echo zählt nicht als Antwort");
            }
        }

        private static void Ic910Modes()
        {
            foreach (byte fm in new byte[] { 0x04, 0x05 })
            {
                var sim = new SimulatedIc910 { FmCode = fm };
                using (var r = Ic910Radio(sim))
                {
                    foreach (char m in "1234")
                    {
                        r.SendCommand("MD0" + m + ";");
                        Check(r.QueryFast("MD0;", "MD0") == "MD0" + m + ";", "IC-910H Betriebsart " + m + ", FM = " + fm);
                    }
                    Check(sim.Main.Mode == 0x04, "IC-910H: FM mit Code " + fm);
                    int n = sim.Received.Count;
                    Check(r.QueryFast("RM5;", "RM5") == "?;" && r.QueryFast("SH0;", "SH0") == "?;" && r.QueryFast("EX006;", "EX") == "?;" && sim.Received.Count == n, "IC-910H: nicht vorhandene Funktionen ohne Busverkehr");
                    Check(r.QueryFast("SM0;", "SM0")?.Length == 7, "IC-910H S-Meter");
                    r.SendCommand("MC005;"); Check(sim.Channel == 5 && r.ReadIf().State == '1', "IC-910H Speicherkanal");
                    r.SendCommand("CH0;"); Check(sim.Channel == 6, "IC-910H Kanal ▲");
                    r.SendCommand("MC001;"); r.SendCommand("CH1;"); Check(sim.Channel == 99, "IC-910H Kanal ▼ von 1 auf 99");
                    r.SendCommand("MA;"); Check(r.ReadIf().State == '0', "IC-910H zurück zum VFO");
                    n = sim.Received.Count;
                    r.PowerOff(); r.PowerOn();
                    Check(sim.Received.Count == n, "IC-910H: kein Ein- und Ausschaltbefehl");
                    NoForeign910(sim);
                }
            }
        }

        /// <summary>Befehle, die hier etwas anderes bedeuten oder fehlen, dürfen nie gesendet werden.</summary>
        private static void NoForeign910(SimulatedIc910 sim)
        {
            string[] all; lock (sim.Received) all = sim.Received.ToArray();
            Check(!all.Any(w => new[] { "09", "0A", "0B", "18", "1A", "21", "25", "26", "27", "1C 01", "1C 03" }.Any(x => w.StartsWith(x))), "IC-910H: fremder Befehl gesendet");
        }

        private static void Ic910Functions()
        {
            var rp = RigProfiles.Ic910h;
            foreach (bool readable in new[] { true, false })
            {
                var sim = new SimulatedIc910 { Readable = readable };
                string name = "IC-910H, Abfragen " + (readable ? "möglich" : "abgelehnt") + ", ";
                using (var r = Ic910Radio(sim))
                {
                    foreach (var f in rp.LiveFuncs.Where(x => x.Kind != LiveKind.Fixed && x.Key != "VOX"))
                    {
                        string first = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                        Check((first != "?;") == readable, name + f.Key + " vor dem Setzen: " + first);
                        foreach (string v in f.Kind == LiveKind.Level ? new[] { f.Max.ToString(), f.Min.ToString() } : f.Options.Select(x => x[0]).ToArray())
                        {
                            string cmd = f.SetCommand(v);
                            r.SendCommand(cmd);
                            string got = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                            Check(got == cmd, name + f.Key + ": " + cmd + " → " + got);
                        }
                    }
                    // Anteil der Höchstleistung des Bands
                    r.SendCommand("PC100;"); Check(sim.Value("14 0A") == "02 55", name + "100 W auf 2 m");
                    r.SendCommand("FA435000000;"); r.SendCommand("PC075;"); Check(sim.Value("14 0A") == "02 55", name + "75 W auf 70 cm");
                    r.SendCommand("IS0-1200;"); Check(sim.Value("14 04") == "00 01", name + "IF-Shift unten");
                    r.SendCommand("IS0+0000;"); Check(sim.Value("14 04") == "01 28", name + "IF-Shift Mitte");
                    r.SendCommand("GT03;"); Check(sim.Value("16 12") == "00", name + "AGC langsam");
                    r.SendCommand("GT01;"); Check(sim.Value("16 12") == "01", name + "AGC schnell");
                    if (!readable)
                    {
                        int n = sim.Received.Count;
                        Check(r.QueryFast("AG0;", "AG0") == "AG0000;" && sim.Received.Count == n, name + "abgelehnte Abfrage nicht wiederholt");
                    }
                    NoForeign910(sim);
                }
            }
        }

        private static void Ic910Shift()
        {
            var rp = RigProfiles.Ic910h;
            var sim = new SimulatedIc910();
            using (var r = Ic910Radio(sim))
            {
                Check(TxShift.Read(rp, r) is { State: TxShift.Kind.None, Problem: null }, "IC-910H: keine Ablage");
                sim.Duplex = 0x11;
                Check(TxShift.Read(rp, r) is { State: TxShift.Kind.Minus, TxHz: 144900000 }, "IC-910H: DUP− mit 600 kHz");
                sim.Duplex = 0x01;
                Check(TxShift.Read(rp, r) is { State: TxShift.Kind.Split, TxHz: -1 }, "IC-910H: Split, Sendefrequenz unbekannt");
                r.SendCommand("ZD0;");
                Check(sim.Duplex == 0x10 && sim.Received.Contains("0F 00"), "IC-910H: Split und Ablage ausschalten");
                sim.Readable = false;
                var s = TxShift.Read(rp, r);
                Check(s is { State: TxShift.Kind.NotReported, Known: false, Active: false } && s.Problem != TxShift.NoAnswer.Problem, "IC-910H: nicht lesbarer Split gilt nicht als „aus“");
                Check(!sim.Received.Contains("0F 01") && !sim.Received.Contains("0F 11") && !sim.Received.Contains("0F 12"), "IC-910H: Split eingeschaltet");
            }
        }

        private static void Ic910Transmit()
        {
            var sim = new SimulatedIc910();
            using (var r = Ic910Radio(sim))
            {
                TxGuard.SetCallsign("");
                r.SendCommand("TX1;"); r.SendCommand("VX1;");
                Check(!sim.Transmitting && sim.Value("16 46") == "00", "IC-910H: ohne Rufzeichen gesendet oder VOX an");
                TxGuard.SetCallsign("n0call");
                r.SendCommand("TX1;");
                Check(sim.Transmitting && r.QueryFast("TX;", "TX") == "TX1;", "IC-910H: Senden");
                r.SendCommand("TX0;");
                Check(!sim.Transmitting && r.QueryFast("TX;", "TX") == "TX0;", "IC-910H: Senden beenden");
            }
            sim = new SimulatedIc910 { HasTxCommand = false };
            using (var r = Ic910Radio(sim))
                Check(r.QueryFast("TX1;", "TX") == "?;" && r.QueryFast("TX;", "TX") == "TX0;", "IC-910H ohne Sendebefehl: Empfang, kein Fehler");

            // Ablauf im Live-Betrieb: digital in USB statt DATA-USB; ohne lesbaren Split wird nicht getastet
            var keep = RigProfiles.Current;
            try
            {
                RigProfiles.Current = RigProfiles.Ic910h;
                foreach (bool readable in new[] { true, false })
                {
                    var s = new SimulatedIc910 { Readable = readable, Main = { Hz = 144174000, Mode = CivMode.Usb } };
                    s.SetValue("16 44", 0x01); // Sprachprozessor an: nur ein Hinweis, geschrieben wird nichts
                    var notes = new System.Collections.Generic.List<string>();
                    var live = new LiveController(() => new CivCatBridge(s, RigProfiles.Ic910h), x => { lock (notes) notes.Add(x); }, RigProfiles.Ic910h);
                    bool on = false;
                    live.StatusChanged += x => on = true;
                    live.Start();
                    try
                    {
                        Check(SpinWait.SpinUntil(() => on, 8000), "IC-910H: Live-Betrieb");
                        var job = live.TransmitAsync(new TxJob { Name = "Test", LowHz = 1000, HighHz = 1100, Prepare = _ => 0.3 }).GetAwaiter().GetResult();
                        bool sent = job.WasKeyed;
                        string[] w; lock (s.Received) w = s.Received.ToArray();
                        if (readable) Check(sent && s.Main.Mode == CivMode.Usb && w.Contains("1C 00 01") && !s.Transmitting, "IC-910H: digital senden in USB: " + job.Error);
                        else Check(!sent && !w.Contains("1C 00 01") && job.Error != null && job.Error.Contains(new TxShift(TxShift.Kind.NotReported, -1, true).Problem), "IC-910H: trotz unbekanntem Split gesendet: " + job.Error);
                        if (readable) lock (notes) Check(notes.Count(x => x.Contains(L.T("Der Sprachprozessor ist eingeschaltet und verzerrt digitale Signale. Bitte oben in der Leiste ausschalten."))) == 1 && s.Value("16 44") == "01", "IC-910H: Hinweis zum Sprachprozessor");
                        NoForeign910(s);
                    }
                    finally { live.Stop(); }
                }
            }
            finally { RigProfiles.Current = keep; }
        }
    }
}
