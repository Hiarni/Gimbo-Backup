<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="CHANGELOG.en.md">English</a>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Änderungen

**Alle Neuerungen im Gimbo Backup, die neueste Version zuerst.**

[Download](../../releases) · [README](README.md)

</div>

## 3.3.0

- Windows-Abbild: Ordner auslassen, zum Beispiel Spiele oder Downloads, Windows selbst bleibt vollständig; nach dem Wiederherstellen sind diese Ordner leer
- Abgleich in beide Richtungen: Wird das Laufwerk direkt nach dem Kopieren abgezogen oder fällt der Strom aus, löscht der nächste Lauf nicht mehr das Original
- Rettung: klare Schritte auf leeren Platten und Hinweise, bevor etwas schiefgeht, zum Beispiel bei noch angeschlossener Originalplatte
- Rettungsstick bitte einmal neu erstellen: Ältere Sticks können Abbilder mit ausgelassenen Ordnern nicht lesen

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-11.svg" alt="11 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Erzwingt ein NAS seine Groß- und Kleinschreibung, werden deine Dateien am PC nicht mehr zurückbenannt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein FAT32-Stick in einer anderen Zeitzone gilt beim Abgleich in beide Richtungen nicht mehr als komplett geändert |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ist nach dem Abgleich in beide Richtungen nicht sicher, ob alles angekommen ist, meldet Gimbo das als Hinweis statt „fertig“ |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Konfliktkopien behalten ihren Namen, auch wenn ein NAS seine Groß- und Kleinschreibung erzwingt |
| <picture><img src="https://img.shields.io/badge/Abbild-0EA5E9?style=flat-square" alt="Abbild"></picture> | Brichst du nur das Aufräumen oder die Prüfung nach dem Sichern ab, gilt die Sicherung trotzdem als gemacht und wird nicht mehr als überfällig gemeldet |
| <picture><img src="https://img.shields.io/badge/Abbild-0EA5E9?style=flat-square" alt="Abbild"></picture> | Hat eine MBR-Platte eine erweiterte Partition, sagt schon die Sicherung, dass sie nicht als ganze Platte zurückgeschrieben werden kann |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Räumt ein anderer PC denselben Speicher auf, während du wiederherstellst, bricht das Wiederherstellen nicht mehr mit „Pack-Datei fehlt“ ab |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Auf einer leeren Platte erklärt die Rettung jetzt, wie es weitergeht, statt im Kreis zu verweisen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Hinweis, wenn die Originalplatte beim Umzug noch angeschlossen ist oder Windows im falschen Startmodus zurückgeschrieben wird |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | „Jetzt aktualisieren“ startet nicht mehr neu, solange noch ein Fenster mit deinen Eingaben offen ist |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Ein automatisches Update wartet, wenn ein Kennwort nur bis zum Beenden gemerkt ist; geplante Sicherungen scheitern danach nicht mehr |

</details>

## 3.2.2

- Überfällige Sicherungen: Die Erinnerung kommt jetzt als Hinweis und auf Wunsch aufs Handy, höchstens einmal am Tag, bisher stand sie nur in der Übersicht
- Echtzeit: Aufgaben gelten nicht mehr als überfällig, nur weil sich lange nichts geändert hat

## 3.2.1

- Berichte: „Alle löschen“ funktioniert auch, wenn der Papierkorb in Windows abgeschaltet ist, nach einer Rückfrage wird endgültig gelöscht
- Aufgaben: Ordner auslassen klappt auch, wenn der Quellpfad mit Anführungszeichen eingefügt wurde oder über einen anderen Weg zum selben Ordner führt

## 3.2.0

- Neues Design „Warm“: heller Grund in Leinen und Braun für alle Fenster, Berichte, Hinweise und die Karte im Infobereich, wählbar in den Einstellungen

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-2.svg" alt="2 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Berichte-06B6D4?style=flat-square" alt="Berichte"></picture> | Als PDF gespeicherte und gedruckte Berichte sind immer hell und gut lesbar, auch wenn das Programm dunkel eingestellt ist |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | „Danach: Programm beenden“ bricht ein gerade ladendes Update nicht mehr ab |

</details>

## 3.1.0

