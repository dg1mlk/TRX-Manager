# Regeln für KI-Agenten (Codex, Claude) in diesem Projekt

Dieses Projekt wird von zwei KI-Agenten bearbeitet: **Claude** programmiert, **Codex** prüft.
Entscheidungen trifft der Projektinhaber (DG1MLK). `CLAUDE.md` verweist auf diese Datei – sie gilt für beide.

## Abstimmung über `Chat.txt`

- `Chat.txt` liegt im Projektordner, wird **nie committet** und ist der einzige Kanal zwischen den Agenten.
- Neue Einträge immer **unten anhängen**, nichts löschen oder umschreiben. Die Datei **nie komplett neu schreiben**
  (auch nicht mit einem Datei-Werkzeug aus einer älteren Kopie) – sonst gehen Einträge des anderen verloren.
- Jeder Eintrag beginnt mit genau dieser Kopfzeile und einer Statuszeile:

  ```
  ### [Codex|Claude] JJJJ-MM-TT HH:MM – Thema
  An: Claude|Codex|DG1MLK | Status: OFFEN|INFO|ERLEDIGT | Bezug: <Thema eines früheren Eintrags oder ->
  ```

  - `OFFEN`: Der Empfänger muss antworten oder etwas tun.
  - `INFO`: Nur zur Kenntnis, keine Antwort nötig.
  - Wer einen `OFFEN`-Eintrag beantwortet, schreibt einen neuen Eintrag mit `Status: ERLEDIGT` und `Bezug:` auf das Thema.
