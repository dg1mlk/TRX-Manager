using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Verbindung über USB öffnen und die Baudrate suchen (mit „ID;“ über die Zwischensprache). Der Transport entsteht immer
    /// über das gewählte Geräteprofil – auch im Standby, wenn das Gerät nicht antwortet (Icom: CI-V-Brücke ohne RTS/DTR,
    /// Kenwood: Kenwood-Brücke, Yaesu: CAT). Für den Selbsttest lässt sich der Erzeuger austauschen.
    /// </summary>
    public static class SerialProbe
    {
        /// <summary>Erzeugt den Transport (Standard: <see cref="RigProfile.OpenSerial"/>).</summary>
        public static Func<RigProfile, string, int, StopBits, ICatTransport> Open = (rig, port, baud, stop) => rig.OpenSerial(port, baud, stop);

        /// <summary>
        /// Probiert erst <paramref name="baud"/>, dann die übrigen. Antwortet das Gerät nicht: mit <paramref name="keepOpenIfSilent"/>
        /// einen Standby-Transport des Profils (gewünschte Baudrate) liefern, sonst null. Jeder nicht übergebene Transport wird geschlossen.
        /// </summary>
        public static ICatTransport OpenWithAutoBaud(RigProfile rig, string port, int baud, IEnumerable<int> others, StopBits stop,
            bool keepOpenIfSilent, Action<int> noAnswerAt, out int used)
        {
            bool answered;
            return OpenWithAutoBaud(rig, port, baud, others, stop, keepOpenIfSilent, noAnswerAt, out used, CancellationToken.None, out answered);
        }

        /// <summary>Wie oben; <paramref name="cancel"/> wird vor jeder Baudrate geprüft (OperationCanceledException).
        /// <paramref name="answered"/> = false bei Standby-Transport.</summary>
        public static ICatTransport OpenWithAutoBaud(RigProfile rig, string port, int baud, IEnumerable<int> others, StopBits stop,
            bool keepOpenIfSilent, Action<int> noAnswerAt, out int used, CancellationToken cancel, out bool answered)
        {
            answered = false;
            var order = new List<int> { baud };
            foreach (int b in others) if (b != baud) order.Add(b);
            foreach (int b in order)
            {
                cancel.ThrowIfCancellationRequested();
                ICatTransport t = Open(rig, port, b, stop);
                bool handedOver = false;
                try
                {
                    t.DiscardInput();
                    t.Send("ID;");
                    string a = t.ReadAnswer(700);
                    if (a != null && a.StartsWith("ID")) { used = b; handedOver = true; answered = true; return t; }
                }
                finally
                {
                    if (!handedOver) try { t.Dispose(); } catch { }
                }
                if (noAnswerAt != null) noAnswerAt(b);
            }
            used = baud;
            cancel.ThrowIfCancellationRequested();
            return keepOpenIfSilent ? Open(rig, port, baud, stop) : null;
        }
    }
}
