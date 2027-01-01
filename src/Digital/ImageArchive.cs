// Empfangene Bilder (Wetterfax, SSTV) von selbst als PNG ablegen: im Hintergrund, ohne etwas zu überschreiben, was nicht von hier stammt
#nullable enable
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Anlass des Speicherns; davon hängt ab, was geschieht, wenn die vorhandene Datei nicht mehr die eigene ist.</summary>
internal enum ImageSaving
{
    /// <summary>Zwischenstand eines laufenden Bildes: Klappt es nicht, folgt später der nächste.</summary>
    Interim,
    /// <summary>Alles bisher Empfangene. Ist die eigene Datei verändert, gelöscht oder gesperrt, entsteht eine weitere.</summary>
    Full,
    /// <summary>Nur gedreht: Eine veränderte oder gelöschte Datei bleibt, wie sie ist.</summary>
    Turned
}

/// <summary>Ein empfangenes Bild und seine Datei. Path und Stamp gehören dem Schreibvorgang im Hintergrund.</summary>
internal sealed class ArchivedImage(string name)
{
    internal string Name { get; } = name;
    internal volatile string? Path;
    /// <summary>Zeit und Größe der Datei nach dem eigenen Schreiben; weicht sie ab, hat sie jemand verändert.</summary>
    internal (DateTime, long) Stamp;
    /// <summary>Der letzte Stand ist nicht in der Datei angekommen.</summary>
    internal volatile bool Behind;
    internal bool Announced, Complained;
}

/// <summary>Ergebnis für Statuszeile und Protokoll, kommt aus dem Hintergrund.</summary>
internal sealed record ImageSaved(ArchivedImage Image, string Text, bool Problem, bool First);

internal sealed class ImageArchive(string folder)
{
    private readonly object gate = new();
    private Task queue = Task.CompletedTask;

    internal string Folder { get; } = folder;
    internal event Action<ImageSaved>? Saved;

    /// <summary>Bilder\TRX-Manager; ohne Bilderordner neben den Sicherungen.</summary>
    internal static string DefaultFolder
    {
        get
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            return pictures.Length > 0 ? Path.Combine(pictures, AppPaths.Folder) : Path.Combine(AppPaths.Documents, "Bilder");
        }
    }

    /// <summary>„2026-12-31_15-11-03_UTC_SSTV-Martin-M1_14230kHz“: sortiert sich nach Zeit; ohne bekannte Frequenz fehlt sie.</summary>
    internal static string NameFor(DateTimeOffset start, string mode, long frequencyHz)
    {
        string name = start.UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_UTC_" + mode.Replace(' ', '-');
        if (frequencyHz > 0) name += "_" + (frequencyHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + "kHz";
        return string.Concat(name.Split(Path.GetInvalidFileNameChars()));
    }

    /// <summary>Bild einreihen; es gehört danach dem Archiv.</summary>
    internal void Save(ArchivedImage image, Bitmap bitmap, int turns, ImageSaving reason)
    {
        lock (gate) queue = queue.ContinueWith(_ => Write(image, bitmap, turns, reason), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>Wartet, bis alles geschrieben ist (beim Beenden).</summary>
    internal bool Flush(int milliseconds)
    {
        Task last;
        lock (gate) last = queue;
        return last.Wait(milliseconds);
    }

    private void Write(ArchivedImage image, Bitmap bitmap, int turns, ImageSaving reason)
    {
        ImageSaved? result = null;
        try
        {
            using var data = new MemoryStream();
            using (bitmap)
            {
                bitmap.RotateFlip((RotateFlipType)(turns & 3)); // Rotate90FlipNone = 1 … Rotate270FlipNone = 3
                bitmap.Save(data, ImageFormat.Png);
            }
            if (!Store(image, data, reason)) return;
            image.Behind = image.Complained = false;
            if (reason == ImageSaving.Interim) return;
            result = new ImageSaved(image, L.F("Bild gespeichert: {0}", Path.GetFileName(image.Path)), false, !image.Announced);
            image.Announced = true;
        }
        catch (Exception ex) // GDI+ und Dateisystem werfen sehr Verschiedenes; der Empfang läuft in jedem Fall weiter
        {
            image.Behind = true;
            if (reason == ImageSaving.Interim && SafeFile.IsFileError(ex) && image.Path is not null) return; // die Datei ist gerade in Benutzung
            result = new ImageSaved(image, L.T("Bild konnte nicht gespeichert werden.") + " " + ex.Message, true, !image.Complained);
            image.Complained = true;
        }
        Saved?.Invoke(result);
    }

    /// <summary>false = absichtlich nichts geschrieben.</summary>
    private bool Store(ArchivedImage image, MemoryStream data, ImageSaving reason)
    {
        bool own = image.Path is { } known && StampOf(known) == image.Stamp;
        if (reason == ImageSaving.Turned && !own && image.Path is not null) return false;
        Directory.CreateDirectory(Folder);
        string temporary = Path.Combine(Folder, image.Name + "." + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                data.WriteTo(file);
                file.Flush(true);
            }
            if (own)
            {
                try
                {
                    File.Move(temporary, image.Path!, true);
                    image.Stamp = StampOf(image.Path!);
                    return true;
                }
                catch (Exception ex) when (SafeFile.IsFileError(ex) && reason == ImageSaving.Full) { } // in einem anderen Programm offen: daneben ablegen
            }
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(Folder, image.Name + (number == 1 ? "" : $"_{number}") + ".png");
                if (File.Exists(path)) continue;
                try { File.Move(temporary, path); } // ersetzt nie; ein zweites Programmfenster kann schneller gewesen sein
                catch (IOException) when (File.Exists(path)) { continue; }
                image.Stamp = StampOf(path);
                image.Path = path;
                return true;
            }
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            throw;
        }
    }

    private static (DateTime, long) StampOf(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? (info.LastWriteTimeUtc, info.Length) : default;
    }

    /// <summary>Ordner im Explorer öffnen, mit dem Bild ausgewählt, falls es schon eine Datei hat.</summary>
    internal void Open(ArchivedImage? image)
    {
        if (image?.Path is { } path && File.Exists(path))
        {
            Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
            return;
        }
        Directory.CreateDirectory(Folder);
        Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true })?.Dispose();
    }
}

