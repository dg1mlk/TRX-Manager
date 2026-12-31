using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Ft991aBackup
{
    /// <summary>
    /// Wachhalten: Windows selbst fragen („powercfg /requests“), ob die Anforderungen für Bildschirm und System bestehen und danach wieder weg sind.
    /// Die Abfrage verlangt Administratorrechte; auf GitHub sind sie da, sonst entfällt dieser Teil mit einem Hinweis.
    /// </summary>
    internal static class KeepAwakeSelfTest
    {
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        internal static bool Run(TextWriter o)
        {
            bool ok = true;
            void Check(string what, bool good) { if (!good) o.WriteLine("Wachhalten FEHLER: " + what); ok &= good; }

            var before = Active();
            if (before == null)
            {
                o.WriteLine("Wachhalten: Anforderungen nicht abfragbar (keine Administratorrechte)");
                Check("auf GitHub muss die Abfrage gehen", Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true");
            }
            using (var awake = new KeepAwake())
            {
                Check("Anforderung gestellt", awake.Requests >= 1);
                if (before is { } b) Check("Bildschirm und System angefordert", Active() == (b.Display + 1, b.System + 1));

                int n = awake.Requests;
                SendMessage(awake.Handle, 0x0218, 0x0007, IntPtr.Zero); // aufgewacht
                Check("nach dem Aufwachen erneuert", awake.Requests == n + 1);
                Display(awake.Handle, 0);
                Check("Bildschirm aus: nicht erneuert", awake.Requests == n + 1);
                Display(awake.Handle, 1);
                Check("Bildschirm an: erneuert", awake.Requests == n + 2);
                if (before is { } c) Check("nach dem Erneuern genau eine Anforderung", Active() == (c.Display + 1, c.System + 1));
            }
            if (before != null) Check("am Ende freigegeben", Active() == before);
            o.WriteLine("Wachhalten: " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Display(IntPtr window, int state)
        {
            IntPtr data = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.StructureToPtr(new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"), data, false);
                Marshal.WriteInt32(data, 16, 4);
                Marshal.WriteInt32(data, 20, state);
                SendMessage(window, 0x0218, 0x8013, data);
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        /// <summary>Anforderungen dieses Programms je Abschnitt; null, wenn Windows die Auskunft verweigert.</summary>
        private static (int Display, int System)? Active()
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/requests") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            string text;
            try
            {
                using var p = Process.Start(psi);
                text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) return null;
            }
            catch (Win32Exception) { return null; }
            if (!text.Contains("DISPLAY:") || !text.Contains("SYSTEM:")) return null;
            string exe = "\\" + Path.GetFileName(Environment.ProcessPath), section = "";
            int display = 0, system = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.EndsWith(':') && !line.Contains(' ')) section = line;
                else if (!line.EndsWith(exe, StringComparison.OrdinalIgnoreCase)) continue;
                else if (section == "DISPLAY:") display++;
                else if (section == "SYSTEM:") system++;
            }
            return (display, system);
        }
    }
}
