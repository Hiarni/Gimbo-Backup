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
| **System image** | Windows while it runs, via shadow copies, optionally more drives or whole disks; used areas only, folders you pick are left out |
| **Backup store** | Every snapshot complete, only new data is stored; compressed, optionally encrypted (AES); retention by rules, verified after every backup |
| **Folder sync** | Mirror, update or two-way; old versions go to the versions folder; detects moved files, reads open files via a shadow copy; skips folders you pick, per task or for all; chains of several folder pairs in one run, goes easy on hard disks with a read head |
| **Restore** | Mount a snapshot as a drive, copy single files, write back a partition or disk, export as VHDX |
| **Rescue** | Stick or boot entry with the Windows recovery environment; finds backups on all disks and on the network, also restores to a new disk; the stick is never made on a disk holding backups |
| **Automation** | Schedule, sign-in, idle, real time or when the target is connected; catches up on missed runs, wakes the PC if wanted; pauses on battery, full screen or while you work |
| **Reports and alerts** | A page with every change after each run, deleted one by one or all at once; run panel with speed, files per second and expected finish, history, notices at the bottom right of the screen, optionally to your phone too |
| **More** | Tray with quick view, sidebar with names or icons only, updates with changelog in the app, settings backup in one file, commands before and after, command line (`--run "Name"`, `--run-all`, `--list`) |

### In detail

<details>
<summary><b>Tasks and when they run</b></summary>

- **Four types:** *Windows system*, *Drive or disk*, *Mirror folders*, *Folders with versions*; each comes with suitable defaults. Tasks can be duplicated and turned off one by one.
- **Nine triggers:** daily, on weekdays, monthly, every few hours, at sign-in, when idle, as soon as the target is connected, in real time or manual only.
- **Considerate:** automatic runs work gently in the background, pause in full screen, on battery or, if you like, while you work, and continue by themselves. You can resume them by hand at any time.
- **Order:** tasks run one after another, optionally several with different targets at once. Two tasks never write to the same folders.
- **After the run:** close Gimbo, sleep, hibernate or shut down, as a fixed setting or only for the backups running now. If the PC is in use, it stays on.
- **Commands before and after:** for example to stop a service. If the command before fails, the run does not start.
- **A list per account:** every Windows account has its own tasks.

</details>

<details>
<summary><b>System image and backup store</b></summary>

- **Compression** off, fast or strong; Gimbo detects files that are already packed and leaves them as they are.
- **Encryption** with AES-256. The password can be stored for automatic runs, readable only by your Windows account. Without the password nobody can get at the data, not even you.
- **Retention:** how many latest snapshots stay, plus one per day, week, month and year. Pinned snapshots and those of other PCs in the same store are never thinned out.
- **Verification** after every backup and, at an interval you choose, for the whole store.
- **Skip folders:** games, downloads or other folders including subfolders stay out of the image, Windows stays complete. After a restore these folders are empty; Gimbo shows beforehand which ones are missing. Folders Windows needs to start and cloud folders such as OneDrive cannot be picked.
- **Saving space:** page and hibernation files are left out, Windows recreates them itself.

</details>

<details>
<summary><b>Folder sync</b></summary>

