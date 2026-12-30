// Tonausgabe zum Funkgerät: Windows-Wiedergabegerät (USB Audio CODEC, waveOut) oder WLAN (Icom).
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ft991aBackup.Digital;

internal sealed record AudioOutputDevice(uint Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Ziel für den Sendeton. Play kehrt erst zurück, wenn alles abgespielt ist (oder abgebrochen wurde).</summary>
internal interface ITxAudioSink : IDisposable
{
    int SampleRate { get; }
    /// <summary>Verzögerung zwischen Play und dem Ton am Gerät (für den Sendebeginn im Takt).</summary>
    double LatencySeconds { get; }
    void Play(TxStream audio, CancellationToken cancel);
}

internal static class TxAudioOutput
{
    /// <summary>Eintrag für den Sendeton über WLAN (nur bei „Port: WLAN“).</summary>
    internal static readonly AudioOutputDevice NetworkDevice = new(IcomNetAudio.DeviceId, "Icom WLAN Audio");

    internal static AudioOutputDevice[] ListDevices()
    {
        var devices = new List<AudioOutputDevice>();
        if (IcomNetAudio.Selected) devices.Add(NetworkDevice);
        for (uint id = 0, count = waveOutGetNumDevs(); id < count; id++)
            if (waveOutGetDevCapsW(id, out var caps, (uint)Marshal.SizeOf<WaveOutCaps>()) == 0) devices.Add(new AudioOutputDevice(id, caps.Name));
        return devices.ToArray();
    }

    /// <summary>
    /// Vorauswahl: gespeicherter Name, sonst WLAN bzw. der einzige „USB Audio CODEC“. Nie einfach irgendein Gerät – sonst käme
    /// der Sendeton aus den PC-Lautsprechern.
    /// </summary>
    internal static AudioOutputDevice? Preferred(AudioOutputDevice[] all, string savedName, bool network)
    {
        if (network) return Array.Find(all, d => d.Id == NetworkDevice.Id);
        var saved = Array.FindAll(all, d => d.Name == savedName && d.Id != NetworkDevice.Id);
        if (saved.Length == 1) return saved[0];
        var usb = Array.FindAll(all, d => d.Name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase));
        return usb.Length == 1 ? usb[0] : null;
    }

    internal static ITxAudioSink Open(AudioOutputDevice device) => device.Id == NetworkDevice.Id ? new WlanTxSink() : new WaveOutSink(device.Id);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveOutCaps
    {
        public ushort ManufacturerId, ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels, Reserved;
        public uint Support;
    }

    [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint waveOutGetDevCapsW(nuint device, out WaveOutCaps caps, uint size);
}

/// <summary>Sendeton über WLAN (IC-705, IC-7110): Blöcke von 20 ms im Takt der PC-Uhr.</summary>
internal sealed class WlanTxSink : ITxAudioSink
{
    private const double LeadSeconds = 0.08;
    private readonly IcomNetCivPort port;

    internal WlanTxSink()
    {
        port = IcomNetAudio.Active ?? throw new InvalidOperationException(L.T("Kein WLAN-Tonkanal zum Gerät offen."));
        if (!port.TxAudioEnabled) throw new InvalidOperationException(L.T("WLAN: Sendeton ist nicht freigegeben – Rufzeichen eintragen und neu verbinden."));
        if (!port.AudioOpen) throw new InvalidOperationException(L.T("Kein WLAN-Tonkanal zum Gerät offen."));
    }

    public int SampleRate => IcomNetAudio.SampleRate;
    /// <summary>Puffer im Gerät (300 ms, bei der Anmeldung angefordert).</summary>
    public double LatencySeconds => 0.3;

    public void Play(TxStream audio, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        for (int at = 0; at < audio.Length && !cancel.IsCancellationRequested; at += IcomNetCivPort.TxBlock)
        {
            double wait = at / (double)SampleRate - LeadSeconds - clock.Elapsed.TotalSeconds;
            if (wait > 0 && cancel.WaitHandle.WaitOne((int)Math.Ceiling(wait * 1000))) return;
            var block = new short[IcomNetCivPort.TxBlock];
            audio.Read(block);
            port.SendAudio(block);
        }
        double rest = audio.Length / (double)SampleRate + LatencySeconds - clock.Elapsed.TotalSeconds;
        if (rest > 0) cancel.WaitHandle.WaitOne((int)(rest * 1000));
    }

    /// <summary>Ein Block von 20 ms, der gerade erst entsteht (Mikrofon am PC). Den Takt gibt die Aufnahme vor.</summary>
    internal void Send(short[] block) => port.SendAudio(block);

    public void Dispose() { }
}

/// <summary>Sendeton auf ein Windows-Wiedergabegerät (48 kHz, 16 Bit, mono).</summary>
internal sealed class WaveOutSink : ITxAudioSink
{
    private const int Buffers = 6, BufferSamples = 1920; // 6 × 40 ms
    private const uint HeaderDone = 1, CallbackEvent = 0x00050000;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();
    private readonly AutoResetEvent signal = new(false);
    private readonly IntPtr[] headers = new IntPtr[Buffers], data = new IntPtr[Buffers];
    private readonly bool[] queued = new bool[Buffers];
    private IntPtr handle;

    internal WaveOutSink(uint device)
    {
        var format = new WaveFormat { Format = 1, Channels = 1, SamplesPerSecond = 48000, BytesPerSecond = 96000, BlockAlign = 2, BitsPerSample = 16 };
        Check(waveOutOpen(out handle, device, ref format, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent));
        try
        {
            for (int i = 0; i < Buffers; i++)
            {
                data[i] = Marshal.AllocHGlobal(BufferSamples * 2);
                headers[i] = Marshal.AllocHGlobal((int)HeaderSize);
                Marshal.StructureToPtr(new WaveHeader { Data = data[i], BufferLength = BufferSamples * 2 }, headers[i], false);
                Check(waveOutPrepareHeader(handle, headers[i], HeaderSize));
            }
        }
        catch { Dispose(); throw; }
    }

    public int SampleRate => 48000;
    public double LatencySeconds => 0.03;

    public void Play(TxStream audio, CancellationToken cancel)
    {
        WaitHandle[] wait = [cancel.WaitHandle, signal];
        int at = 0, next = 0;
        var progress = Stopwatch.StartNew();
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                bool busy = false;
                for (int i = 0; i < Buffers; i++)
                    if (queued[i])
                    {
                        if ((Marshal.PtrToStructure<WaveHeader>(headers[i]).Flags & HeaderDone) != 0) { queued[i] = false; progress.Restart(); }
                        else busy = true;
                    }
                if (at >= audio.Length && !busy) { cancel.WaitHandle.WaitOne(50); return; } // alles abgespielt, Laufzeit im USB-Codec abwarten
                while (at < audio.Length && !queued[next])
                {
                    var block = new short[BufferSamples];
                    int n = audio.Read(block);
                    Marshal.Copy(block, 0, data[next], BufferSamples);
                    Check(waveOutWrite(handle, headers[next], HeaderSize)); // setzt „fertig“ selbst zurück
                    queued[next] = true;
                    next = (next + 1) % Buffers;
                    at += n;
                }
                if (WaitHandle.WaitAny(wait, 100) == WaitHandle.WaitTimeout && progress.ElapsedMilliseconds > 1500)
                    throw new InvalidOperationException(L.T("Die Tonausgabe steht (Gerät abgezogen?)."));
            }
        }
        finally
        {
            if (at < audio.Length || cancel.IsCancellationRequested) waveOutReset(handle); // Abbruch: Ton sofort weg
        }
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero)
        {
            waveOutReset(handle);
            for (int i = 0; i < Buffers; i++) if (headers[i] != IntPtr.Zero) waveOutUnprepareHeader(handle, headers[i], HeaderSize);
            waveOutClose(handle);
            handle = IntPtr.Zero;
        }
        for (int i = 0; i < Buffers; i++)
        {
            Marshal.FreeHGlobal(headers[i]); Marshal.FreeHGlobal(data[i]);
            headers[i] = data[i] = IntPtr.Zero;
        }
        signal.Dispose();
    }

    private static void Check(uint result)
    {
        if (result != 0) throw new InvalidOperationException(L.F("{0} (Windows-Audiofehler {1}).", L.T("Tonausgabe konnte nicht geöffnet werden"), result));
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Format, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength, RecordedBytes;
        public nuint User;
        public uint Flags, Loops;
        public IntPtr Next;
        public nuint Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out IntPtr handle, uint device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr handle);
}
