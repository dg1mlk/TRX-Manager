using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;

namespace Ft991aBackup
{
    public enum RigProtocol { YaesuCat, IcomCiv, KenwoodCat }

    /// <summary>
    /// Gerätetyp: alles, was vom Funkgerät abhängt. Das übrige Programm spricht intern die CAT-Befehle des FT-991A
    /// („Zwischensprache“: FA, MD0, IF, SM0, AG0 …); ein Profil liefert den Übertragungsweg, der diese Befehle
    /// beim FT-991A unverändert durchreicht und bei Icom in CI-V übersetzt (CivCatBridge).
    /// Gerätebefehle laufen weiterhin nur über den LiveController bzw. RigControl.
    /// </summary>
    public abstract class RigProfile
    {
        /// <summary>Kennung in settings.txt, z. B. "FT-991A".</summary>
        public abstract string Id { get; }
        /// <summary>Anzeigename.</summary>
        public virtual string Name { get { return Id; } }
        public abstract RigProtocol Protocol { get; }

        /// <summary>Empfangsbereich des Geräts.</summary>
        public abstract bool InRxRange(long hz);
        /// <summary>Meldung, wenn eine Frequenz außerhalb liegt (mit Leerzeichen am Ende, danach folgt die Frequenz).</summary>
        public abstract string OutOfRangeText { get; }

        /// <summary>Funktionen der Empfängerleiste / des Live-Reiters (Befehle in der Zwischensprache).</summary>
        public abstract List<LiveFunc> LiveFuncs { get; }
        /// <summary>Bandbreitenstufen (Befehl SH0 der Zwischensprache).</summary>
        public abstract IFilterTable Filters { get; }

        /// <summary>Baudraten zur Auswahl und für die automatische Erkennung.</summary>
        public abstract string[] Bauds { get; }
        public abstract ICatTransport OpenSerial(string port, int baud, StopBits stop);
        public abstract ICatTransport CreateSimulation();
        /// <summary>
        /// Unveränderliche Fassung für eine Verbindung: Profile mit veränderlichen Einstellungen (Icom: CI-V-Adresse) liefern eine
        /// Kopie mit den aktuellen Werten, damit spätere Änderungen eine bestehende Verbindung nicht beeinflussen.
        /// </summary>
        public virtual RigProfile Freeze() { return this; }
        /// <summary>Beim Start den „Enhanced COM Port“ (Silicon Labs, FT-991A) bevorzugen.</summary>
        public virtual bool PrefersEnhancedPort { get { return false; } }

        /// <summary>Betriebsart (interner Modecode) an das Gerät anpassen; '\0' = Betriebsart nicht ändern.</summary>
        public virtual char MapMode(char code) { return code == 'W' || code == 'V' ? '\0' : code == 'Z' ? '5' : code; } // WFM, DV und AM-D gibt es nur bei Icom
        /// <summary>Betriebsarten zur Auswahl (interne Texte, siehe RigControl.ModeCode): nur, was das Gerät laut Handbuch kann und das Programm einstellt.</summary>
        public virtual string[] ModeChoices { get { return MemoryFields.ModeTexts; } }
        /// <summary>
        /// Name der Betriebsart, wie er am Gerät steht (nur für die Anzeige). Gespeichert und verglichen wird immer der interne Text („CW-U“, „DATA-USB“ …).
        /// </summary>
        public virtual string ModeName(string mode) { return mode; }
        /// <summary>Filterwahl für die Anzeige im Kopf: FIL, beim FT-991A NAR; null = das Gerät meldet keinen Filter.</summary>
        public LiveFunc FilterFunc { get { return LiveFuncs.Find(f => f.Key == "FIL") ?? LiveFuncs.Find(f => f.Key == "NAR"); } }
        /// <summary>Wählbare Filter (Werte von FilterFunc) in dieser Betriebsart.</summary>
        public virtual string[] FilterChoices(char mode) { var f = FilterFunc; return f == null ? new string[0] : f.Options.Select(o => o[0]).ToArray(); }
        /// <summary>Kurzname eines Filters, z. B. „FIL2“.</summary>
        public virtual string FilterName(string value)
        {
            var f = FilterFunc; var o = f == null ? null : f.Options.FirstOrDefault(x => x[0] == value);
            return o == null ? "" : f.Key == "NAR" ? (value == "1" ? "NAR" : "WIDE") : o[1];
        }
        /// <summary>Feste Breite des Filters in Hz, wenn sie im Handbuch steht und sich nicht verstellen lässt (Icom: FM, DV, WFM); sonst 0.</summary>
        public virtual int FixedFilterHz(char mode, string filter) { return 0; }
        /// <summary>Jeder Filter hat eine eigene einstellbare Breite, die das Gerät für den gewählten meldet (Icom: 1A 03 = Funktion WIDTH).</summary>
        public virtual bool WidthPerFilter { get { return false; } }

        /// <summary>Geräte-ID aus „ID;“ (ohne ID und ;) passt zu diesem Gerät.</summary>
        public abstract bool IsExpectedId(string id);
        /// <summary>Protokollzeile nach dem Verbinden.</summary>
        public abstract string ConnectedLog(string id);
        /// <summary>Kurztext für die Verbindungsanzeige (ohne Port).</summary>
        public abstract string ConnectedText(string id);
        /// <summary>Text in der Verbindungsanzeige im Live-Betrieb (danach folgen Port und Baudrate).</summary>
        public abstract string LiveText { get; }
        /// <summary>Fehlermeldung, wenn das Gerät nicht antwortet.</summary>
        public abstract string NoAnswerText { get; }

        // ---- Senden
        /// <summary>false = reiner Empfänger: kein Knopf „TX“, keine Sendedurchgänge.</summary>
        public virtual bool CanTransmit { get { return true; } }
        /// <summary>Höchste Sendeleistung auf der Frequenz in Watt (Ende der Watt-Skala im S-Meter); 0 = Frequenz unbekannt.</summary>
        public virtual double MaxPowerWattsAt(long hz) { return 100; }
        /// <summary>Lässt sich die eingestellte Sendeleistung auf dieser Frequenz sicher in Watt angeben (z. B. für die dBm-Zahl bei WSPR)?</summary>
        public virtual bool SetPowerKnown(long hz) { return CanTransmit && hz > 0; }
        /// <summary>Befehl der Zwischensprache zum Tasten von Hand (Knopf „TX“); zurück auf Empfang immer mit TX0.</summary>
        public virtual string ManualKeyCommand { get { return "TX1;"; } }

        // ---- Pegelanzeige
        /// <summary>Kann das Programm den Sendeweg über Satelliten einrichten (Split mit dem anderen VFO)?</summary>
        public virtual bool HasSplitVfo { get { return false; } }
        /// <summary>Kennt das Gerät diese Stufe einer Funktion auf der Frequenz? Nur, was laut Handbuch fehlt, wird nicht angeboten (Wunsch DG1MLK 2027-01-02).</summary>
        public virtual bool Offers(string key, string value, long hz) { return true; }
        /// <summary>Betriebsarten (interne Modecodes), in denen der Sprachprozessor laut Handbuch wirkt.</summary>
        public virtual string ProcessorModes { get { return "12"; } }
        /// <summary>false = laut Handbuch schaltet das Gerät den Sprachprozessor im Datenmodus selbst ab (Icom).</summary>
        public virtual bool ProcessorInData { get { return true; } }
        /// <summary>
        /// Taste für den Sprachprozessor zeigen? Kann er auch im Datenmodus laufen, zusätzlich dort, solange er an ist: Er verzerrt digitale Signale
        /// und muss sich ausschalten lassen.
        /// </summary>
        public bool ShowsProcessor(char mode, bool on)
        {
            return mode != '0' && (ProcessorModes.IndexOf(mode) >= 0 || on && ProcessorInData && "8CA".IndexOf(mode) >= 0);
        }
        /// <summary>Kürzel des Vorverstärkers in der Anzeige.</summary>
        public virtual string AmpMark(int amp) { return amp == 1 ? "AMP1" : amp == 2 ? "AMP2" : ""; }

        // ---- Gerät ein/aus
        /// <summary>Lässt sich das Gerät per Befehl ein- und ausschalten? Sonst bleibt ⏻ ausgegraut.</summary>
        public virtual bool CanSwitchPower { get { return true; } }
        /// <summary>Befehl zum Ein- bzw. Ausschalten, wie er im Protokoll steht.</summary>
        public virtual string PowerCommandText(bool on) { return on ? "PS1;" : "PS0;"; }
        /// <summary>
        /// Der USB-COM-Port kann beim Aus- oder Einschalten verschwinden und wiederkommen: Der Live-Betrieb öffnet ihn dann neu,
        /// statt zu enden.
        /// </summary>
        public virtual bool PortMayVanish { get { return false; } }

