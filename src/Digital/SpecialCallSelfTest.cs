// Selbsttest „Sonderrufzeichen“: FT8/FT4-Meldungen mit langen und zusammengesetzten Rufzeichen, ganze Kontakte zwischen zwei Stationen. Sendet nichts.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ft991aBackup.Logbook;

namespace Ft991aBackup.Digital;

internal static class SpecialCallSelfTest
{
    private static TextWriter log = TextWriter.Null;
    private static bool ok;

    private static void Check(bool condition, string what)
    {
        if (!condition) { ok = false; log.WriteLine("  Sonderrufzeichen FEHLER: " + what); }
    }

    public static bool Run(TextWriter output)
    {
        log = output; ok = true;
        try
        {
            Messages();
            Table();
            foreach (string mode in new[] { "FT8", "FT4" })
            {
                // Normale Rufzeichen genauso wie lange und zusammengesetzte, jeweils in beiden Rollen
                foreach (var (a, b) in new[] { ("K1ABC", "W9XYZ"), ("EG26XMAS", "W9XYZ"), ("PJ4/K1ABC", "W9XYZ"), ("K1ABC/3", "W9XYZ"), ("K1ABC/P", "W9XYZ"),
                    ("YW18FIFA", "W9XYZ/P"), ("K1ABC/R", "W9XYZ/P"), ("LZ1876SMB", "3DA0XY") })
                {
                    Contact(mode, a, b, false);
                    Contact(mode, b, a, false);
                }
                Contact(mode, "EG26XMAS", "W9XYZ", true);
            }
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        log.WriteLine("Sonderrufzeichen in FT8/FT4: Meldungen, Kurzcodes, Kontakte vom Anruf bis 73 mit Logbuch " + (ok ? "OK" : "FEHLER"));
        return ok;
    }

    private static void Messages()
    {
        const string special = "EG26XMAS", my = "W9XYZ";
        foreach (var (to, de, extra, want) in new[]
        {
            (special, my, "JN58", "<EG26XMAS> W9XYZ JN58"), (special, my, "", "<EG26XMAS> W9XYZ"), (special, my, "-08", "<EG26XMAS> W9XYZ -08"),
            (special, my, "R+03", "<EG26XMAS> W9XYZ R+03"), (special, my, "RR73", "EG26XMAS <W9XYZ> RR73"), (special, my, "73", "EG26XMAS <W9XYZ> 73"),
            (my, special, "JN58", "<W9XYZ> EG26XMAS"), (my, special, "-08", "W9XYZ <EG26XMAS> -08"), (my, special, "R-08", "W9XYZ <EG26XMAS> R-08"), (my, special, "RR73", "<W9XYZ> EG26XMAS RR73"),
            ("K1ABC", my, "JN58", "K1ABC W9XYZ JN58"), ("K1ABC/P", my, "-08", "K1ABC/P W9XYZ -08"), ("K1ABC", my, "RR73", "K1ABC W9XYZ RR73"), ("K1ABC", my, "", "K1ABC W9XYZ")
        })
        {
            string text = Ftx.Compose(to, de, extra);
            Check(text == want, $"{to} {de} {extra} → {text}");
            Check(Ftx.Pack(text) is { } bits && Ftx.Unpack(bits, new FtxCallHash(() => [to, de])) == text, "hin und zurück: " + text);
        }
        // Von Hand ohne Klammern geschrieben
        var known = new FtxCallHash(() => [special, my]);
        Check(Ftx.Pack("EG26XMAS W9XYZ JN58") is { } typed && Ftx.Unpack(typed, known) == "<EG26XMAS> W9XYZ JN58", "ohne Klammern geschrieben");
        Check(Ftx.Pack("TNX BOB JO31") is { } free && Ftx.Unpack(free, known) == "TNX BOB JO31", "freier Text bleibt freier Text");
        Check(TxSignal.Create(new TxRequest("FT8", "EG26XMAS W9XYZ/3 -08", 1000), "W9XYZ/3", out var error) is null && error.Length > 0 && !error.Contains("13"), "zwei lange Rufzeichen: " + error);
        Check(TxSignal.Template("FT8", "W9XYZ/3", "JN58", 0) == "CQ W9XYZ/3" && TxSignal.Template("FT8", "W9XYZ/P", "JN58", 0) == "CQ W9XYZ/P JN58", "eigener CQ-Ruf");
        foreach (string call in new[] { "K1ABC", special, "PJ4/K1ABC", "K1ABC/3", "DL/K1ABC/P", "LZ1876SMB", "9A100TESLA", "3DA0XY" }) Check(Ftx.IsCall(call), "Rufzeichen " + call);
        foreach (string word in new[] { "", "JO31", "RR73", "73", "R-12", "...", "TNX", "DX", "123", "K1ABC/", "EG26XMASXMAS" }) Check(!Ftx.IsCall(word), "kein Rufzeichen: " + word);
        Check(QsoFlow.Parse("<...> EG26XMAS RR73") is null && QsoFlow.Parse("W9XYZ <...> -03") is null, "unbekannter Kurzcode");
    }

    /// <summary>Kurzcodes: eigenes Rufzeichen und Gegenstation ohne vorherigen Empfang, sonst das zuletzt gehörte.</summary>
    private static void Table()
    {
        byte[] answer = Ftx.Pack("<W9XYZ> EG26XMAS RR73")!, report = Ftx.Pack("W9XYZ <EG26XMAS> -03")!;
        Check(Ftx.Unpack(answer, new FtxCallHash()) == "<...> EG26XMAS RR73" && Ftx.Unpack(report, new FtxCallHash()) == "W9XYZ <...> -03", "Kurzcode ohne Kenntnis");
        uint wanted = Ftx.HashCall("W9XYZ", null) >> 10;
        var same = new List<string>();
        for (int i = 0; same.Count < 2 && i < 175760; i++)
        {
            string call = $"DL{i % 10}{(char)('A' + i / 10 % 26)}{(char)('A' + i / 260 % 26)}{(char)('A' + i / 6760 % 26)}";
            if (Ftx.HashCall(call, null) >> 10 == wanted) same.Add(call);
        }
        string partner = "EG26XMAS", own = "W9XYZ";
        var table = new FtxCallHash(() => [own, partner]);
        foreach (string call in same) Ftx.HashCall(call, table);
        Check(Ftx.Unpack(answer, table) == "<W9XYZ> EG26XMAS RR73" && Ftx.Unpack(report, table) == "W9XYZ <EG26XMAS> -03", "eigenes Rufzeichen und Gegenstation haben Vorrang");
        own = partner = "";
        foreach (string call in same) Ftx.HashCall(call, table); // das Lesen eben hat W9XYZ wieder als letztes gemerkt
        Check(Ftx.Unpack(answer, table) == $"<{same[1]}> EG26XMAS RR73", "zuletzt gehörtes Rufzeichen gilt");
        for (int i = 0; i < 6000; i++) table.Save("K1ABC", (uint)i);
        own = "W9XYZ";
        Check(Ftx.Unpack(answer, table) == "<W9XYZ> EG26XMAS RR73", "eigenes Rufzeichen auch nach langem Empfang");
    }

    /// <summary>Eine Station mit Ablauf, Kurzcode-Tabelle und Logbuch wie im Reiter Digital.</summary>
    private sealed class Station
    {
        internal readonly string Call;
        internal readonly QsoFlow Flow = new();
        internal readonly QsoRunner Runner;
        internal readonly FtxCallHash Calls;
        internal readonly ContactTracker Contacts = new();
        internal readonly List<QsoRecord> Log = [];
        internal readonly List<string> Sent = [];

        internal Station(string mode, string call)
        {
            Call = call;
            Flow.Reset(mode);
            Runner = new(Flow);
            Calls = new(() => [Call, Flow.Partner]);
            Contacts.Completed += Log.Add;
        }

        internal string Next => Flow.Text(Flow.Step, Call, "JN58");
    }

    /// <summary>caller ruft CQ, answerer klickt darauf; danach laufen beide Seiten selbsttätig bis zum Ende. onAir: über erzeugten Ton und den Empfänger.</summary>
    private static void Contact(string mode, string caller, string answerer, bool onAir)
    {
        string name = $"{mode} {caller} mit {answerer}{(onAir ? " (Ton)" : "")}";
        var protocol = mode == "FT8" ? FtxProtocol.Ft8 : FtxProtocol.Ft4;
        double period = TxSignal.PeriodOf(mode);
        Station a = new(mode, caller), b = new(mode, answerer);
        long slot = 0;
        DateTimeOffset At(long n) => DateTimeOffset.UnixEpoch.AddSeconds(1_800_000_000 + n * period);

        FtxSpot? Transfer(string text, Station from, Station to)
        {
            var signal = TxSignal.Create(new TxRequest(mode, text, 1500), from.Call, out var error);
            Check(signal is not null, $"{name}: „{text}“ nicht sendbar: {error}");
            if (signal is null) return null;
            from.Sent.Add(text);
            from.Contacts.Ftx(mode, text, true, At(slot).UtcDateTime, 14075500, from.Call);
            from.Runner.Sent(text, from.Next, At(slot).AddSeconds(0.5));
            from.Flow.Sent(text, from.Call, "JN58");
            from.Runner.Ended(true, At(slot).AddSeconds(period - 2));
            string? heard = onAir ? Receive(protocol, signal, to.Calls, At(slot)) : Ftx.Unpack(Ftx.Pack(text)!, to.Calls);
            Check(heard is not null && !heard.Contains("..."), $"{name}: „{text}“ kommt an als „{heard}“");
            return heard is null ? null : new FtxSpot(mode, At(slot), -7, 0, 1500, heard);
        }

        if (Transfer(a.Next, a, b) is not { } cq || !b.Flow.Click(cq, b.Call)) { Check(false, name + ": CQ nicht anklickbar"); return; }
        b.Contacts.Ftx(mode, cq.Message, false, At(slot).UtcDateTime, 14074000, b.Call);
        Check(b.Flow.Partner == caller && FtxLook.IsCq(cq), $"{name}: Gegenstation {b.Flow.Partner}");
        b.Runner.Arm();
        var (sender, receiver) = (b, a);
        while (++slot < 12)
        {
            if (Transfer(sender.Next, sender, receiver) is not { } spot) return;
            receiver.Contacts.Ftx(mode, spot.Message, false, At(slot).UtcDateTime, 14074000, receiver.Call);
            Check(QsoFlow.IsFor(spot.Message, receiver.Call) && !QsoFlow.IsFor(spot.Message, sender.Call), $"{name}: „{spot.Message}“ nicht als Meldung an {receiver.Call} erkannt");
            if (receiver.Flow.Partner.Length == 0)
            {
                Check(receiver.Flow.Click(spot, receiver.Call), $"{name}: Anruf „{spot.Message}“ nicht anklickbar");
                receiver.Runner.Arm();
            }
            else
            {
                receiver.Flow.Receive(spot, receiver.Call);
                receiver.Runner.Heard(spot, receiver.Call);
                if (receiver.Runner.SlotDecoded(At(slot)) != QsoAction.Send) break;
            }
            (sender, receiver) = (receiver, sender);
        }
        Check(b.Sent.Count == 3 && a.Sent.Count == 3 && a.Flow.Done && b.Flow.Done && !a.Runner.Active, $"{name}: Ablauf {string.Join(" | ", a.Sent.Zip(b.Sent, (x, y) => x + " | " + y))}");
        foreach (var (me, other) in new[] { (a, b), (b, a) })
            Check(me.Log.Count == 1 && me.Log[0].Call == other.Call && me.Log[0]["RST_SENT"] == "-07" && me.Log[0]["RST_RCVD"] == "-07", $"{name}: Logbuch von {me.Call}: {string.Join(", ", me.Log.Select(r => r.Call))}");
        if (caller == "K1ABC" && answerer == "W9XYZ")
            Check(string.Join(" | ", b.Sent) == "K1ABC W9XYZ JN58 | K1ABC W9XYZ R-07 | K1ABC W9XYZ 73" && string.Join(" | ", a.Sent) == "CQ K1ABC JN58 | W9XYZ K1ABC -07 | W9XYZ K1ABC RR73", name + ": normale Meldungen verändert");
    }

    /// <summary>Sendesignal mit etwas Rauschen durch den Empfänger.</summary>
    private static string? Receive(FtxProtocol protocol, TxSignal signal, FtxCallHash calls, DateTimeOffset start)
    {
        const int rate = 12000;
        var wave = signal.Render(rate, false);
        var audio = new float[(int)(rate * protocol.SlotSeconds)];
        var random = new Random(3);
        for (int i = 0; i < audio.Length; i++) audio[i] = (float)(0.1 * (random.NextDouble() - 0.5));
        int offset = (int)(signal.StartOffset * rate);
        for (int i = 0; i < wave.Length && offset + i < audio.Length; i++) audio[offset + i] += 0.1f * wave[i];
        var spots = new List<FtxSpot>();
        var decoder = new FtxDecoder(rate, protocol, calls) { DecodeSynchronously = true };
        decoder.SpotDecoded += spots.Add;
        decoder.ProcessAt(audio, start.ToUnixTimeMilliseconds() / 1000.0);
        decoder.Flush();
        return spots.Count == 1 ? spots[0].Message : null;
    }
}
