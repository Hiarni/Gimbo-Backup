<div align="center">

<img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1e9-1f1ea.svg" width="18" alt="DE"> <a href="CHANGELOG.md">Deutsch</a> &nbsp;·&nbsp; <img src="https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/svg/1f1ec-1f1e7.svg" width="18" alt="GB"> <b>English</b>

<img src="docs/icon.png" width="72" alt="Gimbo Backup">

# Changelog

**Everything new in Gimbo Backup, latest version first.**

[Download](../../releases) · [README](README.en.md)

</div>

## 3.3.0

- Windows image: skip folders such as games or downloads while Windows itself stays complete; after a restore these folders are empty
- Two-way sync: if the drive is unplugged right after copying or the power fails, the next run no longer deletes the original
- Rescue: clear steps on empty disks and notices before something goes wrong, for example when the original disk is still connected
- Please create the rescue stick once more: older sticks cannot read images with skipped folders

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-11.svg" alt="11 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a NAS enforces its own letter case, your files on the PC are no longer renamed back |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A FAT32 stick used in another time zone no longer counts as completely changed in two-way sync |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If it is not certain after a two-way sync that everything arrived, Gimbo reports a notice instead of “done” |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Conflict copies keep their name even if a NAS enforces its own letter case |
| <picture><img src="https://img.shields.io/badge/Image-0EA5E9?style=flat-square" alt="Image"></picture> | If you only cancel the cleanup or verification after a backup, the backup still counts and is no longer reported as overdue |
| <picture><img src="https://img.shields.io/badge/Image-0EA5E9?style=flat-square" alt="Image"></picture> | If an MBR disk has an extended partition, the backup already tells you it cannot be restored as a whole disk |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If another PC cleans up the same store while you restore, the restore no longer stops with “Pack file is missing” |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | On an empty disk, the rescue tool now explains what to do instead of sending you in circles |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Notice if the original disk is still connected when moving, or if Windows is restored in the wrong boot mode |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | “Update now” no longer restarts while a window with your entries is still open |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | An automatic update waits if a password is only kept until exit, so scheduled backups no longer fail afterwards |

</details>

## 3.2.2

- Overdue backups: the reminder now comes as a notice and optionally to your phone, at most once a day, before it only appeared in the overview
- Real time: tasks no longer count as overdue just because nothing has changed for a long time

## 3.2.1

- Reports: “Delete all” also works when the recycle bin is turned off in Windows, reports are then deleted permanently after you confirm
- Tasks: skipping folders also works when the source path was pasted with quotation marks or leads to the same folder another way

## 3.2.0

- New “Warm” theme: a light background in linen and brown for all windows, reports, notices and the card in the notification area, selectable in the settings

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-2.svg" alt="2 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Reports-06B6D4?style=flat-square" alt="Reports"></picture> | Reports saved as PDF or printed are always light and easy to read, even when the program is set to dark |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | “Afterwards: exit the program” no longer cancels an update that is still downloading |

</details>

## 3.1.0

