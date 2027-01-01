using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Gibt den Empfangston, der über WLAN vom IC-705/IC-7110 kommt, auf dem gewählten Wiedergabegerät des PCs aus
    /// (waveOut, 48 kHz, 16 Bit mono). Nur Wiedergabe – es wird nichts zum Gerät gesendet.
    /// </summary>
    public static class WlanAudioPlayer
    {
        /// <summary>Ein Lauf von Start bis Stop. Ein alter Thread, der noch an der Tonausgabe hängt, kann so nicht in den nächsten Lauf geraten.</summary>
        private sealed class Session
        {
            public volatile bool Ended;
            public readonly Queue<short[]> Queue = new Queue<short[]>();
            public readonly AutoResetEvent Signal = new AutoResetEvent(false);
            public Thread Worker;

            public void OnSamples(short[] pcm)
            {
                lock (Queue)
                {
                    if (Queue.Count > 50) Queue.Dequeue(); // Wiedergabe hängt hinterher: Ältestes verwerfen statt Verzögerung aufbauen
                    Queue.Enqueue(pcm);
                }
                Signal.Set();
            }
        }

        private static Session session;
        private static volatile bool silent;
        /// <summary>Tonausgabe öffnen (Name des Geräts, "" = Standard); null = geht gerade nicht. Austauschbar für den Selbsttest.</summary>
        internal static Func<string, IPcmOutput> Open = WaveOutput.Open;
        internal static int RetryMs = 1000;

        public static bool Running { get { return session != null; } }
        /// <summary>Eingeschaltet, aber es ist gerade kein Wiedergabegerät zu öffnen (abgezogen, belegt). Wird laufend neu versucht.</summary>
        public static bool Silent { get { return Running && silent; } }
        /// <summary>Wiedergabe gestartet oder beendet (für die Knöpfe; kommt im aufrufenden Thread).</summary>
        public static event System.Action StateChanged;
        /// <summary>Lautstärke 0–100 % (nur im Programm, ändert nichts am Gerät).</summary>
        public static volatile int Volume = 80;
        /// <summary>Während mit dem Mikrofon am PC gesendet wird: kein Ton aus den Lautsprechern, sonst ginge er mit auf Sendung.</summary>
        public static volatile bool Muted;
        /// <summary>Name des Wiedergabegeräts wie in Windows, "" = Standardgerät. Fehlt es gerade, gilt das Standardgerät.</summary>
        public static string Output { get { return output; } }
        private static volatile string output = "";
        private static readonly Digital.PeakMeter meter = new Digital.PeakMeter();
        /// <summary>Spitzenpegel der Wiedergabe in dBFS, −∞ = Stille oder aus.</summary>
        internal static double LevelDb { get { return Running ? meter.Read() : double.NegativeInfinity; } }

        /// <summary>Wiedergabegerät wechseln, auch während der Wiedergabe.</summary>
        public static void SetOutput(string name)
        {
            name = name ?? "";
            if (name == output) return;
            output = name;
            if (Running) { Stop(); Start(); }
        }

        public static void Start()
        {
            if (Running) return;
            silent = false;
            var s = session = new Session();
            IcomNetAudio.Samples += s.OnSamples;
            s.Worker = new Thread(() => Run(s)) { IsBackground = true, Name = "WLAN-Ton Wiedergabe" };
            s.Worker.Start();
            var h = StateChanged; if (h != null) h();
        }

        public static void Stop()
        {
            var s = session;
            if (s == null) return;
            session = null;
            s.Ended = true;
            IcomNetAudio.Samples -= s.OnSamples;
            s.Signal.Set();
            s.Worker.Join(1000);
            var h = StateChanged; if (h != null) h();
        }

        /// <summary>
        /// Spielt ab, bis der Lauf endet. Verschwindet das Wiedergabegerät (Kopfhörer abgezogen, Bluetooth weg), geht es mit dem weiter, was dann da ist;
        /// gibt es keins, wird jede Sekunde neu versucht.
        /// </summary>
        private static void Run(Session s)
        {
            while (!s.Ended)
            {
                using (var o = Open(output))
                {
                    silent = o == null;
                    if (o != null) Play(s, o);
                }
                if (s.Ended) return;
                var until = Deadline.After(RetryMs);
                while (!s.Ended && !until.Passed) s.Signal.WaitOne(Math.Max(1, until.LeftMs));
                lock (s.Queue) s.Queue.Clear(); // nichts Altes nachspielen
            }
        }

        private const int ChunkSamples = 1920; // 40 ms

        /// <summary>Kehrt zurück, wenn der Lauf endet oder die Tonausgabe nichts mehr annimmt.</summary>
        private static void Play(Session s, IPcmOutput o)
        {
            var pending = new List<short>(ChunkSamples * 2);
            var chunk = new short[ChunkSamples];
            while (!s.Ended)
            {
                s.Signal.WaitOne(pending.Count >= ChunkSamples ? 20 : 200); // ohne neuen Ton gibt es nichts zu tun
                lock (s.Queue) while (s.Queue.Count > 0) pending.AddRange(s.Queue.Dequeue());
                while (pending.Count >= ChunkSamples)
                {
                    if (o.Failed) return;
                    if (!o.Ready) break;
                    pending.CopyTo(0, chunk, 0, ChunkSamples);
                    pending.RemoveRange(0, ChunkSamples);
                    int vol = Muted ? 0 : Math.Max(0, Math.Min(100, Volume));
                    if (vol != 100) for (int k = 0; k < chunk.Length; k++) chunk[k] = (short)(chunk[k] * vol / 100);
                    meter.Add(chunk, IcomNetAudio.SampleRate);
                    o.Write(chunk);
                }
                if (pending.Count > ChunkSamples * 6) pending.RemoveRange(0, pending.Count - ChunkSamples * 2); // Rückstau abbauen
            }
        }
    }

    /// <summary>Tonausgabe in Stücken fester Länge.</summary>
    internal interface IPcmOutput : IDisposable
    {
        /// <summary>Ein Puffer ist frei.</summary>
        bool Ready { get; }
        /// <summary>Das Wiedergabegerät nimmt nichts mehr an: schließen und neu öffnen.</summary>
        bool Failed { get; }
        void Write(short[] chunk);
    }

    /// <summary>Windows-Wiedergabegerät (waveOut) mit acht Puffern.</summary>
    internal sealed class WaveOutput : IPcmOutput
    {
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

        private const int WaveMapper = -1, CallbackNull = 0, WhdrDone = 1, Buffers = 8, StuckMs = 2000;
        private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();
        private readonly IntPtr handle;
        private readonly IntPtr[] headers = new IntPtr[Buffers], datas = new IntPtr[Buffers];
        private readonly bool[] busy = new bool[Buffers];
        private bool writeFailed;
        private Deadline stuck = Deadline.After(StuckMs);

        private WaveOutput(IntPtr handle) { this.handle = handle; }

        /// <summary>Gewähltes Gerät, sonst das Standardgerät; null = keins lässt sich öffnen.</summary>
        internal static IPcmOutput Open(string name)
        {
            var fmt = new WaveFormat { Tag = 1, Channels = 1, Rate = IcomNetAudio.SampleRate, BytesPerSec = IcomNetAudio.SampleRate * 2, Align = 2, Bits = 16 };
            var found = name.Length == 0 ? null : Array.Find(Digital.TxAudioOutput.ListDevices(), d => d.Name == name && d.Id != IcomNetAudio.DeviceId);
            IntPtr h;
            if (found != null && waveOutOpen(out h, (int)found.Id, ref fmt, IntPtr.Zero, IntPtr.Zero, CallbackNull) == 0) return new WaveOutput(h);
            return waveOutOpen(out h, WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, CallbackNull) == 0 ? new WaveOutput(h) : null;
        }

        /// <summary>Schreibfehler, oder seit zwei Sekunden wurde kein Puffer fertig (manche Treiber melden ein abgezogenes Gerät nicht).</summary>
        public bool Failed { get { return writeFailed || (!Ready && stuck.Passed); } }

        public bool Ready
        {
            get
            {
                for (int i = 0; i < Buffers; i++)
                    if (busy[i] && (Marshal.PtrToStructure<WaveHeader>(headers[i]).Flags & WhdrDone) != 0) busy[i] = false;
                bool free = Array.IndexOf(busy, false) >= 0;
                if (free) stuck = Deadline.After(StuckMs);
                return free;
            }
        }

        public void Write(short[] chunk)
        {
            int i = Array.IndexOf(busy, false);
            if (i < 0) return;
            if (headers[i] == IntPtr.Zero)
            {
                datas[i] = Marshal.AllocHGlobal(chunk.Length * 2);
                headers[i] = Marshal.AllocHGlobal(HeaderSize);
                Marshal.StructureToPtr(new WaveHeader { Data = datas[i], Length = (uint)chunk.Length * 2 }, headers[i], false);
                waveOutPrepareHeader(handle, headers[i], HeaderSize);
            }
            Marshal.Copy(chunk, 0, datas[i], chunk.Length);
            var header = Marshal.PtrToStructure<WaveHeader>(headers[i]);
            header.Flags &= ~(uint)WhdrDone;
            Marshal.StructureToPtr(header, headers[i], false);
            busy[i] = true;
            if (waveOutWrite(handle, headers[i], HeaderSize) != 0) { busy[i] = false; writeFailed = true; }
        }

        public void Dispose()
        {
            waveOutReset(handle);
            for (int i = 0; i < Buffers; i++)
            {
                if (headers[i] == IntPtr.Zero) continue;
                waveOutUnprepareHeader(handle, headers[i], HeaderSize);
                Marshal.FreeHGlobal(headers[i]);
                Marshal.FreeHGlobal(datas[i]);
            }
            waveOutClose(handle);
        }
    }
}
