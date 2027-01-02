#nullable enable
using System;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Feste Scope-Grenzen No.4 setzen und die vorher gewählte Nummer merken (siehe <see cref="ScopeEdges"/>). Läuft im CAT-Thread, nur nach Klick.</summary>
    public sealed partial class LiveController
    {
        /// <summary>Interner Auftrag, geht nicht ans Gerät: „ZJ1nnnn&lt;Grenzen&gt;“ = zeigen, „ZJ2nnnn“ = FIX mit eigenen Grenzen, „ZJ0nnnn“ = CENT.</summary>
        private const string EdgeCommand = "ZJ";

        /// <summary>MainForm setzt hier den dauerhaften Speicher ein.</summary>
        public ScopeEdgeNumbers EdgeNumbers = new(null, "");

        /// <summary>Festen Ausschnitt zeigen: schreibt No.4 dieses Bereichs, wählt sie und schaltet auf FIX.</summary>
        public void ShowFixed(ScopeEdgeRange range, long lowHz, long highHz)
        {
            if (ScopeEdges.Valid(range, lowHz, highHz)) Enqueue(EdgeCommand + "1" + range.Key + ScopeEdges.Raw(lowHz, highHz), "");
        }

        /// <summary>FIX mit den eigenen Grenzen des Nutzers bzw. CENT. Schreibt keine Grenzen.</summary>
        public void LeaveFixed(ScopeEdgeRange range, bool fix) { Enqueue(EdgeCommand + (fix ? "2" : "0") + range.Key, ""); }

        private void ChangeEdges(Ft991a radio, Session s, string cmd)
        {
            char what = cmd[2];
            string key = cmd.Substring(3, 4), raw = cmd.Substring(7);
            if (OnAir(radio.QueryFast("TX;", "TX")) == true) { log("⚠ " + L.T("Band-Scope: Beim Senden werden keine Grenzen geändert.")); return; }
            int number = ReadNumber(radio);
            if (what == '1')
            {
                if (number == 0) { log("⚠ " + L.F("{0} lässt sich nicht lesen und bleibt deshalb unverändert.", "Band-Scope EDGE")); return; }
                string now = ReadMenu(radio, key);
                var saved = MenuChanges.Entries.FirstOrDefault(e => e.Key == key);
                // Seit unserer letzten Änderung am Gerät verstellt: Dann ist dieser Wert der, der zurückkommt
                if (saved != null && now != null && now != saved.Now) MenuChanges.Observe(key, saved.Before);
                if (now != raw) SwitchMenu(s, radio, MenuSwitch.SetCommand(key, raw).TrimEnd(';'), MenuSwitch.Name(rig, key) + " → " + MenuSwitch.Text(rig, key, raw));
                if (ReadMenu(radio, key) != raw) return; // steht schon im Protokoll; ein anderer Ausschnitt als der gewünschte wird nicht gezeigt
                if (number != ScopeEdges.Number)
                {
                    EdgeNumbers.Set(key, number);
                    radio.SendCommand("ZI" + ScopeEdges.Number + ";");
                }
            }
            else if (EdgeNumbers.Get(key) is { } own)
            {
                if (number == ScopeEdges.Number) radio.SendCommand("ZI" + own + ";");
                if (number != 0) EdgeNumbers.Set(key, null);
            }
            radio.SendCommand(what == '0' ? "ZM0;" : "ZM1;");
            log("→ " + L.T("Band-Scope: ") + (what == '0' ? "CENT" : what == '2' ? "FIX" : "FIX " + MenuSwitch.Text(rig, key, raw)));
        }

        /// <summary>Gewählte Nummer 1–4; 0 = keine brauchbare Antwort.</summary>
        private static int ReadNumber(Ft991a radio)
        {
            string? a = radio.QueryFast("ZI;", "ZI");
            return a is { Length: 4 } && a[2] is >= '1' and <= '4' ? a[2] - '0' : 0;
        }
    }
}