- New look, light and dark, with sharp text: all pages, windows and reports, plus the card in the notification area
- Notices appear as their own cards at the bottom right and stay until you are back at the PC
- Sidebar with names or icons only, switchable right in the bar or in the settings
- More details while a run is active: average, peak, files per second, expected finish and a curve of the last minute
- Skip folders: pick them for one task or in the settings for all tasks
- Reports: delete all shown at once, they go to the recycle bin
- Folder sync: if a drive or NAS fails during a run, it stops at once, and a file too large for FAT32 no longer stops the whole run

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-39.svg" alt="39 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Renamed OneDrive files that are online-only keep their copy in the target |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A file over 4 GB on FAT32 (target or versions folder) no longer stops the run, the rest is copied |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a drive or NAS is lost during a run, the sync stops at once and forgets nothing |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A link on one side and a real folder on the other is reported instead of silently skipped |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Conflicts with very long file names and files with invalid dates are synced |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Own versions folder inside the target: older versions stay even with several folder pairs |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Files saved just before deletion no longer go to the recycle bin |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the target runs out of space while cleaning up, the rest is done during the next run |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Damaged block lists and truncated storage files heal with the next backup |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cancelled cleanup is caught up on, and a clock set ahead no longer blocks checks and rebuilds |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If one of several disks fails, the backup ends at once instead of hours later |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If the backup is in a place that cannot be determined (e.g. a VeraCrypt container), restoring is refused |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Cancelling before writing starts reliably leaves the target untouched |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Notice before and after overwriting a BitLocker drive |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Cloned disks that were offline can be used as a target |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | “Understood” only applies to the chosen target, progress and cancel always stay reachable |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Older versions from two-way sync conflicts are listed under “Restore” |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Before erasing a stick, the prompt names partitions Windows cannot read |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The boot entry spares the rescue system of a second Windows |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | NAS sign-in in the rescue system really checks the entered credentials |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Boot entry also in Hyper-V and when the boot partition is on another disk |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | Number fields only take whole numbers: “1.5” no longer silently becomes 15 |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | A failed run shortly before the scheduled time no longer replaces it |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | Password and encryption can only be changed while the target is reachable, the stored password is no longer lost |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | Two removable drives using the same letter no longer interfere with each other |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | Runs cancelled by shutting down are caught up on, and after travelling the new time zone applies at once |
| <picture><img src="https://img.shields.io/badge/Tasks-F97316?style=flat-square" alt="Tasks"></picture> | The hint in the editor matches the chosen direction |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “After the run: Close Gimbo Backup” no longer closes the program and discards input while a task is being edited |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time jobs no longer block “Safely remove hardware” |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | If a file is deleted right after it was copied, two-way real-time sync now picks that up at once |
| <picture><img src="https://img.shields.io/badge/Reports-06B6D4?style=flat-square" alt="Reports"></picture> | Without a recycle bin (NAS), deleting a report asks first; a full drive leaves no partial reports |
| <picture><img src="https://img.shields.io/badge/Reports-06B6D4?style=flat-square" alt="Reports"></picture> | AltGr in the search no longer changes the zoom |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | A write-protected settings backup is applied once, not at every start |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Screen readers now also find the content of the settings tabs |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | The update waits while Gimbo Backup runs in another user session |
| <picture><img src="https://img.shields.io/badge/Setup-22C55E?style=flat-square" alt="Setup"></picture> | If an old installation is outside “Program Files”, the setup moves it there |
| <picture><img src="https://img.shields.io/badge/Setup-22C55E?style=flat-square" alt="Setup"></picture> | Uninstalling waits for other user sessions, autostart entries with special characters move along |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Waiting tasks show no old numbers, “today” and “yesterday” stay correct past midnight |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Screen readers now also name buttons that only show an icon |

</details>

## 3.0.1

- Two-way sync: with “keep both”, both versions survive even an interrupted run, and growing files such as logs no longer cause a false conflict
- Cleanup frees space even on a nearly full target and no longer gets stuck on damaged store files
- Short NAS or USB dropouts no longer abort checks and restores, and the window no longer freezes when the NAS is off
- “Everything is backed up” and the success rate are now also right for new tasks and runs without changes

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-40.svg" alt="40 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: if a folder pair is changed or removed before the first run after the update, deleted files do not return and new ones are not lost |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: if the task is changed during a run, no outdated state is left behind |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: a damaged saved state no longer makes the run fail, the folders are merged instead |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way, conflict “keep both”: if copying fails, both versions are kept; a deleted conflict file does not return |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: files that grow while being copied (such as logs) no longer cause a false conflict |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A foreign file with a huge number in the version folder no longer makes the run fail |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Brief NAS or USB dropout while reading: Gimbo reopens the file and reads again instead of aborting a restore or check |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If a store file cannot be opened, the check reports it and continues with the rest |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Clean-up on a NAS: if a reply gets lost, the index no longer points to data already deleted |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the drive is unplugged during a check, it stops with a clear message instead of reporting every block |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A damaged start of a data file no longer blocks the cleanup for good |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A short dropout of the NAS during a check no longer reports intact data as missing |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Large first backups to a NAS no longer get slower and slower |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the target drops out only during the check after a backup, the saved backup no longer counts as failed but as done with a notice |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Cleanup works again even if an index file and a data block are damaged at the same time |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | On a nearly full target, cleanup frees space step by step instead of failing every time |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | “Open older versions” says when the drive is missing instead of “no older versions” |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | VHDX export: leftovers of an interrupted attempt no longer cause “Not enough space” |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Restore says “not reachable” when the NAS is off instead of “no backup yet” |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | An encrypted task does not open unencrypted backups at its target |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A Windows installation that was not running during the backup also boots after being written back |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The list of backups and the VHDX name show local time |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If the restored disk holds a second Windows, Gimbo points it out |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The window no longer freezes while creating the rescue stick or boot entry, even when the NAS is off |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue stick: drives with folder backups without a task or with a separate version folder are recognized and not erased |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “Afterwards: exit” waits for a running VHDX export instead of asking in the middle of it |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “Afterwards: shut down” also works when a real-time run finishes last |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | A task that was turned off no longer starts from the queue; stopping it there counts as cancelled |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Two Windows accounts with the same tasks no longer delete each other’s schedules |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “Afterwards: exit Gimbo Backup” reports the correct result of --run to scripts and the Task Scheduler |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Task editor: a stick plugged in after opening it is recognised, and another one with the same letter is never written to |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Saving the settings also works after an interrupted attempt with the same name |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Old license texts no longer stay behind after updates or uninstalling |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | “Target not reachable” only appears when the target is really missing; after plugging in or changing the target the numbers are right at once |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | “Browse” opens after at most 2 seconds even when the NAS is off, the window no longer hangs |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | “Everything is backed up” only appears once every enabled task has run successfully |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Runs without changes count as success in the ring and the success rate |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Wrong labels corrected, last German-only messages translated |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Closing the task editor while “Browse” is still waiting no longer opens a folder dialog |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | Clearer texts for shutdown, older versions on the NAS and the space needed by the boot entry |

