// Senden über Satelliten (Auftrag DG1MLK 2027-01-02).
#nullable enable
using System;
using System.Globalization;

namespace Ft991aBackup.Satellites
{
    /// <summary>Sendeweg eines Umsetzers: Bereich in Hz am Satelliten (FM: eine Frequenz), Betriebsart, CTCSS in Zehntel Hertz (0 = keiner).</summary>
    /// <param name="ArmTone">Ton, der den Umsetzer erst einschaltet (SO-50: 74,4 Hz, 2 Sekunden), 0 = nicht nötig.</param>
    internal sealed record SatUplink(long Low, long High, string Mode, int Tone, int ArmTone)
    {
        /// <summary>Angabe für Liste und Seite, z. B. „145,850 MHz FM · 67 Hz“.</summary>
        internal string Text
        {
            get
            {
                string F(long hz) => (hz / 1e6).ToString("0.000", CultureInfo.CurrentCulture);
                return (High > Low ? F(Low) + "–" + F(High) : F(Low)) + " MHz " + Mode + (Tone > 0 ? " · " + ToneText(Tone) : "");
            }
        }

        internal static string ToneText(int tenths) => (tenths / 10.0).ToString("0.#", CultureInfo.CurrentCulture) + " Hz";
    }

    /// <summary>
    /// Rechnet zur gewählten Stelle im Umsetzer die Sendefrequenz aus. Der Abgleich gleicht Fehler von Bahn und Oszillatoren aus: Er verschiebt nur den
    /// Sendeweg, bis die eigene Stimme richtig klingt.
    /// </summary>
    internal static class SatLink
    {
        internal const int MaxTrim = 3000, TrimStep = 10;
        /// <summary>Sprache belegt so viel neben der Sendefrequenz.</summary>
        private const int Voice = 3000, FmHalf = 8000;

        /// <summary>Was der Satellit empfangen soll (Hz, ohne Doppler). Ein umkehrender Umsetzer spiegelt: weiter oben hinunter heißt weiter unten hinauf.</summary>
        internal static double AtSatellite(SatChannel c, double downlink, int trim)
        {
            var up = c.Up!;
            if (up.High <= up.Low) return up.Low + trim;
            double inside = downlink - c.Low;
            return (up.Mode == "LSB" ? up.High - inside : up.Low + inside) + trim;
        }

        /// <summary>So muss hier gesendet werden, damit der Satellit hz empfängt; nähert er sich (Rate negativ), entsprechend tiefer. Auf 10 Hz.</summary>
        internal static long Transmit(double hz, double rateKmS) => (long)Math.Round(Doppler.Received(hz, -rateKmS) / 10) * 10;

        internal static long Transmit(SatChannel c, double downlink, int trim, double rateKmS) => Transmit(AtSatellite(c, downlink, trim), rateKmS);

        /// <summary>
        /// Warum jetzt nicht gesendet wird; null = alles in Ordnung. Gesendet wird nur auf dem Sendeweg dieses Satelliten, ganz in einem Amateurfunkband
        /// und solange er über dem Horizont steht. rate und elevation: null = Bahn unbekannt.
        /// </summary>
        internal static string? Refuse(SatChannel c, double downlink, int trim, double? elevation, double? rate)
        {
            if (c.Up is not { } up) return L.T("Dieser Satellit hat hier keinen Umsetzer für Sprechfunk.");
            if (elevation is not { } high || rate is not { } r || double.IsNaN(high) || double.IsNaN(r)) return L.T("Die Bahn des Satelliten ist unbekannt.");
            if (high <= 0) return L.T("Der Satellit steht unter dem Horizont.");
            if (Math.Abs(trim) > MaxTrim) return L.T("Der Abgleich ist zu groß.");
            double at = AtSatellite(c, downlink, trim);
            // Sprache liegt bei LSB unter, bei USB über der Frequenz und soll ganz im Umsetzer bleiben
            double low = up.Mode == "LSB" ? at - Voice : at, top = up.Mode == "USB" ? at + Voice : at;
            if (up.High > up.Low && (low < up.Low - 100 || top > up.High + 100)) return L.T("Zu nah am Rand des Umsetzers, bitte eine andere Stelle wählen.");
            long tx = Transmit(at, r);
            double below = up.Mode == "FM" ? FmHalf : up.Mode == "LSB" ? Voice : 0, above = up.Mode == "FM" ? FmHalf : up.Mode == "USB" ? Voice : 0;
            return TxPlan.InHamBand(tx - below, tx + above) ? null : L.F("{0} MHz liegt nicht vollständig in einem Amateurfunkband.", RigControl.FormatMHz(tx));
        }
    }
}
