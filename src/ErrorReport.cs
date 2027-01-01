#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Unerwartete Fehler: in fehler.txt im Datenordner festhalten (nur lokal, nichts wird verschickt) und verständlich melden,
    /// statt des englischen Fensters von .NET. Fehler der Oberfläche beenden das Programm nicht. Endet es doch, etwa durch einen Fehler
    /// in einem Arbeitsthread, steht das beim nächsten Start im Protokoll.
    /// </summary>
    internal static class ErrorReport
    {
        private const int MaxLength = 200000;
        private const string FileName = "fehler.txt", CrashMark = "absturz.txt";
        private static readonly HashSet<string> shown = new HashSet<string>();
        private static bool asking;

        internal static string FilePath { get { return AppPaths.DataFile(FileName); } }

        /// <summary>Vor dem ersten Fenster aufrufen.</summary>
        internal static void Install()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => OnUiError(e.Exception);
            // Hier kein Fenster zeigen: Danach nimmt der Live-Betrieb noch die Sendetaste zurück, das darf nicht warten.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Write(FilePath, e.ExceptionObject as Exception); MarkCrash(); };
            TaskScheduler.UnobservedTaskException += (s, e) => { Write(FilePath, e.Exception); e.SetObserved(); };
        }

        /// <summary>Endete die letzte Sitzung mit einem Fehler? Die Merkdatei wird dabei entfernt.</summary>
        internal static bool TakeCrash()
        {
            string mark = AppPaths.WindowFile(CrashMark);
            try
            {
                if (!File.Exists(mark)) return false;
                File.Delete(mark);
                return true;
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return false; }
        }

        private static void MarkCrash()
        {
            try { File.WriteAllText(AppPaths.WindowFile(CrashMark), ""); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        private static void OnUiError(Exception ex)
        {
            // Ein Fehler beim Zeichnen kommt immer wieder: jeden nur einmal festhalten und melden, nie zwei Fenster übereinander
            if (!IsNew(ex)) return;
            Write(FilePath, ex);
            if (asking) return;
            asking = true;
            try { if (!Ask(L.T("Unerwarteter Fehler"), L.T("Der TRX Manager arbeitet weiter. Kommt das wieder vor, hilft die Fehlerdatei bei der Suche nach der Ursache."), ex, true)) Application.OpenForms[0]?.Close(); }
            finally { asking = false; }
        }

        /// <summary>Das Hauptfenster ließ sich nicht öffnen.</summary>
        internal static void StartFailed(Exception ex)
        {
            Write(FilePath, ex);
            Ask(L.T("Der TRX Manager konnte nicht starten."), L.T("Die Fehlerdatei hilft bei der Suche nach der Ursache."), ex, false);
        }

        /// <summary>false = der Anwender möchte beenden.</summary>
        private static bool Ask(string heading, string text, Exception ex, bool canContinue)
        {
            var goOn = new TaskDialogButton(L.T("Weiterarbeiten"));
            var copy = new TaskDialogButton(L.T("Details kopieren")) { AllowCloseDialog = false };
            var quit = new TaskDialogButton(L.T("Beenden"));
            copy.Click += (s, e) => { try { Clipboard.SetText(Describe(ex)); } catch (System.Runtime.InteropServices.ExternalException) { } }; // Zwischenablage belegt
            var page = new TaskDialogPage
            {
                Caption = AppInfo.Name, Icon = TaskDialogIcon.Error, Heading = heading, Text = text + "\n\n" + FilePath, AllowCancel = canContinue,
                Expander = new TaskDialogExpander(ex.GetType().Name + ": " + ex.Message)
            };
            if (canContinue) page.Buttons.Add(goOn);
            page.Buttons.Add(copy); page.Buttons.Add(quit);
            page.DefaultButton = canContinue ? goOn : quit;
            return TaskDialog.ShowDialog(page, TaskDialogStartupLocation.CenterScreen) != quit;
        }

        /// <summary>Gleicher Fehler an gleicher Stelle zählt nur einmal je Sitzung.</summary>
        internal static bool IsNew(Exception ex) { return shown.Add(ex.GetType().FullName + ex.StackTrace); }

        internal static string Describe(Exception? ex)
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + AppInfo.Name + " " + AppInfo.Version + ", " + Environment.OSVersion.VersionString + "\r\n" + ex + "\r\n";
        }

        /// <summary>Anhängen. Über <see cref="MaxLength"/> Zeichen bleibt nur die jüngere Hälfte. Wirft nie: Ein Fehler hier darf den eigentlichen nicht verdecken.</summary>
        internal static void Write(string path, Exception? ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string old = File.Exists(path) ? File.ReadAllText(path) : "";
                if (old.Length > MaxLength) old = old.Substring(old.IndexOf('\n', old.Length - MaxLength / 2) + 1);
                File.WriteAllText(path, old + Describe(ex) + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception e) when (SafeFile.IsFileError(e)) { }
        }
    }
}
