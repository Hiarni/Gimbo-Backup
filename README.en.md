<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <a href="README.md">Deutsch</a> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <b>English</b>

<img src="docs/icon.png" width="112" alt="Gimbo Backup">

# Gimbo Backup

**Backs up Windows and your folders in one program: system image and folder sync.**

Image of the running Windows · only new data is stored · mirror, update or two-way folders · versions · schedule, real time and USB drive · restore single files · rescue stick

[Download](../../releases) · [Quick start](#quick-start) · [Features](#features) · [Changelog](CHANGELOG.en.md)

<sub>Windows 10/11 (64-bit) · NTFS, FAT32, exFAT · English and German · light and dark</sub>

</div>

![Overview](docs/screenshots/en/uebersicht.png)

## Quick start

1. Download the installer `Gimbo-Backup-Setup-….exe` from [Releases](../../releases) and run it. It puts Gimbo Backup into *Program Files*, with an entry in the Start menu and under *Apps*; updates then arrive on their own.
   Without installing: unzip the whole ZIP into a folder and run `Gimbo Backup.exe` (the DLLs belong next to it).
   Gimbo asks for administrator rights, which images and shadow copies need.
2. **New task**: *Windows system* or *Drive or disk* for an image, *Mirror folders* or *Folders with versions* for documents, pictures, projects.
3. Pick a target (second or external drive, network folder), then when: manually, on a schedule, in real time or as soon as the USB drive is plugged in.
4. Done. The overview shows at a glance whether everything is backed up and reminds you when a backup is overdue.

> If Windows shows a SmartScreen warning: *More info* → *Run anyway*.

## Features

| Area | What it does |
|---|---|
| **System image** | Backs up the running Windows through shadow copies: EFI, Windows, recovery, and optionally other drives or whole disks. Only used areas; deleted files and the page file stay out |
| **Backup store** | Every snapshot is complete, but only new data is stored. Compressed, optionally encrypted with a password (AES). Retention removes old snapshots (last, daily, weekly, monthly, yearly), important ones can be pinned. A damaged snapshot does not spoil the others, an interrupted backup resumes where it stopped next time |
| **Verification** | After every backup the new data is verified, the whole store at an adjustable interval |
| **Folder sync** | Mirror, update or two-way, several folder pairs per task, filters. Deleted and overwritten files go to the versions folder first. Detects moved files, optionally compares content, copies NTFS permissions and can be limited to a speed (MB/s). Open files are read through a shadow copy |
| **Safety brake** | If a run would delete an unusual amount, Gimbo asks first. An automatic run then changes nothing |
| **Rescue** | Rescue stick or the boot entry “Gimbo Backup Rescue” in the boot menu: starts a lean Windows environment, finds the backups on all disks (also on the network, BitLocker drives can be unlocked) and writes Windows back, even to a new disk |
| **Restore** | Mount a snapshot as a drive and copy single files, write back a partition or a whole disk (safety check before, verification after) or export it as VHDX. Open older versions of folders |
| **Automation** | Daily, weekly, monthly, every few hours, at sign-in, when idle, in real time or as soon as the target is connected. Through Windows Task Scheduler without an administrator prompt, missed runs are caught up, optionally waking the PC for them. A BitLocker stick starts its task once unlocked, a NAS may hang for a moment |
| **Gentle** | Automatic runs at low priority, pause on battery, in full screen or while someone is using the PC, paused runs can be resumed by hand. Several tasks at once or one after another, then sleep or shut down if you like |
| **Run panel** | Shows step by step what a run is doing: which file is being copied, replaced, moved or deleted and where to, colour-coded by kind, plus what is left (changes per kind, amount of data, time). In Overview, Tasks and the notification area |
| **Reports** | After every run a clear page: what was new, replaced, moved or renamed (from → to) and deleted, and where the old version went (recycle bin, versions folder, permanently). For images: drives, sizes, newly stored data, verification and snapshot. Available under *Reports* and in the history, can be turned off. Opens in its own window with search, zoom, print and PDF (or in the browser if you prefer) |
| **Exceptions** | Files in use, access denied, changes during the run, unreadable folders and a missing shadow copy can be set not to count as errors and not to lower “healthy”. The report lists them separately |
| **Notifications** | Windows notifications, reminders for overdue backups, optionally to your phone. History of all runs with log |
| **Security** | Settings, tasks, history and logs live in a folder only administrators can change (`C:\ProgramData\GimboBackup`). Gimbo does not follow planted folder links, never deletes in the target through links and loads its program parts only from the program folder. Before and after commands from folders any account may change never run automatically with full rights. Updates only with a checksum signed with the Gimbo key, failed ones are rolled back |
| **More** | Notification area with progress, start with Windows, updates from GitHub (optionally automatic, with what's new and a built-in changelog), back up and restore settings and tasks in one file (imported tasks arrive switched off), commands before and after a task, command line |

**Prepare the rescue:** Under *Rescue*, set up a USB stick once (from 1 GB) or turn on the boot entry. In an emergency, boot the PC
from it (boot menu, usually F12, F11 or F8), choose backup and restore point, confirm the target disk, done. The rescue is built on
the Windows recovery environment and so brings this PC's drivers along. If Windows is encrypted with BitLocker, please use the stick.
One stick is enough for several PCs: the rescue shows for each backup which PC it comes from.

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
<td width="50%"><img src="docs/screenshots/en/einstellungen.png" alt="Settings"><br><sub><b>Settings</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/uebersicht-hell.png" alt="Light theme"><br><sub><b>Light theme</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/bericht-fenster.png" alt="Report in its own window"><br><sub><b>Report in its own window · search, zoom, print, PDF</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/einstellungen-aenderungen.png" alt="Changelog"><br><sub><b>Built-in changelog · every version, also offline</b></sub></td>
</tr>
</table>

## Command line

| Command | What happens |
|---|---|
| `"Gimbo Backup.exe" --run "Windows system"` | Starts a task (name or ID) |
| `"Gimbo Backup.exe" --run-all` | Starts all enabled tasks |
| `"Gimbo Backup.exe" --list` | Lists the tasks with their last result |

If Gimbo is already running, the running program takes over the command. `--run` then waits for the result and passes it on as exit code (0 = succeeded, 1 = not succeeded).

<p align="center"><img src="docs/banner.png" width="760" alt="Gimbo Backup"></p>

## License and legal

- [MIT License](LICENSE) © 2026 Hiarni. Libraries used and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), also in the program under *Settings → Updates and about*.
- Provided without warranty. Verify your backups regularly and keep important data in more than one place.
- Microsoft and Windows are trademarks of the Microsoft group of companies. Gimbo Backup is not affiliated with Microsoft.
