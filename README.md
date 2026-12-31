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
| **System-Abbild** | Windows im laufenden Betrieb über Schattenkopien, auf Wunsch weitere Laufwerke oder ganze Platten; nur belegte Bereiche, gewählte Ordner bleiben draußen |
| **Sicherungsspeicher** | Jeder Stand vollständig, gespeichert wird nur Neues; komprimiert, auf Wunsch verschlüsselt (AES); Aufbewahrung nach Regeln, Prüfung nach jeder Sicherung |
| **Ordner-Abgleich** | Spiegeln, Ergänzen oder in beide Richtungen; Altes in den Versionsordner; erkennt Verschobenes, liest geöffnete Dateien über eine Schattenkopie; lässt gewählte Ordner aus, je Aufgabe oder für alle; Ketten mehrerer Ordnerpaare in einem Lauf, schont Festplatten mit Lesekopf |
| **Zurückholen** | Stand als Laufwerk einbinden, Dateien einzeln kopieren, Partition oder Platte zurückschreiben, als VHDX ausgeben |
| **Rettung** | Stick oder Starteintrag mit der Wiederherstellungsumgebung von Windows; findet Sicherungen auf allen Platten und im Netzwerk, schreibt auch auf eine neue Platte; der Stick entsteht nie auf einer Platte mit Sicherungen |
| **Automatik** | Zeitplan, Anmelden, Leerlauf, Echtzeit oder beim Anschließen des Ziels; holt Verpasstes nach, weckt auf Wunsch den PC; pausiert bei Akku, Vollbild oder Arbeit am PC |
| **Berichte und Hinweise** | Nach jedem Lauf eine Seite mit allen Änderungen, einzeln oder alle auf einmal zu löschen; Lauf-Feld mit Tempo, Dateien pro Sekunde und voraussichtlichem Ende, Verlauf, Hinweise unten rechts am Bildschirm, auf Wunsch auch aufs Handy |
| **Mehr** | Infobereich mit Kurzübersicht, Seitenleiste mit Namen oder nur Symbolen, Updates mit Changelog in der App, Einstellungen in einer Datei sichern, Befehle davor und danach, Befehlszeile (`--run "Name"`, `--run-all`, `--list`) |

### Im Einzelnen

<details>
<summary><b>Aufgaben und wann sie laufen</b></summary>

- **Vier Arten:** *Windows-System*, *Laufwerk oder Platte*, *Ordner spiegeln*, *Ordner mit Versionen*; jede bringt passende Vorgaben mit. Aufgaben lassen sich kopieren und einzeln ausschalten.
- **Neun Auslöser:** täglich, an Wochentagen, monatlich, alle paar Stunden, beim Anmelden, im Leerlauf, sobald das Ziel angeschlossen wird, in Echtzeit oder nur von Hand.
- **Rücksicht:** automatische Läufe arbeiten schonend im Hintergrund, pausieren bei Vollbild, Akku oder auf Wunsch während der Arbeit am PC und machen von selbst weiter. Fortsetzen von Hand geht jederzeit.
- **Reihenfolge:** Aufgaben laufen nacheinander, auf Wunsch mehrere mit verschiedenen Zielen gleichzeitig. Zwei Aufgaben schreiben nie in dieselben Ordner.
- **Nach dem Lauf:** Gimbo beenden, Energie sparen, Ruhezustand oder Herunterfahren, als feste Einstellung oder nur für die laufenden Sicherungen. Wird der PC gerade benutzt, bleibt er an.
- **Befehle davor und danach:** etwa um einen Dienst anzuhalten. Scheitert der Befehl davor, startet der Lauf nicht.
- **Eigene Liste je Konto:** jedes Windows-Konto hat seine eigenen Aufgaben.

</details>

<details>
<summary><b>System-Abbild und Sicherungsspeicher</b></summary>

- **Komprimierung** aus, schnell oder stark; schon gepackte Dateien erkennt Gimbo und lässt sie, wie sie sind.
- **Verschlüsselung** mit AES-256. Das Kennwort lässt sich für automatische Läufe speichern, lesbar nur für dein Windows-Konto. Ohne Kennwort kommt niemand mehr an die Daten, auch du nicht.
- **Aufbewahrung:** wie viele letzte Stände bleiben, dazu je einer pro Tag, Woche, Monat und Jahr. Angeheftete Stände und die anderer PCs im selben Speicher werden nie ausgedünnt.
- **Prüfung** nach jeder Sicherung und in einstellbarem Abstand für den ganzen Speicher.
- **Ordner auslassen:** Spiele, Downloads oder andere Ordner samt Unterordnern kommen nicht mit ins Abbild, Windows bleibt vollständig. Nach dem Wiederherstellen sind diese Ordner leer; vorher zeigt Gimbo, welche fehlen. Ordner, die Windows zum Starten braucht, und Cloud-Ordner wie OneDrive lassen sich nicht wählen.
- **Platz sparen:** Auslagerungs- und Ruhezustandsdatei bleiben draußen, Windows legt sie selbst neu an.

