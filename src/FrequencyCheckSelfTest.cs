// Selbsttest Normalfrequenz: Senderliste, Zeitfenster, Messung mit erzeugten Signalen, RIT, Hinderungsgründe.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    internal static class FrequencyCheckSelfTest
    {
        /// <summary>Empfangston: Träger mit Pegel 1 und Rauschen (Effektivwert über die ganze Bandbreite), dazu wahlweise Modulation und Tastung.</summary>
        internal static short[] Signal(int rate, double seconds, double toneHz, double noise, int seed, Func<double, double>? shape = null, double level = 0.1)
        {
            var rnd = new Random(seed);
            var r = new short[(int)(rate * seconds)];
            for (int i = 0; i < r.Length; i++)
            {
                double t = i / (double)rate, g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
                r[i] = (short)Math.Clamp(32767 * level * ((shape == null ? 1 : shape(t)) * Math.Sin(2 * Math.PI * toneHz * t) + noise * g), -32767, 32767);
            }
            return r;
        }

        private static List<CarrierBlock> Measure(int rate, short[] audio)
        {
            var blocks = new List<CarrierBlock>();
            var meter = new CarrierMeter(rate);
            for (int i = 0; i < audio.Length; i += 1024) meter.Add(audio[i..Math.Min(audio.Length, i + 1024)], blocks.Add);
            return blocks;
        }

        private static readonly DateTime Now = new(2026, 12, 28, 10, 3, 0, DateTimeKind.Utc);

        private static FrequencyCheck Check(double carrier, IEnumerable<CarrierBlock> blocks)
        {
            var c = new FrequencyCheck(carrier);
            foreach (var b in blocks) c.Add(b, Now);
            return c;
        }

        public static bool Run(TextWriter log)
        {
            bool ok = true;
            void Expect(bool cond, string what) { if (!cond) { ok = false; log.WriteLine("  Normalfrequenz FEHLER: " + what); } }
            try
            {
                // Jeder Lauf gibt seine Abbruchquelle frei, aber erst am Ende; nochmaliges Beenden schadet nicht
                var carrier = new CarrierListener();
                for (int i = 0; i < 10; i++)
                {
                    carrier.Start(DigitalAudioInput.NetworkDevice);
                    var held = carrier.Source!;
                    if (i % 2 == 0) System.Threading.Thread.Sleep(20);
                    carrier.Stop();
                    carrier.Stop();
                    bool Freed() { try { _ = held.Token; return false; } catch (ObjectDisposedException) { return true; } }
                    Expect(System.Threading.SpinWait.SpinUntil(Freed, 3000) && !carrier.Running && carrier.Problem == null, "Abbruchquelle nicht freigegeben: " + carrier.Problem);
                }
                // Senderliste
                var all = StandardStations.All;
                Expect(all.Count == 21 && all.Select(b => b.Key).Distinct().Count() == all.Count && all.All(b => b.IsStandard && b.Mode == "USB" && b.DialHz == b.Hz - 1000), "Senderliste");
                Expect(!all.Any(b => b.Station == "CHU"), "CHU ist abgeschaltet");
                Expect(all.All(b => ShortwaveInfo.CountryName(b.Itu) != b.Itu && ShortwaveInfo.SiteOf(b).HasPosition), "Land und Standort");
                var rwm = all.First(b => b.Station == "RWM" && b.Khz == 9996);
                var wwv = all.First(b => b.Station == "WWV" && b.Khz == 10000);
                var bpm = all.First(b => b.Station == "BPM" && b.Khz == 2500);
                var lol = all.First(b => b.Station == "LOL" && b.Khz == 10000);
                DateTime At(int day, int h, int m, int s = 0) => new(2026, 12, day, h, m, s, DateTimeKind.Utc); // 28.12.2026 = Montag
                Expect(bpm.OnAir(At(28, 0, 30)) && bpm.OnAir(At(28, 7, 30)) && !bpm.OnAir(At(28, 1, 0)) && !bpm.OnAir(At(28, 7, 29)), "BPM 2500 von 7:30 bis 1:00 UTC");
                Expect(lol.OnAir(At(28, 11, 30)) && !lol.OnAir(At(27, 11, 30)) && !lol.OnAir(At(28, 12, 0)), "LOL werktags 11 bis 12 UTC");
                Expect(StandardStations.SteadySeconds(rwm, At(28, 10, 0)) == 470 && StandardStations.SteadySeconds(rwm, At(28, 10, 37)) == 50 && StandardStations.SteadySeconds(rwm, At(28, 10, 7, 50)) == 0
                    && StandardStations.SteadySeconds(rwm, At(28, 10, 25)) == 0 && StandardStations.MinutesToSteady(rwm, At(28, 10, 25)) == 5 && StandardStations.MinutesToSteady(rwm, At(28, 10, 59, 30)) == 1
                    && StandardStations.MinutesToSteady(rwm, At(28, 10, 31)) == 0 && StandardStations.SteadySeconds(wwv, At(28, 10, 25)) == int.MaxValue, "Dauerträger von RWM");
                Expect(StandardStations.SameFrequency(wwv, At(27, 10, 0)).OrderBy(x => x).SequenceEqual(new[] { "BPM", "WWVH" }), "Sender auf derselben Frequenz");
                Expect(new[] { "FT-991A", "IC-7300", "IC-705", "IC-7110", "TS-590S" }.All(id => StandardStations.AdjustText(id) != null) && StandardStations.AdjustText("IC-R8500") == null, "Abgleichhinweis nur mit Beleg");
                Expect(RigProfiles.Ic7300.Id == "IC-7300" && RigProfiles.Ts590s.Id == "TS-590S" && RigProfiles.Ft991a.Id == "FT-991A", "Geräte-Ids");

                // Messung: beide Abtastraten, Abweichung in beide Richtungen, Rauschen 10 dB über dem Träger (auf die ganze Bandbreite bezogen)
                foreach (var (rate, dev) in new[] { (44100, 12.34), (48000, -37.5), (48000, 0.0) })
                {
                    var c = Check(10e6, Measure(rate, Signal(rate, 26, 1000 - dev, 2.2, rate + (int)dev)));
                    Expect(c.Count >= 4 && c.Result(Now) is { } r && Math.Abs(r.Hz - dev) < 0.05 && Math.Abs(r.Ppm - dev / 10) < 0.01 && r.PlusMinus >= 1 && r.PlusMinus < 1.2, "Messung bei " + rate + " Hz: " + c.Result(Now));
                }
                // Modulation wie bei WWV: 100-Hz-Zeitcode, 600-Hz-Ton (50 %), Sekundenticks mit 1000 Hz
                var am = Check(5e6, Measure(48000, Signal(48000, 26, 1003, 0.5, 5, t => 1 + 0.18 * Math.Sin(2 * Math.PI * 100 * t) + 0.5 * Math.Sin(2 * Math.PI * 600 * t) + (t % 1 < 0.005 ? Math.Sin(2 * Math.PI * 1000 * t) : 0), 0.05)));
                Expect(am.Result(Now) is { } a && Math.Abs(a.Hz + 3) < 0.05, "AM-Seitentöne: " + am.Result(Now));
                // Träger mit Schwund und langsamer Dopplerbewegung bleibt innerhalb der angegebenen Unsicherheit
                var fade = Check(10e6, Measure(48000, Signal(48000, 42, 1000, 1, 6, t => 0.55 + 0.45 * Math.Sin(2 * Math.PI * t / 9))));
                Expect(fade.Result(Now) is { } f && Math.Abs(f.Hz) < 0.3, "Schwund: " + fade.Result(Now));
                // kein Wert: nur Rauschen, getasteter Träger (1 und 10 Impulse je Sekunde), zwei Signale, Stille, außerhalb des Bereichs
                var none = new (string, short[], CarrierState)[]
                {
                    ("nur Rauschen", Signal(48000, 26, 1000, 1, 7, t => 0), CarrierState.Weak),
                    ("Sekundenimpulse", Signal(48000, 26, 1000, 0.05, 8, t => t % 1 < 0.1 ? 1 : 0), CarrierState.Unclear),
                    ("10 Impulse je Sekunde", Signal(48000, 26, 1000, 0.05, 9, t => t % 0.1 < 0.02 ? 1 : 0), CarrierState.Unclear),
                    ("Stille", new short[48000 * 26], CarrierState.Silent)
                };
                foreach (var (what, audio, state) in none)
                {
                    var b = Measure(48000, audio);
                    Expect(b.Count >= 4 && b.All(x => x.State == state) && Check(10e6, b).Result(Now) == null, what + ": " + string.Join(" ", b));
                }
                // Fremde Töne im ganzen Tonbereich (Träger anderer Sender, Pfeifstellen) dürfen nie als Träger gelten, auch nicht gespiegelt
                var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
                var tones = Enumerable.Range(0, 60).Select(i => 20 + i * 67.3).Concat(new[] { 187.7, 212.3, 587.7, 612.3, 790, 930, 1070, 1210, 1345, 1387.7, 1412.3, 1455, 1803, 2212.3, 2987.7 })
                    .Where(x => Math.Abs(x - 1000) > CarrierMeter.SearchHz + 2);
                System.Threading.Tasks.Parallel.ForEach(from rate in new[] { 44100, 48000 } from noise in new[] { 0, 0.1 } from tone in tones select (rate, noise, tone), t =>
                {
                    foreach (var b in Measure(t.rate, Signal(t.rate, 5.4, t.tone, t.noise, 11, null, 0.5)))
                        if (b.State == CarrierState.Good) wrong.Add($"{t.tone} Hz bei {t.rate}, Rauschen {t.noise}: {b}");
                });
                Expect(wrong.IsEmpty, "fremder Ton gilt als Träger: " + string.Join("; ", wrong.Take(5)));
                // Umgekehrt: Der eigene Träger zählt im ganzen Suchbereich, auch neben einem 40 dB stärkeren Ton auf der Spiegelfrequenz
                foreach (int rate in new[] { 44100, 48000 })
                {
                    foreach (double tone in new[] { 942.0, 970, 1030, 1058 })
                        Expect(Measure(rate, Signal(rate, 5.4, tone, 0.1, 12)) is [{ State: CarrierState.Good } b] && Math.Abs(b.ToneHz - tone) < 0.05, "Träger bei " + tone + " Hz, Abtastrate " + rate);
                    var both = Signal(rate, 5.4, 1412.3, 0.001, 13, null, 0.5);
                    var own = Signal(rate, 5.4, 1002, 0, 14, null, 0.005);
                    for (int i = 0; i < both.Length; i++) both[i] += own[i];
                    Expect(Measure(rate, both) is [{ State: CarrierState.Good } o] && Math.Abs(o.ToneHz - 1002) < 0.05, "schwacher Träger neben starkem Ton, Abtastrate " + rate);
                }
                // ein verlorenes WLAN-Paket (Stille) verwirft nur den betroffenen Abschnitt
                var gap = Signal(48000, 31, 1002, 0.5, 10);
                Array.Clear(gap, 48000 * 7, 4800);
                var gapped = Measure(48000, gap);
                Expect(gapped.Count(x => x.State == CarrierState.Silent) == 1 && Check(10e6, gapped).Result(Now) is { } g && Math.Abs(g.Hz + 2) < 0.05, "Lücke im Ton");
                var jumpy = Check(10e6, new[] { 990.0, 996, 1003, 1010, 1017 }.Select(x => new CarrierBlock(CarrierState.Good, x, 20)));
                Expect(jumpy.Count == 5 && jumpy.Result(Now) == null, "stark schwankend: kein Wert");
                Expect(FrequencyCheck.Verdict((12, 1, 1.2)) == L.T("Das Gerät liegt zu hoch: Es empfängt höher, als es anzeigt.") && FrequencyCheck.Verdict((-12, 1, -1.2)) == L.T("Das Gerät liegt zu tief: Es empfängt tiefer, als es anzeigt.")
                    && FrequencyCheck.Verdict((0.8, 1, 0.08)) == L.T("Das Gerät stimmt, soweit sich das auf Kurzwelle messen lässt."), "Urteil");

                // Alte Abschnitte verfallen, der letzte Messwert behält seine Uhrzeit
                var aging = new FrequencyCheck(10e6);
                CarrierBlock Good(double hz) => new(CarrierState.Good, 1000 - hz, 30);
                for (int i = 0; i < 6; i++) aging.Add(Good(5), Now.AddSeconds(i * 5));
                var end = Now.AddSeconds(25);
                Expect(aging.Result(end.AddSeconds(15)) is { Hz: 5 } && aging.Latest?.Utc == end, "Wert bleibt bei kurzem Schwund");
                for (int i = 1; i <= 100; i++) aging.Add(new CarrierBlock(CarrierState.Silent, 0, 0), end.AddSeconds(i * 5));
                Expect(aging.Result(end.AddSeconds(500)) == null && aging.Count == 0 && aging.Latest?.Utc == end, "nach 100 stummen Abschnitten gilt der Wert noch als aktuell");
                for (int i = 0; i < 3; i++) aging.Add(Good(9), end.AddSeconds(505 + i * 5));
                Expect(aging.Result(end.AddSeconds(515)) == null && aging.Latest?.Value.Hz == 5, "Neubeginn nach der Pause braucht wieder vier Abschnitte");
                aging.Add(Good(9), end.AddSeconds(520));
                Expect(aging.Result(end.AddSeconds(520)) is { Hz: 9 } && aging.Latest?.Value.Hz == 9, "neuer Wert ohne alte Abschnitte");
                // ein guter Abschnitt nur ab und zu: nach gut zwei Minuten fallen die alten heraus
                var sparse = new FrequencyCheck(10e6);
                for (int i = 0; i < 20; i++) sparse.Add(Good(i < 10 ? 0 : 1), Now.AddSeconds(i * 18));
                Expect(sparse.Count <= 8, "Abschnitte älter als zwei Minuten: " + sparse.Count);
                aging.Clear();
                Expect(aging.Result(end.AddSeconds(520)) == null && aging.Latest == null && aging.Last == null, "Verwerfen");

                // Hinderungsgründe
                var steady = At(28, 10, 3);
                RadioStatus St(Action<RadioStatus>? change = null) { var s = new RadioStatus { Valid = true, FrequencyHz = 9995000, Mode = '2' }; change?.Invoke(s); return s; }
                Expect(FrequencyCheckPanel.Obstacle(rwm, St(), true, false, steady) == null && FrequencyCheckPanel.Obstacle(rwm, St(s => s.RitHz = 0), true, false, steady) == null, "messbar");
                Expect(new[] { St(s => s.RitHz = 50), St(s => s.FrequencyHz++), St(s => s.Mode = 'C'), St(s => s.Transmitting = true), St(s => s.Valid = false) }.All(s => FrequencyCheckPanel.Obstacle(rwm, s, true, false, steady) != null)
                    && FrequencyCheckPanel.Obstacle(rwm, St(), false, false, steady) != null && FrequencyCheckPanel.Obstacle(rwm, St(), true, true, steady) != null
                    && FrequencyCheckPanel.Obstacle(rwm, St(), true, false, At(28, 10, 12)) != null, "nicht messbar");

                Expect(!FrequencyCheckPanel.Outdated(rwm, St(), true) && !FrequencyCheckPanel.Outdated(rwm, St(s => s.Transmitting = true), true)
                    && new[] { St(s => s.RitHz = 50), St(s => s.FrequencyHz++), St(s => s.Mode = 'C'), St(s => s.Valid = false) }.All(s => FrequencyCheckPanel.Outdated(rwm, s, true)) && FrequencyCheckPanel.Outdated(rwm, St(), false), "Verwerfen nach dem Verstellen");
                TestPanel(wwv, Expect);

                // RIT lesen
                Expect(Rit.Parse("ZT1-0120;") == -120 && Rit.Parse("ZT0+0120;") == 0 && Rit.Parse("?;") == null && Rit.Parse(null) == null, "RIT-Antwort");
                var civ = new SimulatedCivRadio(0x94);
                using (var radio = new Ft991a(new CivCatBridge(civ, RigProfiles.Ic7300), s => { }, RigProfiles.Ic7300))
                {
                    Expect(Rit.Read(RigProfiles.Ic7300, radio) == 0, "Icom: RIT aus");
                    civ.RitHz = -1234;
                    Expect(Rit.Read(RigProfiles.Ic7300, radio) == -1234, "Icom: RIT −1234 Hz");
                    Expect(civ.Written.Count == 0, "Icom: nur gelesen");
                }
                // im laufenden Betrieb nur auf Wunsch mitgelesen
                var liveSim = new SimulatedCivRadio(0x94) { RitHz = 120 };
                var live = new LiveController(() => new CivCatBridge(liveSim, RigProfiles.Ic7300), s => { }, RigProfiles.Ic7300);
                int? seen = null; bool early = false;
                live.StatusChanged += s => { if (s.RitHz != null) { seen = s.RitHz; if (!live.WatchRit) early = true; } };
                live.Start();
                for (int i = 0; i < 100 && live.RadioOn != true; i++) System.Threading.Thread.Sleep(20);
                live.WatchRit = true;
                for (int i = 0; i < 100 && seen == null; i++) System.Threading.Thread.Sleep(20);
                live.Stop();
                Expect(seen == 120 && !early, "RIT im Live-Betrieb: " + seen);
                Expect(TxGuard.CivBlockReason(new byte[] { 0x21, 0x01, 0x01 }) != null && TxGuard.CivBlockReason(new byte[] { 0x21, 0x02 }) != null, "RIT schreiben bleibt gesperrt");
                var kw = new SimulatedKenwoodRadio();
                using (var radio = new Ft991a(new KenwoodCatBridge(kw, RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s))
                {
                    Expect(Rit.Read(RigProfiles.Ts590s, radio) == 0, "Kenwood: RIT aus");
                    kw.RitHz = 340;
                    Expect(Rit.Read(RigProfiles.Ts590s, radio) == 340 && radio.ReadIf().Valid, "Kenwood: RIT +340 Hz");
                }
                using (var radio = new Ft991a(new SimulatedRadio(), s => { })) Expect(Rit.Read(RigProfiles.Ft991a, radio) == 0, "FT-991A: Clarifier aus");
            }
            catch (Exception ex) { ok = false; log.WriteLine("  Normalfrequenz FEHLER: " + ex); }
            log.WriteLine("Normalfrequenz: Senderliste, Messung, RIT " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        /// <summary>Anzeige mit simuliertem Gerät: Verfallen, Verwerfen, Wechsel des Toneingangs, RIT unbekannt. Ton kommt keiner, die Abschnitte sind vorgegeben.</summary>
        private static void TestPanel(Broadcast wwv, Action<bool, string> expect)
        {
            var live = new LiveController(() => new CivCatBridge(new SimulatedCivRadio(0x94), RigProfiles.Ic7300), s => { }, RigProfiles.Ic7300);
            var rig = new RigControl(() => live);
            live.Start();
            try
            {
                for (int i = 0; i < 100 && !rig.Connected; i++) System.Threading.Thread.Sleep(20);
                var a = new AudioInputDevice(9001, "Test A");
                var b = new AudioInputDevice(9002, "Test B");
                AudioInputDevice? chosen = a;
                using var panel = new FrequencyCheckPanel(rig) { AudioInput = () => chosen };
                var utc = DateTime.UtcNow;
                void Status(int? rit = 0, long offset = 0, char mode = '2', bool tx = false) => rig.OnStatus(new RadioStatus { Valid = true, FrequencyHz = wwv.DialHz + offset, Mode = mode, RitHz = rit, Transmitting = tx });
                void Fill() { for (int i = 0; i < 5; i++) { utc = utc.AddSeconds(5); panel.Receive(new CarrierBlock(CarrierState.Good, 988, 30), utc); } }
                string old = L.F("Letzter Messwert von {0} UTC.", "").Split("  ")[0];
                old = old[..Math.Min(20, old.Length)];
                bool Current() => panel.ValueText.StartsWith("+") && panel.VerdictText.StartsWith(L.T("Das Gerät liegt zu hoch: Es empfängt höher, als es anzeigt."));
                bool Empty() => panel.ValueText == "–" && panel.VerdictText == "";

                Status();
                panel.Start(wwv);
                Fill();
                expect(Current(), "Anzeige: " + panel.ValueText + " / " + panel.VerdictText);
                // stumm: Der Wert bleibt nur mit Uhrzeit stehen
                for (int i = 0; i < 100; i++) { utc = utc.AddSeconds(5); panel.Receive(new CarrierBlock(CarrierState.Silent, 0, 0), utc); }
                expect(panel.ValueText.StartsWith("+") && panel.VerdictText.StartsWith(old) && panel.VerdictText.Contains("UTC"), "Anzeige nach langer Stille: " + panel.VerdictText);
                // es kommt gar nichts mehr, auch keine stummen Abschnitte
                Fill();
                expect(Current(), "Anzeige nach der Rückkehr des Signals");
                panel.Update(utc.AddSeconds(30));
                expect(panel.VerdictText.StartsWith(old), "Anzeige ohne neue Abschnitte: " + panel.VerdictText);
                // Senden verstellt nichts
                Fill();
                Status(tx: true);
                expect(!Empty(), "Senden löscht den Messwert");
                // Verstellen verwirft, auch wenn gleich zurückgestellt wird
                foreach (var (what, change) in new (string, Action)[] { ("RIT", () => Status(rit: 50)), ("Frequenz", () => Status(offset: 10)), ("Betriebsart", () => Status(mode: '1')) })
                {
                    Status();
                    Fill();
                    expect(Current(), "Anzeige vor: " + what);
                    change();
                    expect(Empty(), what + " verstellt, Wert bleibt: " + panel.ValueText);
                    Status();
                    expect(Empty(), what + " zurückgestellt, alter Wert ist wieder da: " + panel.ValueText);
                }
                // anderer Toneingang
                Fill();
                expect(Current(), "Anzeige vor dem Wechsel des Toneingangs");
                chosen = b;
                utc = utc.AddSeconds(3);
                panel.Update(utc);
                expect(Empty(), "Toneingang gewechselt, Wert bleibt: " + panel.ValueText);
                Fill();
                chosen = null;
                utc = utc.AddSeconds(3);
                panel.Update(utc);
                expect(Empty() && panel.StateText.EndsWith(L.T("kein USB-Audio")), "Toneingang fehlt: " + panel.StateText);
                // RIT unbekannt: messen, aber dazusagen
                chosen = a;
                expect(!panel.StateText.Contains(L.T("RIT-Stand unbekannt, bitte am Gerät prüfen.")), "RIT bekannt");
                Status(rit: null);
                Fill();
                expect(Current() && panel.StateText.Contains(L.T("RIT-Stand unbekannt, bitte am Gerät prüfen.")), "RIT unbekannt: " + panel.StateText);
                panel.Stop();
                expect(panel.VerdictText.StartsWith(old), "nach dem Beenden: " + panel.VerdictText);
            }
            finally { live.Stop(); }
        }
    }
}