</details>

## 3.0.0

- More reliable on shaky connections: a block read wrong once is read a second time during verify, restore and clean-up before it counts as damaged
- Verify names the affected restore points, and the next backup stores missing or truncated pack files again by itself
- More protection: disks with backups, offline disks and the disk Gimbo Backup runs from are never erased for the rescue stick; restore recognises the backup it reads from behind a share of this PC too
- Folder sync: hard disks with a read head are written more gently, chains of folder pairs pass new files on in the same run, real-time sync reports failures

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-83.svg" alt="83 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Mirroring to a cloned disk no longer counts as the same folder |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | A pair with an error no longer prevents the safety brake question for the other pairs |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Compare by content: an online-only target file is compared by time instead of counting as equal |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The own PC's drive share (\\localhost\D$) counts as the same folder when checking for overlaps |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The low-space warning checks the target folder itself, including mount folders and shares |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a drive disappears during a sync, the run fails and planned deletions are not counted as done |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Old versions are still cleaned up after versioning was switched off |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Real-time: failures and warnings are now reported, retries replace the notification |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | When a pair reads the target of an earlier pair, its new files are passed on in the same run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Hard disks with a read head are detected and written with fewer threads |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Chains of folder pairs pick up new files in the same run, also in reverse and on the first run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Chains with a custom version folder name stay valid, old versions do not move on to the next target |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a later pair writes into the source of an earlier one, the earlier one runs again in the same run |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Real-time sync searches the version folder at most hourly when no new versions were added |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Chains leave out version folders of other pairs with a custom name, also deeper inside source or target |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If a later pair creates the source of an earlier one, the run no longer reports an error |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | Two-way: removing a pair from a task no longer makes the other pairs bring back deleted files |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If a pack file is missing or truncated, verify removes its blocks from the index; the next backup stores them again instead of silently being incomplete |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A briefly unreachable index folder on the NAS no longer causes hours of rebuilding or data stored twice |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | After an error, verify finds the affected versions much faster |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | For a truncated pack, verify removes every block past its end from the index |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A cancelled index rebuild no longer blocks cleanup for a week |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A brief dropout no longer counts as "nobody is reading" or permanently as "pack missing" |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Verify names the backups a damage affects |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A successful run only removes its own markers of aborted runs, not another PC's |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | The key no longer stays cached in background threads after closing |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Index rebuild: if a pack's size briefly cannot be read, its entries are kept |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Clean-up: a network error no longer leaves an old index file whose packs are then gone |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | An index file that briefly could not be read is read again later instead of missing until closing |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the reply to a rename is lost (NAS), the same backup is not written twice |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Clean-up: if a marker of aborted runs cannot be read, their packs stay |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | An entry header read wrong once is no longer discarded right away when rebuilding the index |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | When cleaning up, repacked data is read back before the old data is deleted |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Verify no longer reports damage when part of a block list was read wrong only once |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | A permanently unreadable index file no longer makes the full verify take twice as long |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Rebuilding the index drops a block only if it is also wrong on the second read |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Restoring and browsing no longer freeze the window while preparing |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | If a restore fails while writing, the message says the target is only partly written |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A backup cannot be deleted while its task runs, and the list reloads after an error too |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Restoring large disks needs much less memory |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The pre-check runs in the background, the window no longer freezes |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A backup store on an admin share of this PC (\\localhost\E$) now protects its disk during restore |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Partition: if preparation fails, the message says the target was partly written |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A backup store on a share of this PC (name, own IP) is protected when restoring |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The window no longer hangs on a sleeping network store |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Boot repair in running Windows no longer runs a program from the restored image |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | Shares of this PC are recognised even with PC names over 15 characters |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A block read wrong once no longer aborts the restore, it is read a second time |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | A VHDX export is first written under a temporary name; exit, restart and update ask first, automatic updates and “afterwards” actions wait |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The target dialog recognises the backup disk under a new drive letter too |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue stick: targets and sources of all accounts' tasks are never erased, an unreadable task list is named and blocks the stick |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue stick: backups on the stick are found at any folder depth before it is erased |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The disk Gimbo Backup runs from is never erased as a rescue stick |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Targets on a stick in a mount folder or behind a share of this PC are protected |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | An unreadable folder on the stick prevents erasing it |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue page no longer waits for the stick search, a new search cancels the old one |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | An offline disk (such as a clone) is never erased as a rescue stick |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | A damaged folder on the stick prevents erasing it |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The confirmation before creating always names the stick as it is now |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue stick is not built while the boot entry is being changed |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Rescue stick: a folder with a read error counts as not checkable, a backup below it is not erased |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | The rescue tool follows no planted junction in running Windows either |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | If the boot menu timeout cannot be restored, the log says how to do it by hand |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | While a backup is being deleted, a scheduled run of the same task waits instead of failing |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time reports the same problem once instead of on every run |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Real-time two-way: a change to a file just synced triggers a follow-up run |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | Manual runs do not start while restoring or deleting a backup, and say why |
| <picture><img src="https://img.shields.io/badge/Automation-F59E0B?style=flat-square" alt="Automation"></picture> | “Target connected” catches up on a run that was due while a backup was being deleted |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Settings taken over from the old folder bring no phone address, report folder or ignored errors; update check, stale-backup warning and notifications start fresh |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Encrypted tasks can be created again: the entered password now reaches the editor |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | An invalid number in the task editor is reported instead of being silently replaced by the old value |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | An invalid field hidden by an option no longer blocks the editor; on another step it jumps there |
| <picture><img src="https://img.shields.io/badge/Settings-8B5CF6?style=flat-square" alt="Settings"></picture> | Unticking “Save password” with an empty field: scheduled runs keep the password until exit |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | A signed package only counts with exactly the name of its version |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | A newer release without a signature no longer hides the last signed one |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | A sleeping network or DVD drive no longer delays opening the task editor |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | A task that starts while the delete prompt is open is no longer deleted mid-run |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | The log says that restore points are not in the image |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | "Resumes on mains power" only shows when Gimbo paused the backup itself |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | "Back up all now" during a restore shows only one message |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | A report closed while loading no longer opens in the browser |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | A report window closed while loading no longer keeps later reports out of the window |
| <picture><img src="https://img.shields.io/badge/Small_things-64748B?style=flat-square" alt="Small things"></picture> | With an unreachable target, image tasks show “target not reachable” instead of “0 restore points” |

