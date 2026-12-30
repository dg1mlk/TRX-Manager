#nullable enable
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Fortlaufende Textausgabe (Protokoll, Cluster-Konsole) mit begrenzter Länge, damit sie im Dauerbetrieb nicht immer mehr Speicher braucht.</summary>
    internal static class TextLog
    {
        /// <summary>Zeile anhängen. Wird der Text länger als <paramref name="max"/> Zeichen, entfällt das älteste Drittel, am Zeilenanfang abgeschnitten.</summary>
        internal static void Append(TextBox box, string line, int max)
        {
            if (box.TextLength > max)
            {
                string text = box.Text;
                int cut = text.IndexOf('\n', max / 3) + 1;
                box.Text = text.Substring(cut);
            }
            box.AppendText(line + "\r\n");
        }
    }
}
