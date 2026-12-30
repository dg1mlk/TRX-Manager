#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Adresse der Verbindung „Netzwerk (seriell über TCP)“, gespeichert im Feld Port als „tcp://host:port“
    /// (IPv6 in eckigen Klammern). Alte Programmversionen sehen darin nur einen unbekannten COM-Port.
    /// </summary>
    public static class TcpAddress
    {
        private const string Scheme = "tcp://";

        public static bool IsTcp(string? port) { return port != null && port.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Eingaben ungeprüft zusammensetzen (geprüft wird mit <see cref="TryParse"/>).</summary>
        public static string Join(string host, string port)
        {
            host = host.Trim();
            if (host.Contains(':') && !host.StartsWith('[')) host = "[" + host + "]"; // IPv6
            return Scheme + host + ":" + port.Trim();
        }

        public static string Format(string host, int port) { return Join(host, port.ToString(CultureInfo.InvariantCulture)).Substring(Scheme.Length); }

        /// <summary>In Eingabefelder zerlegen; ohne TCP-Adresse leer mit Port 4000 (wie in der Anleitung).</summary>
        public static void Split(string? address, out string host, out string port)
        {
            host = ""; port = "4000";
            if (!IsTcp(address)) return;
            string s = address!.Substring(Scheme.Length);
            int i = s.LastIndexOf(':');
            if (i < 0) { host = s; return; }
            host = s.Substring(0, i).Trim('[', ']'); port = s.Substring(i + 1);
        }

        public static bool TryParse(string? address, out string host, out int port)
        {
            string p;
            Split(address, out host, out p);
            return int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535
                && IsTcp(address) && host.Length > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }

        /// <summary>Anzeige „Netzwerk 192.168.1.30:4000“.</summary>
        public static string Text(string? address)
        {
            return L.T("Netzwerk") + " " + (IsTcp(address) ? address!.Substring(Scheme.Length) : "");
        }
    }

    /// <summary>
    /// CI-V über eine einfache TCP-Verbindung zu einem Seriell-Netzwerk-Umsetzer (z. B. ser2net am Raspberry Pi), der die Bytes
    /// unverändert weitergibt. Baudrate und Datenformat stellt der Umsetzer ein.
    /// </summary>
    public sealed class TcpCivPort : ICivPort
    {
        /// <summary>Höchstens so lange auf den Verbindungsaufbau warten.</summary>
        public const int ConnectTimeoutMs = 5000;
        /// <summary>Baudrate für die Zahl der Weckzeichen (18 01); die echte steht im Umsetzer. Zu viele FE stören nicht.</summary>
        private const int WakeBaud = 19200;

        private readonly Socket socket;
        private readonly string name;

        public TcpCivPort(string host, int port, CancellationToken cancel = default)
        {
            name = TcpAddress.Format(host, port);
            var client = new TcpClient();
            try
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    limit.CancelAfter(ConnectTimeoutMs);
                    client.ConnectAsync(host, port, limit.Token).AsTask().GetAwaiter().GetResult();
                }
                socket = client.Client;
                socket.NoDelay = true;
                socket.SendTimeout = 1500;
                // abgezogenes Netzwerkkabel bzw. ausgefallenen Umsetzer nach etwa 20 s bemerken
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 3);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                client.Dispose();
                throw new IOException(L.F("{0} ist nicht erreichbar (keine Antwort im Netzwerk). Adresse, Port und Umsetzer (ser2net) prüfen.", name));
            }
            catch (SocketException ex)
            {
                client.Dispose();
                throw new IOException(L.F("Keine Netzwerkverbindung zu {0}: {1}", name, ex.Message), ex);
            }
            catch { client.Dispose(); throw; }
        }

        public bool IsSimulation { get { return false; } }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre
            SendAll(frame);
            return true;
        }

        public bool WriteWake(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false;
            SendAll(CivWake.Prepend(frame, WakeBaud));
            return true;
        }

        private void SendAll(byte[] data)
        {
            try { for (int sent = 0; sent < data.Length;) sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None); }
            catch (SocketException ex) { throw Lost(ex); }
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            try
            {
                if (!socket.Poll(Math.Max(0, timeoutMs) * 1000, SelectMode.SelectRead)) return 0;
                int n = socket.Receive(buffer);
                if (n == 0) throw Lost(null); // Gegenstelle hat geschlossen
                return n;
            }
            catch (SocketException ex) { throw Lost(ex); }
        }

        public void DiscardInput()
        {
            var tmp = new byte[256];
            try { while (socket.Available > 0) if (socket.Receive(tmp) == 0) return; }
            catch (SocketException ex) { throw Lost(ex); }
        }

        private IOException Lost(Exception? inner) { return new IOException(L.F("Netzwerkverbindung zu {0} unterbrochen.", name), inner); }

        public void Dispose()
        {
            try { socket.Shutdown(SocketShutdown.Both); } catch { }
            socket.Dispose();
        }
    }
}
