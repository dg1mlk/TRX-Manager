#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Anmeldung am DX-Cluster: erkennt, wann der Cluster wirklich nach dem Rufzeichen fragt und wann er es angenommen hat.
    /// Gefragt wird am Ende einer Ausgabe, nicht mitten im Begrüßungstext: „Please login with a callsign …“ beim CC Cluster ist nur ein Hinweis,
    /// und was vor der Frage ankommt, verwirft er.
    /// </summary>
    internal sealed class ClusterLogin
    {
        /// <summary>Erst wenn so lange nichts mehr kommt, ist die Ausgabe zu Ende.</summary>
        internal static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);
        /// <summary>Manche Cluster fragen gar nicht: Dann geht das Rufzeichen nach dieser Stille von selbst hinaus.</summary>
        private static readonly TimeSpan NoQuestion = TimeSpan.FromSeconds(4);
        private const int MaxAnswers = 3;

        private readonly string callsign;
        private readonly Regex own;
        private string last = "";
        private int answers;

        internal ClusterLogin(string callsign)
        {
            this.callsign = callsign;
            // ohne Zusatz „-2“: manche Cluster lassen ihn in der Begrüßung weg
            own = new Regex(@"(?<![A-Z0-9])" + Regex.Escape(callsign.Split('-')[0]) + @"(?![A-Z0-9])", RegexOptions.IgnoreCase);
        }

        /// <summary>Der Cluster hat das Rufzeichen angenommen.</summary>
        internal bool Done { get; private set; }
        /// <summary>Die Eingabezeile des Clusters ist da, er nimmt Befehle an.</summary>
        internal bool Ready { get; private set; }

        /// <summary>Neue oder noch unvollständige Zeile des Clusters.</summary>
        internal void Received(string text)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            last = text;
            bool named = own.IsMatch(text);
            if (named && text.EndsWith('>')) Done = Ready = true;
            else if (text.StartsWith("DX de ", StringComparison.OrdinalIgnoreCase)) Done = true;
            else if (answers > 0 && named && !text.Equals(callsign, StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(text, @"invalid|sorry|denied|refused|not (a )?valid", RegexOptions.IgnoreCase)) Done = true;
        }

        /// <summary>Seit <paramref name="quiet"/> kam nichts mehr. true = jetzt das Rufzeichen senden.</summary>
        internal bool AnswerNow(TimeSpan quiet)
        {
            if (Done || answers >= MaxAnswers || quiet < Quiet) return false;
            if (!IsQuestion(last) && !(answers == 0 && quiet >= NoQuestion)) return false;
            answers++;
            last = ""; // nur eine neue Frage noch einmal beantworten
            return true;
        }

        /// <summary>„login:“, „Please enter your call:“, „Your callsign?“ am Ende der Zeile.</summary>
        internal static bool IsQuestion(string text)
        {
            return Regex.IsMatch(text, @"\b(login|call|callsign|call sign)\s*[:?>]\s*$", RegexOptions.IgnoreCase);
        }
    }
}
