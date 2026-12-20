<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <a href="CHANGELOG.md">Deutsch</a> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <b>English</b>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Changelog

**Everything new in Gimbo Backup, latest version first.**

[Download](../../releases) · [README](README.en.md)

</div>

## 2.8.0

- Faster folder sync: many small files are copied about twice as fast. Gimbo flushes finished copies to disk in groups instead of one by one and moves each copy into place through its open handle, which is also safer
- More protection against programs without admin rights: they can no longer silently switch Gimbo off with a planted lock. Before and after commands whose program or script lies in a folder any account may change no longer run with full rights in automatic runs, and the task editor warns beforehand
- Changed behaviour: if a script for the commands lies for example under `C:\Scripts` or in the user folder, automatic runs no longer run that command until the script moves to a protected folder (such as under “Program Files”). If it is the before command, or there is a before command, the run does not start at all, so that for example a stopped service is never left off. Commands with `cd`, `if`, `for` or a change of `PATH` cannot be checked and count the same, as does `powershell` without `-NoProfile` when there is a PowerShell profile in “Documents”, and an inner `cmd` without `/d` when an AutoRun command is set for the account. Runs started by hand only warn
- Backup store: cleanup and verification read identical parts of the block lists only once and are much faster with many snapshots; “verify only new” no longer leaves gaps

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-16.svg" alt="16 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | When comparing by content, the next pair of files no longer counts as different by mistake after a read error (for example on a locked database), and verification after copying no longer fails for no reason |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If replacing fails after the old version went to the recycle bin, it is reliably put back in place |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | “Verify only new” reads every pack it touches in full, so damage in blocks of an aborted run no longer goes unnoticed until the next full verification |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Verifying a single snapshot no longer fails because of damage that this snapshot does not use |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A pack file that is too short no longer counts as verified |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | A locked BitLocker stick (also with FAT32 or exFAT) is never erased as a rescue stick, and the erase protection also finds backups in folders such as “Windows” |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue boot entry is safely written to disk right after it is created |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | With the built-in Administrator account or without UAC, fixed schedules and autostart are kept instead of being removed |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Logs of real-time runs that drop out of the history are deleted with them and no longer pile up by the hundred thousand |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Before and after commands: redirections like `2>&1` and `>nul` are understood correctly; an unsafe after command stops the run before the before command, so a stopped service is never left off |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | After importing settings, the previous state stays as `.vor-import`, even after further saves |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Importing shows a new push address and a new report folder before they are taken over |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | After an automatic update the window only opens if it was open before |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If the NAS of an image target is asleep, the window no longer freezes at start, after image runs or on “Restore” |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Leaving the “Restore” page and coming back quickly no longer shows the snapshots twice or asks for the password twice |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Scrolling the history no longer accesses the report folder; if a report is gone, double-clicking opens the log again |

</details>

## 2.7.3

- What's new in a found update now uses the same text colour as the changelog, in light and dark mode

## 2.7.2

- Reports open again: since 1.1.17 the report window stayed empty and said "The data directory could not be created". Its browser data is now kept in `%LOCALAPPDATA%\GimboBackup\WebView2` again

## 2.7.1

- New app icon without the small G, matching the whole Gimbo family. After the update Windows reloads the icons once, so the Start menu and taskbar show the new one right away
- What's new in a found update now really shows below the version line (2.7.0 did not read it from the release notes)

## 2.7.0

- Changelog in the app: *Settings › Updates and about* lists every version with its new features and fixes, foldable and readable offline
- When Gimbo finds an update, it shows what is new right below the version line, before you install it

## 2.6.0

- Updates are now signed: the app installs an update only if its checksum carries the signature made with the Gimbo key. Only the developer holds that key, so a hijacked GitHub account alone can no longer ship a fake update. An update without a valid signature is neither offered nor downloaded
- The update to this version still runs without the signature check, because the previous version does not know it yet. From here on every update is checked

## 2.5.0

