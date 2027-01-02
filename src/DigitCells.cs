#nullable enable
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Zeichnet laufende Zahlen mit gleich breiten Ziffern: In „Bahnschrift“ ist die 1 schmaler als die 0, die Frequenz sprang daher beim Suchlauf
    /// (Wunsch DG1MLK 2027-01-02). Jede Ziffer steht mittig in einer Zelle von der Breite der breitesten, andere Zeichen behalten ihre Breite.
    /// </summary>
    internal sealed class DigitCells(Font font)
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private readonly int[] digits = Enumerable.Range(0, 10).Select(d => Measure(d.ToString(), font)).ToArray();

        private static int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, Flags).Width;

        internal int Cell => digits.Max();
        internal int Height => font.Height;
        internal int Width(string text) => Left(text, text.Length);

        /// <summary>Linker Rand des Zeichens an der Stelle index; index = Länge: rechter Rand des Textes.</summary>
        internal int Left(string text, int index)
        {
            int x = 0;
            for (int i = 0; i < index;)
            {
                int n = Run(text, i);
                if (char.IsAsciiDigit(text[i])) x += Cell;
                else x += Measure(text.Substring(i, Math.Min(n, index - i)), font);
                i += n;
            }
            return x;
        }

        internal void Draw(Graphics g, string text, int x, int y, Color color)
        {
            for (int i = 0; i < text.Length;)
            {
                int n = Run(text, i);
                string part = text.Substring(i, n);
                bool digit = char.IsAsciiDigit(text[i]);
                TextRenderer.DrawText(g, part, font, new Point(x + (digit ? (Cell - digits[part[0] - '0']) / 2 : 0), y), color, Flags);
                x += digit ? Cell : Measure(part, font);
                i += n;
            }
        }

        /// <summary>Eine Ziffer einzeln, alles dazwischen am Stück.</summary>
        private static int Run(string text, int start)
        {
            if (char.IsAsciiDigit(text[start])) return 1;
            int end = start;
            while (end < text.Length && !char.IsAsciiDigit(text[end])) end++;
            return end - start;
        }
    }
}
