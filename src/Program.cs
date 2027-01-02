using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    internal static class Program
    {
        private const string UnknownText = "gibt es nicht"; // Selbsttest: ohne Übersetzung bleibt der deutsche Text

        [STAThread]
        private static int Main(string[] args)
        {
            L.Init();
            if (args.Length > 0 && args[0] == "--selftest") return SelfTestPlan.Run(args.Length > 1 ? args[1] : null, Console.Out);
            if (args.Length > 1 && args[0] == "--wspr-zyklus") { Digital.WsprDecoder.DecodeSavedCycle(args[1], Console.Out); return 0; } // Entwickler: gespeicherten WSPR-Zyklus prüfen
            if (args.Length > 3 && args[0] == "--readtest")
            {
                // Entwickler-Test: nur lesen (ID, EX, MT) und als Datei speichern
                using (var radio = new Ft991a(new SerialCatTransport(args[1], int.Parse(args[2]), System.IO.Ports.StopBits.One), Console.WriteLine))
                {
                    radio.Connect();
                    var d = radio.Backup(true, true, (a, b) => { });
                    d.Save(args[3]);
                    Console.WriteLine("Menüs=" + d.Menus.Count + " Kanäle=" + d.Memories.Count);
                }
                return 0;
            }
            Application.SetHighDpiMode(HighDpiMode.SystemAware); // vor dem ersten Maß (Dpi.Px); der Selbsttest oben läuft immer mit 100 %
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 2 && args[0] == "--snapshot")
            {
                // Entwickler-Hilfe: Fenster mit Datei laden und als Bild speichern
                MainForm.NoAutoConnect = true;
                string snapRig = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_RIG"); // z. B. IC-7110; sonst FT-991A
                if (!string.IsNullOrEmpty(snapRig)) RigProfiles.Current = RigProfiles.Selected = RigProfiles.ById(snapRig) ?? RigProfiles.Ft991a;
                var f = new MainForm(args[1]);
                int snapW; if (int.TryParse(Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_WIDTH"), out snapW)) f.Width = snapW;
                int snapH; if (int.TryParse(Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_HEIGHT"), out snapH)) f.Height = snapH;
                if (args.Length > 5) { f.SetThemeForSnapshot(args[5]); f.DemoLive(); }
                f.Shown += (s, e) =>
                {
                    var t = new Timer { Interval = 1500 };
                    t.Tick += (s2, e2) =>
                    {
                        t.Stop();
                        if (args.Length > 4 && args[4] == "edit") f.DemoEdit();
                        if (args.Length > 3) f.SelectTab(int.Parse(args[3]));
                        Application.DoEvents();
                        using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
                        {
                            if (Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_SCREEN") == "1")
                            {
                                // echtes Bildschirmfoto (DrawToBitmap zeichnet manche Windows-Steuerelemente nicht)
                                f.TopMost = true; f.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
                                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(f.Location, System.Drawing.Point.Empty, f.Size);
                            }
                            else f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                            bmp.Save(args[2]);
                        }
                        f.ForceClose();
                    };
                    t.Start();
                };
                Application.Run(f);
                return 0;
            }
            if (args.Length > 2 && args[0] == "--snapshot-transfer") return MemoryTransferSelfTest.Snapshot(args[1], int.Parse(args[2])); // Entwickler: Bild des Assistenten (Schritt 1–5)
            ErrorReport.Install();
            string station = null; // weiteres Fenster: --geraet <Id aus geraete.txt>
            if (args.Length > 1 && args[0] == StationArg) { station = args[1]; args = args.Skip(2).ToArray(); }
            if (!LoadRigSelection(station)) return 0; // Gerät aus settings.txt (fehlt die Zeile: FT-991A); Selbsttest und Snapshot bleiben beim FT-991A
            PortFinder.Prepare();
            MainForm window;
            try { window = new MainForm(args.Length > 0 ? args[0] : null); }
            catch (Exception ex) { ErrorReport.StartFailed(ex); RadioLock.Own.ReleaseAll(); return 1; }
            using (new KeepAwake()) Application.Run(window); // Rechner und Bildschirm wach halten, solange das Fenster offen ist
            RadioLock.Own.ReleaseAll();
            return 0;
        }

        private const string StationArg = "--geraet";

        /// <summary>Weiteres Programmfenster für ein gespeichertes Gerät starten.</summary>
        internal static void StartWindow(string stationId)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false };
            psi.ArgumentList.Add(StationArg); psi.ArgumentList.Add(stationId);
            using (System.Diagnostics.Process.Start(psi)) { }
        }

        /// <summary>So lange auf ein Fenster warten, das sich gerade beendet (Neustart, kurz hintereinander geschlossen und geöffnet).</summary>
        private const int StartWaitMs = 1500;

        /// <summary>
        /// Gerät dieses Fensters belegen. Benutzt es schon ein anderes Fenster, fragt das Programm, ob es mit einem freien Gerät weitergehen soll.
        /// false = nicht starten.
        /// </summary>
        private static bool ClaimStation(string station)
        {
            var wanted = station == null ? null : Stations.Find(station);
            bool main = wanted == null && RadioLock.Own.TryClaimMain(StartWaitMs);
            var st = wanted ?? Stations.Active;
            int wait = wanted == null && !main ? 0 : StartWaitMs; // auf das erste Fenster wurde schon gewartet
            while (st != null && !RadioLock.Own.TryClaim(st, wait))
            {
                st = AskOtherStation(st);
                if (st == null) { RadioLock.Own.ReleaseAll(); return false; }
                wait = 0;
            }
            if (st == null) return true;
            Stations.ActiveId = st.Id;
            if (!main) AppPaths.UseWindow(st.Id);
            return true;
        }

        private static Station AskOtherStation(Station busy)
        {
            var page = new TaskDialogPage
            {
                Caption = AppInfo.Name, Icon = TaskDialogIcon.Information, AllowCancel = true,
                Heading = L.F("„{0}“ ist schon in einem anderen Fenster geöffnet.", busy.Title),
                Text = L.T("Ein Funkgerät lässt sich nur in einem Fenster bedienen.")
            };
            var show = new TaskDialogCommandLinkButton(L.T("Zum offenen Fenster wechseln"));
            page.Buttons.Add(show);
            foreach (var s in Stations.All.Where(s => s.Id != busy.Id && !RadioLock.Own.InUseElsewhere(s)))
                page.Buttons.Add(new TaskDialogCommandLinkButton(L.F("„{0}“ in neuem Fenster öffnen", s.Title), s.Rig.Name + " · " + s.ConnectionText) { Tag = s });
            page.Buttons.Add(TaskDialogButton.Cancel);
            page.DefaultButton = show;
            var answer = TaskDialog.ShowDialog(page, TaskDialogStartupLocation.CenterScreen);
            if (answer == show) RadioLock.Own.ShowOther(busy);
            return answer.Tag as Station;
        }

        private static bool LoadRigSelection(string station)
        {
            string[] lines = null;
            try { if (File.Exists(MainForm.SettingsFile)) { lines = File.ReadAllLines(MainForm.SettingsFile); RigProfiles.Load(lines); } }
            catch { }
            // gespeicherte Geräte: fehlt geraete.txt, entsteht das erste Gerät aus den bisherigen Einstellungen
            try { Stations.Load(lines); }
            catch { return true; }
            if (!ClaimStation(station)) return false;
            try { Stations.ApplyActiveAtStartup(); Stations.Save(); }
            catch { }
            return true;
        }

        /// <summary>Sichern → Gerät verändern → Wiederherstellen → vergleichen (mit simuliertem Gerät).</summary>
        internal static bool SelfTestBasics()
        {
            var sim = new SimulatedRadio();
            var originalMenus = sim.Menus.ToDictionary(k => k.Key, k => k.Value);
            var originalMems = sim.Memories.ToDictionary(k => k.Key, k => k.Value);
            string file = Path.Combine(Path.GetTempPath(), "ft991a_selftest.json");
            Action<string> log = s => Console.WriteLine(s);
            Action<int, int> prog = (a, b) => { };

            var radio = new Ft991a(sim, log);
            radio.Connect();
            var data = radio.Backup(true, true, prog);
            data.Save(file);
            var loaded = BackupData.Load(file);
            bool ok = loaded.Menus.Count == 154 && loaded.Memories.Count == 7;
            Console.WriteLine("Datei: menus=" + loaded.Menus.Count + " mems=" + loaded.Memories.Count);

            // Gerät "verstellen"
            sim.Menus["010"] = new string('9', sim.Menus["010"].Length);
            sim.Menus["120"] = new string('7', sim.Menus["120"].Length);
            sim.Menus["031"] = "3";
            sim.Memories["001"] = "MT001146000000+00000041000" + "0" + "0" + "XXXX".PadRight(12) + ";";
            sim.Memories.Remove("002");
            sim.WrittenCommands.Clear();

            var rm = radio.RestoreMenus(loaded, Ft991a.DefaultSkipMenus, prog);
            var rs = radio.RestoreMemories(loaded, prog);
            Console.WriteLine("Menus written=" + rm.Written + " unchanged=" + rm.Unchanged + " skipped=" + rm.Skipped + " failed=" + rm.Failed);
            Console.WriteLine("Mems  written=" + rs.Written + " unchanged=" + rs.Unchanged + " failed=" + rs.Failed);

            ok &= sim.Menus["010"] == originalMenus["010"] && sim.Menus["120"] == originalMenus["120"];
            ok &= sim.Menus["031"] == "3"; // CAT RATE darf nicht geschrieben werden
            ok &= originalMems.All(kv => sim.Memories[kv.Key] == kv.Value);
            ok &= rm.Written == 2 && rm.Skipped == 3 && rm.Failed == 0 && rs.Written == 2 && rs.Failed == 0;
            ok &= sim.WrittenCommands.Count == 4;

            var d = loaded.Memories.First(m => m.Channel == "100");
            ok &= d.Label == "P1L" && d.Frequency == "14.000000" && d.Mode == "CW-U";
            Console.WriteLine(loaded.Memories[1].Label + " " + loaded.Memories[1].Frequency + " " + loaded.Memories[1].Mode + " '" + loaded.Memories[1].Name + "' " + loaded.Memories[1].Shift);
            // Kanalfelder: zerlegen und wieder zusammensetzen muss identisch sein
            foreach (var kv in originalMems)
            {
                var f = MemoryFields.Parse(kv.Value);
                bool same = f != null && f.ToRaw() == kv.Value && f.Validate() == null;
                if (!same) Console.WriteLine("Roundtrip-Fehler Kanal " + kv.Key);
                ok &= same;
            }
            var nf = new MemoryFields { Channel = 7, FrequencyHz = 433500000, ClarifierHz = -120, Mode = 'B', Shift = '2', ToneMode = '1', Name = "Test" };
            string nr = nf.ToRaw();
            ok &= nr == "MT007433500000-01200" + "0B0100" + "2" + "0" + "Test".PadRight(12) + ";" && Ft991a.Decode(nr) != null;
            // echte Antwort des FT-991A (Kanal 010 vom Gerät des Anwenders)
            var real = Ft991a.Decode("MT010145600000+0000004120000DB0XF HOLLED;");
            ok &= real != null && real.Frequency == "145.600000" && real.Mode == "FM" && real.Name == "DB0XF HOLLED";
            var rf = MemoryFields.Parse("MT010145600000+0000004120000DB0XF HOLLED;");
            ok &= rf != null && rf.ToneMode == '2' && rf.ToRaw() == "MT010145600000+0000004120000DB0XF HOLLED;";
            Console.WriteLine("Neu: " + nr);
            ok &= new MemoryFields { Channel = 1, FrequencyHz = 145500000, Name = "Zu langer Name!" }.Validate() != null;

            // Live-Funktionen: lesen, umschalten, zurücklesen (Simulation)
            using (var lr = new Ft991a(new SimulatedRadio(), s => { }))
            {
                lr.Connect();
                string keepCall = TxGuard.Callsign;
                TxGuard.SetCallsign("N0CALL"); // VOX lässt sich nur mit Rufzeichen einschalten
                foreach (var f in LiveFuncs.All.Where(x => x.Kind != LiveKind.Fixed))
                {
                    string a = lr.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string want = f.Kind == LiveKind.Level ? ((f.Min + f.Max) / 2).ToString() : f.Options[f.Options.Length - 1][0];
                    lr.SendCommand(f.SetCommand(want));
                    string b = lr.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string got = b == null ? null : b.Substring(f.Prefix.Length).TrimEnd(';');
                    bool good = a != null && got != null && f.Display(got) == f.Display(f.Kind == LiveKind.Level ? int.Parse(want).ToString(new string('0', f.Digits)) : want);
                    if (!good) Console.WriteLine("Live FEHLER " + f.Key + ": " + a + " -> " + b);
                    ok &= good;
                }
                TxGuard.SetCallsign(keepCall);
                lr.SendCommand("MC002;");
                var st = lr.ReadIf();
                ok &= st.Valid && st.Channel == "002" && st.FrequencyHz == 439100000;
                Console.WriteLine("Live-Funktionen geprüft: " + LiveFuncs.All.Count(x => x.Kind != LiveKind.Fixed) + ", Kanalwahl " + st.Channel + " " + st.FrequencyHz);
                // Ein/Aus: PS0 schaltet aus (keine Antworten mehr), Weckzeichen + PS1 schaltet wieder ein; TxGuard lässt PS durch
                var psSim = new SimulatedRadio();
                var psRadio = new Ft991a(psSim, z => { });
                bool powOk = psRadio.ReadIf().Valid && TxGuard.Filter("PS0;") == "PS0;";
                psRadio.PowerOff();
                powOk &= psSim.PoweredOff && !psRadio.ReadIf().Valid;
                psRadio.PowerOn();
                powOk &= !psSim.PoweredOff && psRadio.ReadIf().Valid;
                Console.WriteLine("Gerät ein/aus: " + (powOk ? "OK" : "FEHLER"));
                ok &= powOk;
            }

            // S-Meter: Umrechnung der Rohwerte und alle vier Ansichten zeichnen
            bool meterOk = MeterCal.SText(130) == "S9" && MeterCal.SText(255) == "S9+60" && MeterCal.SText(95) == "S7"
                && Math.Abs(MeterCal.SPos(130) - 0.6) < 1e-9 && Math.Abs(MeterCal.SPos(255) - 1) < 1e-9
                && Math.Abs(MeterCal.PoWatts(100) - 26) < 1e-9 && Math.Abs(MeterCal.SwrValue(65) - 1.5) < 1e-9
                // dBm: Bezug −73 dBm bis 30 MHz, −93 dBm darüber; ohne Korrektur für Vorverstärker/Abschwächer
                // Watt-Skala: 1 W von 100 W noch deutlich über null, Ende je Gerät und Band
                && Math.Abs(MeterCal.PoPos(1, 100) - 0.1) < 1e-9 && MeterCal.PoPos(100, 100) == 1 && MeterCal.PoPos(50, 50) == 1 && MeterCal.PoPos(-1, 100) == 0
                && RigProfiles.All.All(r => { double w = r.MaxPowerWattsAt(14100000); return MeterCal.PoMarks(w).Last() == w; })
                && RigProfiles.Ft991a.MaxPowerWattsAt(145000000) == 50 && RigProfiles.Ic705.MaxPowerWattsAt(14100000) == 10 && RigProfiles.Ic7110.MaxPowerWattsAt(145000000) == 50
                && MeterCal.Dbm(95, 7100000) == -85 && MeterCal.Dbm(172, 14200000) == -53 && MeterCal.Dbm(65, 145000000) == -117 && MeterCal.Dbm(130, 50100000) == -93
                && MeterCal.DbmText(-95.2) == "≈ −95 dBm" && MeterCal.DbmText(3) == "≈ 3 dBm"
                && MeterCal.GainMark(1, 1) == "AMP1 · ATT" && MeterCal.GainMark(0, 0) == "" && MeterCal.GainMark(-1, 1) == "ATT";
            using (var m = new SMeterControl())
            using (var bmp = new System.Drawing.Bitmap(m.Width, m.Height))
                for (int s = 0; s < SMeterControl.StyleNames.Length; s++)
                {
                    m.SetGain("AMP", "1"); m.SetGain("ATT", "1");
                    m.MeterStyle = s;
                    m.SetValues(true, 150, s == 2 ? 120 : 0, s == 2 ? 30 : -1, -1, 7100000);
                    m.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, m.Width, m.Height));
                    m.SetValues(true, 0, 0, 0, 0, 7100000, true); // sendet, aber 0 W
                    m.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, m.Width, m.Height));
                    meterOk &= m.Transmitting;
                }
            // NF-Wasserfall: 1000-Hz-Ton muss im richtigen FFT-Bin liegen; Balken und Wasserfall zeichnen
            {
                var tone = new float[4096]; var win = new double[4096];
                for (int i = 0; i < tone.Length; i++) { tone[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * i / 44100.0)); win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / 4095); }
                var spec = LiveWaterfall.Spectrum(tone, win, 278);
                int peak = Array.IndexOf(spec, spec.Max());
                meterOk &= Math.Abs(peak * 44100.0 / 4096 - 1000) < 15;
                using (var wf = new LiveWaterfall()) using (var mb = new MeterBarsControl())
                using (var bmp = new System.Drawing.Bitmap(wf.Width, wf.Height))
                {
                    wf.Demo();
                    wf.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, wf.Width, wf.Height));
                    // Kurve grün und ohne Füllung: oben kein bläulicher Bildpunkt, darunter der farbige Wasserfall
                    int green = 0, blue = 0, warm = 0;
                    for (int x = 8; x < wf.Width - 8; x++)
                        for (int y = 1; y < wf.Height - 16; y++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (y < 26) { if (c.G > c.B + 60) green++; else if (c.B > c.G + 30) blue++; }
                            else if (c.R > 200 && c.B < 100) warm++;
                        }
                    meterOk &= green > 100 && blue == 0 && warm > 20;
                    mb.SetValues(true, 120, 30, 20);
                    mb.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, mb.Width, mb.Height));
                    // Nach dem Senden nicht übersteuert: weder Stille noch leiser oder lauter Ton während der Sendung verstellt den Rauschboden
                    double floor = wf.FloorDb;
                    foreach (var (on, db) in new[] { (false, -186f), (true, -186f), (true, -120f), (true, -20f) })
                    {
                        wf.Transmitting = on;
                        for (int i = 0; i < 200; i++) wf.AddLine(Enumerable.Repeat(db, 278).ToArray());
                    }
                    wf.Transmitting = false;
                    meterOk &= wf.FloorDb == floor;
                    for (int i = 0; i < 200; i++) wf.AddLine(Enumerable.Repeat(-70f, 278).ToArray());
                    meterOk &= Math.Abs(wf.FloorDb + 70) < 2; // beim Empfang folgt er weiter
                    wf.Stop();
                }
            }
            Console.WriteLine("S-Meter/Balken/Wasserfall: " + (meterOk ? "OK" : "FEHLER"));
            ok &= meterOk;

            // Update-Manifest auf dg1mlk.de: gültiges Manifest annehmen, fremde Hosts, http und kaputte Prüfsummen ablehnen
            {
                string h = new string('a', 64);
                Func<string, bool> rejects = j => { try { Updater.ParseManifest(j); return false; } catch (InvalidDataException) { return true; } };
                var good = Updater.ParseManifest("{\"version\":\"0.0.03\",\"setupUrl\":\"https://www.dg1mlk.de/downloads/TRX-Manager-Setup-0.0.03.exe\",\"sha256\":\"" + h + "\",\"changes\":[{\"version\":\"0.0.03\",\"items\":[\"S-Meter\"]}]}");
                bool upOk = good.Version == new Version(0, 0, 3) && good.SetupName == "TRX-Manager-Setup-0.0.03.exe" && good.Sha256 == h && good.Notes.Contains("S-Meter")
                    && rejects("{\"version\":\"0.0.03\",\"setupUrl\":\"http://www.dg1mlk.de/downloads/x.exe\",\"sha256\":\"" + h + "\"}")
                    && rejects("{\"version\":\"0.0.03\",\"setupUrl\":\"https://www.dg1mlk.de.evil.example/x.exe\",\"sha256\":\"" + h + "\"}")
                    && rejects("{\"version\":\"0.0.03\",\"setupUrl\":\"https://www.dg1mlk.de:8443/x.exe\",\"sha256\":\"" + h + "\"}")
                    && rejects("{\"version\":\"0.0.03\",\"setupUrl\":\"https://www.dg1mlk.de/downloads/x.exe\",\"sha256\":\"abc\"}")
                    && rejects("{\"version\":\"x\",\"setupUrl\":\"https://www.dg1mlk.de/downloads/x.exe\",\"sha256\":\"" + h + "\"}");
                // Zweistellige Nummern ab 0.19: neuer als 0.0.18, 0.20 neuer als 0.19, Anzeige bleibt zweistellig
                var two = Updater.ParseManifest("{\"version\":\"0.19\",\"setupUrl\":\"https://www.dg1mlk.de/downloads/TRX-Manager-Setup-0.19.exe\",\"sha256\":\"" + h + "\"}");
                upOk &= two.Version > new Version("0.0.18") && new Version("0.20") > two.Version && two.Display == "0.19" && Updater.Current > new Version("0.0.18");
                // Fehlerkorrektur 0.19.1 liegt zwischen 0.19 und 0.20
                var fix = Updater.ParseManifest("{\"version\":\"0.19.1\",\"setupUrl\":\"https://www.dg1mlk.de/downloads/TRX-Manager-Setup-0.19.1.exe\",\"sha256\":\"" + h + "\"}");
                upOk &= fix.Version > two.Version && new Version("0.20") > fix.Version && fix.Display == "0.19.1";
                // Versionshinweise: eigener Abschnitt im eingebetteten CHANGELOG, lesbar formatiert, Fenster lässt sich zeichnen
                string sec = Updater.ChangelogSection(AppInfo.Version);
                string fmt = Updater.FormatNotes(sec);
                upOk &= sec != null && fmt.Contains("•") && !fmt.Contains("**") && Updater.FormatNotes(good.Notes).Contains("•  S-Meter");
                using (var wn = new WhatsNewDialog(sec ?? ""))
                using (var bmp = new System.Drawing.Bitmap(wn.Width, wn.Height))
                {
                    string shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_WHATSNEW");
                    if (!string.IsNullOrEmpty(shot)) { wn.StartPosition = FormStartPosition.Manual; wn.Show(); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents(); }
                    else wn.CreateControl();
                    wn.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, wn.Width, wn.Height));
                    shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_WHATSNEW");
                    if (!string.IsNullOrEmpty(shot)) bmp.Save(shot);
                }
                Console.WriteLine("Update-Manifest/Versionshinweise: " + (upOk ? "OK" : "FEHLER"));
                ok &= upOk;
            }
            {
                // KW-Hörplan: KW-Einträge aller Sprachen (ohne Zeitzeichen u. ä.), Sprachfilter, Saison, Sendezeiten über Mitternacht, Tagesangaben
                var kw = ShortwaveSchedule.Parse(new[]
                {
                    "kHz:75;Time(UTC):93;Days:59;ITU:49;Station:201;Lng:49;Target:62;Remarks:135;P:35;Start:60;Stop:60;",
                    "6150;0600-1600;;D;Europa24;D;Eu;dt;5;;[0625]",
                    "3975;2300-0100;SaSu;D;Shortwave Radio Gold;D,E;WEu;wa;6;2510;0511",
                    "9670;1000-1100;;D;Englisch;E;Eu;n;1;;",
                    "639;0600-0700;;G;Mittelwelle;D;ME;/CYP;1;;",
                    "6070;0000-2400;;D;Inaktiv;D;Eu;r;8;;",
                    "4996;0000-2400;;RUS;RWM Zeitzeichen;-TS;Eu;;1;;",
                    "5920;0700-2200;1.Su;EQA;Test;D;CEu;/D-we;2;;"
                });
                var sat = new DateTime(2026, 4, 25, 23, 30, 0, DateTimeKind.Utc);   // Samstag 23:30 UTC (Sommer)
                var sun = new DateTime(2026, 4, 26, 0, 30, 0, DateTimeKind.Utc);    // Sonntag 00:30 = noch Sendetag Samstag
                var mon = new DateTime(2026, 4, 27, 23, 30, 0, DateTimeKind.Utc);   // Montag 23:30 = Sendetag Montag, keine Sendung
                var gold = kw.FirstOrDefault(b => b.Khz == 3975);
                var andes = kw.FirstOrDefault(b => b.Khz == 5920);
                bool kwOk = kw.Count == 4 && kw.Count(b => b.HasLanguage("D")) == 3 && kw.Single(b => b.HasLanguage("E") && !b.HasLanguage("D")).Khz == 9670 && kw.All(b => b.HasLanguage(null)) && gold != null && andes != null
                    && ShortwaveSchedule.SeasonFor(new DateTime(2026, 12, 13)) == "b26" && ShortwaveSchedule.SeasonFor(new DateTime(2027, 2, 1)) == "b26"
                    && ShortwaveSchedule.SeasonFor(new DateTime(2026, 7, 1)) == "a26" && ShortwaveSchedule.PreviousSeason("a27") == "b26"
                    && ShortwaveSchedule.BandOf(6150) == "49 m" && ShortwaveSchedule.BandOf(3975) == "75 m"
                    && !new Broadcast { StartMin = 600, EndMin = 1100, Persistence = 6, StartDate = "2510", StopDate = "0511" }.Expired(new DateTime(2026, 11, 1))
                    && new Broadcast { StartMin = 600, EndMin = 1100, Persistence = 6, StartDate = "0111", StopDate = "2211" }.Expired(new DateTime(2026, 12, 13))
                    && andes.OnAir(new DateTime(2026, 5, 3, 12, 0, 0, DateTimeKind.Utc)) && !andes.OnAir(new DateTime(2026, 5, 10, 12, 0, 0, DateTimeKind.Utc))
                    && KwSchedulePage.DaysText("SaSu") == L.T("Sa") + ", " + L.T("So") && KwSchedulePage.DaysText("") == L.T("täglich") && KwSchedulePage.DaysText("29Dec") == "29.12." && KwSchedulePage.DaysText("Mo-Fr") == L.T("Mo") + "–" + L.T("Fr"); // Vergleich in der Oberflächensprache (GitHub-Build läuft englisch)
                // Datum 2510–0511 schließt April aus -> nur Tageslogik getrennt prüfen
                var goldDays = new Broadcast { StartMin = gold.StartMin, EndMin = gold.EndMin, Days = gold.Days, Persistence = 1 };
                kwOk &= goldDays.OnAir(sat) && goldDays.OnAir(sun) && !goldDays.OnAir(mon) && !gold.OnAir(sat);
                // Restzeit: laufend bis Sendeschluss (auch über Mitternacht), sonst bis zum nächsten Beginn; rund um die Uhr ohne Angabe
                var daily = new Broadcast { StartMin = 420, EndMin = 1320, Persistence = 1 };
                var allDay = new Broadcast { StartMin = 0, EndMin = 1440, Persistence = 1 };
                var at10 = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
                kwOk &= daily.MinutesLeft(at10) == 720 && daily.MinutesUntilStart(at10) == 1260 && daily.MinutesLeft(at10.AddHours(-3).AddMinutes(-40)) == null
                    && daily.MinutesUntilStart(at10.AddHours(-3).AddMinutes(-40)) == 40 && goldDays.MinutesLeft(sat) == 90 && goldDays.MinutesLeft(sun) == 30
                    && goldDays.MinutesLeft(mon) == null && goldDays.MinutesUntilStart(mon) == 4 * 1440 + 1410 && allDay.MinutesLeft(at10) == null && allDay.MinutesUntilStart(at10) == null
                    && KwSchedulePage.RemainText(daily, at10) == L.F("noch {0}", "12:00 h") && KwSchedulePage.RemainText(daily, at10.AddHours(-3).AddMinutes(-40)) == L.F("in {0}", "40 min")
                    && KwSchedulePage.RemainText(goldDays, mon) == L.F("in {0} Tagen", 5) && KwSchedulePage.RemainText(allDay, at10) == "";
                var builtIn = ShortwaveSchedule.Parse(ShortwaveSchedule.BuiltIn());
                kwOk &= builtIn.Count(b => b.HasLanguage("D")) > 40 && builtIn.Count(b => b.HasLanguage("E")) > 500 && builtIn.All(b => b.Khz >= 2300)
                    && ShortwaveSchedule.LanguageChoices.All(l => builtIn.Any(b => b.HasLanguage(l[0])));
                Console.WriteLine("KW-Hörplan: " + builtIn.Count + " Sendungen im Programm, " + (kwOk ? "OK" : "FEHLER"));
                // DRM ausgeblendet (funklust DIGITAL, China Radio Int.DIGITAL), analoge Sender bleiben (Radio Romania Int. 6180, Radio DARC 9670)
                var raw = ShortwaveSchedule.Parse(ShortwaveSchedule.BuiltIn(), true);
                bool drmOk = !builtIn.Any(b => b.Station.EndsWith("DIGITAL")) && raw.Any(b => b.Station == "funklust DIGITAL" && b.Khz == 15785)
                    && !builtIn.Any(b => b.Station.StartsWith("funklust DIGITAL")) && ShortwaveSchedule.IsDrm("China Radio Int.DIGITAL")
                    && builtIn.Any(b => b.Station.StartsWith("Radio Romania Int") && b.Khz == 6180) && builtIn.Any(b => b.Station == "Radio DARC" && b.Khz == 9670);
                Console.WriteLine("KW-Hörplan DRM: " + (raw.Count - builtIn.Count) + " DRM-Sendungen ausgeblendet, " + (drmOk ? "OK" : "FEHLER"));
                ok &= drmOk;
                ok &= kwOk;
                // Zahlensender: eigene Ansicht, nicht im Rundfunk; Monatsfrequenzen nur im eigenen Monat, Betriebsart, doppelte Zeilen, zuletzt gehört
                var numRows = new[]
                {
                    "8102;0315-0325;Mo,We;POL;E11 Polish Spy Numbers;E;;p;1;0111;2802",
                    "8102;0315-0325;Mo,We;POL;E11 Polish Spy Numbers;E;;p;1;0111;2802",
                    "9000;0315-0325;Mo,We;POL;E11 Polish Spy Numbers;E;;p;1;0103;3004",
                    "4625;0000-2400;;RUS;The Buzzer;-TS;;;91;;[1126]", "4626;0000-2400;;RUS;The Buzzer;-TS;;;98;;",
                    "3756;1400-0530;;RUS;The Pip (Kaplya) Rostov;-TS;;;1;;[1123]",
                    "5000;0100-0110;;RUS;M12 Russian Spy Numbers;-CW;;;1;;", "4996;0000-2400;;RUS;RWM Zeitzeichen;-TS;Eu;;1;;", "6150;0600-1600;;D;Europa24;D;Eu;dt;5;;"
                };
                var num = ShortwaveSchedule.ParseNumbers(numRows);
                var e11 = num.FirstOrDefault(b => b.Khz == 8102); var e11Spring = num.FirstOrDefault(b => b.Khz == 9000);
                var buzzer = num.FirstOrDefault(b => b.Khz == 4625); var pip = num.FirstOrDefault(b => b.Khz == 3756); var morse = num.FirstOrDefault(b => b.Khz == 5000);
                var wed = new DateTime(2026, 12, 30, 3, 20, 0, DateTimeKind.Utc); // Mittwoch
                bool numOk = num.Count == 5 && ShortwaveSchedule.Parse(numRows).Single().Station == "Europa24" && e11 != null && e11Spring != null && buzzer != null && pip != null && morse != null
                    && e11.OnAir(wed) && !e11.OnAir(wed.AddDays(1)) && !e11Spring.OnAir(wed) && !e11Spring.DateMatches(wed.Date) && e11Spring.OnAir(new DateTime(2027, 3, 3, 3, 20, 0, DateTimeKind.Utc))
                    && e11.MinutesUntilStart(wed.AddMinutes(-15)) == 10 && KwSchedulePage.DaysText("Mo,We") == L.T("Mo") + ", " + L.T("Mi") && KwSchedulePage.NextText(num, wed.AddMinutes(-15)).Contains("E11, 8102 kHz")
                    && e11.Mode == "USB" && buzzer.Mode == "USB" && morse.Mode == "CW" && buzzer.OnAir(wed) && buzzer.Heard == "11/2026" && buzzer.HeardRecently(wed) && !pip.HeardRecently(wed) && e11.HeardRecently(wed)
                    && KwSchedulePage.WebSdrUrl(e11).EndsWith("8102usb") && KwSchedulePage.StationText(e11) == L.F("{0} (polnischer Zahlensender)", "E11");
                var numBuiltIn = ShortwaveSchedule.ParseNumbers(ShortwaveSchedule.BuiltIn());
                numOk &= numBuiltIn.Count > 200 && numBuiltIn.Any(b => b.Station == "The Buzzer" && b.Khz == 4625) && !builtIn.Any(b => ShortwaveSchedule.IsNumbersStation(b.Station));
                Console.WriteLine("Zahlensender: " + numBuiltIn.Count + " Einträge im Programm, davon " + numBuiltIn.Count(b => b.DateMatches(new DateTime(2026, 12, 29))) + " im Dezember, " + (numOk ? "OK" : "FEHLER"));
                ok &= numOk;
            }
            {
                // KW-Hörplan: Senderinfos aus der EiBi-Beschreibung (Standorte, Länder, Ziele), Locator, Entfernung
                var lt = new Broadcast { Itu = "D", Site = "/LTU-v", Station = "Test", Languages = "D,E", Target = "EEu" };
                var afs = new Broadcast { Itu = "AFS", Site = "", Station = "Test" };
                var alb = new Broadcast { Itu = "ALB", Site = "f", Station = "Test" };
                var sLt = ShortwaveInfo.SiteOf(lt); var sAfs = ShortwaveInfo.SiteOf(afs); var sAlb = ShortwaveInfo.SiteOf(alb);
                double la, lo, km, deg;
                bool locOk = ShortwaveInfo.LocatorToLatLon("JO31", out la, out lo) && Math.Abs(la - 51.5) < 0.01 && Math.Abs(lo - 7) < 0.01
                    && ShortwaveInfo.LocatorToLatLon("jo31ne", out la, out lo) && !ShortwaveInfo.LocatorToLatLon("XX99", out la, out lo) && !ShortwaveInfo.LocatorToLatLon("", out la, out lo);
                ShortwaveInfo.DistanceBearing(0, 0, 0, 90, out km, out deg);
                bool iOk = sLt != null && sLt.Country == "LTU" && sLt.HasPosition && sAfs != null && sAfs.Name.StartsWith("Meyerton")
                    && sAlb != null && sAlb.Power == "500 kW" && Math.Abs(sAlb.Lat - (41 + 22 / 60.0)) < 0.01
                    && ShortwaveInfo.CountryName("D").Length > 1 && ShortwaveInfo.CountryName("D") != "D" && ShortwaveInfo.CountryName("LTU") != "LTU"
                    && new[] { "CHN", "IND", "RUS", "USA", "TUR", "IRN", "AUS" }.All(c => System.Text.RegularExpressions.Regex.IsMatch(ShortwaveInfo.CountryName(c), "^[A-Za-zÀ-ÿ .,'()-]+$"))
                    && ShortwaveInfo.TargetName("EEu") == L.T("Osteuropa") && ShortwaveInfo.TargetName("CHN") != "CHN"
                    && ShortwaveInfo.LanguageNames("D,E") == L.T("Deutsch") + ", " + L.T("Englisch")
                    && locOk && Math.Abs(km - 10007.5) < 2 && Math.Abs(deg - 90) < 0.1;
                string dTitle; string dText = KwSchedulePage.DetailText(lt, out dTitle);
                iOk &= dText.Contains(L.T("Standort")) && dTitle.StartsWith("Test");
                var kwAll = ShortwaveSchedule.Parse(ShortwaveSchedule.BuiltIn());
                int withSite = kwAll.Count(b => ShortwaveInfo.SiteOf(b) != null);
                iOk &= withSite > kwAll.Count * 0.7;
                if (!iOk) Console.WriteLine("  Ländernamen: " + string.Join(" | ", new[] { "CHN", "IND", "RUS", "USA", "TUR", "IRN", "AUS", "D", "LTU" }.Select(ShortwaveInfo.CountryName)));
                Console.WriteLine("KW-Senderinfos: Standort bei " + withSite + " von " + kwAll.Count + " Sendungen, " + (iOk ? "OK" : "FEHLER"));
                ok &= iOk;
            }
            {
                // Digital: Frequenzvorschläge je Betriebsart, Frequenzen in den Bändern, Leiste zeichnen und Ereignis beim Wechsel
                var ps = DigitalPresets.All;
                bool dOk = DigitalPresets.Modes.All(m => DigitalPresets.For(m[0]).Count > 0)
                    && ps.All(p => p.DialHz > 1800000 && (p.DialHz < 52000000 || HamBand.Of(p.DialHz) != null) && RigControl.ModeCode(p.RigMode, p.DialHz) != '\0' && p.NoteText.Length > 0)
                    && ps.Where(p => p.Band != "DWD").All(p => DigitalPresets.HamBand(p.DialHz) == p.Band)
                    && ps.Any(p => p.Mode == "FAX" && p.DialHz == 7878100) && ps.Any(p => p.Mode == "WSPR" && p.DialHz == 14095600)
                    && ps.Any(p => p.Mode == "FT8" && p.DialHz == 7074000 && p.Decodable) && ps.Any(p => p.Mode == "FT4" && p.Decodable)
                    && ps.Where(p => p.Mode == "RTTY").All(p => p.RttyBaudX100 > 0 && p.RttyShiftHz > 0)
                    && ps.Select(p => p.Key).Distinct().Count() == ps.Count;
                var rigT = new RigControl(() => null);
                using (var bar = new DigitalModeBar(rigT) { Width = 900 })
                using (var host = new Form { Width = 940, Height = 420 })
                {
                    host.Controls.Add(bar);
                    string got = null;
                    bar.ModeChanged += m => got = m;
                    string barShot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_DIGITALBAR");
                    if (!string.IsNullOrEmpty(barShot)) { host.StartPosition = FormStartPosition.Manual; host.Show(); Application.DoEvents(); }
                    else host.CreateControl();
                    bar.ApplyTheme();
                    bar.Mode = "WSPR";
                    dOk &= got == null && bar.Mode == "WSPR"; // Setzen von außen löst kein Ereignis aus
                    foreach (var (hz, name) in new[] { (432300000L, "70 cm"), (144489000L, "2 m"), (14095600L, "20 m") })
                    {
                        rigT.OnStatus(new RadioStatus { Valid = true, Mode = '2', State = '0', FrequencyHz = hz });
                        bar.TestFollowBand();
                        dOk &= bar.ListedBands[0] == name; // das Band des Geräts steht oben, auch nach einem Bandwechsel
                    }
                    if (!string.IsNullOrEmpty(barShot)) { Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents(); }
                    using (var bmp = new System.Drawing.Bitmap(bar.Width, bar.Height))
                    {
                        bar.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bar.Width, bar.Height));
                        string shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_DIGITALBAR");
                        if (!string.IsNullOrEmpty(shot)) bmp.Save(shot);
                    }
                }
                Console.WriteLine("Digital-Frequenzliste: " + ps.Count + " Vorschläge, " + (dOk ? "OK" : "FEHLER"));
                ok &= dOk;
            }
            {
                // Frequenzeingabe (Kopfanzeige, Live-Reiter): Einheiten, deutsches Komma, Geräteformat, Bereich, Bänder
                Func<string, long> pf = RigControl.ParseFrequency;
                bool tOk = pf("7074") == 7074000 && pf("7,074") == 7074000 && pf("7.074") == 7074000 && pf("145.500") == 145500000
                    && pf("145.600.00") == 145600000 && pf("14.230,5") == 14230500 && pf("14230,5") == 14230500 && pf("7") == 7000000
                    && pf("7074 kHz") == 7074000 && pf("7,074 MHz") == 7074000 && pf("7074000") == 7074000 && pf("3.573.12") == 3573120
                    && pf("") == 0 && pf("abc") == 0 && pf("1,2,3") == 0 && pf("7.0.7") == 0
                    && RigControl.InRxRange(7074000) && RigControl.InRxRange(145500000) && !RigControl.InRxRange(100000000) && !RigControl.InRxRange(60000000)
                    && HamBand.Of(14074000).Name == "20 m" && HamBand.Of(145500000).Name == "2 m" && HamBand.Of(9500000) == null
                    && HamBand.All.All(b => b.Contains(b.DefaultHz) && RigControl.ModeCode(b.DefaultMode, b.DefaultHz) != '\0')
                    && MemoryFields.ModeTexts.All(m => RigControl.ModeCode(m, 7000000) != '\0');
                // jede Schreibweise derselben Frequenz ergibt dasselbe; was das Feld zeigt, wird genauso wieder eingestellt
                foreach (var (hz, texts) in new[] { (145625000L, new[] { "145,625", "145.625", "145625", "145.625.00", "145.625.000", "145,6250", "145.6250" }), (7074000L, new[] { "7,074", "7.074", "7074", "7.074.00", "7.074.000" }),
                    (7074150L, new[] { "7,07415", "7.07415", "7074,15", "7.074.15", "7.074.150" }), (7074123L, new[] { "7.074.123" }), (1296200000L, new[] { "1296.200.00", "1296,2 MHz" }), (474200L, new[] { "0.474.20", "474,2 kHz" }) })
                    foreach (string text in texts.Append(RigControl.FormatDial(hz)))
                        if (pf(text) != hz) { tOk = false; Console.WriteLine("  Frequenzeingabe FEHLER: „" + text + "“ ergibt " + pf(text)); }
                tOk &= RigControl.FormatDial(145625000) == "145.625.00" && RigControl.FormatDial(7074000) == "7.074.00" && RigControl.FormatDial(7074005) == "7.074.005" && RigControl.FormatDial(1296000050) == "1296.000.05"
                    && pf("145.625.0000") == 0 && pf("145.62.00") == 0 && pf("145.625.") == 145625000;
                // überlange Eingaben und fremde Ziffern: ungültig statt Absturz oder Überlauf
                foreach (string far in new[] { "99999999999999999999.000.00", "9999999999999.000.00", new string('9', 400), new string('9', 30) + " MHz", "1844674407370956.16 kHz", "18446744073709,55161 MHz", "\u0667.000.00" })
                {
                    long got;
                    try { got = pf(far); } catch (Exception ex) { got = -1; Console.WriteLine("  Frequenzeingabe: " + ex.GetType().Name); }
                    if (got != 0) { tOk = false; Console.WriteLine("  Frequenzeingabe FEHLER: „" + far + "“ ergibt " + got); }
                }
                Console.WriteLine("Frequenzeingabe und Bänder: " + (tOk ? "OK" : "FEHLER"));
                ok &= tOk;
            }
            {
                // Filter: Bandbreitenstufen laut CAT-Handbuch (SH0nn), Begrenzung je Betriebsart, IF-Shift mit Vorzeichen
                var wf = LiveFuncs.ByKey("WIDTH"); var sf = LiveFuncs.ByKey("SHIFT");
                char keepMode = FilterWidth.Mode; bool? keepNar = FilterWidth.Narrow;
                FilterWidth.Mode = '2'; FilterWidth.Narrow = false;          // USB breit
                bool fOk = FilterWidth.Hz('2', false, 0) == 2400 && FilterWidth.Hz('2', false, 21) == 3200 && FilterWidth.Hz('2', false, 5) == -1
                    && FilterWidth.Hz('2', true, 1) == 200 && FilterWidth.Hz('2', true, 9) == 1800 && FilterWidth.Hz('3', true, 1) == 50
                    && FilterWidth.Hz('3', false, 17) == 3000 && FilterWidth.Hz('C', true, 0) == 300 && FilterWidth.Hz('4', false, 0) == -1
                    && FilterWidth.Steps('2', false).Length == 13 && FilterWidth.Steps('3', true).Length == 10 && FilterWidth.Steps('5', false).Length == 0
                    && wf.SetCommand("14") == "SH014;" && wf.SetCommand("3") == "SH009;" && wf.SetCommand("0") == "SH000;" && wf.Display("14") == "2400 Hz"
                    && sf.SetCommand("-141") == "IS0-0140;" && sf.SetCommand("1200") == "IS0+1200;" && sf.SetCommand("5000") == "IS0+1200;" && sf.SetCommand("0") == "IS0+0000;"
                    && sf.Display("-0140") == "-140 Hz" && sf.Display("+0060") == "+60 Hz";
                FilterWidth.Mode = '4'; fOk &= wf.SetCommand("14") == "SH014;"; // FM: keine Stufen bekannt, unverändert
                FilterWidth.Mode = keepMode; FilterWidth.Narrow = keepNar;
                if (!fOk) Console.WriteLine("  " + wf.SetCommand("14") + wf.SetCommand("3") + wf.Display("14") + sf.SetCommand("-141") + sf.SetCommand("5000") + sf.Display("-0140") + sf.Display("+0060"));
                Console.WriteLine("Filter: Bandbreite und IF-Shift " + (fOk ? "OK" : "FEHLER"));
                ok &= fOk;
            }
            {
                // Baken: Sendefolge der NCDXF/IARU-Baken (Quelle ncdxf.org/beacon, BeaconClock.js)
                var t0 = new DateTime(2026, 12, 13, 14, 0, 0, DateTimeKind.Utc); // volle Stunde: 4U1UN auf 14,100 MHz, YV5B auf 18,110 MHz
                bool bOk = BeaconSchedule.All.Length == 18 && BeaconSchedule.OnAir(0, t0).Call == "4U1UN" && BeaconSchedule.OnAir(1, t0).Call == "YV5B"
                    && BeaconSchedule.OnAir(4, t0).Call == "CS3B" && BeaconSchedule.OnAir(3, t0).Call == "LU4AA" && BeaconSchedule.OnAir(0, t0.AddSeconds(10)).Call == "VE8AT"
                    && BeaconSchedule.OnAir(1, t0.AddSeconds(10)).Call == "4U1UN" && BeaconSchedule.OnAir(0, t0.AddMinutes(3)).Call == "4U1UN"
                    && BeaconSchedule.SecondsLeft(t0.AddSeconds(3)) == 7 && BeaconSchedule.SecondsUntil(BeaconSchedule.All[0], 0, t0.AddSeconds(3)) == 0
                    && BeaconSchedule.SecondsUntil(BeaconSchedule.All[1], 0, t0.AddSeconds(3)) == 7 && BeaconSchedule.SecondsUntil(BeaconSchedule.All[0], 0, t0.AddSeconds(11)) == 169
                    && BeaconSchedule.All.All(b => { double la, lo; return ShortwaveInfo.LocatorToLatLon(b.Locator, out la, out lo); });
                for (int s = 0; s < 18 && bOk; s++)
                {
                    var at = t0.AddSeconds(s * 10 + 5);
                    var calls = Enumerable.Range(0, 5).Select(i => BeaconSchedule.OnAir(i, at).Call).ToList();
                    bOk &= calls.Distinct().Count() == 5 && Enumerable.Range(0, 5).All(i => BeaconSchedule.SecondsUntil(BeaconSchedule.OnAir(i, at), i, at) == 0);
                }
                Console.WriteLine("Baken: 18 Baken, Sendefolge " + (bOk ? "OK" : "FEHLER"));
                ok &= bOk;
            }
            {
                // Hilfe: Anleitung eingebettet, Kapitel für jeden Reiter, Versionsliste mit der aktuellen Version, Fenster zeichnen
                var ch = HelpDialog.LoadChapters();
                bool hOk = ch.Count >= 12 && ch.Last().IsChangelog && ch.Last().Body.Contains(AppInfo.Version)
                    && HelpDialog.ChapterForTab.All(i => i < ch.Count - 1 && ch[i].Body.Length > 200)
                    && HelpDialog.ChapterForTab.Select(i => ch[i].Title).SequenceEqual(new[] { "Live-Betrieb", "DX-Cluster", "Digital", "Speicherkanäle", "Menü-Einstellungen", "KW-Hörplan", "Baken", "Logbuch", "Satelliten", "Conteste" })
                    && ch.Take(ch.Count - 1).All(c => c.Body.Length > 50);
                string hs = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_HELP");
                int hk = 4; int.TryParse(Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_HELP_CHAPTER") ?? "4", out hk);
                using (var hd = new HelpDialog())
                {
                    hd.StartPosition = FormStartPosition.Manual;
                    hd.Location = string.IsNullOrEmpty(hs) ? new System.Drawing.Point(-4000, -4000) : new System.Drawing.Point(40, 40);
                    hd.Show(); hd.SelectChapter(hk); Application.DoEvents();
                    if (!string.IsNullOrEmpty(hs))
                    {
                        hd.TopMost = true; Application.DoEvents(); System.Threading.Thread.Sleep(500); Application.DoEvents();
                        var b = hd.Bounds;
                        using (var bmp = new System.Drawing.Bitmap(b.Width, b.Height))
                        {
                            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size);
                            bmp.Save(hs);
                        }
                    }
                    hd.Close();
                }
                Console.WriteLine("Hilfe: " + (ch.Count - 1) + " Kapitel + Versionen, " + (hOk ? "OK" : "FEHLER"));
                ok &= hOk;
            }

            // Sprachen: Übersetzungstabelle eingebettet, Platzhalter und Sonderzeichen korrekt
            string lang = L.Code;
            bool langOk = L.All.Count > 200;
            L.Set("en"); langOk &= L.T("Speichern") == "Save" && L.F("{0} Kanäle", 3) == "3 channels" && L.T("Was soll aus dem FT-991A gelesen werden?\nDauer: etwa 1–2 Minuten.").Contains("\n");
            L.Set("fr"); langOk &= L.T("Speichern") == "Enregistrer";
            L.Set("es"); langOk &= L.T("Speichern") == "Guardar";
            L.Set("it"); langOk &= L.T("Speichern") == "Salva" && L.T(UnknownText) == UnknownText;
            L.Set("de"); langOk &= L.T("Speichern") == "Speichern";
            L.Set(lang);
            Console.WriteLine("Sprachen: " + L.All.Count + " Texte, " + (langOk ? "OK" : "FEHLER"));
            ok &= langOk;

            // Menü-Erklärungen: zu jedem Menüpunkt ein deutscher und ein englischer Text, Werkseinstellung herauslösbar
            int helpCount = MenuData.Items.Count(it => MenuHelp.Raw(it[0], 0).Length > 0 && MenuHelp.Raw(it[0], 1).Length > 0);
            L.Set("de"); string vox = MenuHelp.Get("143");
            L.Set("en"); string voxEn = MenuHelp.Get("143");
            L.Set(lang);
            bool helpOk = helpCount == MenuData.Items.Length && vox.Contains("Werkseinstellung 50") && voxEn.Contains("Default 50") && MenuHelp.Get("999") == "";
            L.Set("en"); helpOk &= MenuHelp.Factory("143") == "50" && MenuHelp.Factory("004") == "SCOPE" && MenuHelp.Factory("999") == "" && MenuHelp.Short("004").EndsWith("(FUNCTION).");
            // Ohne Werkseinstellung nur, was das Handbuch nicht nennt (087 Gerätekennung, 117, 118 und 153 aus neuerer Firmware)
            L.Set("de"); helpOk &= MenuHelp.Factory("004") == "SCOPE" && string.Join(",", MenuData.Items.Select(it => it[0]).Where(n => MenuHelp.Factory(n) == "")) == "087,117,118,153";
            L.Set(lang);
            Console.WriteLine("Menü-Erklärungen: " + helpCount + " von " + MenuData.Items.Length + ", " + (helpOk ? "OK" : "FEHLER"));
            ok &= helpOk;

            // Programmsymbol: eigene Zeichnung für den Fenstertitel (16) und die Taskleiste (24) vorhanden
            bool icon;
            try
            {
                using (var small = new System.Drawing.Icon(AppIcon.Shared, 16, 16))
                using (var bar = new System.Drawing.Icon(AppIcon.Shared, 24, 24))
                    icon = AppIcon.Shared.Width == 32 && small.Width == 16 && bar.Width == 24;
            }
            catch (Exception ex) { icon = false; Console.WriteLine(ex.Message); }
            Console.WriteLine("Programmsymbol 16/24/32: " + (icon ? "OK" : "FEHLER"));
            ok &= icon;

            return ok;
        }
    }
}
