#nullable enable
using System.IO.Ports;

namespace Ft991aBackup
{
    /// <summary>
    /// Unveränderlicher Schnappschuss der Verbindungseinstellungen für einen Verbindungsversuch: Gerät, Port bzw. WLAN,
    /// Baudrate, Stoppbits, Simulation und WLAN-Zugang. Entsteht im UI-Thread; Hintergrundcode liest keine Steuerelemente.
    /// </summary>
    public sealed class ConnectionOptions
    {
        public RigProfile Rig { get; }
        /// <summary>COM-Port oder <see cref="PortItem.NetworkName"/>; null nur bei Simulation.</summary>
        public string? Port { get; }
        public int Baud { get; }
        public StopBits Stop { get; }
        public bool Simulate { get; }
        /// <summary>WLAN-Zugang (Kopie), nur bei WLAN gesetzt.</summary>
        public IcomNetSettings? Network { get; }

        public ConnectionOptions(RigProfile rig, string? port, int baud, StopBits stop, bool simulate, IcomNetSettings? network)
        {
            Rig = rig; Port = port; Baud = baud; Stop = stop; Simulate = simulate;
            Network = network == null ? null : Copy(network);
        }

        public bool IsNetwork { get { return !Simulate && Port == PortItem.NetworkName; } }
        public string Host { get { return Network != null ? Network.Host : ""; } }

        private static IcomNetSettings Copy(IcomNetSettings s)
        {
            return new IcomNetSettings
            {
                Host = s.Host, ControlPort = s.ControlPort, SerialPort = s.SerialPort, AudioPort = s.AudioPort, User = s.User, Password = s.Password
            };
        }
    }
}