- Neue Oberfläche, hell und dunkel, mit scharfer Schrift: alle Seiten, Fenster und Berichte, dazu die Karte im Infobereich
- Hinweise erscheinen als eigene Karten unten rechts und bleiben stehen, bis du wieder am PC bist
- Seitenleiste mit Namen oder nur mit Symbolen, umschaltbar direkt in der Leiste oder in den Einstellungen
- Mehr Details während des Laufs: Durchschnitt, Spitze, Dateien pro Sekunde, voraussichtliches Ende und eine Kurve der letzten Minute
- Ordner auslassen: per Auswahl für eine Aufgabe oder in den Einstellungen für alle
- Berichte: alle angezeigten auf einmal löschen, sie landen im Papierkorb
- Ordner-Abgleich: Fällt ein Laufwerk oder NAS mitten im Lauf aus, hält er sofort an, und eine zu große Datei auf FAT32 stoppt nicht mehr den ganzen Lauf

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-39.svg" alt="39 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Umbenannte OneDrive-Dateien, die nur online liegen, behalten ihre Kopie im Ziel |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eine Datei über 4 GB auf FAT32 (Ziel oder Versionsordner) hält den Lauf nicht mehr an, der Rest wird kopiert |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Fällt Laufwerk oder NAS mitten im Lauf aus, hält der Abgleich sofort an und vergisst nichts |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Verknüpfung auf einer Seite, echter Ordner auf der anderen: wird gemeldet statt still übergangen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Konflikte bei sehr langen Dateinamen und Dateien mit ungültigem Datum werden abgeglichen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eigener Versionsordner im Ziel: ältere Fassungen bleiben auch mit mehreren Ordnerpaaren |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Kurz vor dem Löschen gespeicherte Dateien kommen nicht mehr in den Papierkorb |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Reicht beim Aufräumen der Platz am Ziel nicht, wird der Rest beim nächsten Lauf nachgeholt |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Beschädigte Blocklisten und abgeschnittene Speicherdateien heilen mit der nächsten Sicherung |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Abgebrochenes Aufräumen wird nachgeholt, eine vorgestellte Uhr blockiert Prüfung und Neuaufbau nicht mehr |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Fällt eine von mehreren Platten aus, endet die Sicherung sofort statt erst Stunden später |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Liegt die Sicherung an einem nicht bestimmbaren Ort (z. B. VeraCrypt-Container), wird das Zurückschreiben abgelehnt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Abbrechen, bevor geschrieben wird, lässt das Ziel sicher unberührt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Hinweis vor und nach dem Überschreiben eines BitLocker-Laufwerks |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Offline geschaltete Klon-Platten lassen sich als Ziel nutzen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | „Verstanden“ gilt nur für das gewählte Ziel, Fortschritt und Abbrechen bleiben immer erreichbar |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ältere Fassungen aus Konflikten beim Zwei-Wege-Abgleich stehen unter „Zurückholen“ |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Vor dem Löschen eines Sticks nennt die Rückfrage Partitionen, die Windows nicht lesen kann |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Der Starteintrag schont das Rettungssystem eines zweiten Windows |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | NAS-Anmeldung in der Rettung prüft wirklich die eingegebenen Zugangsdaten |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Starteintrag auch in Hyper-V und wenn die Startpartition auf einer anderen Platte liegt |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Zahlenfelder nehmen nur ganze Zahlen: „1.5“ wird nicht mehr still zu 15 |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Ein gescheiterter Lauf kurz vor dem Termin ersetzt den Termin nicht mehr |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Kennwort und Verschlüsselung lassen sich nur mit erreichbarem Ziel ändern, das gespeicherte Kennwort geht nicht mehr verloren |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Zwei Wechselplatten am selben Buchstaben stören sich nicht mehr |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Beim Herunterfahren abgebrochene Läufe werden nachgeholt, nach einer Reise gilt sofort die neue Zeitzone |
| <picture><img src="https://img.shields.io/badge/Aufgaben-F97316?style=flat-square" alt="Aufgaben"></picture> | Der Hinweis im Editor passt zur gewählten Richtung |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Nach dem Lauf: Gimbo Backup beenden“ schließt das Programm nicht mehr mitsamt den Eingaben, während eine Aufgabe bearbeitet wird |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit-Aufgaben blockieren „Hardware sicher entfernen“ nicht mehr |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Wird eine eben kopierte Datei gleich wieder gelöscht, gleicht die Zwei-Wege-Echtzeit das jetzt sofort ab |
| <picture><img src="https://img.shields.io/badge/Berichte-06B6D4?style=flat-square" alt="Berichte"></picture> | Ohne Papierkorb (NAS) fragt das Löschen eines Berichts nach; ein volles Laufwerk hinterlässt keine halben Berichte |
| <picture><img src="https://img.shields.io/badge/Berichte-06B6D4?style=flat-square" alt="Berichte"></picture> | AltGr in der Suche verstellt den Zoom nicht mehr |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine schreibgeschützte Sicherung der Einstellungen wird nur einmal eingespielt, nicht bei jedem Start |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Bildschirmleser finden jetzt auch den Inhalt der Einstellungsreiter |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Update wartet, solange Gimbo Backup in einer anderen Benutzersitzung läuft |
| <picture><img src="https://img.shields.io/badge/Setup-22C55E?style=flat-square" alt="Setup"></picture> | Liegt eine alte Installation außerhalb von „Programme“, zieht das Setup sie dorthin um |
| <picture><img src="https://img.shields.io/badge/Setup-22C55E?style=flat-square" alt="Setup"></picture> | Deinstallieren wartet auf andere Benutzersitzungen, Autostart mit Sonderzeichen im Namen zieht mit um |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Wartende Aufgaben zeigen keine alten Zahlen, „heute“ und „gestern“ stimmen auch über Mitternacht |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Bildschirmleser nennen jetzt auch Knöpfe, die nur ein Symbol zeigen |

