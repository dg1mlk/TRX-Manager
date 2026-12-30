// Selbsttest: Die Statuszeile im Reiter Digital zeigt nur Texte der gewählten Betriebsart.
#nullable enable
using System;
using System.IO;
using System.Linq;

namespace Ft991aBackup.Digital;

internal static class StatusTextSelfTest
{
    private static readonly string[] Modes = ["AUTO", "CW", "RTTY", "FAX", "SSTV", "WSPR", "FT8", "FT4", "JS8", "PSK31", "MFSK", "OLIVIA"];

    internal static bool Run(TextWriter output)
    {
        try
        {
            int changes = EveryChange();
            Reception();
            output.WriteLine($"Statuszeile digital: {changes} Wechsel der Betriebsart, nur eigene Texte OK");
            return true;
        }
        catch (Exception ex)
        {
            output.WriteLine("Statuszeile digital: FEHLER " + ex);
            return false;
        }
    }

    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    private static DigitalPage Page() => new(new RigControl(() => null)) { Automatic = false };

    /// <summary>Jede Betriebsart nach jeder anderen: Weder der stehende noch ein verspäteter Text der vorherigen darf erscheinen.</summary>
    private static int EveryChange()
    {
        using var page = Page();
        page.TestDecoder(); // Empfang läuft
        string idle = page.StatusText;
        Check(idle.Length > 0, "kein Text zum laufenden Empfang");
        int changes = 0;
        foreach (string from in Modes)
            foreach (string to in Modes.Where(m => m != from))
            {
                string change = $"{from} nach {to}";
                page.TestSelect(from);
                var (decoder, status) = page.TestDecoder();
                // Der echte Decoder meldet sich, wo er es bei Stille tut (WSPR, FT8, FT4), sonst ein Text auf demselben Weg
                decoder.Process(new short[12000]);
                page.TestResults();
                if (from is "WSPR" or "FT8" or "FT4") Check(page.StatusText.StartsWith(from, StringComparison.Ordinal), $"{from}: Decoder meldet „{page.StatusText}“");
                status("alt " + from);
                page.TestResults();
                Check(page.StatusText == "alt " + from, $"{from}: eigener Text fehlt, dort steht „{page.StatusText}“");

                status("wartend " + from); // schon gemeldet, aber noch nicht angezeigt
                page.TestSelect(to);
                string after = page.StatusText;
                Check(to == "JS8" ? after.StartsWith("JS8", StringComparison.Ordinal) : after == idle, $"{change}: Statuszeile „{after}“");
                // Eine Auswertung läuft im Hintergrund noch zu Ende und meldet sich erst nach dem Wechsel
                status("verspätet " + from);
                decoder.Process(new short[12000]);
                page.TestResults();
                Check(page.StatusText == after, $"{change}: verspäteter Text „{page.StatusText}“");

                page.TestDecoder().Status("neu " + to);
                page.TestResults();
                Check(page.StatusText == "neu " + to, $"{change}: neuer Text fehlt, dort steht „{page.StatusText}“");
                changes++;
            }
        return changes;
    }

    /// <summary>Meldungen zum Empfang selbst gelten für jede Betriebsart und überstehen den Wechsel.</summary>
    private static void Reception()
    {
        using var page = Page();
        page.TestSelect("WSPR");
        page.TestDecoder().Status("alt WSPR");
        page.TestResults();
        page.TestSilence(true);
        string silent = page.StatusText;
        Check(silent != "alt WSPR", "fehlender Ton nicht gemeldet");
        page.TestSelect("SSTV");
        Check(page.StatusText == silent, $"„Kein Ton“ geht beim Wechsel verloren, dort steht „{page.StatusText}“");
        page.TestSilence(false);
        Check(page.StatusText != silent && !page.StatusText.Contains("WSPR", StringComparison.Ordinal), $"nach der Pause „{page.StatusText}“");
    }
}
