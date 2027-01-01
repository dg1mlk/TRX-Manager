using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace Ft991aBackup
{
    /// <summary>
    /// Hält Rechner und Bildschirm wach, solange das Objekt lebt (Wunsch DG1MLK 2026-12-31: vom Programmstart bis zum Ende). Die Energieoptionen von Windows bleiben
    /// unverändert; endet das Programm, auch durch einen Absturz, gibt Windows die Anforderung selbst frei. Jedes Programmfenster hat seine eigene.
    /// Deckel, Ein/Aus-Taste und „Energie sparen“ von Hand gehen vor: Windows beendet dabei die Anforderung. Deshalb wird sie erneuert, sobald der Bildschirm wieder
    /// angeht oder der Rechner aufwacht. Nicht nach der Uhr erneuern: Das hielte ein zugeklapptes Notebook in der Tasche wach.
    /// </summary>
    internal sealed class KeepAwake : NativeWindow, IDisposable
    {
        private const int WmPowerBroadcast = 0x0218, ResumeSuspend = 0x0007, PowerSettingChange = 0x8013;
        private const int DisplayRequired = 0, SystemRequired = 1;
        private static readonly Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

        private SafeFileHandle request;
        private IntPtr notification;

        /// <summary>Wie oft die Anforderung gestellt wurde (Selbsttest).</summary>
        internal int Requests { get; private set; }

        public KeepAwake()
        {
            Renew();
            CreateHandle(new CreateParams()); // eigenes unsichtbares Fenster der obersten Ebene, nur solche bekommen WM_POWERBROADCAST
            var id = ConsoleDisplayState;
            notification = RegisterPowerSettingNotification(Handle, ref id, 0);
        }

        /// <summary>Neue Anforderung stellen, erst danach die alte freigeben. Lehnt Windows die neue ab, bleibt die alte.</summary>
        private void Renew()
        {
            var fresh = Create(L.T("TRX Manager läuft"));
            if (fresh == null) return;
            request?.Dispose();
            request = fresh;
            Requests++;
        }

        private static SafeFileHandle Create(string reason)
        {
            IntPtr text = Marshal.StringToHGlobalUni(reason);
            try
            {
                var context = new ReasonContext { Flags = 1, Text = text }; // 1 = einfacher Text, zu sehen mit „powercfg /requests“
                var handle = PowerCreateRequest(ref context);
                if (handle.IsInvalid) { handle.Dispose(); return null; }
                // Der Bildschirm allein genügt nicht: Laut Microsoft gehören beide Anforderungen zusammen
                bool system = PowerSetRequest(handle, SystemRequired), display = PowerSetRequest(handle, DisplayRequired);
                if (system || display) return handle;
                handle.Dispose();
                return null;
            }
            finally { Marshal.FreeHGlobal(text); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmPowerBroadcast)
            {
                int what = (int)m.WParam;
                if (what == ResumeSuspend || (what == PowerSettingChange && DisplayTurnedOn(m.LParam))) Renew();
            }
            base.WndProc(ref m);
        }

        /// <summary>POWERBROADCAST_SETTING: Guid, Länge, Wert (0 aus, 1 an, 2 gedimmt).</summary>
        private static bool DisplayTurnedOn(IntPtr setting) =>
            setting != IntPtr.Zero && Marshal.PtrToStructure<Guid>(setting) == ConsoleDisplayState && Marshal.ReadInt32(setting, 20) == 1;

        public void Dispose()
        {
            if (notification != IntPtr.Zero) { UnregisterPowerSettingNotification(notification); notification = IntPtr.Zero; }
            if (Handle != IntPtr.Zero) DestroyHandle();
            request?.Dispose();
            request = null;
        }

        /// <summary>REASON_CONTEXT; die beiden letzten Felder füllen die Union auf ihre volle Größe.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct ReasonContext { public uint Version, Flags; public IntPtr Text, Unused1, Unused2; }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle PowerCreateRequest(ref ReasonContext context);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PowerSetRequest(SafeFileHandle request, int type);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
    }
}
