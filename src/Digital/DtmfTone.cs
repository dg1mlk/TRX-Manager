// DTMF-Töne für Relais und Echolink (Wunsch DG1MLK 2027-01-02).
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Zeichen und Tonpaare. Frequenzen, Mindestdauer (65 ms) und Anhebung der hohen Gruppe (1 bis 4 dB) nach ETSI ES 201 235-2.</summary>
internal static class Dtmf
{
    /// <summary>Tasten in der Reihenfolge des Tastenfelds, vier je Zeile.</summary>
    internal const string Keys = "123A456B789C*0#D";
    internal const int MaxLength = 32;
    /// <summary>Dauer eines Tons und ebenso der Pause danach, in Millisekunden.</summary>
    internal const int NormalMs = 100, SlowMs = 200;
    /// <summary>Stille nach dem Tasten, bis Rauschsperre und CTCSS-Auswertung des Relais offen sind.</summary>
    internal const double LeadSeconds = 0.5;
    /// <summary>Spitzenpegel beider Töne zusammen in dBFS, wie beim Rufton.</summary>
    internal const double PeakDb = -3;
    private const double HighOverLowDb = 2;
    private static readonly double[] Low = [697, 770, 852, 941], High = [1209, 1336, 1477, 1633];

    internal static (double Low, double High) Pair(char key)
    {
        int at = Keys.IndexOf(key);
        return at < 0 ? throw new ArgumentOutOfRangeException(nameof(key)) : (Low[at / 4], High[at % 4]);
    }

    /// <summary>Nur gültige Zeichen, Kleinbuchstaben werden groß; Leerzeichen und Striche aus kopiertem Text fallen weg.</summary>
    internal static string Clean(string text)
    {
        string code = string.Concat(text.ToUpperInvariant().Where(c => Keys.Contains(c)));
        return code.Length > MaxLength ? code[..MaxLength] : code;
    }

    /// <summary>Ein Zeichen mit der Pause danach anhängen; Anfang und Ende des Tons 5 ms weich.</summary>
    internal static void Append(List<short> to, char key, int ms, int rate)
    {
        var (low, high) = Pair(key);
        double twist = Math.Pow(10, HighOverLowDb / 20), lowPart = 32767 * Math.Pow(10, PeakDb / 20) / (1 + twist);
        int length = ms * rate / 1000;
        for (int i = 0; i < length; i++)
        {
            double edge = Math.Min(1, Math.Min(i, length - 1 - i) / (0.005 * rate));
            to.Add((short)(lowPart * edge * (Math.Sin(2 * Math.PI * low * i / rate) + twist * Math.Sin(2 * Math.PI * high * i / rate))));
        }
        for (int i = 0; i < length; i++) to.Add(0);
    }
}

/// <summary>Fertiger Ton, der statt des Mikrofons hinausgeht: Rufton oder DTMF-Folge. Nicht threadsicher, der Besitzer sperrt.</summary>
internal sealed class ToneClip
{
    private readonly List<short> data = [];
    private readonly List<(int At, int End, char Key)> marks = [];
    private int at;

    internal bool IsDtmf { get; private init; }
    internal bool Done => at >= data.Count;
    internal double SecondsLeft => (data.Count - at) / (double)IcomNetAudio.SampleRate;
    /// <summary>Zeichen, das gerade zu hören ist; '\0' = Pause.</summary>
    internal char Sounding => marks.FirstOrDefault(m => at > m.At && at <= m.End).Key;
    /// <summary>So viele Zeichen sind schon hinaus oder gerade dran, und wie viele es sind.</summary>
    internal (int Number, int Count) Progress => (marks.Count(m => at > m.At), marks.Count);
    internal short Next() => Done ? (short)0 : data[at++];

    internal static ToneClip Call()
    {
        var clip = new ToneClip();
        int total = (int)(VoiceTransmitter.CallSeconds * IcomNetAudio.SampleRate);
        for (int i = 0; i < total; i++)
        {
            double edge = Math.Min(1, Math.Min(i, total - 1 - i) / (0.005 * IcomNetAudio.SampleRate));
            clip.data.Add((short)(32767 * Math.Pow(10, VoiceTransmitter.CallDb / 20) * edge * Math.Sin(2 * Math.PI * VoiceTransmitter.CallHz * i / IcomNetAudio.SampleRate)));
        }
        return clip;
    }

    /// <param name="lead">Mit Stille davor (eigener Durchgang); mitten im Sprechen ist das Relais schon offen.</param>
    internal static ToneClip Code(string code, int ms, bool lead)
    {
        var clip = new ToneClip { IsDtmf = true };
        if (lead) clip.data.AddRange(new short[(int)(Dtmf.LeadSeconds * IcomNetAudio.SampleRate)]);
        clip.Append(code, ms);
        return clip;
    }

    /// <summary>Weitere Zeichen hinten anhängen.</summary>
    internal void Append(string code, int ms)
    {
        foreach (char key in code)
        {
            int from = data.Count;
            Dtmf.Append(data, key, ms, IcomNetAudio.SampleRate);
            marks.Add((from, from + ms * IcomNetAudio.SampleRate / 1000, key));
        }
    }
}
