#nullable enable
using System;

namespace Ft991aBackup
{
    /// <summary>
    /// Messwerte während einer von Hand getasteten Sendung (TX, PTT, Rufton). Eine einzelne verlorene Antwort löscht die Anzeige nicht. Meldet das Gerät
    /// keine Leistung, obwohl es sendet, gibt es einen Hinweis; am Ende steht das Ergebnis im Protokoll (Befund DG1MLK 2027-01-02: Gerät sendet 5 W,
    /// im Programm war nichts zu sehen).
    /// </summary>
    internal sealed class TxMeters(TxJob job, char mode)
    {
        /// <summary>So lange gilt der letzte Messwert weiter, wenn keine Antwort kommt.</summary>
        internal const int HoldMs = 1500;
        /// <summary>FM und AM haben immer einen Träger. In SSB kommt Leistung erst beim Sprechen, daher später und nur beim Mikrofon am PC.</summary>
        internal const int CarrierAfterMs = 2500, VoiceAfterMs = 6000;

        private readonly long start = Environment.TickCount64;
        private readonly int[] last = [-1, -1, -1];
        private readonly long[] at = new long[3];
        private int asked, answered, po = -1, swr = -1, alc = -1;
        private bool noted;

        private bool Carrier => mode is '4' or 'A' or 'B' or '5' or 'D';

        /// <summary>Messwerte eintragen und kurze Lücken füllen. Ergebnis: neuer Hinweis, sonst null.</summary>
        internal string? Feed(RadioStatus st)
        {
            asked++;
            if (st.PoRaw >= 0) answered++;
            po = Math.Max(po, st.PoRaw);
            if (st.PoRaw > 0) swr = Math.Max(swr, st.SwrRaw);
            alc = Math.Max(alc, st.AlcRaw);
            (st.PoRaw, st.SwrRaw, st.AlcRaw) = (Hold(0, st.PoRaw), Hold(1, st.SwrRaw), Hold(2, st.AlcRaw));
            if (po > 0)
            {
                if (noted) job.Notice?.Invoke(null);
                noted = false;
                return null;
            }
            if (noted || Hint(answered > 0, Environment.TickCount64 - start) is not { } hint) return null;
            noted = true;
            job.Notice?.Invoke(hint);
            return hint;
        }

        internal string? Hint(bool anyAnswer, long ms)
        {
            if (!anyAnswer) return ms < CarrierAfterMs ? null : L.T("Das Gerät meldet Senden, liefert aber keine Messwerte (Leistung, SWR, ALC).");
            if (Carrier) return ms < CarrierAfterMs ? null : L.T("Das Gerät meldet Senden, aber 0 W. Bitte am Gerät prüfen.");
            return !job.PcMicrophone || mode is not ('1' or '2' or '8' or 'C') || ms < VoiceAfterMs ? null
                : L.T("Bisher 0 W: Der Ton vom Mikrofon ist zu leise oder kommt nicht am Gerät an. Bitte lauter sprechen oder die Verstärkung erhöhen.");
        }

        private int Hold(int i, int value)
        {
            long now = Environment.TickCount64;
            if (value < 0) return now - at[i] <= HoldMs ? last[i] : -1;
            (last[i], at[i]) = (value, now);
            return value;
        }

        /// <summary>Höchste Werte für das Protokoll.</summary>
        internal string Summary => asked == 0 ? L.T("zu kurz für Messwerte")
            : answered == 0 ? L.F("keine Messwerte vom Gerät ({0} Abfragen)", asked)
            : L.F("höchstens {0}", Text(po, swr, alc));

        /// <summary>„≈ 5,0 W, SWR 1,1, ALC 0 %“; ohne Leistung gibt es kein SWR.</summary>
        internal static string Text(int po, int swr, int alc)
        {
            return MeterCal.WattsAbout(po) + (po > 0 && swr >= 0 ? ", SWR " + MeterCal.SwrText(MeterCal.SwrValue(swr)) : "") + (alc >= 0 ? ", ALC " + MeterCal.AlcPercent(alc) + " %" : "");
        }
    }
}
