#nullable enable
using System;
using System.Collections.Generic;

namespace Ft991aBackup.Satellites
{
    /// <summary>Ein Überflug vom Aufgang bis zum Untergang (UTC) mit Richtung und größter Höhe über dem Horizont.</summary>
    internal sealed record Pass(DateTime Rise, DateTime Top, DateTime Set, double RiseAzimuth, double TopAzimuth, double SetAzimuth, double Elevation)
    {
        internal TimeSpan Duration => Set - Rise;
        internal bool Running(DateTime utc) => utc >= Rise && utc < Set;
    }

    internal static class PassFinder
    {
        /// <summary>Kürzer als jeder nutzbare Überflug; die Höhepunkte dazwischen werden genau bestimmt.</summary>
        private static readonly TimeSpan Step = TimeSpan.FromSeconds(60);
        /// <summary>Ein Überflug, der beim Start der Rechnung schon läuft, hat höchstens so lange vorher begonnen.</summary>
        private static readonly TimeSpan Before = TimeSpan.FromMinutes(35);

        /// <summary>Überflüge, die nach <paramref name="from"/> enden und vor <paramref name="until"/> beginnen, mindestens so hoch wie angegeben.</summary>
        internal static List<Pass> Find(Sgp4 orbit, Observer place, DateTime from, DateTime until, double minElevation)
        {
            var found = new List<Pass>();
            double El(DateTime t) => orbit.At(t, place)?.Elevation ?? -90;
            var t0 = from - Before;
            double a = El(t0), b = El(t0 + Step);
            for (var t = t0 + Step; t < until + Before; t += Step)
            {
                double c = El(t + Step);
                if (b >= a && b > c && b > -6)
                {
                    DateTime lo = t - Step, hi = t + Step;
                    while ((hi - lo).TotalSeconds > 0.5)
                    {
                        var third = (hi - lo) / 3;
                        if (El(lo + third) < El(hi - third)) lo += third; else hi -= third;
                    }
                    var top = lo + (hi - lo) / 2;
                    double max = El(top);
                    if (max > 0 && max >= minElevation)
                    {
                        DateTime rise = Crossing(El, top, -1), set = Crossing(El, top, 1);
                        if (set > from && rise < until && orbit.At(rise, place) is { } r && orbit.At(top, place) is { } m && orbit.At(set, place) is { } s)
                            found.Add(new Pass(rise, top, set, r.Azimuth, m.Azimuth, s.Azimuth, max));
                    }
                }
                (a, b) = (b, c);
            }
            return found;
        }

        /// <summary>Horizontdurchgang vor (−1) oder nach (+1) dem Höhepunkt, auf eine Viertelsekunde.</summary>
        private static DateTime Crossing(Func<DateTime, double> el, DateTime top, int direction)
        {
            DateTime up = top, down = top;
            for (int i = 0; i < 120 && el(down) > 0; i++) { up = down; down += direction * Step; }
            while (Math.Abs((down - up).TotalSeconds) > 0.25)
            {
                var mid = up + (down - up) / 2;
                if (el(mid) > 0) up = mid; else down = mid;
            }
            return down;
        }
    }

    internal static class Doppler
    {
        private const double LightKmS = 299792.458;
        /// <summary>So kommt eine Aussendung des Satelliten hier an: Nähert er sich (Rate negativ), liegt sie höher.</summary>
        internal static double Received(double hz, double rateKmS) => hz * (1 - rateKmS / LightKmS);
        /// <summary>Umkehrung: Welche Frequenz am Satelliten gehört zur hier eingestellten?</summary>
        internal static double AtSatellite(double receivedHz, double rateKmS) => receivedHz / (1 - rateKmS / LightKmS);
    }
}