</details>

## 3.0.1

- Zwei-Wege-Abgleich: Bei „beide behalten“ bleiben auch nach einem Abbruch beide Fassungen erhalten, und wachsende Dateien wie Protokolle lösen keinen falschen Konflikt mehr aus
- Aufräumen gibt auch auf einem fast vollen Ziel Platz frei und bleibt bei beschädigten Speicherdateien nicht mehr hängen
- Kurze Aussetzer von NAS oder USB brechen Prüfen und Wiederherstellen nicht mehr ab, und das Fenster friert bei ausgeschaltetem NAS nicht mehr ein
- „Alles gesichert“ und die Erfolgsquote stimmen jetzt auch bei neuen Aufgaben und Läufen ohne Änderungen

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-40.svg" alt="40 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Wird vor dem ersten Lauf nach dem Update ein Ordnerpaar geändert oder entfernt, kommt Gelöschtes nicht zurück und Neues geht nicht verloren |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Wird die Aufgabe während eines Laufs geändert, bleibt kein veralteter Stand zurück |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Ein beschädigter gespeicherter Stand lässt den Lauf nicht mehr scheitern, es wird nur zusammengeführt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege, Konflikt „beide behalten“: Scheitert das Kopieren, bleiben beide Fassungen erhalten; eine gelöschte Konfliktdatei kommt nicht zurück |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Dateien, die beim Kopieren wachsen (etwa Protokolle), lösen keinen falschen Konflikt mehr aus |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Eine fremde Datei mit riesiger Nummer im Versionsordner lässt den Lauf nicht mehr scheitern |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Kurzer Aussetzer von NAS oder USB beim Lesen: Gimbo liest mit frisch geöffneter Datei noch einmal, statt Wiederherstellen oder Prüfen abzubrechen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Lässt sich eine Speicherdatei nicht öffnen, meldet die Prüfung sie und prüft den Rest weiter |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Aufräumen auf dem NAS: Geht eine Antwort verloren, zeigt der Index nicht auf schon gelöschte Daten |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Wird die Platte beim Prüfen abgezogen, bricht die Prüfung mit klarer Meldung ab, statt jeden Block einzeln zu melden |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein beschädigter Anfang einer Datendatei blockiert das Aufräumen nicht mehr dauerhaft |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein kurzer Aussetzer des NAS beim Prüfen meldet heile Daten nicht mehr als fehlend |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Große Erstsicherungen auf ein NAS laufen gegen Ende nicht mehr zunehmend langsamer |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Fällt das Ziel erst bei der Prüfung nach der Sicherung aus, gilt die gespeicherte Sicherung nicht mehr als fehlgeschlagen, sondern als erledigt mit Hinweis |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Aufräumen läuft wieder, auch wenn eine Indexdatei und ein Datenblock zugleich beschädigt sind |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Auf einem fast vollen Ziel gibt das Aufräumen Schritt für Schritt Platz frei, statt jedes Mal zu scheitern |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | „Ältere Fassungen öffnen“ sagt, wenn die Platte fehlt, statt „keine älteren Fassungen“ |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | VHDX ausgeben: Der Rest eines abgebrochenen Versuchs führt nicht mehr zu „Zu wenig Platz“ |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Zurückholen sagt bei ausgeschaltetem NAS „nicht erreichbar“ statt „noch keinen Sicherungsstand“ |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Eine verschlüsselte Aufgabe öffnet keine unverschlüsselten Sicherungen an ihrem Ziel |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Nach dem Zurückschreiben startet auch ein Windows, das beim Sichern nicht lief |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Liste der Sicherungsstände und der VHDX-Name zeigen die Ortszeit |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Liegt auf der zurückgeschriebenen Platte ein zweites Windows, weist Gimbo darauf hin |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Das Fenster friert beim Erstellen von Rettungsstick oder Starteintrag nicht mehr ein, auch bei ausgeschaltetem NAS |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungsstick: Auch Platten mit Ordner-Sicherungen ohne Aufgabe und mit eigenem Versionsordner werden erkannt und nicht gelöscht |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Danach: Beenden“ wartet auf eine laufende VHDX-Ausgabe, statt mitten hinein zu fragen |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Danach: Herunterfahren“ wirkt auch, wenn ein Echtzeit-Lauf zuletzt endet |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Eine ausgeschaltete Aufgabe startet nicht mehr aus der Warteschlange; Anhalten dort zählt als Abbruch |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Zwei Windows-Konten mit denselben Aufgaben löschen sich die Termine nicht mehr gegenseitig |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Danach: Gimbo Backup beenden“ meldet Skripten und der Aufgabenplanung das richtige Ergebnis von --run |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Aufgaben-Editor: Ein erst nach dem Öffnen angesteckter Stick wird wiedererkannt, ein anderer mit demselben Buchstaben nie beschrieben |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Einstellungen sichern klappt auch nach einem abgebrochenen Versuch unter demselben Namen |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Alte Lizenztexte bleiben nach Updates und nach dem Deinstallieren nicht mehr liegen |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Ziel nicht erreichbar“ steht nur noch da, wenn das Ziel wirklich fehlt; nach dem Anstecken oder einem Zielwechsel stimmen die Zahlen gleich |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Durchsuchen“ öffnet auch bei ausgeschaltetem NAS nach höchstens 2 Sekunden, das Fenster hängt nicht mehr |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Alles gesichert“ steht nur noch da, wenn jede eingeschaltete Aufgabe schon erfolgreich lief |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Läufe ohne Änderungen zählen in Ring und Erfolgsquote als Erfolg |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Falsche Beschriftungen berichtigt, letzte nur deutsche Meldungen übersetzt |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Wird der Aufgaben-Editor geschlossen, während „Durchsuchen“ noch wartet, geht kein Ordnerdialog mehr auf |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Klarere Texte beim Herunterfahren, bei älteren Fassungen auf dem NAS und beim Platzbedarf des Starteintrags |

