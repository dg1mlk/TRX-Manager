using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Simuliertes Icom-Gerät im Netz (nur für den Selbsttest): beantwortet Verbindungsaufbau, Anmeldung und CI-V auf
    /// 127.0.0.1 und reicht die CI-V-Rahmen an SimulatedCivRadio weiter.
    /// </summary>
    public sealed class IcomNetSimServer : IDisposable
    {
        private readonly UdpClient ctl, ser, aud;
        private readonly SimulatedCivRadio radio;
        private readonly string user, password, name;
        private readonly byte[] ctlId = { 0x11, 0x22, 0x33, 0x44 }, serId = { 0x55, 0x66, 0x77, 0x88 }, audId = { 0x99, 0xAA, 0xBB, 0xCC };
        private byte[] ctlPeer = new byte[4], serPeer = new byte[4], audPeer = new byte[4];
        private ushort audSeq = 1;
        private IPEndPoint ctlClient, serClient, audClient;
        /// <summary>false: auf Ping kein Tonpaket schicken (für Prüfungen mit SendRadioAudio).</summary>
        public volatile bool AudioOnPing = true;
        private ushort ctlSeq = 1, serSeq = 1, civSeq;
        private volatile bool closing;
        private readonly Thread t1, t2, t3;

        public int ControlPort { get { return ((IPEndPoint)ctl.Client.LocalEndPoint).Port; } }
        public int SerialPort { get { return ((IPEndPoint)ser.Client.LocalEndPoint).Port; } }
        public int AudioPort { get { return ((IPEndPoint)aud.Client.LocalEndPoint).Port; } }
        /// <summary>Wert, den jedes simulierte Tonpaket in allen Abtastwerten trägt.</summary>
        public const short AudioValue = 1234;
        /// <summary>Wert „Ton senden“ aus der Kanalanforderung (muss 0 sein).</summary>
        public int TxAudioRequested = -1;
        public int Logins, CivFrames;
        /// <summary>Empfangener Sendeton (nur Pakete in richtiger Reihenfolge); BadTxAudio zählt fehlerhafte Pakete.</summary>
        public readonly List<short> TxAudio = new List<short>();
        public int BadTxAudio, TxAudioPackets;
        public volatile bool SerialClosed, Deauth;

        public IcomNetSimServer(SimulatedCivRadio radio, string user, string password, string name)
        {
            this.radio = radio; this.user = user; this.password = password; this.name = name;
            radio.Echo = false; // über das Netz kommt kein Echo
            ctl = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            ser = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            aud = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            ctl.Client.ReceiveTimeout = ser.Client.ReceiveTimeout = aud.Client.ReceiveTimeout = 200;
            t1 = new Thread(() => Loop(ctl, true)) { IsBackground = true }; t1.Start();
            t2 = new Thread(() => Loop(ser, false)) { IsBackground = true }; t2.Start();
            t3 = new Thread(LoopAudio) { IsBackground = true }; t3.Start();
        }

        private void Loop(UdpClient u, bool isCtl)
        {
            while (!closing)
            {
                var ep = new IPEndPoint(IPAddress.Any, 0);
                byte[] r;
                try { r = u.Receive(ref ep); } catch (SocketException) { continue; } catch (ObjectDisposedException) { return; }
                if (r.Length < 16) continue;
                lock (this) { try { if (isCtl) OnCtl(r, ep); else OnSer(r, ep); } catch { } }
            }
        }

        /// <summary>Tonkanal: Verbindungsaufbau beantworten; auf jeden Ping des Programms ein Tonpaket (240 Abtastwerte) schicken.</summary>
        private void LoopAudio()
        {
            while (!closing)
            {
                var ep = new IPEndPoint(IPAddress.Any, 0);
                byte[] r;
                try { r = aud.Receive(ref ep); } catch (SocketException) { continue; } catch (ObjectDisposedException) { return; }
                if (r.Length < 16) continue;
                lock (this)
                {
                    audClient = ep;
                    if (r.Length == 16 && IcomNet.Type(r) == IcomNet.TRetransmit)
                    {
                        AudioRequests++;
                        byte[] again;
                        if (AnswerAudioRequests && audSent.TryGetValue(IcomNet.Seq(r), out again)) Send(aud, ep, again);
                        continue;
                    }
                    bool ping = r.Length == 21 && IcomNet.Type(r) == IcomNet.TPing && r[16] == 0;
                    if (r.Length > 24 && IcomNet.Type(r) == IcomNet.TData)
                    {
                        int n = r[22] << 8 | r[23];
                        if (IcomNet.Len(r) != r.Length || n != r.Length - 24 || r[16] != 0x80 || (r[18] << 8 | r[19]) != (TxAudioPackets & 0xFFFF)) BadTxAudio++;
                        TxAudioPackets++;
                        lock (TxAudio) for (int i = 24; i + 1 < r.Length; i += 2) TxAudio.Add((short)(r[i] | r[i + 1] << 8));
                        continue;
                    }
                    Handshake(aud, r, ep, audId, ref audPeer);
                    if (!ping || !AudioOnPing) continue;
                    var p = IcomNet.Header(24 + 480, IcomNet.TData, audSeq++, audId, audPeer);
                    p[16] = 0x80; p[22] = 480 >> 8; p[23] = 480 & 0xFF;
                    for (int i = 0; i < 240; i++) { p[24 + 2 * i] = unchecked((byte)AudioValue); p[25 + 2 * i] = (byte)(AudioValue >> 8); }
                    Send(aud, ep, p);
                }
            }
        }

        private readonly Dictionary<ushort, byte[]> audSent = new Dictionary<ushort, byte[]>();
        /// <summary>Nachgeforderte Tonpakete: Anzahl der Anfragen, und ob das Gerät sie beantwortet.</summary>
        public int AudioRequests;
        public volatile bool AnswerAudioRequests = true;

        /// <summary>Ton in Paketen wie am Gerät (682 und 278 Werte im Wechsel) schicken; lost: diese Pakete (ab 0 gezählt) gehen unterwegs verloren.</summary>
        public void SendRadioAudio(short[] pcm, ICollection<int> lost)
        {
            for (int at = 0, k = 0; at < pcm.Length; k++)
            {
                int n = Math.Min(k % 2 == 0 ? 682 : 278, pcm.Length - at);
                lock (this)
                {
                    var p = IcomNet.Header(24 + 2 * n, IcomNet.TData, audSeq, audId, audPeer);
                    p[16] = 0x80; p[22] = (byte)(2 * n >> 8); p[23] = (byte)(2 * n);
                    Buffer.BlockCopy(pcm, 2 * at, p, 24, 2 * n);
                    audSent[audSeq++] = p;
                    if (!lost.Contains(k)) Send(aud, audClient, p);
                }
                at += n;
                Thread.Sleep(k % 2 == 0 ? 14 : 6);
            }
        }

        private bool Handshake(UdpClient u, byte[] r, IPEndPoint ep, byte[] myId, ref byte[] peer)
        {
            ushort type = IcomNet.Type(r);
            if (r.Length == 16 && type == IcomNet.TAreYouThere)
            {
                peer = r.Skip(8).Take(4).ToArray();
                Send(u, ep, IcomNet.Header(16, IcomNet.TIAmHere, 0, myId, peer));
                return true;
            }
            if (r.Length == 16 && type == IcomNet.TReady) { Send(u, ep, IcomNet.Header(16, IcomNet.TReady, 1, myId, peer)); return true; }
            if (r.Length == 21 && type == IcomNet.TPing)
            {
                if (r[16] == 0) { var a = IcomNet.Header(21, IcomNet.TPing, IcomNet.Seq(r), myId, peer); a[16] = 1; Array.Copy(r, 17, a, 17, 4); Send(u, ep, a); }
                return true;
            }
            return r.Length == 16; // Leerlauf, Trennen
        }

        private void OnCtl(byte[] r, IPEndPoint ep)
        {
            if (Mute) return;
            ctlClient = ep;
            if (Handshake(ctl, r, ep, ctlId, ref ctlPeer)) return;
            if (r.Length == 0x80)
            {
                Logins++;
                var a = IcomNet.Header(0x60, IcomNet.TData, ctlSeq++, ctlId, ctlPeer);
                a[19] = 0x50; a[20] = 0x02;
                a[26] = r[26]; a[27] = r[27]; a[28] = 0xAB; a[29] = 0xCD; a[30] = 0x12; a[31] = 0x34;
                bool good = r.Skip(64).Take(16).SequenceEqual(IcomNet.Passcode(user)) && r.Skip(80).Take(16).SequenceEqual(IcomNet.Passcode(password));
                if (!good) { a[48] = 0xFF; a[49] = 0xFF; a[50] = 0xFF; a[51] = 0xFE; }
                Send(ctl, ep, a);
                return;
            }
            if (r.Length == 0x40)
            {
                if (r[21] == 0x01) { Deauth = true; return; }
                var a = IcomNet.Header(0x40, IcomNet.TData, ctlSeq++, ctlId, ctlPeer);
                a[19] = 0x30; a[20] = 0x02; a[21] = r[21];
                Array.Copy(r, 26, a, 26, 6);
                Send(ctl, ep, a);
                if (r[21] == 0x02)
                {
                    var c = IcomNet.Header(0xA8, IcomNet.TData, ctlSeq++, ctlId, ctlPeer);
                    c[19] = 0x98; c[20] = 0x02; c[21] = 0x02;
                    for (int i = 66; i < 80; i++) c[i] = (byte)(i * 7);
                    c[80] = 0x58; c[81] = 0x2D;
                    IcomNet.PutText(c, 82, name, 32);
                    Send(ctl, ep, c);
                }
                return;
            }
            if (r.Length == 0x90)
            {
                TxAudioRequested = r[113];
                var a = IcomNet.Header(0x90, IcomNet.TData, ctlSeq++, ctlId, ctlPeer);
                a[19] = 0x80; a[20] = 0x03;
                Array.Copy(r, 26, a, 26, 6);
                IcomNet.PutText(a, 64, name, 32);
                a[96] = 0x01;
                Send(ctl, ep, a);
            }
        }

        private void OnSer(byte[] r, IPEndPoint ep)
        {
            serClient = ep;
            if (Mute) return;
            if (r.Length == 16 && IcomNet.Type(r) == IcomNet.TRetransmit)
            {
                CivRequests++;
                byte[] again;
                if (civSent.TryGetValue(IcomNet.Seq(r), out again)) Send(ser, ep, again);
                return;
            }
            if (r.Length == 16 && IcomNet.Type(r) == IcomNet.TData) { Send(ser, ep, IcomNet.Header(16, IcomNet.TData, serSeq++, serId, serPeer)); return; } // Leerlauf mit eigener Folgenummer
            if (Handshake(ser, r, ep, serId, ref serPeer)) return;
            if (r.Length == 0x16 && r[16] == 0xC0) { if (r[21] == 0x00) SerialClosed = true; return; }
            if (r.Length >= 22 && r[16] == 0xC1 && r[0] - 0x15 == r[17])
            {
                CivFrames++;
                var frame = r.Skip(21).ToArray();
                var f = CivFrame.Parse(frame);
                if (f != null && f.Payload.Length == 2 && f.Payload[0] == 0x18 && f.Payload[1] == 0x01) radio.WriteWake(frame);
                radio.Write(frame);
                var buf = new byte[512];
                int n = radio.Read(buf, 0);
                if (n > 0) SendCiv(buf.Take(n).ToArray());
            }
        }

        private readonly Dictionary<ushort, byte[]> civSent = new Dictionary<ushort, byte[]>();
        private int civAnswers;
        /// <summary>Jede wievielte CI-V-Antwort unterwegs verloren geht (0 = keine), und wie oft das Programm eine nachgefordert hat.</summary>
        public volatile int LoseEvery;
        public int CivRequests;
        /// <summary>Funkloch: Auf dem Steuer- und dem CI-V-Kanal kommt nichts mehr an und nichts mehr zurück.</summary>
        public volatile bool Mute;

        private void SendCiv(byte[] data)
        {
            var p = IcomNet.Header(0x15 + data.Length, IcomNet.TData, serSeq++, serId, serPeer);
            p[16] = 0xC1; p[17] = (byte)data.Length;
            p[19] = (byte)(civSeq >> 8); p[20] = (byte)civSeq; civSeq++;
            Array.Copy(data, 0, p, 21, data.Length);
            lock (civSent) civSent[IcomNet.Seq(p)] = p;
            if (LoseEvery > 0 && ++civAnswers % LoseEvery == 0) return;
            Send(ser, serClient, p); Send(ser, serClient, p); // doppelt wie manche Geräte – der Empfänger muss das aussortieren
        }

        private static void Send(UdpClient u, IPEndPoint ep, byte[] p) { try { u.Send(p, p.Length, ep); } catch { } }

        public void Dispose()
        {
            closing = true;
            try { ctl.Close(); } catch { }
            try { ser.Close(); } catch { }
            try { aud.Close(); } catch { }
            t1.Join(500); t2.Join(500); t3.Join(500);
        }
    }
}
