// CTCSS beim Senden am IC-705 und IC-7110 (Wunsch DG1MLK 2027-01-02).
#nullable enable
namespace Ft991aBackup
{
    /// <summary>
    /// Stand des Tons am Gerät und was ein Klick auf „CTCSS“ daraus macht. Die Werte kommen immer vom Gerät, auch nach dem Aufruf eines Speicherkanals;
    /// geändert wird nur die laufende Einstellung, nie der Kanal. Vor dem Einschalten aktives DTCS und ausgeschaltetes TSQL kommen beim nächsten Klick zurück.
    /// </summary>
    internal sealed class RelayTone
    {
        internal const string KindKey = "TONE", ToneKey = "TFREQ";
        /// <summary>Werte von CI-V 16 5D (Reference Guide IC-705 und IC-7110; 4 und 5 nur IC-7110).</summary>
        internal static readonly string[] Names = { "OFF", "TONE", "TSQL", "DTCS", "TSQL-R", "DTCS-R", "DTCS (T)", "TONE (T)/DTCS (R)", "DTCS (T)/TSQL (R)", "TONE (T)/TSQL (R)" };

        private string channel = "", whenOff = "0", whenOn = "1";

        /// <summary>null = noch nicht gelesen, "?" = nicht lesbar.</summary>
        internal string? Kind { get; private set; }
        internal string? Tone { get; private set; }
        /// <summary>Speicherbetrieb, und seit dem Aufruf des Kanals hat das Programm den Ton nicht verstellt.</summary>
        internal bool FromChannel { get; private set; }

        internal bool Known => Kind is { Length: 1 } k && k[0] is >= '0' and <= '9';
        /// <summary>Beim Senden geht ein CTCSS-Ton mit.</summary>
        internal bool On => Kind is "1" or "2" or "7" or "9";
        /// <summary>Was außer dem einfachen Sendeton noch eingestellt ist, z. B. „TSQL“; sonst leer.</summary>
        internal string Extra => Known && Kind is not ("0" or "1") ? Names[Kind![0] - '0'] : "";

        /// <summary>„88,5“ → „0885“ (Zehntel Hertz).</summary>
        internal static string Code(string tone) => tone.Replace(",", "").PadLeft(4, '0');

        internal void Show(string key, string value)
        {
            if (key == KindKey) Kind = value;
            else if (key == ToneKey) Tone = value;
        }

        internal void Show(RadioStatus st)
        {
            string now = st.State == '0' ? "" : st.State + st.MemoryKey + "/" + st.Channel;
            if (now == channel) return;
            channel = now;
            FromChannel = now.Length > 0;
            (whenOff, whenOn) = ("0", "1");
        }

        /// <summary>Klick auf „CTCSS“: der neue Wert für das Gerät, null = Stand unbekannt.</summary>
        internal string? Toggle()
        {
            if (!Known) return null;
            string next;
            if (On) { whenOn = Kind!; next = whenOff; whenOff = "0"; }
            else { whenOff = Kind!; next = whenOn; }
            Changed();
            return next;
        }

        internal void Changed() { FromChannel = false; }
        internal void Clear() { (Kind, Tone, channel, FromChannel, whenOff, whenOn) = (null, null, "", false, "0", "1"); }
    }
}
