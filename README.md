# App Shortcuts Editor

Makes tiles for [Winhanced](https://www.winhanced.com) (and the Start menu) out of anything: scripts,
folders, programs, Store apps and links. You choose the name, the icon and whether it runs as administrator.

Each shortcut becomes a small real `.exe` with your name and icon built into it, plus a Start menu entry,
so launchers see it as an ordinary installed app.

## Install

1. On the handheld, download `AppShortcuts.zip` from the newest [release](https://github.com/jndafney-hash/app-shortcuts/releases/latest) and extract it.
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

The editor checks this repository when it opens. If there is a newer version, a card at the top says what's new:
choose **Update now** and it downloads, rebuilds itself and restarts. Your shortcuts are kept. **Check for updates**
looks right away.

To publish an update, add what's new to `CHANGES.txt`, raise the number in `VERSION`, and merge into `main`. Once the tests
pass there, GitHub also publishes it under **Releases**.

## Uninstall

Delete your shortcuts in the editor (this also removes their admin tasks), then delete
`C:\Users\<you>\AppShortcuts` and the **App Shortcuts** folder in the Start menu.