- Major security update: Gimbo now writes, reads and deletes only exactly where the sync planned it. A program without admin rights can no longer use planted folder links to make Gimbo read other people's files or write to or delete in protected places. Open files are read from a shadow copy of the drive the source really lives on
- Changed behaviour: a link (junction, symbolic link) on the way to source or target only counts if an administrator or Windows created it, otherwise Gimbo reports that side as unreadable. If the version folder itself is a link, the run ends with a warning and nothing is cleaned up there
- Automation: a NAS or network drive may hang for a moment without tasks failing; a BitLocker stick starts its task as soon as it is unlocked; if a task switches to another stick that is already plugged in, it starts right away
- Tested on real FAT32 and exFAT drives, with a real shadow copy and with a drive root (`E:\`) as target. Installing via winget is gone, updates still come straight from the app. Also further issues fixed (list below)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-17.svg" alt="17 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | On FAT32 and exFAT sticks a change in letter case is now really applied, before the old name stayed |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a NAS enforces its own letter case, Gimbo reports it as a warning instead of „adjusted“ on every run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A version folder in OneDrive or on a drive with deduplication is cleaned up again and no longer grows without end |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If the source lies under a mounted drive, open files come from the shadow copy of the right drive; the log only mentions the shadow copy when it is really read from |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Marker file, permissions, times and attributes are never written through a planted link |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The fully checked temporary file can no longer be swapped before the final rename |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A version folder without a Gimbo marker file is no longer taken over, other files in it are never cleaned up |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a folder on the way to source or target cannot be reached, Gimbo names the real error instead of a hint about a link |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a file vanishes from the source while it is copied, the message is „source no longer present“ |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If the root or the version folder is missing because of missing rights, the „access denied“ exception can no longer turn this into a success |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cleaning up the store frees orphaned data again instead of keeping it forever, with one day of slack for clocks that are off |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A NAS that does not answer for a moment no longer counts as gone right away, waiting tasks no longer fail |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Network drives with a drive letter are checked in the background and no longer freeze the window |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A BitLocker stick also starts its task when it is unlocked only after being plugged in |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If a drive run could not start because of a restore in progress, it is caught up afterwards |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If a task switches to another stick that is already plugged in, it starts right away |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | If the program file is locked for a moment during an update (e.g. by the virus scanner), Gimbo retries the swap and the rollback |

</details>

## 1.1.17

- Security: the WPF and WebView2 DLLs now sit next to the EXE in the program folder instead of the account's temp folder, Gimbo no longer follows folder links planted by a program without admin rights, and settings, history and logs now live in the protected folder `C:\ProgramData\GimboBackup` (taken over on first start). An unprotected old task list is not taken over but set aside and reported. The installer always installs under Program Files
- Schedules with "Not on battery" are caught up as soon as the laptop is plugged in again, instead of being skipped until the next date. Also further issues from 1.1.16 are fixed (list below)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-45.svg" alt="45 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two different Gimbo stores at the same path are no longer mixed by a sync, only the same copy is mirrored |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | A failed update is rolled back again if the new version does not start up completely |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | An unreadable old task list no longer makes your own list look damaged at every start |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Uninstalling also removes the rescue boot entry and its image |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The boot menu timeout is only restored from protected files and never deleted after a read error |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Setting up the stick no longer fails on outdated partition data |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | An empty card reader or a drive without a file system no longer blocks a restore |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | On a NAS the free space for a VHDX image is now really checked |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “Every n hours” starts at the right time from the first day |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If Gimbo is open under another account, requests to the running program are no longer lost |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A switched-off NAS no longer freezes the window when drives are plugged in |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Phone notifications work over http again in your own network |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | With unlimited retention all logs are kept |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Pre-release versions are compared correctly when updating |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Saving no longer silently binds a task to a different stick; a reformatted stick or a new PC is bound by choosing the folder again via “Browse” |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | USB hard drives count as removable drives, mapped network drive letters are rejected with a hint to use the network path |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Saving a task no longer freezes while the NAS sleeps, and an image task can still be saved while away from it |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Phone notifications over http reach more home network addresses, but no longer public .box names |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A report opened from a notification stays open, even while Gimbo waits for mains power |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Uninstalling does not disturb a running restore, but cleans up the boot entry and work folders after a hang |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Notification images live in the program folder, reports and logs are only written by Gimbo itself |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Reports from the history only open from the report folder, and cleaning up old reports deletes nothing outside it |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The “Data folder” button is gone, because the folder now belongs to administrators only |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue system uses the account's keyboard layout, and keys pressed during a restore no longer pick a menu item |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The password stays hidden in the rescue command line |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Stores in mounted folders and deeper folders are found directly in the rescue system, and building the stick no longer renames backup folders |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Cancelling stops DISM cleanly, tool output is no longer lost, the current recovery environment is preferred and space is estimated more generously |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If a pack file is missing, a duplicate block is kept instead of being deleted by the cleanup, and an index rebuild no longer deletes unreadable packs in the same run |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The report window no longer loads anything from outside, older reports open again, and a notice appears when reports cannot be cleaned up |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Paths through a folder link of a normal account are rejected everywhere with a clear hint |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Browsing an image always leaves 5 GB free on C: |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | DISM works in its own folder when building the rescue stick |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Uninstalling no longer waits needlessly, and an update from 1.1.16 is not rolled back on a slow start |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A path typed back in by hand after “Browse” no longer binds the task to whatever drive is plugged in there |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A pack rejected by the index rebuild is no longer deleted by the next cleanup either while chunks count as lost |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “When target is connected” also runs if the drive is already plugged in at startup or was plugged in during a pause |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time sync with an unplugged target waits quietly instead of failing every 5 minutes |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Tasks from an imported settings backup are switched off until you check them and switch them on |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Version folders without Gimbo's marker file are never cleaned up (e.g. a screenshots folder), only a warning in the log |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | If the disk returns nothing but read errors (e.g. a USB adapter after a reset), the backup aborts instead of saving a snapshot full of zeros |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Editor hint when a BitLocker drive is imaged without backup encryption |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The update from 1.1.16 is tested in the build with the EXE alone, and the confirmation to 1.1.16 also arrives in an unsecured folder |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The update retries if the virus scanner briefly holds a new file |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Uninstalling now removes only Gimbo's own files, no foreign DLLs in the same folder |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The installer also detects Gimbo in another signed-in session and does not kill it there |

</details>

## 1.1.16

- Every Windows account has its own task list again (under `C:\ProgramData\GimboBackup\<account>`). On PCs with several admin accounts, 1.1.14 hid the second account's tasks and removed its schedules. A failed move no longer clears the schedules, the old list is kept as `jobs.json.migriert`
- The rescue stick never takes the disk with the Windows boot partition and clears the stick itself after identifying it. Also further issues in rescue, sync and the app are fixed (list below). Portable copies in user folders get no schedules and no autostart, and Gimbo tells you how to fix it

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-18.svg" alt="18 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | During an update restart the old program no longer saves anything, so it cannot overwrite settings that were just restored |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | A slowly starting new version is no longer wrongly rolled back as broken |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Setting up the stick checks the disk right before clearing it, a swapped drive with the same number is not erased |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Boot repair no longer hangs forever and prefers the bcdboot of the restored Windows |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A volume on the target disk whose location cannot be read stops the restore before the first write |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A VHDX image can go to a NAS, a FAT32 target for large images is refused up front |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | If Windows changes the EFI or recovery partition during the backup, the run warns |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Browsing an image no longer waits 10 seconds every time |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A second copy of your own store is mirrored correctly again, only foreign stores in the target stay untouched |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Very long file names keep all versions in one group, also with a counter |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | With a NAS real-time source switched off, the window no longer freezes every 30 seconds, and an unplugged drive no longer starts a failing run |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If another user is signed in, Gimbo says why the PC was not shut down |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Report and history are written in the background after a run, the lists only reload when their page is open |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Real-time runs no longer push older image runs out of the history |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Log files are cleaned up daily, also with unlimited retention |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Deleting a task also removes its saved sync lists and logs |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Phone notifications only go over https and without file paths |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The program folder check for schedules no longer wrongly refuses a normal installation |

</details>

## 1.1.14

- Safer: the task list now lives in a folder only administrators can change (`C:\ProgramData\GimboBackup`) and is moved there on first start. Before and after commands from an unsafe old list are removed, and Gimbo tells you so. Sync leaves Gimbo stores in the target alone, system folders are locked as mirror targets, and the PC no longer shuts down while a restore is writing. Also further issues in the backup store, sync and the app are fixed (list below)
- Exported settings no longer contain saved passwords, Gimbo asks for them on the first run. Import shows the commands it contains first

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-20.svg" alt="20 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A block read wrong once is only dropped if it is also wrong when read again (flaky USB connection) |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A mirror no longer deletes a Gimbo store in the target, such as another PC's image store on the same disk |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Windows, program and profile folders and the system drive root are locked as targets for mirror and two-way, also for imported tasks |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | After a run the PC does not shut down or sleep while a restore is writing or a rescue stick is being set up. Shutting down no longer force-closes other programs |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A partition can no longer be restored while a task is running |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time, idle and drive runs no longer close Gimbo or use up the choice "shut down after this run" |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A manual run resumes an automatically paused run instead of waiting without a reason |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If the new version does not start after an update, Gimbo rolls the update back and keeps running the old one |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time notices a new drive letter, and "target connected" with a network target is refused instead of never firing |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | An image target on the backed-up drive is also caught when written as a subst or network path |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Import applies settings and tasks fully or not at all |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Logs, reports and links open through Explorer instead of with administrator rights |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Autostart and schedules are only set up if Gimbo lives in a folder normal accounts cannot change |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | With the version folder on the same drive, a document saved at the same moment can no longer delete the old version |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Very long file names that differ only at the end keep separate versions in the version folder |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Files that are online-only in OneDrive are skipped instead of downloaded, and links with an unreadable tag are not searched |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Backups written by a newer version are no longer misread, and cleanup then stops safely |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Orphaned packs are not deleted while another PC reads from the store |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A folder emptied later no longer displaces the store next to it, and old backups of a former PC name are reported as a warning after half a year |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Invalid numbers in store files on a NAS no longer crash or hang Gimbo |

</details>

## 1.1.13

- Safer: backups of other PCs are never thinned out automatically, the prompt before large deletions names every reason, commands before and after a task no longer hang and only run from the protected data folder, and on the rescue stick no number key picks a disk by accident anymore. Also further issues in sync, the backup store and rescue are fixed (list below)

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-18.svg" alt="18 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Retention only thins out backups of this PC. Backups of other PCs stay until you delete them in the store list (1.1.12 could treat an active laptop as abandoned) |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The prompt before large deletions names every reason, including an empty source in another pair |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A before or after command that starts a program in the background no longer leaves the task running forever |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Before and after commands only run if the data folder and task list belong to the administrators. They run in the program folder and are logged only shortened, without passwords from the command line |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If the after command fails on a run with no changes, the run is shown as a warning |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The Report button in a notification only opens reports from the report folder |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Number keys no longer pick the target disk, "1" used to pick disk 0 |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue stick itself is locked as a target |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | With the version folder on another drive, a file that is in use no longer counts as deleted |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | In chains, renaming a folder no longer counts as deleting, and a few deletions no longer trigger the brake |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If the two-way sync's saved list is damaged, it only merges and deletes nothing |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Files with very long names can be moved into the version folder again |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | An existing folder with your own files is no longer taken as the store, and cleanup only deletes Gimbo's own temporary files |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | After a power cut Gimbo no longer creates a second store, and listing backups no longer renames a folder |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | While another PC restores from the same network store, this PC does not clean up |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | An image task and a mirror on the same drive can be edited again |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | A copied task disappears again if you cancel the editor, and repaired task IDs are saved |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Reports are smaller, and the report list loads in the background |

</details>

## 1.1.12

- Better protection against data loss: whole drives as folders are saved correctly, "Keep all backups" stays, two tasks may no longer write into the same folders, and retention applies per PC. Also further issues in restoring, the backup store and sync are fixed (list below). Settings files can now only be edited by hand with administrator rights

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-16.svg" alt="16 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | A whole drive as source or target (e.g. E:\) is saved correctly; it used to become "E:" and a wrong folder was synced. Saved tasks are repaired at startup |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | "Keep all backups" stays when saving in the editor instead of becoming "1 backup" |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Two tasks writing into the same folders are refused in the editor; a copy opens right away for adjusting |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Duplicate task IDs are fixed on load, copies get unique names |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Importing settings checks the tasks completely and refuses unusable files |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Briefly locked settings files (e.g. by a virus scanner) are read again instead of silently loading an older version |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The data folder is only writable by administrators, so other programs cannot slip commands to the app |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Retention applies per PC: a second PC that backs up rarely no longer loses its backups |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A damaged part of a block list makes cleanup stop instead of deleting image data; blocks only count as lost after a complete rebuild |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Chains with a subfolder: if a large part of a managed subfolder would be deleted, Gimbo asks first |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | The VHDX for browsing only grows in 1 MiB blocks, and the space needed is estimated correctly |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Before backing up a whole disk it is recognised by model, serial number and ID, not only by size |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Missing data in the store is detected before restoring, before the target is changed |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The PC stays awake while restoring, and cancelling asks first and then says the target must be restored again |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A backup store behind a symbolic folder link is protected when restoring |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A waiting task no longer keeps the laptop awake on battery while the running one is paused |

</details>

## 1.1.11

- Chained backups work again: a mirror can be backed up further again, also with a version folder or as a subfolder of another task. Also 14 issues in sync, backup store and automation are fixed (list below) and about 950 lines of unused code removed

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-14.svg" alt="14 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A mirror can be backed up further again (chain) even when it contains a version folder – since 1.1.10 the task was refused |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A one-way chain whose source is a subfolder inside another pair's target is no longer refused; mirroring never deletes originals there |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Targets that do not support flushing the write cache (WebDAV, some NAS) no longer cancel every copy |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Real-time monitoring keeps at most 5000 changed paths and then runs a full sync instead of using more and more memory |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | After verification has removed damaged blocks, cleanup keeps running with every backup instead of failing for a week |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Snapshots of a PC name that has not backed up for 90 days (reinstalled, renamed) are thinned out again |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Browsing checks the free space on C: first, and leftover browse files are deleted at startup |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | An idle task runs at most once per idle period instead of restarting all night with a minimum gap of 0 |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A task paused because of battery power no longer keeps the laptop awake |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Two simultaneous requests from Task Scheduler no longer report success too early |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Two starts in the same second no longer report a failure to Task Scheduler when the backup ran |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A scheduled run that arrives while Gimbo Backup is closing counts as not run and is caught up |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | "Run several tasks at once" also detects tasks that write to or read from the same folders |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | The demo (--demo) no longer changes real settings, reports or history and no longer takes scheduled runs |

</details>

## 1.1.10

- Better protection against data loss: Gimbo Backup was thoroughly reviewed and 20 issues are fixed (list below). Tasks whose folder pairs lie inside each other or whose version folder has the same name as a folder in the source are now refused with a message and need to be adjusted. Copying many small files takes a little longer, because every copy is safely on the disk before it replaces the old version

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-20.svg" alt="20 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Folder pairs that lie inside each other or share a target folder are refused instead of mirroring deleting the other pair's files |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Every copy is written to the disk before it is renamed: a power cut no longer leaves files full of zeros |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | With “delete permanently”, the safety brake also counts overwrites, for example when ransomware has encrypted the source |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: if the network drive is unreachable while deleting, a deleted file no longer comes back |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Large files that stay open (such as Outlook PST) are detected with their current state and backed up |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If the version folder has the same name as a folder in the source, this is reported instead of silently skipping the folder |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Planning no longer hangs with very many files of the same size |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the folder with the snapshots is briefly unreachable, cleanup stops instead of deleting the whole store |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Damaged blocks are sorted out after the full verification, and the next backup stores them again |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If several PCs back up to the same store, retention only removes the snapshots of its own PC |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | The verification after a backup reads from the target itself instead of the Windows cache |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Verifying new blocks remembers what was checked and no longer rereads the whole snapshot for weeks |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If a block is truly lost, cleanup reports it and still frees space instead of stopping every time |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | For a leftover lock of another PC, the message says which file can be deleted |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If the backup is inside a mounted VHDX, the disk holding the VHDX file can no longer be chosen as the target |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A failed restore is shown as an error instead of a warning |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | EFI and recovery partitions are flushed before reading, and changes during reading cause a warning |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue environment also recognises the chosen target disk by model and disk ID |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue stick: a stick swapped for an identical one is detected before it is erased |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | If the restart for restoring settings is declined, the file is no longer applied days later |

</details>

## 1.1.8

- Back up settings: under *Settings › Updates and about*, all settings and tasks can be backed up to a ZIP file and restored, for example for a new PC or after reinstalling. The file is checked before it is applied, and the previous settings are kept as `.bak` in the data folder. Saved passwords of encrypted tasks only work on the same PC with the same user; otherwise Gimbo asks for them at the next run

## 1.1.7

- Reports now live next to settings, history and logs under `%APPDATA%\GimboBackup\reports` instead of *Documents*. Existing reports move over on their own the first time you open the *Reports* page, and the links in the history keep working. A folder you chose yourself stays as it is

## 1.1.6

- Reports in their own window: reports now open in Gimbo Backup instead of the browser, in the app's theme. With search and match counter, zoom, print with preview, save as PDF, “Open in browser” and “Show in folder”. Can be turned off under *Reports* and *Settings › Operation* (then in the browser as before)

## 1.1.5

- Pause and resume: an automatic run held by the automatic pause (PC in use, full screen, battery) can now be resumed by hand and then runs to the end. Before, the automatic pause stopped it again two seconds later, for example after another run had opened its report, and only stopping and restarting helped. The task now shows “Paused (automatically)”
- Rescue stick: the check now compares block by block and says how much the stick did not store correctly and where it starts. The message now appears in red instead of blue

## 1.1.4

- Tidier on large screens: in a maximized window, Tasks, Reports, History, Restore and Rescue no longer stretch across the full width but sit in a centered column like Overview and Settings (as in the other Gimbo apps)

## 1.1.3

- Rescue for several PCs: when backups of several PCs are on one disk, the rescue shows each one's PC name and the date of its latest restore point, also in the restore point list and in the summary before writing back. For encrypted backups the PC appears only after the password

## 1.1.2

- Folder sync: Windows app aliases (such as `python.exe` or `winget.exe` under *AppData\Local\Microsoft\WindowsApps*) are skipped instead of being reported as errors, and “The file cannot be accessed by the system” (1920) now counts towards the “access denied” exception

## 1.1.1

- Calmer, consistent look: icons throughout in the accent colour, large numbers in text colour, options with grey icons. Colour is used only where it means something: status, warnings and the run panel

## 1.1.0

- The run panel shows what is happening: which file is being copied, replaced, moved or deleted and where to, colour-coded by kind, with the steps of the run and what is left (changes per kind, amount of data, time). In Overview, Tasks and the notification area, can be turned off
- Report after every run: what was new, replaced, moved or renamed (from → to) and deleted, and where the old version went (recycle bin, versions folder or permanently); for images drives, sizes, newly stored data, verification and snapshot. Can be turned on and off, optionally only when something changed, light/dark switchable in the report
- New *Reports* page in the sidebar: all reports available at any time and filterable, with location and retention. In the history and in the notification after a run, a button opens the report
- Exceptions: files in use, access denied, changes during the run, unreadable folders and a missing shadow copy can each be set not to count as errors and not to lower “healthy”
- Light theme easier to read: stronger text, visible card borders and sharper rendering

## 1.0.5

- New app icon: its own colour and a large symbol, easy to tell apart in the taskbar and notification area

## 1.0.4

- Installer as the main download: sets up Gimbo Backup in *Program Files*, with a Start menu entry, an entry under *Apps* and a clean uninstall (closes Gimbo and removes schedules and autostart). Soon also via winget: `winget install Hiarni.GimboBackup`. The ZIP without installation is still available
- Sturdier backup store: one damaged restore point no longer makes the others unusable, a failed long backup continues from there on the next attempt, and a damaged index is rebuilt automatically during cleanup
- Restore: for restore points with several disks you can choose the disk; display, browsing, restoring and VHDX export use it
- Rescue stick: a USB drive holding backups or a task's target is never offered or erased as a stick; the page says why it is missing

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-58.svg" alt="58 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | A task created shortly before its time only ran the next day |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | When switching to winter time a scheduled run could run twice |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | Started by Task Scheduler, Gimbo stayed open invisibly if another run was going on at the same time |
| <picture><img src="https://img.shields.io/badge/Schedule-F59E0B?style=flat-square" alt="Schedule"></picture> | Several Windows users: one user's autostart and schedules were overwritten or deleted by another user |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Real-time: after a watcher error or a reconnected drive, changes were no longer noticed |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Real-time: excluded files triggered runs, and constant changes postponed the run forever |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Real-time: runs without changes filled the history and the log folder |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | “Nothing to do” counted as a failure: exit code 1, no action afterwards, “last backed up” went stale |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | The command after the run was skipped after a cancel or failure, and commands kept running when cancelling |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Exiting, restarting, signing out and updates wait while a restore or a rescue build is running |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | Command line: “--list” showed nothing while Gimbo was running, and “--run” then always reported success |
| <picture><img src="https://img.shields.io/badge/Runs-8B5CF6?style=flat-square" alt="Runs"></picture> | History and logs were only trimmed when the setting was changed |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Encryption could be switched for an existing backup, and a wrong password only showed up during the run |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Drives that were not connected were missing from the task editor's selection and were removed on save |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | System backup: if the boot partition (EFI or System Reserved) was on another disk, it was missing from the image |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | NTFS on USB sticks and memory cards made the task fail because no shadow copy is possible there |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | BitLocker: directly read drives and the area behind the file system partly ended up encrypted in the image |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | An error while querying the shadow copy storage made the backup fail |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A shadow copy could be left behind after an error |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | Unreadable sectors in free space reported the image as incomplete |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | FAT/exFAT without a known data area: data could be missing, now every sector is saved |
| <picture><img src="https://img.shields.io/badge/Image-10B981?style=flat-square" alt="Image"></picture> | A target on a drive mounted as a folder was not recognized |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Rebuilding the index brought back damaged blocks that later backups would have deduplicated against |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cleanup kept going when the lock was lost (e.g. a dropped network connection) |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If two tasks created the same backup at the same time, one overwrote the other's keys |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cleanup postponed because of a running read was never done later |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Restoring and mounting (also on the rescue stick) protect the chosen restore point right from the start; verification no longer raises a false alarm during a cleanup |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: if the sync state had no entry (e.g. first run interrupted), “left/right wins” could overwrite the newer version |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way “newer wins”: the older version was lost with “delete permanently”; now it always goes to the versions |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way with content comparison: a difference with the same size and time was silently ignored; now it is a conflict |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Age/size filter: a freshly changed file whose target copy was old was never transferred again |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | An unreadable source folder with many target files weakened the safety brake |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: names differing only in letter case were later renamed unasked |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: certain damage to the state file made the job fail on every run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Source and target nested via a subst drive, junction or share were not detected; mirroring could delete the source |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A target file saved during a long copy was overwritten; now it is skipped |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Jobs sharing a version folder each cleaned it with their own rules |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Recycle bin: names ending in a dot or space could hit another file; if replacing failed, the target file was missing |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | “Open versions” did not find existing older versions (relative folder, several pairs, two-way, changed drive letter) |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If setting up Windows boot failed after a restore, it still said “Done” (also in rescue and for VHDX export) |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | While a restore, verification or mount was running, a second request could be started and was then silently dropped |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | “Browse” opened another drive in Explorer than the one of the chosen partition |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Browsing the same disk again failed with an error |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A partition could not be restored with “keep old IDs” while the original was still connected |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If the backup was on a subst drive, the disk behind it was not protected during restore |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | After a crash, a large part of a run's log was missing; now at most the last few seconds |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Small USB disks (320 GB) counted as a stick |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | A stick was preselected automatically |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | PCs with an ARM processor got an unusable stick; now the page explains that this is not possible there yet |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue's working folders were not protected against folders and links created beforehand by other accounts |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | If the boot entry could not be removed, it still said “removed” |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | No notice when the boot entry's drive was encrypted with BitLocker afterwards |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue stick could get the drive letter of a saved network drive |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | After a failed build a partial copy (up to 1 GB) was left behind |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Unknown values in tasks (e.g. from a newer version) corrupted the task; now it is turned off, and an unreadable task file is reported |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Helper files for Task Scheduler and the rescue stick no longer live in the user's temp folder where other programs could swap them |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Clicking a notification while Gimbo was closed reported “Command not understood” |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | “Pause while the PC is in use” showed different states in the tray and in the settings |

</details>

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
