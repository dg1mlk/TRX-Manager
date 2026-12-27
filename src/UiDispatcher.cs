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
    /// Abonnements einer Live-Sitzung. Alle Rückmeldungen laufen über den <see cref="UiDispatcher"/> und nur, solange die Bindung
    /// gültig und die Sitzung noch die aktuelle ist (<c>isCurrent</c>). Die Prüfung geschieht erst bei der Ausführung im UI-Thread,
    /// sodass auch bereits eingereihte Rückmeldungen verworfen werden:
    /// <see cref="Dispose"/> verwirft alle, <see cref="EndUpdates"/> (bewusster Stop) verwirft Status-, Wert- und Ein/Aus-Meldungen
    /// des endenden Laufs, lässt aber Zustandsmeldungen (pausiert, Fehler) zur Darstellung des Abschlusses durch.
    /// </summary>
    public sealed class LiveEventBinding : IDisposable
    {
        private readonly LiveController c;
        private volatile bool disposed, ended;

        public LiveController Controller { get { return c; } }
        /// <summary>Normale Rückmeldungen (Status, Werte) dieser Sitzung werden noch angenommen.</summary>
        public bool Accepting { get { return !disposed && !ended; } }
        private readonly Action<RadioStatus> status;
        private readonly Action<string, string> value;
        private readonly Action<bool, string> state;
        private readonly Action<bool> power;

        public LiveEventBinding(LiveController c, UiDispatcher ui, Func<LiveController, bool> isCurrent,
            Action<RadioStatus> onStatus, Action<string, string> onValue, Action<bool, string> onState, Action<bool> onPower)
        {
            this.c = c;
            status = st => ui.Post(() => { if (Accepting && isCurrent(c)) onStatus(st); });
            value = (k, v) => ui.Post(() => { if (Accepting && isCurrent(c)) onValue(k, v); });
            state = (ok, text) => ui.Post(() => { if (!disposed && isCurrent(c)) onState(ok, text); });
            power = on => ui.Post(() => { if (Accepting && isCurrent(c)) onPower(on); });
            c.StatusChanged += status; c.ValueChanged += value; c.StateChanged += state; c.PowerChanged += power;
        }

        /// <summary>Bewusster Stop: ab jetzt (auch schon eingereihte) Status-, Wert- und Ein/Aus-Meldungen verwerfen.</summary>
        public void EndUpdates() { ended = true; }

        public void Dispose()
        {
            disposed = true;
            c.StatusChanged -= status; c.ValueChanged -= value; c.StateChanged -= state; c.PowerChanged -= power;
        }
    }
}
