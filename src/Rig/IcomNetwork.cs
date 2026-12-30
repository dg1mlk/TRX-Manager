using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Zugangsdaten für die Fernsteuerung über WLAN/LAN (IC-705, IC-7110: MENU » SET » Wi-Fi Set » Remote Settings).
    /// Gespeichert in %AppData%\TRX-Manager\wlan.txt (weiteres Fenster: eigener Ordner je Gerät); das Kennwort ist mit Windows (DPAPI) für das eigene Benutzerkonto
    /// verschlüsselt. Nichts davon wird vorbelegt – Adresse, Benutzer und Kennwort gibt nur der Nutzer ein.
    /// </summary>
    public sealed class IcomNetSettings
    {
        public string Host = "";
        public int ControlPort = 50001, SerialPort = 50002, AudioPort = 50003;
        public string User = "", Password = "";

        public bool IsComplete { get { return Host.Trim().Length > 0 && User.Length > 0; } }

        public static string FilePath
        {
            get { return AppPaths.WindowFile("wlan.txt"); }
        }

        public static IcomNetSettings Load()
        {
            var s = new IcomNetSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var l = File.ReadAllLines(FilePath);
                if (l.Length > 0) s.Host = l[0].Trim();
                int p;
                if (l.Length > 1 && int.TryParse(l[1], out p) && p > 0 && p < 65536) s.ControlPort = p;
                if (l.Length > 2 && int.TryParse(l[2], out p) && p > 0 && p < 65536) s.SerialPort = p;
                if (l.Length > 3) s.User = l[3];
                if (l.Length > 4 && l[4].Length > 0) s.Password = Dpapi.Unprotect(l[4]);
                if (l.Length > 5 && int.TryParse(l[5], out p) && p > 0 && p < 65536) s.AudioPort = p;
            }
            catch { }
            return s;
        }

        public void Save()
        {
            SafeFile.WriteAllLines(FilePath, new[]
            {
                Host.Trim(), ControlPort.ToString(), SerialPort.ToString(), User, Password.Length > 0 ? Dpapi.Protect(Password) : "", AudioPort.ToString()
            });
        }
    }

    /// <summary>Windows-Datenschutz (CryptProtectData): nur das eigene Benutzerkonto auf diesem Rechner kann entschlüsseln.</summary>
    internal static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        private const int UiForbidden = 1;

        public static string Protect(string text) { return Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(text), true)); }
        public static string Unprotect(string b64) { return Encoding.UTF8.GetString(Run(Convert.FromBase64String(b64), false)); }

        private static byte[] Run(byte[] data, bool protect)
        {
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var inp = new Blob { Size = data.Length, Data = pin.AddrOfPinnedObject() };
                var outp = new Blob();
                bool ok = protect ? CryptProtectData(ref inp, "TRX-Manager", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outp)
                                  : CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outp);
                if (!ok) throw new IOException("DPAPI " + Marshal.GetLastWin32Error());
                try
                {
                    var r = new byte[outp.Size];
                    Marshal.Copy(outp.Data, r, 0, outp.Size);
                    return r;
                }
                finally { LocalFree(outp.Data); }
            }
            finally { pin.Free(); }
        }
    }

    /// <summary>
    /// Icom-Netzwerkprotokoll (wie RS-BA1, UDP) – nur die Teile, die für CI-V nötig sind: Steuerkanal (Anmeldung)
    /// und serieller Kanal (CI-V-Rahmen). Der Tonkanal wird nicht geöffnet, Ton-Senden ist in der Anmeldung abgeschaltet.
    /// Das Protokoll ist von Icom nicht veröffentlicht; Aufbau nach der Beschreibung im Projekt kappanhang
    /// (MIT-Lizenz, Hinweis in THIRD-PARTY-NOTICES.txt), eigenständig in C# umgesetzt.
    /// Kopf jedes Pakets (16 Byte): Länge (LE32), Typ (LE16), Folgenummer (LE16), eigene Kennung (4), Kennung der Gegenseite (4).
    /// </summary>
    internal static class IcomNet
    {
        public const ushort TData = 0x00, TRetransmit = 0x01, TAreYouThere = 0x03, TIAmHere = 0x04, TDisconnect = 0x05, TReady = 0x06, TPing = 0x07;

        public static byte[] Header(int len, ushort type, ushort seq, byte[] myId, byte[] peerId)
        {
            var p = new byte[len];
            p[0] = (byte)len; p[1] = (byte)(len >> 8); p[2] = (byte)(len >> 16); p[3] = (byte)(len >> 24);
            p[4] = (byte)type; p[5] = (byte)(type >> 8);
            p[6] = (byte)seq; p[7] = (byte)(seq >> 8);
            Array.Copy(myId, 0, p, 8, 4);
            Array.Copy(peerId, 0, p, 12, 4);
            return p;
        }

        public static int Len(byte[] p) { return p.Length < 4 ? -1 : p[0] | p[1] << 8 | p[2] << 16 | p[3] << 24; }
        public static ushort Type(byte[] p) { return (ushort)(p[4] | p[5] << 8); }
        public static ushort Seq(byte[] p) { return (ushort)(p[6] | p[7] << 8); }

        /// <summary>Verschleierung von Benutzer und Kennwort im Anmeldepaket (16 Byte, keine Verschlüsselung).</summary>
        private static readonly byte[] Table =
        {
            0x47, 0x5d, 0x4c, 0x42, 0x66, 0x20, 0x23, 0x46, 0x4e, 0x57, 0x45, 0x3d, 0x67, 0x76, 0x60, 0x41,
            0x62, 0x39, 0x59, 0x2d, 0x68, 0x7e, 0x7c, 0x65, 0x7d, 0x49, 0x29, 0x72, 0x73, 0x78, 0x21, 0x6e,
            0x5a, 0x5e, 0x4a, 0x3e, 0x71, 0x2c, 0x2a, 0x54, 0x3c, 0x3a, 0x63, 0x4f, 0x43, 0x75, 0x27, 0x79,
            0x5b, 0x35, 0x70, 0x48, 0x6b, 0x56, 0x6f, 0x34, 0x32, 0x6c, 0x30, 0x61, 0x6d, 0x7b, 0x2f, 0x4b,
            0x64, 0x38, 0x2b, 0x2e, 0x50, 0x40, 0x3f, 0x55, 0x33, 0x37, 0x25, 0x77, 0x24, 0x26, 0x74, 0x6a,
            0x28, 0x53, 0x4d, 0x69, 0x22, 0x5c, 0x44, 0x31, 0x36, 0x58, 0x3b, 0x7a, 0x51, 0x5f, 0x52
        }; // Index 0 = Zeichen 32 (Leerzeichen) … Index 94 = Zeichen 126

        public static byte[] Passcode(string s)
        {
            var r = new byte[16];
            var b = Encoding.ASCII.GetBytes(s ?? "");
            for (int i = 0; i < b.Length && i < 16; i++)
            {
                int p = b[i] + i;
                if (p > 126) p = 32 + p % 127;
                if (p < 32) p = 32;
                r[i] = Table[p - 32];
            }
            return r;
        }

        public static void PutText(byte[] p, int at, string s, int max)
        {
            var b = Encoding.ASCII.GetBytes(s ?? "");
            Array.Copy(b, 0, p, at, Math.Min(b.Length, max - 1));
        }

        public static string GetText(byte[] p, int at, int max)
        {
            int n = 0;
            while (n < max && at + n < p.Length && p[at + n] != 0) n++;
            return at < p.Length ? Encoding.ASCII.GetString(p, at, n) : "";
        }

        public static void PutBe(byte[] p, int at, int v, int bytes)
        {
            for (int i = 0; i < bytes; i++) p[at + i] = (byte)(v >> (8 * (bytes - 1 - i)));
        }
    }

    /// <summary>Fehler bei der Netzwerkverbindung (Anmeldung abgelehnt, keine Antwort, Gerät belegt).</summary>
    public sealed class IcomNetException : IOException
    {
        /// <summary>Benutzer oder Kennwort falsch.</summary>
        public bool Refused;
        public IcomNetException(string m, bool refused = false) : base(m) { Refused = refused; }
    }

    /// <summary>Ein UDP-Kanal zum Gerät: Verbindungsaufbau (3/4/6), Ping (7), Leerlaufpakete, Wiederholung auf Anfrage.</summary>
    internal sealed class IcomNetStream : IDisposable
    {
        public readonly string Name;
        private readonly UdpClient udp;
        public readonly byte[] MyId = new byte[4];
        public byte[] PeerId = new byte[4];
        private ushort sendSeq = 1, pingSeq = 1, pingInner = 0x8304;
        private readonly Random rnd = new Random();
        private readonly object sendLock = new object();
        private readonly Dictionary<ushort, byte[]> sent = new Dictionary<ushort, byte[]>();
        private readonly Queue<ushort> sentOrder = new Queue<ushort>();
        private Thread reader;
        private Timer idleTimer, pingTimer;
        private volatile bool closing;
        private long lastTracked = long.MinValue / 2;
        /// <summary>Zeitpunkt des letzten Pakets der Gegenseite (sie sendet laufend Ping- und Leerlaufpakete).</summary>
        private long lastSeen = Environment.TickCount64;
        /// <summary>So lange hat sich die Gegenseite nicht gemeldet, in ms.</summary>
        public long SilentMs { get { return Environment.TickCount64 - Volatile.Read(ref lastSeen); } }
        /// <summary>Alle übrigen Pakete (nicht Ping, nicht Wiederholungsanfrage) für den Steuer- bzw. CI-V-Teil.</summary>
        public Action<byte[]> Received;
        private readonly Queue<byte[]> handshake = new Queue<byte[]>();
        private readonly object hsLock = new object();
        private volatile bool connected;

        private readonly string host;
        private readonly CancellationToken cancel;

        /// <param name="cancel">bricht das Warten beim Verbinden ab</param>
        public IcomNetStream(string name, string host, int port, CancellationToken cancel = default)
        {
            Name = name; this.host = host + ":" + port; this.cancel = cancel;
            udp = new UdpClient(0); // ohne ReceiveTimeout: Läuft er genau beim Eintreffen eines Pakets ab, kann es unter Windows verloren gehen. Close beendet das Warten.
            // Windows: ICMP „Port nicht erreichbar“ nicht als Fehler beim nächsten Empfang melden
            try { udp.Client.IOControl(unchecked((int)0x9800000C), new byte[4], null); } catch { }
            try { udp.Connect(host, port); } catch { udp.Dispose(); throw; }
            // Eigene Kennung aus Adresse und Port wie beim Original (die Gegenseite schickt sie in jedem Paket zurück)
            var lep = udp.Client.LocalEndPoint as IPEndPoint;
            byte[] ip = lep != null ? lep.Address.MapToIPv4().GetAddressBytes() : new byte[4];
            int lport = lep != null ? lep.Port : new Random().Next(1024, 65535);
            if (ip[2] == 0 && ip[3] == 0) { var z = new byte[2]; rnd.NextBytes(z); ip[2] = z[0]; ip[3] = z[1]; }
            MyId[0] = ip[2]; MyId[1] = ip[3]; MyId[2] = (byte)(lport >> 8); MyId[3] = (byte)lport;
            reader = new Thread(ReadLoop) { IsBackground = true, Name = "IcomNet " + name };
            reader.Start();
        }

        /// <summary>Kanal öffnen: „bist du da?“ bis „ich bin da“ kommt, dann „bereit?“ – „bereit“.</summary>
        public void Open(int timeoutMs)
        {
            var end = Deadline.After(timeoutMs);
            byte[] r = null;
            while (r == null && !end.Passed)
            {
                SendTwice(IcomNet.Header(16, IcomNet.TAreYouThere, 0, MyId, PeerId));
                r = WaitHandshake(IcomNet.TIAmHere, 500);
            }
            if (r == null) throw new IcomNetException(L.F("WLAN: Keine Antwort von {0}. Stimmen IP-Adresse und Port, ist „Network Control“ am Gerät eingeschaltet?", host));
            Array.Copy(r, 8, PeerId, 0, 4);
            r = null;
            while (r == null && !end.Passed)
            {
                SendTwice(IcomNet.Header(16, IcomNet.TReady, 1, MyId, PeerId));
                r = WaitHandshake(IcomNet.TReady, 500);
            }
            if (r == null) throw new IcomNetException(L.F("WLAN: Keine Antwort von {0}. Stimmen IP-Adresse und Port, ist „Network Control“ am Gerät eingeschaltet?", host));
            connected = true;
        }

        private byte[] WaitHandshake(ushort type, int ms)
        {
            var end = Deadline.After(ms);
            lock (hsLock)
            {
                while (true)
                {
                    while (handshake.Count > 0)
                    {
                        var p = handshake.Dequeue();
                        if (IcomNet.Type(p) == type) return p;
                    }
                    int left = end.LeftMs;
                    if (left <= 0) return null;
                    cancel.ThrowIfCancellationRequested();
                    Monitor.Wait(hsLock, Math.Min(left, 100));
                }
            }
        }

        /// <summary>Leerlaufpakete (alle 100 ms nach Daten, sonst jede Sekunde) und Ping (jede Sekunde) starten.</summary>
        public void StartKeepAlive()
        {
            idleTimer = new Timer(_ => { if (!closing) try { SendIdle(); } catch { } }, null, 100, 100);
            pingTimer = new Timer(_ => { if (!closing) try { SendPing(); } catch { } }, null, 500, 1000);
        }

        /// <summary>Nur Ping (Tonkanal: dort gibt es keine Leerlaufpakete).</summary>
        public void StartPingOnly()
        {
            pingTimer = new Timer(_ => { if (!closing) try { SendPing(); } catch { } }, null, 500, 1000);
        }

        private int idleDivider;
        private void SendIdle()
        {
            bool busyRecently = Environment.TickCount64 - Volatile.Read(ref lastTracked) < 1000;
            if (!busyRecently && ++idleDivider % 10 != 0) return; // ruhig: nur jede Sekunde
            SendTracked(IcomNet.Header(16, IcomNet.TData, 0, MyId, PeerId), false);
        }

        private void SendPing()
        {
            var p = IcomNet.Header(21, IcomNet.TPing, pingSeq++, MyId, PeerId);
            p[16] = 0x00; // Anfrage
            p[17] = (byte)rnd.Next(256); p[18] = (byte)pingInner; p[19] = (byte)(pingInner >> 8); p[20] = 0x06;
            pingInner++;
            Send(p);
        }

        /// <summary>Paket mit fortlaufender Folgenummer senden; es bleibt kurz gespeichert, falls die Gegenseite es neu anfordert.</summary>
        public void SendTracked(byte[] p, bool isData = true, bool twice = false)
        {
            lock (sendLock)
            {
                ushort s = sendSeq++;
                p[6] = (byte)s; p[7] = (byte)(s >> 8);
                sent[s] = p;
                sentOrder.Enqueue(s);
                while (sentOrder.Count > 400) sent.Remove(sentOrder.Dequeue());
                if (isData) Volatile.Write(ref lastTracked, Environment.TickCount64);
                Send(p);
                if (twice) Send(p); // gleiche Folgenummer: Das Gerät wertet es nur einmal aus
            }
        }

        /// <summary>
        /// Paket senden. Steht der Kanal, gilt ein Sendefehler (WLAN kurz weg, „Port nicht erreichbar“) wie ein unterwegs verlorenes Paket: Ob die
        /// Verbindung noch besteht, entscheidet allein, ob vom Gerät noch etwas kommt (IcomNetCivPort.Alive). Nur beim Aufbau wird er gemeldet.
        /// </summary>
        public void Send(byte[] p)
        {
            try { udp.Send(p, p.Length); }
            catch (Exception ex) when (closing || connected && ex is SocketException) { }
        }

        public void SendTwice(byte[] p) { Send(p); Send(p); }

        private void ReadLoop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (!closing)
            {
                byte[] r;
                try { r = udp.Receive(ref any); }
                catch (SocketException)
                {
                    // ICMP „nicht erreichbar“ oder Netz abgeschaltet: Der Fehler kommt sofort wieder, nicht im Kreis laufen
                    if (!closing) Thread.Sleep(20);
                    continue;
                }
                catch (ObjectDisposedException) { return; }
                if (r.Length < 16 || IcomNet.Len(r) != r.Length) continue;
                Volatile.Write(ref lastSeen, Environment.TickCount64);
                try { Handle(r); } catch (SocketException) { } // Antwort während des Aufbaus nicht gesendet: Der Aufbau wiederholt oder meldet es
            }
        }

        private void Handle(byte[] r)
        {
            ushort type = IcomNet.Type(r);
            if (r.Length == 16 && (type == IcomNet.TIAmHere || type == IcomNet.TReady || type == IcomNet.TAreYouThere))
            {
                lock (hsLock) { handshake.Enqueue(r); Monitor.PulseAll(hsLock); }
                return;
            }
            if (r.Length == 21 && type == IcomNet.TPing)
            {
                if (r[16] == 0x00)
                {
                    // Ping der Gegenseite beantworten: gleiche Folgenummer, Kennzeichen 1, Inhalt zurück
                    var a = IcomNet.Header(21, IcomNet.TPing, IcomNet.Seq(r), MyId, PeerId);
                    a[16] = 0x01; Array.Copy(r, 17, a, 17, 4);
                    Send(a);
                }
                return;
            }
            if (type == IcomNet.TRetransmit && r.Length == 16) { Resend(IcomNet.Seq(r), IcomNet.Seq(r)); return; }
            if (type == IcomNet.TRetransmit && r.Length > 16)
            {
                for (int i = 16; i + 4 <= r.Length; i += 4)
                    Resend((ushort)(r[i] | r[i + 1] << 8), (ushort)(r[i + 2] | r[i + 3] << 8));
                return;
            }
            if (type == IcomNet.TDisconnect) { Disconnected = true; }
            var h = Received;
            if (h != null) try { h(r); } catch { }
        }

        /// <summary>Fehlendes Paket bei der Gegenseite nachfordern (zweimal wie beim Original, falls auch die Anfrage verloren geht).</summary>
        public void RequestResend(ushort seq) { SendTwice(IcomNet.Header(16, IcomNet.TRetransmit, seq, MyId, PeerId)); }

        public volatile bool Disconnected;

        private void Resend(ushort from, ushort to)
        {
            for (int n = 0; n < 20; n++)
            {
                byte[] p;
                lock (sendLock) sent.TryGetValue(from, out p);
                if (p != null) SendTwice(p);
                else SendTwice(IcomNet.Header(16, IcomNet.TData, from, MyId, PeerId)); // nicht mehr da: Leerlaufpaket mit dieser Nummer
                if (from == to) break;
                from++;
            }
        }

        public void Dispose()
        {
            if (idleTimer != null) idleTimer.Dispose();
            if (pingTimer != null) pingTimer.Dispose();
            if (connected) { try { SendTwice(IcomNet.Header(16, IcomNet.TDisconnect, 0, MyId, PeerId)); } catch { } }
            closing = true;
            try { udp.Close(); } catch { }
            if (reader != null) reader.Join(500);
        }
    }

    /// <summary>
    /// CI-V über WLAN/LAN (IC-705, IC-7110). Ersetzt den USB-COM-Port: CivCatBridge, LiveController, Sicherung und
    /// die Sendesperre (TxGuard) arbeiten unverändert darüber.
    /// </summary>
    public sealed class IcomNetCivPort : ICivPort
    {
        private readonly IcomNetStream control;
        private IcomNetStream serial;
        private readonly string user, password, fallbackName;
        private readonly int serialPort, audioPort;
        private IcomNetStream audio;
        private IcomAudioOrder audioOrder;
        /// <summary>Warum der Tonkanal nicht offen ist (null = offen).</summary>
        public string AudioProblem { get; private set; }
        private ushort innerSeq = 0x30, civSeq;
        /// <summary>Anmeldekennung: 2 Byte eigene Zufallszahl + 4 Byte vom Gerät (Antwort auf die Anmeldung).</summary>
        private readonly byte[] authId = new byte[6];
        private byte[] capsId;
        private string radioName;
        private readonly object stateLock = new object();
        private int loginState; // 0 warten, 1 OK, -1 abgelehnt
        private bool authOk, streamOk;
        private string failText;
        /// <summary>Das Gerät hat die stehende Verbindung beendet (Text der Meldung).</summary>
        private volatile string lostText;
        private readonly CancellationToken cancel;
        private readonly Queue<byte> input = new Queue<byte>();
        private readonly CivParser scopeParser = new CivParser();
        private readonly Queue<ushort> seenOrder = new Queue<ushort>();
        private readonly HashSet<ushort> seen = new HashSet<ushort>();
        private Timer reauth;
        private bool disposed;

        /// <summary>Name des Geräts aus der Anmeldung (z. B. „IC-7110“).</summary>
        public string RadioName { get { return radioName ?? fallbackName; } }
        public string Host { get; private set; }

        /// <param name="cancel">bricht den Verbindungsaufbau ab (Live-Betrieb beendet, Programm geschlossen)</param>
        public IcomNetCivPort(IcomNetSettings s, string modelName, CancellationToken cancel = default)
        {
            this.cancel = cancel;
            gaps = new IcomGaps(seq => serial.RequestResend(seq));
            if (s == null || !s.IsComplete) throw new IcomNetException(L.T("WLAN: IP-Adresse und Netzwerk-Benutzer fehlen – bitte unter „WLAN …“ eintragen."));
            Host = s.Host.Trim();
            user = s.User; password = s.Password; serialPort = s.SerialPort; audioPort = s.AudioPort; fallbackName = modelName;
            var tr = new byte[2]; new Random().NextBytes(tr); authId[0] = tr[0]; authId[1] = tr[1];
            try
            {
                control = new IcomNetStream("Steuerkanal", Host, s.ControlPort, cancel);
                control.Received = OnControl;
                control.Open(3000);
                Login();
                OpenSerial();
                OpenAudio();
                IcomNetAudio.Attach(this);
                reauth = new Timer(_ => { try { if (!disposed) SendToken(0x05); } catch { } }, null, 60000, 60000);
            }
            catch (SocketException ex)
            {
                Dispose();
                throw new IcomNetException(L.F("WLAN: Verbindung zu {0} nicht möglich: {1}", Host, ex.Message));
            }
            catch { Dispose(); throw; }
        }

        private void Login()
        {
            var p = IcomNet.Header(0x80, IcomNet.TData, 0, control.MyId, control.PeerId);
            p[19] = 0x70; p[20] = 0x01; p[21] = 0x00;
            p[23] = (byte)innerSeq; p[24] = (byte)(innerSeq >> 8); innerSeq++;
            p[26] = authId[0]; p[27] = authId[1];
            IcomNet.Passcode(user).CopyTo(p, 64);
            IcomNet.Passcode(password).CopyTo(p, 80);
            IcomNet.PutText(p, 96, "TRX-Manager", 16);
            control.SendTracked(p);
            if (!WaitFor(() => loginState != 0, 3000)) throw new IcomNetException(L.T("WLAN: Das Gerät antwortet nicht auf die Anmeldung."));
            if (loginState < 0) throw new IcomNetException(L.T("WLAN: Anmeldung abgelehnt – Netzwerk-Benutzer oder Kennwort falsch (MENU » SET » Wi-Fi Set » Remote Settings)."), true);
            SendToken(0x02);
            control.StartKeepAlive(); // Ping und Leerlaufpakete erst nach der Anmeldung (wie das Original)
            SendToken(0x05);
            if (!WaitFor(() => authOk && capsId != null, 3000))
                throw new IcomNetException(failText ?? L.T("WLAN: Das Gerät bestätigt die Anmeldung nicht."));
            SendStreamRequest();
            if (!WaitFor(() => streamOk || failText != null, 5000) || !streamOk)
                throw new IcomNetException(failText ?? L.T("WLAN: Das Gerät öffnet den CI-V-Kanal nicht. Ist schon ein anderes Programm (z. B. RS-BA1) verbunden?"));
        }

        private void SendToken(byte magic)
        {
            var p = IcomNet.Header(0x40, IcomNet.TData, 0, control.MyId, control.PeerId);
            p[19] = 0x30; p[20] = 0x01; p[21] = magic;
            lock (stateLock) { p[23] = (byte)innerSeq; p[24] = (byte)(innerSeq >> 8); innerSeq++; }
            lock (stateLock) Array.Copy(authId, 0, p, 26, 6);
            control.SendTracked(p, twice: magic == Logout);
        }

        /// <summary>Abmelden: zweimal, weil danach niemand mehr nachfordern kann. Geht es verloren, bleibt das Gerät für die nächste Verbindung belegt.</summary>
        private const byte Logout = 0x01;

        /// <summary>CI-V-Kanal anfordern. Ton: 48 kHz; Senden von Ton nur, wenn beim Verbinden ein Rufzeichen eingetragen ist.</summary>
        private void SendStreamRequest()
        {
            var p = IcomNet.Header(0x90, IcomNet.TData, 0, control.MyId, control.PeerId);
            p[19] = 0x80; p[20] = 0x01; p[21] = 0x03;
            lock (stateLock) { p[23] = (byte)innerSeq; p[24] = (byte)(innerSeq >> 8); innerSeq++; }
            lock (stateLock) Array.Copy(authId, 0, p, 26, 6);
            Array.Copy(capsId, 0, p, 32, 16);
            IcomNet.PutText(p, 64, RadioName, 32);
            IcomNet.Passcode(user).CopyTo(p, 96);
            p[112] = 0x01; // Ton empfangen erlaubt (der Tonkanal wird hier nicht geöffnet)
            TxAudioEnabled = TxGuard.TxEnabled;
            p[113] = TxAudioEnabled ? (byte)0x01 : (byte)0x00; // Ton senden
            p[114] = 0x04; p[115] = 0x04; // 16 Bit linear
            IcomNet.PutBe(p, 116, 48000, 4);
            IcomNet.PutBe(p, 120, 48000, 4);
            IcomNet.PutBe(p, 124, serialPort, 4);
            IcomNet.PutBe(p, 128, audioPort, 4);
            IcomNet.PutBe(p, 132, 300, 4);
            p[136] = 0x01;
            control.SendTracked(p);
        }

        private void OnControl(byte[] r)
        {
            int len = r.Length;
            lock (stateLock)
            {
                if (len == 0x60 && IcomNet.Type(r) == 0 && loginState == 0)
                {
                    if (r[48] == 0xFF && r[49] == 0xFF && r[50] == 0xFF && r[51] == 0xFE) loginState = -1;
                    else { Array.Copy(r, 26, authId, 0, 6); loginState = 1; }
                }
                else if (len == 0x40 && IcomNet.Type(r) == 0 && r[21] == 0x05) authOk = true;
                else if (len >= 0xA8 && IcomNet.Type(r) == 0 && r[0] == 0xA8 && capsId == null)
                {
                    capsId = new byte[16]; Array.Copy(r, 66, capsId, 0, 16);
                    string n = IcomNet.GetText(r, 82, 32);
                    if (n.Length > 0) radioName = n;
                }
                else if (len == 0x90 && r[96] == 0x01 && !streamOk)
                {
                    // Kennungen können sich durch eine frühere Anmeldung geändert haben – die des Geräts übernehmen
                    Array.Copy(r, 8, control.PeerId, 0, 4);
                    Array.Copy(r, 12, control.MyId, 0, 4);
                    Array.Copy(r, 26, authId, 0, 6);
                    streamOk = true;
                }
                else if (len == 0x50)
                {
                    if (r[48] == 0xFF && r[49] == 0xFF && r[50] == 0xFF)
                        failText = L.T("WLAN: Anmeldung vom Gerät verworfen – ggf. Gerät aus- und wieder einschalten.");
                    else if (r[48] == 0 && r[49] == 0 && r[50] == 0 && r[64] == 0x01)
                        failText = L.T("WLAN: Das Gerät hat die Verbindung getrennt.");
                    if (streamOk && failText != null) lostText = failText;
                }
                Monitor.PulseAll(stateLock);
            }
        }

        private bool WaitFor(Func<bool> cond, int ms)
        {
            var end = Deadline.After(ms);
            lock (stateLock)
            {
                while (!cond())
                {
                    int left = end.LeftMs;
                    if (left <= 0) return false;
                    cancel.ThrowIfCancellationRequested();
                    Monitor.Wait(stateLock, Math.Min(left, 100));
                }
            }
            return true;
        }

        private void OpenSerial()
        {
            serial = new IcomNetStream("CI-V-Kanal", Host, serialPort, cancel);
            serial.Received = OnSerial;
            serial.Open(3000);
            SendOpenClose(true);
            serial.StartKeepAlive();
        }

        /// <summary>Tonkanal (Empfang, 48 kHz, 16 Bit mono) für Wasserfall, Scope und Decoder. Fehlt er, läuft die Steuerung trotzdem.</summary>
        private void OpenAudio()
        {
            try
            {
                audio = new IcomNetStream("Ton", Host, audioPort, cancel);
                audioOrder = new IcomAudioOrder(IcomNetAudio.Publish, audio.RequestResend);
                audio.Received = OnAudio;
                audio.Open(2000);
                audio.StartPingOnly();
                AudioProblem = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AudioProblem = ex.Message;
                if (audio != null) { try { audio.Dispose(); } catch { } audio = null; }
            }
        }

        /// <summary>Tonpaket: 16 Byte Kopf, 8 Byte Tonkopf, dann PCM 16 Bit little-endian.</summary>
        private void OnAudio(byte[] r)
        {
            if (IcomNet.Type(r) != 0) return;
            if (r.Length == 16) { audioOrder.Add(IcomNet.Seq(r), null, Environment.TickCount64); return; } // Leerlaufpaket: belegt nur eine Folgenummer
            if (r.Length < 0x30 || ((r.Length - 24) & 1) != 0) return;
            var pcm = new short[(r.Length - 24) / 2];
            // −6 dB: der IC-7110 liefert den WLAN-Ton mit fester, sehr hoher Lautstärke (kein Pegelregler am Gerät)
            for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)((short)(r[24 + 2 * i] | r[25 + 2 * i] << 8) / 2);
            audioOrder.Add(IcomNet.Seq(r), pcm, Environment.TickCount64);
        }

        /// <summary>Beim Verbinden wurde „Ton senden“ mit angefordert (Rufzeichen war eingetragen).</summary>
        public bool TxAudioEnabled { get; private set; }

        /// <summary>Abtastwerte je Block von <see cref="SendAudio"/>: 20 ms bei 48 kHz.</summary>
        public const int TxBlock = 960;
        private ushort txAudioSeq;

        /// <summary>
        /// 20 ms Sendeton (960 Werte, 48 kHz, 16 Bit) zum Gerät: wie beim Original zwei Pakete mit 1364 und 556 Byte
        /// (Aufbau nach kappanhang, siehe THIRD-PARTY-NOTICES.txt). Getastet wird damit nicht. // ungeprüft am Gerät
        /// </summary>
        public void SendAudio(short[] pcm)
        {
            if (!TxAudioEnabled || !TxGuard.TxEnabled) throw new IOException(L.T("WLAN: Sendeton ist nicht freigegeben – Rufzeichen eintragen und neu verbinden."));
            if (pcm.Length != TxBlock) throw new ArgumentException("pcm");
            var a = audio;
            if (a == null || a.Disconnected || !Alive) throw new IOException(L.T("WLAN-Verbindung zum Gerät unterbrochen."));
            var data = new byte[TxBlock * 2];
            Buffer.BlockCopy(pcm, 0, data, 0, data.Length);
            for (int at = 0; at < data.Length; )
            {
                int n = Math.Min(1364, data.Length - at);
                var p = IcomNet.Header(24 + n, IcomNet.TData, 0, a.MyId, a.PeerId);
                p[16] = 0x80;
                IcomNet.PutBe(p, 18, txAudioSeq++, 2);
                IcomNet.PutBe(p, 22, n, 2);
                Array.Copy(data, at, p, 24, n);
                a.SendTracked(p);
                at += n;
            }
        }

        public bool AudioOpen { get { return audio != null && !audio.Disconnected; } }

        private void SendOpenClose(bool open)
        {
            var p = IcomNet.Header(0x16, IcomNet.TData, 0, serial.MyId, serial.PeerId);
            p[16] = 0xC0; p[17] = 0x01; p[18] = 0x00;
            lock (stateLock) { p[19] = (byte)(civSeq >> 8); p[20] = (byte)civSeq; civSeq++; }
            p[21] = open ? (byte)0x05 : (byte)0x00;
            serial.SendTracked(p, twice: !open);
        }

        private readonly IcomGaps gaps;

        private void OnSerial(byte[] r)
        {
            if (IcomNet.Type(r) != IcomNet.TData) return;
            gaps.Add(IcomNet.Seq(r));
            // Länge steht in r[17] (unteres Byte): Scope-Rahmen (27 00) sind über 255 Byte lang
            if (r.Length < 22 || r[16] != 0xC1 || r[17] != (byte)(r.Length - 21)) return;
            ushort seq = IcomNet.Seq(r);
            lock (input)
            {
                if (!seen.Add(seq)) return; // doppelt (die Gegenseite sendet manches zweimal)
                seenOrder.Enqueue(seq);
                while (seenOrder.Count > 256) seen.Remove(seenOrder.Dequeue());
                // Scope-Daten (27 00) sofort weiterreichen statt bis zur nächsten Abfrage im Puffer liegen zu lassen –
                // so läuft der Wasserfall gleichmäßig; alles andere geht wie bisher an die CI-V-Brücke
                foreach (var f in scopeParser.Feed(r.Skip(21).ToArray(), r.Length - 21))
                {
                    if (f.Payload.Length >= 2 && f.Payload[0] == 0x27 && f.Payload[1] == 0x00) { IcomScope.Feed(f.Payload.Skip(2).ToArray()); continue; }
                    foreach (var b in f.ToBytes()) input.Enqueue(b);
                }
                Monitor.PulseAll(input);
            }
        }

        public bool IsSimulation { get { return false; } }

        /// <summary>Verbindung noch da? (Ping-Antworten, keine Trennung durch das Gerät)</summary>
        public bool Alive
        {
            get
            {
                return !disposed && lostText == null && !control.Disconnected && serial != null && !serial.Disconnected
                    && serial.SilentMs < 6000 && control.SilentMs < 6000;
            }
        }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre wie am USB-Port
            if (!Alive) throw Lost();
            var p = IcomNet.Header(0x15 + frame.Length, IcomNet.TData, 0, serial.MyId, serial.PeerId);
            p[16] = 0xC1; p[17] = (byte)frame.Length; p[18] = 0x00;
            lock (stateLock) { p[19] = (byte)(civSeq >> 8); p[20] = (byte)civSeq; civSeq++; }
            Array.Copy(frame, 0, p, 21, frame.Length);
            serial.SendTracked(p);
            return true;
        }

        private IOException Lost() { return new IOException(lostText ?? L.T("WLAN-Verbindung zum Gerät unterbrochen.")); }

        /// <summary>Über das Netz braucht es keine Weckzeichen: Bei „Power OFF Setting (for Remote Control)“ = Standby bleibt das WLAN an.</summary>
        public bool WriteWake(byte[] frame) { return Write(frame); }

        public int Read(byte[] buffer, int timeoutMs)
        {
            var end = Deadline.After(timeoutMs);
            lock (input)
            {
                while (input.Count == 0)
                {
                    int left = end.LeftMs;
                    if (left <= 0) { if (!Alive) throw Lost(); return 0; }
                    Monitor.Wait(input, Math.Min(left, 100));
                }
                int n = 0;
                while (n < buffer.Length && input.Count > 0) buffer[n++] = input.Dequeue();
                return n;
            }
        }

        public void DiscardInput() { lock (input) input.Clear(); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (reauth != null) reauth.Dispose();
            try { if (serial != null) { SendOpenClose(false); Thread.Sleep(50); } } catch { }
            try { if (control != null && loginState > 0) { SendToken(Logout); Thread.Sleep(100); } } catch { }
            IcomNetAudio.Detach(this);
            if (audio != null) audio.Dispose();
            if (serial != null) serial.Dispose();
            if (control != null) control.Dispose();
        }
    }

    /// <summary>
    /// Ton vom Gerät über WLAN für Wasserfall, Audio-Scope und Decoder. Erscheint in der Liste der Audioeingänge als
    /// eigener Eintrag; wer ihn liest, wartet, bis eine WLAN-Verbindung mit offenem Tonkanal besteht.
    /// </summary>
    public static class IcomNetAudio
    {
        public const int SampleRate = 48000;
        /// <summary>Kennung des Eintrags in der Audio-Liste (kein waveIn-Gerät).</summary>
        public const uint DeviceId = 0xFFFF0001;
        private static readonly object gate = new object();
        private static IcomNetCivPort active;
        private static event Action<short[]> samples;

        /// <summary>Empfangsblöcke abonnieren (z. B. Wiedergabe am PC); Aufruf aus dem Netz-Thread.</summary>
        public static event Action<short[]> Samples
        {
            add { lock (gate) samples += value; }
            remove { lock (gate) samples -= value; }
        }

        /// <summary>„Port: WLAN“ gewählt – dann wird der WLAN-Ton bevorzugt.</summary>
        public static volatile bool Selected;
        public static IcomNetCivPort Active { get { return active; } }

        internal static void Attach(IcomNetCivPort p) { lock (gate) active = p; }
        internal static void Detach(IcomNetCivPort p) { lock (gate) if (active == p) active = null; }

        internal static void Publish(short[] pcm)
        {
            Action<short[]> h;
            lock (gate) h = samples;
            if (h != null) h(pcm);
        }

        /// <summary>Wie ein waveIn-Gerät lesen: meldet die Abtastrate und liefert Blöcke, bis token abbricht.</summary>
        public static void Capture(CancellationToken token, Action<int> onStarted, Action<short[]> onSamples)
        {
            var queue = new Queue<short[]>();
            var signal = new AutoResetEvent(false);
            Action<short[]> h = pcm => { lock (queue) { if (queue.Count < 200) queue.Enqueue(pcm); } signal.Set(); };
            lock (gate) samples += h;
            try
            {
                onStarted(SampleRate);
                while (!token.IsCancellationRequested)
                {
                    signal.WaitOne(200);
                    while (true)
                    {
                        short[] b;
                        lock (queue) { if (queue.Count == 0) break; b = queue.Dequeue(); }
                        onSamples(b);
                    }
                }
            }
            finally { lock (gate) samples -= h; signal.Dispose(); }
        }
    }
}
