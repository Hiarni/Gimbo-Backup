<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="README.en.md">English</a>

<img src="docs/icon.png" width="112" alt="Gimbo Backup">

# Gimbo Backup

**Sichert Windows und deine Ordner in einem Programm: System-Abbild und Ordner-Abgleich.**

Abbild im laufenden Windows · nur Neues wird gespeichert · Ordner spiegeln, ergänzen oder in beide Richtungen · Versionen · Zeitplan, Echtzeit und USB-Platte · Dateien einzeln zurückholen · Rettungsstick

![Version](https://img.shields.io/github/v/release/Hiarni/Gimbo-Backup?label=Version&color=5b6cff)
![Windows](https://img.shields.io/badge/Windows-10%2F11-0078d4?logo=data:image/svg%2Bxml;base64,PHN2ZyB4bWxucz0naHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmcnIHZpZXdCb3g9JzAgMCAyNCAyNCcgZmlsbD0nd2hpdGUnPjxwYXRoIGQ9J00zIDNoMThhMSAxIDAgMCAxIDEgMXYxMmExIDEgMCAwIDEtMSAxaC03djJoM3YySDd2LTJoM3YtMkgzYTEgMSAwIDAgMS0xLTFWNGExIDEgMCAwIDEgMS0xem0xIDJ2MTBoMTZWNXonLz48L3N2Zz4%3D&logoColor=white)
![.NET](https://img.shields.io/badge/.NET_10-WPF-512bd4?logo=dotnet&logoColor=white)
![Lizenz](https://img.shields.io/badge/Lizenz-MIT-f5a623)

[**Herunterladen**](../../releases/latest) · [**Alle Versionen**](../../releases) · [**Änderungen**](CHANGELOG.md)

<sub>Windows 10/11 (64 Bit) · NTFS, FAT32, exFAT · Deutsch und Englisch · hell, warm und dunkel</sub>

</div>

![Übersicht](docs/screenshots/uebersicht.png)

## Schnellstart

1. **Setup** `Gimbo-Backup-Setup-….exe` aus [Releases](../../releases) ausführen (neue Versionen meldet Gimbo danach von selbst, auf Wunsch installiert es sie auch), oder die ZIP ganz in einen Ordner entpacken und `Gimbo Backup.exe` starten. Gimbo braucht Administratorrechte.
2. **Neue Aufgabe**: *Windows-System* oder *Laufwerk oder Platte* für ein Abbild, *Ordner spiegeln* oder *Ordner mit Versionen* für Dateien.
3. Ziel wählen (zweite oder externe Platte, Netzwerkordner) und wann: von Hand, nach Zeitplan, in Echtzeit oder beim Anstecken der USB-Platte.
4. Unter **Rettung** einmal einen USB-Stick (ab 1 GB) einrichten oder den Starteintrag einschalten. Im Notfall davon starten (Bootmenü, meist F12), Stand wählen, zurückschreiben.

> Zeigt Windows eine SmartScreen-Warnung: *Weitere Informationen* → *Trotzdem ausführen*.

## Funktionen

| Bereich | Was es tut |
|---|---|
| **System-Abbild** | Windows im laufenden Betrieb über Schattenkopien, auf Wunsch weitere Laufwerke oder ganze Platten; nur belegte Bereiche |
| **Sicherungsspeicher** | Jeder Stand vollständig, gespeichert wird nur Neues; komprimiert, auf Wunsch verschlüsselt (AES); Aufbewahrung nach Regeln, Prüfung nach jeder Sicherung |
| **Ordner-Abgleich** | Spiegeln, Ergänzen oder in beide Richtungen; Altes in den Versionsordner; erkennt Verschobenes, liest geöffnete Dateien über eine Schattenkopie; lässt gewählte Ordner aus, je Aufgabe oder für alle; Ketten mehrerer Ordnerpaare in einem Lauf, schont Festplatten mit Lesekopf |
| **Zurückholen** | Stand als Laufwerk einbinden, Dateien einzeln kopieren, Partition oder Platte zurückschreiben, als VHDX ausgeben |
| **Rettung** | Stick oder Starteintrag mit der Wiederherstellungsumgebung von Windows; findet Sicherungen auf allen Platten und im Netzwerk, schreibt auch auf eine neue Platte; der Stick entsteht nie auf einer Platte mit Sicherungen |
| **Automatik** | Zeitplan, Anmelden, Leerlauf, Echtzeit oder beim Anschließen des Ziels; holt Verpasstes nach, weckt auf Wunsch den PC; pausiert bei Akku, Vollbild oder Arbeit am PC |
| **Berichte und Hinweise** | Nach jedem Lauf eine Seite mit allen Änderungen, einzeln oder alle auf einmal zu löschen; Lauf-Feld mit Tempo, Dateien pro Sekunde und voraussichtlichem Ende, Verlauf, Hinweise unten rechts am Bildschirm, auf Wunsch auch aufs Handy |
| **Mehr** | Infobereich mit Kurzübersicht, Seitenleiste mit Namen oder nur Symbolen, Updates mit Changelog in der App, Einstellungen in einer Datei sichern, Befehle davor und danach, Befehlszeile (`--run "Name"`, `--run-all`, `--list`) |

## Was geht und was nicht

- Abbilder von GPT- und MBR-Platten mit NTFS, ReFS, FAT32 und exFAT. Dynamische Datenträger und Speicherplätze werden nicht unterstützt.
- Das laufende Windows wird aus der Rettung zurückgeschrieben, nicht aus sich selbst heraus. Ist Windows mit BitLocker verschlüsselt, den Stick statt des Starteintrags nehmen.
- Ziele sind lokale und USB-Platten und Netzwerkordner; Cloud-Speicher nur über deren Ordner auf dem PC.
- Schattenkopien entstehen ohne VSS-Writer: Datenbanken (z. B. SQL Server) und laufende virtuelle Maschinen sind im Abbild wie nach einem Stromausfall gesichert und brauchen danach eventuell eine Reparatur. Für sie die eigene Sicherung des Programms nutzen.
- Abbilder, Schattenkopien und die Rettung brauchen Administratorrechte.

## Darauf ist Verlass

- **Erst geschrieben, dann gültig:** Neue Daten kommen auf die Platte, bevor ein Stand sie verwendet; eine abgebrochene Sicherung hinterlässt keinen halben Stand und macht beim nächsten Mal weiter.
- **Geprüft:** Nach jeder Sicherung werden die neuen Daten gelesen und geprüft, in einstellbarem Abstand der ganze Speicher. Ein einmal falsch gelesener Block wird ein zweites Mal gelesen, bevor er als beschädigt gilt; die Meldung nennt die betroffenen Stände, fehlende Daten speichert die nächste Sicherung neu. Ein beschädigter Stand macht die anderen nicht unbrauchbar.
- **Nichts geht verloren:** Der Abgleich ersetzt eine Datei erst, wenn die neue Fassung vollständig ist; Altes kommt in den Papierkorb oder Versionsordner; ist der Papierkorb abgeschaltet oder eine Datei zu groß dafür, nimmt Gimbo den Versionsordner. Nur mit der Wahl *Endgültig löschen* bleibt nichts Altes übrig. Würde ein Lauf ungewöhnlich viel löschen, fragt Gimbo nach.
- **Geschützt:** Einstellungen und Aufgaben liegen in einem Ordner nur für Administratoren; Befehle aus Ordnern, die jedes Konto ändern darf, laufen nie automatisch mit vollen Rechten. Wiederherstellen überschreibt nie die Sicherung, aus der es liest, das laufende Windows oder die Platte, von der Gimbo läuft; andere Platten nach Rückfrage, auch wenn dort weitere Sicherungen liegen. Für den Rettungsstick wird keine Platte gelöscht, die eine Aufgabe benutzt oder auf der Gimbo Abbilder oder einen Versionsordner findet; nur einen Spiegel ohne Aufgabe und ohne Versionen erkennt es nicht.
- **Nur echte Updates:** Jedes Release ist signiert; Gimbo installiert nur, wenn Signatur und Prüfsumme passen.

Trotzdem: Sicherungen ab und zu zurückholen und prüfen, wichtige Daten an mehr als einem Ort aufbewahren.

## Verbindungen

Gimbo spricht von sich aus nur mit **GitHub**: `api.github.com` für die Update-Prüfung (abschaltbar) und die Download-Server von GitHub für das Update. Sonst nur mit dem, was du einträgst: Netzwerkordner als Ziel und, falls eingeschaltet, deine Adresse für Hinweise aufs Handy (z. B. ntfy). Keine Telemetrie, keine Konten.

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
<td width="50%"><img src="docs/screenshots/uebersicht-hell.png" alt="Helles Design"><br><sub><b>Helles Design</b></sub></td>
<td width="50%"><img src="docs/screenshots/uebersicht-warm.png" alt="Warmes Design"><br><sub><b>Warmes Design</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/einstellungen.png" alt="Einstellungen"><br><sub><b>Einstellungen</b></sub></td>
<td width="50%" align="center"><img src="docs/screenshots/infobereich-karte.png" width="260" alt="Karte im Infobereich"><br><sub><b>Infobereich · Kurzübersicht mit laufender Sicherung</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/bericht-fenster.png" alt="Bericht im eigenen Fenster"><br><sub><b>Bericht im eigenen Fenster · Suche, Zoom, Drucken, PDF</b></sub></td>
<td width="50%"><img src="docs/screenshots/einstellungen-aenderungen.png" alt="Changelog"><br><sub><b>Eingebauter Changelog · alle Versionen, auch offline</b></sub></td>
</tr>
</table>

<p align="center"><img src="docs/banner.png" width="760" alt="Gimbo Backup"></p>

## Bauen

.NET 10 SDK unter Windows:

```powershell
dotnet test app/tests/GimboBackup.Core.Tests -c Release
dotnet publish app/src/GimboBackup.App -c Release -r win-x64 --self-contained true -o publish
```

Das Setup entsteht mit Inno Setup 6 aus `app/installer/GimboBackup.iss`.

## Lizenz

- [MIT-Lizenz](LICENSE) © 2026 Hiarni, bereitgestellt ohne Gewähr.
- Mitgelieferte Bibliotheken stehen unter ihren eigenen Lizenzen: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Für die Wiederherstellungsumgebung und WebView2 von Windows gelten die Bedingungen von Microsoft.
- Nur auf PCs, Platten und Daten verwenden, für die du die Erlaubnis hast.
- Microsoft und Windows sind Marken der Microsoft-Unternehmensgruppe; Gimbo Backup steht in keiner Verbindung zu Microsoft.
