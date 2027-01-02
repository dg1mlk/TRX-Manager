// Selbsttest: Relaiskennung in CW (erzeugte Signale), Relaisliste (nachgestellte Antworten, kein Netz), Anzeige im Live-Reiter.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    internal static class RelaySelfTest
    {
        private const int Rate = RelayIdFinder.SampleRate;

        internal static bool Run(TextWriter output)
        {
            string folder = Path.Combine(Path.GetTempPath(), "trx-relais-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                Find();
                Nothing();
                Stream();
                Judge();
                Parse();
                Query().GetAwaiter().GetResult();
                Memory(Path.Combine(folder, "gehoert.txt"));
                Views();
                Recordings(Path.Combine(folder, "ton"));
                if (OperatingSystem.IsWindows()) Panel(folder);
                output.WriteLine("Relaiskennung: Erkennung unter Sprache, Tonspeicher, Urteil, Relaisliste, Aufnahme nach Rufton, Anzeige OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Relaiskennung: FEHLER " + ex); return false; }
            finally { try { Directory.Delete(folder, true); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { } }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        // ------------------------------------------------------------ Erkennung

        /// <summary>Sprachähnlich: Silben aus Obertönen einer schwankenden Grundfrequenz, mit Pausen; Effektivwert 0,1 während der Silben.</summary>
        private static float[] Voice(int length, int seed)
        {
            var r = new Random(seed);
            var x = new float[length];
            for (int at = 0; at < length;)
            {
                int n = (int)(Rate * (.08 + r.NextDouble() * .2));
                double f0 = 95 + r.NextDouble() * 90, slide = (r.NextDouble() - .5) * 60, formant = 400 + r.NextDouble() * 1500, sum = 0;
                var part = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)Rate, phase = 2 * Math.PI * (f0 * t + slide * t * t / 2);
                    for (int h = 2; h < 20; h++) part[i] += Math.Sin(h * phase + h * h) * Math.Exp(-Math.Pow((h * f0 - formant) / 500, 2));
                    part[i] *= Math.Sin(Math.PI * i / n);
                    sum += part[i] * part[i];
                }
                double scale = .1 / Math.Sqrt(sum / n + 1e-9);
                for (int i = 0; i < n && at + i < length; i++) x[at + i] = (float)(part[i] * scale);
                at += n + (int)(Rate * r.NextDouble() * (r.Next(5) == 0 ? .5 : .06));
            }
            return x;
        }

        /// <summary>level: Kennton gegen Sprache in dB. Kennung beginnt bei lead Sekunden.</summary>
        private static float[] Signal(string text, double wpm, double tone, double level, int seed, bool voice, double lead = 7, double tail = 10)
        {
            var cw = CwEncoder.Audio(text, Rate, tone, wpm);
            int start = (int)(lead * Rate), n = start + cw.Length + (int)(tail * Rate);
            var x = voice ? Voice(n, seed) : new float[n];
            var r = new Random(seed);
            double a = .1 * Math.Sqrt(2) * Math.Pow(10, level / 20);
            for (int i = 0; i < cw.Length; i++) x[start + i] += (float)(a * cw[i]);
            for (int i = 0; i < n; i++) x[i] += (float)((r.NextDouble() - .5) * .012);
            return x;
        }

        private static List<RelayIdHit> Search(float[] x, params string[] listed) => RelayIdFinder.Find(x, 0, x.Length / (double)Rate, listed);

        private static void Find()
        {
            foreach (var (text, call, wpm, tone) in new[] { ("DB0ZU", "DB0ZU", 12.0, 700.0), ("DE DB0ISM", "DB0ISM", 20, 1040), ("DM0ULR JO40", "DM0ULR", 30, 612), ("DB0EL", "DB0EL", 25, 1250), ("DB0VTL/R", "DB0VTL", 20, 800), ("DB0TA", "DB0TA", 42, 2000) })
            {
                var clean = Search(Signal(text, wpm, tone, -6, 3, false));
                Check(clean.Count == 1 && clean[0].Call == call && Math.Abs(clean[0].ToneHz - tone) < Math.Max(15, wpm) && Math.Abs(clean[0].Wpm - wpm) < wpm * .06,
                    $"Kennung {text} mit {wpm} WpM: {string.Join(", ", clean.Select(h => $"{h.Call} {h.ToneHz:0} Hz {h.Wpm:0.0}"))}");
                // Unter Sprache geht einzelnes verloren; bei drei Durchgaben muss das Urteil stimmen
                var evidence = new RelayEvidence();
                var said = new List<string>();
                for (int i = 0; i < 3; i++)
                    foreach (var h in Search(Signal(text, wpm, tone, 0, 11 + i, true), call, "DB0XYZ")) { evidence.Add(DateTime.UnixEpoch.AddMinutes(i).AddSeconds(h.Seconds), h); said.Add(h.Call); }
                Check(evidence.Judge([call, "DB0XYZ"]) is { Sure: true } v && v.Call == call, $"Kennung {text} mit {wpm} WpM unter Sprache: {string.Join(", ", said)}");
            }
        }

        private static void Nothing()
        {
            Check(Search(Voice(40 * Rate, 5)).Count == 0, "Kennung in Sprache ohne CW gefunden");
            Check(Search(new float[20 * Rate]).Count == 0, "Kennung in Stille gefunden");
            Check(Search(Signal("CQ CQ TEST 599 OE5XYZ", 18, 800, 0, 2, false)).Count == 0, "Kennung in anderem CW gefunden");
            Check(RelayIdFinder.Readable("DB0ZU") && !RelayIdFinder.Readable("HB9F") && !RelayIdFinder.Readable("DB0ABCD") && !RelayIdFinder.Readable("DB0-Ä"), "Form des Rufzeichens");
        }

        /// <summary>Fortlaufend wie vom Gerät, in Blöcken mit 44,1 kHz: jede Kennung genau einmal, nach dem Verwerfen keine mehr.</summary>
        private static void Stream()
        {
            const int rate = 44100;
            var x = Signal("DB0ZU", 20, 800, -3, 4, false, 2, 9).Concat(Signal("DB0ZU", 20, 800, -3, 5, false, 3, 16)).ToArray();
            var input = new short[(int)(x.Length * (double)rate / Rate)];
            for (int i = 0; i < input.Length; i++)
            {
                double at = i * (double)Rate / rate;
                int k = Math.Min((int)at, x.Length - 2);
                input[i] = (short)(32000 * (x[k] + (at - k) * (x[k + 1] - x[k])));
            }
            var buffer = new RelayAudioBuffer(rate);
            List<double> Feed(int from, int to)
            {
                var times = new List<double>();
                for (int i = from; i < to; i += 1024)
                {
                    buffer.Add(input[i..Math.Min(i + 1024, to)]);
                    if (buffer.Take() is not { } part) continue;
                    foreach (var h in RelayIdFinder.Find(part.Audio, part.From, part.To, [])) { Check(h.Call == "DB0ZU", "Tonspeicher: gelesen " + h.Call); times.Add(i / (double)rate - part.Age + h.Seconds); }
                }
                return times;
            }
            var seen = Feed(0, input.Length);
            Check(seen.Count == 2 && seen[1] - seen[0] is > 10 and < 18, "Tonspeicher: Kennungen bei " + string.Join(", ", seen.Select(s => s.ToString("0.0"))));
            buffer.Clear();
            Feed(0, 7 * rate);
            buffer.Clear();
            Check(Enumerable.Range(0, 30).All(_ => { buffer.Add(new short[rate]); return buffer.Take() is not { } part || part.Audio.All(v => v == 0); }), "Tonspeicher: nach dem Verwerfen ist noch Ton da");
        }

        private static RelayIdHit Hit(string call, params (string, double)[] others) => new(call, 0, 800, 20, .8, [(call, 5.0), .. others]);

        private static void Judge()
        {
            var t = new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc);
            var e = new RelayEvidence();
            string[] list = ["DB0ZU", "DB0TA"];
            Check(e.Judge(list) == null, "Urteil ohne Kennung");
            e.Add(t, Hit("DB0ZU"));
            Check(e.Judge(list) is { Call: "DB0ZU", Sure: true, Listed: true, Count: 1 }, "Relais der Liste ist nach einer Durchgabe nicht sicher");
            Check(e.Judge([]) is { Call: "DB0ZU", Sure: false }, "Ohne Liste ist eine Durchgabe schon sicher");
            e.Add(t.AddSeconds(1), Hit("DB0ZU"));
            Check(e.Judge([])!.Count == 1, "Dieselbe Durchgabe zählt doppelt");
            e.Add(t.AddMinutes(5), Hit("DB0ZU"));
            Check(e.Judge([]) is { Sure: true, Count: 2, Listed: false }, "Ohne Liste sind zwei gleiche Durchgaben nicht sicher");
            e.Clear();
            for (int i = 1; i <= 3; i++)
            {
                e.Add(t.AddMinutes(i), Hit("DK0ZU", ("DB0ZU", 4.6)));
                Check(e.Judge(list) is { Call: "DB0ZU" } v && v.Sure == (i == 3), "Nur ungefähr passendes Relais, Durchgabe " + i);
            }
            e.Clear();
            e.Add(t, Hit("DB0XYZ", ("DB0ZU", 2)));
            Check(e.Judge(list) is { Call: "DB0XYZ", Sure: false, Listed: false }, "Fremde Kennung wurde auf die Liste gebogen");
        }

        // ------------------------------------------------------------ Relaisliste

        private static string Json(int pages, params string[] relays) => "{\"meta\":{\"api_version\":1},\"treffer\":" + relays.Length + ",\"seiten\":" + pages + ",\"relais\":[" + string.Join(',', relays) + "]}";
        private static string Entry(string call, string place, string position, double output = 145.725, string mode = "FM", string status = "aktuell_dokumentiert") =>
            FormattableString.Invariant($"{{\"rufzeichen\":\"{call}\",\"ort\":\"{place}, Turm\",\"ort_kurz\":\"{place}\",{position},\"status\":\"{status}\",\"kanaele\":[{{\"ausgabe_mhz\":{output},\"eingabe_mhz\":145.125,\"betriebsarten\":[\"{mode}\"],\"ausser_betrieb\":false}}]}}");
        private const string Nowhere = "\"lat\":null,\"lon\":null", Munich = "\"lat\":48.1,\"lon\":11.5";

        private static void Parse()
        {
            var found = RelayDirectory.Parse(Json(1, Entry("DB0ZU", "Zugspitze", Nowhere), Entry("DB0AAA", "München", Munich), Entry("DB0IN", "Eingabe", Nowhere, 145.125),
                Entry("DB0DMR", "Digital", Nowhere, mode: "DMR"), Entry("DB0AUS", "Aus", Nowhere, status: "ausser_betrieb"), Entry("DB0<b>", "Falsch", Nowhere)), 145.725, out int pages);
            Check(pages == 1 && found.Count == 2 && found[0] == new Relay("DB0ZU", "Zugspitze", null, null) && found[1] == new Relay("DB0AAA", "München", 48.1, 11.5), "Relaisliste gelesen: " + string.Join(", ", found));
            foreach (string bad in new[] { "", "[]", "{}", "{\"relais\":5}", "<html>" })
            {
                bool refused = false;
                try { RelayDirectory.Parse(bad, 145.725, out _); } catch (FormatException) { refused = true; }
                Check(refused, "Unbrauchbare Antwort angenommen: " + bad);
            }
        }

        private sealed class Service : HttpMessageHandler
        {
            public readonly List<HttpRequestMessage> Asked = [];
            public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Asked.Add(request); return Task.FromResult(Answer(request)); }
        }

        private static async Task Query()
        {
            var t = new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc);
            const long hz = 145725000;
            var service = new Service();
            var list = new RelayDirectory(service);
            Check(await list.Load(hz, t) && list.On(hz, t) == null && list.Failed(hz, t), "Fehler der Abfrage nicht gemeldet");
            Check(!await list.Load(hz, t.AddMinutes(1)) && service.Asked.Count == 1, "Nach einem Fehler sofort neu gefragt");
            t = t.AddMinutes(6);
            service.Answer = r => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(r.RequestUri!.Query.Contains("seite=2&") || r.RequestUri.Query.EndsWith("&seite=2") ? Json(2, Entry("DB0BBB", "Zwei", Nowhere)) : Json(2, Entry("DB0ZU", "Zugspitze", Nowhere))),
                Headers = { ETag = new EntityTagHeaderValue("\"x1\"") }
            };
            Check(await list.Load(hz, t) && list.On(hz + 200, t) is { Count: 2 } && !list.Failed(hz, t), "Relaisliste mit zwei Seiten");
            string query = service.Asked[1].RequestUri!.ToString();
            Check(query == RelayDirectory.Address + "?frequenz=145.725&toleranz_khz=3&betriebsart=FM&pro_seite=50", "Abfrage überträgt mehr als die Frequenz: " + query);
            int before = service.Asked.Count;
            Check(!await list.Load(hz, t.AddMinutes(50)) && service.Asked.Count == before, "Vor Ablauf einer Stunde neu gefragt");
            t = t.AddMinutes(61);
            Check(list.On(hz, t) == null, "Relaisliste gilt länger als eine Stunde");
            service.Answer = r => new HttpResponseMessage(r.Headers.IfNoneMatch.Count == 1 ? HttpStatusCode.NotModified : HttpStatusCode.InternalServerError);
            Check(await list.Load(hz, t) && list.On(hz, t) is { Count: 2 }, "Unveränderte Relaisliste nicht übernommen");
        }

        private static void Memory(string file)
        {
            var heard = new HeardRelays(file);
            Check(heard.On(145725000) == null, "Gehörte Relais ohne Datei");
            heard.Remember(145725000, new Relay("DB0ZU", "Zug;spitze", 47.4, 10.98), new DateTime(2027, 1, 1));
            heard.Remember(438800000, new Relay("DB0TA", "", null, null), new DateTime(2027, 1, 1));
            heard.Remember(145725000, new Relay("DB0ZU", "Zug;spitze", 47.4, 10.98), new DateTime(2027, 1, 2));
            Check(File.ReadAllLines(file).Length == 2 && new HeardRelays(file).On(145725500) is { } z && z.Relay == new Relay("DB0ZU", "Zug,spitze", 47.4, 10.98) && z.Day.Day == 2, "Gehörtes Relais nicht gemerkt");
            Check(heard.On(145750000) == null, "Gehörtes Relais auf falscher Frequenz");
        }

        // ------------------------------------------------------------ Anzeige

        private static void Views()
        {
            var t = DateTime.UtcNow;
            Relay zu = new("DB0ZU", "Zugspitze", null, null), aa = new("DB0AAA", "München", null, null);
            Check(RelayView.Of(null, null, false, null, true) == null && RelayView.Of(null, [], false, null, true) == null, "Anzeige ohne Relais nicht leer");
            Check(RelayView.Of(null, [zu], false, null, true) is { Kind: RelayView.Sign.Expected, Call: "DB0ZU", FromList: true }, "Vermutetes Relais");
            Check(RelayView.Of(null, [zu, aa], false, null, true) is { Kind: RelayView.Sign.Note, Call: "" }, "Mehrere Relais ohne Standort: eines geraten");
            Check(RelayView.Of(null, null, true, null, true) is { Kind: RelayView.Sign.Note }, "Liste nicht erreichbar");
            Check(RelayView.Of(null, [zu], false, (aa, t), true) is { Kind: RelayView.Sign.Expected, Call: "DB0AAA" }, "Früher gehörtes Relais geht nicht vor");
            Check(RelayView.Of(new("DB0ZU", true, true, 2, t), [zu, aa], false, (aa, t), true) is { Kind: RelayView.Sign.Heard, Call: "DB0ZU", Place: "Zugspitze" }, "Gehörtes Relais");
            Check(RelayView.Of(new("DB0ZV", false, false, 1, t), [zu], false, null, true) is { Kind: RelayView.Sign.Unsure, Call: "DB0ZV?", FromList: false }, "Unsichere Kennung");
            Check(RelayView.Compass(0) == "N" && RelayView.Compass(359) == "N" && RelayView.Compass(207).StartsWith("SS"), "Himmelsrichtung");
            Check(RelayPanel.RelayBand(145725000) && RelayPanel.RelayBand(438800000) && !RelayPanel.RelayBand(14200000) && !RelayPanel.RelayBand(100000000), "Relaisbänder");
        }

        private static void Recordings(string folder)
        {
            string other = Path.Combine(folder, "eigene.wav");
            Directory.CreateDirectory(folder);
            File.WriteAllText(other, "");
            for (int i = 0; i < RelayRecordings.Keep + 2; i++)
            {
                var r = new RelayRecording(new DateTime(2027, 1, 2, 10, i, 0));
                r.Add([1, -2, .. new short[Rate]], Rate);
                r.Add(new short[100], 48000);                  // andere Abtastrate: gehört nicht dazu
                Check(RelayRecordings.Save(folder, r, 145612500, "Notiz " + i) != null, "Aufnahme nicht gespeichert");
            }
            var files = RelayRecordings.Files(folder);
            Check(files.Count == RelayRecordings.Keep && files[0].EndsWith("Rufton_2027-01-02_10-02-00_145612.5kHz.wav", StringComparison.Ordinal) && File.Exists(other)
                && Directory.GetFiles(folder).Length == 2 * RelayRecordings.Keep + 1, "Es bleiben nicht genau die letzten Aufnahmen: " + files.Count);
            byte[] wave = File.ReadAllBytes(files[0]);
            Check(wave.Length == 44 + 2 * (Rate + 2) && BitConverter.ToInt32(wave, 24) == Rate && BitConverter.ToInt16(wave, 46) == -2, "WAV falsch");
            var full = new RelayRecording(DateTime.Now);
            full.Add(new short[Rate * 2], Rate);
            Check(RelayRecordings.Save(Path.Combine(other, "x"), full, 145612500, "") == null, "Gesperrter Ordner");
            Check(RelayRecordings.Save(folder, new RelayRecording(DateTime.Now), 145612500, "") == null, "Leere Aufnahme gespeichert");
        }

        private static void Panel(string folder)
        {
            var service = new Service();
            string setting = Path.Combine(folder, "schalter.txt");
            using var panel = new RelayPanel(new RelayDirectory(service), Path.Combine(folder, "anzeige.txt"), setting, Path.Combine(folder, "rufton"));
            new HeardRelays(Path.Combine(folder, "anzeige.txt")).Remember(145725000, new Relay("DB0ZU", "Zugspitze", null, null), DateTime.Today);
            RadioStatus On(long hz, char mode) => new() { Valid = true, FrequencyHz = hz, Mode = mode };
            panel.ShowStatus(On(145725000, '4'));
            Check(panel.View is { Call: "DB0ZU", Kind: RelayView.Sign.Expected }, "Anzeige: früher gehörtes Relais fehlt");
            // Rufton: FM-D, dann Senden auf der Eingabe, dann zurück. Die Anzeige bleibt, die Aufnahme läuft durch.
            int changed = 0;
            panel.Changed += () => changed++;
            panel.RepeaterCall(true, false);
            panel.RepeaterCall(false, true);
            Check(panel.Recording == null, "Aufnahme ist ab Werk eingeschaltet");
            panel.SetRecord(true);
            panel.RepeaterCall(true, false);
            var recording = panel.Recording;
            panel.ShowStatus(On(145725000, 'A'));
            panel.ShowStatus(new() { Valid = true, FrequencyHz = 145125000, Mode = 'A', Transmitting = true });
            panel.ShowStatus(On(145125000, 'A'));
            panel.ShowStatus(On(145725000, 'A'));
            panel.RepeaterCall(false, true);
            panel.ShowStatus(On(145725000, '4'));
            Check(recording != null && panel.Recording == recording && changed == 0 && panel.View is { Call: "DB0ZU" }, "Rufton unterbricht das Mithören");
            recording!.Add(new short[20000], Rate);
            panel.ShowStatus(On(145600000, '4'));
            Check(panel.Recording == null, "Aufnahme läuft nach dem Frequenzwechsel weiter");
            string ton = Path.Combine(folder, "rufton");
            Check(SpinWait.SpinUntil(() => RelayRecordings.Files(ton).Count == 1 && File.Exists(Path.ChangeExtension(RelayRecordings.Files(ton)[0], ".txt")), 5000)
                && RelayRecordings.Files(ton)[0].EndsWith("_145725kHz.wav", StringComparison.Ordinal), "Aufnahme nach Rufton fehlt");
            panel.RepeaterCall(true, false);
            panel.RepeaterCall(false, false);
            Check(panel.Recording == null, "Aufnahme, obwohl nicht gesendet wurde");
            using (var again = new RelayPanel(new RelayDirectory(service), Path.Combine(folder, "anzeige.txt"), setting, ton))
            {
                again.ShowStatus(On(145725000, '4'));
                again.RepeaterCall(true, false);
                Check(again.Recording != null, "Schalter für die Aufnahme nicht gemerkt");
                again.SetRecord(false);
                Check(again.Recording == null && RelayRecordings.Files(ton).Count == 1, "Ausschalten beendet die Aufnahme nicht oder löscht vorhandene");
                again.RepeaterCall(true, false);
                Check(again.Recording == null && again.View != null, "Aufnahme trotz Schalter aus");
            }
            panel.ShowStatus(On(145725000, '2'));
            Check(panel.View == null, "Anzeige bleibt in SSB stehen");
            panel.ShowStatus(On(145725000, 'B'));
            panel.SetOn(false);
            Check(panel.View is { Kind: RelayView.Sign.Note, Call: "" }, "Anzeige: ausgeschaltet");
            using (var again = new RelayPanel(new RelayDirectory(service), Path.Combine(folder, "anzeige.txt"), setting)) { again.ShowStatus(On(145725000, '4')); Check(again.View is { Call: "" }, "Schalter nicht gemerkt"); }
            panel.SetOn(true);
            Check(panel.View is { Call: "DB0ZU" }, "Anzeige: wieder eingeschaltet");
            panel.Real = () => false;
            panel.ShowStatus(On(145725000, '4'));
            Check(panel.View == null, "Anzeige in der Simulation");
            Check(service.Asked.Count == 0, "Selbsttest fragt das Netz");
            using var tuning = new TuningPanel(new RigControl(() => null)) { Width = 1169 };
            tuning.CreateControl();
            int height = tuning.Height;
            tuning.Relay.Show(new RelayView(RelayView.Sign.Heard, "DB0ZU", "Zugspitze"));
            Check(tuning.Height == height && tuning.Relay.Width >= RelayPanel.MinWidth, "Breites Fenster: Relais nicht in der Zeile, Höhe " + height + " → " + tuning.Height);
            // Ob die Bedienzeile selbst schon umbricht, hängt von Schrift und Skalierung ab: Höhe mit und ohne Relais bei gleicher Breite vergleichen
            tuning.Width = 780;
            int shown = tuning.Height;
            bool below = tuning.Relay.Parent is { Visible: true } row && row.Top >= RelayPanel.RowHeight && tuning.Relay.Width == row.ClientSize.Width;
            tuning.Relay.Show((RelayView?)null);
            Check(below && shown == tuning.Height + RelayPanel.RowHeight, "Schmales Fenster: Relais nicht darunter, Höhe " + tuning.Height + " → " + shown);
            tuning.Width = 1169;
            Check(tuning.Height == height, "Zeile für das Relais bleibt stehen");
        }
    }
}
