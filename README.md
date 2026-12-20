<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="README.en.md">English</a>

<img src="docs/icon.png" width="112" alt="Gimbo Backup">

# Gimbo Backup

**Sichert Windows und deine Ordner in einem Programm: System-Abbild und Ordner-Abgleich.**

Abbild im laufenden Windows · nur Neues wird gespeichert · Ordner spiegeln, ergänzen oder in beide Richtungen · Versionen · Zeitplan, Echtzeit und USB-Platte · Dateien einzeln zurückholen · Rettungsstick

[Download](../../releases) · [Schnellstart](#schnellstart) · [Funktionen](#funktionen) · [Änderungen](CHANGELOG.md)

<sub>Windows 10/11 (64 Bit) · NTFS, FAT32, exFAT · Deutsch und Englisch · hell und dunkel</sub>

</div>

![Übersicht](docs/screenshots/uebersicht.png)

## Schnellstart

1. Installer `Gimbo-Backup-Setup-….exe` aus [Releases](../../releases) laden und ausführen. Er legt Gimbo Backup unter *Programme* ab, mit Eintrag im Startmenü und unter *Apps*; Updates kommen danach von selbst.
   Ohne Installation: die ZIP vollständig in einen Ordner entpacken und `Gimbo Backup.exe` starten (die DLLs gehören daneben).
   Gimbo fragt nach Administratorrechten, die braucht es für Abbilder und Schattenkopien.
2. **Neue Aufgabe**: *Windows-System* oder *Laufwerk oder Platte* für ein Abbild, *Ordner spiegeln* oder *Ordner mit Versionen* für Dokumente, Bilder, Projekte.
3. Ziel wählen (zweite oder externe Platte, Netzwerkordner), dann wann: von Hand, nach Zeitplan, in Echtzeit oder sobald die USB-Platte angesteckt wird.
4. Fertig. Die Übersicht zeigt auf einen Blick, ob alles gesichert ist, und erinnert, wenn eine Sicherung überfällig ist.

> Zeigt Windows eine SmartScreen-Warnung: *Weitere Informationen* → *Trotzdem ausführen*.

## Funktionen

| Bereich | Was es tut |
|---|---|
| **System-Abbild** | Sichert Windows im laufenden Betrieb über Schattenkopien: EFI, Windows, Wiederherstellung, auf Wunsch weitere Laufwerke oder ganze Platten. Nur belegte Bereiche, gelöschte Dateien und Auslagerungsdatei bleiben draußen |
| **Sicherungsspeicher** | Jeder Stand ist vollständig, gespeichert wird aber nur, was neu ist. Komprimiert, auf Wunsch mit Kennwort verschlüsselt (AES). Alte Stände räumt die Aufbewahrung auf (letzte, täglich, wöchentlich, monatlich, jährlich), wichtige lassen sich anheften. Ein beschädigter Stand macht die anderen nicht unbrauchbar, eine abgebrochene Sicherung macht beim nächsten Mal dort weiter |
| **Prüfung** | Nach jeder Sicherung werden die neuen Daten geprüft, in einstellbarem Abstand der ganze Speicher |
| **Ordner-Abgleich** | Spiegeln, Ergänzen oder in beide Richtungen, mehrere Ordnerpaare je Aufgabe, Filter. Gelöschtes und Überschriebenes kommt erst in den Versionsordner. Erkennt verschobene Dateien, vergleicht auf Wunsch den Inhalt, kopiert NTFS-Berechtigungen mit und bremst sich auf ein Tempo (MB/s). Geöffnete Dateien werden über eine Schattenkopie gelesen |
| **Sicherheitsbremse** | Würde ein Lauf ungewöhnlich viel löschen, fragt Gimbo nach. Ein automatischer Lauf ändert dann nichts |
| **Rettung** | Rettungsstick oder Starteintrag „Gimbo Backup Rettung“ im Bootmenü: startet eine schlanke Windows-Umgebung, findet die Sicherungen auf allen Platten (auch im Netzwerk, BitLocker-Laufwerke lassen sich entsperren) und schreibt Windows zurück, auch auf eine neue Platte |
| **Zurückholen** | Einen Stand als Laufwerk einbinden und Dateien einzeln herauskopieren, eine Partition oder ganze Platte zurückschreiben (mit Sicherheitsprüfung vorher und Prüfung danach) oder als VHDX ausgeben. Ältere Fassungen von Ordnern öffnen |
| **Automatik** | Täglich, wöchentlich, monatlich, alle paar Stunden, beim Anmelden, im Leerlauf, in Echtzeit oder sobald das Ziel angeschlossen wird. Über die Windows-Aufgabenplanung ohne Rückfrage nach Administratorrechten, verpasste Termine werden nachgeholt, auf Wunsch weckt Gimbo den PC dafür. Ein BitLocker-Stick startet seine Aufgabe nach dem Entsperren, ein NAS darf kurz hängen |
| **Schonend** | Automatische Läufe mit niedriger Priorität, Pause im Akkubetrieb, bei Vollbild oder solange jemand am PC arbeitet, angehaltene Läufe lassen sich von Hand fortsetzen. Mehrere Aufgaben gleichzeitig oder nacheinander, danach auf Wunsch Energiesparen oder Herunterfahren |
| **Lauf-Feld** | Zeigt während eines Laufs Schritt für Schritt, was gerade geschieht: welche Datei kopiert, ersetzt, verschoben oder gelöscht wird und wohin, farbig je Art, dazu was noch übrig ist (Änderungen je Art, Datenmenge, Zeit). In Übersicht, Aufgaben und Infobereich |
| **Berichte** | Nach jedem Lauf eine übersichtliche Seite: was neu, ersetzt, verschoben oder umbenannt (von → nach) und gelöscht wurde und wohin die alte Fassung ging (Papierkorb, Versionsordner, endgültig). Bei Abbildern Laufwerke, Größen, neu gespeicherte Daten, Prüfung und Stand. Abrufbar unter *Berichte* und im Verlauf, abschaltbar. Öffnet sich in einem eigenen Fenster mit Suche, Zoom, Drucken und PDF (oder auf Wunsch im Browser) |
| **Ausnahmen** | Dateien in Benutzung, verweigerter Zugriff, Änderungen während des Laufs, nicht lesbare Ordner und fehlende Schattenkopie zählen auf Wunsch nicht als Fehler und senken „in Ordnung“ nicht. Im Bericht stehen sie gesondert |
| **Hinweise** | Windows-Benachrichtigungen, Erinnerung bei überfälligen Sicherungen, auf Wunsch aufs Handy. Verlauf aller Läufe mit Protokoll |
| **Sicherheit** | Einstellungen, Aufgaben, Verlauf und Protokolle liegen in einem Ordner, den nur Administratoren ändern dürfen (`C:\ProgramData\GimboBackup`). Gimbo folgt keinen untergeschobenen Ordner-Verknüpfungen, löscht im Ziel nie über Links und lädt seine Programmteile nur aus dem Programmordner. Befehle davor und danach aus Ordnern, die jedes Konto ändern darf, laufen nie automatisch mit vollen Rechten. Updates nur mit Prüfsumme und Signatur des Gimbo-Schlüssels, misslungene werden zurückgenommen |
| **Mehr** | Infobereich mit Fortschritt, Start mit Windows, Updates von GitHub (auf Wunsch automatisch, mit Neuerungen und eingebautem Changelog), Einstellungen und Aufgaben in einer Datei sichern und wiederherstellen (eingespielte Aufgaben kommen ausgeschaltet an), Befehle vor und nach einer Aufgabe, Befehlszeile |

**Rettung bereitlegen:** Unter *Rettung* einmal einen USB-Stick einrichten (ab 1 GB) oder den Starteintrag einschalten. Im Notfall
den PC davon starten (Bootmenü, meist F12, F11 oder F8), Sicherung und Stand wählen, Zielplatte bestätigen, fertig. Die Rettung baut
auf der Wiederherstellungsumgebung von Windows auf und bringt so die Treiber dieses PCs mit. Ist Windows mit BitLocker verschlüsselt,
bitte den Stick nehmen. Ein Stick reicht für mehrere PCs: Die Rettung zeigt bei jeder Sicherung, von welchem PC sie stammt.

## Screenshots

<table>
<tr>
<td width="50%"><img src="docs/screenshots/uebersicht-laeuft.png" alt="Lauf-Feld"><br><sub><b>Lauf-Feld · was gerade geschieht und was noch übrig ist</b></sub></td>
<td width="50%"><img src="docs/screenshots/berichte.png" alt="Berichte"><br><sub><b>Berichte nach jedem Lauf</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/zurueckholen.png" alt="Zurückholen"><br><sub><b>Zurückholen · Stände, Laufwerke, Dateien</b></sub></td>
<td width="50%"><img src="docs/screenshots/aufgaben.png" alt="Aufgaben"><br><sub><b>Aufgaben</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/editor-system.png" alt="Windows-System sichern"><br><sub><b>Neue Aufgabe · Windows-System</b></sub></td>
<td width="50%"><img src="docs/screenshots/editor-ordner.png" alt="Ordner spiegeln"><br><sub><b>Neue Aufgabe · Ordner</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/editor-zeitplan.png" alt="Zeitplan"><br><sub><b>Wann gesichert wird</b></sub></td>
<td width="50%"><img src="docs/screenshots/verlauf.png" alt="Verlauf"><br><sub><b>Verlauf aller Läufe</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/einstellungen.png" alt="Einstellungen"><br><sub><b>Einstellungen</b></sub></td>
<td width="50%"><img src="docs/screenshots/uebersicht-hell.png" alt="Helles Design"><br><sub><b>Helles Design</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/bericht-fenster.png" alt="Bericht im eigenen Fenster"><br><sub><b>Bericht im eigenen Fenster · Suche, Zoom, Drucken, PDF</b></sub></td>
<td width="50%"><img src="docs/screenshots/einstellungen-aenderungen.png" alt="Changelog"><br><sub><b>Eingebauter Changelog · alle Versionen, auch offline</b></sub></td>
</tr>
</table>

## Befehlszeile

| Befehl | Was passiert |
|---|---|
| `"Gimbo Backup.exe" --run "Windows-System"` | Startet eine Aufgabe (Name oder Kennung) |
| `"Gimbo Backup.exe" --run-all` | Startet alle aktiven Aufgaben |
| `"Gimbo Backup.exe" --list` | Listet die Aufgaben mit dem letzten Ergebnis |

Läuft Gimbo schon, übernimmt das offene Programm den Auftrag. `--run` wartet dann auf das Ergebnis und gibt es als Exitcode weiter (0 = gelungen, 1 = nicht gelungen).

<p align="center"><img src="docs/banner.png" width="760" alt="Gimbo Backup"></p>

## Lizenz und Rechtliches

- [MIT-Lizenz](LICENSE) © 2026 Hiarni. Verwendete Bibliotheken und ihre Lizenzen: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), auch im Programm unter *Einstellungen → Updates und Info*.
- Bereitgestellt ohne Gewähr. Prüfe Sicherungen regelmäßig und bewahre wichtige Daten an mehr als einem Ort auf.
- Microsoft und Windows sind Marken der Microsoft-Unternehmensgruppe. Gimbo Backup steht in keiner Verbindung zu Microsoft.
