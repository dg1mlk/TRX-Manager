// Sendeton eines Durchgangs: Die Tonausgabe holt ihn blockweise ab, der Pegel lässt sich dabei verstellen.
#nullable enable
using System;

namespace Ft991aBackup.Digital;

/// <summary>
/// Signal mit Hüllkurve, der Pegel kommt erst beim Abholen dazu. So wirkt eine Änderung schon in der laufenden Sendung, nach dem Puffer der
/// Tonausgabe. Der Pegel gleitet mit <see cref="GlideSeconds"/> Zeitkonstante, damit nichts knackt.
/// </summary>
internal sealed class TxStream
{
    internal const double GlideSeconds = 0.015;
    private readonly object gate = new();
    private readonly float[] signal;
    private readonly short[] sent;
    private readonly double glide;
    private double gain, target;
    private int position;

    internal TxStream(float[] signal, int rate, double level)
    {
        this.signal = signal;
        Rate = rate;
        sent = new short[signal.Length];
        gain = target = Math.Clamp(level, 0, 1);
        glide = 1 - Math.Exp(-1 / (GlideSeconds * rate));
    }

    internal int Rate { get; }
    internal int Length => signal.Length;
    internal double Seconds => signal.Length / (double)Rate;

    /// <summary>Pegel 0 … 1; vor dem ersten Block gilt er sofort.</summary>
    internal double Level { get { lock (gate) return target; } set { lock (gate) { target = Math.Clamp(value, 0, 1); if (position == 0) gain = target; } } }

    /// <summary>Die nächsten Werte in block (Rest Stille). Ergebnis: Anzahl, 0 = zu Ende.</summary>
    internal int Read(short[] block)
    {
        lock (gate)
        {
            int n = Math.Min(block.Length, signal.Length - position);
            for (int i = 0; i < n; i++, position++)
            {
                if (gain != target) gain = Math.Abs(target - gain) < 1e-5 ? target : gain + (target - gain) * glide;
                block[i] = sent[position] = (short)Math.Round(Math.Clamp(signal[position] * gain, -1, 1) * 32767);
            }
            Array.Clear(block, n, block.Length - n);
            return n;
        }
    }

    /// <summary>Schon abgeholte Werte für das Spektrum: die letzten count vor end, davor und danach Stille.</summary>
    internal short[] Sent(long end, int count)
    {
        var part = new short[count];
        lock (gate)
        {
            long from = Math.Max(0, end - count), to = Math.Min(end, position);
            if (to > from) Array.Copy(sent, from, part, from - (end - count), to - from);
        }
        return part;
    }
}
