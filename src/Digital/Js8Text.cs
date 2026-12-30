// JS8-Text: Rahmen (72 Bit) aus Text bilden und wieder lesen, Wörterbuch-Kompression, Huffman-Code.
// Nach js8call/jsc von Jordan Sherer KN4CRD (varicode.cpp, jsc.cpp, Wörterbuch src\Data\js8-woerter.gz), MIT-Lizenz (siehe THIRD-PARTY-NOTICES.txt).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ft991aBackup.Digital;

internal enum Js8Kind { Heartbeat, Cq, Compound, CompoundDirected, Directed, Data }

/// <summary>
/// Inhalt eines gelesenen Rahmens. From/To können <see cref="Js8Text.Placeholder"/> sein: Dann steht das Rufzeichen im Rahmen davor oder danach.
/// Command beginnt meist mit einem Leerzeichen („ SNR“); Number ist der Rapport dazu.
/// </summary>
internal sealed record Js8Frame(Js8Kind Kind, bool First, bool Last)
{
    internal string From { get; init; } = "";
    internal string To { get; init; } = "";
    internal string Command { get; init; } = "";
    internal string Number { get; init; } = "";
    internal string Grid { get; init; } = "";
    internal string Text { get; init; } = "";
}

/// <summary>Ein Rahmen zum Senden und der Teil des Textes, der darin steckt.</summary>
internal sealed record Js8Part(byte[] Payload, string Text);

internal static class Js8Text
{
    internal const string Placeholder = "<....>";
    private const int FlagFirst = 1, FlagLast = 2, FlagData = 4;
    private const string Alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ /@";
    private const string Base41 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?";
    private const int BaseCalls = 37 * 36 * 10 * 27 * 27 * 27, BaseGrid = 180 * 180, UserGrid = BaseGrid + 10, NoGrid = (1 << 15) - 1;

    /// <summary>Gruppen und Platzhalter: Nummer = BaseCalls + 1 + Stelle.</summary>
    private static readonly string[] Groups = ("<....> @ALLCALL @JS8NET @DX/NA @DX/SA @DX/EU @DX/AS @DX/AF @DX/OC @DX/AN @REGION/1 @REGION/2 @REGION/3 @GROUP/0 @GROUP/1 "
        + "@GROUP/2 @GROUP/3 @GROUP/4 @GROUP/5 @GROUP/6 @GROUP/7 @GROUP/8 @GROUP/9 @COMMAND @CONTROL @NET @NTS @RESERVE/0 "
        + "@RESERVE/1 @RESERVE/2 @RESERVE/3 @RESERVE/4 @APRSIS @RAGCHEW @JS8 @EMCOMM @ARES @MARS @AMRRON @RACES @RAYNET @RADAR "
        + "@SKYWARN @CQ @HB @QSO @QSOPARTY @CONTEST @FIELDDAY @SOTA @IOTA @POTA @QRP @QRO").Split(' ');

    private static readonly string[] CqTexts = ["CQ CQ CQ", "CQ DX", "CQ QRP", "CQ CONTEST", "CQ FIELD", "CQ FD", "CQ CQ", "CQ"];

    /// <summary>Befehle mit ihrer Nummer. Bei gleicher Nummer steht der Text, der beim Lesen erscheint, zuerst.</summary>
    private static readonly (string Text, int Number)[] Commands =
    [
        (" SNR?", 0), ("?", 0), (" DIT DIT", 1), (" NACK", 2), (" HEARING?", 3), (" GRID?", 4), (">", 5), (" STATUS?", 6), (" STATUS", 7), (" HEARING", 8),
        (" MSG", 9), (" MSG TO:", 10), (" QUERY", 11), (" QUERY MSGS", 12), (" QUERY MSGS?", 12), (" QUERY CALL", 13), (" ACK", 14), (" GRID", 15),
        (" INFO?", 16), (" INFO", 17), (" FB", 18), (" HW CPY?", 19), (" SK", 20), (" RR", 21), (" QSL?", 22), (" QSL", 23), (" CMD", 24), (" SNR", 25),
        (" NO", 26), (" YES", 27), (" 73", 28), (" HEARTBEAT SNR", 29), (" AGN?", 30), (" ", 31)
    ];
    private const int CmdSnr = 25, CmdHeartbeatSnr = 29;
    /// <summary>Befehle, deren Text mit einer Prüfsumme endet.</summary>
    private static readonly int[] Checksummed = [5, 9, 10, 11, 12, 13, 24];

