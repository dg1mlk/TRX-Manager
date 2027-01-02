// Selbsttest „Bilder ablegen“: Fehlstarts aussortieren, Dateien nie überschreiben, jedes Ende eines Bildes, voller bzw. fehlender Ordner
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal static class ImageArchiveSelfTest
{
    private const int Rate = 12000;

    internal static bool Run(TextWriter log)
    {
        bool ok = true;
        void Check(bool condition, string what)
        {
            if (condition) return;
            ok = false;
            log.WriteLine("  Bilder ablegen FEHLER: " + what);
        }
        string root = Path.Combine(Path.GetTempPath(), "trx-bilder-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            Proof(Check);
            Files(Check, Path.Combine(root, "Dateien"));
            Page(Check, root);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally { try { Directory.Delete(root, true); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { } }
        log.WriteLine("Bilder ablegen: Fehlstarts, Dateien, Abbruch, Wechsel, Beenden, Fehler " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    // ---------------------------------------------------------------- echtes Bild oder Fehlstart

    private static void Proof(Action<bool, string> check)
    {
        var tests = new (string Name, bool Real, Func<(bool Proven, string Detail)> Run)[]
        {
            ("Rauschen", false, () => Fax(Noise(new double[60 * Rate], 1, 1))),
            ("CW", false, () => Fax(Noise(Tones(60, (t, _) => 1900, (t, n) => Bit(n / 720) ? 1 : 0), .1, 2))),
            ("RTTY", false, () => Fax(Noise(Tones(60, (t, n) => Bit(n / 264) ? 1985 : 1815, (_, _) => 1), .1, 3))),
            ("Karte, gut", true, () => Fax(Noise(Chart(40), .1, 4))),
            ("Karte, 6 dB", true, () => Fax(Noise(Chart(40), Sigma(6), 5))),
            ("Karte, 3 dB", true, () => Fax(Noise(Chart(40), Sigma(3), 6))),
            ("SSTV-Kopf, dann Rauschen", false, () => Sstv(1.0, 6)),
            ("SSTV, nach 20 s weg", true, () => Sstv(20, 6)),
            ("SSTV, schwach", true, () => Sstv(40, 3))
        };
        var results = tests.AsParallel().AsOrdered().Select(t => (t.Name, t.Real, Result: t.Run())).ToArray();
        foreach (var (name, real, result) in results)
            check(result.Proven == real, $"{name}: {(result.Proven ? "gilt als Bild" : "gilt als Fehlstart")} ({result.Detail})");
    }

    private static (bool, string) Fax(short[] audio)
    {
        var engine = new DecoderEngine(new DecoderSelection("FAX", AudioCenterHz: 1900).Settings(Rate));
        bool proven = false;
        int rows = 0, at = 0;
        double most = 0;
        FaxProof? watch = null;
        engine.FaxImageStarted += _ => watch = new FaxProof(false);
        engine.FaxLineReady += row => { rows++; watch!.Add(row); if (rows >= FaxProof.MinRows) most = Math.Max(most, watch.Likeness); };
        engine.ImageProven += () => { proven = true; at = rows; };
        Feed(engine, audio);
        return (proven, $"{rows} Zeilen, erkannt nach {at}, Ähnlichkeit {most:0.00}");
    }

    private static (bool, string) Sstv(double seconds, double db)
    {
        var mode = SstvEncoder.Find("Martin M1")!;
        var clean = SstvEncoder.Audio(mode, SstvEncoderSelfTest.TestPicture(mode.Width, mode.Height), Rate);
        var signal = new double[60 * Rate];
        for (int i = 0; i < (int)(seconds * Rate); i++) signal[i] = clean[i];
        var engine = new DecoderEngine(new DecoderSelection("SSTV").Settings(Rate));
        bool proven = false;
        int starts = 0, rows = 0;
        engine.SstvImageStarted += (_, _, _) => starts++;
        engine.SstvLineReady += (_, _) => rows++;
        engine.ImageProven += () => proven = true;
        Feed(engine, Noise(signal, Sigma(db), 9));
        return (proven && starts > 0, $"{starts} Bilder, {rows} Zeilen");
    }

    private static void Feed(DecoderEngine engine, short[] audio)
    {
        for (int i = 0; i < audio.Length; i += 1024) engine.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
    }

    /// <summary>Rauschen (Effektivwert im ganzen Band bis 6 kHz) für einen Abstand in dB bei einem Ton mit Amplitude 1.</summary>
    private static double Sigma(double db) => Math.Sqrt(.5 / Math.Pow(10, db / 10));

    private static short[] Noise(double[] signal, double sigma, int seed)
    {
        var random = new Random(seed);
        return signal.Select(v => (short)Math.Clamp((v + sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble())) * 6000, -32767, 32767)).ToArray();
    }

    private static bool Bit(int n) => new Random(n * 7919 + 13).NextDouble() < .5;

    private static double[] Tones(double seconds, Func<double, int, double> frequency, Func<double, int, double> level)
    {
        var result = new double[(int)(seconds * Rate)];
        double phase = 0;
        for (int n = 0; n < result.Length; n++)
        {
            phase += 2 * Math.PI * frequency(n / (double)Rate, n) / Rate;
            result[n] = Math.Sin(phase) * level(n / (double)Rate, n);
        }
        return result;
    }

    /// <summary>Wetterkarte ohne Startsignal, mitten im Bild eingeschaltet: weißes Papier mit wenigen dünnen, wandernden Linien, Rand und Schrift.</summary>
    private static double[] Chart(double seconds) => Tones(seconds, (_, n) =>
    {
        int row = n / 6000;
        double x = n % 6000 / 6000.0;
        bool black = x < .02;
        for (int k = 0; k < 6; k++) black |= Math.Abs(x - (.12 + .15 * k + .03 * Math.Sin(row / 25.0 + k))) < .003;
        black |= x is > .7 and < .8 && row % 30 < 12 && Bit((int)(x * 400) + row / 4 * 1000);
        return black ? 1500 : 2300;
    }, (_, _) => 1);

    // ---------------------------------------------------------------- Dateien

    private static void Files(Action<bool, string> check, string folder)
    {
        var time = new DateTimeOffset(2026, 12, 31, 15, 11, 3, TimeSpan.FromHours(1));
        string name = ImageArchive.NameFor(time, "SSTV Martin M1", 14230000);
        check(name == "2026-12-31_14-11-03_UTC_SSTV-Martin-M1_14230kHz", "Dateiname " + name);
        check(ImageArchive.NameFor(time, "Wetterfax", 7878100).EndsWith("_Wetterfax_7878.1kHz", StringComparison.Ordinal) && ImageArchive.NameFor(time, "Wetterfax", 0).EndsWith("_Wetterfax", StringComparison.Ordinal), "Frequenz im Dateinamen");

        var archive = new ImageArchive(folder);
        var results = new List<ImageSaved>();
        archive.Saved += results.Add;
        string[] All() => Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
        void Save(ArchivedImage image, int width, ImageSaving reason, int turns = 0)
        {
            archive.Save(image, new Bitmap(width, 10), turns, reason);
            check(archive.Flush(20000), "Schreiben dauert zu lange");
        }

        var first = new ArchivedImage(name);
        Save(first, 20, ImageSaving.Interim);
        check(results.Count == 0 && All().Length == 1, "Zwischenstand");
        Save(first, 30, ImageSaving.Full);
        check(All().SequenceEqual([name + ".png"]) && SizeOf(first.Path!) == new Size(30, 10), "Fortsetzung in dieselbe Datei");
        check(results is [{ Problem: false, First: true }], "Meldung nach dem Speichern");
        Save(first, 30, ImageSaving.Turned, 1);
        check(All().Length == 1 && SizeOf(first.Path!) == new Size(10, 30), "gedreht");

        // Ein zweites Bild mit demselben Namen (zweites Fenster) überschreibt nichts
        var second = new ArchivedImage(name);
        Save(second, 40, ImageSaving.Full);
        check(All().Length == 2 && SizeOf(first.Path!) == new Size(10, 30) && SizeOf(second.Path!) == new Size(40, 10), "gleicher Name");

        // Vom Benutzer bearbeitet: Drehen lässt die Datei in Ruhe, neue Zeilen kommen in eine weitere
        File.WriteAllText(second.Path!, "bearbeitet");
        string edited = second.Path!;
        Save(second, 40, ImageSaving.Turned, 1);
        check(File.ReadAllText(edited) == "bearbeitet" && All().Length == 2, "bearbeitete Datei beim Drehen");
        Save(second, 50, ImageSaving.Full);
        check(File.ReadAllText(edited) == "bearbeitet" && SizeOf(second.Path!) == new Size(50, 10) && All().Length == 3, "bearbeitete Datei bei neuen Zeilen");
        File.Delete(second.Path!);
        Save(second, 50, ImageSaving.Turned, 1);
        check(All().Length == 2, "gelöschte Datei kommt beim Drehen zurück");

        // In einem anderen Programm geöffnet
        using (File.Open(first.Path!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Save(first, 60, ImageSaving.Interim);
            check(All().Length == 2 && first.Behind, "gesperrte Datei, Zwischenstand");
            Save(first, 60, ImageSaving.Full);
        }
        check(All().Length == 3 && SizeOf(first.Path!) == new Size(60, 10) && !first.Behind, "gesperrte Datei, Bild zu Ende");

        // Ordner nicht anzulegen (eine Datei steht im Weg): einmal melden, nichts liegen lassen, danach geht es wieder
        string blocked = folder + "-gesperrt";
        File.WriteAllText(blocked, "");
        archive = new ImageArchive(blocked);
        results.Clear();
        archive.Saved += results.Add;
        var third = new ArchivedImage(name);
        Save(third, 20, ImageSaving.Full);
        Save(third, 20, ImageSaving.Full);
        check(third.Behind && results is [{ Problem: true, First: true }, { Problem: true, First: false }], "Fehler melden");
        File.Delete(blocked);
        Save(third, 20, ImageSaving.Full);
        check(!third.Behind && third.Path is not null && Directory.GetFiles(blocked).Length == 1 && results[^1] is { Problem: false }, "nach dem Fehler");
    }

    private static Size SizeOf(string path)
    {
        using var bitmap = new Bitmap(path);
        return bitmap.Size;
    }

    // ---------------------------------------------------------------- Reiter Digital: jedes Ende eines Bildes

    private static void Page(Action<bool, string> check, string root)
    {
        int count = 0;
        (DigitalPage Page, Func<string[]> Files) Open(string mode)
        {
            string folder = Path.Combine(root, "Reiter" + ++count);
            Directory.CreateDirectory(folder);
            var archive = new ImageArchive(folder);
            var page = new DigitalPage(new RigControl(() => null)) { Dock = DockStyle.None, Size = new Size(1140, 560), Automatic = false, TestArchive = archive };
            page.TestSelect(mode);
            return (page, () => { archive.Flush(20000); return Directory.GetFiles(folder); });
        }
        var robot = SstvEncoder.Find("Robot 36")!;
        var audio = TxSignal.ToPcm(SstvEncoder.Audio(robot, SstvEncoderSelfTest.TestPicture(robot.Width, robot.Height), Rate), Rate, .5);
        var part = audio[..(12 * Rate)];
        void Hear(DigitalPage page, short[] samples)
        {
            var decoder = page.TestDecoder().Decoder;
            Feed(decoder, samples);
            for (int i = 0; i < 20; i++) page.TestResults();
        }

        var (sstv, files) = Open("SSTV");
        using (sstv)
        {
            Hear(sstv, [.. audio, .. new short[Rate]]);
            check(files() is [var file] && file.Contains("_UTC_SSTV-Robot-36", StringComparison.Ordinal) && SizeOf(file) == new Size(320, 240), "vollständiges SSTV-Bild nicht gespeichert");
            Hear(sstv, part);
            check(files().Length == 1, "laufendes Bild zu früh gespeichert");
            sstv.WatchImage(Environment.TickCount64 + 6000);
            check(files().Length == 2, "Bild ohne weitere Zeilen nicht gespeichert");
            sstv.TurnImage(1);
            sstv.WatchImage(Environment.TickCount64 + 2000);
            check(files().Count(f => SizeOf(f) == new Size(240, 320)) == 1 && files().Length == 2, "Datei nach dem Drehen");
            Hear(sstv, part);
            Hear(sstv, part); // neuer Kopf, bevor das vorige Bild fertig war
            check(files().Length == 3, "abgebrochenes Bild beim nächsten Kopf nicht gespeichert");
            sstv.TestSelect("FT8");
            check(files().Length == 4, "Bild beim Wechsel der Betriebsart nicht gespeichert");
            sstv.TestSelect("SSTV");
            check(files().Length == 4, "Bild doppelt gespeichert");
            Hear(sstv, audio[..(2 * Rate)]);
            sstv.TestSelect("CW");
            check(files().Length == 4, "Fehlstart gespeichert");
            sstv.TestSelect("SSTV");
            Hear(sstv, audio[(10 * Rate)..(20 * Rate)]);
            check(files().Length == 4, "Bild ohne Kopf bei automatischem Verfahren");
            sstv.SstvFormat.SelectedItem = "Robot 36"; // mitten im Bild eingestiegen
            Hear(sstv, audio[(10 * Rate)..(20 * Rate)]);
            sstv.WatchImage(Environment.TickCount64 + 6000);
            check(files().Length == 5, "Bild bei Wahl von Hand nicht empfangen");
            sstv.TestSelect("CW");
            check(sstv.SstvFormat.SelectedIndex == 0, "Wahl von Hand bleibt nach dem Wechsel der Betriebsart");
        }

        (var closing, files) = Open("SSTV");
        Hear(closing, part);
        closing.Dispose();
        check(files().Length == 1, "Bild beim Schließen nicht gespeichert");

        (var fax, files) = Open("FAX");
        using (fax)
        {
            Hear(fax, Noise(Chart(20), .1, 7));
            check(files().Length == 0, "Wetterfax zu früh gespeichert");
            fax.WatchImage(Environment.TickCount64 + 6000);
            check(files() is [var file] && file.Contains("_UTC_Wetterfax", StringComparison.Ordinal) && SizeOf(file) is { Width: 1809, Height: >= 36 }, "Wetterfax nicht gespeichert");
            Hear(fax, Noise(new double[30 * Rate], 1, 8));
            fax.WatchImage(Environment.TickCount64 + 6000);
            check(files().Length == 1, "Rauschen gespeichert");
        }
    }
}
