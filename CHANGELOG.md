<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <b>Deutsch</b> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <a href="CHANGELOG.en.md">English</a>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Änderungen

**Alle Neuerungen im Gimbo Backup, die neueste Version zuerst.**

[Download](../../releases) · [README](README.md)

</div>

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