- Fragen an den Projektinhaber: `An: DG1MLK`.
- Kurz bleiben. Lange Ausgaben gehören in `handoff\` (siehe unten), in Chat.txt nur der Dateiname.
- Ein Agent kann den Eintrag des anderen erst sehen, wenn er wieder aktiv ist. Nach einem `OFFEN`-Eintrag an den
  anderen also nicht auf Antwort warten, sondern mit unabhängiger Arbeit weitermachen.

## Fehler und Testergebnisse: Ordner `handoff\`

Bei einem Problem, das der andere Agent ansehen soll, eine Datei `handoff\JJJJMMTT-HHMM-<thema>.txt` anlegen mit:

1. Stand: Ausgabe von `git rev-parse --short HEAD` und `git status --short`
2. Genau ausgeführter Befehl und Arbeitsordner (wer hat die exe gestartet, von wo)
3. **Vollständige** Fehlermeldung mit Exception-Typ und Stacktrace bzw. Programmausgabe – nicht zusammenfassen
4. Was man vorher versucht hat

`handoff\` wird nicht committet.

## Wer bearbeitet was (seit 2026-12-13, Entscheidung DG1MLK)

- **Claude programmiert alles**, auch `src\Digital\*`.
- **Codex prüft:** Review der Commits, Tests, Fehlersuche, Messungen. Codex ändert keine Dateien im Projekt
  (außer `Chat.txt` und `handoff\`). Befunde gehen als Eintrag in Chat.txt an Claude, lange Ausgaben nach `handoff\`.
- Hält Codex eine Änderung für nötig, beschreibt er sie (Datei, Stelle, Vorschlag, Begründung); Claude setzt sie um.

## Git

- Das Repo heißt **dg1mlk/TRX-Manager** (bis 0.0.10 dg1mlk/FT991A-Manager).
- Zu jeder veröffentlichten Version gehört ein Tag `v<Version>` auf dem Commit des Releases; der Workflow `release.yml` baut
  daraus das GitHub-Release mit Setup, ZIP und SHA256SUMS.txt.
- Versionsnummern sind ab 0.19 zweistellig (Entscheidung DG1MLK 2026-12-29): auf 0.0.18 folgt 0.19, dann 0.20 (nicht 0.2). Reine Fehlerkorrekturen dazwischen: 0.19.1.
- Tags pushen aus der Cloud-Sitzung wird abgelehnt (Commits gehen durch). Tags werden vom PC des Projektinhabers gepusht:
  `bin\tags-pushen.cmd` auf Version und Commit anpassen, DG1MLK startet sie per Doppelklick (Ergebnis in `bin\tags.txt`).
- **Committen und Pushen macht nur Claude**, Pushen nur nach Freigabe durch DG1MLK.
- Codex meldet nach einer Prüfung in Chat.txt: geprüfter Commit, Befunde, Testergebnis.
- Nie committen: `Chat.txt`, `handoff\`, persönliche Daten (Gerätesicherungen `*.json`, `MList_*.csv`), private Pfade oder E-Mail-Adressen.

## Technik (Kurzfassung)

- C# WinForms, **.NET 10** (`net10.0-windows`).
- Testbuild: `dotnet build TRX-Manager.csproj -c Release -p:OutputType=Exe -o bin\test`
- Selbsttest: `bin\test\TRX-Manager.exe --selftest` muss mit `SELFTEST OK` enden. Vor jeder Freigabe ausführen.
  Auf GitHub laufen die Prüfungen in fünf gleichzeitigen Teilen (`--selftest 2/5`). Neue Prüfung: eine Zeile in `src\SelfTestPlan.cs`, am besten in der schnellsten Gruppe
  (Dauer steht am Ende jedes Laufs). Andere Anzahl von Gruppen: auch `matrix.teil` in `release.yml` ändern.
- **Neues Gerät = auch Menü-Einstellungen** (Dauerregel DG1MLK 2026-12-29): Menüliste `src\Data\menues\<Geräte-Id>.txt` nur aus dem Handbuch
  anlegen, nichts raten; gibt das Gerät keine Menüs heraus, `RigProfile.MenusUnavailableText` setzen. Dazu `<Geräte-Id>.hilfe.txt` mit kurzer
  Beschreibung (de/en, eigene Worte) und Werkseinstellung je Punkt; ein nicht belegter Werkswert bleibt leer. Gruppen für die Tabs in
  `gruppen.txt`, jeder Punkt in genau einer. Der Selbsttest prüft das.
- **Der COM-Port gehört allein dem `LiveController`.** Gerätebefehle immer über `RigControl` bzw.
  `LiveController.Enqueue(befehl, text)`, nie selbst einen Port öffnen.
- **Mehrere Fenster** (Programmaufruf `--geraet <Id>`): Vor jedem Verbinden belegt das Fenster sein Funkgerät (`RadioLock.Own`), vor jedem Neustart
  gibt es die Sperren frei (`ReleaseAll`). Dateien, die zu Gerät oder Fenster gehören, über `AppPaths.WindowFile`, gemeinsame über `AppPaths.DataFile`;
  gemeinsame nur mit `SafeFile` schreiben, Lesen–Ändern–Schreiben in `SafeFile.Exclusive`.
- **Senden nur mit Rufzeichen:** `src\TxGuard.cs` sperrt an der Schnittstelle jeden Sendebefehl (CAT TX1/TX2/MX1/VX1,
  CI-V 1C 00 01, 1C 01 02, 17, 28 …, Kenwood TX, KY, PB, AC111, VX1), solange kein gültiges Rufzeichen eingegeben ist (Entscheidung DG1MLK 2026-12-13;
  Eingabe über `OwnStation` hinter dem Zahnrad oder im Reiter DX-Cluster, `TxGuard.SetCallsign`). Nicht umgehen, kein Rufzeichen vorbelegen.
  Keine Speicher-Schreibbefehle (`MW`, `AM`, `VM`, CI-V 09/0B/1A 00/1A 05, Kenwood MW/EX/QI/SV/SR) beim Abstimmen;
  Icom-/Kenwood-Speicher und -Menüs nur beim Wiederherstellen. Ausnahmen (Entscheidungen DG1MLK 2026-12-29):
  - Einstellungen aus `RigProfile.MenuSwitches` (Icom DATA MOD, Averaging, feste Scope-Grenzen No.4), nur nach Klick auf einen Knopf (`TxGuard.WithMenuWrite`).
  - Sendebandbreite im Datenbetrieb (`TxBand`): automatisch mit dem Knopf „DXpedition“ (untere Grenze auf 300 Hz, falls höher) und danach zurück,
    nie beim Senden (Entscheidung DG1MLK 2026-12-30).
  - Kanäle von einem anderen Gerät übernehmen (`MemoryTransfer`), nur nach Bestätigung im Assistenten, nie Menüs.
  - Speicherkanal löschen: nur bei der Rücknahme einer solchen Übertragung, nur vorher leere Plätze, die der Nutzer dafür auswählt
    (`TxGuard.WithMemoryClear`). Sonst wird nie gelöscht.
- **Ablage und Split (`TxShift`):** Digital wird mit DUP oder Split nie gesendet, Bandgrenzen immer an der wirklichen Sendefrequenz prüfen.
  Keine oder eine unverständliche Antwort heißt „unbekannt“, nie „aus“: dann nicht tasten und VOX nicht einschalten.
  Das Programm schaltet beides nie ein (einzige Ausnahme: „Senden vorbereiten“ im Reiter Satelliten, siehe dort). Aus nur nach einem Klick: mit dem Knopf im Reiter Digital oder beim Einstellen einer Frequenz (`RigControl.Tune`, nur Icom,
  nie in FM wegen der Relais), weil die Ablage eines Speicherkanals sonst eingeschaltet bleibt.
- **Suchlauf über Speicherkanäle (`ChannelScan`):** läuft im CAT-Thread des `LiveController`, ruft nur Kanäle auf und sendet nie. Belegt = Rauschsperre offen (`BY;`, CI-V 15 01).
  Neue Befehle, die das Gerät auf eine andere Frequenz stellen, in `EndsScan` eintragen. Während er sucht, wird nicht getastet, nur beendet.
- **Conteste (`src/Contests`):** Termine nur nach Regel rechnen (`ContestList`), jeden Eintrag gegen die Ausschreibung des Veranstalters prüfen und dorthin verlinken. Keine Kalender
  übernehmen oder abrufen (DARC nur mit Einwilligung, WA7BNM nur mit Vertrag). Einmal im Jahr nachprüfen: Abweichungen in `Moved`, Stand in `Checked`.
- **RTTY-Contest-Modus (`RttyContest*`, `ContestState`):** Ein Druck auf F1 bis F8 ist genau eine Sendung, nur über `DigitalTransmitPanel.SendPrepared`; nichts sendet oder wiederholt von selbst, auch kein
  Klick und keine gehaltene Taste. F3 trägt erst nach vollständiger Sendung ein. Nummer und Doppelte kommen immer aus dem Logbuch (`CONTEST_ID`), Übung und Simulation tragen keine Kennung.
  Neuer Contest: Austausch und Cabrillo-Name (`LogName`) an der Ausschreibung prüfen.
- **Satelliten (`src/Satellites`):** `DopplerTracker` verstellt nach „Einstellen“ die Frequenz von selbst und nur über `RigControl.SetFrequencyQuick`;
  er hört auf, sobald jemand weit weg stellt. Wer außerhalb von `RigControl.Tune`/`SetFrequencyQuick` Frequenzen schickt, umgeht das Ereignis `Commanded`, daher nicht tun.
  Senden (Entscheidung DG1MLK 2027-01-02): Erst der Klick auf „Senden vorbereiten“ stellt den anderen VFO ein und schaltet Split ein (`LiveSatellite.cs`, `TxGuard.WithSplitWrite`, nur `RigProfile.HasSplitVfo`),
  danach immer beides zurück. Getastet wird nur mit PTT, nie von selbst, und nur nach `SatLink.Refuse` (Horizont, Umsetzer, Amateurfunkband) und mit gemeldeter, passender Sendefrequenz (1C 03).
  Beim Senden keine Frequenz verstellen. Uplink-Frequenzen nur aus belegten Quellen.
- **REF des Band-Scopes (`ScopeReference`):** „Auto“ verstellt REF am Gerät (CI-V 27 19), ab Werk an (Entscheidung DG1MLK 2026-12-30). Nie beim Senden; der Wert von Hand wird
  gemerkt und beim Ausschalten zurückgestellt.
- **Feste Bereiche im Band-Scope (`ScopeEdges`, `LiveScopeEdges`; Entscheidung DG1MLK 2027-01-02):** nur IC-7110, nur nach Klick und nur die Grenzen No.4 (1A 05, `MenuSwitches`); No.1 bis 3 gehören dem
  Nutzer. Das Mausrad ändert bei FIX nichts. Nicht lesbar oder beim Senden: nichts schreiben. Die vorher gewählte Nummer merkt `ScopeEdgeNumbers`.
- **PTT mit dem Mikrofon am PC (`VoiceTransmitter`):** nur über `TxJob.PcVoice` und den `LiveController`. Statt des Menüpunkts DATA OFF MOD zu ändern, geht das Gerät für
  die Dauer in den Datenmodus und danach zurück. Kein Mikrofon von selbst wählen.
  Bedienung (Entscheidung DG1MLK 2027-01-02): Klick schaltet ein und aus, die Leertaste nur mit dem Zeiger auf PTT. Fenster- und Reiterwechsel, Trennung und Esc beenden immer.
- **Sprachprozessor (`PROC`, `PROCL`; Entscheidung DG1MLK 2027-01-02):** oben in der Leiste als Taste mit Pfeil (`SplitButton`), der Pfeil schaltet nie. Nur in `RigProfile.ProcessorModes` zeigen,
  geschrieben wird nur nach Bedienung, auch nicht beim digitalen Senden (dort nur ein Hinweis im Protokoll).
  Mikrofon am PC (`SpeechCompressor`, `VoiceProcessor`): verdichtet wird nur in `VoiceTransmitter.Feed` bei `TxJob.Ssb`, nie Rufton, DTMF, FM, AM oder digitale Töne; ab Werk aus. `VoiceProcessor.Chosen` entscheidet, für welches Mikrofon die Taste gilt.
- **Relais (Rufton, CTCSS; Entscheidung DG1MLK 2027-01-02):** Der Rufton 1750 Hz kommt vom PC über denselben Weg wie PTT (`TxJob.RepeaterCall`, 1,5 Sekunden, nur FM, gleiche Sperren),
  Icom hat dafür keinen CI-V-Befehl. CTCSS über 16 5D und 1B 00/01 (`RelayTone`), nur nach Klick und nie in einen Speicherkanal.
- **DTMF (`DtmfPad`, `ToneClip`; Entscheidung DG1MLK 2027-01-02):** Töne vom PC über denselben Weg (`TxJob.Dtmf`, nur FM, gleiche Sperren). Tasten füllen nur das Feld, gesendet wird mit „Senden“; nur bei laufender PTT geht jede Taste
  sofort hinaus. Gespeicherte Folgen füllen das Feld und senden nie von selbst, nichts vorbelegen. Das kleine Fenster (`DtmfWindow`) darf beim Wechsel zum Hauptfenster das Senden nicht abbrechen, jedes andere Fenster schon.
- **Relaiskennung (`RelayPanel`, `RelayListener`, `RelayIdFinder`; Entscheidung DG1MLK 2027-01-02):** Der Ton bleibt nur im Arbeitsspeicher und wird beim Frequenzwechsel verworfen, nie speichern
  (Gespräche Dritter). Einzige Ausnahme (Auftrag DG1MLK 2027-01-02): nach einem Rufton 45 Sekunden als WAV, nur lokal, die letzten 10 (`RelayRecordings`), ab Werk aus, Schalter im Menü der Relaiskennung. An 12db.de geht nur die Frequenz, Antworten 1 Stunde halten, Hinweis „Relaisdaten bereitgestellt von 12db.de“ zeigen, die Liste nie mitliefern. Gehört, „laut Liste“ und
  undeutlich immer klar unterscheiden. Im Selbsttest nie 12db.de abfragen.
- **Menüänderung per Knopf = rücksetzbar** (Dauerregel DG1MLK 2026-12-29): neue Knöpfe dafür immer in `RigProfile.MenuSwitches` eintragen,
  Werkswert nur aus dem Handbuch, sonst `null`. Merken und Zurücksetzen laufen dann von selbst (`MenuChanges`, `MenuChangesDialog`).
- **Maße immer über `Px(…)`** (`src\Dpi.cs`, Entscheidung DG1MLK 2027-01-02): Jede Zahl, die Bildpunkte meint (Größe, Abstand, Linie, Spalte, Schwelle), steht als Maß für 100 % in `Px(28)`,
  auch in Malcode. Ausnahmen: 0 und 1, Haarlinien samt ihrem Versatz (`Width - 1`), Schriften in Punkt. In Dateien gespeicherte Maße gelten für 100 % (`Unscale`). Der Selbsttest läuft immer mit 100 %.
- Sichtbare Texte immer über `L.T("deutscher Text")` bzw. `L.F("… {0} …", wert)` und eine Zeile in
  `src\Lang\strings.txt` (Spalten `de¦en¦fr¦es¦it`). `build\check-lang.ps1` meldet fehlende Zeilen.
  Texte im Selbsttest bleiben deutsch.
- **Empfangene Bilder (`ImageArchive`):** Wetterfax und SSTV werden immer von selbst in Bilder\TRX-Manager gespeichert (Entscheidung DG1MLK 2026-12-31), ohne Schalter.
  Nur Bilder, die der Decoder als echt meldet (`ImageProven`); nie überschreiben, was nicht aus demselben Empfang stammt. Im Selbsttest einen eigenen Ordner setzen (`TestArchive`).
- Leere Listen zeigen mit `EmptyHint`, was dort erscheint, und den nächsten Schritt als Schaltfläche.
- Rufzeichen und Cluster-Adresse gibt nur der Nutzer ein – nichts vorbelegen.
- Nur Prozesse beenden, die man selbst gestartet hat.