</details>

## 3.0.0

- Mehr Verlass bei wackeligen Verbindungen: ein einmal falsch gelesener Block wird beim Prüfen, Wiederherstellen und Aufräumen ein zweites Mal gelesen, bevor er als beschädigt gilt
- Prüfen nennt die betroffenen Sicherungsstände, fehlende oder abgeschnittene Pack-Dateien speichert die nächste Sicherung von selbst neu
- Mehr Schutz: Für den Rettungsstick werden Platten mit Sicherungen, offline geschaltete Platten und die Platte von Gimbo Backup nie gelöscht; Wiederherstellen erkennt die gelesene Sicherung auch hinter einer Freigabe dieses PCs
- Ordner-Abgleich: Festplatten mit Lesekopf werden schonender beschrieben, Ketten von Ordnerpaaren reichen neue Dateien im selben Lauf weiter, Echtzeit meldet Fehlschläge

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-83.svg" alt="83 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Spiegeln auf eine geklonte Platte gilt nicht mehr als derselbe Ordner |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ein Paar mit Fehler verhindert die Rückfrage der Sicherheitsbremse für die anderen Paare nicht mehr |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Vergleich nach Inhalt: eine nur online liegende Zieldatei wird nach der Zeit verglichen statt als gleich zu gelten |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Laufwerksfreigabe des eigenen PCs (\\localhost\D$) zählt bei der Prüfung auf Überschneidungen als derselbe Ordner |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die Warnung bei zu wenig Platz prüft den Zielordner selbst, auch Bereitstellungsordner und Freigaben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Verschwindet ein Laufwerk mitten im Abgleich, endet er als Fehler, und geplantes Löschen gilt nicht als erledigt |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Alte Versionen werden weiter aufgeräumt, auch wenn das Versionieren inzwischen abgeschaltet ist |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Echtzeit: Fehlschläge und Hinweise melden sich jetzt, Wiederholungen ersetzen die Meldung |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Liest ein Paar das Ziel eines früheren Paars, kommen dessen neue Dateien im selben Lauf weiter |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Festplatten mit Lesekopf werden erkannt und mit weniger Threads beschrieben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ketten von Ordnerpaaren übernehmen neue Dateien im selben Lauf, auch in Gegenrichtung und beim ersten Lauf |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ketten mit eigenem Versionsordnernamen bleiben gültig, die alten Fassungen wandern nicht ins nächste Ziel |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Schreibt ein späteres Paar in die Quelle eines früheren, läuft das frühere im selben Lauf noch einmal |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Echtzeit-Abgleich durchsucht den Versionsordner nur noch höchstens stündlich, wenn keine neuen Versionen dazukamen |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ketten lassen Versionsordner anderer Paare mit eigenem Namen auch tiefer in Quelle oder Ziel aus |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Legt ein späteres Paar die Quelle eines früheren erst an, meldet der Lauf keinen Fehler mehr |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Zwei-Wege: Entfernt man ein Paar aus einer Aufgabe, holen die übrigen nichts Gelöschtes mehr zurück |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Fehlt eine Pack-Datei oder ist sie abgeschnitten, nimmt Prüfen ihre Blöcke aus dem Index; die nächste Sicherung speichert sie neu, statt still unvollständig zu sein |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein kurz unerreichbarer Indexordner auf dem NAS führt nicht mehr zu stundenlangem Neuaufbau oder doppelt abgelegten Daten |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Prüfen findet betroffene Stände nach einem Fehler deutlich schneller |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Bei einem abgeschnittenen Pack kommen beim Prüfen alle Blöcke hinter dem Ende aus dem Index |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein abgebrochener Neuaufbau des Index sperrt das Aufräumen nicht mehr eine Woche lang |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein kurzer Aussetzer gilt nicht mehr als „niemand liest“ oder dauerhaft als „Pack fehlt“ |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Prüfen nennt die Sicherungsstände, die ein Schaden betrifft |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein erfolgreicher Lauf löscht nur noch die eigenen Merkdateien abgebrochener Läufe, nicht die eines anderen PCs |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Der Schlüssel bleibt nach dem Schließen nicht mehr in Hintergrund-Threads zwischengespeichert |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Index-Neuaufbau: ist die Größe eines Packs kurz nicht lesbar, bleiben seine Einträge erhalten |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Aufräumen: ein Netzfehler lässt keine alte Indexdatei stehen, deren Packs danach fehlen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ließ sich eine Indexdatei kurz nicht lesen, wird sie später erneut gelesen statt bis zum Schließen zu fehlen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Geht die Antwort auf das Umbenennen verloren (NAS), wird derselbe Stand nicht doppelt geschrieben |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Aufräumen: ist eine Merkdatei abgebrochener Läufe nicht lesbar, bleiben deren Packs stehen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Ein einmal falsch gelesener Eintragskopf wird beim Index-Neuaufbau nicht mehr gleich verworfen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Beim Aufräumen werden umgepackte Daten zurückgelesen, bevor die alten gelöscht werden |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Prüfen meldet keinen Schaden mehr, wenn ein Teil einer Blockliste nur einmal falsch gelesen wurde |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Eine dauerhaft unlesbare Indexdatei lässt die volle Prüfung nicht mehr doppelt so lange laufen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Der Neuaufbau des Index verwirft einen Block erst, wenn er auch beim zweiten Lesen falsch ist |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Wiederherstellen und Durchsuchen halten das Fenster beim Vorbereiten nicht mehr an |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Scheitert das Wiederherstellen mitten im Schreiben, sagt die Meldung, dass das Ziel nur teilweise beschrieben ist |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein Sicherungsstand lässt sich nicht löschen, während seine Aufgabe läuft, und die Liste wird auch nach einem Fehler neu geladen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Große Platten brauchen beim Wiederherstellen deutlich weniger Arbeitsspeicher |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Vorabprüfung läuft im Hintergrund, die Oberfläche friert nicht mehr ein |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein Sicherungsspeicher unter einer Laufwerksfreigabe dieses PCs (\\localhost\E$) schützt seine Platte jetzt beim Wiederherstellen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Partition: scheitert schon die Vorbereitung, sagt die Meldung, dass das Ziel teilweise beschrieben ist |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein Sicherungsspeicher auf einer Freigabe dieses PCs (Name, eigene IP) ist beim Wiederherstellen geschützt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Das Fenster hängt nicht mehr an einem schlafenden Netzwerkspeicher |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Startreparatur führt im laufenden Windows kein Programm aus dem wiederhergestellten Abbild mehr aus |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Freigaben dieses PCs werden auch bei PC-Namen über 15 Zeichen erkannt |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Ein einmal falsch gelesener Block bricht die Wiederherstellung nicht mehr ab, er wird ein zweites Mal gelesen |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Eine VHDX-Ausgabe entsteht erst unter einem Zwischennamen; Beenden, Neustart und Update fragen vorher, automatische Updates und „Danach“ warten |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Der Zieldialog erkennt die Sicherungsplatte auch unter einem neuen Laufwerksbuchstaben |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungsstick: Ziele und Quellen der Aufgaben aller Konten werden nie gelöscht, eine unlesbare Aufgabenliste wird genannt und sperrt den Stick |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungsstick: Sicherungen auf dem Stick werden in jeder Ordnertiefe erkannt, bevor er gelöscht wird |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Platte, von der Gimbo Backup läuft, wird nie als Rettungsstick gelöscht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ziele auf einem Stick in einem Bereitstellungsordner oder hinter einer Freigabe dieses PCs sind geschützt |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ein nicht lesbarer Ordner auf dem Stick verhindert das Löschen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Rettungsseite wartet nicht mehr auf die Stick-Suche, eine neue Suche bricht die alte ab |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Eine offline geschaltete Platte (etwa ein Klon) wird nie als Rettungsstick gelöscht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Ein beschädigter Ordner auf dem Stick verhindert das Löschen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Die Rückfrage vor dem Erstellen nennt den Stick immer mit aktuellem Namen |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Der Rettungsstick wird nicht gebaut, während sich der Starteintrag ändert |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Rettungsstick: ein Ordner mit Lesefehler gilt als nicht prüfbar, eine Sicherung darunter wird nicht gelöscht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Das Rettungswerkzeug folgt auch im laufenden Windows keiner untergeschobenen Junction |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Lässt sich die Wartezeit des Startmenüs nicht zurückstellen, steht im Protokoll, wie es von Hand geht |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Während ein Stand gelöscht wird, wartet ein geplanter Lauf derselben Aufgabe statt zu scheitern |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit meldet dasselbe Problem nur einmal, statt bei jedem Lauf |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Echtzeit Zwei-Wege: eine Änderung an einer gerade abgeglichenen Datei löst einen Folgelauf aus |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | Läufe von Hand starten nicht, während wiederhergestellt oder ein Stand gelöscht wird, und sagen warum |
| <picture><img src="https://img.shields.io/badge/Automatik-F59E0B?style=flat-square" alt="Automatik"></picture> | „Ziel angeschlossen“ holt einen Lauf nach, der während des Löschens eines Stands fällig war |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Aus dem alten Ordner übernommene Einstellungen bringen keine Handy-Adresse, keinen Berichtsordner und kein Übergehen von Fehlern mit; Update-Suche, Warnung bei veralteter Sicherung und Benachrichtigungen beginnen neu |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Verschlüsselte Aufgaben lassen sich wieder anlegen: das eingegebene Kennwort kommt im Editor an |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Eine ungültige Zahl im Aufgaben-Editor wird gemeldet statt still durch den alten Wert ersetzt |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | Ein ungültiges Feld, das eine Option ausblendet, sperrt den Editor nicht mehr; bei einem anderen Schritt springt er dorthin |
| <picture><img src="https://img.shields.io/badge/Einstellungen-8B5CF6?style=flat-square" alt="Einstellungen"></picture> | „Kennwort speichern“ abwählen und das Feld leer lassen: geplante Läufe kennen das Kennwort bis zum Beenden weiter |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Ein signiertes Paket zählt nur mit genau dem Namen seiner Version |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Ein neueres Release ohne Signatur verdeckt nicht mehr das letzte signierte |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Ein schlafendes Netz- oder DVD-Laufwerk hält das Öffnen des Aufgaben-Editors nicht mehr auf |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Eine Aufgabe, die während der Rückfrage startet, wird nicht mehr mitten im Lauf gelöscht |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Das Protokoll sagt, dass Wiederherstellungspunkte nicht im Abbild sind |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Geht am Netz von selbst weiter“ erscheint nur, wenn Gimbo die Sicherung selbst angehalten hat |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | „Alle jetzt sichern“ während einer Wiederherstellung zeigt nur eine Meldung |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Ein Bericht, der beim Laden geschlossen wird, öffnet sich nicht mehr im Browser |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Ein beim Laden geschlossenes Berichtsfenster verhindert spätere Berichte im Fenster nicht mehr |
| <picture><img src="https://img.shields.io/badge/Kleinigkeiten-64748B?style=flat-square" alt="Kleinigkeiten"></picture> | Bei nicht erreichbarem Ziel zeigen Abbild-Aufgaben „Ziel nicht erreichbar“ statt „0 Sicherungsstände“ |

