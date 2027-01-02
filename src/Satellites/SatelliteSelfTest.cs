#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Satelliten: Bahnrechnung und Überflüge gegen Werte aus satellite.js 6 (gleiche Bahndaten von AMSAT, 16.12.2026), Dopplerkorrektur mit nachgebildetem
    /// Gerät (Verzögerung, Drehen am Knopf, Senden, Speicherkanal, verlorene Befehle), Lesen der Daten, Seite mit simuliertem IC-7110.
    /// </summary>
    internal static class SatelliteSelfTest
    {
        private static OrbitElements Orbit(string name, int norad, string epoch, double motion, double e, double i, double node, double perigee, double anomaly, double bstar) =>
            new(name, norad, DateTime.Parse(epoch, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), motion, e, i, node, perigee, anomaly, bstar);

        internal static readonly OrbitElements[] Samples =
        {
            Orbit("ISS", 25544, "2026-12-16T13:07:41.783232", 15.49898308, 0.0006924, 51.6312, 117.5429, 134.8710, 225.2842, 0.11063e-3),
            Orbit("SO-50", 27607, "2026-12-16T06:27:22.172832", 14.83404776, 0.0065221, 64.5528, 285.4845, 228.6034, 130.9455, 0.76886e-4),
            Orbit("AO-123", 61781, "2026-12-16T19:02:12.369408", 15.38297850, 0.0013699, 97.2712, 217.8148, 19.2909, 340.8852, 0.17535e-3),
            Orbit("SO-131", 101101, "2026-12-15T03:07:19.000992", 15.19879958, 0.0001124, 97.4360, 57.4632, 355.2623, 4.8601, 0.60461e-3),
            Orbit("AO-91", 43017, "2026-12-16T13:30:39.445056", 15.15235797, 0.0145105, 97.4420, 214.0532, 57.7339, 303.7858, 0.20033e-3),
            Orbit("RS-44", 44909, "2026-12-16T03:57:14.755104", 12.79750808, 0.0218467, 82.5208, 218.7758, 78.9258, 283.6326, 0.14595e-4),
            Orbit("JO-97", 43803, "2026-12-15T16:10:31.666368", 15.39462261, 0.000475, 97.3903, 53.6187, 355.3420, 4.7781, 0.42059e-3),
            Orbit("AO-7", 7530, "2026-12-16T13:45:12.870432", 12.53701044, 0.0012399, 101.9849, 5.6805, 142.6246, 335.7323, 0.29015e-4),
            Orbit("AO-73", 39444, "2026-12-16T09:59:53.985984", 15.11767063, 0.0033118, 97.8508, 326.2143, 304.8614, 54.9503, 0.30968e-3),
            Orbit("FO-29", 24278, "2026-12-16T20:28:32.052864", 13.53282412, 0.0349547, 98.5090, 174.6215, 342.4902, 16.4430, -0.24600e-5),
            Orbit("PO-101", 43678, "2026-12-16T19:00:21.349728", 15.01066636, 0.0010619, 98.1211, 195.0548, 290.3640, 69.6442, 0.15708e-3)
        };

        internal static readonly Dictionary<string, Heard> SampleReports = new()
        {
            ["ISS_[FM]"] = new(28, 0, 0), ["SO-50_[FM]"] = new(27, 1, 0), ["AO-123_[FM]"] = new(27, 0, 3), ["SO-131_[V/u_FM]"] = new(11, 0, 0), ["AO-91_[FM]"] = new(1, 5, 0),
            ["RS-44_[V/u]"] = new(49, 0, 0), ["JO-97_[U/v]"] = new(17, 0, 0), ["AO-7_[U/v]"] = new(20, 1, 0), ["AO-7_[V/a]"] = new(0, 4, 0), ["AO-73_[U/v]"] = new(9, 0, 0), ["FO-29_[V/u]"] = new(0, 2, 0)
        };

        // Richtung, Höhe, Entfernung, Änderung in km/s bei 50,5° N 11° O, am 16.12.2026 12:00 und am 31.12.2026 18:00 UTC
        private static readonly (string Name, bool Later, double Az, double El, double Range, double Rate)[] Expected =
        {
            ("ISS", false, 293.4397, -11.4877, 3947.408, -5.77765),
            ("ISS", true, 206.7281, -50.8123, 10393.788, -3.25132),
            ("SO-50", false, 3.7759, -50.2171, 10589.723, 3.91956),
            ("SO-50", true, 136.6513, -51.9783, 10743.479, 4.16988),
            ("SO-131", false, 158.6828, -79.8960, 13060.095, 0.65788),
            ("SO-131", true, 304.1695, -51.0293, 10564.890, 4.16846),
            ("RS-44", false, 26.3463, -11.5537, 5582.349, 4.73941),
            ("RS-44", true, 197.3658, 75.7546, 1378.059, 1.45755),
            ("AO-7", false, 286.1436, -22.0110, 7517.649, 4.87302),
            ("AO-7", true, 2.7073, -66.2854, 13240.611, 2.25751),
            ("FO-29", false, 353.6953, -14.7997, 5882.455, -1.46333),
            ("FO-29", true, 198.1349, -9.5439, 5330.382, 5.88598)
        };

        private static bool ok;
        private static TextWriter log = TextWriter.Null;
        private static void Check(string what, bool good) { if (!good) log.WriteLine("Satelliten FEHLER: " + what); ok &= good; }
        private static DateTime Utc(int day, int h, int m, int s = 0) => new(2026, 12, day, h, m, s, DateTimeKind.Utc);

        internal static bool Run(TextWriter o)
        {
            (ok, log) = (true, o);
            Orbits();
            Earth();
            Uplinks();
            OtherVfo();
            Doppler();
            Feed().GetAwaiter().GetResult();
            Page();
            o.WriteLine("Satelliten: " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Orbits()
        {
            var place = new Observer(50.5, 11);
            foreach (var x in Expected)
            {
                var l = new Sgp4(Samples.First(s => s.Name == x.Name)).At(x.Later ? Utc(31, 18, 0) : Utc(16, 12, 0), place);
                Check($"Bahn {x.Name}: {l}", l is { } v && Math.Abs(v.Azimuth - x.Az) < 0.01 && Math.Abs(v.Elevation - x.El) < 0.01 && Math.Abs(v.RangeKm - x.Range) < 0.3 && Math.Abs(v.RateKmS - x.Rate) < 0.001);
            }
            // Überflüge am 31.12.2026: Aufgang, Höhepunkt, Untergang, Höhe, Richtungen
            var home = new Observer(48.6458, 11.2917);
            void One(string name, DateTime rise, DateTime top, DateTime set, double el, double az1, double az2)
            {
                var p = PassFinder.Find(new Sgp4(Samples.First(s => s.Name == name)), home, rise.AddMinutes(-30), rise.AddMinutes(1), 10);
                bool Near(DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) <= 10;
                Check("Überflug " + name + ": " + string.Join(" / ", p), p.Count == 1 && Near(p[0].Rise, rise) && Near(p[0].Top, top) && Near(p[0].Set, set)
                    && Math.Abs(p[0].Elevation - el) < 1 && Math.Abs(p[0].RiseAzimuth - az1) < 1.5 && Math.Abs(p[0].SetAzimuth - az2) < 1.5);
            }
            One("RS-44", Utc(31, 17, 49, 30), Utc(31, 17, 59, 50), Utc(31, 18, 11, 5), 84, 349, 176);
            One("SO-50", Utc(31, 17, 23, 55), Utc(31, 17, 30, 45), Utc(31, 17, 37, 20), 44, 323, 122);
            var iss = new Sgp4(Samples[0]);
            var all = PassFinder.Find(iss, home, Utc(30, 0, 0), Utc(31, 0, 0), 0);
            Check("Anzahl ISS: " + all.Count, all.Count is >= 5 and <= 8 && all.Zip(all.Skip(1), (a, b) => b.Rise > a.Set).All(x => x) && all.All(p => p.Top > p.Rise && p.Set > p.Top && p.Duration.TotalMinutes < 12));
            Check("Mindesthöhe", PassFinder.Find(iss, home, Utc(30, 0, 0), Utc(31, 0, 0), 30).Count == all.Count(p => p.Elevation >= 30));
            var mid = PassFinder.Find(iss, home, all[0].Top, all[0].Top.AddMinutes(1), 0);
            Check("laufender Überflug", mid.Count == 1 && Math.Abs((mid[0].Rise - all[0].Rise).TotalSeconds) < 1);
            Check("unbrauchbare Bahn", !Sgp4.Supported(Samples[0] with { MeanMotion = 1.0027 }) && !Sgp4.Supported(Samples[0] with { Bstar = double.NaN }));
            Check("Liste", SatelliteList.All.All(s => s.Channels.Length > 0 && s.Channels.All(c => c.High >= c.Low && (c.Linear ? c.Mode == "USB" : c.Mode == "FM"))));
            for (int width = 500; width <= 1700; width += 20)
            {
                var x = SatellitePage.Columns(width);
                Check("Spalten bei Breite " + width, x.Zip(x.Skip(1), (a, b) => b >= a).All(g => g) && x[^1] <= width);
            }
        }

        /// <summary>Erdkugel: Ort unter dem Satelliten, Hörbereich, Sonne und gefüllte Flächen aus mehreren Blickrichtungen.</summary>
        private static void Earth()
        {
            foreach (var e in Samples)
            {
                var orbit = new Sgp4(e);
                var at = orbit.Below(Utc(31, 18, 0));
                Check("unter dem Satelliten " + e.Name, at is { } p && orbit.At(Utc(31, 18, 0), new Observer(p.Lat, p.Lon)) is { Elevation: > 89.5 } up && Math.Abs(up.RangeKm - p.HeightKm) < 25);
            }
            var rs44 = new Sgp4(Samples.First(s => s.Name == "RS-44"));
            var pass = PassFinder.Find(rs44, new Observer(48.6458, 11.2917), Utc(31, 17, 30), Utc(31, 18, 0), 10).Single();
            var rise = rs44.Below(pass.Rise)!.Value;
            Check("Hörbereich beim Aufgang", Math.Abs(Globe.Distance(rise, new GeoPoint(48.6458, 11.2917)) - rise.Footprint) < 0.4);
            var sun = Globe.Sun(Utc(31, 12, 0));
            Check("Sonnenstand: " + sun, Math.Abs(sun.Lat + 23.1) < 0.2 && Math.Abs(sun.Lon - 0.75) < 0.5);

            var sea = Color.FromArgb(0, 0, 200);
            var land = Color.FromArgb(0, 200, 0);
            (string Name, double Lat, double Lon, bool Land)[] places =
            {
                ("Bayern", 48.6, 11.3, true), ("Sahara", 22, 10, true), ("Sibirien", 62, 100, true), ("Alice Springs", -24, 134, true), ("Südpol", -88, 20, true), ("Brasilien", -10, -52, true),
                ("Atlantik", 35, -40, false), ("Pazifik", 0, -150, false), ("Nordpol", 89, 0, false), ("Indischer Ozean", -30, 80, false), ("Kaspisches Meer", 41.5, 50.8, false), ("Datumsgrenze", 0, 179.9, false)
            };
            using var image = new Bitmap(301, 301);
            using var g = Graphics.FromImage(image);
            foreach (var middle in new GeoPoint[] { new(48.6, 11.3), new(-35, 149), new(0, -150), new(85, 0), new(-85, 0), new(10, 100), new(-20, 180) })
            {
                g.Clear(Color.Black);
                var globe = new Globe(middle, 150, 150, 149);
                globe.Ground(g, sea, land, Color.Transparent);
                Check("Ecke bleibt frei", image.GetPixel(5, 5).ToArgb() == Color.Black.ToArgb());
                foreach (var p in places)
                {
                    var spot = new GeoPoint(p.Lat, p.Lon);
                    if (!globe.Project(spot, out var at) || Globe.Distance(spot, middle) > 75) continue;
                    var c = image.GetPixel((int)Math.Round(at.X), (int)Math.Round(at.Y));
                    Check($"{p.Name} von {middle.Lat}/{middle.Lon}: {c}", (c.G > c.B) == p.Land);
                    Check("Ort und zurück", globe.At(at) is { } back && Globe.Distance(back, spot) < 0.1);
                }
            }
        }

        private static void Doppler()
        {
            Check("Doppler", Math.Abs(Satellites.Doppler.Received(435e6, -6) - 435008706) < 2 && Math.Abs(Satellites.Doppler.AtSatellite(Satellites.Doppler.Received(435e6, 5), 5) - 435e6) < 0.01);

            var sat = SatelliteList.All.First(s => s.Name == "RS-44");
            var orbit = new Sgp4(Samples.First(s => s.Name == "RS-44"));
            var home = new Observer(48.6458, 11.2917);
            var pass = PassFinder.Find(orbit, home, Utc(31, 17, 30), Utc(31, 18, 0), 10).Single();
            double Rate(DateTime t) => orbit.At(t, home)!.Value.RateKmS;
            double start = sat.Channels[0].Middle;
            var fixedFm = new SatChannel("FM", "FM", 436795000, 436795000, null, "");

            // Gerät: übernimmt Befehle sofort, meldet sie aber erst eine Sekunde später
            DopplerTracker t = null!;
            DateTime now = default;
            long dial = 0;
            var seen = new Queue<long>();
            int sent = 0;
            void Begin(SatChannel c, double at, DateTime when) { t = new DopplerTracker(sat, c, pass, at, x => Rate(x)); now = when; dial = t.Start(now); seen = new(new[] { dial, dial }); sent = 0; }
            void Steps(double seconds, bool tx = false, bool vfo = true, bool deaf = false, bool connected = true)
            {
                for (int i = 0; i < seconds * 2 && t.Active; i++, now = now.AddSeconds(0.5))
                {
                    seen.Enqueue(dial);
                    long hz = t.Step(now, new RadioNow(connected, tx, vfo, seen.Dequeue()));
                    if (hz == 0) continue;
                    Check("sendet keine Befehle während des Sendens", !tx && connected);
                    sent++;
                    if (!deaf) dial = hz;
                }
            }
            double Off() => Math.Abs(dial - Satellites.Doppler.Received(t.AtSatellite, Rate(now)));

            Begin(sat.Channels[0], start, pass.Rise.AddMinutes(-5));
            Check("vor dem Aufgang", Math.Abs(dial - Satellites.Doppler.Received(start, Rate(pass.Rise))) < 6 && dial > start + 5000);
            Steps(290);
            Check("wartet vor dem Aufgang", sent == 0 && t.Active);
            double worst = 0;
            while (t.Active && now < pass.Set.AddMinutes(1)) { Steps(5); if (t.Active) worst = Math.Max(worst, Off()); }
            Check($"folgt: höchstens {worst:0} Hz daneben, {sent} Befehle", worst < 200 && sent > 200 && t.End == TrackEnd.PassOver && Math.Abs(t.AtSatellite - start) < 1);

            // Am Knopf gedreht: gilt als neue Stelle im Umsetzer
            Begin(sat.Channels[0], start, pass.Top.AddMinutes(-3));
            Steps(10);
            for (int i = 0; i < 7; i++) { dial += 1000; Steps(0.5); }
            Steps(10);
            Check("Abstimmen am Gerät: " + (t.AtSatellite - start), t.Active && t.AtSatellite - start is > 5500 and < 7100 && Off() < 200);
            t.MoveTo(start - 10000);
            Steps(5);
            Check("Regler", t.Active && Off() < 200 && Math.Abs(dial - start + 10000) < 9000);
            // Senden: schweigen, danach aufholen
            int before = sent;
            Steps(30, tx: true);
            Check("Senden", sent == before && t.Active);
            Steps(6);
            Check("nach dem Senden", sent > before && Off() < 200 && Math.Abs(t.AtSatellite - start + 10000) < 50);
            // Ein Befehl geht verloren
            Steps(3, deaf: true);
            Steps(12);
            Check("verlorener Befehl", t.Active && Off() < 200 && Math.Abs(t.AtSatellite - start + 10000) < 300);
            Steps(30, connected: false);
            Steps(6);
            Check("kurzer Aussetzer", t.Active && Off() < 200);
            // anderswo im Programm eingestellt: kleine Schritte übernehmen, eine fremde Frequenz beendet sofort
            double was = t.AtSatellite;
            t.OtherSet(now, dial += 500);
            Steps(8);
            Check("Mausrad in der Kopfanzeige: " + (t.AtSatellite - was), t.Active && Math.Abs(t.AtSatellite - was - 500) < 100 && Off() < 200);
            t.OtherSet(now, 14074000);
            Check("DX-Meldung angeklickt", t.End == TrackEnd.Retuned && t.Step(now.AddSeconds(5), new RadioNow(true, false, true, 14074000)) == 0);
            Begin(fixedFm, 436795000, pass.Rise.AddMinutes(-4));
            Steps(5);
            dial = 14074000;
            Steps(10);
            Check("am Gerät andere Frequenz", t.End == TrackEnd.Retuned);

            Begin(sat.Channels[0], start, pass.Top);
            Steps(8, vfo: false);
            Check("Speicherkanal", t.End == TrackEnd.Memory);
            Begin(sat.Channels[0], start, pass.Top);
            Steps(60, connected: false);
            Check("Verbindung weg", t.End == TrackEnd.Lost);

            // FM: wenige grobe Schritte
            Begin(fixedFm, 436795000, pass.Rise);
            Steps(pass.Duration.TotalSeconds - 2);
            Check("FM: " + sent + " Befehle", sent is > 15 and < 60 && t.Active);
        }

        private sealed class Server : HttpMessageHandler
        {
            internal string Orbit = "", Heard = "";
            internal bool Down;
            internal int Calls;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                Calls++;
                if (Down) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri!.Host.StartsWith("orb", StringComparison.Ordinal) ? Orbit : Heard, Encoding.UTF8) });
            }
        }

        private static async Task Feed()
        {
            const string one = "[{\"AMSAT_NAME\":\"AO-07\",\"EPOCH\":\"2027-01-01T13:02:22.155072\",\"INCLINATION\":101.9841,\"ECCENTRICITY\":0.0012448,\"RA_OF_ASC_NODE\":21.8027,\"ARG_OF_PERICENTER\":112.6444,\"MEAN_ANOMALY\":54.123,\"MEAN_MOTION\":12.53701248,\"NORAD_CAT_ID\":7530,\"BSTAR\":7.1996e-05},"
                + "{\"AMSAT_NAME\":\"SO-132\",\"EPOCH\":\"2026-12-31 11:08:18\",\"INCLINATION\":\"97.4332\",\"ECCENTRICITY\":\"2.157e-05\",\"RA_OF_ASC_NODE\":\"73.5505\",\"ARG_OF_PERICENTER\":\"40.4339\",\"MEAN_ANOMALY\":\"319.6912\",\"MEAN_MOTION\":\"15.19808493\",\"NORAD_CAT_ID\":\"101102\",\"BSTAR\":\"0.00057019951\"},"
                + "{\"AMSAT_NAME\":\"QO-100\",\"NORAD_CAT_ID\":43700},{\"AMSAT_NAME\":\"ISS\",\"NORAD_CAT_ID\":25544,\"EPOCH\":null}, 7]";
            const string heard = "{\"data\":[{\"name\":\"AO-7_[U/v]\",\"report\":\"Heard\",\"report_count\":20},{\"name\":\"AO-7_[U/v]\",\"report\":\"Not Heard\",\"report_count\":1},{\"name\":\"ISS_[SSTV]\",\"report\":\"Telemetry Only\",\"report_count\":2}],\"meta\":{}}";
            var orbits = SatelliteFeed.ParseOrbits(one);
            Check("Bahndaten lesen: " + orbits.Count, orbits.Count == 2 && orbits[7530].Name == "AO-7" && orbits[7530].Epoch.Kind == DateTimeKind.Utc && orbits[7530].Epoch.Second == 22 && orbits[101102].MeanMotion == 15.19808493);
            Check("unlesbare Bahndaten", SatelliteFeed.ParseOrbits("<html>").Count == 0 && SatelliteFeed.ParseOrbits("{}").Count == 0);
            Check("Meldungen", SatelliteFeed.ParseReports(heard) is { } r && r["AO-7_[U/v]"] == new Heard(20, 1, 0) && r["ISS_[SSTV]"] == new Heard(0, 0, 2) && SatelliteFeed.ParseReports("{\"error\":1}") == null && SatelliteFeed.ParseReports("x") == null);

            var noon = Utc(31, 12, 30);
            Check("Abstand", SatelliteFeed.Due(DateTime.MinValue, SatelliteFeed.OrbitAge, Utc(31, 12, 0)) && SatelliteFeed.Due(noon.AddHours(-13), SatelliteFeed.OrbitAge, noon)
                && !SatelliteFeed.Due(noon.AddHours(-11), SatelliteFeed.OrbitAge, noon) && !SatelliteFeed.Due(noon.AddHours(-20), SatelliteFeed.OrbitAge, Utc(31, 12, 0)));

            string folder = Path.Combine(Path.GetTempPath(), "trx-sat-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var server = new Server { Orbit = "<html>", Heard = heard, Down = true };
                var feed = new SatelliteFeed(folder, server);
                var now = DateTime.UtcNow;
                Check("Ausfall gemeldet", await feed.RefreshAsync(now, false) && feed.Failed && feed.Orbits.Count == 0);
                int calls = server.Calls;
                await feed.RefreshAsync(now.AddMinutes(5), false);
                Check("nach Fehler Pause", server.Calls == calls);
                server.Down = false;
                await feed.RefreshAsync(now.AddMinutes(16), false);
                Check("unbrauchbare Antwort nicht gespeichert", feed.Failed && !File.Exists(Path.Combine(folder, "satelliten-bahndaten.json")) && feed.Reports.Count == 2);
                server.Orbit = one;
                Check("geladen", await feed.RefreshAsync(now.AddMinutes(32), false) && !feed.Failed && feed.Orbits.Count == 2);
                calls = server.Calls;
                await feed.RefreshAsync(now.AddMinutes(1), false);
                await feed.RefreshAsync(now.AddMinutes(1), true);
                Check("nicht ständig laden", server.Calls == calls);
                // zweites Fenster: gleicher Stand ohne eigene Abfrage
                var second = new SatelliteFeed(folder, server);
                Check("gemeinsamer Stand", await second.RefreshAsync(now.AddMinutes(1), false) && second.Orbits.Count == 2 && server.Calls == calls);
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>Seite mit simuliertem IC-7110: einstellen, folgen, anhalten. Split und Ablage bleiben unberührt, gesendet wird nie.</summary>
        private static void Page()
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 145500000 };
            var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            var rig = new RigControl(() => live);
            using var form = new Form { ClientSize = new Size(1300, 620), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
            bool Pump(Func<bool> done, int ms)
            {
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { Application.DoEvents(); if (done()) return true; }
                return false;
            }
            try
            {
                var page = new SatellitePage(rig, new SatTransmit(rig, new PcMicrophone((_, _, _, _) => { }), () => _ => { }, () => (null, 0))); // Mikrofon am Gerät, nie ein echtes am PC
                form.Controls.Add(page);
                form.Show();
                live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
                live.Start();
                Check("Gerätedaten", Pump(() => rig.LastStatus is { Valid: true }, 10000));
                page.Demo();
                page.Visible = true;
                page.ApplyTheme();
                Check("Überflüge in der Liste", page.RowCount > 10);
                var messages = new List<string>();
                page.Info += (text, _) => messages.Add(text);
                page.Press("RS-44");
                var t = page.Tracker;
                Check("RS-44 eingestellt", t != null && Pump(() => rig.CurrentFrequencyHz == t.Wanted(t.Pass.Rise) && MemoryFields.ModeText(rig.LastStatus.Mode) == "USB", 8000));
                if (t == null) return;
                page.Visible = false; // folgt auch, wenn ein anderer Reiter offen ist
                page.Clock = t.Pass.Top.AddMinutes(-2);
                Check("folgt: " + rig.CurrentFrequencyHz, Pump(() => Math.Abs(rig.CurrentFrequencyHz - t.Wanted(t.Pass.Top.AddMinutes(-2))) <= 10, 8000) && t.Active);
                Check("sendet nicht, kein Split", !rig.Transmitting && !sim.Transmitting && sim.Shift == 0);
                rig.Tune(rig.CurrentFrequencyHz + 1000, null);
                Check("gedreht, folgt weiter", t.Active && page.Tracker == t);
                page.Clock = t.Pass.Set.AddSeconds(1);
                Check("Ende mit dem Untergang", Pump(() => page.Tracker == null, 3000) && t.End == TrackEnd.PassOver && messages.Count == 2);
                page.Clock = t.Pass.Top.AddMinutes(-2);
                page.Press("RS-44");
                Check("läuft wieder", page.Tracker != null);
                Transmit(page, sim, live, rig, messages, Pump);
                rig.Tune(7074000, "USB");
                Check("andere Frequenz im Programm gewählt", page.Tracker == null && Pump(() => rig.CurrentFrequencyHz == 7074000, 5000) && !Pump(() => rig.CurrentFrequencyHz != 7074000, 1500) && sim.Shift == 0 && sim.Other.Hz == 7074000);
            }
            finally { live.Stop(); }
        }

        // ------------------------------------------------------------ Senden

        private static void Uplinks()
        {
            SatChannel C(string name, int i = 0) => SatelliteList.All.First(s => s.Name == name).Channels[i];
            var rs = C("RS-44");
            // Invertierend: oben herunter = unten hinauf. Nähert sich der Satellit, kommt er höher an, und gesendet werden muss tiefer
            Check("RS-44 Ränder", SatLink.AtSatellite(rs, 435610000, 0) == 145995000 && SatLink.AtSatellite(rs, 435670000, 0) == 145935000 && SatLink.AtSatellite(rs, 435640000, 150) == 145965150);
            Check("RS-44 Doppler", SatLink.Transmit(rs, 435640000, 0, 0) == 145965000 && SatLink.Transmit(rs, 435640000, 0, -6) == 145962080 && SatLink.Transmit(rs, 435640000, 0, 6) == 145967920);
            Check("AO-7 Mode A bleibt USB", SatLink.AtSatellite(C("AO-7", 1), 29420000, 0) == 145870000);
            Check("SO-50", SatLink.Transmit(C("SO-50"), 436795000, 0, 5) == 145852430 && C("SO-50").Up is { Tone: 670, ArmTone: 744, Mode: "FM" });
            Check("darf", SatLink.Refuse(rs, 435640000, 0, 20, -3) == null && SatLink.Refuse(C("SO-50"), 436795000, 0, 1, 7) == null);
            Check("unter dem Horizont", SatLink.Refuse(rs, 435640000, 0, 0, -3) != null && SatLink.Refuse(rs, 435640000, 0, -5, -3) != null);
            Check("Bahn unbekannt", SatLink.Refuse(rs, 435640000, 0, null, null) != null && SatLink.Refuse(rs, 435640000, 0, 20, double.NaN) != null);
            Check("Rand des Umsetzers", SatLink.Refuse(rs, 435669000, 0, 20, 0) != null && SatLink.Refuse(rs, 435606000, 0, 20, 0) != null && SatLink.Refuse(rs, 435610000, 0, 20, 0) == null);
            Check("Abgleich zu groß", SatLink.Refuse(rs, 435640000, 4000, 20, 0) != null);
            // FO-29 reicht bis 146,000 MHz: mit Doppler darüber ist es kein Amateurfunkband mehr
            Check("Bandgrenze", SatLink.Refuse(C("FO-29"), 435800000, 0, 20, 5) != null && SatLink.Refuse(C("FO-29"), 435850000, 0, 20, 5) == null);
            Check("ohne Umsetzer", SatLink.Refuse(C("ISS", 1), 437550000, 0, 20, 0) != null);
            foreach (var s in SatelliteList.All) foreach (var c in s.Channels.Where(c => c.Up != null)) Check("Sendeweg " + s.Name, SatLink.Refuse(c, c.Middle, 0, 30, 0) == null);
        }

        /// <summary>Der andere VFO am simulierten Gerät: einrichten, zurückstellen, Fehlerfälle.</summary>
        private static void OtherVfo()
        {
            foreach (var (profile, address) in new[] { (RigProfiles.Ic7110, (byte)0xBA), (RigProfiles.Ic705, (byte)0xA4) })
                foreach (bool b in new[] { false, true })
                {
                    var sim = new SimulatedCivRadio(address, 4, address == 0xBA) { FrequencyHz = 436795000, Mode = CivMode.Fm, Data = false };
                    sim.Other = new SimulatedCivRadio.Vfo { Hz = 7074000, Mode = CivMode.Usb, Data = true, Filter = 2, Tone = 2, ToneHz = Bcd.ToBcd(1230, 3), Shift = 0x11 };
                    sim.OnB = b;
                    string State() => string.Join(" ", sim.FrequencyHz, sim.Mode, sim.Data, sim.OnB, sim.Shift, sim.Other.Hz, sim.Other.Mode, sim.Other.Data, sim.Other.Filter, sim.Other.Tone, Bcd.FromBcd(sim.Other.ToneHz, 0, 3), sim.Other.Shift);
                    string before = State();
                    var bridge = new CivCatBridge(sim, profile);
                    string? Ask(string c) { bridge.Send(c); return bridge.ReadAnswer(0); }
                    string? was = Ask("ZG140670145850000;");
                    string where = profile.Name + (b ? " VFO B" : " VFO A");
                    Check("Sendeweg steht: " + where + " " + State(), was is { Length: > 20 } && sim.Shift == 1 && sim.Other.Hz == 145850000 && sim.Other.Mode == CivMode.Fm && !sim.Other.Data && sim.Other.Tone == 1 && Bcd.FromBcd(sim.Other.ToneHz, 0, 3) == 670 && sim.Other.Shift == 0 && sim.FrequencyHz == 436795000 && sim.OnB == b);
                    Check("Nachführen: " + where, Ask("ZGF145851500;") == "ZGF;" && sim.Other.Hz == 145851500 && Ask("ZGD1;") == "ZGD;" && sim.Other.Data && Ask("ZGT0744;") == "ZGT;" && Bcd.FromBcd(sim.Other.ToneHz, 0, 3) == 744 && sim.OnB == b && sim.FrequencyHz == 436795000);
                    Check("zurück: " + where + "\n" + before + "\n" + State(), Ask("ZG0" + was![3..]) == "ZG0;" && State() == before);
                    sim.NoSplit = true;
                    Check("Split abgelehnt: " + where + " " + State(), Ask("ZG120000145965000;") == "?;" && State() == before);
                    sim.StuckSplit = true;
                    Check("nicht zurückgestellt: " + where, Ask("ZG120000145965000;") is { } half && half.StartsWith("ZG1!", StringComparison.Ordinal) && half[4..] == was[3..]);
                }
            Check("andere Geräte nicht", !RigProfiles.Ic7300.HasSplitVfo && !RigProfiles.Ic910h.HasSplitVfo && !RigProfiles.Ft991a.HasSplitVfo);
            int blocked = TxGuard.BlockedCount;
            foreach (string hex in new[] { "0F01", "0F11", "25010000504501", "2601050001", "25000000504501" })
                Check("gesperrt: " + hex, !TxGuard.AllowCiv(CivFrame.Build(0xBA, CivFrame.Controller, Convert.FromHexString(hex))));
            Check("nie der gewählte VFO", !TxGuard.WithSplitWrite(() => TxGuard.AllowCiv(CivFrame.Build(0xBA, CivFrame.Controller, Convert.FromHexString("25000000504501")))) && TxGuard.BlockedCount > blocked);
        }

        /// <summary>Im Reiter mit simuliertem IC-7110: vorbereiten, senden mit dem Mikrofon am Gerät und am PC, Ende aus allen Gründen. RS-44 läuft schon.</summary>
        private static void Transmit(SatellitePage page, SimulatedCivRadio sim, LiveController live, RigControl rig, List<string> messages, Func<Func<bool>, int, bool> pump)
        {
            string call = TxGuard.Callsign;
            var profile = RigProfiles.Current;
            try
            {
                TxGuard.SetCallsign("DL0TST");
                RigProfiles.Current = RigProfiles.Ic7110;
                page.Visible = true;
                var t = page.Tracker!;
                var d = page.Detail;
                bool Idle() => pump(() => !page.TransmitActive && !live.Transmitting && !rig.LastStatus.Transmitting && d.ArmButton.Enabled, 5000);
                long Want() => SatLink.Transmit(t.Channel, t.AtSatellite, 0, t.Rate(page.Time) ?? 0);
                Check("Frequenz steht", pump(() => Math.Abs(sim.FrequencyHz - t.Wanted(page.Time)) <= 10, 8000));
                sim.SplitHz = 0; // sendet auf dem anderen VFO und meldet es (1C 03)
                (sim.Other.Hz, sim.Other.Mode, sim.Other.Data) = (7074000, CivMode.Usb, true);
                Check("noch nichts eingerichtet", sim.Shift == 0 && !d.Ptt.Visible && d.ArmButton.Visible && d.ArmButton.Enabled);
                d.ArmButton.PerformClick();
                Check("bereit", pump(() => live.SatTx == SatTxState.Ready && d.Ptt.Visible && d.Ptt.Enabled, 8000) && sim.Shift == 1 && sim.Other.Mode == CivMode.Lsb && !sim.Other.Data && Math.Abs(sim.Other.Hz - Want()) <= 10 && !sim.Transmitting);
                page.Clock = page.Time.AddMinutes(1);
                Check("Sendeweg folgt", pump(() => Math.Abs(sim.Other.Hz - Want()) <= 10 && Math.Abs(sim.FrequencyHz - t.Wanted(page.Time)) <= 20, 8000) && !sim.Transmitting);
                d.Ptt.Press();
                Check("sendet: " + sim.KeyedWith + " | " + string.Join(" | ", messages), pump(() => sim.Transmitting, 5000) && sim.KeyedWith == "1 0 " + Want() && MemoryFields.ModeText(rig.LastStatus.Mode) == "USB");
                long rx = sim.FrequencyHz, tx = sim.Other.Hz;
                page.Clock = page.Time.AddSeconds(30);
                Check("beim Senden bleibt alles stehen", !pump(() => sim.FrequencyHz != rx || sim.Other.Hz != tx, 1200) && sim.Transmitting);
                Check("Esc", page.StopTransmission() && pump(() => !sim.Transmitting && !live.Transmitting, 5000));
                Check("nachgeholt", pump(() => sim.Other.Hz != tx && Math.Abs(sim.Other.Hz - Want()) <= 10, 8000));
                // Der Knopf TX oben nimmt denselben Weg, digital geht nicht
                var bar = TxJob.Voice();
                var running = live.TransmitAsync(bar);
                Check("Knopf TX auf dem Sendeweg", pump(() => sim.Transmitting, 5000) && sim.KeyedWith.StartsWith("1 0 1459", StringComparison.Ordinal));
                bar.Release();
                Check("Knopf TX beendet: " + (running.IsCompleted ? running.Result.Error : ""), pump(() => running.IsCompleted, 5000) && running.Result.Error == null);
                sim.KeyedWith = "";
                var digital = live.TransmitAsync(new TxJob { Name = "FT8", LowHz = 1000, HighHz = 1050, Prepare = _ => 1 });
                Check("digital abgelehnt", pump(() => digital.IsCompleted, 5000) && digital.Result.Error != null && sim.KeyedWith == "");
                // Mit dem Mikrofon am PC: nur der Sendeweg geht kurz in den Datenmodus
                var pc = live.TransmitAsync(TxJob.PcVoice());
                Check("DATA MOD auf USB: nicht senden", pump(() => pc.IsCompleted, 5000) && pc.Result.Error != null && sim.KeyedWith == "" && !sim.Other.Data);
                sim.Menus[128] = new byte[] { 0x05 }; // Wi-Fi
                var job = TxJob.PcVoice();
                pc = live.TransmitAsync(job);
                Check("PC-Mikrofon sendet in LSB-D: " + sim.KeyedWith, pump(() => sim.Transmitting || pc.IsCompleted, 5000) && sim.KeyedWith.StartsWith("8 0 1459", StringComparison.Ordinal) && !sim.Data);
                job.Release();
                Check("danach ohne Datenmodus", pump(() => pc.IsCompleted, 5000) && pc.Result.Error == null && !sim.Other.Data);
                // Am Gerät Split ausgeschaltet: nicht senden
                sim.Shift = 0; sim.KeyedWith = "";
                Idle();
                d.Ptt.Press();
                bool told = pump(() => messages.Contains(L.T("Nicht gesendet: Split ist am Gerät nicht mehr eingeschaltet. Bitte „Senden aus“ und dann „Senden vorbereiten“ drücken.")), 5000);
                Check("Split fehlt: " + d.Ptt.Enabled + " " + live.SatTx + " " + live.Transmitting + " " + sim.Shift + " " + sim.KeyedWith + " " + string.Join(" | ", messages.TakeLast(3)), told && sim.KeyedWith == "");
                Check("„Senden aus“ bedienbar", Idle());
                d.ArmButton.PerformClick();
                Check("aus", pump(() => live.SatTx == SatTxState.Off, 8000) && sim.Shift == 0 && sim.Other is { Hz: 7074000, Mode: CivMode.Usb, Data: true } && !sim.OnB);
                // Untergang beim Senden beendet es und stellt alles zurück
                Idle();
                d.ArmButton.PerformClick();
                bool again = pump(() => live.SatTx == SatTxState.Ready && d.Ptt.Enabled, 8000);
                Check("wieder bereit: " + d.ArmButton.Enabled + " " + d.ArmButton.Text + " " + d.Ptt.Enabled + d.Ptt.Visible + " " + live.SatTx + " " + live.Transmitting + " " + rig.LastStatus.Transmitting + " " + string.Join(" | ", messages.TakeLast(3)), again);
                d.Ptt.Press();
                Check("sendet wieder", pump(() => sim.Transmitting, 5000));
                page.Clock = t.Pass.Set.AddSeconds(2);
                Check("Untergang", pump(() => !sim.Transmitting && live.SatTx == SatTxState.Off && page.Tracker == null, 8000) && sim.Shift == 0 && sim.Other.Hz == 7074000);

                // SO-50: FM mit 67 Hz, Umsetzer mit 74,4 Hz einschalten
                page.Press("SO-50");
                t = page.Tracker!;
                page.Clock = t.Pass.Top;
                Check("SO-50 eingestellt", pump(() => Math.Abs(sim.FrequencyHz - t.Wanted(page.Time)) <= 500 && sim.Mode == CivMode.Fm && d.ArmButton.Enabled, 8000));
                d.ArmButton.PerformClick();
                Check("SO-50 bereit", pump(() => live.SatTx == SatTxState.Ready && d.WakeButton.Visible && d.WakeButton.Enabled, 8000));
                sim.KeyedWith = "";
                d.WakeButton.PerformClick();
                Check("Umsetzer einschalten: " + sim.KeyedWith, pump(() => sim.Transmitting, 5000) && sim.KeyedWith.StartsWith("4 744 1458", StringComparison.Ordinal));
                Check("zwei Sekunden", pump(() => !live.Transmitting, 5000) && !sim.Transmitting && Bcd.FromBcd(sim.Other.ToneHz, 0, 3) == 670);
                Idle();
                d.Ptt.Press();
                Check("SO-50 mit 67 Hz: " + sim.KeyedWith, pump(() => sim.KeyedWith.StartsWith("4 670 1458", StringComparison.Ordinal), 5000));
                page.Visible = false;
                Check("anderer Reiter beendet das Senden", pump(() => !sim.Transmitting && !live.Transmitting, 5000));
            }
            finally { TxGuard.SetCallsign(call); RigProfiles.Current = profile; }
        }
    }
}