        /// <summary>Menü- und Speichersicherung vorhanden (Reiter Speicher/Menüs, Lesen/Schreiben).</summary>
        public abstract bool SupportsBackup { get; }
        /// <summary>
        /// Sicherung als Datei für Geräte außer dem FT-991A (der FT-991A sichert in Ft991a, mit den Tabellen „Speicher“/„Menüs“).
        /// transport = Übertragungsweg der laufenden Sitzung; null = nicht möglich.
        /// </summary>
        public virtual IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel) { return null; }
        /// <summary>
        /// Befehl der Zwischensprache, der den Speicherkanal am Gerät aufruft (ohne etwas zu speichern); key wie in der Sicherung.
        /// null = für diesen Kanal nicht möglich.
        /// </summary>
        public virtual string MemoryRecall(string key)
        {
            int ch;
            return key != null && key.Length == 3 && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out ch) ? "MC" + key + ";" : null;
        }
        /// <summary>Menüliste des Geräts (Bezeichnungen, Klartextwerte) für den Reiter Menü-Einstellungen; FT-991A: MenuNames.</summary>
        public RigMenuCatalog Menus { get { return RigMenuCatalog.For(Id); } }
        /// <summary>
        /// Nur für Geräte, deren Menüs sich nicht auslesen lassen: Erklärung für den Reiter. null = das Gerät hat eine Menüliste.
        /// Jedes neue Gerät braucht das eine oder das andere (Selbsttest).
        /// </summary>
        public virtual string MenusUnavailableText { get { return null; } }
        /// <summary>Nur für Geräte, deren Speicherkanäle sich nicht lesen lassen: Erklärung für den Reiter; null = lesbar.</summary>
        public virtual string MemoriesUnavailableText { get { return null; } }
        /// <summary>Menüeinstellungen, die das Programm auf Knopfdruck ändern darf (mit Werkswert zum Zurücksetzen, siehe MenuSwitch).</summary>
        public virtual IReadOnlyList<MenuSwitch> MenuSwitches { get { return new MenuSwitch[0]; } }
        /// <summary>Sendebandbreite im Datenbetrieb (siehe TxBand), auch in MenuSwitches; null = das Handbuch nennt keine Einstellung dafür.</summary>
        public virtual string TxBandKey { get { return null; } }
        /// <summary>Eigene Einstellung für die obere Grenze (wird nur gelesen); null = steht in TxBandKey mit drin.</summary>
        public virtual string TxBandHighKey { get { return null; } }
        /// <summary>Platzhalter: Bandscope-Daten vom Gerät (Icom: CI-V 27). Noch nicht umgesetzt.</summary>
        public virtual IRigScope Scope { get { return null; } }

        public override string ToString() { return Name; }
    }

    /// <summary>Platzhalter für die Sicherung je Gerät (Menüs/Einstellungen und Speicherkanäle).</summary>
    public interface IRigBackup
    {
        /// <summary>Empfänger für jeden gelesenen Eintrag (Anzeige während des Lesens); null = keiner.</summary>
        BackupFeed Feed { get; set; }
        BackupData Backup(bool menus, bool memories, Action<int, int> progress);
        RestoreResult RestoreMenus(BackupData data, ISet<string> skip, Action<int, int> progress);
        RestoreResult RestoreMemories(BackupData data, Action<int, int> progress);
    }

    /// <summary>Platzhalter für Bandscope-Daten vom Gerät (Icom CI-V 27 00: Wellenform, 27 10/11: Scope ein/Daten ausgeben).</summary>
    public interface IRigScope
    {
        /// <summary>Eine Zeile Scope-Daten: Startfrequenz, Endfrequenz, Pegel je Punkt (0–160 beim IC-7300).</summary>
        event Action<long, long, byte[]> Line;
        bool Start();
        void Stop();
    }

    /// <summary>Bandbreitenstufen eines Geräts (Zwischensprache: SH0nn).</summary>
    public interface IFilterTable
    {
        /// <summary>Gruppe mit einstellbarer Bandbreite ("SSB", "CW", "DATA", …) oder null (z. B. AM/FM).</summary>
        string Group(char mode);
        /// <summary>Hz für Stufe index; -1 = gibt es nicht.</summary>
        int Hz(char mode, bool narrow, int index);
        /// <summary>Einstellbare Stufen, aufsteigend nach Breite.</summary>
        int[] Steps(char mode, bool narrow);
        /// <summary>Breite hängt vom Schmalfilter (NAR) ab (FT-991A); sonst wird narrow nicht beachtet.</summary>
        bool UsesNarrow { get; }
        /// <summary>Stufe 00 = Grundeinstellung der Betriebsart (FT-991A); sonst ist 00 eine echte Stufe.</summary>
        bool HasDefault { get; }
    }

    /// <summary>Geräteauswahl. Standard FT-991A; gewählt wird in der Verbindungsleiste, wirksam nach Neustart.</summary>
    public static class RigProfiles
    {
        public static readonly RigProfile Ft991a = new Ft991aProfile();
        public static readonly IcomProfile Ic7300 = new IcomProfile("IC-7300", 0x94);
        public static readonly IcomProfile Ic705 = new IcomProfile("IC-705", 0xA4);
        public static readonly IcomProfile Ic7110 = new IcomProfile("IC-7110", 0xBA);
        public static readonly KenwoodProfile Ts590s = new KenwoodProfile();
        /// <summary>Icom IC-R8500: reiner Empfänger über RS-232C, auch übers Netzwerk (seriell über TCP).</summary>
        public static readonly IcomProfile IcR8500 = new IcomProfile("IC-R8500", 0x4A);
        /// <summary>Icom IC-910H: 2 m und 70 cm (23 cm mit UX-910) über CI-V-Buchse und Pegelwandler bzw. USB-CI-V-Kabel.</summary>
        public static readonly IcomProfile Ic910h = new IcomProfile("IC-910H", 0x60);
        public static readonly RigProfile[] All = { Ft991a, Ic7300, Ic705, Ic7110, Ic910h, Ts590s, IcR8500 };

        /// <summary>Aktives Gerät (für den Selbsttest immer FT-991A).</summary>
        public static RigProfile Current = Ft991a;
        /// <summary>In den Einstellungen gewähltes Gerät (gilt nach dem nächsten Start).</summary>
        public static RigProfile Selected = Ft991a;

        /// <summary>
        /// Sichtbarer Text mit Gerätenamen: beim FT-991A unverändert, sonst „FT-991A“ durch den Namen des Geräts ersetzt
        /// (nach der Übersetzung, damit alle Sprachen gleich behandelt werden).
        /// </summary>
        public static string Brand(string text)
        {
            if (text == null || Current == Ft991a) return text;
            return text.Replace("FT-991A", Current.Name);
        }

        /// <summary>Anzeigename der Betriebsart beim aktiven Gerät, z. B. „USB-D“ statt „DATA-USB“ bei Icom.</summary>
        public static string ModeName(string mode) { return Current.ModeName(mode ?? ""); }
        public static string ModeName(char code) { return ModeName(MemoryFields.ModeText(code)); }

        public static RigProfile ById(string id)
        {
            return All.FirstOrDefault(p => string.Equals(p.Id, (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Aus settings.txt: Zeile 11 = Gerät (fehlt sie: FT-991A), Zeile 12 = CI-V-Adresse hex (leer = Standard des Geräts).
        /// Ältere Dateien ohne diese Zeilen bleiben gültig.
        /// </summary>
        public static void Load(string[] lines)
        {
            var p = lines != null && lines.Length >= 11 ? ById(lines[10]) : null;
            Current = Selected = p ?? Ft991a;
            int adr = lines != null && lines.Length >= 12 ? ParseAddress(lines[11]) : -1;
            var icom = Current as IcomProfile;
            if (icom != null && adr > 0) icom.Address = (byte)adr;
        }

        /// <summary>Werte für die angehängten Zeilen in settings.txt (Gerät, CI-V-Adresse).</summary>
        public static string[] SettingsLines()
        {
            var icom = Selected as IcomProfile;
            return new[] { Selected.Id, icom != null && icom.Address != icom.DefaultAddress ? icom.Address.ToString("X2") : "" };
        }

        /// <summary>„94“, „94h“, „0x94“ → 0x94; -1 = ungültig (CI-V-Adressen 01–DF).</summary>
        public static int ParseAddress(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return -1;
            string s = text.Trim().ToUpperInvariant();
            if (s.StartsWith("0X")) s = s.Substring(2);
            if (s.EndsWith("H")) s = s.Substring(0, s.Length - 1);
            int v;
            if (s.Length < 1 || s.Length > 2 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return -1;
            return v >= 0x01 && v <= 0xDF && v != CivFrame.Controller ? v : -1;
        }
    }

    /// <summary>Yaesu FT-991A: alle Befehle unverändert wie bisher (CAT, SerialCatTransport, SimulatedRadio).</summary>
    public sealed class Ft991aProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400" };
        private static readonly Ft991aFilters filters = new Ft991aFilters();

        public override string Id { get { return "FT-991A"; } }
        public override RigProtocol Protocol { get { return RigProtocol.YaesuCat; } }
        /// <summary>KW/50 MHz 100 W, 144/430 MHz 50 W.</summary>
        public override double MaxPowerWattsAt(long hz) { return hz >= 60000000 ? 50 : 100; }

        /// <summary>Empfangsbereiche des FT-991A: 30 kHz–56 MHz, 118–164 MHz, 420–470 MHz.</summary>
        public override bool InRxRange(long hz)
        {
            return (hz >= 30000 && hz <= 56000000) || (hz >= 118000000 && hz <= 164000000) || (hz >= 420000000 && hz <= 470000000);
        }

        public override string OutOfRangeText { get { return L.T("Frequenz außerhalb des Bereichs des FT-991A: "); } }
        public override List<LiveFunc> LiveFuncs { get { return Ft991aBackup.LiveFuncs.Ft991a; } }
        public override IFilterTable Filters { get { return filters; } }
        public override string[] Bauds { get { return bauds; } }
        public override bool PrefersEnhancedPort { get { return true; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop) { return new SerialCatTransport(port, baud, stop); }
        public override ICatTransport CreateSimulation() { return new SimulatedRadio(); }

        public override bool IsExpectedId(string id) { return id == Ft991aBackup.Ft991a.Ft991aId; }
        public override string ConnectedLog(string id)
        {
            return L.T("Verbunden, Geräte-ID ") + id + (id == Ft991aBackup.Ft991a.Ft991aId ? L.T(" (FT-991A)") : L.T(" – ACHTUNG: kein FT-991A (erwartet 0670)"));
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.T("FT-991A verbunden") : L.T("Gerät-ID ") + id; }
        public override string LiveText { get { return L.T("FT-991A live  ·  "); } }
        public override string NoAnswerText
        {
            get { return L.T("Keine Antwort vom Funkgerät. COM-Port (\"Enhanced COM Port\"), Baudrate (Menü 031 CAT RATE) und USB-Kabel prüfen."); }
        }
        public override bool SupportsBackup { get { return true; } }
    }

    /// <summary>
    /// Icom IC-7300 / IC-705 / IC-7110 über CI-V (nur USB). Befehle nach den CI-V Reference Guides der Geräte; was am Gerät
    /// noch nicht geprüft ist, steht in CivCatBridge mit „// ungeprüft am Gerät“.
    /// </summary>
    public sealed class IcomProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400", "57600", "115200" };
        /// <summary>IC-R8500: „CIV BAUD“ steht ab Werk auf AUTO (höchstens 19200).</summary>
        private static readonly string[] baudsR8500 = { "1200", "4800", "9600", "19200" };
        /// <summary>IC-910H: Auto, 300, 1200, 4800, 9600 und 19200 (Handbuch Seite 59).</summary>
        private static readonly string[] bauds910 = { "1200", "4800", "9600", "19200" };
        private static readonly string[] modes7300 = { "LSB", "USB", "CW-U", "CW-L", "FM", "FM-N", "AM", "RTTY-LSB", "RTTY-USB", "DATA-LSB", "DATA-USB", "DATA-FM", "DATA-AM" };
        private static readonly string[] modesDv = { "LSB", "USB", "CW-U", "CW-L", "FM", "FM-N", "AM", "WFM", "DV", "RTTY-LSB", "RTTY-USB", "DATA-LSB", "DATA-USB", "DATA-FM", "DATA-AM" };
        private static readonly string[] modes910 = { "LSB", "USB", "CW-U", "FM" };
        private static readonly string[] modesR8500 = { "LSB", "USB", "CW-U", "FM", "FM-N", "WFM", "AM", "AM-N" };
        private readonly string id;
        private List<LiveFunc> funcs;

        public readonly byte DefaultAddress;
        /// <summary>CI-V-Adresse des Geräts (IC-7300: 94h, IC-705: A4h, IC-7110: BAh; am Gerät einstellbar).</summary>
        public byte Address;

        /// <summary>Kopie mit der jetzigen CI-V-Adresse (für eine Verbindung; das globale Profil bleibt veränderlich).</summary>
        public override RigProfile Freeze() { return (IcomProfile)MemberwiseClone(); }

        public IcomProfile(string id, byte defaultAddress)
        {
            this.id = id;
            DefaultAddress = Address = defaultAddress;
        }

        public bool IsIc705 { get { return id == "IC-705"; } }
        public bool IsIc7110 { get { return id == "IC-7110"; } }
        /// <summary>IC-R8500: reiner Empfänger mit älterem, kleinerem CI-V-Befehlssatz (eigene Übersetzung in CivCatBridge.R8500.cs).</summary>
        public bool IsR8500 { get { return id == "IC-R8500"; } }
        /// <summary>IC-910H: älterer CI-V-Befehlssatz, kein Datenmodus, kein Band-Scope-Datenstrom, keine Menüs (CivCatBridge.Ic910.cs).</summary>
        public bool IsIc910 { get { return id == "IC-910H"; } }
        public override bool CanTransmit { get { return !IsR8500; } }
        /// <summary>Gerät liefert Spektrumdaten (27 00) für den Band-Scope.</summary>
        public bool HasScope { get { return !IsR8500 && !IsIc910; } }
        /// <summary>Speicher in Gruppen (Adresse 4 Byte: Gruppe + Kanal), Namen mit 16 Zeichen: IC-705 und IC-7110.</summary>
        public bool HasMemoryGroups { get { return IsIc705 || IsIc7110; } }
        /// <summary>Der nicht gewählte VFO lässt sich per CI-V einstellen (25 01, 26 01) und Split einschalten: IC-705 und IC-7110 (Reference Guides).</summary>
        public override bool HasSplitVfo { get { return IsIc705 || IsIc7110; } }
        /// <summary>Höchste Sendeleistung (IC-7300 und IC-7110: 100 W, IC-705: 10 W) – für die Leistung in Watt (14 0A, 15 11).</summary>
        public double MaxPowerWatts { get { return IsIc705 ? 10 : 100; } }
        /// <summary>
        /// Höchste Sendeleistung auf der Frequenz: IC-910H 2 m 100 W, 70 cm 75 W, 23 cm 10 W; IC-7110 KW/50 MHz 100 W, 70/144/430 MHz 50 W; sonst wie MaxPowerWatts.
        /// 14 0A und 15 11 sind Prozent der Höchstleistung des Bands. // ungeprüft am Gerät (IC-7110)
        /// </summary>
        public override double MaxPowerWattsAt(long hz) { return IsIc910 ? (hz >= 1000000000 ? 10 : hz >= 300000000 ? 75 : 100) : IsIc7110 && hz >= 60000000 ? 50 : MaxPowerWatts; }
        /// <summary>
        /// IC-705: Höchstleistung hängt von der Versorgung ab (Akku höchstens 5 W, Menü „Max TX Power“). IC-7300 auf 70 MHz: weniger als 100 W,
        /// hier nicht hinterlegt. In beiden Fällen lässt sich aus den Prozent des Geräts keine sichere Wattzahl rechnen.
        /// </summary>
        public override bool SetPowerKnown(long hz) { return base.SetPowerKnown(hz) && !IsIc705 && !IsIc910 && (IsIc7110 || hz < 60000000); }
        /// <summary>
        /// Wert für „Abschwächer ein“ (11 xx): 20 dB; IC-7110 auf VHF/UHF nur 10 dB (CI-V Reference Guide: 10 = VHF/UHF, 20 = KW/50/70 MHz).
        /// </summary>
        /// <summary>
        /// Laut CI-V-Handbuch: P.AMP2 (16 02) gibt es beim IC-705 und IC-7110 auf 144 und 430 MHz nicht, dort nur aus und ein;
        /// der Abschwächer (11) des IC-705 geht nur auf Kurzwelle und 50 MHz.
        /// </summary>
        public override bool Offers(string key, string value, long hz)
        {
            if (!HasMemoryGroups || hz < 100000000 || value == "0") return true;
            return key == "AMP" ? value != "2" : key != "ATT" || !IsIc705;
        }
        public byte AttenuatorOn(long hz) { return IsIc7110 && hz >= 100000000 ? (byte)0x10 : (byte)0x20; }
        public override string PowerCommandText(bool on) { return on ? "CI-V 18 01" : "CI-V 18 00"; }
        public override bool PortMayVanish { get { return true; } }
        /// <summary>IC-910H: Das Handbuch nennt den Befehl 18 nicht.</summary>
        public override bool CanSwitchPower { get { return !IsIc910; } }

        public override string Id { get { return id; } }
        /// <summary>IC-7110 Advanced Manual, Data communication: „Disables … the Speech Compressor function“; bei IC-705 und IC-7300 fehlt COMP im Menü von SSB-D.</summary>
        public override bool ProcessorInData { get { return false; } }
        public override RigProtocol Protocol { get { return RigProtocol.IcomCiv; } }

        /// <summary>
        /// Empfangsbereich: IC-7300 0,03–74,8 MHz; IC-705 und IC-7110 0,03–199,999999 MHz und 400–470 MHz.
        /// // ungeprüft am Gerät (Werte aus den technischen Daten, Länderversionen können abweichen)
        /// </summary>
        public override bool InRxRange(long hz)
        {
            // IC-910H: weitester Bereich laut technischen Daten (US-Ausführung); die europäische empfängt 144–146, 430–440 und 1240–1300 MHz
            if (IsIc910) return (hz >= 136000000 && hz <= 174000000) || (hz >= 420000000 && hz <= 480000000) || (hz >= 1240000000 && hz <= 1320000000);
            if (IsR8500) return hz >= 100000 && hz <= 1999999990; // 0,1–2000 MHz (Handbuch); einzelne Länderversionen haben Lücken
            if (IsIc705 || IsIc7110) return (hz >= 30000 && hz <= 199999999) || (hz >= 400000000 && hz <= 470000000);
            return hz >= 30000 && hz <= 74800000;
        }

        public override string OutOfRangeText { get { return L.F("Frequenz außerhalb des Bereichs des {0}: ", Name); } }
        public override List<LiveFunc> LiveFuncs { get { return funcs ?? (funcs = IsR8500 ? IcomLiveFuncs.CreateR8500() : IsIc910 ? IcomLiveFuncs.CreateIc910() : IcomLiveFuncs.Create((int)MaxPowerWatts, AveragingMenu, Menus, IsIc705 || IsIc7110)); } }

        /// <summary>Menünummer der Mittelung im Band-Scope („Averaging“); null = nicht belegt.</summary>
        public string AveragingMenu { get { return IsIc7110 ? "0196" : IsIc705 ? "0178" : id == "IC-7300" ? "0102" : null; } }

        /// <summary>
        /// Werkswerte: DATA MOD IC-7110 = USB (Basic Manual, MOD Input); Averaging IC-7110 = OFF (Advanced Manual, 2-3), IC-705 = OFF (Advanced Manual, 3-2), IC-7300 = OFF (Full Manual, 5-6).
        /// DATA MOD IC-705 = USB (Basic Manual Ausgabe 7, Seite 68). // ungeprüft am Gerät
        /// SSB-D TX bandwidth = 300 – 2700 Hz bei allen dreien (IC-7110 Basic Manual, IC-705 Basic Manual 3-10, IC-7300 Full Manual 4-14 und 12-3). // ungeprüft am Gerät
        /// </summary>
        public override IReadOnlyList<MenuSwitch> MenuSwitches
        {
            get
            {
                if (IsIc7110) return new[] { new MenuSwitch("0128", "01"), new MenuSwitch(AveragingMenu, "00"), new MenuSwitch(TxBandKey, "14") }.Concat(ScopeEdges.Switches).ToArray();
                if (IsIc705) return new[] { new MenuSwitch("0119", "01"), new MenuSwitch(AveragingMenu, "00"), new MenuSwitch(TxBandKey, "12") };
                return AveragingMenu != null ? new[] { new MenuSwitch(AveragingMenu, "00"), new MenuSwitch(TxBandKey, "12") } : base.MenuSwitches;
            }
        }
        /// <summary>SSB-D TX bandwidth: IC-7110 und IC-705 1A 05 0022, IC-7300 1A 05 0196 (CI-V-Handbücher).</summary>
        public override string TxBandKey { get { return IsIc7110 || IsIc705 ? "0022" : id == "IC-7300" ? "0196" : null; } }
        public override IFilterTable Filters { get { return IsR8500 || IsIc910 ? (IFilterTable)FixedFilters.Instance : IcomFilters.Instance; } }
        public override string[] Bauds { get { return IsR8500 ? baudsR8500 : IsIc910 ? bauds910 : bauds; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop)
        {
            return new CivCatBridge(new SerialCivPort(port, baud, stop), this);
        }

        public override ICatTransport CreateSimulation() { return IsIc910 ? new CivCatBridge(new SimulatedIc910(Address), this) : IsR8500 ? new CivCatBridge(new SimulatedR8500(Address), this) : new CivCatBridge(new SimulatedCivRadio(Address, HasMemoryGroups ? 4 : 2, IsIc7110) { SquelchOpen = SimulatedRadio.Traffic, SplitHz = HasSplitVfo ? 0 : -1 }, this); }

        /// <summary>Fernsteuerung über WLAN (Remote Settings / RS-BA1-Protokoll): IC-705 und IC-7110. Der IC-7300 hat kein WLAN.</summary>
        public bool SupportsNetwork { get { return IsIc705 || IsIc7110; } }

        /// <summary>CI-V über WLAN statt USB – sonst gleich wie OpenSerial (Brücke, Sendesperre).</summary>
        public ICatTransport OpenNetwork(IcomNetSettings s, System.Threading.CancellationToken cancel = default)
        {
            return new CivCatBridge(new IcomNetCivPort(s, Name, cancel), this);
        }

        /// <summary>
        /// CI-V über einen Seriell-Netzwerk-Umsetzer (z. B. ser2net am Raspberry Pi). Nur für den IC-R8500 freigegeben: Beim Umsetzer
        /// lassen sich RTS/DTR von hier aus nicht abschalten, und diese Leitungen können ein Sendegerät tasten.
        /// </summary>
        public bool SupportsSerialTcp { get { return IsR8500; } }

        public ICatTransport OpenTcp(string host, int port, System.Threading.CancellationToken cancel)
        {
            return new CivCatBridge(new TcpCivPort(host, port, cancel), this);
        }

        /// <summary>D-STAR (DV) und UKW-Rundfunk (WFM, nur Empfang): IC-705 und IC-7110.</summary>
        public bool HasDvAndWfm { get { return IsIc705 || IsIc7110; } }

        /// <summary>
        /// Nach den Handbüchern (Operating mode): IC-7300 Full Manual, IC-705 und IC-7110 Basic Manual und CI-V Reference Guide, IC-910H und IC-R8500.
        /// </summary>
        public override string[] ModeChoices { get { return IsR8500 ? modesR8500 : IsIc910 ? modes910 : HasDvAndWfm ? modesDv : modes7300; } }

        public override bool WidthPerFilter { get { return !IsR8500 && !IsIc910; } }

        /// <summary>IC-R8500: in SSB und WFM keine Wahl, „breit“ nur in AM. WFM der anderen Geräte hat nur FIL1.</summary>
        public override string[] FilterChoices(char mode)
        {
            if (IsR8500) return mode == '5' || mode == 'D' ? new[] { "1", "2", "3" } : mode == '3' || mode == '4' || mode == 'B' ? new[] { "1", "2" } : new string[0];
            return mode == 'W' ? new[] { "1" } : base.FilterChoices(mode);
        }

        /// <summary>FM, FM-D und DV: FIL1 15 kHz, FIL2 10 kHz, FIL3 7 kHz; WFM: FIL1 200 kHz (Handbücher, Selecting the IF filter).</summary>
        public override int FixedFilterHz(char mode, string filter)
        {
            if (IsR8500 || IsIc910) return 0;
            if (mode == 'W') return filter == "1" ? 200000 : 0;
            if (mode != '4' && mode != 'B' && mode != 'A' && mode != 'V') return 0;
            return filter == "1" ? 15000 : filter == "2" ? 10000 : filter == "3" ? 7000 : 0;
        }

        public override string ModeName(string mode)
        {
            switch (mode)
            {
                case "CW-U": return "CW";
                case "CW-L": return "CW-R";
                case "RTTY-LSB": return "RTTY";
                case "RTTY-USB": return "RTTY-R";
                case "DATA-LSB": return "LSB-D";
                case "DATA-USB": return "USB-D";
                case "DATA-FM": return "FM-D";
                case "DATA-AM": return "AM-D";
                default: return mode;
            }
        }

        /// <summary>FM-N ist FM mit FIL2 (IC-7300, IC-705, IC-7110). AM-N gibt es nur beim IC-R8500, C4FM gar nicht.</summary>
        public override char MapMode(char code)
        {
            if (IsIc910)
                switch (code)
                {
                    case '1': case '6': case '8': return '1'; // kein Datenmodus, kein RTTY: LSB bzw. USB
                    case '2': case '9': case 'C': return '2';
                    case '3': case '7': return '3';
                    case '4': case 'A': case 'B': return '4'; // FM schmal nennt die Befehlstabelle nicht
                    default: return '\0';                     // AM, C4FM, WFM gibt es nicht
                }
            if (IsR8500)
                switch (code)
                {
                    case 'C': case '9': return '2'; // DATA-USB, RTTY-USB → USB
                    case '8': case '6': return '1'; // DATA-LSB, RTTY-LSB → LSB
                    case '7': return '3';           // CW-R gibt es nicht
                    case 'A': return '4';
                    case 'E': case 'V': return '\0';
                    case 'Z': return '5';
                    default: return code;           // LSB, USB, CW, FM, FM-N, AM, AM-N, WFM
                }
            if (code == 'D') return '5';
            if (code == 'E' || (code == 'W' || code == 'V') && !HasDvAndWfm) return '\0';
            return code;
        }

        /// <summary>Die Brücke meldet als ID die CI-V-Adresse aus 19 00 (hex).</summary>
        public override bool IsExpectedId(string id) { return id == Address.ToString("X2") || (IsR8500 || IsIc910) && id == DefaultAddress.ToString("X2"); }
        public override string ConnectedLog(string id)
        {
            return IsExpectedId(id) ? L.F("Verbunden über CI-V, Adresse {0}h ({1})", id, Name)
                                    : L.F("Verbunden über CI-V, Adresse {0}h – ACHTUNG: erwartet {1}h ({2})", id, Address.ToString("X2"), Name);
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.F("{0} verbunden", Name) : L.F("CI-V-Adresse {0}h", id); }
        public override string LiveText { get { return Name + " live  ·  "; } }
        public override string NoAnswerText
        {
            get
            {
                if (IsR8500) return L.F("Keine Antwort vom Empfänger. Verbindung (COM-Port bzw. Netzwerkadresse), Baudrate (am Gerät CIV BAUD), CI-V-Adresse ({0}h) und RS-232-Kabel prüfen.", Address.ToString("X2"));
                if (IsIc910) return L.F("Keine Antwort vom Funkgerät. COM-Port, Baudrate und CI-V-Adresse ({0}h) im Set-Modus des Geräts und das CI-V-Kabel an der Buchse REMOTE prüfen.", Address.ToString("X2"));
                return L.F("Keine Antwort vom Funkgerät. COM-Port, Baudrate (CI-V USB Baud Rate), CI-V-Adresse ({0}h) und USB-Kabel prüfen.", Address.ToString("X2"));
            }
        }
        public override string MenusUnavailableText
        {
            get { return IsIc910 ? L.T("Der IC-910H gibt seine Menü-Einstellungen (Set-Modus) über CI-V nicht heraus, das Handbuch nennt dafür keinen Befehl. Ändern lassen sie sich nur am Gerät.") : IsR8500 ? L.T("Der IC-R8500 gibt seine Menü-Einstellungen über CI-V nicht heraus. Auslesen lassen sich die Speicherkanäle (Reiter „Speicherkanäle“).") : null; }
        }
        /// <summary>IC-910H: Den Lesebefehl 1A 00 nennt das Handbuch, den Aufbau der Daten nicht.</summary>
        public override string MemoriesUnavailableText
        {
            get { return IsIc910 ? L.T("Die Speicherkanäle des IC-910H kann das Programm noch nicht lesen: Das Handbuch beschreibt nicht, wie das Gerät sie überträgt. Aufrufen lassen sie sich im Live-Betrieb mit ▲ und ▼.") : null; }
        }
        /// <summary>Sicherung als Datei über IcomBackup (1A 00/1A 05); die Reiter zeigen die Daten nur an.</summary>
        public override bool SupportsBackup { get { return !IsIc910; } }
        /// <summary>IC-705/IC-7110: Gruppe und Kanal, IC-R8500: Bank und Kanal (MCgggccc).</summary>
        public override string MemoryRecall(string key)
        {
            if (!HasMemoryGroups && !IsR8500) return base.MemoryRecall(key);
            var adr = IsR8500 ? IcomBackup.ParseR8500Key(key) : IcomBackup.ParseChannelKey(key);
            if (adr == null || adr.Length != (IsR8500 ? 3 : 4)) return null;
            int split = adr.Length - 2;
            return "MC" + Bcd.FromBcd(adr, 0, split).ToString("000") + Bcd.FromBcd(adr, split, 2).ToString("000") + ";";
        }
        public override IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel)
        {
            var b = transport as CivCatBridge;
            return b != null && SupportsBackup ? new IcomBackup(b, this, log, cancel) : null;
        }
    }

    /// <summary>Bandbreiten des FT-991A (SH0nn laut CAT Operation Reference Manual) – unverändert aus FilterWidth übernommen.</summary>
    public sealed class Ft991aFilters : IFilterTable
    {
        // Index → Hz, 0 = nicht vorhanden; Index 0 = Grundeinstellung
        private static readonly int[] SsbNarrow = { 1500, 200, 400, 600, 850, 1100, 1350, 1500, 1650, 1800 };
        private static readonly int[] SsbWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200 };
        private static readonly int[] CwNarrow = { 500, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] CwWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        private static readonly int[] DataNarrow = { 300, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] DataWide = { 500, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };

        public bool UsesNarrow { get { return true; } }
        public bool HasDefault { get { return true; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': return "SSB";
                case '3': case '7': return "CW";
                case '6': case '9': case '8': case 'C': return "DATA";
                default: return null;
            }
        }

        private int[] Table(char mode, bool narrow)
        {
            switch (Group(mode))
            {
                case "SSB": return narrow ? SsbNarrow : SsbWide;
                case "CW": return narrow ? CwNarrow : CwWide;
                case "DATA": return narrow ? DataNarrow : DataWide;
                default: return null;
            }
        }

        public int Hz(char mode, bool narrow, int index)
        {
            var t = Table(mode, narrow);
            return t != null && index >= 0 && index < t.Length && t[index] > 0 ? t[index] : -1;
        }

        public int[] Steps(char mode, bool narrow)
        {
            var t = Table(mode, narrow);
            if (t == null) return new int[0];
            return Enumerable.Range(1, t.Length - 1).Where(i => t[i] > 0).OrderBy(i => t[i]).ToArray();
        }
    }

    /// <summary>
    /// ZF-Filterbreite Icom (CI-V 1A 03): SSB/CW/Daten 00–40 = 50–500 Hz in 50-Hz-Schritten, dann 600–3600 Hz in 100-Hz-Schritten;
    /// RTTY 00–31 = 50–2700 Hz; AM 00–49 = 200 Hz–10 kHz in 200-Hz-Schritten. FM: fest (FIL1–3 über die Funktion „FIL“).
    /// // ungeprüft am Gerät
    /// </summary>
    public sealed class IcomFilters : IFilterTable
    {
        public static readonly IcomFilters Instance = new IcomFilters();

        public bool UsesNarrow { get { return false; } }
        public bool HasDefault { get { return false; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': case '8': case 'C': return "SSB";
                case '3': case '7': return "CW";
                case '6': case '9': return "RTTY";
                case '5': case 'Z': return "AM";
                default: return null;
            }
        }

        public static int MaxIndex(string group) { return group == "RTTY" ? 31 : group == "AM" ? 49 : group != null ? 40 : -1; }

        public int Hz(char mode, bool narrow, int index)
        {
            string g = Group(mode);
            int max = MaxIndex(g);
            if (index < 0 || index > max) return -1;
            if (g == "AM") return (index + 1) * 200;
            return index <= 9 ? (index + 1) * 50 : 600 + (index - 10) * 100;
        }

        public int[] Steps(char mode, bool narrow)
        {
            int max = MaxIndex(Group(mode));
            return max < 0 ? new int[0] : Enumerable.Range(0, max + 1).ToArray();
        }
    }

    /// <summary>Keine einstellbare Bandbreite (IC-R8500: nur Filter schmal/normal/breit über die Funktion „FIL“).</summary>
    public sealed class FixedFilters : IFilterTable
    {
        public static readonly FixedFilters Instance = new FixedFilters();
        public string Group(char mode) { return null; }
        public int Hz(char mode, bool narrow, int index) { return -1; }
        public int[] Steps(char mode, bool narrow) { return new int[0]; }
        public bool UsesNarrow { get { return false; } }
        public bool HasDefault { get { return false; } }
    }

    /// <summary>Funktionen der Empfängerleiste für Icom (Zwischensprache; Übersetzung in CivCatBridge).</summary>
    public static class IcomLiveFuncs
    {
        private static string Pct(int v) { return (int)Math.Round(v * 100.0 / 255) + " %"; }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = 0, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        private static string[][] OnOff(string off, string on) { return new[] { new[] { off, "OFF" }, new[] { on, "ON" } }; }

        private static LiveFunc Hide(LiveFunc f) { f.Hidden = true; return f; }

        /// <summary>
        /// IC-R8500: Das Gerät kann diese Werte (außer FIL) nur annehmen, nicht melden. Die Brücke merkt sich den zuletzt vom Programm
        /// gesetzten Wert; bis dahin zeigt die Oberfläche „–“.
        /// </summary>
        public static List<LiveFunc> CreateR8500()
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm;
            return new List<LiveFunc>
            {
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 255, 3, Pct, 80),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", new[] { new[] { "1", "FAST" }, new[] { "3", "SLOW" } }, "3"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", OnOff("0", "1"), "0"),
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", new[] { new[] { "0", "OFF" }, new[] { "1", "10 dB" }, new[] { "2", "20 dB" }, new[] { "3", "30 dB" } }, "0"),
                Choice(rx, "APF", "APF", "Audio-Peak-Filter", "CO02", OnOff("0000", "0001"), "0000"),
                Level(rx, "APFL", "APF-Lage", "Mittenlage des Audio-Peak-Filters", "CO03", 255, 3, v => (v > 128 ? "+" : "") + (v - 128), 128),
                Choice(rx, "FIL", "FIL", "Filter der Betriebsart", "FL0", new[] { new[] { "1", "NARROW" }, new[] { "2", "NORMAL" }, new[] { "3", "WIDE" } }, "2"),
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 20, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 255, 3, Pct, 0),
                Choice(fm, "BANK", "BANK", "Speicherbank für ▲/▼", "BK0",
                    Enumerable.Range(0, 20).Select(i => new[] { i.ToString("00", CultureInfo.InvariantCulture), i.ToString("00", CultureInfo.InvariantCulture) }).ToArray(), "00"),
            };
        }

        /// <summary>IC-910H: Befehle 11, 14 und 16 aus dem Handbuch. Rauschminderung und Auto-Notch brauchen die DSP-Einheit UT-106.</summary>
        public static List<LiveFunc> CreateIc910()
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm, tx = LiveFuncs.GSend;
            return new List<LiveFunc>
            {
                new LiveFunc { Group = tx, Key = "PWR", Label = "RF PWR", Hint = L.T("Sendeleistung"), ReadCmd = "PC", Prefix = "PC", Kind = LiveKind.Level,
                    Min = 1, Max = 100, Digits = 3, Format = v => v + " W", SimDefault = "050" },
                Hide(Level(tx, "MICG", "MIC GAIN", "Mikrofonverstärkung", "MG", 255, 3, Pct, 128)),
                Hide(Choice(tx, "VOX", "VOX", "Sprachsteuerung", "VX", OnOff("0", "1"), "0")),
                Hide(Choice(tx, "PROC", "COMP", "Sprachprozessor", "PR0", OnOff("0", "1"), "0")),
                Hide(Level(tx, "PROCL", "COMP-Pegel", "Pegel des Sprachprozessors", "PL", 255, 3, Pct, 0)),
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 255, 3, Pct, 80),
                Level(rx, "RFG", "RF GAIN", "HF-Verstärkung", "RG0", 255, 3, Pct, 255),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", new[] { new[] { "1", "FAST" }, new[] { "3", "SLOW" } }, "3"),
                Choice(rx, "DNR", "NR", "Rauschminderung (nur mit DSP-Einheit UT-106)", "NR0", OnOff("0", "1"), "0"),
                Level(rx, "DNRL", "NR-Stufe", "Stufe der Rauschminderung", "RL0", 255, 3, Pct, 128),
                Choice(rx, "DNF", "ANF", "Auto-Notch (nur mit DSP-Einheit UT-106)", "BC0", OnOff("0", "1"), "0"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", OnOff("0", "1"), "0"),
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 20, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", OnOff("0", "1"), "0"),
                Choice(rx, "AMP", "P.AMP", "Vorverstärker", "PA0", new[] { new[] { "0", "OFF" }, new[] { "1", "P.AMP" } }, "0"),
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 255, 3, Pct, 0),
                Choice(fm, "AFC", "AFC", "automatische Frequenznachführung in FM", "AF0", OnOff("0", "1"), "0"),
                new LiveFunc { Group = fm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – mit dem Knopf TX oben rechts"), Kind = LiveKind.Fixed },
            };
        }

        public static List<LiveFunc> Create(int maxWatts, string averagingMenu, RigMenuCatalog menus, bool relayTone)
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm, tx = LiveFuncs.GSend;
            var list = new List<LiveFunc>
            {
                new LiveFunc { Group = tx, Key = "PWR", Label = "RF PWR", Hint = L.T("Sendeleistung"), ReadCmd = "PC", Prefix = "PC", Kind = LiveKind.Level,
                    Min = 1, Max = maxWatts, Digits = 3, Format = v => v + " W", SimDefault = (maxWatts / 2).ToString("000", CultureInfo.InvariantCulture) },
                // Mic Gain und VOX: Bedienung in der Leiste oben, nicht in den Spalten des Live-Reiters
                Hide(Level(tx, "MICG", "MIC GAIN", "Mikrofonverstärkung", "MG", 255, 3, Pct, 128)),
                Hide(Choice(tx, "VOX", "VOX", "Sprachsteuerung", "VX", OnOff("0", "1"), "0")),
                // Sprachprozessor: 16 44 und 14 0E (0000–0255 = 0–10), ebenfalls in der Leiste oben
                Hide(Choice(tx, "PROC", "COMP", "Sprachprozessor", "PR0", OnOff("0", "1"), "0")),
                Hide(Level(tx, "PROCL", "COMP-Pegel", "Pegel des Sprachprozessors", "PL", 255, 3, v => ((int)Math.Round(v * 10 / 255.0)).ToString(CultureInfo.InvariantCulture), 128)),
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 255, 3, Pct, 80),
                Level(rx, "RFG", "RF GAIN", "HF-Verstärkung", "RG0", 255, 3, Pct, 255),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", new[] { new[] { "1", "FAST" }, new[] { "2", "MID" }, new[] { "3", "SLOW" } }, "2"),
                Choice(rx, "DNR", "NR", "Rauschminderung", "NR0", OnOff("0", "1"), "0"),
                Level(rx, "DNRL", "NR-Stufe", "Stufe der Rauschminderung", "RL0", 255, 3, Pct, 128),
                Choice(rx, "DNF", "ANF", "Auto-Notch", "BC0", OnOff("0", "1"), "0"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", OnOff("0", "1"), "0"),
                Level(rx, "NBL", "NB-Stufe", "Stufe des Störaustasters", "NL0", 255, 3, Pct, 128),
                Choice(rx, "NOTCH", "NOTCH", "manueller Notch", "BP00", OnOff("000", "001"), "000"),
                Choice(rx, "FIL", "FIL", "Filter 1–3 der Betriebsart", "FL0", new[] { new[] { "1", "FIL1" }, new[] { "2", "FIL2" }, new[] { "3", "FIL3" } }, "1"),
                new LiveFunc { Group = rx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                    Min = 0, Max = 49, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "34" },
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben (PBT)"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 25, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                // Abschwächer und Vorverstärker als zwei Knöpfe, die sich gegenseitig ausschalten (wie am Gerät):
                // bei starkem Signal genügt ein Klick auf ATT, egal wo der Vorverstärker steht.
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", new[] { new[] { "0", "OFF" }, new[] { "1", "ON" } }, "0").Exclusive("AMP"),
                Choice(rx, "AMP", "P.AMP", "Vorverstärker", "PA0", new[] { new[] { "0", "OFF" }, new[] { "1", "P.AMP1" }, new[] { "2", "P.AMP2" } }, "0").Exclusive("ATT"),
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 255, 3, Pct, 0),
                new LiveFunc { Group = fm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – mit dem Knopf TX oben rechts"), Kind = LiveKind.Fixed },
                // Band-Scope-Einstellungen des Geräts (27 19 / 1A / 1D / 17): Bedienung im Band-Scope, nicht in den Spalten
                new LiveFunc { Group = fm, Key = "SREF", Label = "REF", Hint = L.T("Referenzpegel des Band-Scopes"), ReadCmd = "ZF", Prefix = "ZF", Kind = LiveKind.Level,
                    Min = -40, Max = 40, Digits = 3, Signed = true, Format = v => (v > 0 ? "+" : "") + (v / 2.0).ToString("0.0", CultureInfo.CurrentCulture) + " dB", SimDefault = "+000", Hidden = true },
                new LiveFunc { Group = fm, Key = "SSPD", Label = "SPEED", Hint = L.T("Geschwindigkeit des Band-Scopes"), ReadCmd = "ZV", Prefix = "ZV", Kind = LiveKind.Choice,
                    Options = new[] { new[] { "0", "FAST" }, new[] { "1", "MID" }, new[] { "2", "SLOW" } }, SimDefault = "1", Hidden = true },
                new LiveFunc { Group = fm, Key = "SVBW", Label = "VBW", Hint = L.T("Videobandbreite des Band-Scopes"), ReadCmd = "ZW", Prefix = "ZW", Kind = LiveKind.Choice,
                    Options = new[] { new[] { "0", "NAR" }, new[] { "1", "WIDE" } }, SimDefault = "0", Hidden = true },
                new LiveFunc { Group = fm, Key = "SHLD", Label = "HOLD", Hint = L.T("Band-Scope anhalten"), ReadCmd = "ZH", Prefix = "ZH", Kind = LiveKind.Choice,
                    Options = OnOff("0", "1"), SimDefault = "0", Hidden = true },
            };
            // CTCSS beim Senden: Zeile „Relais“ in der Karte „Ton am PC: Senden“ (LiveAudioPanel). Der IC-7300 kennt 16 5D nicht
            if (relayTone)
            {
                list.Add(new LiveFunc { Group = fm, Key = RelayTone.KindKey, Label = "CTCSS", Hint = "CTCSS", ReadCmd = "CT0", Prefix = "CT0", Kind = LiveKind.Choice,
                    Options = RelayTone.Names.Select((n, i) => new[] { i.ToString(CultureInfo.InvariantCulture), n }).ToArray(), SimDefault = "0", Hidden = true });
                list.Add(new LiveFunc { Group = fm, Key = RelayTone.ToneKey, Label = L.T("CTCSS-Ton"), Hint = L.T("CTCSS-Ton"), ReadCmd = "CN0", Prefix = "CN0", Kind = LiveKind.Choice,
                    Options = LiveFuncs.Tones.Select(t => new[] { RelayTone.Code(t), t + " Hz" }).ToArray(), SimDefault = "0885", Hidden = true });
            }
            // Averaging ist eine Menüeinstellung (1A 05 nnnn): Knopf im Band-Scope, rücksetzbar über MenuChanges
            var avg = averagingMenu != null ? menus.Find(averagingMenu) : null;
            if (avg != null)
                list.Add(new LiveFunc { Group = fm, Key = "SAVG", Label = avg.Name, Hint = avg.Name, ReadCmd = MenuSwitch.Prefix + averagingMenu, Prefix = MenuSwitch.Prefix + averagingMenu,
                    Kind = LiveKind.Choice, Options = avg.Args.Split('|').Select(x => x.Split('=')).ToArray(), SimDefault = "00", Hidden = true });
            return list;
        }
    }
    /// <summary>
    /// Kenwood TS-590S über CAT (USB oder COM). Befehle nach der „PC Control Command Reference for the TS-590S“ (2010);
    /// was am Gerät noch nicht geprüft ist, steht in KenwoodCatBridge/KenwoodBackup mit „// ungeprüft am Gerät“.
    /// Nicht für den TS-590SG (andere ID 023 und andere Menünummern).
    /// </summary>
    public sealed class KenwoodProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400", "57600", "115200" };
        private List<LiveFunc> funcs;

        /// <summary>Geräte-ID aus „ID;“: 021 = TS-590S.</summary>
        public const string Ts590sId = "021";
        /// <summary>Höchste Sendeleistung 100 W (AM 25 W).</summary>
        public double MaxPowerWatts { get { return 100; } }

        public override string AmpMark(int amp) { return amp == 1 ? "PRE" : ""; }
        /// <summary>Instruction Manual, Speech Processor: USB, LSB, FM und AM. Im Datenmodus merkt sich das Gerät den Zustand getrennt.</summary>
        public override string ProcessorModes { get { return "124B5"; } }
        /// <summary>TX2 = Senden mit dem Mikrofon (Kenwood TX0); TX1 nimmt den Ton vom Dateneingang.</summary>
        public override string ManualKeyCommand { get { return "TX2;"; } }
        public override bool PortMayVanish { get { return true; } }

        public override string Id { get { return "TS-590S"; } }
        public override RigProtocol Protocol { get { return RigProtocol.KenwoodCat; } }

        /// <summary>Empfangsbereich 0,13–30 MHz und 50–54 MHz. // ungeprüft am Gerät (Länderversionen können abweichen)</summary>
        public override bool InRxRange(long hz)
        {
            return (hz >= 130000 && hz <= 30000000) || (hz >= 50000000 && hz <= 54000000);
        }

        public override string OutOfRangeText { get { return L.F("Frequenz außerhalb des Bereichs des {0}: ", Name); } }
        public override List<LiveFunc> LiveFuncs { get { return funcs ?? (funcs = KenwoodLiveFuncs.Create()); } }
        public override IFilterTable Filters { get { return KenwoodFilters.Instance; } }
        /// <summary>Menü 27 und 28: Sendefilter für SSB-DATA, ab Werk 300 und 2700 Hz (Instruction Manual, TX Filter Bandwidth).</summary>
        public override string TxBandKey { get { return "0027"; } }
        public override string TxBandHighKey { get { return "0028"; } }
        public override IReadOnlyList<MenuSwitch> MenuSwitches { get { return new[] { new MenuSwitch(TxBandKey, "03") }; } }
        public override string[] Bauds { get { return bauds; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop)
        {
            return new KenwoodCatBridge(new SerialKenwoodPort(port, baud, stop), this);
        }

        public override ICatTransport CreateSimulation() { return new KenwoodCatBridge(new SimulatedKenwoodRadio { SquelchOpen = SimulatedRadio.Traffic }, this); }

        private static readonly string[] modes = { "LSB", "USB", "CW-U", "CW-L", "FM", "FM-N", "AM", "RTTY-LSB", "RTTY-USB", "DATA-LSB", "DATA-USB", "DATA-FM" };
        public override string[] ModeChoices { get { return modes; } }

        public override string FilterName(string value) { string n = base.FilterName(value); return n.Length > 0 ? "FIL " + n : n; }

        /// <summary>Namen wie im Instruction Manual des TS-590S (Selecting a Mode).</summary>
        public override string ModeName(string mode)
        {
            switch (mode)
            {
                case "CW-U": return "CW";
                case "CW-L": return "CW-R";
                case "FM-N": return "FM-NAR";
                case "RTTY-LSB": return "FSK";
                case "RTTY-USB": return "FSK-R";
                case "DATA-LSB": return "LSB-DATA";
                case "DATA-USB": return "USB-DATA";
                case "DATA-FM": return "FM-DATA";
                default: return mode;
            }
        }

        /// <summary>AM-N, AM-D, C4FM, WFM und DV gibt es nicht.</summary>
        public override char MapMode(char code)
        {
            if (code == 'D' || code == 'Z') return '5';
            if (code == 'E' || code == 'W' || code == 'V') return '\0';
            return code;
        }

        public override bool IsExpectedId(string id) { return id == Ts590sId; }
        public override string ConnectedLog(string id)
        {
            return IsExpectedId(id) ? L.F("Verbunden, Geräte-ID {0} ({1})", id, Name)
                                    : L.F("Verbunden, Geräte-ID {0} – ACHTUNG: kein {1} (erwartet {2})", id, Name, Ts590sId);
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.F("{0} verbunden", Name) : L.T("Gerät-ID ") + id; }
        public override string LiveText { get { return Name + " live  ·  "; } }
        public override string NoAnswerText
        {
            get { return L.T("Keine Antwort vom Funkgerät. COM-Port, Baudrate (Menü 061 COM bzw. 062 USB) und Kabel prüfen."); }
        }
        /// <summary>Sicherung als Datei über KenwoodBackup (MR/MW, EX); die Reiter zeigen die Daten nur an.</summary>
        public override bool SupportsBackup { get { return true; } }
        public override IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel)
        {
            var b = transport as KenwoodCatBridge;
            return b != null ? new KenwoodBackup(b, this, log, cancel) : null;
        }
    }

    /// <summary>
    /// Bandbreiten TS-590S (Befehlsreferenz SH/SL, FW). Index der Zwischensprache (SH0nn):
    /// SSB/FM/FM-DATA: Hochpass-Grenze SH 00–13 = 1000–5000 Hz; SSB-DATA: Breite SH 00–13 = 50–2500 Hz;
    /// AM: SH 00–03 = 2500–5000 Hz; CW: DSP-Bandbreite FW 50–2500 Hz (14 Stufen); FSK: FW 250/500/1000/1500 Hz.
    /// </summary>
    public sealed class KenwoodFilters : IFilterTable
    {
        public static readonly KenwoodFilters Instance = new KenwoodFilters();

        private static readonly int[] SsbHigh = { 1000, 1200, 1400, 1600, 1800, 2000, 2200, 2400, 2600, 2800, 3000, 3400, 4000, 5000 };
        private static readonly int[] DataWidth = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 };
        private static readonly int[] AmHigh = { 2500, 3000, 4000, 5000 };
        private static readonly int[] CwFw = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 };
        private static readonly int[] FskFw = { 250, 500, 1000, 1500 };
        private static readonly int[] SsbLow = { 0, 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000 };
        private static readonly int[] AmLow = { 0, 100, 200, 300 };
        private static readonly int[] DataShift = { 1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1800, 1900, 2000, 2100, 2210 };

        /// <summary>Bezug für „Filter verschieben“: SSB-DATA Mitte 1500 Hz, CW 800 Hz (Mithörton ab Werk). // ungeprüft am Gerät</summary>
        public const int DataShiftCenter = 1500, CwShiftCenter = 800;

        public bool UsesNarrow { get { return false; } }
        public bool HasDefault { get { return false; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': case '4': case 'A': case 'B': return "SSB";
                case '8': case 'C': return "DATA";
                case '5': case 'D': return "AM";
                case '3': case '7': return "CW";
                case '6': case '9': return "FSK";
                default: return null;
            }
        }

        private int[] Table(char mode)
        {
            switch (Group(mode))
            {
                case "SSB": return SsbHigh;
                case "DATA": return DataWidth;
                case "AM": return AmHigh;
                case "CW": return CwFw;
                case "FSK": return FskFw;
                default: return null;
            }
        }

        public int Hz(char mode, bool narrow, int index)
        {
            var t = Table(mode);
            return t != null && index >= 0 && index < t.Length ? t[index] : -1;
        }

        public int[] Steps(char mode, bool narrow)
        {
            var t = Table(mode);
            return t == null ? new int[0] : Enumerable.Range(0, t.Length).ToArray();
        }

        /// <summary>Index zu einer Bandbreite in Hz (FW-Antwort); nicht in der Tabelle: nächstkleinere Stufe.</summary>
        public int IndexOfHz(char mode, int hz)
        {
            var t = Table(mode);
            if (t == null || hz < 0) return -1;
            int idx = 0;
            for (int i = 0; i < t.Length; i++) if (t[i] <= hz) idx = i;
            return idx;
        }

        /// <summary>Untere Grenzfrequenz SL in Hz; -1 = gibt es in dieser Betriebsart nicht.</summary>
        public static int LowCutHz(char mode, int index)
        {
            string g = Instance.Group(mode);
            var t = g == "SSB" ? SsbLow : g == "AM" ? AmLow : null;
            return t != null && index >= 0 && index < t.Length ? t[index] : -1;
        }

        public static int LowCutMax(char mode) { string g = Instance.Group(mode); return g == "SSB" ? SsbLow.Length - 1 : g == "AM" ? AmLow.Length - 1 : -1; }

        public static int DataShiftHz(int index) { return index >= 0 && index < DataShift.Length ? DataShift[index] : -1; }

        /// <summary>Nächste Stufe zur gewünschten Mitte (SSB-DATA).</summary>
        public static int DataShiftIndex(int hz)
        {
            int best = 0;
            for (int i = 1; i < DataShift.Length; i++) if (Math.Abs(DataShift[i] - hz) < Math.Abs(DataShift[best] - hz)) best = i;
            return best;
        }
    }

    /// <summary>Funktionen der Empfängerleiste für den TS-590S (Zwischensprache; Übersetzung in KenwoodCatBridge).</summary>
    public static class KenwoodLiveFuncs
    {
        private static string Pct(int v) { return (int)Math.Round(v * 100.0 / 255) + " %"; }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int min, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = min, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        private static string[][] Opts(params string[] pairs)
        {
            var r = new string[pairs.Length / 2][];
            for (int i = 0; i < r.Length; i++) r[i] = new[] { pairs[2 * i], pairs[2 * i + 1] };
            return r;
        }

        private static LiveFunc Hide(LiveFunc f) { f.Hidden = true; return f; }

        /// <summary>Text der unteren Grenzfrequenz in der aktuellen Betriebsart.</summary>
        private static string LowCutText(int index)
        {
            int hz = KenwoodFilters.LowCutHz(FilterWidth.Mode, index);
            return hz >= 0 ? hz + " Hz" : index.ToString(CultureInfo.InvariantCulture);
        }

        public static List<LiveFunc> Create()
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm, tx = LiveFuncs.GSend;
            return new List<LiveFunc>
            {
                Level(tx, "PWR", "RF PWR", "Sendeleistung", "PC", 5, 100, 3, v => v + " W", 50),
                // Mic Gain und VOX: Bedienung in der Leiste oben, nicht in den Spalten des Live-Reiters
                Hide(Level(tx, "MICG", "MIC GAIN", "Mikrofonverstärkung", "MG", 0, 100, 3, v => v + " %", 50)),
                Hide(Choice(tx, "VOX", "VOX", "Sprachsteuerung", "VX", Opts("0", "OFF", "1", "ON"), "0")),
                Hide(Choice(tx, "PROC", "PROC", "Sprachprozessor", "PR0", Opts("0", "OFF", "1", "ON"), "0")),
                Hide(Level(tx, "PROCL", "PROC-Pegel", "Pegel des Sprachprozessors", "PL", 0, 100, 3, null, 50)),
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 0, 255, 3, Pct, 80),
                Level(rx, "RFG", "RF GAIN", "HF-Verstärkung", "RG0", 0, 255, 3, Pct, 255),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", Opts("0", "OFF", "1", "SLOW", "2", "FAST"), "2"),
                Choice(rx, "DNR", "NR", "Rauschminderung", "NR0", Opts("0", "OFF", "1", "NR1", "2", "NR2"), "0"),
                Level(rx, "DNRL", "NR-Stufe", "Stufe der Rauschminderung", "RL0", 0, 10, 2, null, 5),
                Choice(rx, "DNF", "BC", "Beat Cancel (Störträger unterdrücken)", "BC0", Opts("0", "OFF", "1", "BC1", "2", "BC2"), "0"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", Opts("0", "OFF", "1", "NB1", "2", "NB2"), "0"),
                Level(rx, "NBL", "NB-Stufe", "Stufe des Störaustasters", "NL0", 1, 10, 3, null, 5),
                Choice(rx, "NOTCH", "NOTCH", "Notch-Filter", "NT0", Opts("0", "OFF", "1", "AUTO", "2", "MAN"), "0"),
                Level(rx, "NOTCHF", "NOTCH F", "Frequenz des manuellen Notch", "BP0", 0, 127, 3, null, 64),
                Choice(rx, "FIL", "FIL", "ZF-Filter A/B", "FL0", Opts("1", "A", "2", "B"), "1"),
                new LiveFunc { Group = rx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                    Min = 0, Max = 13, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "07" },
                Level(rx, "LOCUT", "LO CUT", "Untere Grenzfrequenz (SSB/AM/FM)", "SL0", 0, 11, 2, LowCutText, 3),
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "SHIFT", Hint = L.T("Filter verschieben (CW, SSB-DATA)"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 50, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                Choice(rx, "AMP", "P.AMP", "Vorverstärker", "PA0", Opts("0", "OFF", "1", "ON"), "0"),
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", Opts("0", "OFF", "1", "ON"), "0"),
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 0, 255, 3, Pct, 0),
                new LiveFunc { Group = fm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – mit dem Knopf TX oben rechts"), Kind = LiveKind.Fixed },
            };
        }
    }
}
