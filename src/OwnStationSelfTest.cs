#nullable enable
using System;
using System.IO;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Selbsttest „Eigene Station“: Prüfung der Eingaben, Rückfrage beim Senden ohne Rufzeichen, danach kein Senden von selbst.</summary>
    internal static class OwnStationSelfTest
    {
        private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        internal static bool Run(TextWriter output)
        {
            var ask = OwnStation.Ask;
            string call = TxGuard.Callsign;
            try
            {
                Fields();
                if (OperatingSystem.IsWindows()) Asked();
                output.WriteLine("Eigene Station: Eingaben, Rückfrage beim Senden OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Eigene Station: FEHLER " + ex); return false; }
            finally { OwnStation.Ask = ask; TxGuard.SetCallsign(call); }
        }

        private static void Fields()
        {
            using var d = new OwnStationDialog("", "");
            Check(d.Apply.Enabled, "leere Angaben müssen erlaubt sein");
            foreach (var (call, locator, ok) in new[] { ("DL0TST", "", true), ("DL0TST-2", "JO31", true), ("DL0TST/P", "JO31NE", true), ("DL", "", false), ("DL0TST", "JO3", false), ("DL0TST", "XX99", false), ("", "JO31", true) })
            {
                d.Call.Text = call; d.Locator.Text = locator;
                Check(d.Apply.Enabled == ok, $"„{call}“, „{locator}“: Übernehmen {(ok ? "gesperrt" : "erlaubt")}");
            }
        }

        private static void Asked()
        {
            int asked = 0;
            TxGuard.SetCallsign("");
            using var page = new Digital.DigitalPage(new RigControl(() => null)) { Automatic = false };
            page.TestSelect("FT8");
            var bar = page.TransmitBar;
            string locked = bar.StatusText;

            OwnStation.Ask = () => { asked++; return false; }; // abgebrochen
            bar.SendPrepared();
            Check(asked == 1 && bar.StatusText == locked && !bar.Active, "Senden ohne Rufzeichen: keine Rückfrage oder Hinweis fehlt");
            Check(!bar.CheckReady() && asked == 1, "Klick auf eine Meldung darf kein Fenster öffnen");

            OwnStation.Ask = () => { asked++; TxGuard.SetCallsign("DL0TST"); return true; };
            bar.PressStatus();
            Check(asked == 2 && bar.StatusText != locked, "Klick auf den Hinweis fragt nicht nach dem Rufzeichen");
            Check(!bar.Active, "nach der Eingabe wird von selbst gesendet");
            bar.PressStatus();
            Check(asked == 2, "Hinweis bleibt anklickbar, obwohl nichts mehr fehlt");
        }
    }
}
