// Sprachprozessor für das Mikrofon am PC: Einstellung und Wahl, für welches Mikrofon die Taste COMP gilt (Wunsch DG1MLK 2027-01-02).
#nullable enable
using System;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>
    /// In USB-D und LSB-D schaltet das Gerät seinen Kompressor ab, mit dem Mikrofon am PC verdichtet deshalb das Programm. Nie beides: Das Programm
    /// arbeitet nur im Ton von PTT, und der geht immer im Datenmodus hinaus. Gespeichert wird im Live-Reiter (LiveAudioSettings), ab Werk aus.
    /// </summary>
    internal static class VoiceProcessor
    {
        private static volatile bool on, chosen;
        private static volatile int level = 5;

        /// <summary>Im Live-Reiter ist bei „Port: WLAN“ ein Mikrofon am PC gewählt: Die Taste COMP gilt dann dafür.</summary>
        internal static bool Chosen { get => chosen; set { if (chosen == value) return; chosen = value; Changed?.Invoke(); } }
        internal static bool On { get => on; set { if (on == value) return; on = value; Changed?.Invoke(); } }
        /// <summary>0 bis 10 wie am Gerät.</summary>
        internal static int Level { get => level; set { value = Math.Clamp(value, 0, SpeechCompressor.MaxLevel); if (level == value) return; level = value; Changed?.Invoke(); } }
        /// <summary>Wirksame Stufe, 0 = aus. Auch aus dem Aufnahme-Thread.</summary>
        internal static int Strength => on ? level : 0;
        /// <summary>Im UI-Thread.</summary>
        internal static event Action? Changed;
    }
}
