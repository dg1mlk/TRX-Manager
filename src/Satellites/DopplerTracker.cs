#nullable enable
using System;

namespace Ft991aBackup.Satellites
{
    /// <summary>Was das Gerät gerade meldet.</summary>
    internal readonly record struct RadioNow(bool Connected, bool Transmitting, bool Vfo, long Hz);

    /// <summary>Warum die Korrektur endete; None = sie läuft.</summary>
    internal enum TrackEnd { None, PassOver, Retuned, Memory, Lost, Refused, User }

    /// <summary>
    /// Führt die Empfangsfrequenz während eines Überflugs nach. Nur Empfang: Er liefert Frequenzen für den VFO, nie Split, Ablage oder Senden,
    /// und schweigt, solange das Gerät sendet. Wird am Gerät gedreht, gilt das als Abstimmen im Umsetzer; weit daneben endet die Korrektur.
    /// </summary>
    internal sealed class DopplerTracker
    {
        /// <summary>So weit darf die Frequenz neben dem Umsetzer liegen (Bahnfehler, Frequenzablage des Geräts).</summary>
        internal const long Beyond = 5000;
        internal const int SsbStep = 20, FmStep = 500;
        private const int Same = 6; // Hz: Geräte runden auf 10 Hz
        private static readonly TimeSpan Answer = TimeSpan.FromSeconds(4), AfterTx = TimeSpan.FromSeconds(1.5), AfterKnob = TimeSpan.FromSeconds(1.2), MaxSilence = TimeSpan.FromSeconds(45);

        private readonly Func<DateTime, double?> rate;
        private long commanded, before;
        private bool confirmed;
        private int repeats;
        private DateTime sentAt, hold;
        private DateTime? silentSince;

        internal Satellite Satellite { get; }
        internal SatChannel Channel { get; }
        internal Pass Pass { get; }
        /// <summary>Gewählte Frequenz am Satelliten, ohne Doppler.</summary>
        internal double AtSatellite { get; private set; }
        internal TrackEnd End { get; private set; }
        internal bool Active => End == TrackEnd.None;
        internal double? Rate(DateTime utc) => rate(utc);

        /// <param name="rate">Änderung der Entfernung in km/s zu einer Zeit; null = Bahn unbekannt.</param>
        internal DopplerTracker(Satellite satellite, SatChannel channel, Pass pass, double atSatellite, Func<DateTime, double?> rate)
        {
            (Satellite, Channel, Pass, this.rate) = (satellite, channel, pass, rate);
            AtSatellite = atSatellite;
        }

        /// <summary>Erste Einstellung; der Aufrufer stellt sie mit der Betriebsart ein. Vor dem Aufgang gilt die Frequenz vom Aufgang.</summary>
        internal long Start(DateTime utc)
        {
            (commanded, before, confirmed, sentAt) = (Wanted(utc), 0, false, utc);
            return commanded;
        }

        internal void Stop(TrackEnd why) { if (Active) End = why; }

        /// <summary>Mit dem Regler auf eine andere Stelle im Umsetzer.</summary>
        internal void MoveTo(double atSatellite) => AtSatellite = atSatellite;

        /// <summary>Ein anderer Teil des Programms hat eine Frequenz eingestellt: sofort übernehmen oder aufhören, bevor ihn der nächste Schritt überschreibt.</summary>
        internal void OtherSet(DateTime utc, long hz)
        {
            long old = commanded;
            if (!Active || !Adopt(utc, hz)) return;
            (before, confirmed, sentAt) = (old, false, utc);
        }

        /// <summary>Eingestellte Frequenz als neue Stelle am Satelliten nehmen; zu weit daneben endet die Korrektur.</summary>
        private bool Adopt(DateTime utc, long hz)
        {
            double at = Doppler.AtSatellite(hz, rate(utc < Pass.Rise ? Pass.Rise : utc) ?? 0);
            if (at < Channel.Low - Beyond || at > Channel.High + Beyond) { End = TrackEnd.Retuned; return false; }
            (AtSatellite, commanded, hold) = (at, hz, utc + AfterKnob);
            return true;
        }

        /// <summary>Empfangsfrequenz zur Zeit, auf 10 Hz.</summary>
        internal long Wanted(DateTime utc)
        {
            var at = utc < Pass.Rise ? Pass.Rise : utc > Pass.Set ? Pass.Set : utc;
            return (long)Math.Round(Doppler.Received(AtSatellite, rate(at) ?? 0) / 10) * 10;
        }

        /// <summary>Alle halbe Sekunde aufrufen. Ergebnis: neue Empfangsfrequenz in Hz, 0 = nichts zu tun.</summary>
        internal long Step(DateTime utc, RadioNow radio)
        {
            if (!Active) return 0;
            if (utc >= Pass.Set) { End = TrackEnd.PassOver; return 0; }
            if (!radio.Connected)
            {
                silentSince ??= utc;
                if (utc - silentSince > MaxSilence) End = TrackEnd.Lost;
                return 0;
            }
            if (silentSince != null) { silentSince = null; hold = utc + AfterTx; Unsure(hold); }
            if (radio.Transmitting) { hold = utc + AfterTx; Unsure(hold); return 0; }
            if (utc < hold) return 0;

            if (radio.Vfo && Math.Abs(radio.Hz - commanded) <= Same) { confirmed = true; repeats = 0; }
            // Zwischen zwei Befehlen meldet das Gerät nur den alten oder den neuen Wert; alles andere hat jemand eingestellt
            else if (!confirmed && utc - sentAt < Answer && (before == 0 || !radio.Vfo || Math.Abs(radio.Hz - before) <= Same)) return 0;
            else if (!radio.Vfo) { End = TrackEnd.Memory; return 0; }
            else if (!confirmed && before > 0 && Math.Abs(radio.Hz - before) <= Same) // Befehl ging verloren
            {
                if (++repeats > 3) { End = TrackEnd.Refused; return 0; }
                return Send(utc, Wanted(utc), before);
            }
            else
            {
                if (Adopt(utc, radio.Hz)) confirmed = true;
                return 0;
            }

            long want = Wanted(utc);
            return Math.Abs(want - commanded) >= (Channel.Linear ? SsbStep : FmStep) ? Send(utc, want, commanded) : 0;
        }

        private void Unsure(DateTime since) { if (confirmed) before = commanded; (confirmed, sentAt) = (false, since); }

        private long Send(DateTime utc, long hz, long from)
        {
            (before, commanded, confirmed, sentAt) = (from, hz, false, utc);
            return hz;
        }
    }
}