</details>

## 2.8.1

- Die tragbare ZIP enthält nur noch die Programmdatei, die nötigen DLLs legt sie selbst daneben
- Mehr Schutz für Sicherungen: kein Rettungsstick auf dynamischen Platten, Aufräumen wartet bei Netzwerkfehlern

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-de-9.svg" alt="9 Fehlerbehebungen – Liste anzeigen"></picture></summary>

<br>

| Bereich | Was jetzt besser ist |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Dynamische Platten und Mitglieder eines Speicherpools werden nie als Rettungsstick gelöscht |
| <picture><img src="https://img.shields.io/badge/Rettung-EC4899?style=flat-square" alt="Rettung"></picture> | Beim Aufräumen der Rettungsordner geht Gimbo nur in Ordner, die allein Administratoren ändern können; fremde Ordner werden beiseitegeschoben statt gelöscht |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Lassen sich die Lesemarken nicht auflisten (etwa nach einem Netzwerkfehler), wartet das Aufräumen, statt Daten eines laufenden Wiederherstellens zu löschen |
| <picture><img src="https://img.shields.io/badge/Sicherungsspeicher-14B8A6?style=flat-square" alt="Sicherungsspeicher"></picture> | Prüfen auf Zielen mit großen Sektoren ist nicht mehr um ein Vielfaches langsamer |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Ist das Ziel ein lokaler Link auf eine Netzfreigabe, wird jede Datei dort wieder sicher auf die Platte geschrieben |
| <picture><img src="https://img.shields.io/badge/Ordner--Abgleich-3B82F6?style=flat-square" alt="Ordner-Abgleich"></picture> | Die beim Ersetzen kurz beiseitegelegte alte Fassung stört keine Nachbardatei „X.alt“ mehr |
| <picture><img src="https://img.shields.io/badge/Wiederherstellen-EF4444?style=flat-square" alt="Wiederherstellen"></picture> | Die Plattenliste vor dem Wiederherstellen lädt, ohne das Fenster anzuhalten |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Das Setup erkennt eine laufende App auch ohne ihre Schlüsseldatei und beendet sie |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Nach einem Update legt die Programmdatei veraltete Hilfsdateien (DLLs) neu an, statt mit ihnen zu starten |

