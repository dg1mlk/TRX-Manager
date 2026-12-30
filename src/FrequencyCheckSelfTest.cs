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

        private static FrequencyCheck Check(double carrier, IEnumerable<CarrierBlock> blocks)
        {
            var c = new FrequencyCheck(carrier);
            foreach (var b in blocks) c.Add(b);
            return c;
        }

        public static bool Run(TextWriter log)
        {
            bool ok = true;
            void Expect(bool cond, string what) { if (!cond) { ok = false; log.WriteLine("  Normalfrequenz FEHLER: " + what); } }
            try
            {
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
                    Expect(c.Count >= 4 && c.Result is { } r && Math.Abs(r.Hz - dev) < 0.05 && Math.Abs(r.Ppm - dev / 10) < 0.01 && r.PlusMinus >= 1 && r.PlusMinus < 1.2, "Messung bei " + rate + " Hz: " + c.Result);
                }
                // Modulation wie bei WWV: 100-Hz-Zeitcode, 600-Hz-Ton (50 %), Sekundenticks mit 1000 Hz
                var am = Check(5e6, Measure(48000, Signal(48000, 26, 1003, 0.5, 5, t => 1 + 0.18 * Math.Sin(2 * Math.PI * 100 * t) + 0.5 * Math.Sin(2 * Math.PI * 600 * t) + (t % 1 < 0.005 ? Math.Sin(2 * Math.PI * 1000 * t) : 0), 0.05)));
                Expect(am.Result is { } a && Math.Abs(a.Hz + 3) < 0.05, "AM-Seitentöne: " + am.Result);
                // Träger mit Schwund und langsamer Dopplerbewegung bleibt innerhalb der angegebenen Unsicherheit
                var fade = Check(10e6, Measure(48000, Signal(48000, 42, 1000, 1, 6, t => 0.55 + 0.45 * Math.Sin(2 * Math.PI * t / 9))));
                Expect(fade.Result is { } f && Math.Abs(f.Hz) < 0.3, "Schwund: " + fade.Result);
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
                    Expect(b.Count >= 4 && b.All(x => x.State == state) && Check(10e6, b).Result == null, what + ": " + string.Join(" ", b));
                }
                // ein verlorenes WLAN-Paket (Stille) verwirft nur den betroffenen Abschnitt
                var gap = Signal(48000, 31, 1002, 0.5, 10);
                Array.Clear(gap, 48000 * 7, 4800);
                var gapped = Measure(48000, gap);
                Expect(gapped.Count(x => x.State == CarrierState.Silent) == 1 && Check(10e6, gapped).Result is { } g && Math.Abs(g.Hz + 2) < 0.05, "Lücke im Ton");
                var jumpy = Check(10e6, new[] { 990.0, 996, 1003, 1010, 1017 }.Select(x => new CarrierBlock(CarrierState.Good, x, 20)));
                Expect(jumpy.Count == 5 && jumpy.Result == null, "stark schwankend: kein Wert");
                Expect(FrequencyCheck.Verdict((12, 1, 1.2)) == L.T("Das Gerät liegt zu hoch: Es empfängt höher, als es anzeigt.") && FrequencyCheck.Verdict((-12, 1, -1.2)) == L.T("Das Gerät liegt zu tief: Es empfängt tiefer, als es anzeigt.")
                    && FrequencyCheck.Verdict((0.8, 1, 0.08)) == L.T("Das Gerät stimmt, soweit sich das auf Kurzwelle messen lässt."), "Urteil");

                // Hinderungsgründe
                var steady = At(28, 10, 3);
                RadioStatus St(Action<RadioStatus>? change = null) { var s = new RadioStatus { Valid = true, FrequencyHz = 9995000, Mode = '2' }; change?.Invoke(s); return s; }
                Expect(FrequencyCheckPanel.Obstacle(rwm, St(), true, false, steady) == null && FrequencyCheckPanel.Obstacle(rwm, St(s => s.RitHz = 0), true, false, steady) == null, "messbar");
                Expect(new[] { St(s => s.RitHz = 50), St(s => s.FrequencyHz++), St(s => s.Mode = 'C'), St(s => s.Transmitting = true), St(s => s.Valid = false) }.All(s => FrequencyCheckPanel.Obstacle(rwm, s, true, false, steady) != null)
                    && FrequencyCheckPanel.Obstacle(rwm, St(), false, false, steady) != null && FrequencyCheckPanel.Obstacle(rwm, St(), true, true, steady) != null
                    && FrequencyCheckPanel.Obstacle(rwm, St(), true, false, At(28, 10, 12)) != null, "nicht messbar");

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
    }
}
