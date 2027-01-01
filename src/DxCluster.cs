#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>Eine DX-Meldung aus dem Cluster.</summary>
    public sealed class DxSpot
    {
        public DateTime TimeUtc;
        public string Spotter = "";
        public long FrequencyHz;
        public string Call = "";
        public string Comment = "";
        public string Locator = "";
        /// <summary>Betriebsart laut Kommentar bzw. Bandplan: CW, SSB, FT8, FT4, RTTY, PSK, JS8, SSTV, FM, AM, DIGI.</summary>
        public string Mode = "";
        public string Band = "";
        public DateTime ReceivedUtc = DateTime.UtcNow;

        public string Key { get { return Call + "|" + (FrequencyHz / 1000); } }
    }

    /// <summary>Was am Gerät eingestellt wird, wenn eine Meldung angeklickt wird.</summary>
    public struct TunePlan
    {
        public long DialHz;
        public string RigMode;
        public string Note;
    }

    /// <summary>Bandplan (IARU Region 1), Betriebsarten und Einstellregeln für Spots.</summary>
    public static class BandPlan
    {
        private static readonly (string Band, long Lo, long Hi)[] Bands =
        {
            ("160m", 1810000, 2000000), ("80m", 3500000, 3800000), ("60m", 5351500, 5366500), ("40m", 7000000, 7200000),
            ("30m", 10100000, 10150000), ("20m", 14000000, 14350000), ("17m", 18068000, 18168000), ("15m", 21000000, 21450000),
            ("12m", 24890000, 24990000), ("10m", 28000000, 29700000), ("6m", 50000000, 52000000), ("4m", 70000000, 70500000),
            ("2m", 144000000, 146000000), ("70cm", 430000000, 440000000)
        };

        /// <summary>Obergrenze CW-Teil und Digitalbereich je Band (kHz), danach Fonie.</summary>
        private static readonly (long CwTo, long DigiTo)[] Segments =
        {
            (1838, 1843), (3570, 3600), (5354, 5366), (7040, 7060), (10130, 10150), (14070, 14099), (18095, 18109),
            (21070, 21150), (24915, 24929), (28070, 28190), (50100, 50400), (70100, 70250), (144150, 144400), (432100, 432400)
        };

        /// <summary>Übliche Dial-Frequenzen (Hz) für FT8 und FT4.</summary>
        private static readonly long[] Ft8Dial = { 1840000, 3573000, 5357000, 7074000, 10136000, 14074000, 18100000, 21074000, 24915000, 28074000, 50313000, 70154000, 144174000, 432174000 };
        private static readonly long[] Ft4Dial = { 3575000, 7047500, 10140000, 14080000, 18104000, 21140000, 24919000, 28180000, 50318000, 144170000 };

        public static readonly string[] BandNames = Bands.Select(b => b.Band).ToArray();

        public static string BandOf(long hz)
        {
            foreach (var b in Bands) if (hz >= b.Lo && hz <= b.Hi) return b.Band;
            return "";
        }

        /// <summary>Betriebsart aus dem Kommentar; leer, wenn dort nichts steht.</summary>
        /// <remarks>„fm“ heißt in Kommentaren auf Kurzwelle meist „from“ („tnx fm JA“), die Betriebsart gibt es erst ab 29 MHz.</remarks>
        public static string ModeFromComment(string comment, long hz)
        {
            string c = " " + (comment ?? "").ToUpperInvariant() + " ";
            if (Regex.IsMatch(c, @"\bFT8\b")) return "FT8";
            if (Regex.IsMatch(c, @"\bFT4\b")) return "FT4";
            if (Regex.IsMatch(c, @"\bJS8")) return "JS8";
            if (Regex.IsMatch(c, @"\bRTTY\b|\bRY\b")) return "RTTY";
            if (Regex.IsMatch(c, @"\bPSK|\bBPSK")) return "PSK";
            if (Regex.IsMatch(c, @"\bSSTV\b")) return "SSTV";
            if (Regex.IsMatch(c, @"\bCW\b|\bWPM\b")) return "CW";
            if (Regex.IsMatch(c, @"\bSSB\b|\bUSB\b|\bLSB\b")) return "SSB";
            if (hz >= 29000000 && Regex.IsMatch(c, @"\bFM\b")) return "FM";
            if (Regex.IsMatch(c, @"\bAM\b")) return "AM";
            return "";
        }

        /// <summary>Betriebsart nach Bandplan (wenn der Kommentar nichts verrät).</summary>
        public static string ModeFromBandPlan(long hz)
        {
            long khz = hz / 1000;
            for (int i = 0; i < Bands.Length; i++)
            {
                if (hz < Bands[i].Lo || hz > Bands[i].Hi) continue;
                if (khz < Segments[i].CwTo) return "CW";
                if (khz < Segments[i].DigiTo) return NearAny(hz, Ft8Dial, 3999) ? "FT8" : NearAny(hz, Ft4Dial, 3999) ? "FT4" : "DIGI";
                if (hz >= 144500000 || (hz >= 29500000 && hz < 29700000) || hz >= 433000000) return "FM";
                return "SSB";
            }
            return hz >= 144000000 ? "FM" : "SSB";
        }

        public static string ModeOf(DxSpot s)
        {
            string m = ModeFromComment(s.Comment, s.FrequencyHz);
            return m != "" ? m : ModeFromBandPlan(s.FrequencyHz);
        }

        /// <summary>
        /// Einstellung am Gerät: Fonie/CW auf der gemeldeten Frequenz; FT8/FT4 auf der üblichen Dial-Frequenz des Bandes
        /// (das Signal liegt dann im Audiobereich); PSK/JS8 1 kHz tiefer in DATA-USB, damit das Signal bei 1000 Hz liegt.
        /// </summary>
        public static TunePlan Plan(DxSpot s)
        {
            long hz = s.FrequencyHz;
            switch (s.Mode)
            {
                case "FT8":
                case "FT4":
                    long[] table = s.Mode == "FT8" ? Ft8Dial : Ft4Dial;
                    long best = table.OrderBy(d => Math.Abs(d - hz)).First();
                    if (Math.Abs(best - hz) < 6000)
                        return new TunePlan { DialHz = best, RigMode = "DATA-USB", Note = L.F("{0}-Frequenz {1} kHz", s.Mode, (best / 1000m).ToString("0.#", CultureInfo.CurrentCulture)) };
                    return new TunePlan { DialHz = hz - 1500, RigMode = "DATA-USB", Note = L.T("Signal bei 1500 Hz") };
                case "PSK":
                case "JS8":
                case "DIGI":
                    return new TunePlan { DialHz = hz - 1000, RigMode = "DATA-USB", Note = L.T("Signal bei 1000 Hz") };
                case "RTTY": return new TunePlan { DialHz = hz, RigMode = "RTTY-LSB", Note = "" };
                case "SSTV": return new TunePlan { DialHz = hz, RigMode = hz < 10000000 ? "LSB" : "USB", Note = "" };
                case "CW": return new TunePlan { DialHz = hz, RigMode = "CW-U", Note = "" };
                case "FM": return new TunePlan { DialHz = hz, RigMode = "FM", Note = "" };
                case "AM": return new TunePlan { DialHz = hz, RigMode = "AM", Note = "" };
                default:
                    // SSB: unter 10 MHz LSB, außer 60 m (USB laut Bandplan)
                    bool lsb = hz < 10000000 && !(hz >= 5351500 && hz <= 5366500);
                    return new TunePlan { DialHz = hz, RigMode = lsb ? "LSB" : "USB", Note = "" };
            }
        }

        private static bool NearAny(long hz, long[] list, long tol)
        {
            foreach (long d in list) if (Math.Abs(d - hz) <= tol) return true;
            return false;
        }
    }

    /// <summary>Zerlegt Cluster-Zeilen (DX Spider, AR-Cluster, CC Cluster, Reverse Beacon Network).</summary>
    public static class SpotParser
    {
        // DX de DL1ABC:     14074.0  K1XYZ        FT8 -12 dB  1234 Hz         2210Z JN58
        // Nach der Uhrzeit steht je nach Einstellung am Cluster auch US-Staat oder Zone statt des Locators
        private static readonly Regex Live = new Regex(
            @"^DX de\s+(?<spotter>[A-Z0-9/#\-]+):?\s+(?<freq>\d{3,7}(?:\.\d+)?)\s+(?<call>[A-Z0-9/]+)\s+(?<comment>.*?)\s*(?<time>\d{4})Z(?:\s+(?:(?<loc>[A-R]{2}\d{2}(?:[A-X]{2})?)|[A-Z]{2}|\d{1,2}))?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        //   14074.0  K1XYZ       12-Dec-2026 2210Z  FT8 -12 dB                 <DL1ABC>
        private static readonly Regex History = new Regex(
            @"^\s*(?<freq>\d{3,7}\.\d+)\s+(?<call>[A-Z0-9/]+)\s+(?<date>\d{1,2}-[A-Za-z]{3}-\d{4})\s+(?<time>\d{4})Z\s*(?<comment>.*?)\s*(?:<(?<spotter>[A-Z0-9/#\-]+)>)?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static DxSpot? Parse(string line, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            var m = Live.Match(line);
            DateTime date = nowUtc.Date;
            bool live = m.Success; // nur mit Uhrzeit, der Tag ergibt sich aus der jetzigen Zeit
            if (!live)
            {
                m = History.Match(line);
                if (!m.Success) return null;
                DateTime d;
                if (DateTime.TryParseExact(m.Groups["date"].Value, "d-MMM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) date = d;
            }
            double khz;
            if (!double.TryParse(m.Groups["freq"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out khz)) return null;
            long hz = (long)Math.Round(khz * 1000);
            if (hz < 100000 || hz > 470000000) return null;

            string t = m.Groups["time"].Value;
            int hh = int.Parse(t.Substring(0, 2)), mm = int.Parse(t.Substring(2, 2));
            DateTime time;
            if (hh > 23 || mm > 59) time = nowUtc; // ungültige Uhrzeit (z. B. 2360Z): Empfangszeit statt „nächster Tag“
            else
            {
                time = date.AddHours(hh).AddMinutes(mm);
                if (time > nowUtc.AddMinutes(10)) time = time.AddDays(-1); // Spot von gestern kurz vor Mitternacht
                else if (live && time < nowUtc.AddDays(-1).AddMinutes(10)) time = time.AddDays(1); // Spot von gleich nach Mitternacht, die PC-Uhr geht etwas nach
            }

            var s = new DxSpot
            {
                Spotter = m.Groups["spotter"].Value.ToUpperInvariant(),
                FrequencyHz = hz,
                Call = m.Groups["call"].Value.ToUpperInvariant(),
                Comment = m.Groups["comment"].Value.Trim(),
                Locator = m.Groups["loc"].Success ? m.Groups["loc"].Value.ToUpperInvariant() : "",
                TimeUtc = DateTime.SpecifyKind(time, DateTimeKind.Utc),
                ReceivedUtc = nowUtc
            };
            s.Band = BandPlan.BandOf(hz);
            s.Mode = BandPlan.ModeOf(s);
            return s;
        }
    }

    /// <summary>
    /// Telnet-Verbindung zu einem DX-Cluster mit Anmeldung, Telnet-Aushandlung und automatischer Wiederverbindung.
    /// Ereignisse kommen aus einem Hintergrund-Thread.
    /// </summary>
    public sealed class DxClusterClient : IDisposable
    {
        public event Action<DxSpot>? Spot;
        public event Action<string>? Line;
        /// <summary>(verbunden und angemeldet, Statustext)</summary>
        public event Action<bool, string>? State;

        private CancellationTokenSource? cts;

        /// <summary>Wartezeiten bis zum nächsten Versuch in Sekunden; die letzte gilt für alle weiteren.</summary>
        internal int[] RetrySeconds = { 5, 10, 30, 60, 120 };
        /// <summary>Erst eine Verbindung, die so lange hält, lässt das Warten wieder von vorn beginnen: Ein Cluster, der gleich auflegt, wird sonst alle paar Sekunden angerufen.</summary>
        private static readonly TimeSpan Stable = TimeSpan.FromMinutes(1);

        public string Host { get; private set; } = "";
        public int Port { get; private set; }
        public string Callsign { get; private set; } = "";
        public bool Running { get { return cts != null && !cts.IsCancellationRequested; } }

        /// <summary>
        /// Letzte 30 Meldungen aller Bänder. Nur die Schreibweise mit Schrägstrich verstehen DX Spider, AR-Cluster und CC Cluster gleich;
        /// „sh/dx 30“ liefert beim CC Cluster und AR-Cluster das 30-m-Band.
        /// </summary>
        public const string HistoryCommand = "sh/dx/30";

        /// <summary>"host:port" bzw. "host port" zerlegen (Standard-Port 23).</summary>
        public static bool TryParseAddress(string text, out string host, out int port)
        {
            host = ""; port = 23;
            text = (text ?? "").Trim();
            if (text.StartsWith("telnet://", StringComparison.OrdinalIgnoreCase)) text = text.Substring(9);
            var parts = text.Split(new[] { ':', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > 2) return false;
            host = parts[0];
            if (parts.Length == 2 && (!int.TryParse(parts[1], out port) || port < 1 || port > 65535)) return false;
            return Regex.IsMatch(host, @"^[A-Za-z0-9.\-]+$");
        }

        public static bool IsValidCall(string call)
        {
            return Regex.IsMatch((call ?? "").Trim(), @"^[A-Za-z0-9]{1,3}[0-9][A-Za-z0-9]{0,4}(/[A-Za-z0-9]{1,4})?(-\d{1,2})?$");
        }

        public void Start(string host, int port, string callsign)
        {
            Stop();
            var session = new Session(new CancellationTokenSource(), host, port, callsign.Trim().ToUpperInvariant());
            Host = session.Host; Port = session.Port; Callsign = session.Callsign;
            current = session;
            cts = session.Cts;
            Task.Run(() => RunAsync(session));
        }

        public void Stop()
        {
            var s = current; current = null;
            var c = cts; cts = null;
            if (c != null) { c.Cancel(); }
            if (s != null) { try { s.Tcp?.Close(); } catch { } }
        }

        /// <summary>Befehl an den Cluster senden (z. B. „sh/dx/30“) – nur an die aktuelle Verbindung.</summary>
        public bool Send(string command)
        {
            var s = current;
            return s != null && Write(s, command);
        }

        /// <summary>
        /// Eine Verbindungssitzung. Jede Sitzung hat eigene Verbindung, eigenen Stream und eigene Sperre,
        /// damit eine alte (gerade beendete) Sitzung beim schnellen Neuverbinden nichts der neuen überschreibt.
        /// </summary>
        private sealed class Session
        {
            public readonly CancellationTokenSource Cts;
            public readonly string Host, Callsign;
            public readonly int Port;
            public readonly object SendLock = new object();
            public volatile TcpClient? Tcp;
            public volatile NetworkStream? Stream;
            public Session(CancellationTokenSource cts, string host, int port, string call) { Cts = cts; Host = host; Port = port; Callsign = call; }
        }

        private volatile Session? current;

        private bool IsCurrent(Session s) { return ReferenceEquals(current, s) && !s.Cts.IsCancellationRequested; }

        private static bool Write(Session s, string command)
        {
            var st = s.Stream;
            if (st == null) return false;
            try
            {
                byte[] b = Encoding.ASCII.GetBytes(command + "\r\n");
                lock (s.SendLock) st.Write(b, 0, b.Length);
                return true;
            }
            catch { return false; }
        }

        private async Task RunAsync(Session session)
        {
            var ct = session.Cts.Token;
            int attempt = 0;
            while (!ct.IsCancellationRequested)
            {
                bool hadSession = false;
                var since = DateTime.UtcNow;
                try
                {
                    RaiseState(session, false, L.T("Verbinde mit ") + session.Host + ":" + session.Port + " …");
                    using (var client = new TcpClient())
                    {
                        session.Tcp = client;
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            timeout.CancelAfter(15000);
                            await client.ConnectAsync(session.Host, session.Port, timeout.Token).ConfigureAwait(false);
                        }
                        client.NoDelay = true;
                        KeepAlive(client.Client);
                        var stream = client.GetStream();
                        session.Stream = stream;
                        hadSession = true;
                        since = DateTime.UtcNow;
                        RaiseState(session, false, L.F("Anmeldung bei {0} …", session.Host + ":" + session.Port));
                        await ReadLoopAsync(session, stream, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    RaiseLine(session, "*** " + ex.Message);
                }
                finally { session.Stream = null; session.Tcp = null; }
                if (ct.IsCancellationRequested) break;
                if (hadSession && DateTime.UtcNow - since >= Stable) attempt = 0;
                int wait = RetrySeconds[Math.Min(attempt++, RetrySeconds.Length - 1)];
                RaiseState(session, false, L.F("{0} – neuer Versuch in {1} s", hadSession ? L.T("Verbindung getrennt") : L.T("Keine Verbindung"), wait));
                try { await Task.Delay(wait * 1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
            // „Getrennt“ nur melden, wenn inzwischen keine neue Sitzung läuft
            if (current == null || ReferenceEquals(current, session)) { var h = State; if (h != null) h(false, L.T("Getrennt")); }
        }

        /// <summary>
        /// Nach etwa anderthalb Minuten ohne Lebenszeichen die Verbindung als getrennt melden. Sonst bliebe nach Standby oder einem Netzausfall
        /// „Verbunden“ stehen, ohne dass je wieder eine Meldung kommt.
        /// </summary>
        private static void KeepAlive(Socket socket)
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 60);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            }
            catch (SocketException) { } // Windows 10 vor Version 1709 kennt diese Zeiten nicht: dann gilt die Vorgabe von Windows
        }

        /// <summary>So lange wird auf Fragen und auf die Eingabezeile geachtet; nach LoginReminder ohne Annahme steht das im Status.</summary>
        private static readonly TimeSpan Settling = TimeSpan.FromMinutes(3), LoginReminder = TimeSpan.FromSeconds(20);

        private async Task ReadLoopAsync(Session session, NetworkStream s, CancellationToken ct)
        {
            var buf = new byte[4096];
            var line = new StringBuilder();
            var login = new ClusterLogin(session.Callsign);
            bool reported = false, reminded = false, askedHistory = false;
            var watch = System.Diagnostics.Stopwatch.StartNew(); // unabhängig von der PC-Uhr
            var lastData = TimeSpan.Zero;
            // Nach jeder Ausgabe: angenommen? Befehle möglich?
            Action advance = () =>
            {
                if (login.Done && !reported) { reported = true; RaiseState(session, true, L.T("Verbunden mit ") + session.Host + ":" + session.Port); }
                if (login.Ready && !askedHistory) { askedHistory = true; Write(session, HistoryCommand); }
            };
            int iac = 0; // 0 normal, 1 nach IAC, 2 Optionsbyte erwartet, 3 Subnegotiation
            byte verb = 0;
            var readTask = (Task<int>?)null;
            while (!ct.IsCancellationRequested)
            {
                if (readTask == null)
                {
                    readTask = s.ReadAsync(buf, 0, buf.Length, ct);
                    // Wird während der Pause unten getrennt, wartet niemand mehr darauf: Der Abbruch gilt trotzdem als gesehen und landet nicht in fehler.txt
                    _ = readTask.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
                // Nur bis zur Eingabezeile auf Pausen achten: Frage und Eingabezeile kommen meist ohne Zeilenende. Danach reicht das Warten auf Daten.
                if (!askedHistory && watch.Elapsed < Settling && await Task.WhenAny(readTask, Task.Delay(ClusterLogin.Quiet, ct)).ConfigureAwait(false) != readTask)
                {
                    login.Received(line.ToString());
                    advance();
                    if (login.AnswerNow(watch.Elapsed - lastData))
                    {
                        Write(session, session.Callsign);
                        if (line.Length > 0) { RaiseLine(session, line.ToString()); line.Clear(); } // die Frage selbst auch zeigen
                        RaiseLine(session, "> " + session.Callsign);
                    }
                    if (!login.Done && !reminded && watch.Elapsed > LoginReminder)
                    {
                        reminded = true;
                        RaiseState(session, false, L.T("Noch nicht angemeldet – bitte rechts in der Konsole nachsehen"));
                    }
                    continue;
                }
                int n = await readTask.ConfigureAwait(false);
                readTask = null;
                lastData = watch.Elapsed;
                if (n <= 0) throw new IOException(L.T("Der Cluster hat die Verbindung beendet."));
                for (int i = 0; i < n; i++)
                {
                    byte b = buf[i];
                    // Telnet-Aushandlung: alles ablehnen (DO -> WONT, WILL -> DONT)
                    if (iac == 1)
                    {
                        if (b == 250) { iac = 3; continue; }
                        if (b >= 251 && b <= 254) { verb = b; iac = 2; continue; }
                        iac = 0; if (b != 255) continue;
                    }
                    else if (iac == 2)
                    {
                        byte reply = verb == 253 ? (byte)252 : verb == 251 ? (byte)254 : (byte)0;
                        if (reply != 0) lock (session.SendLock) { try { s.Write(new byte[] { 255, reply, b }, 0, 3); } catch { } }
                        iac = 0; continue;
                    }
                    else if (iac == 3) { if (b == 240) iac = 0; continue; }
                    else if (b == 255) { iac = 1; continue; }

                    if (b == '\n')
                    {
                        string text = line.ToString().TrimEnd('\r', '\a');
                        line.Clear();
                        HandleLine(session, text);
                        login.Received(text);
                        advance();
                    }
                    else if (b >= 32 || b == '\t' || b == '\r') line.Append((char)b);
                }
            }
        }

        private void HandleLine(Session session, string text)
        {
            if (!IsCurrent(session)) return; // Reste einer beendeten Sitzung nicht mehr anzeigen
            RaiseLine(session, text);
            var spot = SpotParser.Parse(text, DateTime.UtcNow);
            if (spot != null) { var h = Spot; if (h != null) h(spot); }
        }

        // Ereignisse nur von der aktuellen Sitzung weitergeben
        private void RaiseLine(Session session, string s) { if (!IsCurrent(session)) return; var h = Line; if (h != null) h(s); }
        private void RaiseState(Session session, bool ok, string s) { if (!IsCurrent(session)) return; var h = State; if (h != null) h(ok, s); }

        public void Dispose() { Stop(); }
    }
}
