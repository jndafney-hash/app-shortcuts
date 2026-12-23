# App Shortcuts Editor

Makes tiles for [Winhanced](https://www.winhanced.com) (and the Start menu) out of anything: scripts,
folders, programs, Store apps and links. You choose the name, the icon and whether it runs as administrator.

Each shortcut becomes a small real `.exe` with your name and icon built into it, plus a Start menu entry,
so launchers see it as an ordinary installed app.

## Install

1. On the handheld, download this repository (**Code > Download ZIP**) and extract it.
2. Double-click `Install.cmd`. If Windows warns about it, choose **More info > Run anyway**.
   It builds the editor with the compiler that comes with Windows; nothing is downloaded.
3. In Winhanced, open **Settings > Libraries > Apps > Scan apps** and tick **App Shortcuts Editor**.

## Use

- **New shortcut**: pick a file, script, folder or installed app, then set the name and icon. **Quick add** has File Explorer and a few others.
- **Test** opens it just as a launcher would.
- Then run **Scan apps** in Winhanced again and tick the new shortcut.

If a shortcut isn't in the scan, add its `.exe` by hand in Winhanced's **Other** library. They are in
`C:\Users\<you>\AppShortcuts\Apps`. After changing a name or icon, remove the old Winhanced entry and scan again.

### Run as

| Choice | What happens |
| --- | --- |
| Normal | Like a double-click |
| Administrator, no prompt | Windows asks once, when you save. Uses a scheduled task that only administrators can change |
| Administrator, ask every time | The usual Yes/No prompt |

With "no prompt", any program that can edit your *script file* can get admin rights through it. Use it for
scripts you trust. Folders, Store apps and links can't run as administrator; that is a Windows limit.

### If a shortcut is blocked

The `.exe` files are made on your device and are not signed. Smart App Control, if it is on, may block them,
and an antivirus may ask about them.

## Updates

The editor checks this repository each time it opens and shows an **Update to ...** button when there is a newer
version. It downloads and rebuilds itself, then restarts. Your shortcuts are kept.

To publish an update, merge the change into `main` and raise the number in `VERSION`.

## Uninstall

Delete your shortcuts in the editor (this also removes their admin tasks), then delete
`C:\Users\<you>\AppShortcuts` and the **App Shortcuts** folder in the Start menu.
