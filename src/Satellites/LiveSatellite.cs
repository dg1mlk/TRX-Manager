// Sendeweg für Satelliten auf dem Thread der Verbindung (Auftrag DG1MLK 2027-01-02).
#nullable enable
using System;
using System.Globalization;
using Ft991aBackup.Satellites;

namespace Ft991aBackup.Satellites
{
    /// <summary>Gewünschter Sendeweg. Now wird auf dem Thread der Verbindung aufgerufen: Sendefrequenz jetzt und warum gerade nicht gesendet wird (null = geht).</summary>
    internal sealed record SatTxLink(string Name, string Mode, int Tone, Func<(long Hz, string? Refuse)> Now)
    {
        /// <summary>Ab dieser Abweichung wird nachgestellt (Hz).</summary>
        internal int Step => Mode == "FM" ? 250 : 10;
        internal string Setup(long hz) => "ZG1" + (Mode == "LSB" ? '1' : Mode == "USB" ? '2' : '4') + Tone.ToString("0000", CultureInfo.InvariantCulture) + hz.ToString("D9", CultureInfo.InvariantCulture) + ";";
    }

    internal enum SatTxState { Off, Busy, Ready }
}

namespace Ft991aBackup
{
    public sealed partial class LiveController
    {
        private volatile SatTxLink? satWanted;
        private volatile SatTxLink? satActive;
        /// <summary>Alter Stand des anderen VFO, solange der Sendeweg eingerichtet ist. Überdauert einen Abriss der Verbindung.</summary>
        private string satBefore = "";
        private long satHz;
        private volatile bool satBusy;

        /// <summary>Der Sendeweg ließ sich nicht einrichten oder zurückstellen (Text). Aus dem CAT-Thread.</summary>
        internal event Action<string>? SatTxFailed;

        internal SatTxState SatTx
        {
            get
            {
                var (wanted, active) = (satWanted, satActive); // satBusy zuletzt lesen: Es gilt noch, wenn satActive gerade erst umgestellt wurde
                return satBusy || !ReferenceEquals(wanted, active) ? SatTxState.Busy : active != null ? SatTxState.Ready : SatTxState.Off;
            }
        }

        /// <summary>Sendeweg einrichten bzw. mit null zurückstellen. Gesendet wird dadurch nicht.</summary>
        internal bool SetSatTx(SatTxLink? link)
        {
            var s = Active;
            if (link != null && (s == null || !rig.HasSplitVfo || !TxGuard.TxEnabled)) return false;
            satWanted = link;
            s?.Wake.Set();
            return true;
        }

        private static bool Done(Ft991a radio, string command) => radio.QueryFast(command + ";", command.Substring(0, 3)) is { } a && a != "?;";

        /// <summary>Bei Empfang in jeder Runde: einrichten, zurückstellen, Sendefrequenz dem Doppler nachführen. Sendet das Gerät (auch am Gerät getastet), ruht alles.</summary>
        private void StepSatellite(Ft991a radio)
        {
            var wanted = satWanted;
            var active = satActive;
            if (wanted == null && active == null) return;
            long hz = wanted?.Now().Hz ?? 0;
            if (ReferenceEquals(wanted, active) && Math.Abs(hz - satHz) < active!.Step) return;
            if (OnAir(radio.QueryFast("TX;", "TX")) != false) return;
            if (ReferenceEquals(wanted, active)) { if (Done(radio, "ZGF" + hz.ToString("D9", CultureInfo.InvariantCulture))) satHz = hz; return; }
            satBusy = true;
            try
            {
                if (active != null && !ReleaseSatellite(radio)) return;
                if (wanted == null) return;
                string? a = radio.QueryFast(wanted.Setup(hz), "ZG1");
                if (a == null || a == "?;")
                {
                    satWanted = null;
                    string text = L.F("{0}: Das Gerät hat den Sendeweg nicht angenommen. Split ist aus, gesendet wird nicht.", wanted.Name);
                    log("⚠ " + text);
                    SatTxFailed?.Invoke(text);
                    return;
                }
                bool half = a.Length > 3 && a[3] == '!'; // abgelehnt, aber noch nicht zurückgestellt: nächste Runde
                (satBefore, satHz) = (a.Substring(half ? 4 : 3).TrimEnd(';'), hz);
                satActive = wanted;
                if (half) { satWanted = null; return; }
                log("→ " + L.F("{0}: Sendeweg {1} MHz {2} auf dem anderen VFO, Split ein.", wanted.Name, RigControl.FormatMHz(hz), wanted.Mode));
            }
            finally { satBusy = false; nextDataMod = default; }
        }

