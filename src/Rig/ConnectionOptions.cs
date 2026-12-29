#nullable enable
using System.IO.Ports;

namespace Ft991aBackup
{
    /// <summary>
    /// Unveränderlicher Schnappschuss der Verbindungseinstellungen für einen Verbindungsversuch: Gerät (eingefroren, Icom mit
    /// CI-V-Adresse), Port bzw. WLAN, Baudrate, Stoppbits, Simulation und WLAN-Zugang. Entsteht im UI-Thread; Hintergrundcode
    /// liest keine Steuerelemente. Spätere Änderungen am globalen Profil oder an den WLAN-Daten wirken nicht zurück.
    /// </summary>
    public sealed class ConnectionOptions
    {
        /// <summary>Eingefrorene Fassung des Geräteprofils (<see cref="RigProfile.Freeze"/>); die Brücke der Verbindung verwendet sie.</summary>
        public RigProfile Rig { get; }
        /// <summary>CI-V-Adresse dieser Verbindung (Icom), sonst 0.</summary>
        public byte CivAddress { get; }
        /// <summary>COM-Port oder <see cref="PortItem.NetworkName"/> oder tcp://host:port; null nur bei Simulation.</summary>
        public string? Port { get; }
        public int Baud { get; }
        public StopBits Stop { get; }
        public bool Simulate { get; }
        private readonly IcomNetSettings? network;
        /// <summary>WLAN-Zugang, nur bei WLAN gesetzt – jedes Mal eine neue Kopie (der Schnappschuss selbst bleibt unverändert).</summary>
        public IcomNetSettings? Network { get { return network == null ? null : Copy(network); } }

        public ConnectionOptions(RigProfile rig, string? port, int baud, StopBits stop, bool simulate, IcomNetSettings? network)
        {
            Rig = rig.Freeze(); Port = port; Baud = baud; Stop = stop; Simulate = simulate;
            var icom = Rig as IcomProfile;
            CivAddress = icom != null ? icom.Address : (byte)0;
            this.network = network == null ? null : Copy(network);
        }

        public bool IsNetwork { get { return !Simulate && Port == PortItem.NetworkName; } }
        /// <summary>Seriell über TCP: Port = tcp://host:port.</summary>
        public bool IsTcp { get { return !Simulate && TcpAddress.IsTcp(Port); } }
        /// <summary>Verbindungsweg für Protokoll und Anzeige, wenn kein COM-Port („WLAN host“, „Netzwerk host:port“), sonst null.</summary>
        public string? NetworkText { get { return IsNetwork ? L.T("WLAN") + " " + Host : IsTcp ? TcpAddress.Text(Port) : null; } }
        public string Host { get { return network != null ? network.Host : ""; } }

        private static IcomNetSettings Copy(IcomNetSettings s)
        {
            return new IcomNetSettings
            {
                Host = s.Host, ControlPort = s.ControlPort, SerialPort = s.SerialPort, AudioPort = s.AudioPort, User = s.User, Password = s.Password
            };
        }
    }
}
