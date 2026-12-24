<img src="icon.png" width="96" alt="">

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

It is full screen and works with a controller, touch, or a keyboard and mouse. The bar at the bottom shows what the
buttons do; you can also tap it.

| Controller | Does |
| --- | --- |
| D-pad or left stick | Move |
| A / B | Select / back |
| X, Y, Menu | What the bar at the bottom says |
| LB / RB | Scroll faster; move the cursor while typing |

- **From GitHub** lists the Windows apps in the public repositories of a GitHub account. Check the ones you want and choose
  **Download**: each gets a shortcut. No sign-in needed. It takes `.exe` and `.zip` files from each repository's newest release
  that has one; installers are left out. A card on the home page and an arrow on its tile tell you when
  one of them has a newer version. Select the tile and choose **Update**, or **Check for a new version** to look now. Downloads are kept in `C:\Users\<you>\AppShortcuts\GitHub`.
- **Fix it** (select a shortcut) checks why it doesn't open: something moved, needs administrator, waits for an answer in a hidden
  window, was blocked, and more. It says what it will change before it does. **More > Check all shortcuts** looks at all of them.
- **Last run** shows whether a script finished or failed. For hidden scripts it also shows what the script said, except for
  "Administrator" ones. A tile with **!** needs a look.
- **New shortcut > Website** opens a site full screen without browser bars, with the sign-ins you already have.
  It uses your default browser if that is Edge, Chrome, Brave or Vivaldi; **More > Website browser** changes it.
- **More > Theme** has eight sets of colors, including light, true black and high contrast.
- **Pin**, **Move** and **Group** keep the home page tidy.
- **More > Back up** puts shortcuts, icons and scripts in one file; **Restore** adds them again, also on another device.
- **More > Winhanced** can make a report of how Winhanced stores its apps, with names of files and fields only.
- **Find something to open** (in New shortcut) lists what is on the device: apps, programs, scripts, shortcuts and more.
  **Y** searches by name or type, **X** picks a type and explains each one. Hidden files, the Windows folder, and the
  pictures and documents that belong to installed games and programs are left out.
- Press anything in a list to see what it is and copy its path before you use it.
- **New shortcut**: pick an installed app, script, folder, or a ready-made one such as File Explorer, then set the name and icon and choose **Save**.
- Select a shortcut to see what it opens, copy its path, **open**, **edit** or **delete** it.
- Scripts run with their window hidden. If a script asks you something, set **Script window** to **Show while running**.
- **F11** switches between full screen and a window.
- Then run **Scan apps** in Winhanced again and tick the new shortcut.

If a shortcut isn't in the scan, add its `.exe` by hand in Winhanced's **Other** library. They are in
`C:\Users\<you>\AppShortcuts\Apps`. After changing a name or icon, remove the old Winhanced entry and scan again.

### Run as

| Choice | What happens |
| --- | --- |
| Normal | Like a double-click |
| Administrator, no prompt | Windows asks once, when you save. Uses a scheduled task that only administrators can change |
| Administrator, ask every time | The usual Yes/No prompt |

Windows shows its admin prompt on its own secure screen, which this app can't control. If your controller
doesn't work there, tap **Yes**.

With "no prompt", any program that can edit your *script file* can get admin rights through it. Use it for
scripts you trust. Folders, Store apps and links can't run as administrator; that is a Windows limit.

### If a shortcut is blocked

The `.exe` files are made on your device and are not signed. Smart App Control, if it is on, may block them,
and an antivirus may ask about them.

## Updates

The editor checks this repository when it opens. If there is a newer version, a card at the top says what's new:
select it and it downloads, rebuilds itself and restarts. Your shortcuts are kept. **Check for updates**
looks right away.

To publish an update, add what's new to `CHANGES.txt`, add test cases to `.calm/testrun.json` (see `CLAUDE.md`), raise the number in `VERSION`, and merge into `main`. Once the tests
pass there, GitHub also publishes it under **Releases**.

## Uninstall

Delete your shortcuts in the editor (this also removes their admin tasks), then delete
`C:\Users\<you>\AppShortcuts` and the **App Shortcuts** folder in the Start menu.
