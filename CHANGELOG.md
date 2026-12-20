<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="CHANGELOG.en.md">English</a>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Änderungen

**Alle Neuerungen im Gimbo Backup, die neueste Version zuerst.**

[Download](../../releases) · [README](README.md)

</div>

## 2.8.0

- Ordner-Abgleich schneller: Viele kleine Dateien werden etwa doppelt so schnell kopiert. Gimbo schreibt fertige Kopien gebündelt auf die Platte statt einzeln und setzt jede Kopie über ihren offenen Griff an ihren Platz, das ist auch sicherer
- Mehr Schutz vor Programmen ohne Adminrechte: Sie können Gimbo nicht mehr über eine untergeschobene Sperre still abschalten. Befehle davor und danach, deren Programm oder Skript in einem Ordner liegt, den jedes Konto ändern darf, laufen bei automatischen Läufen nicht mehr mit vollen Rechten, der Aufgaben-Editor warnt vorher
- Geändertes Verhalten: Liegt ein Skript für die Befehle zum Beispiel unter `C:\Scripts` oder im Benutzerordner, führen automatische Läufe diesen Befehl nicht mehr aus, bis das Skript in einen geschützten Ordner (etwa unter „Programme“) zieht. Betrifft es den Befehl davor oder gibt es einen davor, startet der Lauf gar nicht, damit z. B. ein angehaltener Dienst nie aus bleibt. Befehle mit `cd`, `if`, `for` oder einer Änderung von `PATH` lassen sich nicht prüfen und gelten ebenso, ebenso `powershell` ohne `-NoProfile`, wenn es ein PowerShell-Profil in „Dokumente“ gibt, und ein inneres `cmd` ohne `/d`, wenn für das Konto ein AutoRun-Befehl eingetragen ist. Von Hand gestartete Läufe warnen nur
- Sicherungsspeicher: Aufräumen und Prüfen lesen gleiche Teile der Blocklisten nur noch einmal und sind bei vielen Ständen deutlich schneller; „nur Neues prüfen“ lässt keine Lücken mehr

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-16.svg" alt="16 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Beim Vergleich nach Inhalt gilt nach einem Lesefehler (etwa an einer gesperrten Datenbank) das nächste Dateipaar nicht mehr fälschlich als verschieden, Prüfungen nach dem Kopieren schlagen nicht mehr grundlos fehl |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Schlägt das Ersetzen fehl, nachdem die alte Fassung im Papierkorb liegt, liegt sie danach sicher wieder am Platz |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | „Nur Neues prüfen“ liest jedes angefasste Pack ganz, ein Schaden in Blöcken eines abgebrochenen Laufs bleibt nicht mehr bis zur nächsten vollständigen Prüfung unentdeckt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Das Prüfen eines einzelnen Stands scheitert nicht mehr an einem Schaden, den dieser Stand gar nicht braucht |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Eine zu kurze Pack-Datei gilt nicht mehr als geprüft |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ein gesperrter BitLocker-Stick (auch mit FAT32 oder exFAT) wird nie als Rettungsstick gelöscht, der Löschschutz findet Sicherungen auch in Ordnern wie „Windows“ |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Der Starteintrag der Rettung ist gleich nach dem Anlegen fest auf der Platte gespeichert |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Mit dem eingebauten Administrator-Konto oder ohne UAC bleiben feste Termine und Autostart erhalten, statt entfernt zu werden |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Protokolle von Echtzeit-Läufen, die aus dem Verlauf fallen, werden mitgelöscht und sammeln sich nicht mehr zu Hunderttausenden |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Befehle davor und danach: Umleitungen wie `2>&1` und `>nul` werden richtig verstanden; ein unsicherer Befehl danach verhindert den Lauf schon vor dem Befehl davor, ein angehaltener Dienst bleibt so nie aus |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Nach dem Einspielen von Einstellungen bleibt der vorige Stand als `.vor-import` erhalten, auch nach weiterem Speichern |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Das Einspielen zeigt eine neue Push-Adresse und einen neuen Berichtsordner, bevor sie übernommen werden |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Nach einem automatischen Update öffnet sich das Fenster nur, wenn es vorher offen war |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Schläft das NAS eines Abbild-Ziels, hängt das Fenster beim Start, nach Abbild-Läufen und auf „Wiederherstellen“ nicht mehr |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Wer die Seite „Wiederherstellen“ schnell verlässt und wiederkommt, sieht die Stände nicht mehr doppelt und wird nur einmal nach dem Kennwort gefragt |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Scrollen im Verlauf greift nicht mehr auf den Berichtsordner zu; fehlt ein Bericht, öffnet der Doppelklick wieder das Protokoll |

</details>

## 2.7.3

- Die Neuerungen eines gefundenen Updates stehen jetzt in derselben Schriftfarbe wie der Changelog, im hellen und dunklen Design

## 2.7.2

- Berichte öffnen sich wieder: Das Berichtsfenster blieb seit 1.1.17 leer und meldete „Das Datenverzeichnis konnte nicht erstellt werden“. Seine Browser-Daten liegen jetzt wieder unter `%LOCALAPPDATA%\GimboBackup\WebView2`

## 2.7.1

- Neues App-Icon ohne das kleine G, passend zur ganzen Gimbo-Familie. Nach dem Update lädt Windows die Symbole einmal neu, damit Startmenü und Taskleiste gleich das neue zeigen
- Die Neuerungen eines gefundenen Updates erscheinen jetzt wirklich unter der Versionszeile (2.7.0 las sie aus den Release-Notizen nicht)

## 2.7.0

- Changelog in der App: Unter *Einstellungen › Updates und Info* stehen alle Versionen mit ihren Neuerungen und Fehlerbehebungen, zum Aufklappen und auch ohne Internet lesbar
- Findet Gimbo ein Update, zeigt es dessen Neuerungen gleich unter der Versionszeile, bevor du es installierst

## 2.6.0

- Updates sind jetzt signiert: Die App installiert ein Update nur, wenn seine Prüfsumme die Signatur mit dem Gimbo-Schlüssel trägt. Der Schlüssel liegt nur beim Entwickler, ein übernommenes GitHub-Konto allein kann darum kein falsches Update mehr verteilen. Ein Update ohne gültige Signatur wird weder angeboten noch geladen
- Das Update auf diese Version läuft noch ohne Signaturprüfung, weil die bisherige Version sie nicht kennt. Ab hier ist jedes Update geprüft

## 2.5.0

