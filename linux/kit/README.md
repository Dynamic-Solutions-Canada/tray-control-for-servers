# Linux app kit

What a native Linux app of the family (Python and Qt Widgets, delivered as an AppImage) needs from the desktop. It started as Little Launcher's tested approach, rewritten without anything about one app, and is meant to move to a repo of its own once a second app uses it. Until then, nothing here may name or import the app around it.

| Module | Does |
| --- | --- |
| `identity.py` | The app's permanent names, its config folder, which desktop is running |
| `files.py` | Files replaced in one step and readable by the user only; a few yes-or-no choices about this computer |
| `log.py` | The one `host.log`, rolled to a single previous file at 1 MiB (LOG-5) |
| `processes.py` | Starting other programs without the AppImage's own environment |
| `terminal.py` | Finding the user's terminal app and running a command in it |
| `registration.py` | The app in the menu, hidden while an AppImage manager has an entry for it, and its entry for starting at sign-in |
| `autostart.py` | Whether to start at sign-in: whoever changed it last decides, the app's switch or the desktop's settings |
| `single_instance.py` | One copy per user; a second start shows the first |
| `tray.py` | The tray icon and its menu (StatusNotifierItem and dbusmenu), with the place of a click |
| `tray_absence.py` | Telling a desktop without a tray from a panel that is only starting |
| `kwin.py`, `kwin/popup.js` | The popup beside the tray icon on KDE Plasma, loaded only while the app runs, unless the user turned it off |
| `updates.py` | Finding, checking and installing a new AppImage; no Qt |
| `update_service.py` | The same in the background: a check 15 seconds after the start and every 6 hours, installing only on request |
| `promo.py` | The catalogue for "Our other apps": reading, checking and fetching it, and which link fits Linux; no Qt |
| `promo_service.py` | The same in the background, with the copy in the package until something newer was fetched |

## Gotchas

- **Gear Lever and AppImageLauncher move and rename the AppImage** and add their own menu entry. Take the file's place from `registration.appimage()`, never from its name.
- **A click on GNOME opens the menu**, not `activated`: its extension only sends that for a double click. The first menu item must do what a click does elsewhere.
- **Plasma gives the place of a click in native pixels** unless the user changed how older apps are scaled; `kwin.py` tells the script which.
- **KWin forgets loaded scripts when it restarts,** so call `PopupHelper.ensure()` before every popup.
- **Never pass the app's environment to another program;** use `child_environment()`.
