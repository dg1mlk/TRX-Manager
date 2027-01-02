# Änderungen

Format nach [Keep a Changelog](https://keepachangelog.com/de/1.1.0/). Versionen: 0.0.01 … 0.0.06, danach 0.0.7, 0.0.8, … bis 0.0.18, ab dann zweistellig: 0.19, 0.20, …

## [0.27] – 2027-01-02

### Hinweis
- Alle Neuerungen dieser Version sind nur mit simulierten Geräten und erzeugten Signalen geprüft, noch nicht am Funkgerät. Das gilt für den RTTY-Contest-Modus, die Schaltfläche „Text“ und den Sprachprozessor. Bitte zuerst mit kleiner Leistung oder an einer Kunstantenne senden.
- Im Contest-Modus senden F1 bis F8 sofort, ohne Rückfrage. Esc hält an. Außerhalb davon bleibt F1 die Hilfe.
- Die Cabrillo-Datei vor dem Hochladen durchsehen: Beim DARC RTTY-Kurzcontest ist der Name des Contests in der Datei nicht belegt, beim CQ WW RTTY das „DX“ hinter der Zone. Beim WAE RTTY fehlen die QTC.
- Noch offen aus 0.26: Am IC-7110 öffnete ein Relais mit Ablage (DUP−) beim Rufton 1750 Hz nicht. Die Ursache ist nicht geklärt.

### Neu
- Sprachprozessor auch für das Mikrofon am PC (IC-7110 und IC-705 über WLAN, nur SSB, ab Werk aus): Ist im Live-Reiter ein Mikrofon am PC gewählt, heißt die Taste „COMP PC“, und bei PTT verdichtet das Programm. Leise Silben werden angehoben, das Grundrauschen in Sprechpausen nicht. In Messungen mit Testsprache stieg die mittlere Leistung auf Stufe 10 bei gleicher Spitze um etwa 5 bis 6 dB. Der Pfeil zeigt dann beide Regler, für das Mikrofon am PC und für das am Gerät. Rufton, DTMF, FM, AM und alle digitalen Betriebsarten bleiben unverändert. Noch nicht am Funkgerät geprüft.
- Sprachprozessor: In SSB steht in der Leiste oben neben MIC GAIN die Taste „COMP“ (IC-7110, IC-705, IC-7300, IC-910H) oder „PROC“ (FT-991A, TS-590S). Links auf der Taste schaltet ein und aus, der Pfeil rechts öffnet den Regler für den Pegel. Im Datenmodus schalten IC-7110, IC-705 und IC-7300 ihn laut Handbuch selbst ab: FT8 und die anderen digitalen Betriebsarten bleiben unverzerrt, er wirkt aber auch nicht beim Sprechen mit dem Mikrofon am PC. Bei den anderen Geräten steht ein Hinweis im Protokoll, wenn er beim digitalen Senden an ist. Mit simulierten Geräten geprüft, noch nicht am Funkgerät.
- RTTY: Neuer Contest-Modus, im Reiter Digital mit „Contest“ neben den Betriebsarten. Er kennt sieben Conteste (ARRL RTTY Roundup, DARC RTTY-Kurz, BARTG Sprint und HF, CQ WPX, CQ WW und WAE RTTY) mit Austausch und laufender Nummer. Fertige Texte liegen auf F1 bis F8: Ein Druck sendet sofort, Esc hält an. Ein Klick in den empfangenen Text übernimmt Rufzeichen und Nummer, auf dem Band schon gearbeitete Stationen sind durchgestrichen. Die Kontakte stehen im Contest-Log und im normalen Logbuch, am Ende entsteht eine Cabrillo-Datei zum Hochladen. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- Conteste: Der BARTG Sprint steht jetzt im Kalender.
- CW, RTTY, PSK31, MFSK und Olivia: Neue Schaltfläche „Text“ neben „CQ“ für einen eigenen Text. Beim ersten Klick wird er eingegeben und gespeichert, danach setzt ihn ein Klick in das Sendefeld. Gesendet wird erst mit „Senden“. „✎“ daneben ändert ihn. Was die gewählte Betriebsart nicht senden kann, steht schon bei der Eingabe da.

### Geändert
- Leiste oben: NR und NB (FT-991A: DNR und NB) zeigen ihre Stufe auf der Taste, der Pfeil daneben öffnet den Regler. Dadurch bleibt am Notebook alles in einer Zeile, und die übrigen Regler sind länger.

## [0.26] – 2027-01-02

### Hinweis
- Senden über Satelliten (IC-7110 und IC-705) ist noch nicht am Funkgerät erprobt, nur mit simuliertem Gerät. Bitte zuerst mit kleiner Leistung oder an einer Kunstantenne senden und die Sendefrequenz am Gerät prüfen.
- Auch die anderen Neuerungen sind überwiegend nur mit simulierten Geräten geprüft, besonders „Schnell lesen“, der Suchlauf (auch über 2 m und 70 cm zusammen), das feste Band-Scope und die scharfe Schrift.
- Noch offen: Am IC-7110 öffnete ein Relais mit Ablage (DUP−) beim Rufton 1750 Hz nicht. Die Ursache ist nicht geklärt. Das Programm prüft die Sendefrequenz jetzt und bricht mit einer Meldung ab, wenn sie nicht stimmt.
- Die Aufnahme nach dem Rufton ist ab Werk aus.
- Die DTMF-Tastatur ist noch nicht am Funkgerät erprobt. Ob ein Relais die Töne annimmt, hängt auch vom eingestellten Pegel ab.

### Neu
- Band-Scope beim IC-7110: „Relais“ zeigt den ganzen Bereich der Relaisausgaben fest an, 145,560 bis 145,800 MHz oder 438,540 bis 439,450 MHz. Bei FIX stellen die Tasten daneben jetzt die Breite von 10 kHz bis 1 MHz ein, „Grenzen …“ nimmt eigene Frequenzen. Gespeicherte Kanäle stehen dann als Marken mit Namen im Scope, ein Klick auf eine Marke ruft den Kanal auf. Geändert werden am Gerät nur die festen Grenzen No.4 des jeweiligen Bereichs, „↺“ stellt sie zurück. Liegt die Empfangsfrequenz außerhalb der Grenzen, steht der Grund im Scope. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- Reiter „Conteste“: Contestkalender mit über 50 Contesten von DARC, IARU und anderen Veranstaltern. Oben steht das Wochenende als Zeitstrahl in Ortszeit, darunter die Termine der nächsten zwölf Monate. Rechts stehen zum gewählten Contest Zeiten, Bänder und Austausch. Ein Klick auf ein Band stellt Betriebsart und Frequenz ein, „Ausschreibung öffnen“ führt zum Veranstalter. An gemerkte Conteste erinnert das Programm 15 Minuten vor Beginn. Die Termine rechnet es nach den Regeln der Ausschreibungen und lädt dafür nichts aus dem Internet.
- Reiter „Satelliten“: Senden über Satelliten mit IC-7110 und IC-705. „Senden vorbereiten“ stellt den Sendeweg auf dem anderen VFO ein und schaltet Split ein, mit CTCSS für SO-50, AO-123 und ISS. Beide Frequenzen folgen dem Doppler, bei SSB/CW-Umsetzern wie RS-44 und FO-29 wandert der Sendeweg mit der Empfangsfrequenz. Gesendet wird nur mit PTT, mit dem Mikrofon am PC oder am Gerät, und nur über dem Horizont, im Umsetzer und im Amateurfunkband. Danach stellt das Programm Split und VFO zurück. Andere Geräte zeigen nur die berechnete Sendefrequenz. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- SSTV: Über dem empfangenen Bild steht jetzt „Verfahren (Empfang)“. „Automatisch“ erkennt das Verfahren wie bisher am Anfang jedes Bildes. Ist ein Bild schon unterwegs, lässt sich das Verfahren von Hand wählen, dann steigt das Programm mitten im Bild ein. Ein erkannter Bildanfang hat immer Vorrang. Die Liste zum Senden heißt jetzt „Verfahren (Senden)“.
- WSPR, „Rapporte: Wer hat mich gehört?“: Filter für Zeitraum (5, 15, 30 Minuten, 1, 3, 6, 12, 24 Stunden) und Band. Sie gelten für Liste, Zusammenfassung, kleine Karte und Großansicht gemeinsam und bleiben gemerkt.
- WSPR, „Rapporte: Wer hat mich gehört?“: Weltkarte neben der Liste, mit Linien vom eigenen Standort zu den Stationen, Farbe nach SNR und Nachtseite. „Karte vergrößern“ öffnet sie in einem eigenen Fenster mit Rufzeichen, Zoom und Verschieben. Station auf der Karte und Zeile in der Liste heben sich gegenseitig hervor. Zusätzlich abgefragt wird nichts.
- FT8/FT4: Die Karte des laufenden Kontakts zeigt beide Rapporte, „gegeben“ und „erhalten“, sobald einer bekannt ist. Nach dem Ende stehen sie auch in der Statuszeile.
- FT8/FT4: Neuer Filter neben „CQ only“. Er trägt das Rufzeichen der Station, zum Beispiel „nur K1ABC“, und zeigt alle Meldungen von ihr und an sie, auch während das Programm wartet, bis sie wieder frei ist. Meldungen an dich bleiben immer sichtbar. Nach dem Ende des Kontakts zeigt die Liste wieder alles.
- WSPR, FT8, FT4 und JS8: Rechts im Taktbalken steht, ob die Zeit stimmt: „Zeit OK“ nach einer Messung am Zeitserver in den letzten 30 Minuten, „korrigiert“, wenn die PC-Uhr falsch geht und das Programm es ausgleicht, sonst die Abweichung. Einzelheiten zeigt der Mauszeiger. Die PC-Uhr wird jetzt alle 10 Minuten geprüft, bisher nur beim Wechsel der Betriebsart.
- Digital: Die Frequenzliste enthält jetzt auch 2 m und 70 cm, zum Beispiel FT8 auf 144,174 und 432,174 MHz. Das Band, auf dem das Gerät steht, rückt nach einem Bandwechsel nach oben. Beide Bänder erscheinen nur bei Geräten, die sie haben; was ein Gerät nicht empfangen kann, steht nicht mehr in der Liste. Auf 70 cm fehlen FT4, JS8, RTTY, MFSK und Olivia, weil es dafür keine belegte Frequenz gibt. SSTV auf 70 cm ist üblicherweise FM, das Programm empfängt es dort nur.
- Live-Betrieb, Karte „Speicher“: „KW“, „2 m“ und „70 cm“ lassen sich einzeln zu- und wegschalten, zum Beispiel 2 m und 70 cm zusammen. Liste, ▲▼ und Suchlauf gehen durch alle gewählten Bänder, „Alle“ hebt die Wahl auf. Das Programm merkt sie sich je Gerät.
- Live-Betrieb, Karte „Speicher“: Suchlauf über die Kanäle der gewählten Auswahl (Alle, KW, 2 m, 70 cm). Er hält, sobald die Rauschsperre öffnet, wahlweise „bis Signalende“ (und 3 Sekunden danach) oder fest 3, 15 oder 30 Sekunden. „Überspringen“ oder ein Rechtsklick lässt einen Kanal dauerhaft aus; er ist dann grau und trägt das Zeichen ⊘, die Zahl steht unter der Liste. Der Suchlauf endet mit „Stopp“, Esc, einem Klick auf einen Kanal, beim Drehen am Gerät und beim Senden. Gesendet oder gespeichert wird dabei nichts. Mit simulierten Geräten geprüft, noch nicht am Funkgerät.
- IC-7110 und IC-705: „Schnell lesen“ fragt nur die Speichergruppen ab, in denen schon einmal etwas stand, dazu die Anrufkanäle. Bei vier Gruppen sind das 404 statt 10 004 Plätze. Kanäle, die am Gerät in einer bisher leeren Gruppe angelegt wurden, findet nur das vollständige Lesen. Es bleibt auch für Sicherungen, Zurückschreiben und Übertragen nötig. Mit simuliertem Gerät geprüft.
- Live-Betrieb, Karte „Speicher“: Bei FM-Kanälen steht der gespeicherte Ton, zum Beispiel „T 88,5“ (Ton beim Senden), „TSQ 88,5“ (Tonsquelch) oder „DCS 023“. Der FT-991A gibt nur die Art heraus, nicht die Frequenz. Daneben stehen die Ablage („−7,6“) oder bei Split die Sendefrequenz. Unter der Liste steht, wie viele Kanäle einen Ton haben. Nach dem Update die Kanäle einmal neu lesen: Der gemerkte Stand enthält beides noch nicht, ein Hinweis unter der Liste sagt das.
- Betriebsarten DV (D-STAR) und WFM (UKW-Rundfunk, nur Empfang) beim IC-7110 und IC-705, AM-D beim IC-7110, IC-705 und IC-7300.
- Der gewählte Filter steht mit seiner Bandbreite oben unter der Betriebsart und lässt sich dort anklicken. In der Karte „Filter“ im Live-Betrieb gibt es bei Icom und Kenwood eine Taste je Filter, bei IC-7110, IC-705 und IC-7300 mit Bandbreite, z. B. „FIL2 · 10 kHz“.
- Live-Betrieb, Karte „Ton am PC: Senden“ (IC-7110 und IC-705 über WLAN): In FM gibt es die Zeile „Relais“. „Rufton 1750 Hz“ sendet den Ton 1,5 Sekunden lang und geht von selbst zurück auf Empfang, ohne Mikrofon. „CTCSS“ schaltet den Ton beim Senden am Gerät ein und aus, daneben wählt man die Frequenz. Speicherkanäle werden nicht geändert. Es gelten dieselben Sendegrenzen wie bei PTT. Die Taste PTT ist dafür etwas niedriger. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- Live-Betrieb, FM auf 2 m, 70 cm, 23 cm sowie im oberen Teil von 10 m und 6 m: Das Programm liest die CW-Kennung des Relais im Hintergrund mit und zeigt neben der Frequenz Rufzeichen und Standort, mit Entfernung und Richtung, soweit bekannt. Der Ton der letzten Sekunden wird dafür im Arbeitsspeicher gehalten, damit auch eine kurze Kennung unter Sprache lesbar ist; gespeichert wird er nie. Grün heißt gehört, grau „laut Liste“, orange mit Fragezeichen „undeutlich“. Den Standort liefert die Relaisliste von 12db.de, an die nur die Frequenz geht. Nur deutsche Relais. Mit erzeugten Signalen geprüft, noch nicht am Funkgerät.
- Relaiskennung: Erkannt werden auch Kennungen mit angehängtem „/R“, mit Tönen von 325 bis 2200 Hz, bis 45 WpM und mit ungewöhnlich kurzen oder langen Pausen zwischen den Zeichen. Mit erzeugten Signalen geprüft.
- Aufnahme nach dem Rufton, ab Werk aus: Eingeschaltet speichert das Programm nach „Rufton 1750 Hz“ den Empfangston 45 Sekunden lang als WAV auf diesem PC, dazu eine Textdatei mit Frequenz, Filter und erkannter Kennung. Die letzten 10 Aufnahmen bleiben, gesendet wird davon nichts. Damit lässt sich die Erkennung an echten Relais verbessern. Einschalten: Klick auf die Relaiskennung, „Nach Rufton 1750 Hz Ton aufnehmen“.
- Live-Betrieb, FM (IC-7110 und IC-705 über WLAN): DTMF-Tastatur für Relais und Echolink, rechts neben „Ton am PC: Senden“. Folge eintippen, „Senden“ gibt sie mit gleich langen Tönen und Pausen aus und geht von selbst zurück auf Empfang, ohne Mikrofon. Läuft PTT, geht jede Taste sofort hinaus. Folgen lassen sich mit Namen speichern, die Töne wahlweise von 100 auf 200 ms verlängern. In schmalen Fenstern öffnet der Knopf „DTMF“ die Tastatur in einem kleinen Fenster. Es gelten dieselben Sendegrenzen wie bei PTT. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.

### Geändert
- Frequenzanzeige: Jede Ziffer ist gleich breit, beim Suchlauf und beim Abstimmen springt nichts mehr. Das gilt auch für die Frequenz im Reiter „Satelliten“.
- Live-Betrieb: Das Frequenzfeld zeigt die Frequenz wie am Gerät, zum Beispiel 145.625.00. Eingeben lässt sie sich weiter in jeder Schreibweise, etwa 145,625, 145.625, 145625 oder 145.625.00.
- IC-7300, IC-705, IC-7110, IC-910H: Der ALC-Balken bleibt in FM grau. Laut Handbuch des IC-7110 dient die ALC nur in SSB zum Einstellen des Mikrofons, orange sah wie eine Übersteuerung aus.
- Fenstertitel: Das „– neu“ am Ende entfällt, solange keine Sicherung geöffnet und nichts aus dem Gerät gelesen ist.
- Scharfe Schrift: Ist in Windows eine Skalierung von 125, 150, 175 oder 200 % eingestellt, zeichnet das Programm jetzt selbst in dieser Größe. Bisher hat Windows das fertige Bild vergrößert, dadurch war alles leicht unscharf. Größe und Aufteilung bleiben gleich. Bei mehreren Bildschirmen gilt die Skalierung des Hauptbildschirms; auf einem Bildschirm mit anderer Skalierung bleibt das Bild wie bisher etwas weicher.
- Live-Betrieb: Das Band-Scope füllt jetzt den freien Platz. Auf großen Bildschirmen zeigt es dadurch mehr Verlauf, statt dass darunter eine leere Fläche bleibt.
- Baken: Die Spalte „Gehört“ erkennt jetzt auch deutlich schwächere Baken, weil das Programm gezielt nach der Bake sucht, die laut Sendeplan dran ist. War nur ein Teil des Rufzeichens lesbar, steht „(teilweise)“ dabei, bei einem fremden Signal „anderes Signal“ statt einzelner Buchstaben.
- Zur Auswahl stehen nur noch Betriebsarten, die das Gerät kann: bei Icom und Kenwood zum Beispiel kein C4FM und (außer beim IC-R8500) kein AM-N. Die Namen sind die vom Gerät, etwa CW-R und USB-D bei Icom oder FSK beim TS-590S.
- Live-Betrieb, IC-7110 und IC-705: Die Filter stehen jetzt mit in der Karte „Empfang“, „Ton am PC: Senden“ rechts daneben. IF-Shift braucht nur noch eine Zeile, ein Klick auf den Wert stellt ihn auf 0. Ausgabe, Lautstärke und Pegel stehen kompakter.
- IC-705 und IC-7110: Auf 2 m und 70 cm wird P.AMP2 nicht mehr angeboten, der Knopf heißt dort „P.AMP“ und schaltet nur ein und aus (so steht es im CI-V-Handbuch). Beim IC-705 ist dort auch ATT gesperrt, ihn gibt es nur bis 50 MHz.
- Reiterzeile: „Speicherkanäle“ und „Menü-Einstellungen“ stehen jetzt ganz rechts. In schmalen Fenstern rücken sie an die anderen Reiter heran.
- Live-Betrieb: Das Feld „Funktion suchen“ ist entfallen. Die Taste „Live“ oben rechts zeigt jetzt in jedem Reiter den Zustand: grün = verbunden, blau = aus, orange „Keine Antwort“ = das Gerät meldet sich nicht. In der Simulation steht „Simulation“ darauf. Der ganze Satz erscheint als Kurzhilfe. Die Zeile im Reiter erscheint nur noch, wenn kein Gerät läuft und etwas zu tun ist.

### Behoben
- Zeitabgleich (WSPR, FT8, FT4, JS8, Baken): War das Programm während der Abfrage kurz beschäftigt, zeigte es eine falsche Abweichung der PC-Uhr an und glich sie auf Wunsch auch falsch aus. Die Messung läuft jetzt unabhängig davon.
- Senden mit TX, PTT oder Rufton: Der PO-Balken richtet sich nach der Höchstleistung des Geräts auf dem Band und zeigt auch wenige Watt deutlich. Eine einzelne verlorene WLAN-Antwort löscht Leistung, SWR und ALC nicht mehr. Neben PTT stehen die Werte beim Senden auch als Zahlen, die höchsten danach im Protokoll. Meldet das Gerät keine Leistung oder keine Messwerte, sagt das Programm es. Ist das Mikrofon am PC zu leise (in SSB entsteht dann keine Leistung), nennt es die passende Verstärkung. Der Regler dafür reicht jetzt bis 130 % (bisher 100 %), vorhandene Einstellungen bleiben gleich laut; zu laute Stellen regelt das Programm zurück, statt sie abzuschneiden.
- Fenster „Info“: Der letzte Absatz zu den Marken war abgeschnitten.
- Baken: Beim Öffnen sah 20 m gewählt aus, obwohl das Gerät woanders stand, und „Gehört“ blieb ohne Erklärung leer. Jetzt ist ein Band nur blau, wenn das Gerät dort steht. Eine Zeile über der Liste sagt, ob mitgehört wird oder warum nicht, und stellt das Gerät auf Klick ein.
- Baken: Kam der Ton über WLAN etwas später an oder ging die Uhr bis zu einer halben Sekunde falsch, fehlte ein Teil der Sendung.
- Baken, KW-Hörplan: Die geschätzte Empfangsqualität war an Wintertagen auf den höheren Bändern zu schlecht.
- Schmales Fenster, zum Beispiel zwei Fenster nebeneinander: Im Live-Betrieb, bei den Baken, Speicherkanälen und Menü-Einstellungen waren rechts Tasten und Auswahlfelder abgeschnitten. Sie stehen jetzt in einer zweiten Zeile. Lange Hinweise unten in den Listen brechen um.
- Nach dem Vergrößern des Fensters ragte der Wert von MIC GAIN rechts über den Rand.
- Live-Betrieb: In niedrigen Fenstern waren unten Zeilen abgeschnitten, zum Beispiel „Relais“. Wird es eng, gibt zuerst das Band-Scope etwas Höhe ab, danach gibt es einen Bildlauf.
- Live-Betrieb: Die Wahl von Band und Betriebsart in der aufklappbaren Liste blieb oft ohne Wirkung. Jede Meldung des Geräts setzte die offene Liste auf das bisherige Band zurück, und der Klick ging verloren. Die Liste bleibt jetzt stehen, die Wahl ist sofort zu sehen. Wechselt das Gerät nicht, sagt das Programm es. Zur Wahl stehen nur Bänder, die das Gerät empfängt.
- Senden über Relais mit Ablage (Icom): Nach dem Umschalten in den Datenmodus (PTT mit dem PC-Mikrofon, Rufton) prüft das Programm die Ablage noch einmal und sendet nicht, wenn das Gerät sie geändert hat. Gleich nach dem Tasten, auch mit dem Knopf TX, fragt es die Sendefrequenz ab und bricht ab, bevor ein Ton vom PC hinausgeht, wenn das Gerät auf einer anderen Frequenz sendet. Die Meldung nennt beide Frequenzen.
- Der Rufton 1750 Hz geht kräftiger hinaus (6 dB), damit Relais ihn sicherer erkennen.
- Während des Sendens mit Ablage oder Split zeigt die Frequenzanzeige oben die Sendefrequenz. Bisher blieb dort die Empfangsfrequenz stehen, als wirke die Ablage nicht.
- IC-7300: Ein FM-Kanal mit Relaiston erschien in der Kanalliste als DATA-FM.
- FM-N sprang bei IC-7110, IC-705, IC-7300 und TS-590S sofort auf FM zurück. Jetzt stellt FM-N bei Icom FM mit FIL2 (10 kHz) ein, beim TS-590S FM-NAR, und wird so angezeigt.
- Live-Betrieb, Karte „Speicher“: „▲ Kanal“ und „▼ Kanal“ liefen entgegen der Liste. Jetzt geht ▲ zum Kanal darüber und ▼ zum Kanal darunter.
- Live-Betrieb, Klick auf einen Speicherkanal (Icom, Kenwood): Das Programm vergleicht danach Frequenz und Betriebsart mit der Liste. Blieb die Betriebsart stehen, zum Beispiel USB vom FT8-Betrieb, ruft es den Kanal einmal neu auf; stimmt es auch dann nicht, steht es unten im Protokoll. Bisher galt der Aufruf als bestätigt, ohne dass die Betriebsart geprüft wurde.
- Icom, Kenwood: Wer nach einem Speicherkanal weiter abstimmte, landete im VFO mit dessen alter Betriebsart, zum Beispiel USB statt FM. Die Betriebsart des Kanals bleibt jetzt erhalten.
- Icom: Der Wechsel der Betriebsart konnte den Filter verstellen. Nach FM gilt in SSB und CW wieder der Filter von vorher.

## [0.25] – 2027-01-02

### Hinweis
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten geprüft, nicht am Funkgerät. Das gilt besonders für den IC-910H und für PTT: Bitte zuerst mit kleiner Leistung oder an einer Kunstantenne senden.

### Neu
- Reiter „Satelliten“: Überflüge von 15 Amateurfunksatelliten (darunter ISS, SO-50, RS-44, AO-7) in den nächsten 24 Stunden am eigenen Locator, mit Höhe, Verlauf, Frequenzen und der Angabe, wie oft sie zuletzt gehört wurden. Rechts zeigt eine Erdkugel Standort, Bahn, Hörbereich sowie Tag und Nacht, eine Himmelskarte, wohin die Antenne muss. „Am … einstellen“ setzt Empfangsfrequenz und Betriebsart und führt die Frequenz bis zum Untergang dem Doppler nach, auch aus anderen Reitern; Drehen am Abstimmknopf wählt eine andere Stelle im Umsetzer. Nur Empfang, gesendet wird nichts. Bahndaten und Empfangsmeldungen kommen von AMSAT. Mit simuliertem Gerät und Vergleichswerten geprüft, noch nicht am Funkgerät.
- FT8/FT4 und JS8: Steht die Maus auf der Flagge einer Kachel, erscheint der Name des Landes in der eingestellten Sprache.
- Menü-Einstellungen: Die Menüpunkte sind in Gruppen geteilt, zwischen denen man mit Tabs über der Tabelle wechselt. Beim FT-991A richten sie sich nach der Betriebsart (SSB, CW, DATA, RTTY, AM, FM …), bei IC-7110, IC-705, IC-7300 und TS-590S nach Themen (Ton & Filter, Senden, PC & Anschlüsse …). „Alle“ zeigt wie bisher die ganze Liste, die Zahl im Tab sagt, wie viele Zeilen dort stehen.
- Menü-Einstellungen: Die Suche geht immer über alle Gruppen, jeder Tab zeigt seine Treffer. Beim FT-991A findet sie jetzt auch mehrere Wörter (`ssb filter`) und die Bedeutung eines Werts.
- Neues Gerät Icom IC-910H (2 m, 70 cm, mit UX-910 auch 23 cm), bisher nur mit simuliertem Gerät geprüft: Frequenz, Betriebsarten, S-Meter, Empfangsfunktionen, Leistung und Senden über ein CI-V-Kabel an der Buchse REMOTE, auch im Reiter „Satelliten“. Was das Gerät nicht hergibt (Speicherkanäle, Menü-Einstellungen, Ein/Aus, Band-Scope), ist ausgeblendet oder erklärt. Meldet das Gerät nicht, ob Split oder Ablage eingeschaltet ist, sendet das Programm nicht.

### Geändert
- Live-Betrieb, PTT mit dem Mikrofon am PC: Ein Klick startet das Senden, der nächste beendet es. Steht der Mauszeiger auf PTT, sendet auch die Leertaste, solange sie gehalten wird. Bisher musste die Maustaste gedrückt bleiben. Esc, ein anderes Fenster, ein anderer Reiter, eine Trennung und die Grenze von 3 Minuten beenden das Senden wie bisher. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.

## [0.24] – 2027-01-01

### Hinweis
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten und erzeugten Signalen geprüft, nicht am Funkgerät. Das gilt besonders für das Senden und für das Wiederverbinden nach einem Aussetzer: Bitte zuerst mit kleiner Leistung oder an einer Kunstantenne senden.

### Neu
- Empfangene Wetterfax- und SSTV-Bilder speichert das Programm immer von selbst als PNG, im Ordner Bilder\TRX-Manager. Der Dateiname nennt Datum, Uhrzeit (UTC), Betriebsart und Frequenz. Auch angefangene Bilder bleiben erhalten, wenn der Empfang abreißt, die Frequenz oder Betriebsart wechselt oder das Programm geschlossen wird. Fehlstarts und Rauschen werden nicht gespeichert, vorhandene Dateien nie überschrieben. Wer ein Bild danach dreht, dreht auch die Datei. „Ordner öffnen“ über dem Bild und im Bildfenster führt dorthin.
- Wetterfax: Nach 8000 Zeilen (gut einer Stunde) beginnt ein neues Bild. Bisher ging alles Weitere verloren, wenn das Stoppsignal nicht erkannt wurde.
- Solange der TRX Manager läuft, gehen Notebook und Bildschirm nicht mehr von selbst aus: kein Energiesparmodus, kein Ruhezustand. Nach dem Beenden gelten wieder die Einstellungen von Windows, geändert werden sie nicht. Zuklappen, Ein/Aus-Taste und „Energie sparen“ im Startmenü wirken weiter, ebenso das Abschalten bei leerem Akku.
- Das Programm öffnet sich so, wie es zuletzt geschlossen wurde: Größe, Lage, Vollbild und Reiter, je Programmfenster eigen. Fehlt der Bildschirm von damals, kommt das Fenster auf den vorhandenen. Beim allerersten Start ist es größer als bisher, damit im Reiter Digital alles Platz hat.
- Tastenkürzel: Strg+1 bis Strg+8 wechseln den Reiter, Strg+F springt ins Suchfeld des Reiters, Strg+L öffnet die Eingabe der Frequenz im Kopf.
- Eigenes Rufzeichen und Locator stehen jetzt an einer Stelle: Zahnrad oben rechts, „Eigene Station“. Fehlt das Rufzeichen beim Druck auf TX, VOX, PTT oder „Senden“, fragt das Programm gleich dort danach, statt in den Reiter DX-Cluster zu verweisen. Auch ein Klick auf den Hinweis in der Sendezeile öffnet die Eingabe. Gesendet wird danach nicht von selbst, erst mit dem nächsten Druck.
- Bei Verbindung über WLAN verbindet sich das Programm nach der ersten Eingabe des Rufzeichens einmal neu, weil das Gerät den Sendeweg nur beim Verbinden freigibt.
- Leere Listen (Speicher, Menü-Einstellungen, DX-Cluster, Logbuch) sagen jetzt, was dort erscheint, und bieten den nächsten Schritt als Schaltfläche an. Ohne verbundenes Gerät stehen im Live-Betrieb „Gerät einrichten“ und „Simulation ausprobieren“.

### Geändert
- KW-Hörplan: Die Kopfzeile ist aufgeräumt. „Rundfunk“, „Zahlensender“ und „Normalfrequenz“ stehen in einer Umschaltleiste wie im Reiter Digital und sehen nicht mehr aus wie die Hauptreiter. Rechts stehen die Zahl der Sendungen, Quelle und Stand, daneben klein ⟳ zum Aktualisieren. Im schmalen Fenster wird die nächste Zahlensendung nicht mehr abgeschnitten.
- Der Schalter ⏻ oben rechts zeigt ohne Live-Betrieb nur noch das Symbol statt „AUS“, weil der Zustand des Geräts dann nicht bekannt ist. Der Hinweis dazu sagt, dass zuerst „Live“ laufen muss.
- Hinweise wie „Gerät nicht verbunden“ nennen die richtige Taste („Live“ oben rechts). Wird kein COM-Port gefunden, steht das jetzt im Live-Betrieb und nicht nur im zugeklappten Protokoll.
- FT8/FT4: Nach einem Bandwechsel verschwinden die CQ-Kacheln und die vorbereitete Antwort des alten Bandes, nach dem Drehen um mehr als 1 kHz die Kacheln. Bisher ließ sich damit eine Station anrufen, die auf der neuen Frequenz gar nicht zu erreichen ist. Ältere Meldungen in der Liste bleiben zum Nachlesen, ein Klick darauf bereitet nichts mehr vor.

### Behoben
- DX-Cluster: Trennen während der Anmeldung, auch beim Beenden des Programms, hinterlässt keinen Eintrag mehr in der Fehlerdatei.
- CW: Langsames CW mit 8 bis 10 WpM wurde mit etwa doppeltem Tempo gelesen, es kamen fast nur T und M. Jetzt stimmen Tempo und Text.
- CW: Der lange Dauerträger einer Bake wurde bei Schwund als Folge von Strichen, „?“ und Bruchstücken gelesen, und vom Text danach fehlte der Anfang. Jetzt bleibt es während des Trägers still, und der Text danach wird wieder von Anfang an gelesen. Auf der Bakenseite steht dann „Dauerträger“. Das gilt auch für CW im Reiter Digital.
- Protokoll: Beim Auf- und Zuklappen flimmerte die Seite darüber, am stärksten im Reiter Digital. Sie ordnet sich jetzt nur noch einmal neu an, und Digital zeichnet beim Ändern der Fenstergröße nur den fertigen Stand.
- FT8/FT4: Wechselt die Gegenstation ihren Takt, sendet das Programm jetzt immer in dem Takt, in dem sie zuhört. Bisher konnte es nach einer Rückfrage gleichzeitig mit ihr senden.
- FT8/FT4: Rückfrage und Ende des Kontakts kommen erst, wenn der Takt der Gegenstation ganz ausgewertet ist. Bisher konnte eine Antwort mit etwas Zeitversatz zu spät kommen, obwohl sie noch gelesen wurde.
- FT8/FT4: Dauert das Auswerten auf einem langsamen Rechner einmal zu lange, geht dieselbe Meldung im nächsten Takt hinaus. Bisher konnte der Ablauf mit „kein Empfang“ anhalten oder ein wiederholtes RR73 unbeantwortet bleiben.
- WSPR: Fiel schon die erste Sendung einer Serie aus, weil das Gerät gerade nicht antwortete, sendete die Serie nie, obwohl sie als laufend angezeigt wurde.
- Digital: Beim Drehen am Abstimmknopf schob sich der empfangene Text mit vielen Leerzeilen aus dem Bild.
- SSTV senden: Bei Robot 72 hat die kurze Pause vor dem Blauanteil jetzt den vorgeschriebenen Ton (1500 statt 1900 Hz).
- Logbuch: War die Datei nach einem Absturz oder Stromausfall leer oder beschädigt, überschrieb der nächste Eintrag auch noch die gute Tagessicherung. Jetzt holt das Programm fehlende Kontakte aus der Sicherung zurück, legt die beschädigte Datei beiseite und sagt es im Reiter Logbuch und im Protokoll.
- Logbuch: Kontakte ohne Angabe des Bandes, etwa aus einer von Hand bearbeiteten Datei, bekommen das Band aus der Frequenz und werden nicht mehr doppelt eingetragen.
- Geräteliste: Eine unlesbare Datei wird vor dem Überschreiben als Kopie aufgehoben. Geräte, die erst eine neuere Programmfassung kennt, gehen beim Speichern nicht mehr verloren.
- Speicherkanäle (FT-991A): Enthält eine Sicherung Kanäle, die sich nicht lesen lassen, sagt das Programm das und ersetzt die Datei beim Speichern nicht durch die gekürzte Fassung.
- Speicherkanäle: „CSV“ stürzte ab, wenn die Datei noch in Excel geöffnet war, und ließ Kanäle mit fehlerhaften Angaben ohne Hinweis weg. Jetzt erscheint in beiden Fällen eine Meldung.
- Speicherkanäle: Eine sehr lange Zahl als Frequenz oder ein nicht erreichbarer Ordner Dokumente löst keinen Absturz mehr aus.
- Sprache, Bandspeicher und Spaltenbreite werden wie alle anderen Einstellungen geschützt gespeichert.
- DX-Cluster: Legt ein Cluster gleich nach dem Verbinden wieder auf, rief ihn das Programm endlos alle 5 Sekunden an. Jetzt wächst die Pause bis auf 2 Minuten.
- DX-Cluster: Nach Standby oder einem Netzausfall blieb „Verbunden“ stehen, obwohl nichts mehr kam. Das Programm merkt das jetzt nach etwa anderthalb Minuten und verbindet neu.
- Update: Blieb das Herunterladen hängen, war das Programm bis zum Neustart gesperrt. Jetzt bricht es nach 30 Sekunden ohne Daten mit einer Meldung ab, und „Abbrechen“ wirkt.
- Update: Ging die PC-Uhr einmal vor, suchte das Programm danach nicht mehr von selbst nach neuen Versionen.
- KW-Hörplan: Während des Aktualisierens konnte die Liste kurz falsche oder fehlende Standorte zeigen. Eine unvollständig geladene oder veränderte Beschreibung von EiBi ersetzt die vorhandene nicht mehr.
- Unerwartete Fehler: Statt des englischen Fensters von Windows erscheint eine Meldung in der eingestellten Sprache, mit der Wahl zwischen Weiterarbeiten und Beenden. Einzelheiten stehen in der Datei fehler.txt im Datenordner, verschickt wird nichts. Scheitert schon der Start, sagt das Programm das, statt kommentarlos zu verschwinden.
- Programmstart: Die Suche nach COM-Ports läuft schon, während das Fenster entsteht, und der KW-Hörplan wird erst beim Öffnen seines Reiters gelesen.
- KW-Hörplan: Im schmalen Fenster fehlte der Name des Senders, Überschriften lagen übereinander und „Aktualisieren“ war abgeschnitten. Jetzt behält der Sender seinen Platz, und andere Spalten entfallen; sie stehen weiterhin unter der Liste.
- Baken: Im schmalen Fenster fehlten die Spalte „Sendung auf …“, die Tasten für 2 m und 70 cm und das Feld „Mein Locator“. DX-Cluster: Dort bekommt die Liste jetzt mehr Platz als die Konsole.
- KW-Hörplan: Ohne Internet gilt nach einem Programmupdate der mitgelieferte Plan, wenn er neuer ist als der gespeicherte.
- DX-Cluster: Spots gleich nach Mitternacht (UTC) galten als 24 Stunden alt, wenn die PC-Uhr etwas nachging. „fm“ im Kommentar („tnx fm JA“) gilt auf Kurzwelle nicht mehr als Betriebsart FM, und FT4 auf 40 m wird auf 7047,5 kHz eingestellt.
- KW-Hörplan und Baken: Der K-Index blieb immer auf dem Vorgabewert, weil die NOAA den Aufbau ihrer Daten geändert hat. Die Schätzung der Ausbreitung rechnet jetzt wieder mit dem aktuellen Wert. Nach einem Netzfehler versucht es das Programm nach 10 Minuten statt nach einer Stunde wieder.
- KW-Hörplan: Sendungen über Mitternacht fehlten nach 0 Uhr UTC am letzten Tag ihres Zeitraums. Die Suche nach einer Frequenz versteht auch das Komma („5815,5“). Ein im Reiter Baken geänderter Locator erscheint auch hier.
- Baken: Der Zeitplan richtet sich wie das Mitlesen nach der genauen Zeit, auch wenn die PC-Uhr falsch geht.
- Protokoll: Im Dauerbetrieb wuchs der Text ohne Grenze. Jetzt entfällt ab 500.000 Zeichen das älteste Drittel.
- Sicherung: Geht beim Lesen eine Antwort verloren, fragt das Programm noch einmal nach. Bisher war die ganze Sicherung dann unvollständig und das Schreiben gesperrt.
- Sicherung TS-590S: Fehlte bei einem Split-Kanal die Antwort zur Sendefrequenz, stand er als Simplex-Kanal in der Sicherung. Jetzt gilt er als nicht gelesen. Eine verspätete Antwort landet nicht mehr unter der falschen Kanalnummer.
- Sicherung IC-R8500: Blieb hinter Kanal 39 einer Bank eine Antwort aus, fehlte der Rest der Bank ohne Hinweis.
- Sicherung: Verstummt das Gerät beim Lesen, hört das Programm nach zehn Abfragen auf. Beim IC-7110 lief es bisher über eine Stunde weiter.
- Ton am PC: Wird das Wiedergabegerät abgezogen (Kopfhörer, Bluetooth), geht der Ton auf dem Standardgerät weiter. Bisher blieb es still, obwohl der Knopf leuchtete.
- WLAN (IC-7110, IC-705): Geht eine Antwort des Geräts unterwegs verloren, fordert das Programm sie sofort nach. Das war die Ursache hinter „Gerät antwortet nicht“ und „Betriebsart ?0“; bisher wurde nur noch einmal gefragt.
- WLAN: Ein kurzer Netzausfall beendet die Verbindung nicht mehr und kann das Programm nicht mehr abstürzen lassen.
- Live-Betrieb: Reißt die Verbindung ab (Kabel gezogen, WLAN weg, Rechner war im Ruhezustand), verbindet sich das Programm von selbst wieder, bis der Live-Betrieb angehalten wird. Bisher musste man ihn neu starten.
- Live-Betrieb: Ein einzelner Aussetzer schaltet „Ton am PC“ nicht mehr ab und leert den Wasserfall nicht mehr.
- WLAN: Die Abmeldung beim Trennen geht doppelt hinaus. Ging sie verloren, konnte das Gerät für die nächste Verbindung noch belegt sein.
- WLAN: Das Fenster schließt sofort, auch wenn das Programm gerade noch eine Verbindung aufbaut.
- Senden: Reißt die Verbindung ab, während das Gerät sendet, blieb es womöglich auf Sendung, denn nach sechs vergeblichen Versuchen kam kein Befehl mehr. Jetzt merkt sich das Programm das und schickt das Gerät beim nächsten Kontakt als Erstes zurück auf Empfang, auch nach einem neuen Verbinden. Bis zur Bestätigung bleibt der Knopf TX rot, und es wird nichts Neues gesendet.
- Senden: Ein Klick auf „Senden“ oder TX, während das Gerät ausgeschaltet ist oder gerade gelesen wird, wird sofort abgelehnt. Bisher konnte der Durchgang erst viel später losgehen, sobald das Gerät wieder da oder das Lesen fertig war.
- Senden: Zeitgrenzen hängen nicht mehr an der Uhr des PCs. Wurde sie gestellt, etwa für den FT8-Takt oder bei der Zeitumstellung, konnte eine Abfrage hängen bleiben oder die WLAN-Verbindung als unterbrochen gelten.
- Icom: Bleibt beim Umschalten der Betriebsart die Antwort auf den eingestellten Filter aus, ändert das Programm nichts mehr. Bisher stellte es dann FIL1 ein.
- TS-590S: Bleibt eine Antwort zum Datenmodus aus, gilt die Betriebsart als unbekannt und nicht mehr als SSB ohne Datenmodus. Leistung, SWR und ALC werden beim Senden im Datenmodus angezeigt, auch wenn das Gerät dort keinen Sendestatus meldet.
- FT-991A: Die Einstellung der Auto-Information kommt beim Trennen auch dann zurück, wenn es zwischendurch einen Aussetzer gab.
- DX-Cluster: Bei dxc.ve7cc.net blieb die Liste leer, weil das Programm das Rufzeichen schon mitten in der Begrüßung schickte und der Cluster es verwarf. Jetzt antwortet es erst auf die wirkliche Frage. „Verbunden“ erscheint erst nach der Anmeldung, und die leere Liste nennt den Grund.
- DX-Cluster: Das Feld „Cluster“ war im dunklen Design während der Verbindung weiß.

## [0.23] – 2026-12-30

### Neu
- Digital, FT8 und FT4: Arbeitet die angerufene Station gerade mit jemand anderem, heißt die Schaltfläche jetzt „Warten, bis Station wieder frei ist“. Bisher rief das Programm nach dem Klick sofort weiter. Jetzt sendet es nichts, bis die Station ihren Kontakt beendet (RR73, RRR, 73) oder CQ ruft, und ruft sie dann von selbst an, höchstens dreimal. Nimmt sie gleich den Nächsten, wartet es weiter. Nach 10 Minuten, oder wenn die Station drei Minuten (FT4: anderthalb) nicht mehr zu lesen ist, fragt es nach. „Abbrechen“, Esc, ein anderer Kontakt, ein Wechsel von Frequenz oder Betriebsart und eine getrennte Verbindung beenden das Warten. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.

### Behoben
- Digital: Nach dem Wechsel der Betriebsart blieb die Meldung der vorherigen stehen, etwa „WSPR: Zyklus … hat schon begonnen“ über dem SSTV-Bild. Jetzt steht dort immer nur, was zur gewählten Betriebsart gehört. Das gilt auch für den Filterhinweis in der Sendezeile und den Hinweis auf eine falsch gehende PC-Uhr.

## [0.22] – 2026-12-30

### Hinweis
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten und erzeugten Signalen geprüft, nicht am Funkgerät. Das gilt besonders für PTT mit dem PC-Mikrofon und für das Senden in SSTV, JS8, MFSK und Olivia: Bitte zuerst mit kleiner Leistung oder an einer Kunstantenne senden und auf die ALC achten.
- REF „Auto“ ist im Band-Scope ab Werk an und verstellt den Referenzpegel am Gerät gleich nach dem Verbinden. Wer das nicht möchte, schaltet „Auto“ aus, dann kommt der vorherige Wert zurück.

### Neu
- Band-Scope: Taste „Auto“ neben REF, ab Werk an. Das Programm stellt den Referenzpegel am Gerät so nach, dass das Rauschen gerade sichtbar ist. Beim Ausschalten kommt der vorher eingestellte Wert zurück, − und + schalten auf Handbetrieb. Beim Senden und bei HOLD bleibt REF stehen. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- Live-Betrieb (IC-7110 und IC-705 über WLAN): Karte „Ton am PC: Empfang“ mit Ausgabegerät, Lautstärke und Pegel. Bisher kam der Ton immer aus dem Standardgerät von Windows, mit fester Lautstärke.
- Live-Betrieb (IC-7110 und IC-705 über WLAN): Karte „Ton am PC: Senden“ mit Mikrofon, Verstärkung und Pegel und die Taste „PTT“. Gesendet wird, solange sie gedrückt ist, in SSB und FM. Das Gerät geht dafür in den Datenmodus (USB wird USB-D) und danach zurück, das Gerätemenü bleibt unverändert. DATA MOD muss auf Wi-Fi bzw. WLAN stehen. Mit simuliertem Gerät geprüft, noch nicht am Funkgerät.
- Digital: SSTV-Bilder senden, in Martin M1 und M2, Scottie S1 und S2, Robot 36 und 72 und PD 120. Neben dem empfangenen Bild steht das Sendebild. Es kommt aus einer Datei, der Zwischenablage, per Ziehen mit der Maus oder ist das zuletzt empfangene. Es füllt das Format oder wird ganz gezeigt, der Text aus dem Sendefeld steht oben oder unten im Bild. Gesendet wird nur nach einem Klick auf „Senden“; dabei zeigt das Bild, wie weit es schon draußen ist. Mit erzeugten Signalen und simuliertem Gerät geprüft, noch nicht am Funkgerät und nicht mit anderen SSTV-Programmen.
- Digital: MFSK (16, 32 und 64) und Olivia (4/125 bis 32/1000) empfangen und senden, auch mit Umlauten. Das neue Feld „Variante“ in der Bedienzeile gilt für beide Richtungen und wird je Betriebsart gemerkt. Die Lage im Spektrum darf etwa 45 Hz (MFSK) bzw. 70 Hz (Olivia) neben der Mitte angeklickt werden. Olivia benutzt wie PSK31 einen eigenen, etwas kleineren Pegel. Eine Sendung dauert höchstens 120 s, längere Texte lehnt das Programm mit Hinweis ab. Im Logbuch stehen Kontakte als MFSK16 bzw. OLIVIA 8/250. Mit erzeugten Signalen und gegen fldigi geprüft, noch nicht am Funkgerät.
- Menü-Einstellungen: Zu jedem Menüpunkt stehen jetzt eine kurze Beschreibung und die Werkseinstellung in der Tabelle, bei IC-7110, IC-705, IC-7300, TS-590S und FT-991A. Unter der Tabelle stehen zur gewählten Zeile die ganze Beschreibung und die möglichen Werte. Nennt das Handbuch keine Werkseinstellung, steht dort „nicht belegt“.
- Menü-Einstellungen (Icom und TS-590S): Werte, die von der Werkseinstellung abweichen, sind farbig. „Nur vom Werk abweichende“ zeigt allein diese.
- IC-705: „Änderungen zurücksetzen“ kann DATA MOD jetzt auch auf die Werkseinstellung USB zurückstellen.
- FT8: DXpeditionen mit Fox/Hound anrufen. Der Knopf „DXpedition“ neben den Betriebsarten schaltet um: Das Programm ruft oberhalb von 1000 Hz, höchstens viermal je „Senden“ und nur, solange die DXpedition zu lesen ist. Für R+Rapport wechselt es auf deren Tonfrequenz, mit ihrem RR73 ist der Kontakt fertig. Links steht, wem sie gerade antwortet. Bisher nur mit erzeugten Signalen geprüft, nicht am Funkgerät. SuperFox geht damit nicht.
- DXpedition-Modus: Die Sendebandbreite im Datenbetrieb regelt das Programm selbst (IC-7110, IC-705, IC-7300, TS-590S). Beginnt sie über 300 Hz, senkt es die untere Grenze und stellt sie danach zurück. Der Bereich zum Anrufen richtet sich nach der oberen Grenze.
- FT8: Doppelmeldungen von DXpeditionen („K1ABC RR73; W9XYZ <T88XYZ> -12“) werden gelesen, auch ohne den neuen Modus. Bisher fehlten sie in der Liste.
- Digital: neue Betriebsart JS8 mit Empfang und Senden. Der Decoder liest alle Geschwindigkeiten gleichzeitig und setzt Meldungen aus mehreren Teilen zusammen. Dazu gibt es Kacheln der gehörten Stationen und ein Gespräch mit Knöpfen für die üblichen Texte. Gesendet wird nur mit „Senden“, lange Texte gehen in mehreren Teilen hintereinander hinaus; vorher steht im Feld, wie lange das dauert. Selbsttätige Antworten und Lebenszeichen sendet das Programm nicht. Vollständige Kontakte stehen im Logbuch. Bisher nur mit erzeugten Signalen und simuliertem Gerät geprüft.
- FT8/FT4: Haken „CQ only“ über der Meldungsliste. Damit zeigt sie nur CQ-Rufe und Meldungen an das eigene Rufzeichen, im Kopf steht etwa „12 von 44“. Empfangen wird weiter alles; ohne Haken sind auch die älteren Meldungen wieder da.

### Geändert
- Gerätemenüs im Kopf: Heißt ein Gerät wie sein Modell, steht der Name nur noch einmal da, etwa „IC-705 · WLAN 192.168.1.20“. Bei einem eigenen Namen bleibt die Zeile wie bisher.

### Behoben
- Digital: Beim Öffnen des Reiters und beim Wechsel der Betriebsart (WSPR, FT8, CW …) flackerte die Seite, weil ihre Elemente mehrmals nacheinander neu gezeichnet wurden. Jetzt erscheint sie in einem Zug, auch schneller als bisher. Das gilt ebenso für den Wechsel zwischen den anderen Reitern.
- SSTV-Empfang: Bilder in Robot 36, Robot 72 und PD hatten zu wenig Kontrast (Schwarz war dunkelgrau, Weiß hellgrau), weil der Wertebereich der Spezifikation nicht beachtet wurde. Bei PD 180 stimmte die Zeilendauer nicht genau. Mit erzeugten Signalen geprüft.
- FT8/FT4: Der Ablauf hielt mit „beschäftigt“ an, wenn die Gegenstation im selben Takt dir und einer anderen Station antwortete. Jetzt gilt die Meldung an dich.
- Kopfbereich rechts: Sprache, Gerätename und Verbindung beginnen jetzt an derselben linken Kante. Der Knopf für ein weiteres Fenster steht rechts, bündig mit „Hilfe“ darüber und dem Zahnrad darunter.

## [0.21] – 2026-12-30

### Hinweis
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten und erzeugten Signalen geprüft, nicht am Funkgerät.

### Neu
- Digital senden: Der Pegel wird je Band gemerkt und beim Bandwechsel von selbst eingestellt, auch nach einem Neustart. So muss nur noch einmal je Band eingemessen werden. Er gilt nur für dasselbe Gerät, dieselbe Sendeleistung, denselben Modulationseingang mit gleichem MOD Level und dieselbe Tonausgabe; sonst bittet das Programm um neues Einmessen. Ein Häkchen neben dem Pegel zeigt, dass er dafür eingemessen ist. Von Hand verstellte Pegel merkt sich das Programm ebenso und ersetzt sie nicht. PSK31 behält einen eigenen Pegel. Mit simulierten Geräten geprüft, noch nicht am Funkgerät.
- Baken: Nach einem Klick auf eine Dauerbake (10 m, 2 m, 70 cm) liest das Programm ihr CW-Signal mit. Der Text läuft rechts neben der Tabelle, in schmalen Fenstern darunter. Das Rufzeichen der Bake wird grün, sobald es vollständig im Text steht. Bei reinen FSK-Baken steht dort, dass nicht mitgelesen wird. Der Empfang im Reiter Digital läuft dabei weiter.
- KW-Hörplan: dritte Ansicht „Normalfrequenz“ mit Zeitzeichen- und Normalfrequenzsendern (RWM, WWV, WWVH, BPM, HLA, LOL, MIKES). Ein Klick stellt den Sender ein und misst, um wie viel Hertz und ppm das Gerät neben seiner Anzeige empfängt, mit Angabe der Unsicherheit. Bei zu schwachem oder nicht eindeutigem Signal erscheint kein Wert. Am Gerät ändert das Programm nur Frequenz und Betriebsart. Mit erzeugten Signalen geprüft, noch nicht am Funkgerät.

### Geändert
- Spektrum: Die Linie ist jetzt überall grün und ohne Füllung, im Kopf (NF-Spektrum und NF-Kurve), im Reiter Digital und im Band-Scope. Der Wasserfall im Reiter Digital ist farbig wie der im Kopf: dunkelblau, blau, hellblau, gelb, rot. Schwache Signale heben sich damit deutlicher ab. Der eigene Sendeton bleibt rot.
- Neues Programmsymbol: Es zeigt ein Funkgerät mit Signal in der Anzeige statt der „991“, weil das Programm längst mehrere Geräte bedient. Im Fenstertitel ist es schärfer als bisher.
- Baken: Das Mithören benutzt denselben Toneingang wie der Reiter Digital, auch wenn zwei Funkgeräte angeschlossen sind. Wechselt er dort, geht das Mithören mit.

### Behoben
- FT8 und FT4: Stationen mit langem Sonderrufzeichen (EG26XMAS) oder zusammengesetztem Rufzeichen (PJ4/K1ABC, K1ABC/3) ließen sich nicht anrufen, das Programm meldete „Dieser Text passt nicht in eine FT8-Meldung“. Jetzt läuft der Kontakt vom Anruf bis 73 durch. Rufzeichen in spitzen Klammern gehen dabei als Kurzcode hinaus, wie bei WSJT-X. Im Logbuch steht das volle Rufzeichen.
- FT8 und FT4: Meldungen mit Kurzcode zeigten nach einem Wechsel der Einstellungen <…> statt des Rufzeichens, nach langem Empfang auch einmal ein falsches. Gehörte Rufzeichen bleiben jetzt bekannt, das eigene und das der Gegenstation haben Vorrang.
- FT8 und FT4: Braucht das Gerät lange zum Umschalten auf Senden, merkt sich das Programm die gemessene Zeit und tastet beim nächsten Mal nicht mehr, wenn sie ab dem geplanten Beginn nicht reicht. War das Gerät schon kurz ohne Ton auf Senden, steht das jetzt im Hinweis statt „Nicht gesendet“.
- Icom, digital senden: Hat das Programm einen Speicherkanal aufgerufen, wird das auch während der Sendung wieder geprüft. Einen Aufruf am Gerät erkennt es weiterhin an Frequenz oder Betriebsart.
- Senden: Nach einem kurzen Aussetzer der Verbindung (etwa im WLAN) meldete das Programm „Das Gerät antwortet nicht – vermutlich ausgeschaltet“ und sendete nicht, obwohl das Gerät wieder da war. Jetzt fragt es vor dem Senden selbst noch einmal nach. Auch eine einzelne verlorene oder verspätete Antwort verhindert keine Sendung mehr. Bisher kam dann zum Beispiel „lässt sich in der Betriebsart ?0 nicht senden“. Bleiben die Antworten länger aus, geht ein laufender FT8- oder FT4-Kontakt und eine WSPR-Serie im nächsten passenden Takt weiter. Gesendet wird weiterhin nur, wenn die Prüfung von Frequenz, Betriebsart und Ablage gelingt.
- Kopf: Die Adresse des Geräts (etwa „WLAN 192.168.1.20“) wurde rot mit dem Hinweis „nicht verbunden“, obwohl die Verbindung lief. Auslöser war jede Änderung an den Geräten des PCs, etwa ein ein- oder ausgestecktes USB-Gerät. Auch nach einem einzelnen Aussetzer direkt vor einer Sendung blieb sie bis zum Ende der Sendung rot. Antwortet das Gerät wirklich nicht, bleibt sie rot.
- FT8 und FT4: Wiederholte die Gegenstation ihre Meldung mit anderer Signalstärke, blieb im Sendefeld der alte Rapport stehen (Sendefeld R+04, Kontakt R+01). Der Kontakt lief dann nicht von selbst weiter. Jetzt stimmen beide überein.
- NF-Spektrum oben im Fenster: Nach jeder Sendung war es für einige Sekunden rot und übersteuert, weil sich die Empfindlichkeit an die Stille beim Senden angepasst hatte. Sie bleibt jetzt beim Senden stehen. Der Decoder war davon nicht betroffen.
- Einmessen: Ein einzelner hoher ALC-Messwert, etwa gleich nach dem Tasten, beendete die Messung mit „Die ALC greift schon bei kleinem Pegel ein“. Jetzt muss die ALC mehrmals hintereinander ausschlagen.
- Automatische Sicherung vor dem Schreiben: Zwei Sicherungen in derselben Sekunde bekamen denselben Namen, die erste ging verloren. Jetzt bleibt jede erhalten, die zweite heißt am Ende „_2“.
- Logbuch: Wurde derselbe Kontakt in zwei Fenstern bearbeitet, überschrieb die zuletzt gespeicherte Fassung die andere ohne Hinweis. Jetzt zeigt das Programm beide Angaben und fragt, welche bleiben soll.
- CW-Decoder: Nach einem langen Dauerstrich, wie ihn Baken zwischen den Rufzeichen senden, fehlten oft die ersten Buchstaben.
- Baken: Fällt der Toneingang während des Mithörens aus, etwa durch ein gezogenes USB-Kabel, beendet das nicht mehr das Programm.

## [0.20.1] – 2026-12-30

### Hinweis
- Diese Version enthält nur Fehlerkorrekturen. Sie sind mit simulierten Geräten geprüft, nicht am Funkgerät.

### Behoben
- Senden bei unbekannter Ablage: Antwortete das Gerät auf die Frage nach Ablage (DUP) oder Split nicht oder unverständlich, galt beides als ausgeschaltet. Dann konnte auf einer ungeprüften Frequenz gesendet werden. Jetzt fragt das Programm mehrmals nach. Bleibt die Antwort aus, sendet es nicht und sagt das, auch beim Knopf TX und bei VOX. Das gilt für alle sendenden Geräte.
- VOX: Beim Senden mit dem Knopf TX eingeschaltet, ging VOX ohne Prüfung der Sendefrequenz ans Gerät. Jetzt wird VOX erst nach dem Senden eingeschaltet und nur, wenn die Sendefrequenz dann in einem Amateurfunkband liegt.
- WSPR, FT8 und FT4: Eine vorgemerkte Sendung ging auch dann noch hinaus, wenn vorher die Frequenz oder die Betriebsart gewechselt wurde. Jetzt verfällt sie, eine WSPR-Serie endet. Die Serie endet auch, wenn die Verbindung zum Gerät getrennt wird.
- Digital senden: Frequenz, Betriebsart und Ablage wurden nur geprüft, bevor der Ton berechnet und auf den Takt gewartet wurde. Wer in dieser Zeit am Gerät drehte, sendete auf der neuen, ungeprüften Frequenz. Jetzt liest das Programm alles direkt vor dem Tasten noch einmal und sendet bei einer Änderung nicht. Das gilt für jede digitale Sendung, auch wenn sie sofort beginnt. Während der Sendung und beim Einmessen wird laufend nachgesehen: Bei einer Änderung geht das Gerät zurück auf Empfang. Der Beginn im Takt verschiebt sich dadurch nicht.
- FT8 und FT4: Antwortet das Gerät langsam, beginnt eine Sendung nicht mehr später als zulässig (FT8 2,5 Sekunden, FT4 1 Sekunde nach dem Takt). Sie entfällt dann mit einem Hinweis.
- Speicherkanäle übertragen, „Zurücknehmen …“: Riss beim Schreiben die Verbindung ab, konnte die Rücknahme eine spätere eigene Änderung an diesem Kanal überschreiben. Jetzt fasst sie einen solchen Kanal nur an, wenn dort noch genau der übertragene Inhalt steht. Sonst bleibt er, wie er ist, und das Programm nennt ihn.
- Frequenzeingabe: Eine viel zu lange Zahl führte zu einer Fehlermeldung des Programms. Jetzt wird das Feld rot wie bei jeder ungültigen Frequenz.

## [0.20] – 2026-12-30

### Hinweis
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten geprüft, nicht am Funkgerät.

### Neu
- Frequenzanzeige oben: Ist am Gerät eine Ablage oder Split eingeschaltet, steht klein über der Frequenz DUP−, DUP+ oder SPLIT und dahinter die Sendefrequenz.
- Während des Sendens lassen sich verstellen: „Pegel“ im Reiter Digital sowie RF PWR und MIC GAIN in der Leiste oben, auch bei digitalen Sendungen. Der Pegel wirkt sofort auf die laufende Sendung. Leistung und Mic Gain werden vom Gerät zurückgelesen; nimmt es einen Wert nicht an, steht das im Protokoll. Beim Einmessen bleiben alle drei gesperrt.
- WSPR: Ein Klick auf „Senden“ gilt für fünf Sendungen, danach schaltet sich das Senden von selbst ab. Dazwischen wird empfangen, nie wird in zwei Zyklen direkt hintereinander gesendet. Unter „Takt“ wählst du den Zyklus: den nächsten (Voreinstellung), Minute 00, 04, 08 …, Minute 02, 06, 10 … oder zufällig (im Mittel jeder vierte). Die Wahl bleibt gespeichert und lässt sich während der Serie ändern, sie gilt dann ab der nächsten Sendung. Die Statuszeile nennt Nummer und Beginn der nächsten Sendung. „Stopp (Esc)“, ein Wechsel von Frequenz oder Betriebsart, eingeschaltete Ablage oder Split, ein SWR über 3 und eine fehlgeschlagene Sendung beenden die Serie.

### Geändert
- Neues, ruhigeres Aussehen im ganzen Fenster, dunkel und hell: Die Bereiche sind leicht hellere, runde Flächen auf einem Grundton, ohne Verläufe, Schatten und Rahmen. Der gewählte Reiter ist farbig hinterlegt, Tasten, Tabellenköpfe und CQ-Kacheln sind schlichter. Das Design „FT-991A“ behält seine Akzentfarbe und sieht sonst aus wie „Dunkel“.
- Reiter Digital: Die Auswahl „Darstellung“ aus 0.19 entfällt, es gibt nur noch dieses Aussehen. Eine gespeicherte Auswahl wird nicht mehr beachtet.
- Reiter Digital: Die beiden Bedienzeilen sind aufgeräumt. Die Betriebsarten stehen als eine zusammenhängende Umschaltleiste links, Band und Haken rechts. Alle Felder sind gleich hoch und haben runde Ecken, „Ton“ und Tempo haben eigene Tasten − und +, „Einmessen“ und „Pegelton 10 s“ gehören sichtbar zusammen, „Vorlage“ sitzt im Textfeld und „Senden“ ganz rechts.
- Die Hinweise beim Darüberfahren haben im ganzen Programm die Farben des gewählten Designs statt Weiß, lange Texte brechen um.
- Alle Reiter nutzen die Breite des Fensters mit demselben schmalen Rand.
- FT8/FT4: Der Hinweis an den CQ-Kacheln ist kürzer und erscheint erst, wenn die Maus eineinhalb Sekunden auf einer Kachel steht. Bisher verdeckte er sofort die Reihe darunter.

### Behoben
- Icom: Nach dem Aufruf eines Speicherkanals mit DUP−, DUP+ oder Split blieb die Ablage eingeschaltet, wenn man danach in eine digitale Betriebsart oder auf eine Frequenz aus KW-Hörplan, DX-Cluster oder Baken wechselte. Das Programm schaltet sie dabei jetzt aus und meldet es. In FM bleibt die Ablage für den Relaisbetrieb, die gespeicherten Kanäle werden nicht verändert. Von Hand eingeschalteter Split bleibt außerhalb des Digitalbetriebs an.
- Senden auf falscher Frequenz: War am Gerät eine Ablage (DUP−, DUP+) oder Split eingeschaltet, sendeten „Einmessen“, „Pegelton“ und „Senden“ im Reiter Digital um die Ablage versetzt, ohne Warnung. Jetzt liest das Programm Ablage und Split und sendet digital dann nicht. Eine rote Warnung nennt die Sendefrequenz. Am Icom steht daneben ein Knopf zum Ausschalten.
- Knopf TX und VOX: Die Bandgrenzen gelten bei Ablage oder Split für die wirkliche Sendefrequenz statt für die angezeigte. Relaisbetrieb mit Ablage geht weiter. VOX lässt sich nur noch einschalten, wenn das Gerät in einem Amateurfunkband senden würde.
- Reiter Digital: Nach dem Verkleinern des Fensters blieb rechts manchmal ein Rollbalken stehen, obwohl alles hineinpasste.
- Baken: Das Feld „Mein Locator“ war unten abgeschnitten.

## [0.19.1] – 2026-12-29

### Hinweis
- Startet 0.19 nicht mehr, kann sich das Programm nicht selbst aktualisieren. Dann das Setup von dg1mlk.de laden und darüber installieren. Einstellungen, Logbuch und Sicherungen bleiben erhalten.

### Behoben
- Das Programm startet wieder, nachdem im Reiter Digital die „Darstellung“ umgestellt wurde. In 0.19 stürzte es danach bei jedem Start ab. Die gewählte Darstellung bleibt erhalten.

## [0.19] – 2026-12-29

### Hinweis
- Die Versionsnummer hat ab jetzt zwei Stellen: Auf 0.0.18 folgt 0.19. Es fehlt keine Version dazwischen.
- Die Neuerungen dieser Version sind bisher nur mit simulierten Geräten geprüft, nicht am Funkgerät.

### Neu
- KW-Hörplan: Umschalter „Rundfunk / Zahlensender“. Die neue Ansicht zeigt die Zahlensender des laufenden Monats samt „The Buzzer“ und „The Pip“, dazu die nächste Sendung. Ein Klick stellt Frequenz und Betriebsart ein. Quelle ist wie bisher EiBi, „Aktualisieren“ lädt beides. In der Ansicht „Rundfunk“ stehen Zahlensender nicht mehr.
- Reiter Digital: Die Bereiche sind plastisch voneinander abgesetzt. „Darstellung“ in der oberen Zeile schaltet um zwischen Kopfzeilen im Stil der Bedienzeile (Voreinstellung), erhabenen Feldern, versenkten Feldern und der bisherigen flachen Darstellung. Die Wahl gilt sofort und bleibt gespeichert.

### Geändert
- Reiter Digital: Die Bedienzeile mit Ton, Pegel und Senden ist etwas heller und leicht plastisch wie die Reiterzeile, die Eingabefelder heben sich davon ab.
- Reiter Digital: Die Erklärung über der Frequenztabelle beginnt nach dem ersten Satz eine neue Zeile, soweit die Tabelle dadurch nicht breiter wird.
- Alle Regler haben jetzt die kleinen Tasten − und +, wie bisher nur RF PWR: in der Leiste oben, in den Karten im Live-Betrieb, bei IF-Shift und beim Pegel im Reiter Digital. Ein Klick ändert die Anzeige um einen Schritt (z. B. 1 %, 1 W oder die nächste Bandbreite, die das Gerät kennt), gedrückt halten läuft weiter.
- FT8/FT4: Die Meldungen haben dieselbe Schriftgröße wie die Frequenztabelle, die Zeilen sind niedriger und die Spalten schmaler. So sind mehr Meldungen zu sehen.
- FT8/FT4: Die Meldungsliste zeigt das Land des Absenders. Es kommt aus dem Rufzeichen; lässt es sich nicht sicher bestimmen, bleibt das Feld leer. In schmalen Listen entfällt die Spalte.
- FT8/FT4: Die CQ-Kacheln zeigen die Flagge des Landes vor dem Rufzeichen. Ohne sichere Zuordnung bleibt sie weg.
- FT8/FT4: Ein Doppelklick auf eine CQ-Kachel ruft die Station sofort an, ohne „Senden“. Steht sie nach dem Logbuch schon auf diesem Band, erscheint wie bisher die Warnung, und gesendet wird erst mit „Senden“.
- FT4: Der Bereich ist jetzt genauso angeordnet wie bei FT8. Bisher war die Frequenztabelle breiter, dadurch blieb weniger Platz für Spektrum und Meldungen.

### Behoben
- KW-Hörplan: Tagesangaben mit Komma (z. B. Montag und Mittwoch) werden richtig ausgewertet; bisher galt so eine Sendung an jedem Tag als „auf Sendung“.

## [0.0.18] – 2026-12-29

### Hinweis
- Am IC-7110 über WLAN ausprobiert: ein FT8-Kontakt mit dem automatischen Ablauf bis 73, Senden in WSPR, „Einmessen“ und der Abruf der WSPR-Rapporte. Alles andere und alle übrigen Geräte sind bisher nur mit simulierten Geräten geprüft.

### Neu
- Live-Betrieb: Nach dem Programmstart stehen die zuletzt gelesenen Speicherkanäle wieder in der Liste links, je Gerät getrennt und mit Datum und Uhrzeit des Lesens. Ein abgebrochenes Lesen ersetzt den früheren Stand nicht. Die Tabellen in den Reitern bleiben leer, bis du liest oder eine Sicherung öffnest.
- FT8/FT4: Der Bereich mit Meldungen und eigenem Funkverkehr ist neu gestaltet, mit größerer Schrift und zwei Ansichten zum Umschalten; die Wahl bleibt gespeichert.
  - „Kontakt“ zeigt neben der Liste die Gegenstation, alle Schritte mit Sendetext, den laufenden Versuch und den Verlauf als Sprechblasen.
  - „CQ-Kacheln“ zeigt die Stationen, die gerade CQ rufen, als Kacheln zum Anklicken. In schmalen Fenstern sind es weniger Spalten, zuletzt bleibt nur die Liste. Rufen mehr Stationen, als Platz haben, wechseln die Kacheln am Taktende durch, neue Rufer zuerst; das Mausrad blättert durch alle.
  - In einem großen Fenster stehen die Meldungen rechts über die ganze Höhe, Spektrum und eigener Funkverkehr in der Mitte und die Bedienzeilen mit „Senden“ darüber. In kleineren Fenstern bleibt die Anordnung wie bisher.
  - Bei eigenen Sendungen steht im Verlauf die gemessene Leistung in Watt und dBm, ohne Messwert die eingestellte („einst.“).
  - CQ, Meldungen an das eigene Rufzeichen und eigene Sendungen haben eine Farbmarke, der Absender steht fett. Die Spalte DT erscheint nur noch in sehr breiten Fenstern.
- Neuer Reiter „Logbuch“: Fertige Kontakte aus dem Reiter Digital werden von selbst eingetragen, FT8 und FT4 nach dem Austausch beider Rapporte mit RR73 oder 73, CW, RTTY und PSK31 nach dem eigenen 73. Andere Kontakte lassen sich von Hand eintragen. Bisher nur mit nachgestellten Meldungen geprüft.
  - Ausgabe als ADIF-Datei, alle Kontakte oder nur die neuen, z. B. zum Einlesen auf der Webseite von QRZ.com. ADIF-Dateien anderer Programme lassen sich übernehmen.
  - Mehrere Fenster schreiben in dasselbe Logbuch.
  - Warnung beim Anklicken eines CQ-Rufs, wenn mit der Station in den letzten sieben Tagen auf demselben Band schon ein Kontakt im Logbuch steht. Antworten geht trotzdem.
- Zwei Geräte gleichzeitig: Der Knopf mit dem kleinen Fenster rechts neben dem Gerätenamen öffnet ein weiteres gespeichertes Gerät in einem eigenen Fenster, z. B. IC-7110 und IC-705 nebeneinander. Bisher nur mit simulierten Geräten geprüft.
  - Ein Funkgerät gehört immer nur einem Fenster. Wer es ein zweites Mal öffnen will, bekommt das schon offene Fenster nach vorn oder kann ein anderes Gerät wählen.
  - Das weitere Fenster merkt sich Verbindung, Bandspeicher, Ansichten und Sendepegel je Gerät für sich. Geräteliste, Rufzeichen und Sprache gelten für alle Fenster.
  - Der Fenstertitel beginnt mit dem Gerätenamen, so sind die Fenster in der Taskleiste zu unterscheiden.
- FT8/FT4 schneller beantworten: Meldungen werden schon kurz vor dem Taktende gelesen und am Taktende ein zweites Mal ausgewertet. Mit einem zügigen Druck auf „Senden“ geht die Antwort noch im direkt folgenden Takt hinaus, bei leicht verspätetem Beginn ohne den Anfang des Tons.
- FT8/FT4: Nach dem ersten „Senden“ läuft ein Kontakt bis 73 von selbst weiter. Ohne passende Antwort wird dieselbe Meldung höchstens dreimal gesendet, danach fragt das Programm „Weiter versuchen“ oder „Abbrechen“ und bleibt bis dahin still. Antwortet die Gegenstation jemand anderem, kommt die Rückfrage sofort. Stopp oder Esc hält jederzeit an. Ein CQ-Ruf geht weiter nur einmal je Druck auf „Senden“ hinaus.
- Digital, WSPR: Die am Gerät eingestellte Sendeleistung kommt automatisch als dBm-Zahl in den Sendetext. Selbst Eingetragenes bleibt stehen.
- Speicherkanäle vom IC-705 auf den IC-7110 übertragen, bisher nur mit simulierten Geräten geprüft. Im Reiter Speicherkanäle beim IC-705 „Auf den IC-7110 übertragen …“, beim IC-7110 „Von anderem Gerät übernehmen …“. Beide Geräte müssen nicht gleichzeitig verbunden sein.
  - Kanäle auswählen, dann zeigt eine Vorschau je Kanal alt und neu mit Ampel. Übertragen werden Frequenz, Betriebsart, Filter, Relais-Ablage, Töne, Split, D-STAR-Rufzeichen und Name.
  - Ist ein Platz belegt, geht der Kanal auf den nächsten freien Platz, überschreibt oder wird übersprungen, einzeln wählbar oder für alle.
  - Anrufkanäle des IC-705 lassen sich auf Wunsch auf normale Plätze übernehmen. Die Anrufkanäle des IC-7110 bleiben unverändert.
  - Vor dem Schreiben wird der Stand des IC-7110 gesichert, danach jeder Kanal zurückgelesen und verglichen.
  - „Zurücknehmen …“ stellt überschriebene Kanäle wieder her. Neu belegte Kanäle bleiben stehen, außer du wählst sie zum Löschen aus, einzeln oder alle. Sonst löscht das Programm nie einen Speicherkanal.
- IC-705: Die vier Anrufkanäle (144 C1/C2, 430 C1/C2) werden jetzt mitgelesen, gesichert und beim Wiederherstellen zurückgeschrieben. Bisher nur mit simulierten Geräten geprüft.
- Digital: Knopf „Einmessen“ neben dem Pegel: Ein höchstens 10 Sekunden langer, lauter werdender Ton findet den Pegel, bei dem die ALC noch nicht eingreift. Der Regler läuft dabei sichtbar mit. Am Gerät wird nichts verstellt. Steigt das SWR über 3, bricht das Einmessen sofort ab und der bisherige Pegel bleibt. Eine Messung gilt für alle Betriebsarten; PSK31 bekommt einen eigenen, etwas kleineren Pegel und warnt schon ab 10 % ALC.
- Digital: Beim Senden zeigt das Audio-Spektrum den eigenen Sendeton („TX-Audio“); der Decoder wertet ihn nicht aus. Danach steht dort wieder das Bild von vorher und der Empfang setzt es fort.
- Digital: Der Empfang läuft jetzt von selbst, sobald der Reiter einmal geöffnet wurde, auch in anderen Reitern und nach einem Abriss. Die Knöpfe „Empfang starten“ und „Empfang stoppen“ entfallen, der gewählte Audioeingang bleibt gespeichert.
- Digital: Das Audio-Spektrum endet bei 3 kHz statt 5 kHz und ist entsprechend schmaler; alle Decoder arbeiten darunter.
- Digital, WSPR: Unter den Ergebnissen steht eine Liste „Rapporte: Wer hat mich gehört?“ mit den Meldungen der letzten 24 Stunden: Rufzeichen, Locator, Entfernung, Richtung, SNR und Frequenzdrift.
  - Darüber steht die Drift des eigenen Signals, berechnet als Median aller Rapporte.
  - Zu jeder Station stehen Land und Ortszeit zum Zeitpunkt der Sendung, mit Sommerzeit. Nahe einer Zeitzonengrenze steht „ca.“ davor, Unbekanntes bleibt leer.
  - Die Daten kommen von wspr.live. Abgefragt wird beim ersten Öffnen, einige Male nach jeder eigenen WSPR-Sendung und mit „Aktualisieren“. Übertragen wird nur das eigene Rufzeichen.
- Digital, WSPR: Die Leistung steht in beiden Listen in Watt mit dBm in Klammern, z. B. „5 W (37 dBm)“.
- Digital, WSPR: Die Liste der selbst empfangenen Stationen zeigt jetzt auch deren Drift. Sie wird wie bei WSJT-X als Änderung in Hz über die ganze Sendung angegeben.
- Digital: Das Programm stellt die Filterbandbreite am Gerät passend zur Betriebsart ein, einmal beim Wechsel der Betriebsart und bei „Einstellen“: FT8/FT4 3000 Hz, WSPR, PSK31, RTTY, Wetterfax und SSTV 2400 Hz, CW 500 Hz. Ein verschobener Durchlass kommt dabei in die Mitte. Danach lässt sich der Filter von Hand ändern.
  - Wer den Haken „Filter automatisch“ entfernt, bekommt die vorherige Bandbreite zurück. Sie bleibt auch über einen Neustart gemerkt.
  - Der IC-R8500 hat dafür keinen Befehl, dort steht nur ein Hinweis. Bisher nur mit simulierten Geräten geprüft.

### Geändert
- Digital: Audio-Spektrum und Wasserfall laufen beim Empfang etwas ruhiger, der Wasserfall zeigt 10 statt rund 6 Sekunden. Oben rechts im Spektrum lässt sich das Tempo wählen: langsam (20 Sekunden), mittel oder schnell (wie bisher). Die Wahl bleibt gespeichert. Die Anzeige beim Senden bleibt so schnell wie bisher.
- Digital, WSPR: Die Ergebnisse stehen in einem breiten Fenster oben zwischen Frequenztabelle und Spektrum, das Spektrum ganz rechts. In einem schmalen Fenster bleiben sie unten.
- Digital: Die Frequenztabelle ist nur noch so breit wie ihr Inhalt, das Spektrum steht direkt daneben. Der Platz rechts bleibt frei.
- Digital: „Senden“ und „Stopp (Esc)“ sind eine Schaltfläche. Während Sendung, Warten auf den Takt, Pegelton, Einmessen und laufendem FT8/FT4-Kontakt steht dort „Stopp (Esc)“. Ein Klick kurz nach dem Ende einer Sendung löst keine neue aus.
- Digital: Alle Bedienelemente stehen in einem breiten Fenster in einer Zeile, sonst sauber in zwei. CW, RTTY und PSK31 behalten je nach Breite zwei Zeilen, damit das Textfeld groß bleibt. DATA MOD steht im einzeiligen Aufbau neben der Meldung darunter, „Aktualisieren“ ist nur noch ein Symbol.
- Digital: Ton vom und zum Gerät in einem Auswahlfeld, bei WLAN und beim „USB Audio CODEC“ des Geräts. „Getrennt wählen …“ zeigt wieder zwei Felder (RX und TX); das geschieht von selbst, wenn Ein- und Ausgang nicht sicher zusammengehören. Die bisherige Wahl bleibt erhalten.
- Digital: „Bild speichern …“ erscheint nur noch bei Wetterfax und SSTV, in der Automatik sobald ein Bild da ist. „Erkennung neu starten“ entfällt bei WSPR, FT8 und FT4, dort beginnt die Auswertung in jedem Takt neu.
- Icom: Die gemessene Sendeleistung wurde unter 50 W zu hoch angezeigt, z. B. 9,1 W bei eingestellten 7 W. Dazwischen gelten jetzt Messwerte vom IC-7300. Beim IC-7110 und IC-705 bleibt es eine Schätzung, im Reiter Digital steht deshalb „≈“ davor.
- Digital: „Pegelton 10 s“ lag nach einer Sendung teilweise unter „Senden“, und der Hinweis über der Frequenztabelle war bei größerer Schrift abgeschnitten.
- Digital: Warnungen in der Meldungszeile sind rot, fett und blinken langsam, z. B. bei falscher Frequenz, falschem DATA MOD oder 0 W. Hinweise und „Sendet …“ bleiben ruhig.
- Kopf: Das Frequenzfeld ist schmaler. Rechts daneben stehen vier Tasten, oben Stumm und Ton am PC, unten TX und VOX. Sie waren bisher in der Leiste darunter. Ohne WLAN-Ton ist Stumm doppelt breit, beim IC-R8500 (reiner Empfänger) bleibt nur Stumm. „Live“ und Ein/Aus liegen im selben Raster, bündig mit dem Frequenzfeld; die Zeilen rechts daneben sind darauf ausgerichtet. Lange Betriebsarten wie „DATA-USB“ erscheinen dort in schmalerer Schrift.
- Leiste oben: Regler RF PWR neben MIC GAIN, in jedem Reiter erreichbar. Er reicht bis zur Höchstleistung von Gerät und Band und entfällt dafür unten in der Karte „Senden“.
  - Kleine Tasten − und + am Regler verstellen die Leistung um 1 W je Klick, gedrückt halten läuft weiter.
- Die Reiterzeile ist schmaler und hebt sich mit einem dezent plastischen Hintergrund vom Rest ab, die Namen der Reiter sind größer und besser lesbar.
- S-Meter: Beim Senden erscheint unter der S-Skala eine Watt-Skala, und der Zeiger zeigt die Ausgangsleistung. Darunter stehen Leistung und SWR als Zahl. Das Skalenende richtet sich nach Gerät und Band (10, 50 oder 100 W), kleine Leistungen sind gespreizt.
- Öffnen-Dialog: Es erscheinen nur noch Sicherungen des gewählten Geräts (z. B. `IC-7110…`), auch beim Zurückschreiben ins Gerät. Mit „Alle Sicherungen“ im Dialog bleiben umbenannte und ältere Dateien erreichbar.
- Aus Gerät lesen: Gelesene Menü-Einstellungen und Kanäle erscheinen sofort in der Tabelle, bei allen Geräten. Die Zähler in den Reitern laufen mit, und neben dem Suchfeld steht, wie weit das Lesen ist.
  - Nach einem Abbruch bleibt das Gelesene sichtbar, ist aber als unvollständig gekennzeichnet und lässt sich weder speichern noch ins Gerät zurückschreiben.
  - Icom und Kenwood: Menüpunkte der Handbuchliste, die das Gerät ablehnt oder nicht beantwortet, stehen mit dem Grund grau in der Tabelle; ihre Anzahl steht neben dem Suchfeld.
  - IC-7110 und IC-705: Sind alle 500 Speicherplätze gefunden, endet das Lesen der Kanäle früher.
- IC-7110: Averaging lässt sich jetzt auch auf Werkseinstellung (OFF) zurücksetzen, bisher ging nur „Zurück auf vorher“.

### Behoben
- Live-Betrieb: Die Speicherliste links blieb bei allen Geräten außer dem FT-991A leer. Sie zeigt jetzt die Kanäle aller Geräte und wächst beim Lesen mit. Bisher nur mit simulierten Geräten geprüft.
  - Ein Klick ruft den Kanal am Gerät auf, beim IC-705 und IC-7110 samt Gruppe und Anrufkanälen, beim IC-R8500 samt Bank. Im Speicher des Geräts wird nichts geändert. Lehnt das Gerät ab, steht das im Protokoll.
  - ▲/▼ gehen bei Icom und Kenwood durch die angezeigte Liste statt auf die nächste, oft leere Kanalnummer.
  - Bandauswahl: „2 m“ zeigt nur noch 144 bis 148 MHz und „70 cm“ 420 bis 450 MHz. Alles andere steht unter „Alle“. Ist ein Band leer, sagt das der Hinweis unter der Liste.
- Hilfe: F1 und „Hilfe“ öffnen wieder das Kapitel zum gerade sichtbaren Reiter; seit dem neuen Kapitel zum IC-R8500 war es das jeweils vorige.
- DX-Cluster: Nach dem Verbinden kommen jetzt die letzten 30 Meldungen aller Bänder. Beim CC Cluster (z. B. dxc.ve7cc.net) kamen bisher nur Meldungen vom 30-m-Band.
- DX-Cluster: Blenden die Filter alle Meldungen aus, steht das jetzt über der Liste, mit „Filter zurücksetzen“.

### Entfernt
- Live-Reiter: Favoriten-Kacheln samt Rechtsklick-Menü. Alle Funktionen stehen im Kopf, in der Leiste oben oder in den Karten. Gespeicherte Favoriten werden übergangen.

## [0.0.17] – 2026-12-29

### Hinweis
- Digitales Senden ist am IC-7110 über WLAN mit WSPR am Gerät ausprobiert: Es kommt Leistung heraus. Alle anderen Betriebsarten und Geräte sind beim Senden bisher nur mit simulierten Geräten geprüft.
- Beim digitalen Senden den Pegel in der Sendezeile so weit zurückdrehen, dass ALC kaum ausschlägt. Ein übersteuertes Signal wird breit und stört andere.
- Ebenfalls nur mit simulierten Geräten geprüft: TX, VOX und Mic Gain in der Leiste, der IC-R8500, die Menülisten für Icom und Kenwood, der Knopf „AVG“ mit dem Zurücksetzen und das Auffüllen verlorener Pakete beim WLAN-Ton.

### Neu
- Leiste oben, rechter Rand: TX (Senden ein/aus), VOX und Mic Gain, bisher nur mit simulierten Geräten geprüft. Beim IC-R8500 (reiner Empfänger) fehlen sie.
  - TX tastet das Gerät mit der eingestellten Betriebsart und Frequenz und ist dabei rot; der Ton kommt vom Mikrofon am Gerät. Nochmal klicken oder Esc beendet das Senden, spätestens nach 3 Minuten geht das Gerät von selbst auf Empfang.
  - TX und das Einschalten von VOX gehen nur mit eingetragenem Rufzeichen, TX außerdem nur in Amateurfunkbändern. Neu ist das für VOX am FT-991A: Ohne Rufzeichen lässt es sich auch im Live-Reiter nicht mehr einschalten.
- Frequenzanzeige im Kopf: rotes „TX“ unter VFO/MEM, solange das Gerät sendet, auch bei PTT, VOX und digitalem Senden. Maßgeblich ist der Zustand, den das Gerät meldet. Beim IC-R8500 (reiner Empfänger) entfällt sie.
- Leiste oben: AGC mit Auswahlliste (z. B. „AGC MID“), in jedem Reiter erreichbar.
- Digital: Senden in CW, RTTY, PSK31, FT8, FT4 und WSPR. Die Sendeelemente stehen neben den Empfangsknöpfen; jeder Klick auf „Senden“ ist genau ein Durchgang, „Stopp“ oder Esc bricht ab. Den festen WSPR-Text setzt das Programm selbst ein. Eine Live-Anzeige zeigt den laufenden Zyklus, die Zeit bis zum Sendebeginn und die Restzeit der Sendung, dazu die gemessene Leistung. SSTV und Wetterfax lassen sich nicht senden.
  - Kommt beim Senden keine Leistung heraus (0 W), warnt das Programm nach etwa 3 Sekunden und nennt die üblichen Ursachen. PO und ALC erscheinen beim Senden auch bei kleiner Leistung, 0 W als „0 W“ statt „–“.
  - IC-7110 und IC-705: Die Sendezeile zeigt, woher das Gerät im Datenmodus den Ton nimmt (DATA MOD) und dessen Pegel. Passt der Eingang nicht zur Tonausgabe, stellt ein Knopf ihn um; ohne Klick ändert das Programm nichts. Kommt der Ton über WLAN und steht DATA MOD anders, wird nicht gesendet.
  - WSPR, FT8 und FT4: Liegt die Frequenz neben den üblichen Bereichen, fragt das Programm vor dem Senden nach.
  - Steht die ALC beim digitalen Senden anhaltend über 50 %, erscheint „ALC hoch: Pegel senken“. Startwert für den Pegel ist 15 % statt 30 %; ein gespeicherter Pegel bleibt.
  - Gesendet wird nur mit eingetragenem Rufzeichen, innerhalb der Amateurfunkbänder und mit Zeitgrenze (höchstens 125 s). Danach schaltet das Programm auf Empfang zurück und kontrolliert das am Gerät.
  - Reißt die Verbindung oder stürzt der PC ab, kann nur das Gerät selbst das Senden beenden: Sendezeitbegrenzung am Gerät einschalten (siehe Anleitung).
- Digital: Rufe per Klick beantworten. In FT8/FT4 setzt ein Klick auf eine Meldung Rufzeichen, Rapport, Tonfrequenz und Gegentakt; antwortet die Station, steht die nächste Meldung bereit. In CW, RTTY und PSK31 genügt ein Klick auf das Rufzeichen im Text. Gesendet wird immer erst mit „Senden“. Meldungen an das eigene Rufzeichen sind rot hinterlegt.
- Digital: Die Ergebnisse sind geteilt, links alle Meldungen, rechts der eigene Funkverkehr mit Gegenstation und fertigen Meldungen.
- Neues Gerät Icom IC-R8500 (nur Empfang), bisher nur mit simuliertem Gerät geprüft: Frequenz 0,1 bis 2000 MHz, Betriebsarten, Filter, S-Meter und Empfangsfunktionen, Speicherbänke 00 bis 19 aufrufen, sichern und zurückschreiben. Lautstärke, Squelch, IF-Shift, APF, AGC, NB, ATT und Bank kann das Gerät nur setzen, nicht melden; angezeigt wird der zuletzt vom Programm gesetzte Wert.
- Menü-Einstellungen und Speicherkanäle werden jetzt auch für IC-7110, IC-705, IC-7300 und TS-590S in den Reitern angezeigt: Nummer, Menüpfad, Bezeichnung wie im Handbuch, Wert im Klartext und Rohwert, mit Suche. Bisher landeten sie nur in einer Datei, die Tabellen blieben leer. Nur Anzeige; zurückgeschrieben wird weiterhin über eine gespeicherte Sicherung. Bisher nur mit simulierten Geräten geprüft.
  - „Aus Gerät lesen“ öffnet bei diesen Geräten danach nicht mehr von selbst den Speichern-Dialog; gesichert wird mit „Speichern“.
  - Der IC-R8500 gibt seine Menü-Einstellungen nicht heraus. Der Reiter sagt das, die Speicherkanäle werden angezeigt.
- Neue Verbindungsart „Netzwerk (seriell über TCP)“, nur für den IC-R8500: Der Empfänger hängt mit einem USB-RS232-Adapter an einem Raspberry Pi mit ser2net (Einrichtung in der Anleitung). Der Ton wird nicht übertragen. Die Verbindung ist unverschlüsselt und ohne Kennwort, daher nur im eigenen Netz oder über VPN benutzen.
- Wetterfax und SSTV: „Vergrößern“ (oder Doppelklick auf das Bild) zeigt das Bild in einem eigenen Fenster, das während des Empfangs mitläuft, mit Zoom bis über die Originalgröße hinaus. Die Ansicht lässt sich dort und im Reiter in Vierteldrehungen drehen; „Bild speichern …“ speichert das Bild so gedreht, wie es angezeigt wird.
- Band-Scope: Knopf „AVG“ neben VBW schaltet die Mittelung des Spektrums am Gerät um (OFF, 2, 3, 4). Für IC-7110, IC-705 und IC-7300, bisher nur mit simulierten Geräten geprüft.
- Geräteeinstellungen zurücksetzen: Der TRX Manager merkt sich, was er per Knopf in den Menüs des Geräts ändert (Averaging, DATA MOD), auch nach einem Neustart. „↺“ im Band-Scope, ein Klick auf „DATA MOD …“ in der Sendezeile oder „Änderungen zurücksetzen …“ im Reiter Menü-Einstellungen zeigen vorher, jetzt und Werkseinstellung und stellen auf Klick zurück. Andere Einstellungen am Gerät bleiben unberührt.

### Geändert
- Reiter Digital neu aufgeteilt: Betriebsart, Band und „Decoder mitschalten“ stehen in einer Zeile, die immer sichtbar bleibt. Darunter links die Frequenztabelle, rechts Spektrum und Wasserfall, die Ergebnisse auf voller Breite. Das Ein- und Ausblenden der Frequenzliste entfällt.
- Live-Reiter: Was schon in der Leiste oben steht, erscheint in den Karten darunter nicht noch einmal (je Gerät z. B. AF GAIN, SQL, AGC, ATT, Vorverstärker, NR, NB, NOTCH, Bandbreite, VOX, Mic Gain, MOX). Leere Karten entfallen, RF GAIN steht jetzt unter „Empfang“, FIL unter „Filter“. „Funktion suchen“ nennt Treffer, die oben stehen.
  - Bandbreite: Statt − und + stellt das Mausrad auf dem Regler BW eine Stufe schmaler oder breiter; der gültige Bereich steht im Hinweis am Regler. Zwischen schmal und breit schaltet beim FT-991A NAR um.
- Leiste oben: Knöpfe behalten ihre Breite, wenn sich der Wert ändert; reicht die Breite nicht, rückt die Leiste enger zusammen und bricht erst dann um. Zusammengehöriges (z. B. Knopf NB und sein Regler) bleibt dabei in einer Zeile.
- Digital, alle Decoder deutlich empfindlicher (Störabstände bezogen auf 2,5 kHz, gemessen mit erzeugten Signalen im Prüfstand):
  - CW: neuer Decoder. Liest 12 bis 30 WPM bis etwa 0 dB nahezu fehlerfrei; 12 WPM war bisher kaum lesbar, leise Signale gar nicht. Braucht außerdem viel weniger Rechenzeit.
  - WSPR: Grenze etwa −29 dB statt −24 dB; mehrere Sender auf fast gleicher Frequenz werden getrennt.
  - FT8 und FT4: gut 2,5 dB empfindlicher; in vollen Bändern werden überlagerte Sender nacheinander herausgerechnet.
  - RTTY: bei selektivem Schwund und Verstimmung (bis etwa 50 Hz) wesentlich weniger Fehler.
  - PSK31: bei leisen Signalen etwa ein Drittel der bisherigen Fehler.
  - SSTV: VIS-Kopf wird ab etwa 3 dB erkannt (bisher um 15 dB), auch bei verstimmtem Empfänger. Bilder rauschärmer; ein Taktfehler der Soundkarte wird selbst ausgeglichen (kein Schräglauf). Ein neuer VIS-Kopf bricht ein stehen gebliebenes Bild ab.
  - Wetterfax: Bild bei schwachem Empfang rauschärmer.
- Band-Scope: Das Spektrum ist jetzt eine grüne Linie ohne Füllung.
- KW-Hörplan: Der Filter heißt jetzt kurz „auf Sendung“ und ist beim Programmstart eingeschaltet.
- Protokoll unten auf- und zuklappbar (Klick auf die Überschrift), ab Werk zugeklappt; die Wahl bleibt gespeichert. Zugeklappt zeigt die Überschrift die letzte Störung oder Ablehnung farbig, bis das Protokoll geöffnet wird oder das Gerät wieder antwortet.

### Behoben
- Digital: In niedrigen Fenstern konnten die Betriebsart-Knöpfe oben aus dem Bild rollen.
- FT4: Sender, die später als etwa 0,9 s nach Taktbeginn anfingen, wurden nie dekodiert.
- ALC-Balken bei Icom und Kenwood: 100 % standen schon bei einem Viertel des Skalenbereichs da.
- Ton über WLAN (IC-705, IC-7110): Ging unterwegs ein Tonpaket verloren, rückte aller folgende Ton nach vorn; beim Wetterfax stand der Text danach versetzt. Fehlende Pakete werden jetzt beim Gerät nachgefordert, vertauschte einsortiert und endgültig verlorene durch gleich lange Stille ersetzt. Das hilft auch SSTV, WSPR, FT8 und FT4. Bisher nur mit simuliertem Gerät geprüft.
- RTTY, CW und PSK31 schreiben bei reinem Rauschen keine Zufallszeichen mehr.
- RTTY fest gewählt: Mark und Space waren bei Amateurfunk in LSB und beim DWD in USB vertauscht (nur Zeichensalat). Die Lage richtet sich jetzt nach dem Seitenband am Gerät und der Art des Signals (450 Hz Shift = DWD, sonst Amateurfunk).
- SSTV Martin: Zeilendauer war um 0,57 ms zu kurz angesetzt.
- Digital, Spektrum und Wasserfall: Ein reiner Ton (CW, Pegelton) erschien sehr breit und mit regelmäßigen Bögen über den ganzen Bereich. Er ist jetzt eine schmale Spitze.

### Intern
- Selbsttest um zwölf Schwachsignal-Prüfungen aller digitalen Betriebsarten erweitert.
- Menülisten der Geräte als Textdateien (`src/Data/menues`); der Selbsttest verlangt für jedes neue Gerät eine Liste oder eine Begründung.
- Neue Selbsttests: Senden (jedes Signal wird zurückdecodiert, Abläufe mit simulierten Geräten), RTTY-Polarität, IC-R8500 und seriell über TCP.
- Die automatische Erkennung prüft CW nur noch viermal je Sekunde (weniger Prozessorlast).

## [0.0.16] – 2026-12-28

### Geändert
- Lesen, Schreiben und Verbindungsprüfung bei laufendem Live-Betrieb laufen jetzt über die bestehende Verbindung: Live wird nicht mehr gestoppt und neu gestartet, sondern läuft danach einfach weiter (auch wenn der Vorgang fehlschlägt). Während des Vorgangs ruhen die laufenden Abfragen, Bedienungen in den Reitern werden nicht angenommen.
- Live-Betrieb beenden, Gerät wechseln und Programm schließen warten auf die Freigabe der Verbindung, ohne das Fenster einzufrieren. Gibt die Verbindung nicht rechtzeitig frei, bleibt das Fenster offen (Hinweis im Protokoll).

### Behoben
- „Abbrechen“ wirkt jetzt auch, solange die Verbindung noch aufgebaut wird; der Vorgang startet danach nicht mehr.
- Nach dem Beenden des Live-Betriebs werden keine weiteren wartenden Befehle oder Reglerwerte mehr gesendet (eine begonnene Befehlsgruppe wird noch vollständig ausgeführt).
- Verspätete Anzeigen eines beendeten oder abgelösten Live-Betriebs überschreiben die aktuelle Anzeige nicht mehr.
- Eine geänderte CI-V-Adresse oder geänderte WLAN-Daten wirken erst bei der nächsten Verbindung, nicht mitten in einer bestehenden.
- Nach einem Lesevorgang ohne Live-Betrieb startete der anschließende Live-Betrieb in seltenen Fällen nicht.

### Intern
- Programmaufbau überarbeitet (Refactoring-Plan R0–R7, Oberfläche unverändert): Einstellungen, Verbindungsaufbau, Sicherung, Dateizugriff und gespeicherte Geräte sind vom Hauptfenster getrennt; jeder Live-Lauf ist eine eigene Sitzung. Deutlich mehr automatische Selbsttests.

## [0.0.15] – 2026-12-27

### Geändert
- Sprache, Info und Hilfe stehen jetzt klein oben rechts im Kopfbereich, über Gerät und Verbindungsanzeige.
- „▶ Live“ und ⏻ sind kleiner und stehen übereinander links neben dem Geräteknopf. So bleibt im Kopfbereich wieder Platz für Wasserfall und Oszi (fehlten in 0.0.14 bei schmaleren Fenstern).
- Geräteauswahl („IC-705 ▾“) als erste Zeile der Verbindungsanzeige, darunter nur die Verbindung („WLAN 192.168.…“ bzw. „USB · COM5“): grün = verbunden, rot = nicht verbunden; Einzelheiten im Tooltip.
- „▶ Live“ und ⏻ bleiben immer an derselben Stelle und gleich groß; ohne Live-Betrieb ist ⏻ ausgegraut.
- ⚙ größer, unten bündig mit „EIN“ und der Verbindungszeile.

### Behoben (Code-Analyse vom 27.12.2026)
- Icom/Kenwood über USB, Gerät ausgeschaltet: Die Standby-Verbindung lief bisher über den Yaesu-Weg (mit gesetztem RTS/DTR, das bei Icom die Sendetaste auslösen kann). Jetzt entsteht sie immer über das gewählte Gerät.
- Live-Betrieb beenden wartet, bis die Verbindung wirklich getrennt ist (hängende Verbindung wird geschlossen). Beendet sie sich nicht, startet kein zweiter Live-Betrieb und kein Sichern auf demselben Port.
- Ins Gerät schreiben: Hat das Gerät bei der Vorab-Sicherung auf einzelne Einträge nicht geantwortet, wird nichts geschrieben. Beim Lesen erscheint eine Warnung, wenn die Sicherung Lücken hat.
- Sicherungsdateien werden vor der Verwendung geprüft (Formatversion, leere oder doppelte Kanäle, fehlende Daten).
- Fehlgeschlagene Verbindungsversuche schließen den Port wieder.
- Sicherungen, Einstellungen, Geräteliste und WLAN-Daten werden über eine Zwischendatei gespeichert – ein Abbruch beim Schreiben zerstört die bisherige Datei nicht mehr.

## [0.0.14] – 2026-12-27

### Neu
- Gespeicherte Geräte: Jedes Funkgerät bekommt einen eigenen Eintrag mit Modell, CI-V-Adresse und Verbindung (USB-Port oder WLAN mit eigener IP-Adresse, Benutzer und Kennwort). Dasselbe Modell kann mehrfach angelegt werden (z. B. IC-705 Shack und IC-705 Portabel). Die bisherige Einstellung wird beim ersten Start automatisch das erste Gerät.
- Geräte wechseln im laufenden Betrieb: Knopf mit dem Gerätenamen oben rechts neben der Verbindungsanzeige. Bei gleichem Modell wird sofort neu verbunden; bei anderem Modell startet das Programm neu und verbindet sich danach.

### Geändert
- Verbindungseinstellungen neu gestaltet (⚙ „Geräte und Verbindungen“): Liste der Geräte links, rechts nur die Felder, die zur gewählten Verbindung passen (USB: COM-Port mit „Suchen“ und Rückmeldung, Baud, Stoppbits; WLAN: IP-Adresse, Benutzer, Kennwort, UDP-Ports), dazu Hinweise, was am Gerät einzustellen ist.
- Live-Betrieb starten/pausieren ist jetzt der Knopf „▶ Live“ / „⏸ Live“ oben rechts neben ⏻ (aus jedem Reiter erreichbar); im Live-Reiter bleibt nur die Statuszeile.
- dBm-Anzeige am S-Meter ohne Korrektur für Vorverstärker und Abschwächer (alle Geräte): Die bisher angenommenen Werte waren nicht belegt, eine Messung am IC-7110 passte nicht dazu. Die Zahl gilt jetzt für die gerade eingeschaltete Stellung; das Kürzel AMP1/AMP2/ATT/PRE über der Anzeige bleibt als Hinweis.
- S-Meter in der Ansicht mit waagerechter Skala: ohne den blaugrauen Hintergrund, die Skala steht direkt auf dem Kopfbereich.
- Icom: ATT und P.AMP sind wieder zwei Knöpfe, die sich gegenseitig ausschalten. Bei einem starken Signal genügt ein Klick auf ATT, egal wo der Vorverstärker steht; P.AMP schaltet OFF → P.AMP1 → P.AMP2 (auf 144/430 MHz beim IC-705/IC-7110 nur P.AMP1). Ersetzt den gemeinsamen Knopf OFF → ATT → P.AMP1 → P.AMP2 aus 0.0.11.
- „Ton am PC“ (WLAN-Empfangston auf den Lautsprechern des PCs) ist jetzt ein Symbolknopf (Laptop mit Lautsprecher) oben in der Empfängerleiste zwischen Stumm und ATT / AMP – aus jedem Reiter erreichbar, nur bei WLAN sichtbar, blau = an. In der Band-Scope-Leiste entfällt er.

### Behoben
- Stummschalter: Stand AF GAIN beim Verbinden schon auf 0 (z. B. am Gerät heruntergedreht), ließ sich der Ton mit dem Knopf nicht wieder einschalten. Jetzt geht AF dann auf rund 30 %.

## [0.0.12] – 2026-12-27

### Geändert
- Beim Programmstart verbindet sich der TRX-Manager jetzt auch über WLAN (IC-705, IC-7110) und bei Icom/Kenwood über USB sofort und startet den Live-Betrieb – wie bisher beim FT-991A. Voraussetzung: WLAN-Zugangsdaten gespeichert bzw. derselbe COM-Port wie beim letzten Mal.

## [0.0.11] – 2026-12-27

### Umbenannt
- Aus „FT-991A Manager“ wird **TRX-Manager**, weil das Programm jetzt auch Icom- und Kenwood-Geräte bedient: Programm `TRX-Manager.exe`, Installation unter „TRX-Manager“, GitHub-Repo dg1mlk/TRX-Manager. Das Setup entfernt eine vorhandene Installation „FT-991A Manager“ von selbst.
- Einstellungen liegen jetzt in `%AppData%\TRX-Manager`, Sicherungen in `Dokumente\TRX-Manager`. Beim ersten Start übernimmt das Programm alles aus den bisherigen Ordnern `FT991A-Backup`; die alten Ordner bleiben als Reserve liegen.

### Neu
- Ein Programm für alle Geräte: neben dem FT-991A jetzt auch Icom IC-7300, IC-705, IC-7110 (CI-V über USB) und Kenwood TS-590S, wählbar über „Gerät“ neben dem COM-Port (gilt nach einem Neustart). Live-Betrieb, Sicherung und Wiederherstellung je Gerät; Voreinstellung bleibt der FT-991A. Icom und Kenwood sind noch nicht am echten Gerät geprüft.
- Icom: Band-Scope des Geräts mit Wasserfall im Live-Reiter (CI-V 27 00, über WLAN und USB). Span ±2,5 bis ±500 kHz per Knopf oder Mausrad, CENT/FIX, Klick ins Scope stellt die Frequenz ein, rote Linie = eingestellte Frequenz. Referenzpegel (REF ±20 dB), Geschwindigkeit, VBW und HOLD wie am Gerät; die Werte werden vom Gerät gelesen. Über WLAN kommen die Scope-Daten sofort an (Wasserfall läuft gleichmäßig). Am IC-7110 geprüft.
- IC-705/IC-7110 über WLAN: Knopf „Ton am PC“ im Band-Scope gibt den Empfangston auf den Lautsprechern des Notebooks aus.
- Kopfbereich: Ein/Aus-Schalter deutlicher (⏻ EIN grün, ⏻ AUS rot); die Verbindungseinstellungen öffnet jetzt das Zahnrad rechts neben der Verbindungsanzeige (statt „Verbindung“ in der Reiterleiste).
- Icom: ATT und P.AMP sind ein Knopf, der OFF → ATT → P.AMP1 → P.AMP2 durchschaltet (am Gerät schließen sich beide ohnehin aus). Auf 144/430 MHz (IC-705/IC-7110) gibt es nur P.AMP1, danach geht es zurück auf OFF.
- IC-705 und IC-7110: Verbindung über WLAN statt USB. Unter „Port“ steht „WLAN“, eingerichtet über „WLAN …“ (IP-Adresse, UDP-Ports, Netzwerk-Benutzer und Kennwort wie am Gerät unter Wi-Fi Set » Remote Settings; das Kennwort wird für das Windows-Konto verschlüsselt gespeichert). Live-Betrieb, ⏻, Sicherung und Wiederherstellung laufen darüber wie über USB, die Sendesperre ohne Rufzeichen gilt genauso. Der Empfangston kommt ebenfalls über WLAN (48 kHz) und speist NF-Wasserfall, Audio-Scope, Baken und Digital-Decoder (Eintrag „Icom WLAN Audio“); am Gerät dafür Connectors › Wi-Fi AF/IF Output › AF SQL auf OFF stellen. Der WLAN-Ton wird um 6 dB abgesenkt, weil das Gerät ihn sehr laut und ohne Pegelregler liefert. Ton senden bleibt aus. Steuerung am IC-7110 geprüft, Ton noch nicht.
- Icom (IC-7300, IC-705, IC-7110) und Kenwood (TS-590S): Knopf ⏻ schaltet auch diese Geräte aus und ein (CI-V 18 00/18 01 mit Weckzeichen, Kenwood PS0/PS1). Verschwindet dabei der USB-COM-Port, verbindet sich der Live-Betrieb neu, sobald er wieder da ist. Am echten Gerät noch nicht geprüft.
- Icom und Kenwood: S-Meter mit ungefährem Empfangspegel in dBm. Eingerechnet werden bei Icom P.AMP1 12 dB, P.AMP2 20 dB und ATT 20 dB (IC-7110 auf VHF/UHF 10 dB), beim TS-590S PRE 12 dB und ATT 12 dB (Näherungswerte).
- Gerät ein/aus: Knopf ⏻ oben rechts neben der Verbindungsanzeige schaltet den FT-991A über CAT aus (mit Rückfrage) und wieder ein (Weckzeichen, nach 1,2 s PS1). Antwortet das Gerät beim Start nicht, bleibt der Port im Live-Betrieb offen, damit es sich einschalten lässt; die Anzeige zeigt dann „Gerät aus“.
- Reiter Menü: Beim Darüberfahren mit der Maus erklärt ein Tooltip jeden Menüpunkt (Zweck, Bereich, Werkseinstellung) – eigene Kurzfassung nach dem Handbuch, auf Deutsch und Englisch (andere Sprachen zeigen Englisch).
- S-Meter: zusätzlich ungefährer Empfangspegel in dBm („S7 · ≈ −95 dBm“, Bezug S9 = −73 dBm bis 30 MHz, −93 dBm darüber). Vorverstärker (AMP1 10 dB, AMP2 20 dB) und Abschwächer (12 dB) werden eingerechnet und oben rechts angezeigt. Näherungswerte, das S-Meter ist nicht kalibriert.
- KW-Hörplan: neue Spalten „Standort“ (Sendestandort laut EiBi, z. B. Nauen) und „Restzeit“ („noch 2:15 h“ bei laufenden Sendungen, „in 40 min“ bzw. „in 3 Tagen“ bis zum nächsten Beginn). Die Suche findet jetzt auch Standorte.

### Geändert
- Live-Reiter: Die Speicherliste reicht jetzt vom Balken „Live starten“ bis ganz nach unten; das Band-Scope steht rechts daneben über den Funktionen. Die Breite der Speicherliste lässt sich an der Trennlinie verschieben und wird gemerkt.
- Audio-Scope: Equalizer-Ansicht reagiert ruhiger (gedämpfter Anstieg, langsameres Abfallen).

## [0.0.10] – 2026-12-13

### Neu
- Baken: Dauerbaken jetzt für 10 m, 2 m und 70 cm (Knöpfe „Dauerbaken 10 m · 2 m · 70 cm“). 2 m/70 cm nach DL8WX-Bakenliste (Stand 08.12.2026); Empfang dort als Schätzung für Normalbedingungen nach Entfernung.
- Baken: Klick auf einen Spaltenkopf sortiert die Liste, zweiter Klick dreht die Richtung um (▲/▼ im Kopf).
- Oszilloskop: Zeitbasis per Mausrad in 7 Stufen (von wenigen bis über 100 ms, je nach Breite), Zeitspanne in der Beschriftung, Einstellung wird gespeichert.

### Behoben
- Baken-Reiter zeichnet ruhiger: Karten doppelt gepuffert, Liste nur noch beim Bakenwechsel ganz neu; ohne USB-Audio keine Gerätesuche mehr jede Sekunde.
- Empfängerleiste springt nicht mehr: jede Wertanzeige hat die feste Breite ihres längsten Werts (z. B. Stumm: 32 % → 0 %).
- BW zeigt die Filterbreite in Hz, sobald Betriebsart und NAR bekannt sind (statt „Stufe 11“); in AM/FM „fest“.
- Oszilloskop: Mausrad ändert die Zeitbasis jetzt immer, wenn der Mauszeiger über dem Scope steht (auch wenn ein anderes Feld den Fokus hat).
- KW-Hörplan: DRM-Sendungen werden ausgeblendet (das FT-991A kann DRM nicht hören); analoge Sendungen derselben Sender bleiben.

## [0.0.9] – 2026-12-13

### Neu
- Baken: Spalten „Betriebsart“ und „Gehört“ – steht der FT-991A auf einer Bakenfrequenz, dekodiert das Programm das CW-Rufzeichen aus dem USB-Audio und zeigt, welche Striche (100 W, 10 W, 1 W, 0,1 W) hörbar waren.
- Baken: Liste „10 m Dauerbaken“ mit 47 aktiven Baken (RSGB-Liste, Stand 25.10.2026), u. a. DL0IGI Hohenpeißenberg; Klick stellt die Frequenz in CW ein.
- Digital: FT8 und FT4 als Tabelle (UTC, dB, DT, Hz, Nachricht, Entfernung, Richtung); CQ-Rufe grün.

### Geändert
- Digital: Es erscheinen nur die Ergebnis-Reiter, die zur Betriebsart passen.
- WSPR: Die Statuszeile nennt die Uhrzeit der Auswertung; ein angebrochener Zyklus wird angekündigt statt stillschweigend übersprungen.
- Oszilloskop mit automatischer Verstärkung (leises USB-Audio war eine flache Linie).

### Behoben
- FT8/FT4: Signal-Rausch-Abstand wird örtlich um das Signal geschätzt; bei schmalem Empfangsfilter zeigte er zuvor bis zu +30 dB.

## [0.0.8] – 2026-12-13

### Neu
- Empfängerleiste erweitert um NAR, Bandbreite (BW), NOTCH, DNF, NB und NB-Stufe – alles aus jedem Reiter erreichbar.
- Audio-Scope: vierte Ansicht „Equalizer“ im Stil grafischer Equalizer der 80er/90er (12 Bänder, LED-Segmente, fallende Spitzen).
- NF-Spektrum, NF-Kurve und Equalizer zeigen in AM und FM 0–5 kHz (sonst 0–3 kHz).
- Stumm als Knopf mit durchgestrichenem Lautsprecher (blau = stumm).
- KW-Hörplan und Baken: Spalte „Empfang“ mit geschätzter Empfangsqualität als farbige Balken (Ausbreitungsmodell aus Sonnenfluss und K-Index von NOAA, Tageszeit über der Strecke, Entfernung und Frequenz; braucht den eigenen Locator).

### Geändert
- Empfängerleiste so schmal wie möglich: Knöpfe nur so breit wie ihr Text, kurze Regler und Beschriftungen; bei schmalem Fenster bricht sie in eine zweite Zeile um.
- Verbindungsstatus oben rechts dreizeilig (Gerät, Port, Baudrate) und dadurch deutlich schmaler.

## [0.0.7] – 2026-12-13

### Neu
- Digital: Bei WSPR, FT8 und FT4 prüft das Programm die PC-Uhr über einen Zeitserver (PTB bzw. pool.ntp.org). Nur bei mehr als 0,5 s Abweichung erscheint ein Hinweis mit „Zeit korrigieren“; die Korrektur gilt für das Programm, die Windows-Uhr bleibt unverändert.
- Digital: CW-Encoder als Audiosignal (Tempo, Tonhöhe, Farnsworth, Betriebszeichen wie <SK>, weiche Flanken), vorerst nur im Selbsttest. Normales CW tastet weiterhin der FT-991A selbst.
- Digital: RTTY-Encoder (Baudot mit Buchstaben-/Ziffernumschaltung, weiche Tonübergänge), vorerst nur im Selbsttest.
- Digital: FT4-Decoder im 7,5-Sekunden-Takt und FT4-Encoder (nur Selbsttest).
- Digital: FT8-Decoder im 15-Sekunden-Takt (200–3000 Hz, mehrere Signale gleichzeitig, bis etwa -18 dB) mit Hinweis bei falsch gehender PC-Uhr. Verfahren nach ft8_lib (MIT-Lizenz).
- Digital: Sende-Encoder für FT8 (GFSK) und WSPR, vorerst nur im Selbsttest – das Programm sendet weiterhin nicht.
- Digital: Frequenzliste einklappbar; beim Empfang klappt sie von selbst ein, Text, Bild und WSPR-Liste bekommen den Platz.
- Digital: WSPR-Meldungen als Liste (Unterreiter „WSPR“) mit Rufzeichen, Locator, Leistung, Entfernung und Richtung vom eigenen Locator.
- Digital: PSK31-Decoder mit Frequenznachführung und Takterkennung – Signal im Spektrum anklicken, der Text erscheint im Unterreiter „Text“.
- Zentrale Sendesperre an der Schnittstelle: Befehle, die das Gerät auf Senden schalten würden, kommen nie beim FT-991A an (Vorbereitung für späteres Senden in den Digital-Betriebsarten).
- Kopfbereich: neue Empfängerleiste unter Display und S-Meter mit AF GAIN, Rauschsperre, Stumm, ATT, IPO/AMP, DNR und DNR-Stufe – in jedem Reiter erreichbar. Die einzelnen Leisten in DX-Cluster, Digital, KW-Hörplan und Baken entfallen.
- Kopfbereich: Audio-Scope neben dem NF-Spektrum (Aufteilung 3 : 1). Doppelklick wechselt zwischen Oszilloskop, NF-Kurve und NF-Pegel mit Spitzenwert; die Ansicht wird gespeichert.
- Kopfbereich: Programmname zweizeilig und schmaler – „FT-991A“ groß, darunter „Manager by dg1mlk.de“ in gleicher Breite.
- KW-Hörplan: Spalte „WebSDR“ – ein Klick öffnet den WebSDR der Universität Twente auf der Frequenz der Sendung.

### Geändert
- Ein/Aus-Schalter (ATT, DNR usw.) zeigen nur ihren Namen, blau = ein. IPO/AMP zeigt nur die aktive Stufe (IPO, AMP1, AMP2).
- Frequenzanzeige: der kleine Signalbalken unter der Betriebsart entfällt, das S-Meter zeigt die Signalstärke.
- Versionsnummern ab jetzt ohne führende Null: auf 0.0.06 folgt 0.0.7.

### Behoben
- Verbindungsdialog: „Verbindung prüfen“ war je nach Bildschirmskalierung abgeschnitten.

## [0.0.06] – 2026-12-13

### Neu
- Regler wirken beim Ziehen sofort am Gerät (nicht erst beim Loslassen); ins Protokoll kommt nur der Endwert.
- Live-Betrieb: Block „Filter“ mit Bandbreite in den Stufen des Geräts (je nach Betriebsart und NAR), Schmalfilter und IF-Shift (±1200 Hz). WIDTH und IF SHIFT auch in der Funktionsliste.
- Kopfbereich: „by dg1mlk.de“ unter dem Programmnamen, ein Klick öffnet die Programmseite.
- Kopfbereich: Frequenzanzeige 70 px schmaler, das NF-Spektrum bekommt den Platz.
- Speicherkanäle: Frequenzen einheitlich mit vier Nachkommastellen, Kommas stehen untereinander.
- Live: neu angeordnet – Frequenzzeile kompakt (Band und Betriebsart als Auswahl, Knopfreihen mit ▾), vier Spalten Empfang / Filter / Senden / FM, CW und Anzeige; Schalter als Knopf-Raster, nur Regler als eigene Zeilen. Deutlich weniger Scrollen.
- Digital: Betriebsart wählbar (Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, PSK31) mit Frequenzvorschlägen je Band, Decoder schaltet beim Einstellen mit; AF GAIN, Rauschsperre und Stumm direkt im Reiter; CW-Ton wird nachgeführt.
- Digital: übersichtlichere Anordnung (vier Frequenzzeilen, Spektrum neben der Ausgabe, scrollbar in kleinen Fenstern); CW-Decoder robuster bei schwachen, verrauschten Signalen (Glättung, getrennte Schaltschwellen, Störimpulse ausgeblendet, Tempo wird nachgeführt).
- Digital: Klick in Spektrum oder Wasserfall übernimmt die Tonfrequenz für den Decoder (CW-Ton, RTTY-Mitte, Suchhilfe in der Automatik).
- Live: PROC und MIC-EQ zeigen den Zustand richtig an (das Gerät meldet 0/1, nicht 1/2 wie im CAT-Handbuch).
- Kopfanzeige: Betriebsarten-Menü mit gut lesbarer Schrift, aktuelle Betriebsart hervorgehoben.
- Neuer Reiter „Baken“: die 18 Baken des NCDXF/IARU-Bakenprojekts (14,100 bis 28,200 MHz). Er zeigt live, welche Bake gerade auf welcher Frequenz sendet und wann jede Bake auf dem gewählten Band dran ist; mit eigenem Locator auch Entfernung und Richtung. Ein Klick stellt die Frequenz in CW ein.
- KW-Hörplan: Filter „Land“ nach dem Senderstandort, mit Anzahl der Sendungen je Land.
- KW-Hörplan: Angaben zur Sendung – Senderstandort, Sendeleistung (wo bekannt), Sprachen, Zielgebiet und Gültigkeit unter der Liste und als Tooltip; mit eigenem Locator auch Entfernung und Richtung. Land und Zielgebiet im Klartext; die Suche findet auch Ländernamen.
- DX-Cluster: Empfangseinstellungen direkt im Reiter – ATT, IPO/AMP, DNR und DNR-Stufe (wie im KW-Hörplan).

## [0.0.05] – 2026-12-13

### Neu
- **Hilfe im Programm** (Knopf „Hilfe“ oben rechts oder Taste F1): ausführliche Anleitung zu allen Reitern mit Kapitelliste und Suche; F1 öffnet direkt das Kapitel zum offenen Reiter. Unter „Versionen und Änderungen“ stehen alle Änderungen seit der ersten Version. Die Anleitung ist vorerst deutsch, Übersetzungen folgen.
- **Frequenz und Betriebsart einstellen:** In der Kopfanzeige Frequenz anklicken und eingeben, mit dem Mausrad über einer Ziffer abstimmen, Betriebsart per Klick wählen. Im Live-Reiter neuer Block „Frequenz und Betriebsart“ mit Eingabefeld, − / + mit Schrittweite, Knöpfen für alle Betriebsarten und Bandknöpfen 160 m bis 70 cm (merken sich je Band die letzte Frequenz und Betriebsart). Es werden nur Frequenz und Betriebsart gesetzt; aus dem Speicherbetrieb geht es vorher in den VFO, kein Speicherkanal wird verändert.
- **KW-Hörplan in allen Sprachen:** Auswahl „Sprache“ mit Deutsch, Englisch, Französisch, Spanisch, Italienisch und 16 weiteren Sprachen oder alle; vorgewählt ist die Sprache der Oberfläche. Die Suche findet jetzt auch Land und Zielgebiet. Der beiliegende Plan enthält rund 7.000 Sendungen; ein älterer, nur deutscher Stand wird automatisch neu geladen.

## [0.0.04] – 2026-12-13

### Neu
- KW-Hörplan: Empfangseinstellungen direkt im Reiter – ATT, IPO/AMP, DNR und DNR-Stufe (gleicher Stand wie im Live-Betrieb).
- Update-Hinweis auch bei laufendem Programm: Es sieht alle 3 Stunden nach einer neuen Version und öffnet dann einmal das Update-Fenster mit den Änderungen (während eines Gerätevorgangs erst danach). Abschaltbar unter „Info“.

### Behoben
- KW-Hörplan: Nach „Aktualisieren“ blieb „Sendeplan wird geladen …“ stehen, obwohl der Plan geladen war.
- Kopfbereich: S-Meter, Balken, NF-Spektrum und Frequenzanzeige sind gleich hoch und auf einer Linie ausgerichtet.
- KW-Hörplan: Die Liste flimmert nicht mehr, während das Gerät verbunden ist (sie wird nur noch bei einem Frequenzwechsel neu gezeichnet).

## [0.0.03] – 2026-12-13

### Neu
- Reiter **DX-Cluster**: Verbindung zu einem DX-Cluster (Telnet, Adresse und Rufzeichen selbst eingeben), Meldungen nach Band, Betriebsart und Rufzeichen filtern. Ein Klick auf eine Meldung stellt Frequenz und Betriebsart am FT-991A ein (FT8/FT4 auf die übliche Dial-Frequenz, PSK 1 kHz tiefer, SSB unter 10 MHz in LSB). Aus dem Speicherbetrieb wird dafür zuerst in den VFO gewechselt; es wird kein Speicherkanal überschrieben.
- Reiter **Digital** (übernommen aus dem Shortwave Decoder): Empfang über die USB-Soundkarte des FT-991A mit Spektrum, automatischer Erkennung und Decodern für CW, RTTY, Wetterfax, SSTV und WSPR.
- **Oberfläche in 5 Sprachen**: Deutsch, English, Français, Español, Italiano. Umschalten über den Knopf 🌐 oben rechts (wirksam nach Neustart); ohne eigene Wahl gilt die Sprache des Setups bzw. von Windows. Auch das Setup gibt es in diesen 5 Sprachen.
- Lizenz: ab dieser Version wie beim Shortwave Decoder – kostenlos nutzbar, alle Rechte vorbehalten (bisherige Versionen bleiben Apache-2.0). Updates und Downloads nur noch über dg1mlk.de (Manifest mit SHA-256).
- Neuer Reiter KW-Hörplan: deutschsprachige Kurzwellensendungen mit Zeit (UTC und Ortszeit), Frequenz, Band, Sendetagen und Zielgebiet; laufende Sendungen sind markiert, ein Klick stellt die Frequenz in AM am FT-991A ein. Daten aus dem EiBi-Sendeplan (eibispace.de), ein Stand liegt bei, „Aktualisieren“ lädt den Plan der laufenden Saison.
- Update-Hinweise: Das Update-Fenster zeigt übersichtlich, was die neue Version bringt; nach einem Update erscheint einmalig „Neu in Version …“ mit allen Änderungen.
- Einheitliches Design: Auswahlfelder, Bildlaufleisten und Unterreiter (z. B. im Reiter Digital) passen jetzt zum dunklen Programmdesign.
- DX-Cluster: Adresse und Rufzeichen werden sofort gespeichert, nicht erst beim Verbinden.
- Kopfbereich mit Messinstrumenten: PO, SWR und ALC als Balken sowie NF-Spektrum mit Wasserfall (0–3 kHz aus dem USB-Audio, Farben wie bei üblichen Bandskopen; Klick schaltet ein/aus). Bei schmalem Fenster bleibt nur das S-Meter. Zusätzliche S-Meter-Ansicht „Balken“.
- Analoges S-Meter im Kopfbereich mit vier Ansichten (klassisch beleuchtet, dunkel mit Zahlenwert, Doppelskala S/PO, Kantenzeiger) – Doppelklick schaltet um, die Wahl wird gespeichert. Beim Senden zeigt es Ausgangsleistung und SWR (nur Lesebefehle SM0, RM5, RM6; das Programm sendet weiterhin nie).
- Aufgeräumtes Fenster: Die Knöpfe Öffnen, Speichern, Aus Gerät lesen, Ins Gerät schreiben und CSV-Export stehen jetzt nur noch in den Reitern Speicherkanäle und Menü-Einstellungen. Verbindung, Sprache und Info sitzen rechts in der Reiterzeile – eine Zeile weniger, mehr Platz für Live-Betrieb, DX-Cluster und Digital.
- Live-Betrieb: Lautstärkeregler **AF GAIN** (Schieberegler, Anzeige in Prozent) unter „Empfang und Filter“; bei neuer Installation auch als Favorit oben.
- DX-Meldung anklicken stellt die Frequenz jetzt exakt ein, auch beim Wechsel von CW nach SSB (vorher 700 Hz daneben, weil das Gerät beim Moduswechsel die CW-Ablage verrechnet).
- DX-Liste flimmert nicht mehr: sie wird nur noch bei echten Änderungen neu aufgebaut, neue Spots werden gesammelt übernommen.
- Nach dem Einstellen per DX-Meldung liest das Programm Frequenz und Betriebsart vom Gerät zurück und meldet im Protokoll „✓ Gerät bestätigt“ oder eine Abweichung.
- Selbsttest prüft zusätzlich DX-Cluster-Auswertung, Gerätesteuerung, die digitalen Decoder und die Übersetzungen.

### Geändert
- Umstellung auf .NET 10 (benötigt die kostenlose „.NET 10 Desktop Runtime“; das Setup prüft das und öffnet bei Bedarf die Download-Seite).

## [0.0.02] – 2026-12-12

### Behoben
- Setup öffnet nach der Installation nicht mehr die README (Windows fragte nach einem Programm für .md-Dateien).
- Update-Dialog zeigt die Version im Format 0.0.02.

## [0.0.01] – 2026-12-12

### Neu
- Menü-Einstellungen (001–153, offizielle Bezeichnungen und Wertebereiche) und alle Speicherkanäle über CAT lesen, bearbeiten, als JSON sichern und zurückschreiben, mit Prüfung und Vergleich.
- Reiter **Live-Betrieb**: Speicher direkt am Gerät aufrufen, Funktionen des F(M-LIST)-Menüs (RF PWR, MIC GAIN, PROC, MIC-EQ, VOX, MONI, AGC, DNR, DNF, NB, NOTCH, CONT, APF, SQL, Ton, METER …) auf einer Seite, Favoriten-Kacheln, S-Meter.
- Automatische Erkennung des „Enhanced COM Port“ und der Baudrate.
- Design im Stil des FT-991A (Display-Farbe aus Menü 006).
- Windows-Setup mit Lizenzdialog, Update-Prüfung über GitHub Releases (mit SHA-256-Prüfung).