</details>

<details>
<summary><b>Ordner-Abgleich</b></summary>

- **Richtung:** *Spiegeln* macht das Ziel zur genauen Kopie, *Ergänzen* löscht dort nie etwas, *In beide Richtungen* gleicht beide Ordner an.
- **Laufwerk abgezogen, Strom weg:** Der Abgleich in beide Richtungen merkt sich eine Datei erst, wenn sie sicher angekommen ist. Fehlt sie danach auf einer Seite, wird sie noch einmal kopiert und nicht auf der anderen gelöscht.
- **Konflikte** bei Änderungen auf beiden Seiten: beide behalten, die neuere, die linke oder die rechte Fassung nehmen.
- **Vergleich** nach Zeit und Größe oder nach Inhalt; Kopien lassen sich zusätzlich nachlesen und vergleichen.
- **Alte Fassungen** in den Versionsordner, begrenzt nach Tagen und Anzahl je Datei, in den Papierkorb oder endgültig weg.
- **Ordner auslassen:** per Auswahl samt Unterordnern, für eine Aufgabe oder in den Einstellungen für alle. Der Pfad der Quelle darf mit Anführungszeichen eingefügt sein oder über einen anderen Weg zum selben Ordner führen.
- **Filter:** Muster wie `*.tmp` oder `node_modules\` auslassen oder nur bestimmte Dateien nehmen; Datenmüll und Systemdateien bleiben von selbst draußen.
- **Tempo-Grenze** in MB/s, etwa für ein NAS im WLAN, und auf Wunsch NTFS-Berechtigungen mitkopieren.
- **Löschbremse:** Würde ein Lauf mehr als den eingestellten Anteil löschen oder ist die Quelle plötzlich leer, fragt Gimbo nach; automatische Läufe ändern dann nichts.
- **Ausfälle:** Verschwindet ein Laufwerk oder NAS mitten im Lauf, hält er sofort an. Eine zu große Datei auf FAT32 stoppt nicht den ganzen Lauf.

</details>

<details>
<summary><b>Zurückholen</b></summary>

- **Dateien durchsuchen:** ein Stand erscheint schreibgeschützt als Laufwerk im Explorer, von dort einfach herauskopieren.
- **Zurückschreiben:** einzelne Partition oder ganze Platte, auch auf eine andere; bei Ständen mit mehreren Platten wählst du die richtige. Die Liste sagt bei gesperrten Zielen, warum.
- **Als VHDX-Datei speichern**, etwa für eine virtuelle Maschine.
- **Stände verwalten:** anheften, prüfen, löschen.
- **Ältere Fassungen von Ordnern:** der Versionsordner jeder Aufgabe öffnet sich mit einem Klick im Explorer.

</details>

<details>
<summary><b>Rettung</b></summary>

- **Stick:** wird nach dem Schreiben zurückgelesen und Block für Block verglichen; speichert er falsch, sagt Gimbo, ab welcher Stelle. Ist er veraltet, kommt ein Hinweis.
- **Starteintrag:** eine Auswahl beim Einschalten, ganz ohne Stick.
- **Im Rettungsmenü:** Sicherungen suchen (mit PC-Name und Datum des neuesten Stands), Netzwerkordner verbinden, BitLocker-Laufwerk mit dem Wiederherstellungsschlüssel entsperren, ganze Platte oder eine Partition zurückschreiben, Windows-Reparatur und Eingabeaufforderung öffnen.
- **Hinweise vor dem Zurückschreiben:** Gimbo warnt, wenn die Originalplatte noch angeschlossen ist oder der Stick im falschen Startmodus läuft, und erklärt auf einer leeren Platte Schritt für Schritt, wie es weitergeht.
- **Sicher bedient:** Vor dem Überschreiben zeigt eine Zusammenfassung alles noch einmal, bestätigt wird mit der Nummer der Platte.

</details>

<details>
<summary><b>Übersicht, Verlauf und Berichte</b></summary>

- **Übersicht:** auf einen Blick, ob alles gesichert ist, was als Nächstes läuft, wie viel Platz frei ist und welche Sicherung überfällig ist. Ab wann, stellst du je Aufgabe ein.
- **Lauf-Feld:** aktuelle Datei, Tempo jetzt, im Durchschnitt und in der Spitze, Kurve der letzten Minute, Dateien pro Sekunde und voraussichtliches Ende; jeder Lauf lässt sich pausieren und anhalten.
- **Verlauf:** alle Läufe, gefiltert nach Aufgabe, Zeitraum, automatisch oder mit Problemen; ein Doppelklick öffnet den Bericht oder das Protokoll.
- **Berichte:** eine HTML-Seite je Lauf im eigenen Fenster mit Suche, Zoom, Druck und PDF, auf Wunsch im Browser. Speicherort und Aufbewahrung sind einstellbar.
- **Berichte löschen:** einzeln oder alle angezeigten auf einmal, normal in den Papierkorb. Ist der in Windows abgeschaltet, sagt Gimbo das und löscht erst nach einer Rückfrage endgültig.
- **Ausnahmen:** Dateien in Benutzung, verweigerter Zugriff und Ähnliches müssen nicht als Fehler zählen; im Bericht stehen sie trotzdem.

</details>

<details>
<summary><b>Hinweise und Infobereich</b></summary>

- **Hinweiskarten** unten rechts, immer oder nur bei Problemen. Sie warten, bis du wieder am PC bist, und stören nicht im Vollbild.
- **Erinnerung:** lief eine Aufgabe zu lange nicht erfolgreich, etwa weil die externe Platte fehlte, erinnert dich Gimbo höchstens einmal am Tag daran, abschaltbar.
- **Aufs Handy:** Ergebnisse und Erinnerungen gehen zusätzlich an eine Adresse deiner Wahl, gedacht für ntfy, auch auf dem eigenen NAS.
- **Infobereich:** ein Klick zeigt die Kurzübersicht, der Rechtsklick das Menü mit Sichern, Pausieren, Anhalten, letztem Bericht und *Danach*.

</details>

<details>
<summary><b>Einstellungen, Updates und Befehlszeile</b></summary>

- **Darstellung:** Design hell, warm, dunkel oder wie Windows; Seitenleiste mit Namen oder nur Symbolen; Deutsch oder Englisch. Größe und Lage des Fensters bleiben gemerkt und lassen sich zurücksetzen.
- **Einstellungen sichern:** alle Einstellungen und Aufgaben als ZIP, etwa für einen neuen PC. Kennwörter sind nicht enthalten, und Aufgaben sind nach dem Einspielen erst einmal ausgeschaltet.
- **Updates:** Gimbo sucht einmal am Tag, zeigt die Neuerungen vor der Installation und installiert auf Wunsch von selbst, sobald nichts läuft. Der Changelog ist auch ohne Internet lesbar.
- **Befehlszeile:** `gimbo-backup --run "Name"`, `--run-all`, `--list`, `--exit` und `--help`. Ein Lauf endet mit 0, wenn alles geklappt hat, sonst mit 1; eine falsche Angabe mit 2. Der kurze Name gilt nach dem Setup unter *Ausführen* (Win+R) und mit `Start-Process`, sonst den Pfad zu `Gimbo Backup.exe` nehmen.
- **Berichtsfenster per Tastatur:** Strg+F sucht, F3 springt weiter, Strg+Plus und Strg+Minus zoomen, Strg+P druckt, Strg+S speichert als PDF.

</details>

## Was geht und was nicht

- Windows 10 ab Version 1809 oder Windows 11, 64 Bit. Auf PCs mit ARM-Prozessor sichert und schreibt Gimbo zurück, eine Rettung kann es dort noch nicht erstellen.
- Abbilder von GPT- und MBR-Platten mit NTFS, ReFS, FAT32 und exFAT. Dynamische Datenträger und Speicherplätze werden nicht unterstützt. MBR-Platten mit erweiterter Partition lassen sich nur Partition für Partition zurückschreiben, nicht als ganze Platte; die Sicherung weist darauf hin.
- Ordner auslassen geht im Abbild nur auf NTFS-Laufwerken. Dateinamen und sehr kleine Dateien daraus stehen trotzdem in der Sicherung: Es spart Platz, ist aber kein Schutz für Vertrauliches. Einen Ordner, den ein anderes Programm mit einer Cloud abgleicht, nicht auslassen: Leer zurückgeholt, könnte es die Dateien auch online löschen. Solche Stände kennen erst Gimbo und Rettungssticks ab Version 3.3.0, den Stick deshalb einmal neu erstellen.
- Das laufende Windows wird aus der Rettung zurückgeschrieben, nicht aus sich selbst heraus. Ist Windows mit BitLocker verschlüsselt, den Stick statt des Starteintrags nehmen.
- Ziele sind lokale und USB-Platten und Netzwerkordner; Cloud-Speicher nur über deren Ordner auf dem PC.
- Schattenkopien entstehen ohne VSS-Writer: Datenbanken (z. B. SQL Server) und laufende virtuelle Maschinen sind im Abbild wie nach einem Stromausfall gesichert und brauchen danach eventuell eine Reparatur. Für sie die eigene Sicherung des Programms nutzen.
- Echtzeit, Leerlauf und *Ziel angeschlossen* brauchen ein laufendes Gimbo (Infobereich genügt). Feste Termine startet die Windows-Aufgabenplanung, solange du angemeldet bist.
- Netzwerkordner als `\\Server\Freigabe` eintragen, verbundene Laufwerksbuchstaben sieht Gimbo mit Administratorrechten nicht.
- Beim Abgleich bleiben Verknüpfungen (Symlinks, Junctions) und Dateien, die nur online liegen (z. B. OneDrive), außen vor.
- Abbilder, Schattenkopien und die Rettung brauchen Administratorrechte.

## Darauf ist Verlass

- **Erst geschrieben, dann gültig:** Neue Daten kommen auf die Platte, bevor ein Stand sie verwendet; eine abgebrochene Sicherung hinterlässt keinen halben Stand und macht beim nächsten Mal weiter.
- **Geprüft:** Nach jeder Sicherung werden die neuen Daten gelesen und geprüft, in einstellbarem Abstand der ganze Speicher. Ein einmal falsch gelesener Block wird ein zweites Mal gelesen, bevor er als beschädigt gilt; die Meldung nennt die betroffenen Stände, fehlende Daten speichert die nächste Sicherung neu. Ein beschädigter Stand macht die anderen nicht unbrauchbar.
- **Nichts geht verloren:** Der Abgleich ersetzt eine Datei erst, wenn die neue Fassung vollständig ist; Altes kommt in den Papierkorb oder Versionsordner; ist der Papierkorb abgeschaltet oder eine Datei zu groß dafür, nimmt Gimbo den Versionsordner. Nur mit der Wahl *Endgültig löschen* bleibt nichts Altes übrig. Würde ein Lauf ungewöhnlich viel löschen, fragt Gimbo nach, automatische Läufe ändern dann nichts.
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
<tr>
<td width="50%"><img src="docs/screenshots/rettung.png" alt="Rettung"><br><sub><b>Rettung · Stick und Starteintrag</b></sub></td>
<td width="50%"><img src="docs/screenshots/wiederherstellen.png" alt="Wiederherstellen"><br><sub><b>Platte zurückschreiben oder als VHDX speichern</b></sub></td>
</tr>
</table>

<details>
<summary><b>Weitere Ansichten</b></summary>

<table>
<tr>
<td width="50%"><img src="docs/screenshots/editor-art.png" alt="Art der Aufgabe"><br><sub><b>Neue Aufgabe · die vier Arten</b></sub></td>
<td width="50%"><img src="docs/screenshots/editor-optionen.png" alt="Optionen"><br><sub><b>Neue Aufgabe · Optionen</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/zurueckholen-fassungen.png" alt="Ältere Fassungen"><br><sub><b>Zurückholen · ältere Fassungen von Ordnern</b></sub></td>
<td width="50%"><img src="docs/screenshots/uebersicht-symbole.png" alt="Schmale Seitenleiste"><br><sub><b>Seitenleiste nur mit Symbolen</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/einstellungen-laeufe.png" alt="Arbeitsweise"><br><sub><b>Einstellungen · Arbeitsweise</b></sub></td>
<td width="50%"><img src="docs/screenshots/einstellungen-berichte.png" alt="Berichte und Ausnahmen"><br><sub><b>Einstellungen · Berichte und Ausnahmen</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/einstellungen-hinweise.png" alt="Hinweise und Darstellung"><br><sub><b>Einstellungen · Hinweise und Darstellung</b></sub></td>
<td width="50%"><img src="docs/screenshots/lizenzen.png" alt="Lizenzen"><br><sub><b>Lizenzen und Hinweise</b></sub></td>
</tr>
<tr>
<td width="50%" align="center"><img src="docs/screenshots/hinweis-fertig.png" width="380" alt="Hinweiskarte"><br><sub><b>Hinweiskarte nach einem Lauf</b></sub></td>
<td width="50%" align="center"><img src="docs/screenshots/hinweis-warnung.png" width="380" alt="Erinnerung"><br><sub><b>Erinnerung an eine überfällige Sicherung</b></sub></td>
</tr>
<tr>
<td colspan="2" align="center"><img src="docs/screenshots/dialog-loeschen.png" width="380" alt="Rückfrage"><br><sub><b>Alle Berichte löschen · Rückfrage ohne Papierkorb</b></sub></td>
</tr>
</table>

</details>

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
