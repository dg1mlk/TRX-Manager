// Selbsttest: Sprachprozessor (Befehle, Betriebsarten) und die Tasten mit Pfeil in der Leiste oben. Nur simulierte Geräte.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    internal static class ProcessorSelfTest
    {
        internal static bool Run(TextWriter output)
        {
            var rig = RigProfiles.Current;
            var controller = LiveFuncStrip.Controller;
            string call = TxGuard.Callsign;
            var (chosen, on, level) = (VoiceProcessor.Chosen, VoiceProcessor.On, VoiceProcessor.Level);
            try
            {
                Commands();
                Modes();
                (VoiceProcessor.Chosen, VoiceProcessor.On, VoiceProcessor.Level) = (false, false, 5);
                Compressor(output);
                TxGuard.SetCallsign("DL0TST");
                OnlySpeech();
                Remembered();
                if (OperatingSystem.IsWindows()) Bar();
                output.WriteLine("Sprachprozessor: Befehle, Betriebsarten, Taste mit Pfeil OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Sprachprozessor: FEHLER " + ex); return false; }
            finally { TxGuard.SetCallsign(call); RigProfiles.Current = rig; LiveFuncStrip.Controller = controller; (VoiceProcessor.Chosen, VoiceProcessor.On, VoiceProcessor.Level) = (chosen, on, level); }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        private static void Commands()
        {
            var level = RigProfiles.Ic7110.LiveFuncs.First(f => f.Key == "PROCL");
            Check(level.Display("000") == "0" && level.Display("128") == "5" && level.Display("255") == "10" && level.Next(128, 1) is var six && level.Display(six.ToString()) == "6", "IC-7110: COMP 0 bis 10");

            var icom = new SimulatedCivRadio(RigProfiles.Ic7110.Address, 4, true);
            using (var r = new Ft991a(new CivCatBridge(icom, RigProfiles.Ic7110), s => { }, RigProfiles.Ic7110))
            {
                r.SendCommand("PR01;"); r.SendCommand("PL255;");
                Check(icom.Written.Contains("16 44 01") && icom.Written.Contains("14 0E 02 55") && r.QueryFast("PR0;", "PR0") == "PR01;" && r.QueryFast("PL;", "PL") == "PL255;", "IC-7110: 16 44 und 14 0E");
            }
            // TS-590S: nur der Eingangspegel ändert sich, der Ausgangspegel bleibt
            var kenwood = new SimulatedKenwoodRadio();
            using (var r = new Ft991a(new KenwoodCatBridge(kenwood, RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s))
            {
                Check(r.QueryFast("PL;", "PL") == "PL050;", "TS-590S: Pegel lesen");
                r.SendCommand("PR01;"); r.SendCommand("PL080;");
                Check(kenwood.Written.Contains("PR1") && kenwood.Written.Contains("PL080070") && r.QueryFast("PL;", "PL") == "PL080;", "TS-590S: PR und PL");
            }
        }

        private static void Modes()
        {
            RigProfile icom = RigProfiles.Ic7110, yaesu = RigProfiles.Ft991a, kenwood = RigProfiles.Ts590s;
            foreach (var rig in new[] { icom, yaesu, kenwood, RigProfiles.Ic910h })
                Check(rig.ShowsProcessor('1', false) && rig.ShowsProcessor('2', false) && !rig.ShowsProcessor('3', true) && !rig.ShowsProcessor('C', false) && !rig.ShowsProcessor('0', true), rig.Name + ": nur in SSB");
            Check(!icom.ShowsProcessor('C', true) && yaesu.ShowsProcessor('C', true) && kenwood.ShowsProcessor('C', true), "Im Datenmodus nur, wenn er dort an sein kann und an ist");
            Check(kenwood.ShowsProcessor('4', false) && kenwood.ShowsProcessor('5', false) && !icom.ShowsProcessor('4', true), "FM und AM nur beim TS-590S");
        }

        // ------------------------------------------------------------ Mikrofon am PC

        private static double Db(double v) => 20 * Math.Log10(Math.Max(v, 0.1) / 32768);
        private static double Power(IEnumerable<short> x) => Db(Math.Sqrt(x.Average(v => (double)v * v)));
        private static double Peak(IEnumerable<short> x) => Db(x.Max(v => Math.Abs((int)v)));

        /// <summary>Wie beim Senden in Blöcken von 20 ms.</summary>
        private static List<short> Compress(IReadOnlyList<short> x, int level)
        {
            var c = new SpeechCompressor(48000);
            var all = new List<short>();
            for (int i = 0; i < x.Count; i += 960) { int from = all.Count; all.AddRange(x.Skip(i).Take(960)); c.Process(all, from, level); }
            return all;
        }

        /// <summary>Künstliche Sprache: Silben aus 130 Hz mit Obertönen, verschieden laut (bis 14 dB Unterschied), dazwischen Atempausen; darunter Rauschen mit −55 dBFS.</summary>
        private static short[] Speech(double peakDb)
        {
            var random = new Random(1);
            double[] loud = [1, 0.35, 0.2, 0.5];
            double top = Math.Pow(10, peakDb / 20) * 32768, noise = Math.Pow(10, -55 / 20.0) * 32768;
            return Enumerable.Range(0, 48000 * 8).Select(i =>
            {
                double t = i / 48000.0, beat = t % 0.25 / 0.25, word = t % 2;
                double shape = word < 1.5 && beat < 0.8 ? Math.Pow(Math.Sin(Math.PI * beat / 0.8), 2) * loud[(int)(t / 0.25) % 4] : 0;
                double voice = 0;
                for (int k = 1; k <= 16; k++) voice += Math.Cos(2 * Math.PI * 130 * k * t) / k;
                return (short)Math.Round(top * shape * voice / 3.38 + noise * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
            }).ToArray();
        }

        private static IEnumerable<short> Pauses(IReadOnlyList<short> x) => Enumerable.Range(0, x.Count).Where(i => i > 48000 * 2 && i / 48000.0 % 2 is > 1.7 and < 1.95).Select(i => x[i]);

        private static void Compressor(TextWriter output)
        {
            var speech = Speech(-3);
            var plain = Compress(speech, 0);
            Check(plain.Skip(240).SequenceEqual(speech.Take(speech.Length - 240)), "Stufe 0 ändert den Ton");
            double before = Power(plain.Skip(96000)), last = before;
            foreach (int level in new[] { 2, 5, 10 })
            {
                var x = Compress(speech, level);
                double now = Power(x.Skip(96000)), pause = Power(Pauses(x)) - Power(Pauses(plain));
                Check(now > last + 0.5 && Peak(x) < -2.9, $"Stufe {level}: {now - before:0.0} dB mehr Leistung, Spitze {Peak(x):0.0} dBFS");
                Check(Math.Abs(pause) < 1, $"Stufe {level}: Grundrauschen in der Pause um {pause:0.0} dB verändert");
                last = now;
            }
            output.WriteLine($"Sprachprozessor im Programm: Stufe 10 bringt {last - before:0.0} dB mehr mittlere Leistung bei gleicher Spitze");
            Check(last - before is > 3 and < 12, $"Stufe 10: {last - before:0.0} dB");

            // leises Headset: deutlich lauter, das Rauschen nicht
            var quiet = Speech(-18);
            var raised = Compress(quiet, 10);
            Check(Power(raised.Skip(96000)) - Power(quiet.Skip(96000)) > 6 && Math.Abs(Power(Pauses(raised)) - Power(Pauses(quiet))) < 1, "leises Mikrofon: nicht angehoben oder Rauschen angehoben");
            // gleichmäßiges Rauschen allein bleibt, wie es ist
            var hum = Speech(-200);
            Check(Math.Abs(Power(Compress(hum, 10).Skip(48000)) - Power(hum.Skip(48000))) < 0.5, "Rauschen allein angehoben");

            foreach (double db in new[] { -3.0, -12.0 })
            {
                var tone = Compress(Enumerable.Range(0, 96000).Select(i => (short)Math.Round(Math.Pow(10, db / 20) * 32767 * Math.Sin(2 * Math.PI * 1000 * i / 48000))).ToArray(), 10).Skip(48000).Select(v => (double)v).ToArray();
                double s = tone.Select((v, i) => v * Math.Sin(2 * Math.PI * 1000 * i / 48000)).Sum(), c = tone.Select((v, i) => v * Math.Cos(2 * Math.PI * 1000 * i / 48000)).Sum();
                double whole = tone.Sum(v => v * v), rest = whole - 2 * (s * s + c * c) / tone.Length;
                Check(rest < whole * 1e-4, $"1 kHz mit {db} dBFS: Klirrfaktor {100 * Math.Sqrt(Math.Max(0, rest) / whole):0.0} %");
            }
        }

        /// <summary>Verdichtet wird nur PTT in SSB: nicht in FM, nicht beim Rufton.</summary>
        private static void OnlySpeech()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            (VoiceProcessor.On, VoiceProcessor.Level) = (true, 10);
            foreach (var (mode, hz, ssb) in new[] { (CivMode.Usb, 14200000L, true), (CivMode.Lsb, 7100000L, true), (CivMode.Fm, 145500000L, false) })
            {
                var sim = new SimulatedCivRadio(RigProfiles.Ic7110.Address, 4, true) { Mode = mode, Data = false, FrequencyHz = hz };
                sim.Menus[128][0] = 5; // DATA MOD = Wi-Fi
                bool up = false;
                var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
                live.StatusChanged += _ => up = true;
                live.Start();
                try
                {
                    Check(SpinWait.SpinUntil(() => up, 8000), "Live-Betrieb");
                    var sent = new List<short>();
                    var voice = new VoiceTransmitter(live.TransmitAsync, () => block => sent.AddRange(block));
                    var sending = voice.SendAsync();
                    Check(SpinWait.SpinUntil(() => voice.Keyed, 5000) && voice.Compressing == (ssb ? 10 : 0), $"PTT tastet nicht oder Anzeige falsch: {mode:X2} {voice.Keyed} " + voice.Compressing + " " + (sending.IsCompleted ? sending.Result.Error : ""));
                    var tone = Enumerable.Range(0, 24000).Select(i => (short)Math.Round(8000 * Math.Sin(2 * Math.PI * 1000 * i / 48000))).ToArray();
                    voice.Feed(tone, 48000);
                    Check(ssb ? sent.Skip(12000).Max(v => (int)v) > 15000 : sent.SequenceEqual(tone), $"Betriebsart {mode:X2}: {(ssb ? "nicht verdichtet" : "Ton verändert")}");
                    voice.Finish();
                    Check(sending.Wait(5000) && sending.Result.Error == null && !sim.Written.ToArray().Any(w => w.StartsWith("16 44", StringComparison.Ordinal) && w.Length > 5 || w.StartsWith("14 0E ", StringComparison.Ordinal)), "PTT: Kompressor am Gerät verstellt oder Fehler");
                }
                finally { live.Stop(); }
            }
            Check(!TxJob.RepeaterCall().Ssb && !new TxJob().Ssb, "Rufton oder digital verdichtet");
            (VoiceProcessor.On, VoiceProcessor.Level) = (false, 5);
        }

        private static void Remembered()
        {
            string file = Path.Combine(Path.GetTempPath(), "trx-ton-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllLines(file, ["", "70", "Headset", "90"]); // bis 0.26
                var a = new LiveAudioSettings(file);
                a.Load();
                Check(a is { Processor: false, ProcessorLevel: 5, Microphone: "Headset", Gain: 90 }, "ab Werk nicht aus oder alte Datei nicht gelesen");
                (a.Processor, a.ProcessorLevel) = (true, 8);
                a.Save();
                var b = new LiveAudioSettings(file);
                b.Load();
                Check(b is { Processor: true, ProcessorLevel: 8, Microphone: "Headset", Gain: 90, Volume: 70 }, "Stufe nicht gemerkt");
            }
            finally { File.Delete(file); }
        }

        /// <summary>Mikrofon am PC gewählt: Die Taste gilt dem Programm und sagt das, der Pfeil zeigt beide Zeilen.</summary>
        private static void ForPc(Form form, ReceiverBar bar, LiveFuncStrip strip, SplitButton button)
        {
            int width = button.Width;
            string device = button.Text;
            var kind = button.Kind;
            VoiceProcessor.Chosen = true;
            Check(button.Text == "COMP PC 5" && button.Kind == ButtonKind.Normal && button.Width == width, "COMP PC: " + button.Text);
            Check(TextRenderer.MeasureText("COMP PC 10", button.Font).Width <= button.Width - SplitButton.ArrowWidth, "COMP PC 10 passt nicht in die Taste");
            button.Press(5, 5);
            Check(VoiceProcessor.On && button.Kind == ButtonKind.Primary, "COMP PC: Klick schaltet nicht ein");
            button.Press(width - 5, width - 5);
            var popup = strip.Popup;
            Check(popup is { PcKey: not null, RadioKey: not null, PcSlider: not null } && form.ClientRectangle.Contains(popup.Bounds) && popup.Controls.Cast<Control>().All(c => popup.ClientRectangle.Contains(c.Bounds)), "COMP PC: zwei Zeilen fehlen oder ragen heraus");
            popup!.PcSlider!.StepKey(1);
            Check(VoiceProcessor.Level == 6 && button.Text == "COMP PC 6" && popup.PcKey!.Kind == ButtonKind.Primary, "COMP PC: Regler wirkt nicht");
            VoiceProcessor.Chosen = false; // Mikrofon abgewählt
            Check(strip.Popup == null && button.Text == device && button.Kind == kind, "zurück zum Gerät: " + button.Text);
            (VoiceProcessor.On, VoiceProcessor.Level) = (false, 5);
        }

        private static void Bar()
        {
            foreach (var rig in RigProfiles.All)
            {
                RigProfiles.Current = rig;
                using var form = new Form { Font = new System.Drawing.Font("Segoe UI", 9.5f), ClientSize = new System.Drawing.Size(1480, 300) };
                using var bar = new ReceiverBar();
                form.Controls.Add(bar);
                form.CreateControl();
                bar.Demo();
                form.PerformLayout();
                var strips = bar.Controls.OfType<LiveFuncStrip>().ToArray();
                var button = strips[1].ControlsOf("PROC").OfType<SplitButton>().SingleOrDefault();
                Check((button != null) == rig.CanTransmit, rig.Name + ": Taste für den Sprachprozessor");
                var noise = strips[0].ControlsOf("NB").Single();
                Check(noise is SplitButton == rig.LiveFuncs.Any(f => f.Key == "NBL"), rig.Name + ": NB mit Pfeil nur, wenn es eine Stufe gibt");
                if (button == null) continue;

                int before = strips[1].Width;
                bar.SetMode('3', false); form.PerformLayout();
                Check(strips[1].Width == before && !bar.ShowsProcessor, rig.Name + ": in CW sichtbar");
                bar.SetMode('2', false); form.PerformLayout();
                Check(bar.ShowsProcessor && button.Right <= strips[1].Width && bar.Height < 50, rig.Name + ": in USB nicht da oder nicht in einer Zeile");
                bar.SetMode('C', true);
                Check(bar.ShowsProcessor, rig.Name + ": Leiste springt beim Senden");

                // Pfeil und Abrutschen schalten nichts, nur ein ganzer Klick links
                int toggled = 0, opened = 0;
                button.Click += (s, e) => toggled++;
                button.ArrowClick += () => opened++;
                int left = 5, arrow = button.Width - 5;
                button.Press(arrow, arrow);
                Check(toggled == 0 && opened == 1 && strips[1].Popup != null, rig.Name + ": Pfeil öffnet nicht oder schaltet um");
                Check(form.ClientRectangle.Contains(strips[1].Popup!.Bounds), rig.Name + ": Regler ragt aus dem Fenster");
                var sent = 0;
                strips[1].Popup!.Slider.Changing += _ => sent++;
                strips[1].Popup!.Slider.StepKey(1);
                var func = rig.LiveFuncs.First(f => f.Key == "PROCL");
                string next = func.Display(func.Next(int.Parse(func.SimDefault), 1).ToString());
                Check(sent == 1 && button.Text == rig.LiveFuncs.First(f => f.Key == "PROC").Label + " " + next, rig.Name + ": Taste zeigt den neuen Pegel nicht: " + button.Text);
                button.Press(arrow, left); button.Press(left, arrow);
                Check(toggled == 0 && opened == 1, rig.Name + ": über die Grenze gerutscht");
                button.Press(arrow, arrow);
                Check(strips[1].Popup == null && opened == 2, rig.Name + ": zweiter Klick schließt nicht");
                button.Press(left, left);
                Check(toggled == 1 && strips[1].Popup == null, rig.Name + ": Klick links schaltet nicht");

                if (LiveAudioPanel.Fits(rig)) ForPc(form, bar, strips[1], button);
                button.Press(arrow, arrow);
                bar.SetMode('3', false);
                Check(!bar.ShowsProcessor && strips[1].Popup == null, rig.Name + ": Regler bleibt in CW offen");
            }
        }
    }
}
