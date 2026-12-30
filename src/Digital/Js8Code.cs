// JS8-Kanalkodierung: 72 Bit Nutzdaten + 3 Bit Kennung + CRC-12, LDPC (174,87), 79 Töne ohne Gray-Code.
// Verfahren nach ft8_lib von Kārlis Goba; CRC-Zusatz (XOR 42) nach fate von Robert Morris (beide MIT-Lizenz, siehe THIRD-PARTY-NOTICES.txt).
// Kein Code aus JS8Call oder WSJT-X.
#nullable enable
using System;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Nutzdaten sind 10 Byte: 72 Bit Inhalt und in den obersten drei Bits von Byte 9 die Kennung (1 = Anfang, 2 = Ende, 4 = reine Daten).</summary>
internal static partial class Js8Code
{
    internal const int N = 174, K = 87, M = 87;

    /// <summary>Costas-Folgen: „Normal“ dreimal dieselbe, alle anderen Geschwindigkeiten je Gruppe eine eigene.</summary>
    internal static readonly byte[][] CostasNormal = [[4, 2, 5, 6, 1, 3, 0], [4, 2, 5, 6, 1, 3, 0], [4, 2, 5, 6, 1, 3, 0]];
    internal static readonly byte[][] CostasOther = [[0, 6, 2, 3, 5, 4, 1], [1, 5, 0, 2, 3, 6, 4], [2, 5, 0, 6, 4, 1, 3]];
    /// <summary>JS8 legt die drei Bits unverändert auf den Ton.</summary>
    internal static readonly byte[] Direct = [0, 1, 2, 3, 4, 5, 6, 7];

    // erst beim ersten Zugriff: Die Tabellen stehen in einer anderen Datei und könnten vorher noch leer sein
    private static readonly Lazy<ulong[][]> Rows = new(BuildRows);
    private static readonly Lazy<(int Check, int Place)[][]> BitChecks = new(() =>
        Enumerable.Range(0, N).Select(bit => Enumerable.Range(0, M).Where(m => Checks[m].Contains((byte)bit)).Select(m => (m, Array.IndexOf(Checks[m], (byte)bit))).ToArray()).ToArray());

    internal static byte[] Payload(ulong high, byte low, int flags)
    {
        var p = new byte[10];
        for (var i = 0; i < 8; i++) p[i] = (byte)(high >> (56 - 8 * i));
        p[8] = low;
        p[9] = (byte)((flags & 7) << 5);
        return p;
    }

    internal static (ulong High, byte Low, int Flags) Split(byte[] payload)
    {
        ulong high = 0;
        for (var i = 0; i < 8; i++) high = high << 8 | payload[i];
        return (high, payload[8], payload[9] >> 5);
    }

    private static int Crc(byte[] payload)
    {
        // 75 Bit und ein Nullbit
        var remainder = 0;
        for (var i = 0; i < 76; i++)
        {
            if (i % 8 == 0) remainder ^= (i < 72 ? payload[i / 8] : payload[9] & 0xE0) << 4;
            remainder = (remainder & 0x800) != 0 ? remainder << 1 ^ 0xC06 : remainder << 1;
            remainder &= 0xFFF;
        }
        return remainder ^ 42;
    }

    /// <summary>Codewort als 174 einzelne Bits in Sendereihenfolge.</summary>
    internal static byte[] Codeword(byte[] payload)
    {
        var crc = Crc(payload);
        var word = new byte[N];
        var rows = Rows.Value;
        for (var j = 0; j < K; j++)
        {
            if ((j < 75 ? payload[j / 8] >> (7 - j % 8) & 1 : crc >> (86 - j) & 1) == 0) continue;
            for (var i = 0; i < N; i++) word[i] ^= (byte)(rows[j][i / 64] >> (i % 64) & 1);
        }
        return word;
    }

    /// <summary>Zeile j = Codewort, bei dem nur Nutzbit j gesetzt ist (Bit i des Codeworts = Bit i % 64 im Wort i / 64).</summary>
    private static ulong[][] BuildRows()
    {
        var parity = Generator.Select(Convert.FromHexString).ToArray();
        return Enumerable.Range(0, K).Select(j =>
        {
            var row = new ulong[3];
            void Set(int bit) => row[bit / 64] |= 1ul << (bit % 64);
            for (var i = 0; i < M; i++) if ((parity[i][j / 8] >> (7 - j % 8) & 1) != 0) Set(Order[i]);
            Set(Order[M + j]);
            return row;
        }).ToArray();
    }

    /// <summary>79 Töne (0–7): Costas · 29 Daten · Costas · 29 Daten · Costas.</summary>
    internal static byte[] Tones(byte[] payload, byte[][] costas)
    {
        var word = Codeword(payload);
        var tones = new byte[79];
        var bit = 0;
        for (var i = 0; i < 79; i++)
        {
            if (i % 36 < 7) { tones[i] = costas[i / 36][i % 36]; continue; }
            tones[i] = (byte)(word[bit] << 2 | word[bit + 1] << 1 | word[bit + 2]);
            bit += 3;
        }
        return tones;
    }

    /// <summary>Belief-Propagation; llr &gt; 0 bedeutet Bit 1. Wahr, wenn alle Prüfgleichungen aufgehen.</summary>
    internal static bool DecodeLdpc(float[] llr, int iterations, byte[] plain)
    {
        var bitChecks = BitChecks.Value;
        var toBit = new double[M, 7];
        var toCheck = new double[M, 7];
        var total = new double[N];
        for (var iteration = 0; ; iteration++)
        {
            for (var n = 0; n < N; n++)
            {
                total[n] = llr[n];
                foreach (var (m, place) in bitChecks[n]) total[n] += toBit[m, place];
                plain[n] = (byte)(total[n] > 0 ? 1 : 0);
            }
            if (Checks.All(check => check.Sum(n => plain[n]) % 2 == 0)) return true;
            if (iteration == iterations) return false;
            for (var m = 0; m < M; m++)
            {
                var check = Checks[m];
                for (var i = 0; i < check.Length; i++) toCheck[m, i] = Math.Tanh(-(total[check[i]] - toBit[m, i]) / 2);
                for (var i = 0; i < check.Length; i++)
                {
                    double product = 1;
                    for (var k = 0; k < check.Length; k++) if (k != i) product *= toCheck[m, k];
                    toBit[m, i] = -2 * Math.Atanh(Math.Clamp(product, -.9999999, .9999999));
                }
            }
        }
    }

    /// <summary>Nachdekodierung wie bei FT8, siehe <see cref="Ftx.DecodeOsd"/>.</summary>
    internal static void DecodeOsd(float[] llr, byte[] plain, out double distance) => Ftx.DecodeOsd(llr, plain, out distance, Rows.Value);

    /// <summary>174 Bit → Nutzdaten, wenn die CRC stimmt und etwas darin steht, sonst null.</summary>
    internal static byte[]? CheckCrc(byte[] plain)
    {
        var payload = new byte[10];
        var crc = 0;
        for (var j = 0; j < K; j++)
        {
            int bit = plain[Order[M + j]];
            if (j < 75) payload[j / 8] |= (byte)(bit << (7 - j % 8));
            else crc = crc << 1 | bit;
        }
        return Crc(payload) == crc && payload.Any(b => b != 0) ? payload : null;
    }
}
