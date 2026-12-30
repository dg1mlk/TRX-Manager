#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Gerät antwortet auf keiner Baudrate bzw. nicht über WLAN – meist ausgeschaltet.</summary>
    public sealed class RadioSilentException : IOException { public RadioSilentException(string m) : base(m) { } }

    /// <summary>Ergebnis eines Verbindungsaufbaus: Transport (gehört jetzt dem Aufrufer) und tatsächlich verwendete Baudrate.</summary>
    public sealed class RadioConnection
    {
        public ICatTransport Transport { get; }
        public int UsedBaud { get; }
        public ConnectionOptions Options { get; }
        /// <summary>Gerät hat geantwortet (false = Standby-Verbindung, Gerät vermutlich aus).</summary>
        public bool Answered { get; }

        public RadioConnection(ICatTransport transport, int usedBaud, ConnectionOptions options, bool answered)
        {
            Transport = transport; UsedBaud = usedBaud; Options = options; Answered = answered;
        }
    }

    /// <summary>
    /// Erzeugt Transporte für USB, WLAN, seriell über TCP und Simulation – nur im Auftrag des Aufrufers (Live-Controller bzw. exklusive
    /// Geräteoperation), ohne selbst eine Verbindung zu halten. Baudratensuche über <see cref="SerialProbe"/>.
    /// </summary>
    public sealed class RadioConnectionFactory
    {
        private readonly Func<RigProfile, ICatTransport> simulation;
        private readonly Func<IcomProfile, IcomNetSettings, CancellationToken, ICatTransport> openNetwork;
        private readonly Action<string> log;

        /// <param name="simulation">liefert die Simulation des Geräts (bleibt beim Aufrufer erhalten, wird nicht neu erzeugt)</param>
        /// <param name="log">Protokoll (Hinweis bei Baudratensuche)</param>
        /// <param name="openNetwork">WLAN-Transport (Standard: <see cref="IcomProfile.OpenNetwork"/>; austauschbar für Tests)</param>
        public RadioConnectionFactory(Func<RigProfile, ICatTransport> simulation, Action<string> log,
            Func<IcomProfile, IcomNetSettings, CancellationToken, ICatTransport>? openNetwork = null)
        {
            this.simulation = simulation;
            this.log = log;
            this.openNetwork = openNetwork ?? ((icom, s, ct) => icom.OpenNetwork(s, ct));
        }

        /// <summary>
        /// Verbindung aufbauen. <paramref name="keepOpenIfSilent"/> (Live-Betrieb): antwortet das Gerät nicht, trotzdem einen
        /// Transport liefern, damit es sich über ⏻ einschalten lässt. Sonst <see cref="RadioSilentException"/>.
        /// Abbruch über <paramref name="cancel"/> wird zwischen den Baudraten und vor/nach dem WLAN-Aufbau geprüft.
        /// </summary>
        public RadioConnection Open(ConnectionOptions o, bool keepOpenIfSilent, CancellationToken cancel = default)
        {
            if (o.Simulate) return new RadioConnection(simulation(o.Rig), o.Baud, o, true);
            if (string.IsNullOrEmpty(o.Port)) throw new IOException(L.T("Kein COM-Port gewählt."));
            if (o.IsNetwork) return OpenNetwork(o, keepOpenIfSilent, cancel);
            if (o.IsTcp) return OpenTcp(o, keepOpenIfSilent, cancel);

            int used;
            var bauds = o.Rig.Bauds.Select(int.Parse).ToList();
            // Transport immer über das Geräteprofil (auch im Standby: Icom ohne RTS/DTR, Kenwood-Brücke) – siehe SerialProbe
            var t = SerialProbe.OpenWithAutoBaud(o.Rig, o.Port!, o.Baud, bauds, o.Stop, keepOpenIfSilent,
                b => { if (b == o.Baud) log(L.T("Keine Antwort mit ") + b + L.T(" Baud – probiere andere Baudraten …")); },
                out used, cancel, out bool answered);
            if (t != null) return new RadioConnection(t, used, o, answered);
            cancel.ThrowIfCancellationRequested();
            throw new RadioSilentException(L.F("Das Funkgerät antwortet auf {0} mit keiner Baudrate. Ist es eingeschaltet und per USB verbunden?", o.Port!));
        }

        /// <summary>CI-V über WLAN öffnen und mit „ID;“ (19 00) prüfen, ob das Gerät antwortet.</summary>
        private RadioConnection OpenNetwork(ConnectionOptions o, bool keepOpenIfSilent, CancellationToken cancel)
        {
            var icom = o.Rig as IcomProfile;
            if (icom == null || !icom.SupportsNetwork) throw new IOException(L.F("{0}: keine WLAN-Fernsteuerung – bitte USB verwenden.", o.Rig.Name));
            if (o.Network == null) throw new IOException(L.T("WLAN ist nicht eingerichtet."));
            cancel.ThrowIfCancellationRequested();
            return Probe(openNetwork(icom, o.Network, cancel), o, keepOpenIfSilent, cancel,
                () => L.F("Das {0} ist über WLAN angemeldet, antwortet aber nicht auf CI-V. Ist es eingeschaltet?", icom.Name));
        }

        /// <summary>CI-V seriell über TCP (ser2net). Die Baudrate steht im Umsetzer, hier wird keine gesucht.</summary>
        private static RadioConnection OpenTcp(ConnectionOptions o, bool keepOpenIfSilent, CancellationToken cancel)
        {
            var icom = o.Rig as IcomProfile;
            if (icom == null || !icom.SupportsSerialTcp) throw new IOException(L.F("{0}: keine Verbindung über „Netzwerk (seriell über TCP)“ – bitte USB verwenden.", o.Rig.Name));
            if (!TcpAddress.TryParse(o.Port, out string host, out int port)) throw new IOException(L.F("Ungültige Netzwerkadresse: {0}", o.Port!));
            cancel.ThrowIfCancellationRequested();
            return Probe(icom.OpenTcp(host, port, cancel), o, keepOpenIfSilent, cancel,
                () => L.F("Die Netzwerkverbindung zu {0} steht, aber der {1} antwortet nicht. Ist er eingeschaltet, stimmen Baudrate im Umsetzer (ser2net) und CI-V-Adresse?", TcpAddress.Format(host, port), icom.Name));
        }

        /// <summary>Mit „ID;“ (19 00) prüfen, ob das Gerät antwortet; der Transport wird übergeben oder geschlossen.</summary>
        private static RadioConnection Probe(ICatTransport t, ConnectionOptions o, bool keepOpenIfSilent, CancellationToken cancel, Func<string> silentText)
        {
            bool handedOver = false;
            try
            {
                cancel.ThrowIfCancellationRequested();
                t.DiscardInput();
                t.Send("ID;");
                string? a = t.ReadAnswer(1500);
                bool answered = a != null && a.StartsWith("ID");
                if (answered || keepOpenIfSilent) { handedOver = true; return new RadioConnection(t, o.Baud, o, answered); } // Standby: über ⏻ einschalten
            }
            finally
            {
                if (!handedOver) try { t.Dispose(); } catch { }
            }
            throw new RadioSilentException(silentText());
        }
    }
}
