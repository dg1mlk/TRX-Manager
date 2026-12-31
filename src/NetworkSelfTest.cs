// Selbsttest „Netz“: DX-Cluster, der gleich auflegt, hängender Update-Download, geänderte oder veraltete EiBi-Daten. Nur örtliche Verbindungen.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup;

internal static class NetworkSelfTest
{
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        if (!condition) { ok = false; log.WriteLine("  Netz FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        try { ClusterHangsUp(); ClusterStopped(); ClusterSignsIn(); Download().GetAwaiter().GetResult(); Schedule(); }
        catch (Exception ex) { Check(false, ex.ToString()); }
        log.WriteLine("Netz: Cluster, Update-Download, KW-Hörplan " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    /// <summary>Trennen, während auf die Anmeldefrage gewartet wird: Der abgebrochene Lesevorgang darf nicht als unerwarteter Fehler in fehler.txt landen.</summary>
    private static void ClusterStopped()
    {
        int unseen = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> count = (_, e) => { if (e.Exception.ToString().Contains("Sockets")) Interlocked.Increment(ref unseen); };
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        TaskScheduler.UnobservedTaskException += count;
        try
        {
            for (int i = 0; i < 5; i++)
            {
                using var reading = new ManualResetEventSlim();
                using var client = new DxClusterClient();
                client.State += (_, text) => { if (text.StartsWith(L.F("Anmeldung bei {0} …", "127.0.0.1").Split("127")[0], StringComparison.Ordinal)) reading.Set(); };
                client.Start("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, "W9XYZ");
                using var accepted = server.AcceptTcpClient();
                Check(reading.Wait(5000), "Cluster: keine Anmeldung");
                Thread.Sleep(100);
                client.Stop();
                Thread.Sleep(50);
            }
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Check(unseen == 0, $"Cluster getrennt: {unseen} abgebrochene Lesevorgänge nicht abgefangen");
        }
        finally { TaskScheduler.UnobservedTaskException -= count; server.Stop(); }
    }

    /// <summary>Der Cluster nimmt an und legt sofort auf: Die Wartezeit muss trotzdem wachsen.</summary>
    private static void ClusterHangsUp()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        _ = Task.Run(() => { try { while (true) server.AcceptTcpClient().Close(); } catch (SocketException) { } catch (InvalidOperationException) { } });
        var states = new List<string>();
        using var waiting = new ManualResetEventSlim();
        using var client = new DxClusterClient { RetrySeconds = [0, 1, 77] };
        client.State += (_, text) => { lock (states) states.Add(text); if (text.Contains(" 77 s")) waiting.Set(); };
        client.Start("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, "W9XYZ");
        Check(waiting.Wait(15000), "Cluster, der gleich auflegt, wird ohne wachsende Pause angerufen");
        client.Stop();
        server.Stop();
        lock (states) Check(states.Count(s => s.StartsWith(L.T("Verbinde mit "), StringComparison.Ordinal)) == 3, "Zahl der Versuche: " + string.Join(" | ", states));
    }

    /// <summary>
    /// Begrüßung wie bei dxc.ve7cc.net: Das Wort „callsign“ steht schon im Text, gefragt wird erst am Ende, und was vorher kommt, verwirft der Cluster.
    /// </summary>
    private static void ClusterSignsIn()
    {
        foreach (string text in new[] { "login: ", "Please enter your call:", "Your callsign?", "login:" }) Check(ClusterLogin.IsQuestion(text), "Frage erkannt: " + text);
        foreach (string text in new[] { "*     Please login with a callsign indicating your country", "Portable calls are ok", "Last login: 30-Dec-2026", "New commands:" }) Check(!ClusterLogin.IsQuestion(text), "keine Frage: " + text);
        var refused = new ClusterLogin("DL0TST-2");
        refused.Received("login:"); Check(refused.AnswerNow(ClusterLogin.Quiet) && !refused.AnswerNow(TimeSpan.FromMinutes(1)), "eine Frage, eine Antwort");
        refused.Received("DL0TST-2"); refused.Received("Sorry DL0TST-2 is an invalid callsign"); Check(!refused.Done, "Echo und Ablehnung sind keine Anmeldung");
        refused.Received("login:"); Check(refused.AnswerNow(ClusterLogin.Quiet), "erneute Frage beantworten");
        refused.Received("DL0TST de TEST-1 >"); Check(refused.Done && refused.Ready, "Eingabezeile ohne Zusatz -2");

        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string early = "", call = "", history = "";
        bool greenEarly = false;
        using var signedIn = new ManualResetEventSlim();
        using var asked = new ManualResetEventSlim();
        _ = Task.Run(() =>
        {
            try
            {
                using var c = server.AcceptTcpClient();
                using var s = c.GetStream();
                using var r = new StreamReader(s, Encoding.ASCII);
                void Say(string text) => s.Write(Encoding.ASCII.GetBytes(text));
                Say("Running CC Cluster software version 3.397\r\n*     Please login with a callsign indicating your country\r\n");
                Thread.Sleep(700); // Pause mitten in der Begrüßung
                Say("*     Portable calls are ok\r\nNew commands:\r\n");
                Thread.Sleep(100);
                while (s.DataAvailable) early += (char)s.ReadByte();
                Say("Please enter your call:");
                call = r.ReadLine() ?? "";
                greenEarly = signedIn.IsSet;
                Say("DL0TST de TEST-1 31-Dec-2026 0951Z CCC >"); // Eingabezeile ohne Zeilenende
                history = r.ReadLine() ?? "";
                asked.Set();
                Thread.Sleep(500);
            }
            catch (IOException) { }
            catch (SocketException) { }
        });
        using var client = new DxClusterClient();
        client.State += (ok, _) => { if (ok) signedIn.Set(); };
        client.Start("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, "DL0TST");
        Check(asked.Wait(15000), "Anmeldung nach langer Begrüßung kommt nicht zustande");
        Check(early == "" && call == "DL0TST" && history == DxClusterClient.HistoryCommand, "Anmeldung: zu früh „" + early.Trim() + "“, Rufzeichen „" + call + "“, danach „" + history + "“");
        Check(!greenEarly && signedIn.IsSet, "„Verbunden“ erst nach der Anmeldung");
        client.Stop();
        server.Stop();
    }

    /// <summary>Liefert einmal Daten, dann nichts mehr.</summary>
    private sealed class StalledStream(byte[] first) : MemoryStream(first)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            int n = Read(buffer.Span);
            if (n == 0) await Task.Delay(Timeout.Infinite, cancel).ConfigureAwait(false);
            return n;
        }
    }

    private static async Task Download()
    {
        var data = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        var percent = new List<int>();
        using (var target = new MemoryStream())
        {
            await Updater.CopyAsync(new MemoryStream(data), target, data.Length, percent.Add, TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false);
            Check(target.ToArray().AsSpan().SequenceEqual(data) && percent.Last() == 100 && percent.Distinct().Count() == percent.Count, "Download vollständig, jeder Prozentwert einmal");
        }
        try { await Updater.CopyAsync(new StalledStream(data), Stream.Null, data.Length * 2, _ => { }, TimeSpan.FromMilliseconds(200), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); Check(false, "hängender Download endet"); }
        catch (IOException) { }
        using var stop = new CancellationTokenSource(200);
        try { await Updater.CopyAsync(new StalledStream(data), Stream.Null, 0, _ => { }, TimeSpan.FromMinutes(1), stop.Token).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); Check(false, "Abbrechen beendet den Download"); }
        catch (OperationCanceledException) { }
    }

    private sealed class Answer(string text) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.Latin1) });
    }

    private static void Schedule()
    {
        static string[] Plan(string day, string station) => ["# EiBi b26, geladen " + day + " – " + ShortwaveSchedule.AllLanguagesMark + ShortwaveSchedule.NumbersMark, "6070;0000-2400;;D;" + station + ";D;Eu;;1;;"];
        string First(string[] saved, string[] builtIn) => ShortwaveSchedule.Choose(saved, builtIn, out _, out _)[0].Station;
        Check(First(Plan("2026-12-20", "gespeichert"), Plan("2026-12-13", "neu")) == "gespeichert" && First(Plan("2026-12-13", "gespeichert"), Plan("2026-12-13", "neu")) == "gespeichert", "gespeicherter Plan gilt");
        Check(First(Plan("2026-12-01", "gespeichert"), Plan("2026-12-13", "neu")) == "neu", "mitgelieferter Plan ist neuer");
        Check(First([], Plan("2026-12-13", "neu")) == "neu" && First(["# EiBi b26, geladen 2026-12-20", "6070;0000-2400;;D;alt;D;Eu;;1;;"], Plan("2026-12-13", "neu")) == "neu", "ohne oder mit altem Stand");
        // Sonnendaten der NOAA: heutiger und früherer Aufbau
        Check(Propagation.ParseFlux("[{\"flux\":111,\"time_tag\":\"2026-12-29T20:00:00\"}]") == 111 && Propagation.ParseFlux("{\"Flux\":\"142\",\"TimeStamp\":\"2026-12-13\"}") == 142 && Propagation.ParseFlux("<html>") == null, "Sonnenfluss");
        Check(Propagation.ParseKp("[{\"time_tag\":\"2026-12-23T00:00:00\",\"Kp\":0.67,\"a_running\":3},{\"time_tag\":\"2026-12-30T00:00:00\",\"Kp\":4.33,\"a_running\":32}]") == 4.33
            && Propagation.ParseKp("[[\"time_tag\",\"Kp\"],[\"2026-12-13 12:00:00.000\",\"1.67\"],[\"2026-12-13 15:00:00.000\",\"2.33\"]]") == 2.33 && Propagation.ParseKp("[]") == null, "K-Index");
        // Sendung über Mitternacht am letzten Tag ihres Zeitraums; Suche mit Komma
        var late = new Broadcast { Khz = 5815.5, StartMin = 23 * 60, EndMin = 60, StartDate = "0112", StopDate = "3012", IsNumbers = true };
        Check(late.OnAir(new DateTime(2026, 12, 30, 23, 30, 0)) && late.OnAir(new DateTime(2026, 12, 31, 0, 30, 0)) && !late.OnAir(new DateTime(2026, 12, 31, 23, 30, 0)) && !late.OnAir(new DateTime(2026, 12, 1, 0, 30, 0)), "Sendung über Mitternacht am Rand des Zeitraums");
        Check(late.KhzStartsWith("5815,5") && late.KhzStartsWith("5815.5") && late.KhzStartsWith("58") && !late.KhzStartsWith("5816"), "Suche nach Frequenz mit Komma");
        // Spalten: Der Sender bleibt in jedem Fenster lesbar, nichts überlappt oder ragt hinaus
        foreach (bool broadcast in new[] { true, false })
            for (int width = 820; width <= 2000; width += 20)
            {
                var x = KwSchedulePage.Columns(width, broadcast);
                Check(x.Zip(x.Skip(1), (a, b) => b >= a).All(good => good) && x[6] - x[5] >= (broadcast ? 200 : 140) && x[^1] + 90 <= width, "KW-Hörplan: Spalten bei Breite " + width);
                x = BeaconPage.Columns(width, broadcast);
                Check(x.Zip(x.Skip(1), (a, b) => b >= a).All(good => good) && x[^1] + (broadcast ? 80 : 190) <= width, "Baken: Spalten bei Breite " + width);
            }
        // abgeschnittene Beschreibung: Standorte und Länder bleiben, nichts wird gespeichert
        var before = File.Exists(ShortwaveInfo.CacheFile) ? File.GetLastWriteTimeUtc(ShortwaveInfo.CacheFile) : DateTime.MinValue;
        using var http = new HttpClient(new Answer("   II) Country codes\r\n   AFG  Afghanistan\r\n   IV) Transmitter site codes\r\n   AFG: Kabul 34N32-69E20\r\n"));
        ShortwaveInfo.DownloadAsync(http).GetAwaiter().GetResult();
        var after = File.Exists(ShortwaveInfo.CacheFile) ? File.GetLastWriteTimeUtc(ShortwaveInfo.CacheFile) : DateTime.MinValue;
        Check(before == after && ShortwaveInfo.SiteOf(new Broadcast { Itu = "LTU", Site = "" }) != null | ShortwaveInfo.CountryName("LTU") != "LTU", "unvollständige EiBi-Beschreibung übernommen");
    }
}
