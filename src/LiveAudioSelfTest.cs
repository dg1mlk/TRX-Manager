// Selbsttest: Referenz-Automatik des Band-Scopes, Ton am PC und PTT im Live-Reiter. Nur simulierte Geräte, nichts geht auf Sendung.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    internal static class LiveAudioSelfTest
    {
        internal static bool Run(TextWriter output)
        {
            string call = TxGuard.Callsign;
            var rig = RigProfiles.Current;
            bool network = IcomNetAudio.Selected;
            var controller = LiveFuncStrip.Controller;
            try
            {
                Reference();
                Store();
                Rate();
                Gain();
                TxGuard.SetCallsign("");
                Locked();
                TxGuard.SetCallsign("DL0TST");
                Plans();
                Speak();
                Ends();
                Burst();
                DtmfTones();
                DtmfStore();
                Repeater();
                Meters();
                Tones();
                if (OperatingSystem.IsWindows()) 
                {
                    ScopePanel();
                    AudioPanel();
                    output.WriteLine("DTMF, Wechsel zwischen Haupt- und kleinem Fenster: " + (DtmfKeypad() ? "geprüft" : "übersprungen, Windows aktiviert hier kein Fenster (Bildschirm gesperrt?)"));
                    OnHiddenDesktop(AudioPanel);
                    bool activated = false;
                    OnHiddenDesktop(() => activated = DtmfKeypad());
                    output.WriteLine("DTMF und PTT auf unsichtbarem Desktop (wie gesperrt): geprüft, " + (activated ? "Fenster ließen sich dort aktivieren" : "kein Fenster aktiv"));
                    NothingCut();
                }
                output.WriteLine("Live-Reiter: Referenz-Automatik, Ton am PC, PTT (Datenmodus, Nachlauf, Abbruch, Sperren), Rufton, CTCSS, DTMF OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Live-Reiter Ton/Referenz: FEHLER " + ex); return false; }
            finally
            {
                TxGuard.SetCallsign(call);
                RigProfiles.Current = rig;
                IcomNetAudio.Selected = network;
                LiveFuncStrip.Controller = controller;
            }
        }

        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        // ------------------------------------------------------------ Referenz

        /// <summary>Zeile wie vom Gerät: Rauschen bei noise (kann unter 0 liegen), dazu Signale; REF hebt alles an, unter 0 und über 160 ist abgeschnitten.</summary>
        private static ScopeLine Line(Random random, double noise, int halfDb, double perHalfDb, double signals = 0.1, long low = 14150000)
        {
            var data = new byte[475];
            for (int i = 0; i < data.Length; i++)
                data[i] = (byte)Math.Clamp(noise + halfDb * perHalfDb + random.NextDouble() * 10 - 5 + (i % 100 < signals * 100 ? 70 : 0), 0, 160);
            return new ScopeLine { LowHz = low, HighHz = low + 100000, Data = data };
        }

        private static void Reference()
        {
            foreach (double scale in new[] { 0.6, 1.0, 2.0 }) // wie viele Punkte ein halbes dB hoch ist, ist nicht bekannt
                foreach (double noise in new[] { -15.0, 5, 24, 60 })
                {
                    var auto = new ScopeReference();
                    var random = new Random(5);
                    int value = 0, steps = 0;
                    double last = 0;
                    for (double t = 0; t < 60; t += 0.05)
                        if (auto.Next(Line(random, noise, value, scale), value, t) is { } next) { value = next; steps++; last = t; }
                    double at = noise + value * scale;
                    bool limit = value is ScopeReference.Min or ScopeReference.Max;
                    Check(limit || at is > ScopeReference.Low - 3 and < ScopeReference.High + 6, $"Referenz: Rauschen {noise}, Maßstab {scale}: liegt bei {at:0}");
                    Check(last < 40 && steps < 15, $"Referenz pendelt: Rauschen {noise}, Maßstab {scale}: {steps} Schritte, zuletzt bei {last:0} s");
                }
            Check(ScopeReference.Floor(Line(new Random(1), 24, 0, 1, 0.6).Data) is > 15 and < 33, "Referenz: volles Band hebt das Rauschen an");
            var still = new ScopeReference();
            var r = new Random(2);
            int moves = 0;
            // Frequenz springt dauernd (Abstimmen) oder außerhalb des Bereichs: nichts verstellen
            for (int i = 0; i < 200; i++) if (still.Next(Line(r, 0, 0, 1, 0.1, 14000000 + i * 50000L), 0, i * 0.05) != null) moves++;
            for (int i = 0; i < 200; i++) if (still.Next(new ScopeLine { OutOfRange = true }, 0, 20 + i * 0.05) != null) moves++;
            Check(moves == 0, "Referenz verstellt beim Abstimmen");
        }

        private static void Store()
        {
            string file = Path.Combine(Path.GetTempPath(), "trx-ref-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                var a = new ScopeReferenceStore(file, "IC-7110");
                a.Load();
                Check(a is { Auto: true, Manual: null }, "Referenz-Automatik ist ab Werk nicht an");
                a.Save(true, -7);
                new ScopeReferenceStore(file, "IC-705").Save(false, null);
                var b = new ScopeReferenceStore(file, "IC-7110");
                b.Load();
                Check(b is { Auto: true, Manual: -7 }, "Referenz: Wert von Hand nicht gemerkt");
                var c = new ScopeReferenceStore(file, "IC-705");
                c.Load();
                Check(c is { Auto: false, Manual: null }, "Referenz: Schalter nicht je Gerät gemerkt");
            }
            finally { File.Delete(file); }
        }

        // ------------------------------------------------------------ Ton

        private static void Rate()
        {
            foreach (int rate in new[] { 44100, 48000 })
            {
                var converter = new RateConverter(rate, 48000);
                var result = new List<short>();
                for (int at = 0; at < rate; at += 1024)
                    converter.Convert(Enumerable.Range(at, Math.Min(1024, rate - at)).Select(i => (short)Math.Round(10000 * Math.Sin(2 * Math.PI * 1000 * i / rate))).ToArray(), result);
                Check(Math.Abs(result.Count - 48000) <= 2, $"Abtastrate {rate}: {result.Count} Werte");
                double best = double.MaxValue;
                for (int shift = -3; shift <= 3; shift++) // höchstens ein paar Werte Verzug
                    best = Math.Min(best, Enumerable.Range(100, 47000).Max(i => Math.Abs(result[i] - 10000 * Math.Sin(2 * Math.PI * 1000 * (i + shift * 0.5) / 48000))));
                Check(best < 700, $"Abtastrate {rate}: Abweichung {best:0}");
            }
        }

        private static void Gain()
        {
            Check(PcMicrophone.Factor(0) == 0 && Math.Abs(PcMicrophone.Factor(50) - 1) < 1e-9 && PcMicrophone.Factor(100) is > 31 and < 32, "Verstärkung");
            var block = new short[] { 1000, -20000, 30000 };
            var louder = new Limiter().Amplify(block, 2, 48000);
            Check(louder.SequenceEqual(new short[] { 2000, -23197, 23197 }) && block[1] == -20000, "Verstärkung: übersteuert falsch oder ändert die Aufnahme");
            Check(new Limiter().Amplify([7000, -11000, 500], 2, 48000).SequenceEqual(new short[] { 14000, -22000, 1000 }), "Begrenzer: ändert leisen Ton");
            var tone = Enumerable.Range(0, 48000).Select(i => (short)Math.Round(3000 * Math.Sin(2 * Math.PI * 1000 * i / 48000))).ToArray(); // 1 kHz, mit 130 % weit über Vollaussteuerung
            var held = new Limiter().Amplify(tone, PcMicrophone.Factor(PcMicrophone.MaxGain), 48000).Skip(24000).Select(v => (double)v).ToArray();
            double Part(double hz) => 2.0 / held.Length * Math.Sqrt(Math.Pow(held.Select((v, i) => v * Math.Sin(2 * Math.PI * hz * i / 48000)).Sum(), 2) + Math.Pow(held.Select((v, i) => v * Math.Cos(2 * Math.PI * hz * i / 48000)).Sum(), 2));
            Check(held.Max() <= Limiter.Ceiling + 1 && Part(1000) > 22500 && Part(3000) < 0.01 * Part(1000), "Begrenzer: verzerrt oder zu laut");
            Check(PcMicrophone.Factor(PcMicrophone.MaxGain) is > 250 and < 252, "Verstärkung: Ende des Reglers");
            var meter = new PeakMeter();
            meter.Add([0, 16384, 0], 48000);
            Check(meter.Read() is > -6.1 and < -6.0, "Pegel: halbe Aussteuerung ist nicht −6 dBFS");
        }

        // ------------------------------------------------------------ PTT

        private static SimulatedCivRadio Radio(byte mode = CivMode.Usb, bool data = false, long hz = 14200000)
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true) { Mode = mode, Data = data, FrequencyHz = hz };
            sim.Menus[128][0] = 5; // DATA MOD = Wi-Fi
            return sim;
        }

        private static LiveController Live(SimulatedCivRadio sim) => TransmitSelfTest.Live(new CivCatBridge(sim, RigProfiles.Ic7110), RigProfiles.Ic7110);

        private static void Locked()
        {
            var live = Live(Radio());
            try
            {
                var voice = new VoiceTransmitter(live.TransmitAsync, () => _ => { });
                Check(voice.SendAsync().GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "PTT ohne Rufzeichen");
            }
            finally { live.Stop(); }
        }

        private static void Plans()
        {
            TxPlan Plan(char mode, long hz) => TxPlan.For(new RadioStatus { Valid = true, Mode = mode, FrequencyHz = hz, State = '0' }, TxJob.PcVoice());
            Check(Plan('2', 14200000) is { Error: null, Mode: 'C', DialHz: 14200000 } && Plan('1', 7100000) is { Error: null, Mode: '8' } && Plan('4', 145500000) is { Error: null, Mode: 'A' } && Plan('C', 14200000) is { Error: null, Mode: 'C' }, "PTT: Datenmodus");
            Check("35679".All(m => Plan(m, 14200000).Error != null), "PTT in CW, RTTY oder AM");
            Check(Plan('2', 14348000).Error != null && Plan('1', 6070000).Error != null, "PTT außerhalb der Bänder");
        }

        /// <summary>Ein Mikrofon, das bis Dispose alle 10 ms einen Block liefert.</summary>
        private sealed class Talker : IDisposable
        {
            private readonly CancellationTokenSource stop = new();
            private readonly Task task;
            internal volatile bool Silent;
            internal Talker(VoiceTransmitter voice)
            {
                task = Task.Run(() =>
                {
                    var block = Enumerable.Repeat((short)4321, 480).ToArray();
                    while (!stop.Token.WaitHandle.WaitOne(10)) if (!Silent) voice.Feed(block, 48000);
                });
            }
            public void Dispose() { stop.Cancel(); task.Wait(); }
        }

        private static void Speak()
        {
            foreach (var (mode, hz) in new[] { (CivMode.Usb, 14200000L), (CivMode.Lsb, 7100000L), (CivMode.Fm, 145500000L) })
            {
                var sim = Radio(mode, false, hz);
                var live = Live(sim);
                try
                {
                    int blocks = 0, wrong = 0;
                    var voice = new VoiceTransmitter(live.TransmitAsync, () => block =>
                    {
                        if (block.Length != IcomNetCivPort.TxBlock || block.All(v => v == 0) || !sim.Transmitting || !sim.Data || sim.Mode != mode) Interlocked.Increment(ref wrong);
                        Interlocked.Increment(ref blocks);
                    });
                    using var talker = new Talker(voice);
                    var sending = voice.SendAsync();
                    Check(SpinWait.SpinUntil(() => blocks > 10, 5000) && voice.Keyed && sim.Transmitting, "PTT: kein Ton auf Sendung");
                    Check(voice.SendAsync().GetAwaiter().GetResult().Error != null, "PTT: zweimal gleichzeitig");
                    voice.Finish();
                    int at = blocks;
                    Thread.Sleep(150);
                    Check(sim.Transmitting && blocks <= at + 1, "PTT: Ende abgeschnitten oder nach dem Loslassen weiter Ton");
                    Check(sending.Wait(4000) && sending.Result is { WasKeyed: true, Error: null, MayStillTransmit: false } && !sim.Transmitting && !voice.Active, "PTT: nach dem Loslassen weiter auf Senden");
                    Check(wrong == 0, $"PTT: {wrong} von {blocks} Blöcken falsch oder nicht im Datenmodus");
                    Check(sim.Mode == mode && !sim.Data && sim.FrequencyHz == hz, "PTT: Betriebsart oder Frequenz nicht zurückgestellt");
                    Check(!sim.Written.ToArray().Any(w => w.StartsWith("1A 05", StringComparison.Ordinal) || w.StartsWith("05 ", StringComparison.Ordinal) || w.StartsWith("1A 00", StringComparison.Ordinal)), "PTT: Menü, Frequenz oder Speicher geschrieben");
                }
                finally { live.Stop(); }
            }
        }

        private static void Ends()
        {
            var sim = Radio();
            var live = Live(sim);
            try
            {
                var voice = new VoiceTransmitter(live.TransmitAsync, () => _ => { });
                using var talker = new Talker(voice);
                Task<TxResult> Start()
                {
                    var sending = voice.SendAsync();
                    Check(SpinWait.SpinUntil(() => voice.Keyed, 5000), "PTT tastet nicht");
                    return sending;
                }
                void Back(Task<TxResult> sending, bool error, string what)
                    => Check(sending.Wait(5000) && !sim.Transmitting && sending.Result.Error != null == error && sim is { Data: false, Mode: CivMode.Usb }, "PTT: " + what + " " + sending.Result.Error);

                var job = Start();
                var clock = Stopwatch.StartNew();
                Check(voice.Abort() && SpinWait.SpinUntil(() => !sim.Transmitting, 2000) && clock.ElapsedMilliseconds < 1000, "PTT: Abbruch zu langsam");
                Back(job, false, "Abbruch");

                var tapped = voice.SendAsync();
                voice.Finish(); // nur angetippt
                Check(tapped.Wait(5000) && !sim.Transmitting && !voice.Active, "PTT: angetippt");

                job = Start();
                talker.Silent = true;
                Back(job, true, "Mikrofon abgezogen");
                talker.Silent = false;

                var broken = new VoiceTransmitter(live.TransmitAsync, () => _ => throw new IOException("Leitung weg"));
                using (new Talker(broken))
                {
                    job = broken.SendAsync();
                    Back(job, true, "Tonweg gestört");
                }
                int keyed = sim.Written.ToArray().Count(w => w == "1C 00 01");
                Check(new VoiceTransmitter(live.TransmitAsync, () => throw new InvalidOperationException("kein WLAN-Ton")).SendAsync().GetAwaiter().GetResult() is { WasKeyed: false, Error: "kein WLAN-Ton" }, "PTT ohne Tonweg");
                sim.Menus[128][0] = 1; // USB
                Check(voice.SendAsync().GetAwaiter().GetResult() is { WasKeyed: false, Error: not null } && sim is { Data: false, Mode: CivMode.Usb }, "PTT trotz DATA MOD USB");
                sim.Menus[128][0] = 5;
                sim.Mode = CivMode.Cw;
                Check(voice.SendAsync().GetAwaiter().GetResult() is { WasKeyed: false, Error: not null } && sim.Mode == CivMode.Cw, "PTT in CW");
                sim.Mode = CivMode.Usb;
                Check(sim.Written.ToArray().Count(w => w == "1C 00 01") == keyed, "PTT: trotz Sperre getastet");

                job = Start();
                TxGuard.SetCallsign("");
                Check(job.Wait(5000) && !sim.Transmitting, "PTT: Rufzeichen gelöscht, sendet weiter");
                TxGuard.SetCallsign("DL0TST");
                job = Start();
                live.Stop();
                Check(job.Wait(5000) && !sim.Transmitting && !sim.Data, "PTT: Live-Betrieb beendet, sendet weiter");
            }
            finally { live.Stop(); }
        }

        // ------------------------------------------------------------ Relais

        private static double Hertz(IReadOnlyList<short> tone)
        {
            int up = 0;
            for (int i = 1; i < tone.Count; i++) if (tone[i - 1] < 0 && tone[i] >= 0) up++;
            return up * 48000.0 / tone.Count;
        }

        private static bool NothingStored(SimulatedCivRadio sim)
            => !sim.Written.ToArray().Any(w => w.StartsWith("1A 05", StringComparison.Ordinal) || w.StartsWith("1A 00", StringComparison.Ordinal) || w == "09" || w == "0B");

        private static void Burst()
        {
            var sim = Radio(CivMode.Fm, false, 145600000);
            var live = Live(sim);
            try
            {
                var sent = new List<short>();
                int wrong = 0;
                var voice = new VoiceTransmitter(live.TransmitAsync, () => block =>
                {
                    lock (sent) sent.AddRange(block);
                    if (!sim.Transmitting || !sim.Data || block.Length != IcomNetCivPort.TxBlock) Interlocked.Increment(ref wrong);
                });
                int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
                short[] Take() { lock (sent) { var all = sent.ToArray(); sent.Clear(); return all; } }

                var sending = voice.SendAsync(true);
                Check(SpinWait.SpinUntil(() => voice.CallLeft is > 0 and < 1.4, 5000) && !voice.CallWhileTalking(), "Rufton: zweiter Klick verlängert");
                Check(sending.Wait(6000) && sending.Result is { WasKeyed: true, Error: null, MayStillTransmit: false }, "Rufton endet nicht von selbst: " + (sending.IsCompleted ? sending.Result.Error : "sendet noch"));
                var tone = Take();
                Check(tone.Length == (int)(VoiceTransmitter.CallSeconds * 48000) && Math.Abs(Hertz(tone) - 1750) < 2, $"Rufton: {tone.Length} Werte, {Hertz(tone):0} Hz");
                Check(tone.Max(v => Math.Abs((int)v)) is > 22800 and < 23400, "Rufton: Pegel");
                Check(wrong == 0 && sim is { Transmitting: false, Data: false, Mode: CivMode.Fm, FrequencyHz: 145600000 } && voice.CallLeft == 0, "Rufton: nicht auf Sendung oder Betriebsart nicht zurückgestellt");

                sending = voice.SendAsync(true);
                Check(SpinWait.SpinUntil(() => voice.CallLeft is > 0 and < 1.4, 5000) && voice.Abort() && sending.Wait(1000) && !sim.Transmitting, "Rufton: Abbruch zu langsam");
                sending = voice.SendAsync(true);
                Check(SpinWait.SpinUntil(() => voice.CallLeft is > 0 and < 1.4, 5000), "Rufton nach Abbruch");
                voice.Finish();
                Check(sending.Wait(1500) && !sim.Transmitting && Take().Length < 72000, "Rufton: Klick auf PTT beendet ihn nicht");

                // mitten im Sprechen: 1,5 Sekunden Ton statt Mikrofon, danach wieder das Mikrofon
                using (new Talker(voice))
                {
                    sending = voice.SendAsync();
                    Check(SpinWait.SpinUntil(() => voice.Keyed, 5000), "PTT vor dem Rufton");
                    Check(voice.CallWhileTalking() && SpinWait.SpinUntil(() => voice.CallLeft == 0, 5000), "Rufton während PTT");
                    Thread.Sleep(200);
                    Check(voice.Active && sim.Transmitting, "Rufton beendet laufendes PTT");
                    voice.Finish();
                    Check(sending.Wait(4000), "PTT nach dem Rufton");
                }
                var mixed = Take().Reverse().SkipWhile(v => v == 0).Reverse().ToArray(); // der letzte Block ist mit Stille aufgefüllt
                int other = mixed.Count(v => v != 4321);
                Check(mixed[^1] == 4321 && other is > 71000 and < 72100, $"Rufton während PTT: {other} Werte");

                int before = Keyed();
                sim.Mode = CivMode.Usb; sim.FrequencyHz = 14200000;
                Check(voice.SendAsync(true).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "Rufton in USB");
                sim.Mode = CivMode.Fm; sim.FrequencyHz = 150000000;
                Check(voice.SendAsync(true).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "Rufton außerhalb der Bänder");
                sim.FrequencyHz = 145600000;
                TxGuard.SetCallsign("");
                Check(voice.SendAsync(true).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "Rufton ohne Rufzeichen");
                TxGuard.SetCallsign("DL0TST");
                Check(Keyed() == before && NothingStored(sim), "Rufton: trotz Sperre getastet oder Speicher geschrieben");
            }
            finally { live.Stop(); }
            TxPlan Plan(char mode) => TxPlan.For(new RadioStatus { Valid = true, Mode = mode, FrequencyHz = 145600000, State = '1' }, TxJob.RepeaterCall());
            Check("4AB".All(m => Plan(m) is { Error: null, Mode: 'A' }) && "12357".All(m => Plan(m).Error != null), "Rufton: Betriebsarten");
        }

        /// <summary>DTMF aus dem gesendeten Ton zurücklesen, wie ein Relais es tut: alle 10 ms das stärkste Paar. Ergebnis je Zeichen mit Ton und Pause danach in ms.</summary>
        private static List<(char Key, int Tone, int Pause)> Decode(IReadOnlyList<short> audio)
        {
            const int Step = 480;
            double[] low = [697, 770, 852, 941], high = [1209, 1336, 1477, 1633];
            var found = new List<(char Key, int Tone, int Pause)>();
            for (int at = 0; at + Step <= audio.Count; at += Step)
            {
                double Part(double hz)
                {
                    double a = 0, b = 0;
                    for (int i = 0; i < Step; i++) { double w = 2 * Math.PI * hz * i / 48000; a += audio[at + i] * Math.Cos(w); b += audio[at + i] * Math.Sin(w); }
                    return 2 * Math.Sqrt(a * a + b * b) / Step;
                }
                var l = low.Select(Part).ToArray();
                var h = high.Select(Part).ToArray();
                bool tone = l.Max() > 3000 && h.Max() > 3000;
                char key = tone ? "123A456B789C*0#D"[Array.IndexOf(l, l.Max()) * 4 + Array.IndexOf(h, h.Max())] : '\0';
                if (tone && found.Count > 0 && found[^1].Key == key && found[^1].Pause == 0) found[^1] = (key, found[^1].Tone + 10, 0);
                else if (tone) found.Add((key, 10, 0));
                else if (found.Count > 0) found[^1] = found[^1] with { Pause = found[^1].Pause + 10 };
            }
            return found;
        }

        private static void DtmfTones()
        {
            Check(Dtmf.Clean(" 12-3a #* x") == "123A#*" && Dtmf.Clean(new string('5', 50)).Length == Dtmf.MaxLength && Dtmf.Pair('1') == (697, 1209) && Dtmf.Pair('0') == (941, 1336) && Dtmf.Pair('D') == (941, 1633) && Dtmf.Pair('9') == (852, 1477), "DTMF: Zeichen oder Tonpaare");
            var sim = Radio(CivMode.Fm, false, 145600000);
            sim.MemoryMode = true; sim.Shift = 0x11;
            var live = Live(sim);
            try
            {
                var sent = new List<short>();
                int wrong = 0;
                var voice = new VoiceTransmitter(live.TransmitAsync, () => block =>
                {
                    lock (sent) sent.AddRange(block);
                    if (!sim.Transmitting || !sim.Data || block.Length != IcomNetCivPort.TxBlock) Interlocked.Increment(ref wrong);
                });
                int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
                short[] Take() { lock (sent) { var all = sent.ToArray(); sent.Clear(); return all; } }

                foreach (int ms in new[] { Dtmf.NormalMs, Dtmf.SlowMs })
                {
                    string code = ms == Dtmf.NormalMs ? "123A456B789C*0#D" : "1155";
                    var done = voice.SendDtmfAsync(code, ms);
                    Check(SpinWait.SpinUntil(() => voice.DtmfNow is { Number: 2 } now && now.Count == code.Length, 5000) && !voice.DtmfWhileTalking("1", ms) && !voice.CallWhileTalking() && voice.CallLeft == 0, "DTMF: Anzeige, oder ein zweiter Ton mischt sich ein");
                    Check(done.Wait(9000) && done.Result is { WasKeyed: true, Error: null, MayStillTransmit: false }, "DTMF endet nicht von selbst: " + (done.IsCompleted ? done.Result.Error : "sendet noch"));
                    var audio = Take();
                    var heard = Decode(audio);
                    Check(string.Concat(heard.Select(x => x.Key)) == code, $"DTMF: gesendet {code}, gehört {string.Concat(heard.Select(x => x.Key))}");
                    Check(heard.All(x => x.Tone >= ms - 20 && x.Tone <= ms) && heard.SkipLast(1).All(x => x.Pause >= ms && x.Pause <= ms + 20), "DTMF: Töne und Pausen ungleich lang");
                    Check(audio.Take((int)(Dtmf.LeadSeconds * 48000)).All(v => v == 0) && audio.Max(v => Math.Abs((int)v)) is > 20000 and < 23400, "DTMF: Vorlauf oder Pegel");
                    Check(sim is { Transmitting: false, Data: false, Mode: CivMode.Fm, FrequencyHz: 145600000, Shift: 0x11 } && voice.DtmfNow == null, "DTMF: Betriebsart nicht zurückgestellt");
                }

                var cut = voice.SendDtmfAsync(new string('7', Dtmf.MaxLength), Dtmf.SlowMs);
                Check(SpinWait.SpinUntil(() => voice.DtmfNow is { Number: > 1 }, 5000) && voice.Abort() && cut.Wait(1000) && !sim.Transmitting, "DTMF: Abbruch zu langsam");
                Take();

                using (var talker = new Talker(voice))
                {
                    var talk = voice.SendAsync();
                    Check(SpinWait.SpinUntil(() => voice.Keyed, 5000) && voice.DtmfWhileTalking("4", 100) && voice.DtmfWhileTalking("2", 100), "DTMF während PTT");
                    Check(SpinWait.SpinUntil(() => voice.DtmfNow == null, 5000) && voice.DtmfWhileTalking("#", 100) && SpinWait.SpinUntil(() => voice.DtmfNow == null, 5000), "DTMF während PTT: dritte Taste");
                    Thread.Sleep(200);
                    Check(voice.Active && sim.Transmitting, "DTMF beendet laufendes PTT");
                    voice.Finish();
                    Check(talk.Wait(4000), "PTT nach DTMF");
                }
                var mixed = Take().Reverse().SkipWhile(v => v == 0).Reverse().ToArray();
                Check(string.Concat(Decode(mixed).Select(x => x.Key)) == "42#" && mixed[^1] == 4321, "DTMF während PTT: falsche Zeichen oder Mikrofon kommt nicht zurück");

                int before = Keyed();
                Check(voice.SendDtmfAsync("", 100).Result is { WasKeyed: false, Error: not null }, "DTMF: leere Folge");
                sim.MemoryMode = false; sim.Shift = 0x10;
                sim.Mode = CivMode.Usb; sim.FrequencyHz = 14200000;
                Check(voice.SendDtmfAsync("1", 100).GetAwaiter().GetResult() is { WasKeyed: false, Error: { } why } && why.Contains("DTMF"), "DTMF in USB");
                sim.Mode = CivMode.Fm; sim.FrequencyHz = 150000000;
                Check(voice.SendDtmfAsync("1", 100).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "DTMF außerhalb der Bänder");
                sim.FrequencyHz = 145600000;
                TxGuard.SetCallsign("");
                Check(voice.SendDtmfAsync("1", 100).GetAwaiter().GetResult() is { WasKeyed: false, Error: not null }, "DTMF ohne Rufzeichen");
                TxGuard.SetCallsign("DL0TST");
                Check(wrong == 0 && Keyed() == before && NothingStored(sim), "DTMF: trotz Sperre getastet oder Speicher geschrieben");
            }
            finally { live.Stop(); }
        }

        private static void DtmfStore()
        {
            string file = Path.Combine(Path.GetTempPath(), "trx-dtmf-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                var a = new DtmfMemory(file);
                a.Load();
                Check(a.Entries.Count == 0 && a.ToneMs == Dtmf.NormalMs, "DTMF-Speicher: nicht leer");
                a.Add(" Echo¦link ", "12#");
                var b = new DtmfMemory(file); // zweites Fenster
                b.Add("Relais", "*9");
                b.SetSlow(true);
                a.Add("echolink", "13#");
                b.Load();
                Check(b.ToneMs == Dtmf.SlowMs && b.Entries.SequenceEqual([("echolink", "13#"), ("Relais", "*9")]), "DTMF-Speicher: " + string.Join("|", b.Entries));
                a.Remove("echolink");
                b.Load();
                Check(b.Entries.Count == 1 && b.ToneMs == Dtmf.SlowMs, "DTMF-Speicher: löschen");
            }
            finally { File.Delete(file); }
        }

        /// <summary>PTT: Leistung, SWR und ALC kommen an, auch mit verlorenen Antworten; ohne Leistung gibt es einen Hinweis (Befund DG1MLK 2027-01-02).</summary>
        private static void Meters()
        {
            var sim = Radio(CivMode.Fm, false, 435000000);
            var live = Live(sim);
            try
            {
                var seen = new System.Collections.Concurrent.ConcurrentQueue<RadioStatus>();
                live.StatusChanged += st => { if (st.Transmitting) seen.Enqueue(st); };
                string? Talk(int ms, Func<byte, int> meter)
                {
                    while (seen.TryDequeue(out _)) { }
                    sim.TxMeter = meter;
                    var voice = new VoiceTransmitter(live.TransmitAsync, () => _ => { });
                    var done = voice.SendAsync();
                    var clock = Stopwatch.StartNew();
                    string? notice = null;
                    while (clock.ElapsedMilliseconds < ms && !done.IsCompleted) { voice.Feed(new short[960], 48000); notice = voice.Notice ?? notice; Thread.Sleep(20); }
                    voice.Finish();
                    Check(done.Wait(4000) && done.Result is { WasKeyed: true, Error: null }, "Messwerte: PTT " + done.Result.Error);
                    return notice;
                }
                Check(Talk(1500, sub => sub == 0x11 ? 43 : sub == 0x12 ? 10 : 0) == null && seen.Skip(1).Any() && seen.Skip(1).All(st => MeterCal.PoWatts(st.PoRaw) is > 4.3 and < 5.7 && st.SwrRaw >= 0 && st.AlcRaw == 0), "Messwerte: 5 W auf 70 cm");
                Check(Talk(4000, _ => 0) is { } zero && zero.Contains("0 W") && seen.Skip(1).All(st => st.PoRaw == 0), "Messwerte: kein Hinweis bei 0 W in FM");
            }
            finally { live.Stop(); }

            var meters = new TxMeters(TxJob.PcVoice(), 'A');
            var first = new RadioStatus { PoRaw = 40, SwrRaw = 5, AlcRaw = 0 };
            var gap = new RadioStatus();
            Check(meters.Feed(first) == null && meters.Feed(gap) == null && gap is { PoRaw: 40, SwrRaw: 5, AlcRaw: 0 }, "Messwerte: eine verlorene Antwort löscht die Anzeige");
            TxMeters ssb = new(TxJob.PcVoice(), 'C'), button = new(TxJob.Voice(), '2');
            Check(ssb.Hint(true, 3000) == null && ssb.Hint(true, 7000) != null && button.Hint(true, 60000) == null && button.Hint(false, 3000) != null, "Messwerte: Hinweise in SSB");
            var quiet = new QuietMicrophone();
            Check(quiet.Feed(true, -35, 49, 1000) == null && quiet.Feed(true, -60, 49, 4900) == null && quiet.Feed(true, -60, 49, 5000) is { } tooQuiet && tooQuiet.Contains("−35") && tooQuiet.Contains("88 %")
                && quiet.Feed(true, -12, 88, 5100) == null && quiet.Feed(true, -60, 88, 20000) == null && quiet.Feed(false, -60, 88, 20100) == null, "Mikrofon zu leise: Hinweis");
            Check(20 * Math.Log10(PcMicrophone.Factor(88) / PcMicrophone.Factor(49)) is > 23 and < 24 && QuietMicrophone.Text(-45, 60).Contains("115 %") && QuietMicrophone.Text(-49, 80).Contains("Windows") && !QuietMicrophone.Text(-70, 50).Contains('('), "Mikrofon zu leise: Vorschlag");
            Check(MeterCal.PoPos(5, 50) > 0.3, "Messwerte: 5 W im Balken kaum zu sehen");
        }

        /// <summary>Relais mit Ablage aus einem Speicherkanal: Gesendet wird auf der Eingabe, oder gar nicht.</summary>
        private static void Repeater()
        {
            var sim = Radio(CivMode.Fm, false, 145687500);
            sim.MemoryMode = true; sim.Shift = 0x11;
            var live = Live(sim);
            try
            {
                int blocks = 0;
                var voice = new VoiceTransmitter(live.TransmitAsync, () => _ => Interlocked.Increment(ref blocks));
                int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
                bool Untouched() => sim is { Transmitting: false, Data: false, Mode: CivMode.Fm, FrequencyHz: 145687500, MemoryMode: true } && !sim.Written.ToArray().Any(w => w.StartsWith("0F ", StringComparison.Ordinal) || w.StartsWith("05 ", StringComparison.Ordinal));

                Check(voice.SendAsync(true).GetAwaiter().GetResult() is { WasKeyed: true, Error: null } && blocks > 70 && Untouched() && sim.Shift == 0x11, "Relais: Rufton mit Ablage");

                int before = Keyed(); blocks = 0;
                sim.DataDropsShift = true;
                var lost = voice.SendAsync(true).GetAwaiter().GetResult();
                Check(lost is { WasKeyed: false, Error: { } why } && why.Contains("145,0875") && Keyed() == before && blocks == 0 && Untouched(), "Relais: Datenmodus schaltet die Ablage aus: " + lost.Error);
                sim.DataDropsShift = false; sim.Shift = 0x11;

                sim.IgnoresShift = true;
                foreach (var send in new Func<Task<TxResult>>[] { () => voice.SendAsync(true), () => live.TransmitAsync(TxJob.Voice()) }) // Rufton, Knopf TX
                {
                    var wrong = send().GetAwaiter().GetResult();
                    Check(wrong is { WasKeyed: true, Error: { } text, MayStillTransmit: false } && text.Contains("145,6875") && blocks == 0 && Untouched(), "Relais: sendet auf der Ausgabe: " + wrong.Error);
                }
                sim.IgnoresShift = false;
                var manual = live.TransmitAsync(TxJob.Voice());
                Check(!manual.Wait(1500) && sim.Transmitting, "Relais: Knopf TX bricht mit richtiger Ablage ab");
                live.Stop();
                Check(manual.Wait(4000) && !sim.Transmitting, "Relais: Knopf TX endet nicht");
            }
            finally { live.Stop(); }
        }

        private static void Tones()
        {
            Check(LiveFuncs.Tones.All(t => RelayTone.Code(t).Length == 4) && RelayTone.Code("88,5") == "0885" && RelayTone.Code("254,1") == "2541", "CTCSS: Tonliste");
            Check(RigProfiles.Ic7300.LiveFuncs.All(f => f.Key != RelayTone.KindKey) && RigProfiles.Ic705.LiveFuncs.Any(f => f.Key == RelayTone.KindKey), "CTCSS: falsche Geräte");

            var relay = new RelayTone();
            var vfo = new RadioStatus { Valid = true, State = '0' };
            relay.Show(vfo);
            Check(relay.Toggle() == null, "CTCSS: schaltet, ohne den Stand zu kennen");
            string Click() { string next = relay.Toggle()!; relay.Show(RelayTone.KindKey, next); return next; }
            relay.Show(RelayTone.KindKey, "0");
            Check(Click() == "1" && relay.On && Click() == "0" && !relay.On, "CTCSS: ein und aus");
            relay.Show(RelayTone.KindKey, "2");
            Check(relay is { On: true, Extra: "TSQL" } && Click() == "0" && Click() == "2", "CTCSS: TSQL kommt nicht zurück");
            relay.Show(RelayTone.KindKey, "3");
            relay.Show(new RadioStatus { Valid = true, State = '1', MemoryKey = "010", Channel = "010" });
            Check(relay is { On: false, FromChannel: true } && Click() == "1" && !relay.FromChannel && Click() == "3", "CTCSS: DTCS kommt nicht zurück");
            relay.Show(RelayTone.KindKey, "?");
            Check(!relay.Known && !relay.On && relay.Toggle() == null, "CTCSS: unlesbar");

            var sim = Radio(CivMode.Fm, false, 145600000);
            var live = Live(sim);
            try
            {
                var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
                live.ValueChanged += (k, v) => seen[k] = v;
                bool Is(string key, string value) => SpinWait.SpinUntil(() => seen.TryGetValue(key, out var v) && v == value, 8000);
                live.Set(LiveFuncs.ByKey(RelayTone.ToneKey), "1000");
                live.Set(LiveFuncs.ByKey(RelayTone.KindKey), "1");
                Check(SpinWait.SpinUntil(() => sim.Value("16 5D")[0] == 1 && sim.Value("1B 00").SequenceEqual(new byte[] { 0, 0x10, 0 }), 5000), "CTCSS: Ton oder Schalter nicht am Gerät");
                live.Set(LiveFuncs.ByKey(RelayTone.KindKey), "2");
                Check(SpinWait.SpinUntil(() => sim.Value("16 5D")[0] == 2, 5000) && Is(RelayTone.ToneKey, "0885"), "CTCSS: bei TSQL nicht dessen Ton gelesen");
                live.Set(LiveFuncs.ByKey(RelayTone.ToneKey), "1230");
                Check(SpinWait.SpinUntil(() => sim.Value("1B 01").SequenceEqual(new byte[] { 0, 0x12, 0x30 }), 5000) && sim.Value("1B 00")[1] == 0x10, "CTCSS: bei TSQL falscher Ton gestellt");
                Check(NothingStored(sim), "CTCSS: Speicher oder Menü geschrieben");
            }
            finally { live.Stop(); }
        }

        // ------------------------------------------------------------ Bedienung

        private static bool Until(Func<bool> done, int ms = 5000)
        {
            var clock = Stopwatch.StartNew();
            while (!done()) { if (clock.ElapsedMilliseconds > ms) return false; Application.DoEvents(); Thread.Sleep(5); }
            return true;
        }

        /// <summary>Live-Reiter: Nichts ist unten abgeschnitten, nichts liegt übereinander; was nicht hineinpasst, erreicht der Bildlauf ganz.</summary>
        private static void NothingCut()
        {
            LiveFuncStrip.Controller = () => null;
            foreach (var rig in RigProfiles.All)
                foreach (bool network in LiveAudioPanel.Fits(rig) ? new[] { true, false } : new[] { false })
                {
                    RigProfiles.Current = rig;
                    IcomNetAudio.Selected = network;
                    using var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Width = 1512, Height = 640 };
                    using var page = new LivePage();
                    page.SetFilter(new FilterPanel());
                    page.AddTuning(new TuningPanel(new RigControl(() => null)));
                    if (rig is IcomProfile { HasScope: true }) page.AddScope(new BandScopePanel(() => null, new ScopeReferenceStore(null, rig.Id)));
                    LiveAudioPanel? audio = null;
                    if (LiveAudioPanel.Fits(rig)) page.AddAudio(audio = new LiveAudioPanel(new PcMicrophone((_, _, _, _) => { }), () => _ => { }, () => [], () => [], new LiveAudioSettings(null)));
                    page.Dock = DockStyle.None; // Windows macht ein Fenster nie größer als den Bildschirm (GitHub: 1024 × 768), die Seite darin schon
                    form.Controls.Add(page);
                    form.Show();
                    foreach (var (width, height, whole) in new[] { (1512, 610, true), (1900, 800, true), (1512, 480, false), (1150, 560, false), (876, 380, false) })
                        foreach (char mode in "24") // „Relais“ nur in FM
                        {
                            string at = $"{rig.Name}{(network ? " über WLAN" : "")}, {width} × {height}, Betriebsart {mode}: ";
                            page.Size = new System.Drawing.Size(width, height);
                            Check(page.Width == width && page.Height == height, at + $"Seite ist {page.Size}");
                            audio?.ShowStatus(new RadioStatus { Valid = true, Mode = mode, State = '0' });
                            audio?.ShowValue(RelayTone.KindKey, "0");
                            Application.DoEvents();
                            var functions = page.Functions;
                            Check(!whole || page.Missing == 0 && !functions.VerticalScroll.Visible, at + $"es fehlen {page.Missing} Bildpunkte");
                            Check(page.Missing == 0 || functions.VerticalScroll.Visible, at + $"es fehlen {page.Missing} Bildpunkte, und es gibt keinen Bildlauf");
                            functions.AutoScrollPosition = new System.Drawing.Point(0, 10000);
                            Application.DoEvents();
                            var window = functions.RectangleToScreen(functions.ClientRectangle);
                            int lowest = 0;
                            void Inside(Control box)
                            {
                                foreach (Control c in box.Controls)
                                {
                                    if (!c.Visible || c.Width == 0 || c.Height == 0) continue;
                                    var r = c.RectangleToScreen(c.ClientRectangle);
                                    lowest = Math.Max(lowest, r.Bottom);
                                    var outer = box.RectangleToScreen(box.ClientRectangle);
                                    if (box != functions) Check(r.Bottom <= outer.Bottom + 1 && r.Right <= outer.Right + 1, at + $"{c.GetType().Name} „{c.Text}“ ist abgeschnitten ({r} in {outer})");
                                    if (c is not (ModernCombo or TuningPanel)) Inside(c);
                                }
                            }
                            Inside(functions);
                            Check(lowest <= window.Bottom + 1, at + $"der Bildlauf endet {lowest - window.Bottom} Bildpunkte zu früh");
                            functions.AutoScrollPosition = System.Drawing.Point.Empty;
                            if (audio == null || !network) continue;
                            var all = new Control[] { audio.Output, audio.Volume, audio.Microphone, audio.Gain, audio.Key, audio.Call, audio.Ctcss, audio.Tone, audio.DtmfKey, audio.Dtmf }.Where(c => c.Visible)
                                .Concat(page.Sliders).Select(c => (c, r: c.RectangleToScreen(c.ClientRectangle))).ToArray();
                            for (int i = 0; i < all.Length; i++)
                                for (int k = i + 1; k < all.Length; k++)
                                    Check(!all[i].r.IntersectsWith(all[k].r), at + $"{all[i].c.GetType().Name} liegt über {all[k].c.GetType().Name}");
                        }
                    form.Close();
                }
        }

        private static ModernButton Button(Control parent, string text) => parent.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<ModernButton>().First(b => b.Text == text);

        private static void ScopePanel()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            var sim = Radio();
            var live = Live(sim);
            var store = new ScopeReferenceStore(null, "IC-7110");
            using var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, Width = 1000, Height = 300 };
            using var scope = new BandScopePanel(() => live, store);
            var ui = new UiDispatcher(form);
            int Device() { var d = sim.Value("27 19"); int v = ((d[0] >> 4) * 10 + (d[0] & 15)) * 2 + (d[1] >> 4) / 5; return d[2] == 1 ? -v : v; }
            var random = new Random(4);
            var clock = Stopwatch.StartNew();
            long lines = 0;
            bool Fed(Func<bool> done, int ms) => Until(() =>
            {
                for (; lines < clock.ElapsedMilliseconds / 40; lines++) scope.Add(Line(random, -10, sim.Written.ToArray().Any(w => w.StartsWith("27 19", StringComparison.Ordinal)) ? Device() : 0, 1));
                return done();
            }, ms);
            try
            {
                form.Controls.Add(scope);
                form.Show();
                scope.SetConnected(true);
                live.ValueChanged += (k, v) => ui.Post(() => scope.ShowValue(k, v));
                live.Set(LiveFuncs.ByKey("SREF"), "-4");
                Check(Until(() => sim.Written.ToArray().Any(w => w.StartsWith("27 19", StringComparison.Ordinal)) && Device() == -4), "Referenz: Ausgangswert");
                scope.Transmitting = true;
                Fed(() => false, 2500);
                Check(Device() == -4, "Referenz: beim Senden verstellt");
                scope.Transmitting = false;
                Check(Fed(() => Device() is > 20 and < 50, 25000), "Referenz: am Gerät nicht nachgeführt, steht auf " + Device());
                Check(store is { Auto: true, Manual: -4 }, "Referenz: Wert von Hand nicht gemerkt");
                Button(scope, "Auto").PerformClick();
                Check(Until(() => Device() == -4) && store is { Auto: false, Manual: null }, "Referenz: alter Wert nicht zurückgestellt");
                Fed(() => false, 2500);
                Check(Device() == -4, "Referenz: ausgeschaltet, verstellt trotzdem");
                Button(scope, "Auto").PerformClick();
                Check(store.Auto, "Referenz: Automatik nicht wieder an");
                Button(scope, "+").PerformClick();
                Check(Until(() => Device() == -3) && !store.Auto, "Referenz: + schaltet nicht auf Handbetrieb");
            }
            finally { ui.Close(); live.Stop(); form.Close(); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        /// <summary>Leertaste über die echte Nachrichtenschlange, die Eingabe steht dabei in einem Textfeld.</summary>
        private static void Space(LiveAudioPanel panel, TextBox field, SimulatedCivRadio sim)
        {
            bool over = false;
            panel.Key.Over = () => over;
            void Down(bool again = false) { PostMessage(field.Handle, 0x100, 0x20, again ? 0x40390001 : 0x00390001); Application.DoEvents(); }
            void Up() { PostMessage(field.Handle, 0x101, 0x20, unchecked((int)0xC0390001)); Application.DoEvents(); }
            int Keyed() => sim.Written.ToArray().Count(w => w == "1C 00 01");
            bool Ready() => Until(() => !sim.Transmitting && !panel.Sending && panel.Key.Shown == PttKey.State.Ready);

            int before = Keyed();
            Down(); Down(true); Up();
            Check(!Until(() => panel.Key.Shown != PttKey.State.Ready, 300) && field.Text == "  ", "Leertaste: schreibt neben PTT nicht wie gewohnt");
            Down(true); // schon gehalten, dann Zeiger auf PTT bewegt
            over = true;
            Down(true);
            Check(!Until(() => panel.Key.Shown != PttKey.State.Ready, 300) && field.Text == "   ", "Leertaste: sendet durch bloßes Darüberfahren");
            Up();

            Down();
            Check(Until(() => sim.Transmitting), "Leertaste auf PTT: sendet nicht");
            for (int i = 0; i < 20; i++) { Down(true); Thread.Sleep(10); }
            Check(sim.Transmitting && Keyed() == before + 1, "Leertaste: Wiederholung tastet neu");
            Up();
            Check(Ready(), "Leertaste losgelassen: sendet weiter");

            Down();
            Check(Until(() => sim.Transmitting), "Leertaste zum zweiten Mal");
            over = false;
            Check(Ready(), "Zeiger weg: sendet weiter");
            Down(true);
            over = true;
            Down(true);
            Up();
            Check(Ready() && Keyed() == before + 2 && field.Text == "   ", "Leertaste nach dem Verlassen: schreibt oder sendet erneut");

            panel.Key.Press();
            Check(Until(() => sim.Transmitting), "Klick vor der Leertaste");
            Down(); Up();
            Check(Ready() && Keyed() == before + 3, "Leertaste beendet das Senden per Klick nicht");
            over = false;
        }

        /// <summary>Zeile „Relais“: CTCSS wie am Gerät, Rufton ohne Mikrofon, beim Senden gesperrt.</summary>
        private static void RelayRow(LiveAudioPanel panel, SimulatedCivRadio sim, LiveController live)
        {
            void Value(string k, string v) { if (!panel.IsDisposed) panel.BeginInvoke(() => panel.ShowValue(k, v)); }
            live.ValueChanged += Value;
            sim.Mode = CivMode.Fm; sim.FrequencyHz = 145600000;
            var fm = new RadioStatus { Valid = true, Mode = '4', State = '1', Channel = "010", MemoryKey = "010" };
            panel.ShowStatus(fm);
            Check(Until(() => panel.Call.Enabled && panel.Ctcss.Enabled && panel.Tone.Text == "88,5 Hz" && panel.Ctcss.Kind == ButtonKind.Normal), "Relais: Stand des Geräts nicht gezeigt");
            Check(panel.Relay.FromChannel, "Relais: „vom Kanal“ fehlt");
            panel.Ctcss.Press();
            Check(Until(() => sim.Value("16 5D")[0] == 1 && panel.Ctcss.Kind == ButtonKind.Primary) && !panel.Relay.FromChannel, "CTCSS-Knopf schaltet nicht ein");
            panel.Call.Press();
            Check(Until(() => sim.Transmitting && panel.Call.Kind == ButtonKind.Danger && !panel.Ctcss.Enabled && !panel.Tone.Enabled), "Rufton-Knopf ohne Mikrofon sendet nicht");
            Check(Until(() => !sim.Transmitting && !panel.Sending && panel.Key.Shown == PttKey.State.Ready && panel.Call.Kind == ButtonKind.Normal), "Rufton-Knopf: sendet weiter");
            panel.ShowStatus(fm);
            Check(Until(() => panel.Ctcss.Enabled), "CTCSS nach dem Rufton gesperrt");
            panel.Ctcss.Press();
            Check(Until(() => sim.Value("16 5D")[0] == 0 && panel.Ctcss.Kind == ButtonKind.Normal), "CTCSS-Knopf schaltet nicht aus");
            Check(NothingStored(sim), "Relais: Speicher oder Menü geschrieben");
            live.ValueChanged -= Value;
            sim.Mode = CivMode.Usb; sim.FrequencyHz = 14200000;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SetActiveWindow(IntPtr window);

        /// <summary>Prüfung auf einem unsichtbaren Desktop ausführen. Dort ist wie bei gesperrtem Bildschirm kein Fenster im Vordergrund (Form.ActiveForm = null).</summary>
        private static void OnHiddenDesktop(Action test)
        {
            IntPtr desktop = CreateDesktop("TRX-Manager-Selbsttest-" + Environment.ProcessId, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); // GENERIC_ALL
            Check(desktop != IntPtr.Zero, "Unsichtbarer Desktop: nicht angelegt, Fehler " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Check(SetThreadDesktop(desktop), "Unsichtbarer Desktop: nicht gewechselt, Fehler " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                    test();
                }
                catch (Exception ex) { error = new InvalidOperationException("Ohne aktives Fenster: " + ex.Message, ex); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            CloseDesktop(desktop);
            if (error != null) throw error;
        }

        /// <summary>Ein Fenster verliert den Fokus an ein fremdes: Danach ist keines der eigenen aktiv. Das Ereignis wird selbst ausgelöst, Windows schickt es nicht überall.</summary>
        private static void LoseFocus(Form from)
        {
            var foreign = new NativeWindow(); // gehört zu keinem Steuerelement, zählt also wie das Fenster eines anderen Programms
            foreign.CreateHandle(new CreateParams { Caption = "fremd", Style = unchecked((int)0x90000000), Width = 20, Height = 20 }); // WS_POPUP | WS_VISIBLE
            SetActiveWindow(foreign.Handle);
            Check(Form.ActiveForm == null, "fremdes Fenster: ein eigenes ist noch aktiv");
            typeof(Form).GetMethod("OnDeactivate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(from, [EventArgs.Empty]);
            Until(() => false, 50);
            foreign.DestroyHandle();
        }

        /// <summary>DTMF-Tastatur als Karte und im kleinen Fenster: eintippen, senden, sofort senden bei PTT, Stopp.</summary>
        /// <returns>true = Der Wechsel zwischen beiden Fenstern ließ sich prüfen; dafür muss Windows die Fenster aktivieren.</returns>
        private static bool DtmfKeypad()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            IcomNetAudio.Selected = true;
            var sim = Radio(CivMode.Fm, false, 145600000);
            var live = Live(sim);
            LiveFuncStrip.Controller = () => live;
            var sent = new List<short>();
            string Heard() { lock (sent) { string keys = string.Concat(Decode(sent).Select(x => x.Key)); sent.Clear(); return keys; } }
            var microphone = new PcMicrophone((device, token, started, samples) =>
            {
                started(48000);
                while (!token.WaitHandle.WaitOne(10)) samples(Enumerable.Repeat((short)3000, 480).ToArray());
            });
            using var ui = new UiContext(); // das Ende von „Senden“ muss wie im Programm im Fenster-Thread ankommen
            using var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Width = 900, Height = 500 };
            using var panel = new LiveAudioPanel(microphone, () => block => { lock (sent) sent.AddRange(block); }, () => [new AudioInputDevice(3, "Headset")], () => [], new LiveAudioSettings(null), new DtmfMemory(null));
            try
            {
                form.Controls.Add(panel);
                form.Show();
                panel.SetConnected(true);
                void Mode(char mode) { panel.ShowStatus(new RadioStatus { Valid = true, Mode = mode, State = '0' }); Application.DoEvents(); }
                MouseButton Key(char c) => panel.Dtmf.Keys.Single(k => k.Text == c.ToString());
                bool Ready() => Until(() => !sim.Transmitting && !panel.Sending && panel.Key.Shown == PttKey.State.Ready && panel.Dtmf.Send.Kind == ButtonKind.Primary);
                // was das Öffnen und Schließen von Fenstern noch auslöst, erst abarbeiten: Das gehört nicht zum folgenden Senden
                void Settle() => Until(() => false, 50);
                bool switched = false;
                panel.Width = 1110;
                Mode('2');
                Check(Until(() => panel.Key.Enabled && !panel.DtmfKey.Visible && !panel.Dtmf.Visible) && panel.Column(1110) == 555, "DTMF: außerhalb von FM zu sehen");
                Mode('4');
                Check(Until(() => panel.Dtmf.Visible && !panel.DtmfKey.Visible) && panel.Column(1110) < 440, "DTMF: Karte fehlt in FM");
                Check(!panel.Dtmf.Send.Enabled, "DTMF: Senden ohne Folge möglich");
                foreach (char c in "12#") Key(c).Press();
                Check(panel.Dtmf.Code.Text == "12#" && !live.Transmitting && !Until(() => sim.Transmitting, 300), "DTMF: Taste sendet ohne PTT");
                panel.Dtmf.Erase.Press();
                panel.Dtmf.Code.Text += " a-5x";
                Check(panel.Dtmf.Code.Text == "12A5" && Until(() => panel.Dtmf.Send.Enabled), "DTMF: Eingabe nicht bereinigt: " + panel.Dtmf.Code.Text);
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting && panel.Dtmf.Send.Kind == ButtonKind.Danger && !Key('1').Enabled) && Until(() => Key('A').Kind == ButtonKind.Primary), "DTMF: Senden oder Anzeige");
                Check(Ready() && Heard() == "12A5" && Key('1').Enabled && panel.Dtmf.Code.Text == "12A5", "DTMF: falsche Folge gesendet");

                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF vor Stopp");
                panel.Dtmf.Send.Press();
                Check(Ready() && Heard().Length < 4, "DTMF: Stopp");

                panel.Microphone.SelectedIndex = 1;
                panel.Key.Press();
                Check(Until(() => sim.Transmitting && panel.Key.Shown == PttKey.State.Sending), "DTMF: PTT");
                Key('7').Press(); Key('8').Press();
                Check(Until(() => Key('8').Kind == ButtonKind.Primary) && Until(() => Key('8').Kind == ButtonKind.Normal) && sim.Transmitting && panel.Dtmf.Code.Text == "12A5", "DTMF: Taste bei PTT");
                panel.Key.Press();
                Check(Ready() && Heard() == "78", "DTMF: bei PTT falsche Zeichen");

                panel.Width = 860;
                Check(Until(() => panel.DtmfKey.Visible && panel.DtmfKey.Enabled && !panel.Dtmf.Visible) && panel.Column(860) == 430, "DTMF: Knopf im schmalen Fenster fehlt");
                panel.DtmfKey.Press();
                Check(Until(() => panel.DtmfPopup.Visible && panel.Dtmf.Visible) && panel.Dtmf.Code.Text == "12A5" && panel.DtmfPopup.Bottom <= panel.Key.PointToScreen(System.Drawing.Point.Empty).Y + panel.Key.Height + panel.DtmfPopup.Height, "DTMF: kleines Fenster");
                foreach (Control c in panel.Dtmf.Controls) Check(panel.Dtmf.ClientRectangle.Contains(c.Bounds) && panel.DtmfPopup.ClientRectangle.Contains(panel.Dtmf.Bounds), $"DTMF: {c.GetType().Name} „{c.Text}“ ragt heraus");
                Settle();
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF: kleines Fenster sendet nicht");
                Check(Ready() && Heard() == "12A5", "DTMF: aus dem kleinen Fenster falsche Folge");
                if (Form.ActiveForm == panel.DtmfPopup)
                {
                    panel.Dtmf.Send.Press();
                    Check(Until(() => sim.Transmitting), "DTMF vor dem Fensterwechsel");
                    foreach (var next in new Form[] { form, panel.DtmfPopup }) // hin und zurück: weiter senden
                    {
                        next.Activate();
                        bool kept = !Until(() => !sim.Transmitting, 300);
                        switched = Form.ActiveForm == next;
                        if (!switched) break; // ein anderes Programm kam dazwischen
                        Check(kept, "DTMF: Wechsel zwischen Haupt- und kleinem Fenster bricht ab");
                    }
                    Check(Ready() && (Heard() == "12A5" || !switched), "DTMF: nach dem Fensterwechsel falsche Folge");
                }
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF vor dem fremden Fenster");
                LoseFocus(panel.DtmfPopup);
                Check(Ready() && Heard().Length < 4, "DTMF: fremdes Fenster aktiv, sendet weiter");
                Settle();
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF vor dem Schließen");
                panel.DtmfPopup.Close();
                Check(Ready() && !panel.DtmfPopup.Visible && !panel.DtmfPopup.IsDisposed, "DTMF: Fenster geschlossen, sendet weiter");
                panel.DtmfKey.Press();
                Check(Until(() => panel.DtmfPopup.Visible), "DTMF: Fenster öffnet kein zweites Mal");
                panel.Width = 1110;
                Check(Until(() => !panel.DtmfPopup.Visible && panel.Dtmf.Visible && panel.Dtmf.FindForm() == form), "DTMF: im breiten Fenster nicht zurück in die Karte");
                Settle();
                Heard();
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF vor dem Fokusverlust");
                LoseFocus(form);
                Check(Ready() && Heard().Length < 4, "DTMF: Hauptfenster ohne Fokus, sendet weiter");
                Settle();
                panel.Dtmf.Send.Press();
                Check(Until(() => sim.Transmitting), "DTMF vor dem Reiterwechsel");
                panel.Visible = false;
                Check(Until(() => !sim.Transmitting && !live.Transmitting), "DTMF: Reiter gewechselt, sendet weiter");
                Check(NothingStored(sim), "DTMF: Speicher oder Menü geschrieben");
                return switched;
            }
            finally { live.Stop(); form.Close(); }
        }

        private static void AudioPanel()
        {
            RigProfiles.Current = RigProfiles.Ic7110;
            IcomNetAudio.Selected = true;
            var sim = Radio();
            var live = Live(sim);
            LiveFuncStrip.Controller = () => live;
            int open = 0, blocks = 0;
            var microphone = new PcMicrophone((device, token, started, samples) =>
            {
                Interlocked.Increment(ref open);
                started(44100);
                while (!token.WaitHandle.WaitOne(10)) samples(Enumerable.Repeat((short)3000, 441).ToArray());
                Interlocked.Decrement(ref open);
            });
            using var ui = new UiContext();
            using var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Width = 1000, Height = 500 };
            using var field = new TextBox { Dock = DockStyle.Bottom };
            var settings = new LiveAudioSettings(null);
            using var panel = new LiveAudioPanel(microphone, () => _ => Interlocked.Increment(ref blocks), () => [new AudioInputDevice(3, "Headset")], () => [new AudioOutputDevice(2, "Kopfhörer")], settings);
            try
            {
                panel.Dock = DockStyle.Top;
                form.Controls.Add(panel);
                form.Controls.Add(field);
                form.Show();
                foreach (int width in new[] { 1180, 1000, 600, -1180, -1100, -1000, -860, -770, -600, -440 }) // negativ: in FM, mit der Zeile „Relais“
                {
                    form.Width = Math.Abs(width);
                    panel.ShowStatus(new RadioStatus { Valid = true, Mode = width < 0 ? '4' : '2', State = '0' });
                    panel.ShowValue(RelayTone.KindKey, "0");
                    Application.DoEvents();
                    Check(width > 0 || panel.Dtmf.Visible != panel.DtmfKey.Visible, $"Breite {width}: DTMF weder als Karte noch als Knopf");
                    foreach (var card in panel.Controls.Cast<Control>())
                        foreach (Control c in card.Controls) Check(card.ClientRectangle.Contains(c.Bounds), $"Ton am PC, Breite {width}: {c.GetType().Name} ragt aus der Karte");
                    Check(panel.Call.Visible == width < 0 && panel.Ctcss.Visible == width < 0 && panel.Tone.Visible == width < 0, $"Breite {width}: Zeile „Relais“ falsch sichtbar");
                    var shown = panel.Call.Parent!.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0).ToArray();
                    if (width < 0)
                        for (int i = 0; i < shown.Length; i++)
                            for (int k = i + 1; k < shown.Length; k++)
                                Check(!(shown[i] is ModernButton or ModernCombo or PttKey && shown[k] is ModernButton or ModernCombo or PttKey) || !shown[i].Bounds.IntersectsWith(shown[k].Bounds), $"Breite {width}: {shown[i].Text} liegt über {shown[k].Text}");
                }
                form.Width = 1000;
                panel.SetConnected(true);
                RelayRow(panel, sim, live);
                panel.ShowStatus(new RadioStatus { Valid = true, Mode = '2', State = '0' });
                Check(!Until(() => open > 0, 400), "Mikrofon läuft, ohne gewählt zu sein");
                panel.Key.Press();
                Check(!sim.Transmitting && !live.Transmitting, "PTT ohne Mikrofon");
                panel.Microphone.SelectedIndex = 1;
                Check(settings.Microphone == "Headset" && Until(() => open == 1), "Mikrofon läuft nach der Wahl nicht");
                Check(Until(() => panel.Key.Enabled), "PTT gesperrt");
                panel.Key.Press();
                Check(WlanAudioPlayer.Muted && Until(() => sim.Transmitting && blocks > 5 && panel.Key.Shown == PttKey.State.Sending), "PTT angeklickt: sendet nicht");
                Check(!Until(() => !sim.Transmitting, 300), "PTT: Senden endet ohne zweiten Klick");
                panel.Key.Press();
                Check(Until(() => !sim.Transmitting && !panel.Sending && !WlanAudioPlayer.Muted && panel.Key.Shown == PttKey.State.Ready), "PTT zum zweiten Mal angeklickt: sendet weiter");
                Space(panel, field, sim);
                panel.Key.Press();
                Check(Until(() => sim.Transmitting), "PTT zum zweiten Mal");
                Check(panel.StopTransmission() && Until(() => !sim.Transmitting && !live.Transmitting && !WlanAudioPlayer.Muted && panel.Key.Shown == PttKey.State.Ready), "Esc beendet PTT nicht"); // erst dann nimmt die Taste den nächsten Druck an
                panel.Key.Press();
                Check(Until(() => sim.Transmitting), "PTT zum dritten Mal");
                panel.Visible = false; // Reiter gewechselt
                Check(Until(() => !sim.Transmitting && !live.Transmitting && open == 0), "Reiter gewechselt: sendet weiter oder Mikrofon läuft weiter");
            }
            finally { live.Stop(); form.Close(); }
        }
    }
}
