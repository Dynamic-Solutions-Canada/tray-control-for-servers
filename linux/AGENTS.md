# Linux app: Agent Instructions

The Linux version of Tray Control for Servers: one AppImage with two programs. The **interface** (Python, PySide6 Qt Widgets) starts the **core** (this repo's C# code, compiled for Linux) and talks to it over its input and output, one JSON message per line. Behaviour rules are the root `AGENTS.md`'s, because the core is the same code. What users get, limits, data and releases: [docs/linux.md](../docs/linux.md).

## Architecture

| Area | Files |
|---|---|
| What the core takes from the Windows app and the kit, unchanged | `core/Core.Shared.props` |
| The core: loop, starting `ssh`, settings, requests; messages; what each view is sent | `core/Host/*`, `core/Protocol/*`, `core/Views/*` |
| Wording that differs from Windows | `core/Catalogs/*.json`, `core/Kit/UiText.cs` |
| What any Linux app needs: tray, popup placement, terminal, updates, start at login | `kit/`, see [its README](kit/README.md) |
| App start, tray, and what connects the windows | `tray_control/app.py` |
| Connection to the core, wording | `tray_control/core.py`, `texts.py` |
| Popup, window, pages | `tray_control/popup.py`, `window.py`, `pages/` |
| Server list in four layouts, graphs, stacks, dialogs, colours and controls | `tray_control/server_list.py`, `graphs.py`, `stacks.py`, `dialogs.py`, `style.py`, `widgets.py` |
| "Our other apps" page; its catalogue is the promo submodule's, packaged by `packaging/stage.py` | `tray_control/pages/apps.py`, `kit/linux_app_kit/promo*.py` |
| AppImage | `packaging/` |
| Unit tests; pictures of every window without a desktop | `tests/unit/`, `tests/preview/` |

The core's own tests are in `../tests/TrayControlForServers.Core.Tests/`.

## Conventions and gotchas

- **Logic goes in the shared C#, never in Python.** The interface shows what it is sent: finished texts, and numbers only for drawing. Anything it would have to work out belongs in `Services/Presentation/`, where Windows uses it too.
- **Every message is a whole view,** not a change to one, so the interface never has to put a state together. A new field goes in `core/Protocol/Messages.cs`, whose comments are the protocol's reference.
- **`kit/` never names or imports this app.** It is to become a repo of its own when a second app uses it.
- **All wording comes from the core,** in the user's language. Text that only Linux has gets a `linux.` key in `core/Catalogs/`, in all seven; a Windows or kit text that says something wrong on Linux is overridden there under its own key. The core's tests check both.
- **Every screen follows the Windows app's:** the same layout, order, sizes and wording, with solid surfaces. Compare with its XAML or a screenshot before adding or changing one, and list a deliberate difference in [docs/linux.md](../docs/linux.md#how-it-compares-with-windows).
- **No outlines on surfaces.** A card or button uses `style.edge`, which only shows in the light theme; `style.line` is for lines between rows and around what floats.
- **Enter never confirms what can't be undone:** `dialogs.confirm` makes Cancel the default, as on Windows.
- **Align a control of a fixed width** when it shares a column with wrapping text. Otherwise Qt works out the text's height for that narrow width, and cuts it off.
- **Never use Qt's application display name:** Qt adds it to every window title, and the KWin helper reads the popup's title.
- **Never pass the app's environment to another program;** use the kit's `child_environment()`.
- **One painter per widget.** A `paintEvent` that calls another one's while its own painter is open crashes Qt.
- **The demo core** (`npm run preview:linux`, `-p:Demo=true`) has pretend servers, from the file named in `TRAY_CONTROL_DEMO`. It is never packaged.
- Style is `pyproject.toml`'s; `npm run format:linux` applies it.

## Checking a change

`npm run verify:linux`, then `npm run preview:linux -- light de-DE` (theme and language) and look at the pictures in `.artifacts/evidence/linux-preview/`. Anything about the tray, the popup's place, terminals, start at login or updates needs a real desktop: the `linux` test VM of windows-build-tools, on both KDE and GNOME.
