<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="CHANGELOG.en.md">English</a>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Änderungen

**Alle Neuerungen im Gimbo Backup, die neueste Version zuerst.**

[Download](../../releases) · [README](README.md)

</div>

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