/// <summary>
/// Entscheidet, ob ein begonnenes Wetterfax wirklich eines ist: Benachbarte Zeilen einer Karte oder eines Fotos ähneln sich, Rauschen, Sprache
/// und andere Aussendungen nicht. Nach erkannter Phasenlage genügt die Zahl der Zeilen.
/// </summary>
internal sealed class FaxProof(bool phased)
{
    internal const int MinRows = 20;
    private const double MinLikeness = .15;
    private byte[]? last;
    private int rows;
    private double likeness;

    /// <summary>Ähnlichkeit der letzten rund 30 Zeilen mit ihrer jeweiligen Vorgängerin (0 = keine, 1 = gleich).</summary>
    internal double Likeness => likeness;
    internal bool Proven { get; private set; }

    /// <summary>true = mit dieser Zeile steht es fest (nur einmal).</summary>
    internal bool Add(byte[] row)
    {
        if (Proven) return false;
        if (last is { } before && before.Length == row.Length) likeness += (Correlation(before, row) - likeness) / Math.Min(++rows, 30);
        last = row;
        return Proven = rows >= MinRows && (phased || likeness > MinLikeness);
    }

    /// <summary>Gleichförmige Zeilen (leeres Papier, Dauerträger) sagen nichts aus und zählen als 0.</summary>
    private static double Correlation(byte[] a, byte[] b)
    {
        double meanA = a.Average(v => (double)v), meanB = b.Average(v => (double)v), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double x = a[i] - meanA, y = b[i] - meanB;
            ab += x * y;
            aa += x * x;
            bb += y * y;
        }
        double least = 4.0 * a.Length;
        return aa < least || bb < least ? 0 : ab / Math.Sqrt(aa * bb);
    }
}

/// <summary>Dasselbe für SSTV: Es zählen Zeilen, deren Synchronimpuls wirklich zu messen war. Im Rauschen gelingt das nur vereinzelt.</summary>
internal sealed class SstvProof
{
    internal const int MinSyncs = 12;
    private int balance;
    private bool proven;

    internal bool Add(bool synced)
    {
        if (proven) return false;
        balance = Math.Max(0, balance + (synced ? 1 : -1));
        return proven = balance >= MinSyncs;
    }
}