</details>

## 2.8.1

- The portable ZIP now contains only the program file, which places the DLLs it needs next to itself
- More protection for backups: no rescue stick on dynamic disks, cleanup waits after network errors

<details>
<summary><picture><img align="absmiddle" src="https://cdn.jsdelivr.net/gh/Hiarni/Gimbo-Backup@main/docs/badges/fix-en-9.svg" alt="9 bug fixes – Show list"></picture></summary>

<br>

| Area | What is better now |
|:--|:--|
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | Dynamic disks and storage pool members are never erased as a rescue stick |
| <picture><img src="https://img.shields.io/badge/Rescue-EC4899?style=flat-square" alt="Rescue"></picture> | When cleaning up rescue folders Gimbo only enters folders that only administrators can change; foreign folders are moved aside instead of deleted |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | If the reader marks cannot be listed (for example after a network error), cleanup waits instead of deleting data a running restore needs |
| <picture><img src="https://img.shields.io/badge/Backup_store-14B8A6?style=flat-square" alt="Backup store"></picture> | Verifying on targets with large sectors is no longer many times slower |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | If the target is a local link to a network share, every file there is flushed to disk again |
| <picture><img src="https://img.shields.io/badge/Folder_sync-3B82F6?style=flat-square" alt="Folder sync"></picture> | The old version briefly set aside while replacing no longer clashes with a neighbouring file “X.alt” |
| <picture><img src="https://img.shields.io/badge/Restore-EF4444?style=flat-square" alt="Restore"></picture> | The disk list before restoring loads without freezing the window |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | Setup also detects and closes a running app without its key file |
| <picture><img src="https://img.shields.io/badge/Updates-3B82F6?style=flat-square" alt="Updates"></picture> | After an update the program replaces outdated helper files (DLLs) instead of starting with them |

