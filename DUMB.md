# Desktop Utility for Modifying the BCD (D.U.M.B.)
## Application Overview
[] Should be a modern-looking Windows application that looks at home on Windows 11
[] Should be able to create and modify the Windows BCD
    [] This includes being able to create, from scratch, fully functional BCDs
[] Should be able to format a disk (including USB media, which diskpart doesn't like) with GPT layout & EFI boot partitions formatted as FAT32 to put the BCD onto
[] Should be able to create MBR media, as well
[] Should be able to create media that works for UEFI & legacy boot applications
[] Should be able to see un-mounted FAT32 partitions that may contain BCD information -- if we can do this WITHOUT mounting, great, but mounting is fine as well as long as Windows will play nice (since it will not allow mounting or even creating/formatting an EFI boot partition on a USB drive, which we'll be doing)

## Boot path access (implementation)
- **No drive letters.** View/edit uses direct `\\?\Volume{GUID}\` access when possible (zero crumbs), or mount-to-folder under `%TEMP%\DUMB_ESP\<guid>` (no drive letter). The temp folder is unmounted and deleted after each operation.
- **Minimal crumbs.** Aside from logging, only ephemeral temp mount dirs when direct GUID access fails; they are removed immediately after use.
- **Performance.** Direct GUID access has no mount overhead; mount-to-folder has the same I/O performance as a drive-letter mount, with a small one-time mount/unmount cost per operation.
[] Any BCD being modified must be backed up beforehand

## Interface Overview
[x] Should look like a Windows 11 modern app - no blocky forms, no legacy "gray" scrollbars or buttons
[x] Should support dark and light mdoe right out of the box
[] We can work some of this out after we have a roughed out sketch of how the app will work
[x] For highlight colors, in dark mode I would want a neon green, and a slimy green in light mode

## Otherwise..
Feel free to ask if there's a design decision you are stuck on. 

Little coding buddy things to do:
- Get rid of the buttons along the top. Leave the settings cog
- Refresh button should replace the "Detected BCDs" text label on the form - we do not need to identify that
- To the right of the refresh button should be the "New BCD" button with an icon to represent it, and then "Format Disk" next to it as well
- The backup and restore buttons should appear to the left of whichever entry is highlighted, but should be invisible until an entry is highlighted