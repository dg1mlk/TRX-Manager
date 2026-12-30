// Text der Betriebsarten mit 8-Bit-Zeichen (MFSK, Olivia): gesendet wird UTF-8 wie bei fldigi, gelesen auch das ältere Latin-1.
#nullable enable
using System;
using System.Linq;
using System.Text;

namespace Ft991aBackup.Digital;

internal sealed class ByteText
{
    private byte _lead;

    /// <summary>Zeichen, die sich nicht senden lassen (alles außerhalb von Latin-1 und Steuerzeichen).</summary>
    internal static string Unsupported(string text)
        => new(text.Where(c => c is not ('\n' or '\r') && (c < ' ' || c is >= (char)127 and < (char)160 || c > 255)).Distinct().ToArray());

    internal static byte[] Encode(string text) => Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Replace('\r', '\n'));

    /// <summary>
    /// Nächstes Byte. Gibt die fertigen Zeichen zurück; ein UTF-8-Anfangsbyte wartet auf das folgende.
    /// Passt es nicht zusammen, wird jedes Byte für sich als Latin-1 gelesen.
    /// </summary>
    internal string Add(byte value)
    {
        byte lead = _lead;
        _lead = 0;
        if (lead != 0 && (value & 0xC0) == 0x80) return ((char)((lead & 0x1F) << 6 | value & 0x3F)).ToString();
        string before = lead != 0 ? ((char)lead).ToString() : "";
        // C2/C3 = Latin-1-Bereich; andere Anfangsbytes kommen im Funk praktisch nur durch Störungen vor
        if (value is 0xC2 or 0xC3) { _lead = value; return before; }
        return before + (value is >= 127 and < 160 ? "" : ((char)value).ToString());
    }

    internal void Reset() => _lead = 0;
}
