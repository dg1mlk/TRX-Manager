// Mehrere Änderungen an einem Behälter auf einmal zeigen statt jeden Zwischenstand zu zeichnen.
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Solange das Objekt lebt, zeichnet Windows den Behälter und alles darin nicht neu; der bisherige Inhalt bleibt stehen.
    /// Danach erscheint der fertige Stand in einem Zug. Nur für Behälter, die selbst sichtbar bleiben: Windows vermerkt das
    /// Anhalten in derselben Kennung wie „sichtbar“. Verschachtelt gilt die äußerste Pause.
    /// </summary>
    internal sealed class RedrawPause : IDisposable
    {
        private const int WM_SETREDRAW = 0x000B;
        private const uint Invalidate = 0x1, Erase = 0x4, AllChildren = 0x80, UpdateNow = 0x100, Frame = 0x400;

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, uint flags);

        [ThreadStatic] private static HashSet<Control>? paused; // je Oberflächen-Thread
        private Control? area;

        public RedrawPause(Control area)
        {
            if (!area.IsHandleCreated || !area.Visible) return; // noch nichts zu sehen
            paused ??= new HashSet<Control>();
            for (Control? c = area; c != null; c = c.Parent) if (paused.Contains(c)) return; // schon angehalten
            paused.Add(area);
            this.area = area;
            SendMessage(area.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }

        public void Dispose()
        {
            var a = area;
            area = null;
            if (a == null) return;
            paused!.Remove(a);
            if (a.IsDisposed || !a.IsHandleCreated) return;
            SendMessage(a.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(a.Handle, IntPtr.Zero, IntPtr.Zero, Invalidate | Erase | AllChildren | UpdateNow | Frame);
        }
    }
}
