// PTT im Reiter Satelliten (Auftrag DG1MLK 2027-01-02).
#nullable enable
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Ft991aBackup.Digital;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Ein Durchgang über den Satelliten: über WLAN mit dem Mikrofon am PC, das im Live-Reiter gewählt ist, sonst mit dem Mikrofon am Gerät. Ob und wo gesendet
    /// werden darf, prüft der LiveController (PrepareSatellite); hier wird nur getastet und beendet.
    /// </summary>
    internal sealed class SatTransmit : IDisposable
    {
        private readonly RigControl rig;
        private readonly PcMicrophone microphone;
        private readonly VoiceTransmitter voice;
        private readonly Func<(AudioInputDevice? Device, int Gain)> chosen;
        private readonly Stopwatch clock = new();
        private TxJob? job;
        private volatile bool keyed;

        internal SatTransmit(RigControl rig) : this(rig, new PcMicrophone(), () => new WlanTxSink().Send, FromLivePage) { }

        internal SatTransmit(RigControl rig, PcMicrophone microphone, Func<Action<short[]>> openLink, Func<(AudioInputDevice?, int)> chosen)
        {
            (this.rig, this.microphone, this.chosen) = (rig, microphone, chosen);
            voice = new VoiceTransmitter(rig.TransmitAsync, openLink);
            microphone.Samples += voice.Feed;
        }

        private static (AudioInputDevice?, int) FromLivePage()
        {
            if (!IcomNetAudio.Selected) return (null, 0);
            var settings = new LiveAudioSettings(AppPaths.WindowFile("live-ton.txt"));
            settings.Load();
            return (settings.Microphone.Length == 0 ? null : DigitalAudioInput.ListDevices().FirstOrDefault(d => d.Name == settings.Microphone && d.Id != IcomNetAudio.DeviceId), settings.Gain);
        }

        internal bool Active => job != null || voice.Active;
        internal bool Sending => keyed || voice.Keyed;
        internal TimeSpan Since { get { if (!Sending) clock.Reset(); else if (!clock.IsRunning) clock.Restart(); return clock.Elapsed; } }
        internal bool PcMicrophone => microphone.Device != null;

        /// <summary>Mikrofon am PC nur, solange der Sendeweg bereit und die Seite zu sehen ist.</summary>
        internal void Listen(bool on)
        {
            if (!on) { if (!Active) microphone.Use(null); return; }
            if (microphone.Device != null) return;
            var (device, gain) = chosen();
            microphone.Gain = gain;
            microphone.Use(device);
        }

        /// <param name="armTone">Nur den Umsetzer mit diesem Ton einschalten, 0 = sprechen.</param>
        internal async Task<TxResult> Begin(int armTone = 0)
        {
            WlanAudioPlayer.Muted = true;
            try
            {
                if (armTone == 0 && PcMicrophone) return await voice.SendAsync();
                var mine = job = armTone > 0 ? TxJob.SatelliteArm(armTone) : TxJob.Voice();
                mine.Keyed = () => keyed = true;
                var result = await rig.TransmitAsync(mine);
                if (armTone > 0) result.TimedOut = false; // endet immer über die Zeit
                return result;
            }
            finally { (job, keyed) = (null, false); WlanAudioPlayer.Muted = false; }
        }

        /// <summary>Ende mit dem letzten Wort.</summary>
        internal void Finish() { if (job is { } j) j.Release(); else voice.Finish(); }

        /// <summary>Sofort zurück auf Empfang. true = es gab etwas zu beenden.</summary>
        internal bool Abort()
        {
            if (job is { } j) { j.Release(); return true; }
            return voice.Abort();
        }

        public void Dispose() { Abort(); microphone.Dispose(); }
    }
}
