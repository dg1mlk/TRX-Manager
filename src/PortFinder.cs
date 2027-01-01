using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    public class PortItem
    {
        public string Name;
        public string Description = "";
        public bool IsEnhanced, IsStandard;
        /// <summary>Eintrag „WLAN“ (IC-705/IC-7110) statt eines COM-Ports.</summary>
        public bool IsNetwork;
        public const string NetworkName = "WLAN";
        /// <summary>Eintrag „Netzwerk (seriell über TCP)“: Name = tcp://host:port (siehe <see cref="TcpAddress"/>).</summary>
        public bool IsTcp { get { return TcpAddress.IsTcp(Name); } }

        public override string ToString()
        {
            if (IsNetwork) return Description.Length > 0 ? L.T("WLAN") + "  ·  " + Description : L.T("WLAN (nicht eingerichtet)");
            if (IsTcp) return TcpAddress.Text(Name);
            if (IsEnhanced) return Name + "  ·  Enhanced (CAT)";
            if (IsStandard) return Name + "  ·  Standard (PTT/Tastung)";
            return Description.Length > 0 ? Name + "  ·  " + Shorten(Description) : Name;
        }

        private static string Shorten(string d)
        {
            d = Regex.Replace(d, @"\s*\(COM\d+\)\s*$", "");
            return d.Length > 32 ? d.Substring(0, 30) + "…" : d;
        }
    }

    /// <summary>
    /// Findet die COM-Ports mit ihren Gerätenamen. Der USB-Chip des FT-991A (Silicon Labs CP2105) meldet
    /// zwei Ports: „Enhanced COM Port“ (CAT) und „Standard COM Port“ (PTT/Tastung).
    /// </summary>
    public static class PortFinder
    {
        private static Task<List<PortItem>> prepared;

        /// <summary>Beim Programmstart schon suchen, während das Fenster entsteht: Die Abfrage der Gerätenamen bei Windows dauert spürbar.</summary>
        public static void Prepare() { prepared = Task.Run(Search); }

        public static List<PortItem> Find()
        {
            var first = Interlocked.Exchange(ref prepared, null); // gilt nur für die erste Anzeige
            if (first != null) try { return first.GetAwaiter().GetResult(); } catch (Exception) { } // dann noch einmal, wie bisher
            return Search();
        }

        private static List<PortItem> Search()
        {
            var items = SerialPort.GetPortNames().Distinct()
                .Select(p => new PortItem { Name = p })
                .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        string name = Convert.ToString(mo["Name"]);
                        var m = Regex.Match(name, @"\((COM\d+)\)");
                        if (!m.Success) continue;
                        PortItem it;
                        if (!items.TryGetValue(m.Groups[1].Value, out it))
                        {
                            it = new PortItem { Name = m.Groups[1].Value };
                            items[it.Name] = it;
                        }
                        it.Description = name;
                        it.IsEnhanced = name.IndexOf("Enhanced", StringComparison.OrdinalIgnoreCase) >= 0;
                        it.IsStandard = name.IndexOf("Standard COM", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
            }
            catch { /* WMI nicht verfügbar: nur Portnamen */ }
            return items.Values
                .OrderByDescending(p => p.IsEnhanced)
                .ThenBy(p => p.Name.Length).ThenBy(p => p.Name)
                .ToList();
        }
    }
}
