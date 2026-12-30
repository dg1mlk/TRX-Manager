// FT8/FT4: Nachdekodierung nach Zuverlässigkeit (Ordered Statistics Decoding), wenn die LDPC-Iteration hängen bleibt.
#nullable enable
using System;
using System.Numerics;

namespace Ft991aBackup.Digital;

internal static partial class Ftx
{
    private const int Words = 3;                          // 174 Bit in 3 × 64 Bit
    // erst beim ersten Zugriff: Generator steht in einer anderen Datei und könnte vorher noch leer sein
    private static readonly Lazy<ulong[][]> GeneratorRows = new(BuildRows);

    /// <summary>Zeile j = Codewort, bei dem nur Nutzbit j gesetzt ist.</summary>
    private static ulong[][] BuildRows()
    {
        var rows = new ulong[K][];
        for (var j = 0; j < K; j++)
        {
            var row = new ulong[Words];
            row[j / 64] |= 1ul << (j % 64);
            for (var i = 0; i < M; i++)
                if ((Generator[i, j / 8] >> (7 - j % 8) & 1) != 0) row[(K + i) / 64] |= 1ul << ((K + i) % 64);
            rows[j] = row;
        }
        return rows;
    }

    /// <summary>
    /// Sucht das Codewort mit dem kleinsten Abstand zu llr: Die 91 zuverlässigsten unabhängigen Bits gelten als
    /// richtig, dazu werden ein und zwei falsche davon durchprobiert. distance: Summe |llr| der abweichenden Bits
    /// geteilt durch die Summe aller |llr| (0 = alles passt).
    /// </summary>
    /// <param name="generator">Codewörter der einzelnen Nutzbits; ohne Angabe die von FT8/FT4 (JS8 hat einen eigenen Code mit 87 Nutzbits).</param>
    internal static void DecodeOsd(float[] llr, byte[] plain, out double distance, ulong[][]? generator = null)
    {
        generator ??= GeneratorRows.Value;
        var K = generator.Length;
        var order = new int[N];
        var weight = new float[N];
        double total = 0;
        for (var i = 0; i < N; i++) { order[i] = i; weight[i] = -Math.Abs(llr[i]); total -= weight[i]; }
        Array.Sort(weight, order);

        // Spalten nach Zuverlässigkeit umordnen, dann auf Einheitsform bringen
        var rows = new ulong[K][];
        var position = new int[N];
        for (var i = 0; i < N; i++) position[order[i]] = i;
        for (var j = 0; j < K; j++)
        {
            var row = new ulong[Words];
            for (var w = 0; w < Words; w++)
                for (var bits = generator[j][w]; bits != 0; bits &= bits - 1)
                {
                    var p = position[w * 64 + BitOperations.TrailingZeroCount(bits)];
                    row[p / 64] |= 1ul << (p % 64);
                }
            rows[j] = row;
        }
        var pivot = new int[K];
        var rank = 0;
        for (var column = 0; column < N && rank < K; column++)
        {
            int w = column / 64, b = column % 64;
            var found = rank;
            while (found < K && (rows[found][w] >> b & 1) == 0) found++;
            if (found == K) continue;
            (rows[rank], rows[found]) = (rows[found], rows[rank]);
            var source = rows[rank];
            for (var r = 0; r < K; r++)
            {
                if (r == rank || (rows[r][w] >> b & 1) == 0) continue;
                for (var k = 0; k < Words; k++) rows[r][k] ^= source[k];
            }
            pivot[rank++] = column;
        }

        // Abweichung (Codewort XOR harte Entscheidung) für die Grundannahme
        var difference = new ulong[Words];
        for (var i = 0; i < N; i++) if (llr[order[i]] > 0) difference[i / 64] |= 1ul << (i % 64);
        var hard = (ulong[])difference.Clone();
        for (var r = 0; r < rank; r++)
            if ((hard[pivot[r] / 64] >> (pivot[r] % 64) & 1) != 0)
                for (var k = 0; k < Words; k++) difference[k] ^= rows[r][k];

        // Gewichte byteweise vorberechnet
        const int bytes = (N + 7) / 8;
        var table = new float[bytes * 256];
        for (var i = 0; i < bytes; i++)
            for (var v = 1; v < 256; v++)
            {
                var low = BitOperations.TrailingZeroCount(v);
                var index = i * 8 + low;
                table[i * 256 + v] = table[i * 256 + (v & (v - 1))] + (index < N ? -weight[index] : 0);
            }
        float Weight(ulong a, ulong b, ulong c, float limit)
        {
            float sum = 0;
            var offset = 0;
            for (var i = 0; i < 8; i++, offset += 256) sum += table[offset + (int)(a >> (8 * i) & 255)];
            if (sum >= limit) return sum;
            for (var i = 0; i < 8; i++, offset += 256) sum += table[offset + (int)(b >> (8 * i) & 255)];
            if (sum >= limit) return sum;
            for (var i = 0; i < bytes - 16; i++, offset += 256) sum += table[offset + (int)(c >> (8 * i) & 255)];
            return sum;
        }

        var best = Weight(difference[0], difference[1], difference[2], float.MaxValue);
        int first = -1, second = -1;
        for (var i = 0; i < rank; i++)
        {
            ulong a = difference[0] ^ rows[i][0], b = difference[1] ^ rows[i][1], c = difference[2] ^ rows[i][2];
            var d = Weight(a, b, c, best);
            if (d < best) { best = d; first = i; second = -1; }
            // Zwei Fehler nur unter den unsicheren zwei Dritteln suchen
            if (i < rank / 3) continue;
            for (var j = i + 1; j < rank; j++)
            {
                d = Weight(a ^ rows[j][0], b ^ rows[j][1], c ^ rows[j][2], best);
                if (d < best) { best = d; first = i; second = j; }
            }
        }
        foreach (var r in new[] { first, second })
            if (r >= 0) for (var k = 0; k < Words; k++) difference[k] ^= rows[r][k];
        for (var i = 0; i < N; i++)
            plain[order[i]] = (byte)((hard[i / 64] ^ difference[i / 64]) >> (i % 64) & 1);
        distance = total > 0 ? best / total : 1;
    }
}