</details>

## 2.8.0

- Folder sync: many small files are copied faster
- More protection against programs without admin rights: no more planted lock, warnings about unprotected before and after commands
- Changed behaviour: commands with scripts in folders any account can change (e.g. `C:\Scripts`, user folder), `powershell` without `-NoProfile` when a profile exists and `cmd` with AutoRun no longer run automatically with full rights; if the before command is affected, the run does not start. Runs started by hand only warn
- Backup store: cleanup and verification are much faster with many snapshots; “verify only new” no longer leaves gaps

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

- What's new in a found update uses the same text colour as the changelog

## 2.7.2

- Reports open again (the report window stayed empty since 1.1.17)

## 2.7.1

- New app icon without the small G, matching the Gimbo family
- What's new in a found update now really shows below the version line

## 2.7.0

- Changelog in the app under *Settings › Updates and about*, readable offline
- A found update shows what is new below the version line before you install it

## 2.6.0

- Updates are signed: the app only installs updates with a valid signature from the Gimbo key
- The update to this version itself still runs without the signature check

## 2.5.0

- Major security update: planted folder links can no longer make Gimbo read, write or delete other people's files
- Changed behaviour: links on the way to source or target only count if an administrator or Windows created them
- Automation: NAS and network drives may hang briefly, BitLocker sticks start their task once unlocked
- Installing via winget is gone, updates still come straight from the app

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

- Security: DLLs sit in the program folder, settings and logs in the protected folder `C:\ProgramData\GimboBackup`
- Schedules with “Not on battery” are caught up once the laptop is plugged in again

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

- Every Windows account has its own task list again
- The rescue stick never takes the disk with the Windows boot partition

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

- Safer: the task list lives in a folder only administrators can change
- Exported settings no longer contain saved passwords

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

- Safer: backups of other PCs are never thinned out automatically, commands before and after a task no longer hang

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

- Better protection against data loss: whole drives as folders are saved correctly, two tasks never write into the same folders
- Settings files can only be edited by hand with administrator rights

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

- Chained backups work again: a mirror can be backed up further again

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

- Better protection against data loss: nested folder pairs are refused, every copy is safely on disk before it replaces the old one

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

- Back up settings: all settings and tasks can be saved to a ZIP and restored

## 1.1.7

- Reports now live under `%APPDATA%\GimboBackup\reports` instead of *Documents* and move over by themselves

## 1.1.6

- Reports open in their own window with search, zoom, printing and PDF, can be turned off

## 1.1.5

- An automatically paused run can be resumed by hand and then runs to the end
- Rescue stick: the check compares block by block and shows where the stick stops storing correctly

## 1.1.4

- In a maximized window all pages sit in a centered column

## 1.1.3

- Rescue for several PCs: each backup shows its PC name and the date of its latest restore point

## 1.1.2

- Folder sync: Windows app aliases are skipped instead of being reported as errors

## 1.1.1

- Calmer, consistent look: colour only where it means something

## 1.1.0

- The run panel shows which file is being copied, replaced or deleted and what is left
- Report after every run with all changes, plus the new *Reports* page
- Exceptions: files in use, access denied and similar cases need not count as errors
- Light theme easier to read

## 1.0.5

- New app icon, easy to tell apart in the taskbar and notification area

## 1.0.4

- Installer as the main download with a Start menu entry and clean uninstall, the ZIP is still available
- Sturdier backup store: one damaged restore point no longer makes the others unusable
- Restore: for restore points with several disks you can choose the disk
- Rescue stick: a USB drive holding backups is never offered or erased as a stick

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

- Update fixed: since 1.0.1 it stopped after downloading

## 1.0.2

- Safer restores: the target disk is identified reliably, the boot disk is protected; single partitions such as D: now work
- Rescue stick: the list also shows USB sticks that report as a fixed disk and refreshes by itself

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

- Calmer settings like in the other Gimbo programs, explanations in the tooltip
- Button to reset the window size under *Settings › Startup and window*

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
- Image of the running Windows: only new data is stored, compressed and optionally encrypted, with retention and verification
- Mirror, update or two-way folders, with versions folder and safety brake
- Restore and rescue: browse or write back a snapshot, the rescue stick brings Windows back even if it no longer starts
- Schedule, real time, idle and “as soon as the target is connected”, notifications also to your phone
