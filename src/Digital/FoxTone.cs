// Sendeton beim Anruf einer DXpedition mit Fox/Hound (nach dem „FT8 DXpedition Mode User Guide“ von K1JT).
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Anruf zwischen 1000 und 2840 Hz, R+Rapport auf der Frequenz der DXpedition (300 bis 900 Hz).</summary>
internal static class FoxTone
{
    internal const int CallFrom = 1000, CallTo = 2840;
    /// <summary>Höchster Ton zum Anrufen, wenn das Gerät nur bis high Hz sendet (0 = unbekannt).</summary>
    internal static int Top(int high) => high > 0 ? Math.Min(CallTo, high - Width) : CallTo;

    /// <summary>Breite eines FT8-Signals mit etwas Abstand.</summary>
    private const int Width = 60;

    /// <summary>Liegt der Ton im Bereich zum Anrufen und auf keinem gehörten Anrufer?</summary>
    internal static bool Usable(double hz, IEnumerable<double> heard, int top = CallTo) => hz >= CallFrom && hz <= top && heard.All(h => Math.Abs(h - hz) >= Width);

    /// <summary>Mitte der größten Lücke zwischen den gehörten Anrufern.</summary>
    internal static int Free(IEnumerable<double> heard, int top = CallTo)
    {
        double from = CallFrom, best = -1, at = CallFrom;
        foreach (double hz in heard.Where(h => h > CallFrom - Width && h < top + Width).Order().Append(top + Width))
        {
            // Zwischen dem Ende des vorigen Signals und diesem muss das eigene ganz Platz haben
            double room = hz - Width - from;
            if (room > best) (best, at) = (room, from + Math.Max(0, room) / 2);
            from = Math.Max(from, hz + Width);
        }
        return (int)Math.Clamp(Math.Round(at / 10) * 10, CallFrom, top);
    }

    /// <summary>Ton für den R+Rapport: zuerst genau auf der Frequenz der DXpedition, jede zweite Wiederholung 300 Hz daneben, noch in deren Bereich.</summary>
    internal static double Answer(double foxHz, int alreadySent) => alreadySent % 2 == 0 ? foxHz : foxHz <= 600 ? foxHz + 300 : foxHz - 300;
}
