using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Gibt den Empfangston, der über WLAN vom IC-705/IC-7110 kommt, auf dem Standard-Wiedergabegerät des PCs aus
    /// (waveOut, 48 kHz, 16 Bit mono). Nur Wiedergabe – es wird nichts zum Gerät gesendet.
    /// </summary>
    public static class WlanAudioPlayer
    {
        private static Thread worker;
        private static volatile bool running;
        private static readonly Queue<short[]> queue = new Queue<short[]>();
        private static readonly AutoResetEvent signal = new AutoResetEvent(false);

        public static bool Running { get { return running; } }
        /// <summary>Wiedergabe gestartet oder beendet (für die Knöpfe; kommt im aufrufenden Thread).</summary>
        public static event System.Action StateChanged;
        /// <summary>Lautstärke 0–100 % (nur im Programm, ändert nichts am Gerät).</summary>
        public static volatile int Volume = 80;

        public static void Start()
        {
            if (running) return;
            running = true;
            lock (queue) queue.Clear();
            IcomNetAudio.Samples += OnSamples;
            worker = new Thread(Run) { IsBackground = true, Name = "WLAN-Ton Wiedergabe" };
            worker.Start();
            var h = StateChanged; if (h != null) h();
        }

        public static void Stop()
        {
            if (!running) return;
            running = false;
            IcomNetAudio.Samples -= OnSamples;
            signal.Set();
            if (worker != null) worker.Join(1000);
            worker = null;
            var h = StateChanged; if (h != null) h();
        }

        private static void OnSamples(short[] pcm)
        {
            lock (queue)
            {
                if (queue.Count > 50) queue.Dequeue(); // Wiedergabe hängt hinterher: Ältestes verwerfen statt Verzögerung aufbauen
                queue.Enqueue(pcm);
            }
            signal.Set();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort Align, Bits, Extra; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr h, int dev, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr h);

        private const int WaveMapper = -1, CallbackNull = 0, WhdrDone = 1;
        private const int Buffers = 8, BufferSamples = 1920; // 8 × 40 ms

        private static void Run()
        {
            var fmt = new WaveFormat { Tag = 1, Channels = 1, Rate = IcomNetAudio.SampleRate, BytesPerSec = IcomNetAudio.SampleRate * 2, Align = 2, Bits = 16 };
            IntPtr h;
            if (waveOutOpen(out h, WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, CallbackNull) != 0) { running = false; IcomNetAudio.Samples -= OnSamples; return; }
            int hdrSize = Marshal.SizeOf<WaveHeader>();
            var hdrs = new IntPtr[Buffers];
            var datas = new IntPtr[Buffers];
            var busy = new bool[Buffers];
            for (int i = 0; i < Buffers; i++)
            {
                datas[i] = Marshal.AllocHGlobal(BufferSamples * 2);
                hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                Marshal.StructureToPtr(new WaveHeader { Data = datas[i], Length = BufferSamples * 2 }, hdrs[i], false);
                waveOutPrepareHeader(h, hdrs[i], hdrSize);
            }
            var pending = new List<short>(BufferSamples * 2);
            var chunk = new short[BufferSamples];
            try
            {
                while (running)
                {
                    signal.WaitOne(20);
                    lock (queue) while (queue.Count > 0) pending.AddRange(queue.Dequeue());
                    // fertige Puffer wieder freigeben
                    for (int i = 0; i < Buffers; i++)
                        if (busy[i] && (Marshal.PtrToStructure<WaveHeader>(hdrs[i]).Flags & WhdrDone) != 0) busy[i] = false;
                    while (pending.Count >= BufferSamples)
                    {
                        int free = Array.IndexOf(busy, false);
                        if (free < 0) break;
                        pending.CopyTo(0, chunk, 0, BufferSamples);
                        pending.RemoveRange(0, BufferSamples);
                        int vol = Math.Max(0, Math.Min(100, Volume));
                        if (vol != 100) for (int k = 0; k < chunk.Length; k++) chunk[k] = (short)(chunk[k] * vol / 100);
                        Marshal.Copy(chunk, 0, datas[free], BufferSamples);
                        var hd = Marshal.PtrToStructure<WaveHeader>(hdrs[free]);
                        hd.Flags &= ~(uint)WhdrDone;
                        Marshal.StructureToPtr(hd, hdrs[free], false);
                        busy[free] = true;
                        waveOutWrite(h, hdrs[free], hdrSize);
                    }
                    if (pending.Count > BufferSamples * 6) pending.RemoveRange(0, pending.Count - BufferSamples * 2); // Rückstau abbauen
                }
            }
            finally
            {
                waveOutReset(h);
                for (int i = 0; i < Buffers; i++)
                {
                    waveOutUnprepareHeader(h, hdrs[i], hdrSize);
                    Marshal.FreeHGlobal(hdrs[i]);
                    Marshal.FreeHGlobal(datas[i]);
                }
                waveOutClose(h);
            }
        }
    }
}