- Großes Sicherheits-Update: Gimbo schreibt, liest und löscht nur noch genau dort, wo der Abgleich es geplant hat. Ein Programm ohne Adminrechte kann Gimbo über untergeschobene Ordner-Verknüpfungen weder fremde Dateien lesen noch an geschützte Orte schreiben oder löschen lassen. Geöffnete Dateien liest Gimbo aus einer Schattenkopie des Laufwerks, auf dem die Quelle wirklich liegt
- Geändertes Verhalten: Eine Verknüpfung (Junction, symbolischer Link) auf dem Weg zu Quelle oder Ziel gilt nur, wenn ein Administrator oder Windows sie angelegt hat, sonst meldet Gimbo die Seite als nicht lesbar. Ist der Versionsordner selbst eine Verknüpfung, endet der Lauf mit einer Warnung und räumt dort nichts auf
- Automatik: Ein NAS oder Netzlaufwerk darf kurz hängen, ohne dass Aufgaben ausfallen; ein BitLocker-Stick startet seine Aufgabe, sobald er entsperrt ist; wechselt eine Aufgabe auf einen anderen, schon steckenden Stick, läuft sie gleich los
- Getestet auf echten FAT32- und exFAT-Laufwerken, mit echter Schattenkopie und mit einem Laufwerksstamm (`E:\`) als Ziel. Die Installation über winget gibt es nicht mehr, Updates kommen wie bisher direkt aus der App. Dazu weitere Fehler behoben (Liste unten)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-17.svg" alt="17 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Auf FAT32- und exFAT-Sticks wird eine geänderte Groß-/Kleinschreibung jetzt wirklich übernommen, vorher blieb dort der alte Name stehen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Erzwingt ein NAS seine eigene Schreibweise, meldet Gimbo das als Warnung statt bei jedem Lauf erneut „angeglichen“ |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Versionsordner in OneDrive oder auf einem Laufwerk mit Deduplizierung wird wieder aufgeräumt und wächst nicht mehr ohne Ende |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Liegt die Quelle unter einem eingehängten Laufwerk, kommen geöffnete Dateien aus der Schattenkopie des richtigen Laufwerks; das Protokoll nennt die Schattenkopie nur noch, wenn wirklich daraus gelesen wird |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Merkdatei, Berechtigungen, Zeiten und Attribute werden nie über eine untergeschobene Verknüpfung geschrieben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die fertig geprüfte Zwischendatei lässt sich vor dem letzten Umbenennen nicht mehr austauschen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Versionsordner ohne Gimbo-Merkdatei wird nicht mehr übernommen, fremde Dateien darin werden nie aufgeräumt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ist ein Ordner auf dem Weg zu Quelle oder Ziel nicht erreichbar, nennt Gimbo den echten Fehler statt eines Hinweises auf eine Verknüpfung |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Verschwindet eine Datei während des Kopierens aus der Quelle, heißt es „Quelle nicht mehr vorhanden“ |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Fehlt wegen fehlender Rechte die Wurzel oder der Versionsordner, lässt sich das nicht mehr über die Ausnahme „Zugriff verweigert“ als Erfolg verbuchen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Beim Aufräumen des Speichers werden verwaiste Daten wieder freigegeben statt auf Dauer behalten, mit einem Tag Spielraum für falsch gehende Uhren |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein NAS, das kurz nicht antwortet, gilt nicht mehr gleich als weg, wartende Aufgaben fallen nicht mehr aus |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Netzlaufwerke mit Laufwerksbuchstaben werden im Hintergrund geprüft und lassen das Fenster nicht mehr hängen |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein BitLocker-Stick startet seine Aufgabe auch, wenn er erst nach dem Einstecken entsperrt wird |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Konnte ein Laufwerk-Lauf wegen einer laufenden Wiederherstellung nicht starten, wird er danach nachgeholt |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Wechselt eine Aufgabe auf einen anderen, schon steckenden Stick, läuft sie gleich los |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ist die Programmdatei beim Update kurz gesperrt (z. B. vom Virenscanner), versucht Gimbo den Austausch und das Zurücknehmen mehrmals |

</details>

## 1.1.17

- Sicherheit: Die DLLs von WPF und WebView2 liegen jetzt neben der EXE im Programmordner statt im Temp-Ordner des Kontos, Gimbo folgt keinen Ordner-Verknüpfungen mehr, die ein Programm ohne Adminrechte untergeschoben hat, und Einstellungen, Verlauf und Protokolle liegen jetzt im geschützten Ordner `C:\ProgramData\GimboBackup` (beim ersten Start übernommen). Eine ungeschützte alte Aufgabenliste wird nicht übernommen, sondern beiseitegelegt und gemeldet. Der Installer installiert immer unter „Programme“
- Termine mit „Nicht im Akkubetrieb“ werden nachgeholt, sobald der Laptop wieder am Netz hängt, statt bis zum nächsten Termin auszufallen. Dazu weitere Fehler aus 1.1.16 behoben (Liste unten)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-45.svg" alt="45 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei verschiedene Gimbo-Speicher am gleichen Pfad werden beim Abgleich nicht mehr vermischt, nur dieselbe Kopie wird gespiegelt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ein misslungenes Update wird wieder zurückgenommen, wenn die neue Version nicht ganz hochkommt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine unlesbare alte Aufgabenliste lässt die eigene nicht mehr bei jedem Start als beschädigt erscheinen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Deinstallieren entfernt auch den Starteintrag der Rettung und ihr Abbild |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Wartezeit des Bootmenüs wird nur aus geschützten Dateien zurückgestellt und bei einem Lesefehler nie gelöscht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Das Einrichten des Sticks scheitert nicht mehr an veralteten Partitionsangaben |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein leerer Kartenleser oder ein Laufwerk ohne Dateisystem blockiert das Zurückschreiben nicht mehr |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Auf einem NAS wird der freie Platz für ein VHDX-Abbild jetzt wirklich geprüft |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Alle n Stunden“ startet schon am ersten Tag zur richtigen Zeit |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ist Gimbo bei einem anderen Konto offen, gehen Aufträge an das laufende Programm nicht mehr verloren |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein ausgeschaltetes NAS lässt das Fenster beim Anstecken von Laufwerken nicht mehr hängen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Handy-Meldungen gehen im eigenen Netz wieder über http |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Bei unbegrenzter Aufbewahrung bleiben alle Protokolle erhalten |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Vorabversionen werden beim Update richtig verglichen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Speichern bindet eine Aufgabe nicht mehr still an einen anderen Stick; ein neu formatierter Stick oder ein neuer PC wird gebunden, indem man den Ordner über „Durchsuchen“ neu wählt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | USB-Festplatten zählen als Wechsellaufwerk, Netzlaufwerk-Buchstaben werden mit Hinweis auf den Netzwerkpfad abgelehnt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Speichern einer Aufgabe friert bei schlafendem NAS nicht mehr ein, und unterwegs lässt sich eine Abbild-Aufgabe trotzdem speichern |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Handy-Meldungen über http gehen an weitere Heimnetz-Adressen, aber nicht mehr an öffentliche .box-Namen |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein aus einer Benachrichtigung geöffneter Bericht bleibt offen, auch wenn Gimbo auf Netzstrom wartet |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Deinstallieren stört keine laufende Wiederherstellung, räumt nach einem Hänger aber Starteintrag und Arbeitsordner auf |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Bilder der Benachrichtigungen liegen im Programmordner, Berichte und Protokolle schreibt nur noch Gimbo selbst |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Berichte aus dem Verlauf öffnen sich nur noch aus dem Berichtsordner, und das Aufräumen alter Berichte löscht nichts außerhalb |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Knopf „Datenordner“ entfällt, weil der Ordner jetzt nur Administratoren gehört |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Rettung nutzt die Tastaturbelegung des Kontos, und während des Zurückschreibens gedrückte Tasten wählen keinen Menüpunkt mehr |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Das Kennwort bleibt in der Befehlszeile der Rettung verdeckt |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Speicher in Mount-Ordnern und tiefer liegende Speicher werden in der Rettung direkt gefunden, und der Bau des Sticks benennt keine Sicherungsordner mehr um |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Abbrechen beendet DISM sauber, Ausgaben von Werkzeugen gehen nicht mehr verloren, die aktuelle Wiederherstellungsumgebung wird bevorzugt und der Platz großzügiger geschätzt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Fehlt die Datei eines Packs, bleibt ein doppelter Block erhalten statt beim Aufräumen gelöscht zu werden, und ein Neuaufbau des Index löscht im selben Lauf keine unlesbaren Packs |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Das Berichtsfenster lädt nichts mehr von außen nach, ältere Berichte öffnen sich wieder, und scheitert das Aufräumen der Berichte, kommt ein Hinweis |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Pfade über eine Ordner-Verknüpfung eines normalen Kontos werden überall mit einem klaren Hinweis abgelehnt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | „Durchsuchen“ eines Abbilds lässt immer 5 GB auf C: frei |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | DISM arbeitet beim Bau des Rettungssticks in einem eigenen Ordner |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Deinstallieren wartet nicht mehr unnötig, und ein Update von 1.1.16 wird auch bei langsamem Start nicht zurückgenommen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Pfad, der nach „Durchsuchen“ wieder von Hand eingetippt wird, bindet die Aufgabe nicht mehr an das Laufwerk, das gerade dort steckt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein vom Neuaufbau des Index verworfenes Pack wird auch beim nächsten Aufräumen nicht gelöscht, solange Blöcke als verloren gelten |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Wenn Ziel angeschlossen“ startet auch, wenn die Platte schon beim Start steckt oder während einer Pause angesteckt wurde |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit-Abgleich mit abgezogenem Ziel wartet still, statt alle 5 Minuten fehlzuschlagen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Aufgaben aus einer eingespielten Einstellungs-Sicherung sind danach ausgeschaltet, bis man sie prüft und einschaltet |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Versionsordner ohne Merkdatei von Gimbo werden nie aufgeräumt (z. B. ein Screenshot-Ordner), nur eine Warnung im Protokoll |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Liefert die Platte nur noch Lesefehler (z. B. USB-Adapter nach einem Reset), bricht die Sicherung ab, statt einen Stand voller Nullen zu speichern |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Hinweis im Editor, wenn ein BitLocker-Laufwerk ohne Verschlüsselung der Sicherung abgebildet wird |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Das Update von 1.1.16 wird beim Bau mit der EXE allein geprüft, und die Rückmeldung an 1.1.16 kommt auch bei nicht abgesichertem Ordner an |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Das Update versucht es erneut, wenn der Virenscanner eine neue Datei kurz festhält |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Die Deinstallation entfernt nur noch Gimbos eigene Dateien, keine fremden DLLs im selben Ordner |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Installer erkennt Gimbo auch in einer anderen angemeldeten Sitzung und beendet es dort nicht hart |

</details>

## 1.1.16

- Jedes Windows-Konto hat wieder seine eigene Aufgabenliste (unter `C:\ProgramData\GimboBackup\<Konto>`). Auf PCs mit mehreren Admin-Konten blieben in 1.1.14 die Aufgaben des zweiten Kontos unsichtbar, und seine Zeitpläne wurden entfernt. Ein misslungener Umzug leert die Zeitpläne nicht mehr, die alte Liste bleibt als `jobs.json.migriert` erhalten
- Der Rettungsstick nimmt nie die Platte mit der Startpartition von Windows und leert den Stick selbst, nachdem er ihn erkannt hat. Dazu weitere Fehler in Rettung, Abgleich und App behoben (Liste unten). Tragbare Kopien in Benutzerordnern bekommen keine Zeitpläne und keinen Autostart, Gimbo sagt dann, wie es geht

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-18.svg" alt="18 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Beim Update-Neustart speichert das alte Programm nichts mehr und kann so keine gerade eingespielten Einstellungen überschreiben |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine langsam startende neue Version wird nicht mehr fälschlich als kaputt zurückgenommen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Das Einrichten des Sticks prüft die Platte unmittelbar vor dem Leeren, ein umgesteckter Datenträger mit derselben Nummer wird nicht gelöscht |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Startreparatur hängt nicht mehr ohne Ende und nimmt bevorzugt das bcdboot des zurückgeschriebenen Windows |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein Laufwerk auf der Zielplatte, dessen Lage sich nicht lesen lässt, stoppt das Zurückschreiben vor dem ersten Schreiben |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ein VHDX-Abbild lässt sich auf ein NAS legen, ein FAT32-Ziel für große Abbilder wird vorher abgelehnt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ändert Windows während der Sicherung die EFI- oder Wiederherstellungspartition, warnt der Lauf |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | „Durchsuchen“ eines Abbilds wartet nicht mehr jedes Mal 10 Sekunden |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eine zweite Kopie des eigenen Speichers wird wieder richtig gespiegelt, nur fremde Speicher im Ziel bleiben unangetastet |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Sehr lange Dateinamen behalten alle Versionen in einer Gruppe, auch mit Zähler |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ist ein NAS als Echtzeit-Quelle aus, hängt das Fenster nicht mehr alle 30 Sekunden, und ein abgezogenes Laufwerk löst keinen Fehllauf aus |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ist ein anderer Benutzer angemeldet, sagt Gimbo, warum der PC nicht heruntergefahren wurde |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Bericht und Verlauf werden nach einem Lauf im Hintergrund geschrieben, die Listen nur bei geöffneter Seite neu geladen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Echtzeit-Läufe verdrängen ältere Abbild-Läufe nicht mehr aus dem Verlauf |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Protokolldateien werden täglich aufgeräumt, auch bei unbegrenzter Aufbewahrung |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Beim Löschen einer Aufgabe verschwinden auch ihre gemerkten Abgleich-Listen und Protokolle |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Handy-Benachrichtigungen gehen nur über https und ohne Dateipfade |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Die Prüfung des Programmordners für Zeitpläne lehnt eine normale Installation nicht mehr fälschlich ab |

</details>

## 1.1.14

- Mehr Sicherheit: Die Aufgabenliste liegt jetzt in einem Ordner, den nur Administratoren ändern können (`C:\ProgramData\GimboBackup`), und wird beim ersten Start übernommen. Befehle vor und nach Aufgaben aus einer nicht sicheren alten Liste werden dabei entfernt, Gimbo sagt dann Bescheid. Ein Abgleich lässt Gimbo-Speicher im Ziel in Ruhe, Systemordner sind als Spiegel-Ziel gesperrt, und der PC fährt nicht mehr herunter, solange zurückgeschrieben wird. Dazu weitere Fehler im Speicher, beim Abgleich und in der App behoben (Liste unten)
- Exportierte Einstellungen enthalten keine gespeicherten Kennwörter mehr, beim ersten Lauf fragt Gimbo danach. Der Import zeigt vorher die enthaltenen Befehle

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-20.svg" alt="20 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein einmal falsch gelesener Block wird erst verworfen, wenn er auch beim zweiten Lesen falsch ist (wacklige USB-Verbindung) |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Spiegel löscht keinen Gimbo-Speicher im Ziel mehr, etwa den Abbild-Speicher eines anderen PCs auf derselben Platte |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Windows-, Programm- und Profilordner sowie die Wurzel des Systemlaufwerks sind als Ziel für Spiegel und Zwei-Wege gesperrt, auch für importierte Aufgaben |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Der PC fährt nach einem Lauf nicht herunter und schläft nicht ein, solange zurückgeschrieben oder ein Rettungsstick eingerichtet wird. Herunterfahren schließt andere Programme nicht mehr mit Zwang |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Eine Partition lässt sich nicht mehr zurückschreiben, während eine Aufgabe läuft |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit-, Leerlauf- und Laufwerk-Läufe beenden Gimbo nicht mehr und verbrauchen nicht die Wahl „nach diesem Lauf herunterfahren“ |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein Lauf von Hand setzt einen automatisch pausierten Lauf fort, statt ohne Grund zu warten |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Startet die neue Version nach einem Update nicht, nimmt Gimbo das Update zurück und läuft mit der alten weiter |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit merkt einen neuen Laufwerksbuchstaben, und „Ziel angeschlossen“ mit einem Netzwerkziel wird abgelehnt statt nie auszulösen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ein Abbild-Ziel auf dem gesicherten Laufwerk wird auch über subst- oder Netzwerk-Schreibweisen erkannt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Import spielt Einstellungen und Aufgaben ganz oder gar nicht ein |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Protokolle, Berichte und Links öffnen sich über den Explorer statt mit Administratorrechten |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Autostart und Zeitpläne werden nur eingerichtet, wenn Gimbo in einem Ordner liegt, den normale Konten nicht ändern können |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Liegt der Versionsordner auf demselben Laufwerk, kann ein gleichzeitig gespeichertes Dokument die alte Fassung nicht mehr löschen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Sehr lange Dateinamen, die sich nur am Ende unterscheiden, behalten im Versionsordner getrennte Versionen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Dateien, die bei OneDrive nur online liegen, werden ausgelassen statt heruntergeladen, und Verknüpfungen mit unlesbarer Kennung werden nicht durchsucht |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Stände aus einer neueren Version werden nicht mehr falsch gelesen, und das Aufräumen bricht dann sicher ab |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Verwaiste Packs werden nicht gelöscht, solange ein anderer PC aus dem Speicher liest |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein später geleerter Ordner verdrängt nicht mehr den eigenen Speicher daneben, und alte Stände eines früheren PC-Namens werden nach einem halben Jahr als Warnung gemeldet |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ungültige Zahlen in Speicherdateien auf einem NAS lassen Gimbo nicht mehr abstürzen oder hängen |

</details>

## 1.1.13

- Mehr Sicherheit: Stände anderer PCs werden nie mehr automatisch ausgedünnt, die Rückfrage vor großen Löschungen nennt alle Gründe, Befehle vor und nach einer Aufgabe hängen nicht mehr und laufen nur aus dem geschützten Datenordner, und im Rettungsstick wählt keine Zifferntaste mehr versehentlich eine Platte. Dazu weitere Fehler beim Abgleich, im Speicher und in der Rettung behoben (Liste unten)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-18.svg" alt="18 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Die Aufbewahrung dünnt nur noch Stände dieses PCs aus. Stände anderer PCs bleiben, bis man sie in der Speicherliste löscht (1.1.12 konnte einen aktiven Laptop als verlassen werten) |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Rückfrage vor großen Löschungen nennt alle Gründe, auch eine leere Quelle in einem anderen Paar |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein Befehl davor oder danach, der ein Programm im Hintergrund startet, lässt die Aufgabe nicht mehr ewig laufen |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Befehle davor und danach laufen nur, wenn Datenordner und Aufgabenliste den Administratoren gehören. Sie laufen im Programmordner und kommen nur gekürzt ins Protokoll, ohne Kennwörter aus der Befehlszeile |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Scheitert der Befehl danach bei einem Lauf ohne Änderungen, wird der Lauf als Warnung gezeigt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Knopf „Bericht“ in einer Benachrichtigung öffnet nur noch Berichte aus dem Berichtsordner |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Zifferntasten wählen bei der Zielplatte nichts mehr aus, „1“ griff sonst Platte 0 |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Der Rettungsstick selbst ist als Ziel gesperrt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Liegt der Versionsordner auf einem anderen Laufwerk, gilt eine Datei, die gerade benutzt wird, nicht mehr als gelöscht |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Bei Ketten zählt das Umbenennen eines Ordners nicht mehr als Löschen, und wenige Löschungen bremsen nicht mehr |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ist die gemerkte Liste des Zwei-Wege-Abgleichs beschädigt, wird nur zusammengeführt und nichts gelöscht |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Dateien mit sehr langem Namen lassen sich wieder in den Versionsordner legen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein vorhandener Ordner mit eigenen Dateien wird nicht mehr als Speicher übernommen, und das Aufräumen löscht nur Gimbos eigene Zwischendateien |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Nach einem Stromausfall legt Gimbo keinen zweiten Speicher mehr an, und das Anzeigen der Stände benennt keinen Ordner mehr um |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Läuft auf einem anderen PC gerade eine Wiederherstellung aus demselben Speicher im Netz, räumt dieser PC nicht auf |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine Abbild-Aufgabe und ein Spiegel auf dasselbe Laufwerk lassen sich wieder bearbeiten |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine kopierte Aufgabe verschwindet wieder, wenn man den Editor abbricht, und reparierte Aufgaben-IDs werden gespeichert |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Berichte sind kleiner, und die Berichtsliste lädt im Hintergrund |

</details>

## 1.1.12

- Mehr Schutz vor Datenverlust: Ganze Laufwerke als Ordner werden richtig gespeichert, „Alle Stände behalten“ bleibt erhalten, zwei Aufgaben dürfen nicht mehr in dieselben Ordner schreiben, und die Aufbewahrung gilt je PC. Dazu weitere Fehler beim Zurückschreiben, im Speicher und beim Abgleich behoben (Liste unten). Einstellungsdateien lassen sich ab jetzt nur noch mit Administratorrechten von Hand bearbeiten

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-16.svg" alt="16 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ein ganzes Laufwerk als Quelle oder Ziel (z. B. E:\) wird richtig gespeichert; bisher wurde daraus „E:“ und es wurde ein falscher Ordner abgeglichen. Gespeicherte Aufgaben werden beim Start repariert |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | „Alle Stände behalten“ bleibt beim Speichern im Editor erhalten, statt zu „1 Stand“ zu werden |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Zwei Aufgaben, die in dieselben Ordner schreiben, werden im Editor abgelehnt; eine Kopie öffnet sich gleich zum Anpassen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Doppelte Aufgaben-Kennungen werden beim Laden bereinigt, Kopien bekommen eindeutige Namen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Import von Einstellungen prüft die Aufgaben vollständig und lehnt unbrauchbare Dateien ab |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Kurz gesperrte Einstellungsdateien (z. B. durch einen Virenscanner) werden erneut gelesen, statt still eine ältere Fassung zu laden |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Der Datenordner ist nur noch für Administratoren beschreibbar, damit andere Programme der App keine Befehle unterschieben können |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Die Aufbewahrung gilt je PC: ein selten sichernder zweiter PC verliert seine Stände nicht mehr |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein beschädigter Teil einer Blockliste lässt das Aufräumen abbrechen, statt Abbilddaten zu löschen; Blöcke gelten erst nach einem vollständigen Neuaufbau als verloren |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ketten mit Unterordner: Würde ein großer Teil eines mitverwalteten Unterordners gelöscht, fragt Gimbo vorher nach |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Die VHDX zum Durchsuchen wächst nur noch um 1-MiB-Blöcke, und der Platzbedarf wird richtig geschätzt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Vor dem Sichern einer ganzen Platte wird sie nicht nur an der Größe, sondern an Modell, Seriennummer und Kennung erkannt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Fehlende Daten im Speicher werden vor dem Zurückschreiben erkannt, bevor das Ziel verändert wird |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Beim Zurückschreiben bleibt der PC wach, und Abbrechen fragt vorher nach und sagt danach, dass das Ziel neu beschrieben werden muss |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein Sicherungsspeicher hinter einer symbolischen Ordner-Verknüpfung wird beim Zurückschreiben geschützt |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Eine wartende Aufgabe hält den Laptop im Akkubetrieb nicht mehr wach, solange die laufende pausiert ist |

</details>

## 1.1.11

- Ketten-Sicherungen laufen wieder: Ein Spiegel lässt sich wieder weiter sichern, auch mit Versionsordner oder als Unterordner einer anderen Aufgabe. Dazu 14 Fehler in Abgleich, Speicher und Automatik behoben (Liste unten) und rund 950 Zeilen ungenutzter Code entfernt

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-14.svg" alt="14 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Spiegel lässt sich wieder weiter sichern (Kette), auch wenn er einen Versionsordner enthält – seit 1.1.10 wurde die Aufgabe abgelehnt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eine Einweg-Kette, deren Quelle ein Unterordner im Ziel einer anderen Aufgabe ist, wird nicht mehr abgelehnt; Spiegeln löscht dort nie fremde Originale |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ziele, die das Leeren des Schreibpuffers nicht kennen (WebDAV, manche NAS), brechen nicht mehr jede Kopie ab |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Echtzeit-Überwachung merkt sich höchstens 5000 geänderte Pfade und gleicht danach ganz ab, statt immer mehr Speicher zu belegen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Nachdem die Prüfung beschädigte Blöcke aussortiert hat, läuft das Aufräumen weiter bei jeder Sicherung, statt eine Woche lang abzubrechen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Stände eines PC-Namens, der seit 90 Tagen nichts gesichert hat (neu installiert, umbenannt), werden wieder ausgedünnt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Durchsuchen prüft vorher den freien Platz auf C:, und übrig gebliebene Durchsuchen-Dateien werden beim Start gelöscht |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Eine Leerlauf-Aufgabe läuft höchstens einmal pro Leerlauf, statt bei Mindestabstand 0 die ganze Nacht neu zu starten |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Eine wegen Akkubetrieb pausierte Aufgabe hält den Laptop nicht mehr wach |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Zwei gleichzeitige Aufträge der Aufgabenplanung melden keinen verfrühten Erfolg mehr |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Zwei Starts in derselben Sekunde melden der Aufgabenplanung keinen Fehler mehr, wenn die Sicherung lief |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Ein Termin, der beim Beenden von Gimbo Backup eintrifft, gilt als nicht gelaufen und wird nachgeholt |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Mehrere Aufgaben gleichzeitig“ erkennt auch Aufgaben, die in dieselben Ordner schreiben oder daraus lesen |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Die Vorführung (--demo) ändert keine echten Einstellungen, Berichte oder Verläufe mehr und nimmt keine geplanten Läufe an |

</details>

## 1.1.10

- Mehr Schutz vor Datenverlust: Gimbo Backup wurde gründlich durchgeprüft, 20 Stellen sind behoben (Liste unten). Aufgaben, deren Ordnerpaare ineinander liegen oder deren Versionsordner so heißt wie ein Ordner der Quelle, werden jetzt mit einer Meldung abgelehnt und müssen angepasst werden. Viele kleine Dateien zu kopieren dauert etwas länger, weil jede Kopie sicher auf der Platte landet, bevor sie die alte Fassung ersetzt

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-20.svg" alt="20 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ordnerpaare, die ineinander liegen oder denselben Zielordner nutzen, werden abgelehnt, statt dass Spiegeln die Dateien des anderen Paars löscht |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Jede Kopie wird vor dem Umbenennen auf die Platte geschrieben: nach einem Stromausfall bleiben keine Dateien voller Nullen zurück |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Sicherheitsbremse zählt bei „endgültig löschen“ auch Überschreiben mit, etwa wenn Erpressersoftware die Quelle verschlüsselt hat |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Ist das Netzlaufwerk beim Löschen nicht erreichbar, kommt eine gelöschte Datei nicht mehr zurück |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Große, dauerhaft geöffnete Dateien (etwa Outlook-PST) werden mit ihrem aktuellen Stand erkannt und gesichert |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Heißt der Versionsordner wie ein Ordner der Quelle, wird das gemeldet, statt den Ordner still auszulassen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Das Planen hängt nicht mehr bei sehr vielen gleich großen Dateien |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ist der Ordner mit den Ständen kurz nicht erreichbar, bricht das Aufräumen ab, statt den ganzen Speicher zu löschen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Beschädigte Blöcke werden nach der vollständigen Prüfung aussortiert, die nächste Sicherung speichert sie neu |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Sichern mehrere PCs in denselben Speicher, räumt die Aufbewahrung nur die Stände des eigenen PCs auf |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Die Prüfung nach der Sicherung liest vom Ziel selbst statt aus dem Zwischenspeicher von Windows |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Die Prüfung der neuen Blöcke merkt sich Geprüftes und liest nicht wochenlang den ganzen Stand neu |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ist ein Block wirklich verloren, meldet das Aufräumen das und gibt trotzdem Platz frei, statt dauerhaft abzubrechen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Bei einer liegengebliebenen Sperre eines anderen PCs sagt die Meldung, welche Datei sich löschen lässt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Liegt die Sicherung in einer eingebundenen VHDX, ist die Platte mit der VHDX-Datei als Ziel gesperrt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein fehlgeschlagenes Zurückschreiben erscheint als Fehler statt als Warnung |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | EFI- und Wiederherstellungspartition werden vor dem Lesen geleert, Änderungen während des Lesens ergeben eine Warnung |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Rettungsumgebung erkennt die gewählte Zielplatte auch an Modell und Plattenkennung wieder |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungsstick: ein gegen einen baugleichen Stick getauschter Stick wird vor dem Löschen erkannt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Wird der Neustart beim Wiederherstellen der Einstellungen abgelehnt, wird die Datei nicht Tage später doch eingespielt |

</details>

## 1.1.8

- Einstellungen sichern: Unter *Einstellungen › Updates und Info* lassen sich alle Einstellungen und Aufgaben in einer ZIP-Datei sichern und wiederherstellen, etwa für einen neuen PC oder nach einer Neuinstallation. Die Datei wird vor dem Einspielen geprüft, die bisherigen Einstellungen bleiben als `.bak` im Datenordner. Gespeicherte Kennwörter verschlüsselter Aufgaben gelten nur am selben PC mit demselben Benutzer, sonst fragt Gimbo beim nächsten Lauf danach

## 1.1.7

- Berichte liegen jetzt neben Einstellungen, Verlauf und Protokollen unter `%APPDATA%\GimboBackup\reports` statt in *Dokumente*. Vorhandene Berichte ziehen beim ersten Öffnen der Seite *Berichte* von selbst um, die Links im Verlauf funktionieren weiter. Ein selbst gewählter Ordner bleibt, wie er ist

## 1.1.6

- Berichte im eigenen Fenster: Berichte öffnen sich jetzt in Gimbo Backup statt im Browser, im Design der App. Mit Suche samt Trefferzähler, Zoom, Drucken mit Vorschau, Speichern als PDF, „Im Browser öffnen“ und „Im Ordner zeigen“. Abschaltbar unter *Berichte* und *Einstellungen › Arbeitsweise* (dann wie bisher im Browser)

## 1.1.5

- Pausieren und Fortsetzen: Ein automatischer Lauf, den die automatische Pause angehalten hat (PC in Benutzung, Vollbild, Akku), lässt sich jetzt von Hand fortsetzen und läuft dann bis zum Ende weiter. Bisher pausierte ihn die Automatik zwei Sekunden später wieder, etwa nachdem ein anderer Lauf seinen Bericht geöffnet hatte, und half nur Stoppen und neu Starten. Die Aufgabe zeigt jetzt „Pausiert (automatisch)“
- Rettungsstick: Die Prüfung vergleicht jetzt Block für Block und sagt, wie viel der Stick nicht richtig gespeichert hat und ab wo. Der Hinweis erscheint rot statt blau

## 1.1.4

- Aufgeräumt auf großen Bildschirmen: Im maximierten Fenster ziehen sich Aufgaben, Berichte, Verlauf, Zurückholen und Rettung nicht mehr über die ganze Breite, sondern stehen wie Übersicht und Einstellungen in einer mittigen Spalte (wie in den anderen Gimbo-Programmen)

## 1.1.3

- Rettung für mehrere PCs: Liegen Sicherungen mehrerer PCs auf einer Platte, zeigt die Rettung bei jeder den Namen des PCs und das Datum des neuesten Stands, auch in der Standliste und der Zusammenfassung vor dem Zurückschreiben. Bei verschlüsselten Sicherungen erscheint der PC erst nach dem Kennwort

## 1.1.2

- Ordner-Abgleich: App-Verknüpfungen von Windows (etwa `python.exe` oder `winget.exe` unter *AppData\Local\Microsoft\WindowsApps*) werden übersprungen statt als Fehler gemeldet, und „Das System kann auf die Datei nicht zugreifen“ (1920) zählt jetzt zur Ausnahme „Zugriff verweigert“

## 1.1.1

- Ruhigere, einheitliche Optik: Symbole durchgehend in der Akzentfarbe, große Zahlen in Schriftfarbe, Optionen mit grauen Symbolen. Farbe steht nur noch, wo sie etwas bedeutet: Status, Warnungen und das Lauf-Feld

## 1.1.0

- Lauf-Feld zeigt, was gerade geschieht: welche Datei kopiert, ersetzt, verschoben oder gelöscht wird und wohin, farbig je Art, mit den Schritten des Laufs und dem, was noch übrig ist (Änderungen je Art, Datenmenge, Zeit). In Übersicht, Aufgaben und Infobereich, abschaltbar
- Bericht nach jedem Lauf: was neu, ersetzt, verschoben oder umbenannt (von → nach) und gelöscht wurde und wohin die alte Fassung ging (Papierkorb, Versionsordner oder endgültig); bei Abbildern Laufwerke, Größen, neu gespeicherte Daten, Prüfung und Stand. Ein- und abschaltbar, auf Wunsch nur bei Änderungen, im Bericht Hell/Dunkel umschaltbar
- Neue Seite *Berichte* in der Seitenleiste: alle Berichte jederzeit abrufbar und filterbar, mit Speicherort und Aufbewahrung. Im Verlauf und im Hinweis nach dem Lauf öffnet ein Knopf den Bericht
- Ausnahmen: Dateien in Benutzung, verweigerter Zugriff, Änderungen während des Laufs, nicht lesbare Ordner und fehlende Schattenkopie lassen sich einzeln so einstellen, dass sie nicht als Fehler zählen und „in Ordnung“ nicht senken
- Helles Design besser lesbar: kräftigere Schrift, sichtbare Kartenränder und schärfere Darstellung

## 1.0.5

- Neues App-Icon: eigene Farbe und großes Motiv, in Taskleiste und Infobereich klar zu unterscheiden

## 1.0.4

- Installer als Hauptdownload: richtet Gimbo Backup unter *Programme* ein, mit Startmenü-Eintrag, Eintrag unter *Apps* und sauberer Deinstallation (beendet Gimbo und entfernt Zeitpläne und Autostart). Künftig auch über winget: `winget install Hiarni.GimboBackup`. Die ZIP ohne Installation gibt es weiter
- Sicherungsspeicher robuster: Ein beschädigter Stand macht die anderen nicht mehr unbrauchbar, eine gescheiterte lange Sicherung macht beim nächsten Versuch dort weiter, und ein beschädigter Index wird beim Aufräumen selbst neu aufgebaut
- Wiederherstellen: Bei Sicherungsständen mit mehreren Platten lässt sich die Platte wählen; Anzeige, Durchsuchen, Zurückschreiben und VHDX-Ausgabe beziehen sich auf sie
- Rettungsstick: Ein USB-Laufwerk mit Sicherungen oder dem Ziel einer Aufgabe wird nie als Stick angeboten oder gelöscht; die Seite sagt, warum es fehlt

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-58.svg" alt="58 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Eine kurz vor dem Termin angelegte Aufgabe lief erst am nächsten Tag |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Bei der Umstellung auf Winterzeit konnte ein Termin zweimal laufen |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Von der Aufgabenplanung gestartet, blieb Gimbo unsichtbar offen, wenn nebenher ein anderer Lauf lief |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Mehrere Windows-Benutzer: Autostart und Zeitpläne des einen wurden vom anderen überschrieben oder gelöscht |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Echtzeit: Nach einem Fehler der Überwachung oder einem wieder angesteckten Laufwerk wurden Änderungen nicht mehr bemerkt |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Echtzeit: Ausgeschlossene Dateien lösten Läufe aus, und ständige Änderungen verschoben den Lauf ohne Ende |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Echtzeit: Läufe ohne Änderungen füllten Verlauf und Protokollordner |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | „Nichts zu tun“ galt als Fehlschlag: Exitcode 1, keine Aktion danach, „zuletzt gesichert“ veraltete |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Der Befehl nach dem Lauf fehlte nach einem Abbruch oder Fehler, und Befehle liefen beim Abbrechen weiter |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Beenden, Neustart, Abmelden und Updates warten, solange eine Wiederherstellung oder der Bau der Rettung läuft |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Befehlszeile: „--list“ zeigte nichts, wenn Gimbo schon lief, und „--run“ meldete dann immer Erfolg |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Verlauf und Protokolle wurden erst gekürzt, wenn man die Einstellung änderte |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Die Verschlüsselung ließ sich für eine bestehende Sicherung umschalten, und ein falsches Kennwort fiel erst beim Lauf auf |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Nicht angeschlossene Laufwerke fehlten in der Auswahl des Aufgaben-Editors und wurden beim Speichern entfernt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Systemsicherung: Lag die Startpartition (EFI bzw. System-reserviert) auf einer anderen Platte, fehlte sie im Abbild |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | NTFS auf USB-Sticks und Speicherkarten ließ die Aufgabe scheitern, weil dort keine Schattenkopie geht |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | BitLocker: Direkt gelesene Laufwerke und der Rest hinter dem Dateisystem kamen teils verschlüsselt ins Abbild |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ein Fehler beim Abfragen des Schattenkopie-Speichers ließ die Sicherung scheitern |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Nach einem Fehler konnte eine Schattenkopie liegen bleiben |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Unlesbare Sektoren im freien Platz meldeten das Abbild als unvollständig |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | FAT/exFAT ohne bekannte Lage des Datenbereichs: Daten konnten fehlen, jetzt wird jeder Sektor gesichert |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ein Ziel in einem als Ordner eingebundenen Laufwerk wurde nicht erkannt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Der Neuaufbau des Index holte beschädigte Blöcke zurück, gegen die spätere Sicherungen entdoppelt hätten |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Das Aufräumen lief weiter, wenn die Sperre verloren ging (z. B. getrennte Netzverbindung) |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Legten zwei Aufgaben gleichzeitig dieselbe Sicherung an, überschrieb die eine die Schlüssel der anderen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein wegen eines Lesevorgangs verschobenes Aufräumen wurde nie nachgeholt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Wiederherstellen und Einbinden (auch auf dem Rettungsstick) schützen den gewählten Stand von Anfang an; Prüfen meldet keinen falschen Alarm mehr bei gleichzeitigem Aufräumen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Fehlte der Eintrag im Abgleich-Stand (z. B. erster Lauf abgebrochen), konnte „Links/Rechts gewinnt“ die neuere Fassung überschreiben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege „Neuere gewinnt“: Die ältere Fassung ging bei „Endgültig löschen“ verloren; jetzt kommt sie immer in die Versionen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege mit Inhaltsvergleich: Ein Unterschied bei gleicher Größe und Zeit wurde still übergangen; jetzt ist er ein Konflikt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Filter Alter/Größe: Eine frisch geänderte Datei mit alter Zielfassung wurde nie mehr übertragen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein unlesbarer Quellordner mit vielen Zieldateien schwächte die Sicherheitsbremse ab |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Namen, die sich nur in Groß-/Kleinschreibung unterschieden, wurden später ungefragt umbenannt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Bestimmte Schäden an der Stand-Datei ließen die Aufgabe bei jedem Lauf scheitern |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Quelle und Ziel ineinander über subst-Laufwerk, Verknüpfung oder Freigabe wurden nicht erkannt; Spiegeln konnte die Quelle löschen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eine während einer langen Kopie gespeicherte Zieldatei wurde überschrieben; jetzt wird sie übersprungen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Teilten sich Aufgaben einen Versionsordner, räumte jede ihn mit ihren eigenen Regeln auf |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Papierkorb: Bei Namen mit Punkt oder Leerzeichen am Ende konnte eine andere Datei getroffen werden; scheiterte das Ersetzen, fehlte die Zieldatei |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | „Versionen öffnen“ fand vorhandene ältere Fassungen nicht (relativer Ordner, mehrere Paare, Zwei-Wege, anderer Laufwerksbuchstabe) |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Scheiterte nach dem Zurückschreiben die Einrichtung des Windows-Starts, hieß es trotzdem „Fertig“ (auch in der Rettung und bei der VHDX-Ausgabe) |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Während einer Wiederherstellung, Prüfung oder Einbindung ließ sich ein zweiter Auftrag starten, der dann still verworfen wurde |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | „Durchsuchen“ öffnete im Explorer ein anderes Laufwerk als das der gewählten Partition |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Erneutes Durchsuchen derselben Platte brach mit einer Fehlermeldung ab |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Eine Partition ließ sich mit „alte IDs behalten“ nicht zurückschreiben, solange das Original angeschlossen war |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Lag die Sicherung auf einem subst-Laufwerk, war die Platte darunter beim Wiederherstellen nicht geschützt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Nach einem Absturz fehlte im Protokoll eines Laufs ein großer Teil; jetzt höchstens die letzten Sekunden |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Kleine USB-Platten (320 GB) galten als Stick |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ein Stick war von selbst vorgewählt |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Auf PCs mit ARM-Prozessor entstand ein unbrauchbarer Stick; jetzt erklärt die Seite, dass das dort noch nicht geht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Arbeitsordner der Rettung waren nicht gegen vorher angelegte Ordner und Verknüpfungen anderer Konten geschützt |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ließ sich der Starteintrag nicht entfernen, hieß es trotzdem „entfernt“ |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Kein Hinweis, wenn das Laufwerk des Starteintrags nachträglich mit BitLocker verschlüsselt wurde |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Der Rettungsstick konnte den Buchstaben eines gespeicherten Netzlaufwerks bekommen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Nach einem gescheiterten Erstellen blieb eine halbe Kopie (bis 1 GB) liegen |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Unbekannte Werte in den Aufgaben (z. B. von einer neueren Version) verfälschten die Aufgabe; jetzt wird sie ausgeschaltet, eine unlesbare Aufgabendatei wird gemeldet |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Hilfsdateien für Aufgabenplanung und Rettungsstick liegen nicht mehr im Temp-Ordner des Benutzers, wo andere Programme sie austauschen konnten |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Ein Klick auf eine Benachrichtigung bei geschlossenem Gimbo meldete „Befehl nicht verstanden“ |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Pausieren, solange der PC benutzt wird“ zeigte im Infobereich und in den Einstellungen verschiedene Stände |

</details>

## 1.0.3

- Update repariert: Die Programmdatei meldete seit 1.0.1 weiter Version 1.0.0, deshalb brach das Update nach dem Herunterladen ab und die Einstellungen zeigten die falsche Version

## 1.0.2

- Sicherer zurückschreiben: Die Zielplatte wird an Nummer, Größe, Modell und Seriennummer erkannt; ändert sich zwischen Auswahl und Schreiben etwas, wird nichts geschrieben. Geschützt sind jetzt auch die Startplatte des laufenden Windows und der Ort von Gimbo Backup selbst, die letzte Rückfrage nennt alle Warnungen. Einzelne Partitionen neben Windows (etwa D:) lassen sich jetzt zurückschreiben
- Rettungsstick: Die Liste zeigt auch USB-Sticks, die sich als feste Platte melden, und aktualisiert sich beim Ein- und Ausstecken von selbst. Starteintrag und Stick zeigen an, wenn ein neueres Rettungswerkzeug bereitsteht

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-32.svg" alt="32 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | „Alle n Stunden“ lief nur einmal am Tag; jetzt den ganzen Tag im Raster ab der Uhrzeit, wie die Windows-Aufgabe (höchstens alle 23 Stunden) |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Die App startete geplante Sicherungen bis zu zehn Minuten vor dem Termin |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | Ein wartender automatischer Lauf, der abgebrochen wurde, stand eine halbe Minute später wieder in der Schlange |
| <picture><img src="https://img.shields.io/badge/Zeitplan-F59E0B?style=flat-square" alt="Zeitplan"></picture> | „Bei der Anmeldung“ hielt den Mindestabstand zwischen zwei Läufen nicht ein |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Der PC konnte mitten in einer Sicherung in den Energiesparmodus gehen |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Wurde eine Aufgabe während ihres Laufs bearbeitet, ging das Ergebnis des Laufs verloren |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Befehle vor und nach dem Lauf mit Anführungszeichen (Pfade mit Leerzeichen) wurden verstümmelt |
| <picture><img src="https://img.shields.io/badge/L%C3%A4ufe-8B5CF6?style=flat-square" alt="Läufe"></picture> | Befehlszeile: Exitcode 1, wenn ein Lauf nicht gelingt, und „--exit“ beendet immer |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ein im Aufgaben-Editor eingegebenes, aber nicht gespeichertes Kennwort wurde gleich wieder vergessen; jetzt gilt es bis zum Beenden |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Ein falsch eingegebenes Kennwort blieb gemerkt, jeder weitere Lauf scheiterte; bei einer neuen Sicherung wird das Kennwort jetzt zweimal abgefragt |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Steckte unter dem Buchstaben des Ziels ein anderes Laufwerk, wurde dorthin gesichert |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | FAT- und exFAT-Laufwerke (z. B. USB-Sticks) werden für die Sicherung gesperrt oder vorher geleert, sonst gibt es eine Warnung |
| <picture><img src="https://img.shields.io/badge/Abbild-10B981?style=flat-square" alt="Abbild"></picture> | Fehlte der Startcode einer MBR-Platte, meldete der Lauf trotzdem Erfolg |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Aufräumen und Aufbewahrung konnten Daten löschen, die gerade zurückgeschrieben oder geprüft wurden; sie warten jetzt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | War das Ziel einmal voll, scheiterte jeder weitere Lauf; jetzt wird auch nach einem Fehler aufgeräumt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | „Index neu aufbauen“ konnte bei einer beschädigten Stelle gute Daten verwerfen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein gescheiterter Kennwortwechsel ließ das alte Kennwort weiter gelten |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Steckte unter dem gemerkten Buchstaben ein anderes Laufwerk, wurde damit abgeglichen; jetzt gilt das Laufwerk als nicht angeschlossen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Beim ersten Lauf überschrieb „Links/Rechts gewinnt“ auch neuere Dateien; jetzt gewinnt die neuere, die ältere kommt in die Versionen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Dateien, die sich auf keiner Seite geändert hatten, wurden bei jedem Lauf als Konflikt kopiert |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Sicherheitsbremse zählte ausgeschlossene Dateien mit und griff dadurch zu spät |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Filter wie „\Temp“ galt in jeder Ordnertiefe statt nur ganz oben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Im selbst gewählten Versionsordner wurden auch fremde Dateien mit Datum im Namen gelöscht |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Echtzeit: Ein fehlgeschlagener Lauf wurde nicht nachgeholt, und die eigenen Kopien lösten gleich einen zweiten Lauf aus |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ordner mit Punkt oder Leerzeichen am Ende, ein Ordner statt einer Datei gleichen Namens und geänderte Groß-/Kleinschreibung werden richtig abgeglichen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Liste der Ziele bot Platten als „kleiner: wird angepasst“ an, die danach abgelehnt wurden |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Schreibschutz und Offline wurden bei Partitionen nicht aufgehoben, und nach einem Abbruch konnte Windows alte Reste einhängen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Während der Prüfung stand der Fortschritt lange still, Fehler fehlten im Protokoll |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Den Rettungsordner können nur noch Administratoren ändern |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Eine Wartezeit von 0 Sekunden im Startmenü ließ den Starteintrag nie erscheinen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungswerkzeug: Zurück von „eine Partition“ zu „ganze Platte“ brach ab; das Protokoll bleibt jetzt nach dem Neustart erhalten |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Updates aus dem Netz werden nur noch mit Prüfsumme installiert |

</details>

## 1.0.1

- Ruhigere Einstellungen wie in den anderen Gimbo-Programmen: Was zusammengehört, steht in einem Kasten mit feinen Trennlinien, die Symbole sind schlicht grau. Einstellungen, die von der Zeile darüber abhängen, sind eingerückt, ausführliche Erklärungen stehen im Tooltip. Gilt für Einstellungen, Aufgaben-Editor und Rettung
- Fenstergröße zurücksetzen: ein Knopf unter Einstellungen > Start und Fenster stellt das Fenster wieder auf die ursprüngliche Größe, mittig auf dem aktuellen Bildschirm

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-2.svg" alt="2 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Die Auswahl „Selbst installieren“ war missverständlich: jetzt zwei Schalter, „Automatisch nach Updates suchen“ und eingerückt „Updates automatisch installieren“ |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ein Wechsel des Reiters in den Einstellungen speichert nicht mehr unnötig die Einstellungsdatei |

</details>

## 1.0.0

- Erste Version: System-Abbild und Ordner-Abgleich in einem Programm
- Abbild im laufenden Windows über Schattenkopien, nur belegte Bereiche, jeder Stand vollständig, gespeichert wird nur Neues; komprimiert, auf Wunsch verschlüsselt
- Aufbewahrung nach Tagen, Wochen, Monaten und Jahren, Stände anheften, Prüfung nach jeder Sicherung
- Ordner spiegeln, ergänzen oder in beide Richtungen, mit Versionsordner und Sicherheitsbremse bei ungewöhnlich vielen Löschungen
- Zurückholen: Stand als Laufwerk durchsuchen, Partition oder Platte zurückschreiben, als VHDX ausgeben
- Rettung: Rettungsstick und Starteintrag „Gimbo Backup Rettung“ holen Windows zurück, auch wenn es nicht mehr startet oder die Platte getauscht ist
- Zeitplan, Echtzeit, Leerlauf und „sobald das Ziel angeschlossen wird“, schonend im Hintergrund, Hinweise auch aufs Handy
