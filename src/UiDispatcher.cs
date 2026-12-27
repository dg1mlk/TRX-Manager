#nullable enable
using System;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Rückmeldungen aus Arbeitsthreads in den UI-Thread eines Fensters bringen. Jede Rückmeldung wird eingereiht
    /// (Reihenfolge bleibt erhalten). Nach <see cref="Close"/>, nach dem Zerstören des Fensters oder ohne Handle wird nichts
    /// mehr ausgeführt; andere Ausnahmen werden nicht verschluckt.
    /// </summary>
    public sealed class UiDispatcher
    {
        private readonly Control owner;
        private volatile bool closed;

        public UiDispatcher(Control owner) { this.owner = owner; }

        /// <summary>Fenster schließt: ab jetzt keine Rückmeldungen mehr annehmen (auch bereits eingereihte nicht ausführen).</summary>
        public void Close() { closed = true; }

        public bool IsClosed { get { return closed || owner.IsDisposed || owner.Disposing; } }

        public void Post(Action a)
        {
            if (IsClosed || !owner.IsHandleCreated) return;
            try { owner.BeginInvoke(new Action(() => { if (!IsClosed) a(); })); }
            catch (InvalidOperationException) { if (!(IsClosed || !owner.IsHandleCreated)) throw; } // Handle wurde gerade zerstört
        }
    }

    /// <summary>
    /// Abonnements einer Live-Sitzung. Alle Rückmeldungen laufen über den <see cref="UiDispatcher"/> und nur, solange die Sitzung
    /// noch die aktuelle ist (<paramref name="isCurrent"/>); Dispose löst alle Handler.
    /// </summary>
    public sealed class LiveEventBinding : IDisposable
    {
        private readonly LiveController c;
        private readonly Action<RadioStatus> status;
        private readonly Action<string, string> value;
        private readonly Action<bool, string> state;
        private readonly Action<bool> power;

        public LiveEventBinding(LiveController c, UiDispatcher ui, Func<LiveController, bool> isCurrent,
            Action<RadioStatus> onStatus, Action<string, string> onValue, Action<bool, string> onState, Action<bool> onPower)
        {
            this.c = c;
            status = st => ui.Post(() => { if (isCurrent(c)) onStatus(st); });
            value = (k, v) => ui.Post(() => { if (isCurrent(c)) onValue(k, v); });
            state = (ok, text) => ui.Post(() => { if (isCurrent(c)) onState(ok, text); });
            power = on => ui.Post(() => { if (isCurrent(c)) onPower(on); });
            c.StatusChanged += status; c.ValueChanged += value; c.StateChanged += state; c.PowerChanged += power;
        }

        public void Dispose()
        {
            c.StatusChanged -= status; c.ValueChanged -= value; c.StateChanged -= state; c.PowerChanged -= power;
        }
    }
}
