<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <a href="CHANGELOG.md">Deutsch</a> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <b>English</b>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Changelog

**Everything new in Gimbo Backup, latest version first.**

[Download](../../releases) · [README](README.en.md)

</div>

## 1.0.3

- Update fixed: since 1.0.1 the program file still reported version 1.0.0, so the update stopped after downloading and the settings showed the wrong version

## 1.0.2

- Safer restores: the target disk is recognised by number, size, model and serial number; if anything changes between choosing and writing, nothing is written. The boot disk of the running Windows and the place where Gimbo Backup itself lives are now protected too, and the final confirmation lists every warning. Single partitions next to Windows (such as D:) can now be restored
- Rescue stick: the list also shows USB sticks that report as a fixed disk and refreshes by itself when a stick is plugged in or removed. Boot entry and stick show when a newer rescue tool is available

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-32.svg" alt="32 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | “Every n hours” only ran once a day; it now runs all day in steps from the set time, like the Windows task (at most every 23 hours) |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | The app started scheduled backups up to ten minutes before their time |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | A queued automatic run that was cancelled was back in the queue half a minute later |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | “At sign-in” ignored the minimum gap between two runs |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | The PC could go to sleep in the middle of a backup |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Editing a task while it ran lost the result of that run |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Commands before and after the run that contained quotes (paths with spaces) were mangled |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Command line: exit code 1 when a run fails, and “--exit” always exits |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A password entered in the task editor but not saved was forgotten right away; it now lasts until Gimbo Backup exits |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A mistyped password stayed remembered and every later run failed; for a new backup the password is now asked twice |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | If another drive had the target's letter, the backup went there |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | FAT and exFAT drives (such as USB sticks) are locked or flushed for the backup, otherwise there is a warning |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A missing boot code on an MBR disk still reported success |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cleanup and retention could delete data that was being restored or verified; they now wait |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Once the target was full every later run failed; cleanup now also runs after a failure |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | “Rebuild index” could throw away good data at a damaged spot |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A failed password change left the old password working |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If another drive had the remembered letter, it was synced with; the drive now counts as not connected |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: on the first run “Left/Right wins” also overwrote newer files; the newer one now wins and the older goes to the versions |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: files that had not changed on either side were copied as a conflict on every run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The safety brake counted excluded files and so stepped in too late |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A filter such as “\Temp” applied at every folder depth instead of only at the top |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | In a self-chosen version folder, other files with a date in their name were deleted too |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Real time: a failed run was not repeated, and its own copies triggered a second run right away |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Folders ending in a dot or space, a folder replacing a file of the same name and changed upper/lower case are synced correctly |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The target list offered disks as “smaller: will be adjusted” that were refused afterwards |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Write protection and offline were not lifted for partitions, and after a cancel Windows could mount old leftovers |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Progress stood still for a long time during verification, and errors were missing from the log |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Only administrators can change the rescue folder now |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | A boot menu timeout of 0 seconds kept the boot entry from ever appearing |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue tool: going back from “one partition” to “whole disk” failed; the log is now kept after the restart |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Updates from the internet are only installed with a checksum |

</details>

## 1.0.1

- Calmer settings like in the other Gimbo programs: what belongs together sits in one box with fine dividers, the icons are plain grey. Settings that depend on the row above are indented, detailed explanations are in the tooltip. Applies to settings, task editor and rescue
- Reset window size: a button under Settings > Startup and window puts the window back to its original size, centred on the current screen

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-2.svg" alt="2 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | The choice “Install automatically” was easy to misread: now two switches, “Check for updates automatically” and, indented, “Install updates automatically” |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Switching tabs in the settings no longer needlessly saves the settings file |

</details>

## 1.0.0

- First version: system image and folder sync in one program
- Image of the running Windows through shadow copies, only used areas, every snapshot complete, only new data is stored; compressed, optionally encrypted
- Retention by days, weeks, months and years, pin snapshots, verification after every backup
- Mirror, update or two-way folders, with versions folder and a safety brake for unusually many deletions
- Restore: browse a snapshot as a drive, write back a partition or disk, export as VHDX
- Rescue: rescue stick and boot entry “Gimbo Backup Rescue” bring Windows back even if it no longer starts or the disk has been replaced
- Schedule, real time, idle and “as soon as the target is connected”, gentle in the background, notifications also to your phone