    private const RegexOptions Rx = RegexOptions.CultureInvariant;
    private const string CommandPattern = @"(?<cmd>\s?(?:AGN[?]|QSL[?]|HW CPY[?]|MSG TO[:]|SNR[?]|INFO[?]|GRID[?]|STATUS[?]|QUERY MSGS[?]|HEARING[?]"
        + @"|(?:(?:STATUS|HEARING|QUERY CALL|QUERY MSGS|QUERY|CMD|MSG|NACK|ACK|73|YES|NO|HEARTBEAT SNR|SNR|QSL|RR|SK|FB|INFO|GRID|DIT DIT)(?=[ ]|$))|[?> ]))?";
    private const string NumberPattern = @"(?<num>(?<=SNR)\s?[-+]?(?:3[01]|[0-2]?[0-9]))?";
    private static readonly Regex DirectedRx = new("^(?<callsign>[@]?[A-Z0-9/]+)" + CommandPattern + NumberPattern, Rx);
    private static readonly Regex HeartbeatRx = new(@"^\s*(?<callsign>[@](?:ALLCALL|HB)\s+)?(?<type>CQ CQ CQ|CQ DX|CQ QRP|CQ CONTEST|CQ FIELD|CQ FD|CQ CQ|CQ|HB|HEARTBEAT(?!\s+SNR))(?:\s(?<grid>[A-R]{2}[0-9]{2}))?\b", Rx);
    private static readonly Regex BaseCallRx = new(@"^[0-9A-Z]?[0-9A-Z][0-9][A-Z]{0,3}(/P)?$", Rx);
    private static readonly Regex LongCallRx = new(@"^@?[A-Z0-9/]{1,3}/?[A-Z0-9/]{0,3}/?[A-Z0-9/]{0,3}$", Rx);
    private static readonly Regex LetterDigitRx = new("[0-9][A-Z]|[A-Z][0-9]", Rx);
    private static readonly Regex PackableRx = new("^[0-9A-Z ][0-9A-Z][0-9][A-Z ]{3}$", Rx);
    private static readonly Regex GridRx = new("^[A-R]{2}[0-9]{2}$", Rx);

    // ------------------------------------------------------------------ Wörterbuch

