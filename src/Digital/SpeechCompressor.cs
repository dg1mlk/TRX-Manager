// Sprachprozessor im Programm für das Mikrofon am PC (Wunsch DG1MLK 2027-01-02): In USB-D schaltet das Gerät seinen eigenen ab.
#nullable enable
using System;
using System.Collections.Generic;

namespace Ft991aBackup.Digital;

/// <summary>
/// Hebt leise Silben an und hält laute unter −4 dBFS, die mittlere Leistung steigt dadurch. Angehoben wird nur, was sich vom Grundrauschen abhebt:
/// Das Rauschen wird laufend mitgemessen, in Sprechpausen bleibt der Ton, wie er ist. Der Ton läuft 5 ms verzögert, damit die Regelung vor dem Laut da ist.
/// </summary>
internal sealed class SpeechCompressor(int rate)
{
    internal const int MaxLevel = 10;
    /// <summary>Anhebung je Stufe in dB (10 = 15 dB) und Spitzenpegel der lauten Stellen.</summary>
    internal const double DbPerLevel = 1.5, TargetDb = -4;
    /// <summary>So weit über dem Grundrauschen beginnt die Anhebung und ab hier ist sie voll.</summary>
    internal const double OpenFromDb = 6, OpenFullDb = 13;
    /// <summary>Darunter ist es nie Sprache.</summary>
    private const double SilenceDb = -60;
    private const double LookSeconds = 0.005, EnvelopeRelease = 0.05, GainAttack = 0.0015, GainRelease = 0.04;
    private const double NoiseBlock = 0.05;
    private const int NoiseBlocks = 60; // 3 s: in dieser Zeit holt jeder einmal Luft

    private readonly double[] delay = new double[Math.Max(1, (int)(LookSeconds * rate))];
    private readonly double envelopeFall = Math.Exp(-1 / (EnvelopeRelease * rate)), attack = 1 - Math.Exp(-1 / (GainAttack * rate)), release = 1 - Math.Exp(-1 / (GainRelease * rate));
    private readonly double highPass = Math.Exp(-2 * Math.PI * 150 / rate);
    private readonly Limiter limiter = new();
    private readonly double[] quietest = new double[NoiseBlocks];
    private int at, blockAt, blocks;
    private double lowIn, lowOut, envelope, gainDb, blockSum, noiseDb = double.NaN;

    /// <summary>Ab from in der Liste verarbeiten. level 0 = unverändert, nur verzögert; so lässt es sich beim Sprechen ohne Knacken umschalten.</summary>
    internal void Process(List<short> samples, int from, int level)
    {
        if (from >= samples.Count) return;
        var block = new short[samples.Count - from];
        double most = Math.Clamp(level, 0, MaxLevel) * DbPerLevel;
        for (int i = 0; i < block.Length; i++)
        {
            double v = samples[from + i];
            // Brummen und Wind sollen die Regelung nicht steuern, hinaus gehen sie wie bisher
            lowOut = highPass * (lowOut + v - lowIn);
            lowIn = v;
            envelope = Math.Max(Math.Abs(lowOut), envelope * envelopeFall);
            Noise(lowOut);
            double want = Want(Db(envelope), most);
            gainDb += (want - gainDb) * (want < gainDb ? attack : release);
            double late = delay[at];
            delay[at] = v;
            at = (at + 1) % delay.Length;
            block[i] = (short)Math.Clamp(Math.Round(late * Math.Pow(10, gainDb / 20)), short.MinValue, short.MaxValue);
        }
        if (most > 0) block = limiter.Amplify(block, 1, rate);
        for (int i = 0; i < block.Length; i++) samples[from + i] = block[i];
    }

    private double Want(double db, double most)
    {
        if (most <= 0) return 0;
        double gain = Math.Min(most, TargetDb - db);
        if (gain <= 0) return gain;
        double above = db - Math.Max(SilenceDb, double.IsNaN(noiseDb) ? SilenceDb : noiseDb);
        return gain * Math.Clamp((above - OpenFromDb) / (OpenFullDb - OpenFromDb), 0, 1);
    }

    /// <summary>Grundrauschen: leisester Abschnitt von 50 ms in den letzten 3 s, als Spitzenwert gerechnet (Effektivwert + 12 dB).</summary>
    private void Noise(double v)
    {
        blockSum += v * v;
        if (++blockAt < NoiseBlock * rate) return;
        quietest[blocks++ % NoiseBlocks] = Db(Math.Sqrt(blockSum / blockAt)) + 12;
        (blockAt, blockSum) = (0, 0);
        double least = double.PositiveInfinity;
        for (int i = 0; i < Math.Min(blocks, NoiseBlocks); i++) least = Math.Min(least, quietest[i]);
        // Dauerton oder ununterbrochenes Reden ist kein Rauschen
        noiseDb = Math.Min(least, -30);
    }

    private static double Db(double value) => 20 * Math.Log10(Math.Max(value, 0.1) / 32768);
}