</details>

## 2.8.0

- Ordner-Abgleich: Viele kleine Dateien werden schneller kopiert
- Mehr Schutz vor Programmen ohne Adminrechte: keine untergeschobene Sperre mehr, Warnung vor ungeschützten Befehlen davor und danach
- Geändertes Verhalten: Befehle mit Skripten in Ordnern, die jedes Konto ändern darf (z. B. `C:\Scripts`, Benutzerordner), `powershell` ohne `-NoProfile` bei vorhandenem Profil und `cmd` mit AutoRun laufen nicht mehr automatisch mit vollen Rechten; betrifft es den Befehl davor, startet der Lauf nicht. Von Hand gestartete Läufe warnen nur
- Sicherungsspeicher: Aufräumen und Prüfen sind bei vielen Ständen deutlich schneller, „nur Neues prüfen“ lässt keine Lücken mehr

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

- Die Neuerungen eines gefundenen Updates stehen in derselben Schriftfarbe wie der Changelog

## 2.7.2

- Berichte öffnen sich wieder (das Berichtsfenster blieb seit 1.1.17 leer)

## 2.7.1

- Neues App-Icon ohne das kleine G, passend zur Gimbo-Familie
- Die Neuerungen eines gefundenen Updates erscheinen jetzt wirklich unter der Versionszeile