- **Direction:** *Mirror* turns the target into an exact copy, *Update* never deletes anything there, *Two-way* brings both folders in line.
- **Drive unplugged, power lost:** two-way sync only remembers a file once it has safely arrived. If it is then missing on one side, it is copied again and not deleted on the other.
- **Conflicts** when both sides changed: keep both, or take the newer, the left or the right version.
- **Comparison** by time and size or by content; copies can also be read back and compared.
- **Old versions** to the versions folder, limited by days and number per file, to the recycle bin or gone for good.
- **Skip folders:** pick them including subfolders, for one task or in the settings for all. The source path may be pasted with quotation marks or lead to the same folder another way.
- **Filters:** leave out patterns such as `*.tmp` or `node_modules\`, or take only certain files; junk and system files stay out by themselves.
- **Speed limit** in MB/s, for example for a NAS over Wi-Fi, and NTFS permissions copied along if you like.
- **Deletion brake:** if a run would delete more than the share you set, or the source is suddenly empty, Gimbo asks first; automatic runs then change nothing.
- **Dropouts:** if a drive or NAS disappears during a run, it stops at once. A file too large for FAT32 does not stop the whole run.

</details>

<details>
<summary><b>Restore</b></summary>

- **Browse files:** a snapshot appears as a read-only drive in Explorer, just copy from there.
- **Write back:** a single partition or a whole disk, also to another one; if a snapshot holds several disks, you pick the right one. For locked targets the list says why.
- **Save as a VHDX file**, for example for a virtual machine.
- **Manage snapshots:** pin, verify, delete.
- **Older versions of folders:** the versions folder of each task opens in Explorer with one click.

</details>

<details>
<summary><b>Rescue</b></summary>

- **Stick:** read back after writing and compared block by block; if it stores wrongly, Gimbo tells you from which point. If it is out of date, you get a notice.
- **Boot entry:** a choice when the PC starts, no stick needed.
- **In the rescue menu:** find backups (with PC name and date of the newest snapshot), connect a network folder, unlock a BitLocker drive with the recovery key, write back a whole disk or one partition, open Windows repair and the command prompt.
- **Notices before restoring:** Gimbo warns if the original disk is still connected or the stick runs in the wrong boot mode, and explains step by step what to do on an empty disk.
- **Safe to use:** before overwriting, a summary shows everything once more, and you confirm with the number of the disk.

</details>

<details>
<summary><b>Overview, history and reports</b></summary>

- **Overview:** see at a glance whether everything is backed up, what runs next, how much space is free and which backup is overdue. You set per task when that is.
- **Run panel:** current file, speed now, average and peak, a curve of the last minute, files per second and expected finish; every run can be paused and stopped.
- **History:** all runs, filtered by task, period, automatic or with problems; a double-click opens the report or the log.
- **Reports:** one HTML page per run in its own window with search, zoom, print and PDF, or in the browser if you prefer. Location and how long they are kept are up to you.
- **Deleting reports:** one by one or all those shown at once, normally to the recycle bin. If that is turned off in Windows, Gimbo says so and deletes permanently only after you confirm.
- **Exceptions:** files in use, denied access and the like need not count as errors; they still appear in the report.

</details>

<details>
<summary><b>Notices and notification area</b></summary>

- **Notice cards** at the bottom right, always or only on problems. They wait until you are back at the PC and do not disturb full screen.
- **Reminder:** if a task has not succeeded for too long, for example because the external drive was missing, Gimbo reminds you at most once a day; this can be turned off.
- **To your phone:** results and reminders also go to an address of your choice, meant for ntfy, also on your own NAS.
- **Notification area:** a click shows the quick view, a right-click the menu with back up, pause, stop, latest report and *Afterwards*.

</details>

<details>
<summary><b>Settings, updates and command line</b></summary>

- **Appearance:** light, warm, dark or like Windows; sidebar with names or icons only; English or German. Window size and position are remembered and can be reset.
- **Back up settings:** all settings and tasks as a ZIP, for example for a new PC. Passwords are not included, and tasks are turned off at first after restoring.
- **Updates:** Gimbo checks once a day, shows what is new before installing and, if you like, installs by itself as soon as nothing is running. The changelog can also be read offline.
- **Command line:** `gimbo-backup --run "Name"`, `--run-all`, `--list`, `--exit` and `--help`. A run ends with 0 if all went well, otherwise with 1; a wrong argument with 2. After the setup, the short name works in *Run* (Win+R) and with `Start-Process`; otherwise use the path to `Gimbo Backup.exe`.
- **Report window by keyboard:** Ctrl+F searches, F3 jumps on, Ctrl+Plus and Ctrl+Minus zoom, Ctrl+P prints, Ctrl+S saves as PDF.

</details>

## What works and what doesn't

- Windows 10 version 1809 or later, or Windows 11, 64-bit. On PCs with an ARM processor Gimbo backs up and restores, but cannot create a rescue there yet.
- Images of GPT and MBR disks with NTFS, ReFS, FAT32 and exFAT. Dynamic disks and Storage Spaces are not supported. MBR disks with an extended partition can only be restored partition by partition, not as a whole disk; the backup points this out.
- Skipping folders in an image only works on NTFS drives. File names and very small files from them are still in the backup: it saves space but does not protect confidential data. Do not skip a folder that another program syncs with a cloud: restored empty, it could delete the files online as well. Only Gimbo and rescue sticks from version 3.3.0 on can read such snapshots, so create the stick again once.
- The running Windows is restored from the rescue environment, not from within itself. If Windows is encrypted with BitLocker, use the stick instead of the boot entry.
- Targets are local and USB drives and network folders; cloud storage only through its folder on the PC.
- Shadow copies are made without VSS writers: databases (e.g. SQL Server) and running virtual machines are captured as after a power cut and may need a repair after restoring. Use the program's own backup for them.
- Real time, idle and *Target connected* need Gimbo to be running (the notification area is enough). Fixed times are started by Windows Task Scheduler while you are signed in.
- Enter network folders as `\\server\share`; with administrator rights Gimbo does not see mapped drive letters.
- Folder sync leaves out links (symlinks, junctions) and files that are online only (e.g. OneDrive).
- Images, shadow copies and the rescue need administrator rights.

## What you can rely on

- **Written first, valid then:** New data reaches the disk before a snapshot uses it; an aborted backup leaves no half snapshot and resumes next time.
- **Verified:** After every backup the new data is read back and checked, the whole store at an interval you choose. A block read wrong once is read a second time before it counts as damaged; the message names the affected snapshots, and the next backup stores missing data again. A damaged snapshot does not make the others unusable.
- **Nothing gets lost:** Sync replaces a file only once the new version is complete; old versions go to the recycle bin or versions folder; if the recycle bin is turned off or a file is too large for it, Gimbo uses the versions folder. Only the choice *Delete permanently* keeps nothing old. If a run would delete unusually much, Gimbo asks first, and automatic runs then change nothing.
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
<tr>
<td width="50%"><img src="docs/screenshots/en/rettung.png" alt="Rescue"><br><sub><b>Rescue · stick and boot entry</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/wiederherstellen.png" alt="Restore a disk"><br><sub><b>Write back a disk or save it as VHDX</b></sub></td>
</tr>
</table>

<details>
<summary><b>More views</b></summary>

<table>
<tr>
<td width="50%"><img src="docs/screenshots/en/editor-art.png" alt="Type of task"><br><sub><b>New task · the four types</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/editor-optionen.png" alt="Options"><br><sub><b>New task · options</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/zurueckholen-fassungen.png" alt="Older versions"><br><sub><b>Restore · older versions of folders</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/uebersicht-symbole.png" alt="Narrow sidebar"><br><sub><b>Sidebar with icons only</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/einstellungen-laeufe.png" alt="Operation"><br><sub><b>Settings · operation</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/einstellungen-berichte.png" alt="Reports and exceptions"><br><sub><b>Settings · reports and exceptions</b></sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/en/einstellungen-hinweise.png" alt="Notifications and appearance"><br><sub><b>Settings · notifications and appearance</b></sub></td>
<td width="50%"><img src="docs/screenshots/en/lizenzen.png" alt="Licenses"><br><sub><b>Licenses and notices</b></sub></td>
</tr>
<tr>
<td width="50%" align="center"><img src="docs/screenshots/en/hinweis-fertig.png" width="380" alt="Notice card"><br><sub><b>Notice card after a run</b></sub></td>
<td width="50%" align="center"><img src="docs/screenshots/en/hinweis-warnung.png" width="380" alt="Reminder"><br><sub><b>Reminder about an overdue backup</b></sub></td>
</tr>
<tr>
<td colspan="2" align="center"><img src="docs/screenshots/en/dialog-loeschen.png" width="380" alt="Confirmation"><br><sub><b>Delete all reports · confirmation without recycle bin</b></sub></td>
</tr>
</table>

</details>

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
