// Selbsttest: gewählte Dauerbake mitlesen (Bakenseite) – nur erzeugte Töne und ein simuliertes Gerät.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal static class BeaconCwSelfTest
{
    private const int Rate = 48000;

    public static bool Run(TextWriter log)
    {
        try
        {
            FindCall();
            Decode();
            Plan();
            Page();
            log.WriteLine("Baken mitlesen: OK");
            return true;
        }
        catch (Exception ex)
        {
            log.WriteLine("Baken mitlesen FEHLER: " + ex);
            return false;
        }
    }

    private static void Check(bool ok, string text) { if (!ok) throw new InvalidOperationException(text); }

    /// <summary>Rufzeichen im Text finden, auch zeichenweise angeliefert und mit Lücke; Bruchstücke zählen nicht.</summary>
    private static void FindCall()
    {
        var now = DateTime.UtcNow;
        BeaconText Read(string call, string text) { var t = new BeaconText(call); foreach (char c in text) t.Append(c.ToString(), now); return t; }
        Check(Read("DL0IGI", " DL0IGI DL0 IGI JN57MT ? L0IGI ").Count == 2, "Rufzeichen: zählt falsch");
        Check(Read("DL0IGI", "E T DL0IG EE 0IGI TE").Count == 0, "Rufzeichen: Bruchstück gilt als gehört");
        // Nur ganze Rufzeichen: Teil eines längeren oder direkt neben einem unlesbaren Zeichen zählt nicht
        foreach (string other in new[] { "CQ XF5SNX TEST", "XF5SN TEST", "F5SNX TEST", "F5S NX TEST", "F5SN? TEST", "?F5SN TEST" })
            Check(Read("F5SN/B", other).Count == 0, "Rufzeichen: „" + other + "“ gilt als F5SN");
        Check(Read("F5SN/B", "F5 SN/B F5SNF5SN DE F5SN ").Count == 4, "Rufzeichen: Pausen oder fehlende Wortpause");
        // Bestätigt wird erst an der Wortgrenze: nächstes Zeichen oder Ende des Signals
        var open = Read("HB9F", "DE HB9F");
        Check(open.Count == 0, "Rufzeichen: vor der Wortgrenze gezählt");
        open.Break();
        Check(open.Count == 1 && open.LastUtc == now && open.Matches.SequenceEqual([(3, 4)]), "Rufzeichen: am Ende des Signals nicht gezählt");
        // Beim Kürzen darf aus einem längeren Rufzeichen kein passendes werden
        foreach (int lead in Enumerable.Range(0, 7))
        {
            var cut = Read("HB9F", new string('E', lead) + " " + string.Concat(Enumerable.Repeat("XHB9F ", 1000)));
            Check(cut.Count == 0 && cut.Length <= BeaconText.MaxLength, "Rufzeichen: nach dem Kürzen falsch gezählt");
        }
        Check(Read("F5SN/B", "F5SN F5SN/B ").Count == 2, "Rufzeichen: Zusatz /B");
        var one = Read("OE3XAC", "OE3XAC ? OE3XAC ");
        Check(one.Matches.SequenceEqual([(0, 6), (9, 6)]), "Rufzeichen: Fundstellen");
        var longText = new BeaconText("HB9F");
        for (int i = 0; i < 2000; i++) longText.Append("HB9F ", now);
        Check(longText.Count == 2000 && longText.Length <= BeaconText.MaxLength && longText.Matches.All(m => longText.Text.Substring(m.Start, m.Length) == "HB9F"), "Rufzeichen: nach dem Kürzen");
    }

    /// <summary>Baken senden zwischen den Rufzeichen einen langen Dauerstrich: danach darf kein Zeichen fehlen. Rauschen ergibt keinen Text.</summary>
    private static void Decode()
    {
        BeaconText Read(short[] pcm)
        {
            var text = new BeaconText("OE3XAC");
            var receiver = new CwReceiver(Rate);
            receiver.TextDecoded += s => text.Append(s, DateTime.UtcNow);
            for (int i = 0; i < pcm.Length; i += 1024) receiver.Process(pcm[i..Math.Min(pcm.Length, i + 1024)]);
            return text;
        }
        var beacon = Read(Signal("OE3XAC", 6, 4, .05));
        Check(beacon.Count == 4, "Dauerstrich: " + beacon.Count + " von 4 Rufzeichen gelesen: " + beacon.Text);
        // Schwund im Dauerstrich darf keine Zeichen ergeben, und der Text danach muss vollständig sein
        const string message = "DE OE3XAC JN57MT PWR 50W";
        foreach (double seconds in new[] { 5.0, 18 })
        {
            var fading = Read(Signal(message, seconds, 3, .03, .7, .8));
            string expected = string.Join(" ", Enumerable.Repeat(message, 3));
            Check(fading.Text.Trim() == expected, "Dauerstrich mit Schwund, " + seconds + " s: " + fading.Text);
        }
        // Tempo: Langsames CW darf nicht mit doppeltem Tempo gelesen werden (aus Punkten würden Striche)
        foreach (double wpm in new[] { 8.0, 10, 14, 25 })
        {
            var speed = Read(Signal(message, 0, 1, .03, 3, wpm: wpm));
            Check(speed.Text.Trim() == message, wpm + " WpM: " + speed.Text);
        }
        var noise = Read(Signal("", 0, 1, .2, 40));
        Check(noise.Length == 0, "Rauschen ergibt Text: " + noise.Text);
    }

    /// <summary>NCDXF-Baken nach Sendeplan: schwache Signale, verspäteter Ton, falsche Uhr, fremde Zeichen, Stille, Bandwechsel.</summary>
    private static void Plan()
    {
        var begin = new DateTime(2027, 1, 2, 11, 10, 0, DateTimeKind.Utc);
        List<BeaconHearing> Listen(double late, double noise, Func<int, string> sent, Func<double, int> band)
        {
            var slots = new BeaconSlots(Rate);
            var results = new List<BeaconHearing>();
            var tone = new List<short>();
            // Synthesize lässt vor dem Rufzeichen 0,1 s Pause
            for (int i = 0; i < 4; i++) tone.AddRange(sent(i) is { Length: > 0 } call ? BeaconAnalyzer.Synthesize(call, noise, Rate, 600, i + 1)[..(10 * Rate)] : new short[10 * Rate]);
            for (int at = 0; at + 960 <= tone.Count; at += 960)
            {
                double second = (at + 960) / (double)Rate;
                if (slots.Feed(tone.GetRange(at, 960).ToArray(), begin.AddSeconds(second + late), band(second)) is { } result) results.Add(result);
            }
            return results;
        }
        string Scheduled(int i) => BeaconSchedule.OnAir(0, begin.AddSeconds(i * 10 + 1)).Call;
        foreach (var (late, noise) in new[] { (.1, .02), (.9, .9), (-.4, .9) })
        {
            var all = Listen(late, noise, Scheduled, _ => 0);
            Check(all.Count >= 2 && all.All(r => r.Expected && r.Dashes >= 1 && r.Decoded == BeaconSchedule.OnAir(0, r.SlotUtc.AddSeconds(1)).Call),
                "Sendeplan, Ton " + late + " s später: " + string.Join(", ", all.Select(r => r.Decoded + "/" + r.Dashes)));
        }
        var wrong = Listen(.1, .1, _ => "DL1ABC", _ => 0);
        Check(wrong.Count >= 2 && wrong.All(r => !r.Expected && !r.Partial), "fremdes Rufzeichen gilt als Bake");
        var silent = Listen(.1, 0, _ => "", _ => 0);
        Check(silent.Count >= 2 && silent.All(r => r.NoAudio && !r.Heard), "Stille nicht erkannt");
        // Mitten in der Sendung umgestellt: Dieser Schlitz zählt nicht, der nächste gehört zum neuen Band
        var moved = Listen(.1, .02, Scheduled, second => second < 15 ? 0 : 1);
        Check(moved.All(r => r.SlotUtc != begin.AddSeconds(10)) && moved.Any(r => r.Band == 1 && !r.Expected), "Bandwechsel: " + string.Join(", ", moved.Select(r => r.SlotUtc.ToString("ss") + "/" + r.Band)));
        Check(BeaconAnalyzer.PartOf("6 E 3B", "CS3B") && !BeaconAnalyzer.PartOf("6 E 3B", "ZL6B") && !BeaconAnalyzer.PartOf("E T", "CS3B") && !BeaconAnalyzer.PartOf("RR9", "VR2B"), "Teil eines Rufzeichens");
        Check(BeaconPage.HearsTone('3', 0) && !BeaconPage.HearsTone('4', 0) && !BeaconPage.HearsTone('2', 0) && BeaconPage.HearsTone('2', -700), "Betriebsart für den Bakenton");
    }

    private static short[] Signal(string text, double carrier, int rounds, double noise, double silence = 1, double fade = 0, double wpm = 16)
    {
        var random = new Random(5);
        var keyed = text.Length == 0 ? [] : CwEncoder.Audio(text, Rate, 700, wpm);
        float peak = keyed.Length == 0 ? 1 : keyed.Max();
        int solid = (int)(carrier * Rate), pause = (int)(silence * Rate), one = keyed.Length + solid + pause;
        var pcm = new short[one * rounds];
        for (int i = 0; i < pcm.Length; i++)
        {
            int at = i % one;
            double tone = at < keyed.Length ? keyed[at] / peak : at < keyed.Length + solid ? Math.Sin(2 * Math.PI * 700 * at / Rate) : 0;
            // Schwund nur im Dauerstrich, rund alle 2,5 s
            if (at >= keyed.Length) tone *= 1 - fade * (.5 - .5 * Math.Cos(2 * Math.PI * .4 * (at - keyed.Length) / Rate));
            double g = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
            pcm[i] = (short)Math.Clamp((tone * .3 + g * noise) * 32767, -32767, 32767);
        }
        return pcm;
    }

    /// <summary>Bakenseite und Reiter Digital hören zugleich am selben Eingang; Klick, Bakenwechsel, FSK, Verstimmen, Seitenwechsel, Platz.</summary>
    private static void Page()
    {
        using var ui = new UiContext();
        bool network = IcomNetAudio.Selected;
        var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 14074000 };
        var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
        var rig = new RigControl(() => live);
        using var stop = new CancellationTokenSource();
        using var form = new Form { ClientSize = new Size(1500, 700), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
        bool Pump(Func<bool> done, int ms)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { Application.DoEvents(); if (done()) return true; }
            return false;
        }
        var audio = Signal("OE3XAC", 1, 1, .02);
        var quiet = Signal("", 0, 1, .02, 5);
        bool signal = true;
        Task source = Task.CompletedTask;
        try
        {
            IcomNetAudio.Selected = true;
            var digital = new DigitalPage(rig) { Automatic = false, Visible = true };
            var page = new BeaconPage(rig) { AudioInput = () => digital.CurrentInput };
            form.Controls.Add(digital);
            form.Controls.Add(page);
            form.Show();
            digital.Automatic = true;
            live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
            live.Start();
            Check(Pump(() => rig.LastStatus is { Valid: true }, 10000), "keine Gerätedaten");
            source = Task.Run(() =>
            {
                // Anderthalbfaches Tempo; schneller kommt der Decoder im Reiter Digital auf langsamen Rechnern nicht mit
                var clock = Stopwatch.StartNew();
                long sent = 0;
                for (int at = 0; !stop.IsCancellationRequested; Thread.Sleep(5))
                    for (; sent < clock.Elapsed.TotalSeconds * Rate * 1.5; sent += 960, at += 960)
                    {
                        var from = Volatile.Read(ref signal) ? audio : quiet;
                        if (at + 960 > from.Length) at = 0;
                        IcomNetAudio.Publish(from[at..(at + 960)]);
                    }
            });
            Check(Pump(() => digital.Receiving, 5000), "Reiter Digital empfängt nicht");
            digital.Visible = false;
            page.Visible = true;
            page.ApplyTheme();
            Check(!page.Reading, "liest ohne gewählte Bake");
            // Jeder Leser gibt seine Abbruchquelle frei, aber erst am Ende; nochmaliges Beenden schadet nicht
            var reader = new BeaconCwReader();
            for (int i = 0; i < 20; i++)
            {
                reader.Start(DigitalAudioInput.NetworkDevice);
                var held = reader.Source!;
                if (i % 2 == 0) Pump(() => false, 20);
                reader.Stop();
                reader.Stop();
                Check(Pump(() => { try { _ = held.Token; return false; } catch (ObjectDisposedException) { return true; } }, 3000), "Leser gibt seine Abbruchquelle nicht frei");
            }

            // Nur Rauschen: zuhören, aber nichts behaupten
            Volatile.Write(ref signal, false);
            page.ClickBeacon(0, "DL0IGI");
            Check(Pump(() => page.Reading && rig.CurrentFrequencyHz == 28205000, 8000), "Mitlesen beginnt nicht: " + page.CwPanel.StatusText);
            Pump(() => false, 2500);
            Check(page.CwPanel.ShownText.Length == 0 && !page.CwPanel.Good, "Rauschen: " + page.CwPanel.ShownText);
            // Eine andere Bake ist zu hören: Text ja, „erkannt“ nein
            Volatile.Write(ref signal, true);
            Check(Pump(() => page.CwPanel.ShownText.Contains("OE3XAC", StringComparison.Ordinal), 30000), "kein Text: " + page.CwPanel.StatusText + " / " + page.CwPanel.ShownText);
            Check(!page.CwPanel.Good, "fremdes Rufzeichen gilt als gehört");
            // Wechsel: Text beginnt neu, das richtige Rufzeichen wird erkannt
            page.ClickBeacon(0, "OE3XAC");
            Check(page.CwPanel.ShownText.Length == 0 && !page.CwPanel.Good, "Text der vorigen Bake bleibt stehen");
            Check(Pump(() => page.CwPanel.Good, 30000), "Rufzeichen nicht erkannt: " + page.CwPanel.ShownText);
            Check(digital.Receiving, "Reiter Digital empfängt nicht mehr");
            // Verstimmt: aufhören, Text bleibt
            rig.Tune(28300000, "CW-U");
            Check(Pump(() => !page.Reading, 8000) && page.CwPanel.ShownText.Length > 0, "liest auf fremder Frequenz weiter");
            // Reiter gewechselt und zurück
            page.ClickBeacon(0, "OE3XAC");
            Check(Pump(() => page.Reading, 8000), "liest nach erneutem Klick nicht");
            page.Visible = false;
            Check(!page.Reading && !Pump(() => !digital.Receiving, 700), "Seitenwechsel: Mitlesen läuft weiter oder Digital endet");
            page.Visible = true;
            Check(Pump(() => page.Reading, 8000), "liest nach der Rückkehr nicht");
            // FSK: nicht lesen
            page.ClickBeacon(0, "5B4CY");
            Check(!Pump(() => page.Reading, 1500) && page.CwPanel.ShownText.Length == 0 && page.CwPanel.StatusText.Contains("FSK", StringComparison.Ordinal), "FSK: " + page.CwPanel.StatusText);

            // NCDXF-Bake: Die Auswertung geht mit, wenn im Reiter Digital der Toneingang wechselt
            // Vorher steht das Gerät woanders: Das Band sieht nicht gewählt aus, die Zeile nennt den Grund, ihre Schaltfläche stellt ein
            page.ShowBand(0);
            Check(Pump(() => page.StateButton.Visible && !page.BandLit(0) && page.StateText == L.F("Es wird nicht mitgehört: Das Gerät steht auf {0} MHz.", (rig.CurrentFrequencyHz / 1e6).ToString("0.000")), 5000), "Hinweis fehlt: " + page.StateText);
            page.StateButton.PerformClick();
            Check(Pump(() => rig.CurrentFrequencyHz == BeaconSchedule.FrequenciesHz[0] && !page.StateButton.Visible && page.BandLit(0), 8000), "Schaltfläche stellt nicht ein: " + page.StateText);
            rig.Tune(BeaconSchedule.FrequenciesHz[0], "FM");
            Check(Pump(() => page.StateButton.Visible && page.StateText.Contains("CW", StringComparison.Ordinal), 8000), "Hinweis auf die Betriebsart fehlt: " + page.StateText);
            page.StateButton.PerformClick();
            Check(Pump(() => page.StateText == L.T("Hört mit. Nach jeder Sendung steht das Ergebnis in der Spalte „Gehört“."), 8000), "hört nicht mit: " + page.StateText);
            // Am Gerät auf eine andere Bakenfrequenz gedreht: Die Ansicht geht mit
            rig.Tune(BeaconSchedule.FrequenciesHz[2], "CW-U");
            Check(Pump(() => page.BandLit(2) && !page.BandLit(0), 8000), "Ansicht folgt dem Gerät nicht");
            rig.Tune(BeaconSchedule.FrequenciesHz[0], "CW-U");
            Check(Pump(() => page.ListeningTo == DigitalAudioInput.NetworkDevice, 8000), "NCDXF-Auswertung beginnt nicht");
            var other = DigitalAudioInput.NetworkDevice with { Name = "anderer Eingang" };
            page.AudioInput = () => other;
            Check(Pump(() => page.ListeningTo == other, 12000), "NCDXF-Auswertung bleibt am alten Toneingang");
            page.AudioInput = () => null;
            Check(Pump(() => page.ListeningTo == null, 12000), "NCDXF-Auswertung läuft ohne Toneingang weiter");

            // Platz: gegen die tatsächliche Fenstergröße prüfen, Windows begrenzt sie auf den Bildschirm
            foreach (int width in new[] { 1500, 1200, 880 })
            {
                form.ClientSize = new Size(width, form.ClientSize.Height);
                Application.DoEvents();
                int whole = page.CwPanel.Parent!.ClientSize.Width;
                Check(page.CwPanel.Strip ? page.TableWidth == whole : page.TableWidth >= BeaconCwPanel.TableWidth, $"Tabelle {page.TableWidth} von {whole}");
            }
        }
        finally
        {
            stop.Cancel();
            source.Wait(2000);
            live.Stop();
            form.Close();
            IcomNetAudio.Selected = network;
        }
    }
}