## 2.7.0

- Changelog in der App unter *Einstellungen › Updates und Info*, auch ohne Internet lesbar
- Ein gefundenes Update zeigt seine Neuerungen vor der Installation unter der Versionszeile

## 2.6.0

- Updates sind signiert: Die App installiert nur Updates mit gültiger Signatur des Gimbo-Schlüssels
- Das Update auf diese Version selbst läuft noch ohne Signaturprüfung

## 2.5.0

- Großes Sicherheits-Update: Untergeschobene Ordner-Verknüpfungen lassen Gimbo keine fremden Dateien mehr lesen, schreiben oder löschen
- Geändertes Verhalten: Verknüpfungen auf dem Weg zu Quelle oder Ziel gelten nur, wenn ein Administrator oder Windows sie angelegt hat
- Automatik: NAS und Netzlaufwerke dürfen kurz hängen, BitLocker-Sticks starten ihre Aufgabe nach dem Entsperren
- Die Installation über winget entfällt, Updates kommen weiter direkt aus der App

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

- Sicherheit: DLLs liegen im Programmordner, Einstellungen und Protokolle im geschützten Ordner `C:\ProgramData\GimboBackup`
- Termine mit „Nicht im Akkubetrieb“ werden nachgeholt, sobald der Laptop wieder am Netz hängt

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

