<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <a href="README.md">Deutsch</a> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <b>English</b>

<img src="docs/icon.png" width="112" alt="Gimbo Backup">

# Gimbo Backup

**Backs up Windows and your folders in one program: system image and folder sync.**

Image of the running Windows · only new data is stored · mirror, update or two-way folders · versions · schedule, real time and USB drive · restore single files · rescue stick

![Version](https://img.shields.io/github/v/release/Hiarni/Gimbo-Backup?label=Version&color=5b6cff)
![Windows](https://img.shields.io/badge/Windows-10%2F11-0078d4?logo=data:image/svg%2Bxml;base64,PHN2ZyB4bWxucz0naHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmcnIHZpZXdCb3g9JzAgMCAyNCAyNCcgZmlsbD0nd2hpdGUnPjxwYXRoIGQ9J00zIDNoMThhMSAxIDAgMCAxIDEgMXYxMmExIDEgMCAwIDEtMSAxaC03djJoM3YySDd2LTJoM3YtMkgzYTEgMSAwIDAgMS0xLTFWNGExIDEgMCAwIDEgMS0xem0xIDJ2MTBoMTZWNXonLz48L3N2Zz4%3D&logoColor=white)
![.NET](https://img.shields.io/badge/.NET_10-WPF-512bd4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-f5a623)

[**Download**](../../releases/latest) · [**All versions**](../../releases) · [**Changelog**](CHANGELOG.en.md)

<sub>Windows 10/11 (64-bit) · NTFS, FAT32, exFAT · English and German · light, warm and dark</sub>

</div>

![Overview](docs/screenshots/en/uebersicht.png)

## Quick start

1. Run the **setup** `Gimbo-Backup-Setup-….exe` from [Releases](../../releases) (Gimbo then tells you about new versions and installs them too if you like), or unzip the whole ZIP into a folder and run `Gimbo Backup.exe`. Gimbo needs administrator rights.
2. **New task**: *Windows system* or *Drive or disk* for an image, *Mirror folders* or *Folders with versions* for files.
3. Pick a target (second or external drive, network folder) and when: manually, on a schedule, in real time or when the USB drive is plugged in.
4. Under **Rescue**, set up a USB stick once (1 GB or more) or turn on the boot entry. In an emergency, start from it (boot menu, usually F12), pick a snapshot, restore.

> If Windows shows a SmartScreen warning: *More info* → *Run anyway*.

## Features

| Area | What it does |
|---|---|
| **System image** | Windows while it runs, via shadow copies, optionally more drives or whole disks; used areas only |
| **Backup store** | Every snapshot complete, only new data is stored; compressed, optionally encrypted (AES); retention by rules, verified after every backup |
| **Folder sync** | Mirror, update or two-way; old versions go to the versions folder; detects moved files, reads open files via a shadow copy; skips folders you pick, per task or for all; chains of several folder pairs in one run, goes easy on hard disks with a read head |
| **Restore** | Mount a snapshot as a drive, copy single files, write back a partition or disk, export as VHDX |
| **Rescue** | Stick or boot entry with the Windows recovery environment; finds backups on all disks and on the network, also restores to a new disk; the stick is never made on a disk holding backups |
| **Automation** | Schedule, sign-in, idle, real time or when the target is connected; catches up on missed runs, wakes the PC if wanted; pauses on battery, full screen or while you work |
| **Reports and alerts** | A page with every change after each run, deleted one by one or all at once; run panel with speed, files per second and expected finish, history, notices at the bottom right of the screen, optionally to your phone too |
| **More** | Tray with quick view, sidebar with names or icons only, updates with changelog in the app, settings backup in one file, commands before and after, command line (`--run "Name"`, `--run-all`, `--list`) |

## What works and what doesn't

- Images of GPT and MBR disks with NTFS, ReFS, FAT32 and exFAT. Dynamic disks and Storage Spaces are not supported.
- The running Windows is restored from the rescue environment, not from within itself. If Windows is encrypted with BitLocker, use the stick instead of the boot entry.
- Targets are local and USB drives and network folders; cloud storage only through its folder on the PC.
- Shadow copies are made without VSS writers: databases (e.g. SQL Server) and running virtual machines are captured as after a power cut and may need a repair after restoring. Use the program's own backup for them.
- Images, shadow copies and the rescue need administrator rights.

## What you can rely on

- **Written first, valid then:** New data reaches the disk before a snapshot uses it; an aborted backup leaves no half snapshot and resumes next time.
- **Verified:** After every backup the new data is read back and checked, the whole store at an interval you choose. A block read wrong once is read a second time before it counts as damaged; the message names the affected snapshots, and the next backup stores missing data again. A damaged snapshot does not make the others unusable.
- **Nothing gets lost:** Sync replaces a file only once the new version is complete; old versions go to the recycle bin or versions folder; if the recycle bin is turned off or a file is too large for it, Gimbo uses the versions folder. Only the choice *Delete permanently* keeps nothing old. If a run would delete unusually much, Gimbo asks first.
- **Protected:** Settings and tasks live in a folder only administrators can change; commands from folders any account may change never run automatically with full rights. Restore never overwrites the backup it reads from, the running Windows or the disk Gimbo runs from; other disks after asking, even if they hold further backups. For the rescue stick, no disk is erased that a task uses or on which Gimbo finds images or a version folder; only a mirror without a task and without versions goes unrecognised.
- **Only genuine updates:** Every release is signed; Gimbo installs only when signature and checksum match.

Still: restore and check your backups now and then, and keep important data in more than one place.

## Connections

On its own, Gimbo only talks to **GitHub**: `api.github.com` for the update check (can be turned off) and GitHub's download servers for the update. Otherwise only to what you enter: network folders as targets and, if turned on, your address for phone alerts (e.g. ntfy). No telemetry, no accounts.

## Screenshots

<table>
<tr>
<td width="50%"><img src="docs/screenshots/en/uebersicht-laeuft.png" alt="Run panel"><br><sub><b>Run panel · what is happening and what is left</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/berichte.png" alt="Reports"><br><sub><b>Reports after every run</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/zurueckholen.png" alt="Restore"><br><sub><b>Restore · snapshots, drives, files</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/aufgaben.png" alt="Tasks"><br><sub><b>Tasks</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/editor-system.png" alt="Back up the Windows system"><br><sub><b>New task · Windows system</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/editor-ordner.png" alt="Mirror folders"><br><sub><b>New task · folders</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/editor-zeitplan.png" alt="Schedule"><br><sub><b>When to back up</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/verlauf.png" alt="History"><br><sub><b>History of all runs</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/uebersicht-hell.png" alt="Light theme"><br><sub><b>Light theme</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/uebersicht-warm.png" alt="Warm theme"><br><sub><b>Warm theme</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/einstellungen.png" alt="Settings"><br><sub><b>Settings</b></sub></td>
<td width="50%" align="center"><img src="docs/screenshots/en/infobereich-karte.png" width="260" alt="Card in the notification area"><br><sub><b>Notification area · quick overview with the running backup</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/bericht-fenster.png" alt="Report in its own window"><br><sub><b>Report in its own window · search, zoom, print, PDF</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/einstellungen-aenderungen.png" alt="Changelog"><br><sub><b>Built-in changelog · every version, also offline</b></sub></td>
</tr>
</table>

<p align="center"><img src="docs/banner.png" width="760" alt="Gimbo Backup"></p>

## Building

.NET 10 SDK on Windows:

```powershell
dotnet test app/tests/GimboBackup.Core.Tests -c Release
dotnet publish app/src/GimboBackup.App -c Release -r win-x64 --self-contained true -o publish
```

The setup is built with Inno Setup 6 from `app/installer/GimboBackup.iss`.

## License

- [MIT License](LICENSE) © 2026 Hiarni, provided without warranty.
- Bundled libraries are under their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Microsoft's terms apply to the Windows recovery environment and WebView2.
- Use only on PCs, disks and data you have permission for.
- Microsoft and Windows are trademarks of the Microsoft group of companies; Gimbo Backup is not affiliated with Microsoft.