        /// <summary>Split aus, der andere VFO wie vorher. false = noch nicht: nächste Runde wieder, höchstens dreimal, dann mit Hinweis aufgeben.</summary>
        private bool ReleaseSatellite(Ft991a radio)
        {
            if (!Done(radio, "ZG0" + satBefore) && ++satTries < 3) return false;
            bool good = satTries < 3;
            (satActive, satTries) = (null, 0);
            string text = good ? L.T("Satellit: Split ist aus, der andere VFO steht wieder wie vorher.") : L.T("Satellit: Das Gerät hat Split oder den anderen VFO nicht zurückgestellt. Bitte am Gerät prüfen und Split ausschalten.");
            log((good ? "← " : "⚠ ") + text);
            if (!good) SatTxFailed?.Invoke(text);
            return true;
        }
        private int satTries;

        /// <summary>Ende der Verbindung: noch zurückstellen, solange das Gerät antwortet.</summary>
        private void EndSatellite(Ft991a? radio)
        {
            satWanted = null;
            if (satActive == null) return;
            if (radio != null) { for (int i = 0; i < 3 && satActive != null; i++) ReleaseSatellite(radio); return; }
            satActive = null;
            string text = L.T("Satellit: Das Gerät hat Split oder den anderen VFO nicht zurückgestellt. Bitte am Gerät prüfen und Split ausschalten.");
            log("⚠ " + text);
            SatTxFailed?.Invoke(text);
        }

        /// <summary>
        /// Vor dem Tasten, auch mit dem Knopf TX und PTT in den anderen Reitern: Solange der Sendeweg steht, wird nur darauf gesendet. Sendefrequenz frisch
        /// einstellen und am Gerät nachlesen; jede Unklarheit bricht ab. Ergebnis: die Ablage für die Prüfung nach dem Tasten.
        /// </summary>
        private TxShift PrepareSatellite(Ft991a radio, SatTxLink sat, TxJob job)
        {
            if (!job.Manual || job.ToneBurst) throw new InvalidOperationException(L.T("Nicht gesendet: Über Satelliten geht hier nur Sprechfunk. Dafür im Reiter Satelliten „Senden aus“ drücken."));
            if (!ReferenceEquals(satWanted, sat)) throw new InvalidOperationException(L.T("Abgebrochen."));
            var (hz, refuse) = sat.Now();
            if (refuse != null) throw new InvalidOperationException(L.F("Nicht gesendet: {0}", refuse));
            if (!Done(radio, "ZGF" + hz.ToString("D9", CultureInfo.InvariantCulture))) throw new TxMissedException(L.T("Nicht gesendet: Das Gerät hat die Sendefrequenz nicht übernommen."));
            satHz = hz;
            var shift = ReadShift(radio, 3);
            if (shift is not { State: TxShift.Kind.Split }) throw new InvalidOperationException(L.T("Nicht gesendet: Split ist am Gerät nicht mehr eingeschaltet. Bitte „Senden aus“ und dann „Senden vorbereiten“ drücken."));
            if (shift.TxHz <= 0) throw new TxMissedException(L.T("Nicht gesendet: Das Gerät meldet die Sendefrequenz nicht."));
            if (Math.Abs(shift.TxHz - hz) > 10) throw new InvalidOperationException(L.F("Nicht gesendet: Das Gerät würde auf {0} MHz statt auf {1} MHz senden.", RigControl.FormatMHz(shift.TxHz), RigControl.FormatMHz(hz)));
            if (job.ArmTone > 0 && !Done(radio, "ZGT" + job.ArmTone.ToString("0000", CultureInfo.InvariantCulture))) throw new TxMissedException(L.T("Nicht gesendet: Das Gerät hat den Ton nicht übernommen."));
            if (job.PcMicrophone && !Done(radio, "ZGD1")) throw new TxMissedException(L.T("Nicht gesendet: Das Gerät hat den Datenmodus für den Sendeweg nicht übernommen."));
            return shift;
        }

        /// <summary>Nach dem Senden (auch nach einem Abbruch davor): Datenmodus aus, damit das Mikrofon am Gerät wieder gilt, und der normale Ton.</summary>
        private void AfterSatellite(Ft991a radio, SatTxLink sat, TxJob job)
        {
            bool good = (!job.PcMicrophone || Done(radio, "ZGD0") || Done(radio, "ZGD0")) & (job.ArmTone == 0 || Done(radio, "ZGT" + sat.Tone.ToString("0000", CultureInfo.InvariantCulture)) || Done(radio, "ZGT" + sat.Tone.ToString("0000", CultureInfo.InvariantCulture)));
            if (good) return;
            satWanted = null; // nicht mit falschem Ton oder Eingang weiter: alles zurückstellen
            SatTxFailed?.Invoke(L.T("Das Gerät hat den Sendeweg nach dem Senden nicht wiederhergestellt. Senden über den Satelliten ist jetzt aus."));
        }
    }
}