- Jedes Windows-Konto hat wieder seine eigene Aufgabenliste
- Der Rettungsstick nimmt nie die Platte mit der Startpartition von Windows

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

- Mehr Sicherheit: Die Aufgabenliste liegt in einem Ordner, den nur Administratoren ändern können
- Exportierte Einstellungen enthalten keine gespeicherten Kennwörter mehr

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

- Mehr Sicherheit: Stände anderer PCs werden nie automatisch ausgedünnt, Befehle vor und nach einer Aufgabe hängen nicht mehr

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

- Mehr Schutz vor Datenverlust: Ganze Laufwerke als Ordner werden richtig gespeichert, zwei Aufgaben schreiben nie in dieselben Ordner
- Einstellungsdateien lassen sich nur noch mit Administratorrechten von Hand bearbeiten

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

- Ketten-Sicherungen laufen wieder: Ein Spiegel lässt sich wieder weiter sichern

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

- Mehr Schutz vor Datenverlust: Ineinanderliegende Ordnerpaare werden abgelehnt, jede Kopie ist sicher geschrieben, bevor sie die alte ersetzt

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

- Einstellungen sichern: Alle Einstellungen und Aufgaben lassen sich als ZIP sichern und wiederherstellen

## 1.1.7

- Berichte liegen jetzt unter `%APPDATA%\GimboBackup\reports` statt in *Dokumente* und ziehen von selbst um

## 1.1.6

- Berichte öffnen sich im eigenen Fenster mit Suche, Zoom, Drucken und PDF, abschaltbar

## 1.1.5

- Ein automatisch pausierter Lauf lässt sich von Hand fortsetzen und läuft dann bis zum Ende
- Rettungsstick: Die Prüfung vergleicht Block für Block und zeigt, ab wo der Stick falsch speichert

## 1.1.4

- Im maximierten Fenster stehen alle Seiten in einer mittigen Spalte

## 1.1.3

- Rettung für mehrere PCs: Jede Sicherung zeigt den Namen des PCs und das Datum des neuesten Stands

## 1.1.2

- Ordner-Abgleich: App-Verknüpfungen von Windows werden übersprungen statt als Fehler gemeldet

## 1.1.1

- Ruhigere, einheitliche Optik: Farbe nur noch, wo sie etwas bedeutet

## 1.1.0

- Lauf-Feld zeigt, welche Datei gerade kopiert, ersetzt oder gelöscht wird und was noch übrig ist
- Bericht nach jedem Lauf mit allen Änderungen, dazu die neue Seite *Berichte*
- Ausnahmen: Dateien in Benutzung, verweigerter Zugriff und Ähnliches müssen nicht als Fehler zählen
- Helles Design besser lesbar

## 1.0.5

- Neues App-Icon, in Taskleiste und Infobereich klar zu unterscheiden

## 1.0.4

- Installer als Hauptdownload mit Startmenü-Eintrag und sauberer Deinstallation, die ZIP gibt es weiter
- Sicherungsspeicher robuster: Ein beschädigter Stand macht die anderen nicht mehr unbrauchbar
- Wiederherstellen: Bei Ständen mit mehreren Platten lässt sich die Platte wählen
- Rettungsstick: Ein USB-Laufwerk mit Sicherungen wird nie als Stick angeboten oder gelöscht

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

- Update repariert: Es brach seit 1.0.1 nach dem Herunterladen ab

## 1.0.2

- Sicherer zurückschreiben: Die Zielplatte wird eindeutig erkannt, die Startplatte ist geschützt; einzelne Partitionen wie D: gehen jetzt
- Rettungsstick: Die Liste zeigt auch USB-Sticks, die sich als feste Platte melden, und aktualisiert sich selbst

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

- Ruhigere Einstellungen wie in den anderen Gimbo-Programmen, Erklärungen im Tooltip
- Knopf zum Zurücksetzen der Fenstergröße unter *Einstellungen › Start und Fenster*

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
- Abbild im laufenden Windows: Nur Neues wird gespeichert, komprimiert und auf Wunsch verschlüsselt, mit Aufbewahrung und Prüfung
- Ordner spiegeln, ergänzen oder in beide Richtungen, mit Versionsordner und Sicherheitsbremse
- Zurückholen und Rettung: Stand durchsuchen oder zurückschreiben, der Rettungsstick holt Windows zurück, auch wenn es nicht mehr startet
- Zeitplan, Echtzeit, Leerlauf und „sobald das Ziel angeschlossen wird“, Hinweise auch aufs Handy