    private static readonly Lazy<string[]> Words = new(() =>
    {
        using var packed = typeof(Js8Text).Assembly.GetManifestResourceStream("Ft991aBackup.js8-woerter.gz") ?? throw new InvalidOperationException("js8-woerter.gz");
        using var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress), Encoding.Latin1);
        return reader.ReadToEnd().Split('\0');
    });
    private static readonly Lazy<Dictionary<string, int>> WordIndex = new(() =>
    {
        var index = new Dictionary<string, int>(Words.Value.Length, StringComparer.Ordinal);
        for (var i = 0; i < Words.Value.Length; i++) index.TryAdd(Words.Value[i], i);
        return index;
    });
    private const int LongestWord = 26, Terminal = 7, Continue = 16 - Terminal;

    /// <summary>Bitfolge eines Worts: Gruppen zu 4 Bit, die letzte mit einem fünften Bit für das Leerzeichen dahinter.</summary>
    private static string WordBits(int index, bool space)
    {
        var bits = Bits((ulong)(index % Terminal << 1 | (space ? 1 : 0)), 5);
        for (var x = index / Terminal; x > 0; x /= Continue)
        {
            x--;
            bits = Bits((ulong)(x % Continue + Terminal), 4) + bits;
        }
        return bits;
    }

    /// <summary>Text in Wörter des Wörterbuchs zerlegen, immer das längste passende; Length zählt das Leerzeichen dahinter mit.</summary>
    private static IEnumerable<(string Bits, int Length)> Compress(string text)
    {
        var index = WordIndex.Value;
        var parts = text.Split(' ');
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            var rest = parts[i];
            if (rest.Length == 0 && !last) { yield return (WordBits(index[" "], false), 1); continue; }
            while (rest.Length > 0)
            {
                int length = Math.Min(rest.Length, LongestWord), word = -1;
                while (length > 0 && !index.TryGetValue(rest[..length], out word)) length--;
                if (length == 0) yield break; // kommt nach Clean nicht vor
                rest = rest[length..];
                var space = rest.Length == 0 && !last;
                yield return (WordBits(word, space), length + (space ? 1 : 0));
            }
        }
    }

    private static string Decompress(string bits)
    {
        var words = Words.Value;
        var text = new StringBuilder();
        long high = 0, block = Terminal, start = 0;   // start: erste Nummer mit so vielen Fortsetzungsgruppen
        for (var i = 0; i + 4 <= bits.Length;)
        {
            var group = (int)Value(bits.AsSpan(i, 4));
            i += 4;
            if (group >= Terminal)
            {
                high = high * Continue + group - Terminal;
                start += block;
                block *= Continue;
                if (high >= words.Length) break;
                continue;
            }
            var number = high * Terminal + group + start;
            if (number >= words.Length) break;
            text.Append(words[number]);
            if (i < bits.Length && bits[i] == '1') text.Append(' ');
            i++;
            (high, block, start) = (0, Terminal, 0);
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------ Huffman-Code (nur „Normal“)

    private static readonly Dictionary<char, string> Huffman = ("SP:01 E:100 T:1101 A:0011 O:11111 I:11100 N:10111 S:10100 H:00011 R:00000 D:111011 L:110011 C:110001 U:101101 M:101011 "
        + "W:001011 F:001001 G:000101 Y:000011 P:1111011 B:1111001 .:1110100 V:1100101 K:1100100 -:1100001 +:1100000 ?:1011001 "
        + "!:1011000 \":1010101 X:1010100 0:0010101 J:0010100 1:0010001 Q:0010000 2:0001001 Z:0001000 3:0000101 5:0000100 "
        + "4:11110101 9:11110100 8:11110001 6:11110000 7:11101011 /:11101010")
        .Split(' ').ToDictionary(p => p.StartsWith("SP", StringComparison.Ordinal) ? ' ' : p[0], p => p[(p.IndexOf(':', 1) + 1)..]);
    private static readonly Dictionary<string, char> HuffmanBack = Huffman.ToDictionary(p => p.Value, p => p.Key);

    private static string HuffmanText(string bits)
    {
        var text = new StringBuilder();
        for (int from = 0, length = 1; from + length <= bits.Length;)
        {
            if (HuffmanBack.TryGetValue(bits.Substring(from, length), out var c)) { text.Append(c); from += length; length = 1; }
            else if (++length > 8) break;
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------ Bits und Felder

    private static string Bits(ulong value, int count) => string.Create(count, value, (span, v) => { for (var i = span.Length - 1; i >= 0; i--, v >>= 1) span[i] = (char)('0' + (v & 1)); });
    private static ulong Value(ReadOnlySpan<char> bits) { ulong v = 0; foreach (var c in bits) v = v << 1 | (uint)(c - '0'); return v; }
    private static byte[] Payload(string bits72, int flags) => Js8Code.Payload(Value(bits72.AsSpan(0, 64)), (byte)Value(bits72.AsSpan(64, 8)), flags);

    /// <summary>Platz bis 72 Bit füllen: eine Null, danach Einsen.</summary>
    private static string Pad(string bits) => bits.PadRight(bits.Length + 1, '0').PadRight(72, '1');

    /// <summary>Rufzeichen (28 Bit), 0 = passt nicht. „/P“ wird extra gemeldet.</summary>
    internal static int PackCall(string call, out bool portable)
    {
        portable = false;
        var group = Array.IndexOf(Groups, call);
        if (group >= 0) return BaseCalls + 1 + group;
        if (call.EndsWith("/P", StringComparison.Ordinal)) { portable = true; call = call[..^2]; }
        if (call.StartsWith("3DA0", StringComparison.Ordinal)) call = "3D0" + call[4..];
        else if (call.StartsWith("3X", StringComparison.Ordinal) && call.Length > 2 && char.IsAsciiLetterUpper(call[2])) call = "Q" + call[2..];
        if (call.Length is < 2 or > 6) return 0;
        // Die Ziffer steht an dritter Stelle; ist beides möglich, gilt die Schreibweise ohne Leerzeichen davor
        var fit = new[] { call.PadRight(6), (" " + call).PadRight(6) }.FirstOrDefault(c => c.Length == 6 && PackableRx.IsMatch(c));
        if (fit is null) return 0;
        int Letter(char c) => c == ' ' ? 26 : c - 'A';
        var packed = Alnum.IndexOf(fit[0]);
        packed = 36 * packed + Alnum.IndexOf(fit[1]);
        packed = 10 * packed + (fit[2] - '0');
        for (var i = 3; i < 6; i++) packed = 27 * packed + Letter(fit[i]);
        return packed;
    }

    private static string? UnpackCall(int value, bool portable)
    {
        if (value > BaseCalls) return value - BaseCalls - 1 < Groups.Length ? Groups[value - BaseCalls - 1] : null;
        if (value == BaseCalls) return null;
        var c = new char[6];
        for (var i = 5; i >= 3; i--) { c[i] = Alnum[value % 27 + 10]; value /= 27; }
        c[2] = Alnum[value % 10]; value /= 10;
        c[1] = Alnum[value % 36]; value /= 36;
        c[0] = Alnum[value];
        var call = new string(c);
        if (call.StartsWith("3D0", StringComparison.Ordinal)) call = "3DA0" + call[3..];
        else if (call[0] == 'Q' && char.IsAsciiLetterUpper(call[1])) call = "3X" + call[1..];
        call = call.Trim();
        // Leerzeichen mittendrin gibt es in keinem Rufzeichen: Prüfsumme nur zufällig richtig
        return call.Contains(' ') || call.Length < 3 ? null : call + (portable ? "/P" : "");
    }

    /// <summary>Langes Rufzeichen (50 Bit): drei Dreiergruppen, dazwischen „/“ oder nichts.</summary>
    private static ulong PackLongCall(string call)
    {
        var w = call;
        if (w.Length > 3 && w[3] != '/') w = w.Insert(3, " ");
        if (w.Length > 7 && w[7] != '/') w = w.Insert(7, " ");
        if (w.Length > 11) return 0;
        w = w.PadRight(11);
        ulong packed = 0;
        for (var i = 0; i < 11; i++)
            packed = i is 3 or 7 ? packed * 2 + (w[i] == '/' ? 1u : 0u) : packed * 38 + (ulong)Alnum.IndexOf(w[i]);
        return packed;
    }

    private static string? UnpackLongCall(ulong packed)
    {
        var w = new char[11];
        for (var i = 10; i > 0; i--)
        {
            var size = i is 3 or 7 ? 2ul : 38ul;
            w[i] = size == 2 ? packed % 2 == 1 ? '/' : ' ' : Alnum[(int)(packed % 38)];
            packed /= size;
        }
        if (packed >= 39) return null;
        w[0] = Alnum[(int)packed];
        var call = new string(w).Replace(" ", "", StringComparison.Ordinal);
        return call == Placeholder || IsCall(call) ? call : null;
    }

    internal static int PackGrid(string grid) => GridRx.IsMatch(grid)
        ? (179 - 10 * (grid[0] - 'A') - (grid[2] - '0')) * 180 + 10 * (grid[1] - 'A') + (grid[3] - '0') : NoGrid;

    private static string UnpackGrid(int value)
    {
        if (value >= BaseGrid) return "";
        int lon = 179 - value / 180, lat = value % 180;
        return $"{(char)('A' + lon / 10)}{(char)('A' + lat / 10)}{lon % 10}{lat % 10}";
    }

    private static string Report(int value) => value.ToString("+00;-00;+00", CultureInfo.InvariantCulture);
    private static string CommandText(int number) => Commands.First(c => c.Number == number).Text;

    private static string CompoundFrame(Js8Kind kind, string call, int extra, int bits3)
    {
        var packed = PackLongCall(call);
        var type = kind switch { Js8Kind.Compound => 1, Js8Kind.CompoundDirected => 2, _ => 0 };
        return packed == 0 ? "" : Bits((ulong)type, 3) + Bits(packed, 50) + Bits((ulong)extra, 16) + Bits((ulong)bits3, 3);
    }

    /// <summary>CRC-16/KERMIT als drei Zeichen.</summary>
    internal static string Checksum(string text)
    {
        var crc = 0;
        foreach (var b in Encoding.Latin1.GetBytes(text))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0x8408 : crc >> 1;
        }
        return $"{Base41[crc / 1681]}{Base41[crc / 41 % 41]}{Base41[crc % 41]}";
    }

    internal static bool HasChecksum(string command) => Commands.Any(c => c.Text == command && Checksummed.Contains(c.Number));

    // ------------------------------------------------------------------ Rufzeichen

    /// <summary>Rufzeichen oder Gruppe, wie JS8 sie als Empfänger annimmt.</summary>
    internal static bool IsCall(string call) => Array.IndexOf(Groups, call) > 0 || (BaseCallRx.IsMatch(call) ? call.Length > 2 && LetterDigitRx.IsMatch(call) : IsLongCall(call));

    /// <summary>Nur in der langen Form übertragbar (Zusätze wie PJ4/K1ABC, eigene Gruppen).</summary>
    private static bool IsLongCall(string call)
    {
        if (Array.IndexOf(Groups, call) >= 0 || BaseCallRx.IsMatch(call) || !LongCallRx.IsMatch(call) || call.Replace("/", "", StringComparison.Ordinal).Length > 9) return false;
        return call.Contains('/') ? call.Any(char.IsAsciiDigit) || call[0] == '@' : call[0] == '@' ? call.Length > 1 : call.Length > 2 && LetterDigitRx.IsMatch(call);
    }

    internal static bool IsGroup(string call) => call.StartsWith('@');

    // ------------------------------------------------------------------ Senden

    /// <summary>Großbuchstaben, Umlaute ausgeschrieben, Zeilenumbrüche als Leerzeichen.</summary>
    internal static string Clean(string text) => Regex.Replace(text.ToUpperInvariant().Replace("Ä", "AE").Replace("Ö", "OE").Replace("Ü", "UE").Replace("ß", "SS").Replace("ẞ", "SS"), @"\s+", " ").Trim();

    /// <summary>Zeichen, die JS8 nicht überträgt.</summary>
    internal static string Unsupported(string text) => new(Clean(text).Where(c => c is < ' ' or > '~').Distinct().ToArray());

    /// <summary>
    /// Text in Rahmen zerlegen. Beginnt er mit einem Rufzeichen oder einer Gruppe, geht er dorthin; bei freiem Text steht das eigene Rufzeichen davor.
    /// fast: jede Geschwindigkeit außer „Normal“. Leer, wenn nichts zu senden ist.
    /// </summary>
    internal static List<Js8Part> Frames(string myCall, string grid, string text, bool fast)
    {
        var frames = new List<(string Bits, int Flags, string Text)>();
        var line = Clean(text);
        bool data = false, directed = false;
        if (line.StartsWith(myCall + ":", StringComparison.Ordinal) || line.StartsWith(myCall + " ", StringComparison.Ordinal)) line = line[(myCall.Length + 1)..].TrimStart();
        while (line.Length > 0)
        {
            if (!data && !directed)
            {
                if (HeartbeatRx.Match(line) is { Success: true } hb)
                {
                    var type = hb.Groups["type"].Value;
                    var cq = type.StartsWith("CQ", StringComparison.Ordinal);
                    var bits = CompoundFrame(Js8Kind.Heartbeat, myCall, PackGrid(hb.Groups["grid"].Value) | (cq ? 1 << 15 : 0), cq ? Array.IndexOf(CqTexts, type) : 0);
                    if (bits.Length == 0) return [];
                    frames.Add((bits, 0, hb.Value));
                    line = line[hb.Length..];
                    continue;
                }
                if (Directed(myCall, grid, line, frames, out var used, out var command))
                {
                    directed = true;
                    line = line[used..];
                    if (command.Contains(' ') || Checksummed.Contains(Commands.First(c => c.Text == command).Number))
                    {
                        line = line.TrimStart();
                        if (line.Length > 0 && HasChecksum(command)) line += " " + Checksum(line);
                    }
                    continue;
                }
                if (frames.Count == 0 && !line.Contains(myCall, StringComparison.Ordinal)) line = $"{myCall}: {line}";
            }
            var (dataBits, length) = Data(line, fast);
            if (length == 0) return []; // nicht darstellbares Zeichen
            data = true;
            frames.Add((dataBits, fast ? FlagData : 0, line[..length]));
            line = line[length..];
        }
        return frames.Select((f, i) => new Js8Part(Payload(f.Bits, f.Flags | (i == 0 ? FlagFirst : 0) | (i == frames.Count - 1 ? FlagLast : 0)), f.Text)).ToList();
    }

    private static bool Directed(string myCall, string grid, string line, List<(string, int, string)> frames, out int used, out string command)
    {
        used = 0;
        command = "";
        var match = DirectedRx.Match(line);
        if (!match.Success || !match.Groups["cmd"].Success) return false;
        string to = match.Groups["callsign"].Value, text = match.Groups["cmd"].Value;
        if (to == myCall || !IsCall(to) || GridRx.IsMatch(to)) return false; // „JN58 …“ ist ein Locator, kein Rufzeichen
        var found = Commands.Where(c => c.Text == text || c.Text == " " + text.Trim()).ToArray();
        if (found.Length == 0) return false;
        var number = found[0].Number;
        command = found[0].Text;
        var report = match.Groups["num"] is { Success: true } num ? Math.Clamp(int.Parse(num.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), -30, 31) + 31 : 0;
        if (IsLongCall(myCall) || IsLongCall(to))
        {
            var from = CompoundFrame(Js8Kind.Compound, myCall, PackGrid(grid), 0);
            var target = CompoundFrame(Js8Kind.CompoundDirected, to, UserGrid + (number is CmdSnr or CmdHeartbeatSnr ? 128 | (number == CmdHeartbeatSnr ? 64 : 0) | report : number), 0);
            if (from.Length == 0 || target.Length == 0) return false;
            frames.Add((from, 0, ""));
            frames.Add((target, 0, match.Value));
        }
        else
        {
            int de = PackCall(myCall, out var dePortable), an = PackCall(to, out var anPortable);
            if (de == 0 || an == 0) return false;
            frames.Add((Bits(3, 3) + Bits((ulong)de, 28) + Bits((ulong)an, 28) + Bits((ulong)number, 5) + Bits((ulong)((dePortable ? 128 : 0) | (anPortable ? 64 : 0) | report), 8), 0, match.Value));
        }
        used = match.Length;
        return true;
    }

    /// <summary>So viel Text wie möglich in einen Datenrahmen; Length = Zahl der untergebrachten Zeichen.</summary>
    private static (string Bits, int Length) Data(string line, bool fast)
    {
        (string, int) Fill(string prefix, IEnumerable<(string Bits, int Length)> codes)
        {
            var bits = new StringBuilder(prefix);
            var length = 0;
            foreach (var code in codes)
            {
                if (bits.Length + code.Bits.Length >= 72) break;
                bits.Append(code.Bits);
                length += code.Length;
            }
            return (Pad(bits.ToString()), length);
        }
        var words = Fill(fast ? "" : "11", Compress(line));
        if (fast || !line.All(Huffman.ContainsKey)) return words;
        var letters = Fill("10", line.Select(c => (Huffman[c], 1)));
        return letters.Item2 > words.Item2 ? letters : words;
    }

    // ------------------------------------------------------------------ Lesen

    /// <summary>Nutzdaten → Inhalt; null, wenn kein sinnvolles Rufzeichen herauskommt (Prüfsumme nur zufällig richtig).</summary>
    internal static Js8Frame? Read(byte[] payload)
    {
        var (high, low, flags) = Js8Code.Split(payload);
        bool first = (flags & FlagFirst) != 0, last = (flags & FlagLast) != 0;
        var bits = Bits(high, 64) + Bits(low, 8);
        if ((flags & FlagData) != 0)
        {
            var end = bits.LastIndexOf('0');
            return DataFrame(end < 0 ? "" : Decompress(bits[..end]));
        }
        if (bits[0] == '1')
        {
            var end = bits.LastIndexOf('0');
            if (end < 2) return null;
            return DataFrame(bits[1] == '1' ? Decompress(bits[2..end]) : HuffmanText(bits[2..end]));
        }
        Js8Frame? DataFrame(string text) => text.Length == 0 ? null : new Js8Frame(Js8Kind.Data, first, last) { Text = text };

        var type = (int)Value(bits.AsSpan(0, 3));
        if (type == 3)
        {
            int command = (int)Value(bits.AsSpan(59, 5)), number = low & 63;
            if (UnpackCall((int)Value(bits.AsSpan(3, 28)), (low & 128) != 0) is not { } from || UnpackCall((int)Value(bits.AsSpan(31, 28)), (low & 64) != 0) is not { } to || IsGroup(from)) return null;
            return new Js8Frame(Js8Kind.Directed, first, last)
            {
                From = from, To = to, Command = CommandText(command), Number = number == 0 ? "" : command is CmdSnr or CmdHeartbeatSnr ? Report(number - 31) : (number - 31).ToString(CultureInfo.InvariantCulture)
            };
        }
        if (UnpackLongCall(Value(bits.AsSpan(3, 50))) is not { } call) return null;
        int extra = (int)Value(bits.AsSpan(53, 16)), sub = low & 7;
        if (type == 0)
        {
            if (IsGroup(call)) return null;
            var cq = (extra & 0x8000) != 0;
            return new Js8Frame(cq ? Js8Kind.Cq : Js8Kind.Heartbeat, first, last) { From = call, Grid = UnpackGrid(extra & NoGrid), Text = cq ? CqTexts[sub] : "HB" };
        }
        if (type == 1) return IsGroup(call) ? null : new Js8Frame(Js8Kind.Compound, first, last) { From = call, Grid = UnpackGrid(extra) };
        extra -= UserGrid;
        if (extra is < 0 or >= NoGrid - UserGrid) return null;
        var known = (extra & 128) != 0 ? (extra & 64) != 0 ? CmdHeartbeatSnr : CmdSnr : extra;
        if (known > 31) return null;
        return new Js8Frame(Js8Kind.CompoundDirected, first, last) { To = call, Command = CommandText(known), Number = (extra & 128) != 0 && (extra & 63) != 0 ? Report((extra & 63) - 31) : "" };
    }
}
