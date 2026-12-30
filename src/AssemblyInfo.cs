using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("TRX-Manager")]
[assembly: AssemblyDescription("Sichern, Bearbeiten und Live-Bedienung von Funkgeräten (Yaesu FT-991A, Icom, Kenwood)")]
[assembly: AssemblyCompany("DG1MLK")]
[assembly: AssemblyProduct("TRX-Manager")]
[assembly: AssemblyCopyright("Copyright © 2026 Markus Kuchler, DG1MLK · Alle Rechte vorbehalten")]
[assembly: AssemblyTrademark("Yaesu, Icom und Kenwood sind Marken ihrer Inhaber – kein offizielles Herstellerprodukt")]
[assembly: ComVisible(false)]
[assembly: Guid("6f3d2a6e-8b1c-4f6e-9a57-2e1c0d991a01")]
[assembly: AssemblyVersion(Ft991aBackup.AppInfo.Version)]
[assembly: AssemblyFileVersion(Ft991aBackup.AppInfo.Version)]
[assembly: AssemblyInformationalVersion(Ft991aBackup.AppInfo.Version)]

namespace Ft991aBackup
{
    public static class AppInfo
    {
        /// <summary>Programmversion – bis 0.0.18 dreistellig, ab 0.19 zweistellig (danach 0.20, nicht 0.2; reine Fehlerkorrektur 0.19.1) – beim Release hier und im Git-Tag (v0.19) anheben.</summary>
        public const string Version = "0.20.1";
        public const string Name = "TRX-Manager";
        public const string GitHubOwner = "dg1mlk";
        public const string GitHubRepo = "TRX-Manager";
        public const string RepoUrl = "https://github.com/" + GitHubOwner + "/" + GitHubRepo;
        /// <summary>Programmseite und Update-Manifest auf dg1mlk.de (wie beim Shortwave Decoder).</summary>
        public const string WebUrl = "https://dg1mlk.de/software.html#trx-manager";
        public const string ManifestUrl = "https://www.dg1mlk.de/downloads/trx-manager-update.json";
    }
}
