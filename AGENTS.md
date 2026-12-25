# Tray Control for Servers: Agent Instructions

Tray Control for Servers is a resident WinUI 3 tray app for people who look after Linux servers: it shows each server's CPU, memory, disk and network use, how full its storage is and its Docker containers over plain SSH, opens a terminal on it, and edits the user's SSH config. It ships as an MSIX (`TrayControlForServersMSIX/`) built from Linux through the shared Windows build bridge. It began as a copy of Tray Control for WSL, which stays a separate product. The tray, flyout, settings-file, startup and theme plumbing come from the shared WinUI App Kit submodule at `external/winui-app-kit`, and the "Our other apps" page from the apps-promo submodule at `external/promo`. The Linux version is in `linux/`: this repo's portable C# as a separate program, with a Qt interface of its own. It has [its own AGENTS.md](linux/AGENTS.md).

## Standards

This repo follows the shared standards at https://github.com/Dynamic-Solutions-Canada/app-standards. Read the index for this stack, https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/stacks/windows.md (for `linux/`, [linux.md](https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/stacks/linux.md)), then the topic file for the area you are changing. Where this file differs from the standards, this file wins and says why.

## Architecture

| Area | Files |
|---|---|
| Host (the kit's `HostWindow`, started by `AppBootstrap`; owns tray + service) | `App.xaml.cs`, `MainWindow.xaml(.cs)` |
| Tray flyout | `Windows/ServersFlyout.xaml(.cs)` |
| Tray icon artwork (idle / online / attention) | `Classes/TrayIconRenderer.cs` |
| Full window (Overview, server pages, Settings) and the entry points for adding, editing and removing | `DetailsWindow.xaml(.cs)`, `Pages/*`; live pages derive from `Pages/LivePage.cs` |
| About (the kit's page); the repo and privacy URL, named once | `Classes/AboutContent.cs` |
| A server and its state; what the settings keep about it | `Models/Server.cs`, `Models/AddedServer.cs` |
| Shared server UI: list, row and figures in the three layouts, tile placement, Terminal button; labels, badge and number formats | `Controls/ServerList.cs`, `ServerRow.cs`, `ServerFigures.cs`, `TilePanel.cs`, `RowIconButton.cs`, `TerminalButton.cs`, `ServerMenuButton.cs`, `ServerVisuals.cs` |
| Dragging a list's items into another order | `Controls/ReorderDrag.cs` |
| Pictures of a figure: line graph, bars, gauge, and their shared colours | `Controls/HistoryGraph.cs`, `HistoryBars.cs`, `CapacityBar.cs`, `LevelColours.cs` |
| A figure with a large graph, on a server's page | `Controls/UsageCard.xaml(.cs)` |
| Add, Edit and Delete dialogs: picking from the SSH config, and the fields | `Controls/ServerEditor.cs`, `Controls/ServerPicker.cs`, `Controls/ServerForm.xaml(.cs)`; the dialog they and the update dialog use: `Controls/FormDialog.cs` |
| Choosing the layout, on the popup and Overview | `Controls/LayoutPicker.xaml(.cs)` |
| The server list, file watching | `Services/ServerMonitorService.cs` |
| One server's connection: connect, read, retry or wait | `Services/ServerConnection.cs` |
| How often readings are taken | `Services/ReadingPace.cs` |
| Reading this PC: when, and Windows' own counters | `Services/ThisPc/ThisPcReader.cs`, `WindowsMachine.cs` |
| Low priority for ssh and for the app in the tray | `Classes/BackgroundPriority.cs` |
| Talking to `ssh.exe`: process and pipes, options and terminals, the request and answer lines, why it failed | `Services/Ssh/SshProcess.cs`, `SshLauncher.cs`, `ProbeClient.cs`, `ConnectionFailure.cs` |
| Pretend servers for Store captures (dev-signed builds only) | `Services/Ssh/DemoSsh.cs` |
| The script that runs on a server, and turning its answers into figures | `Services/Metrics/*` |
| Docker: what is asked, which containers have a problem, which images have an update, and when | `Services/Docker/*` |
| Docker: what the user can have done, the scripts that do it, and following their progress | `Services/Docker/DockerAction.cs`, `DockerActionScript.cs`, `DockerOperation.cs` |
| Docker: the user's stack folders and the stacks found in them | `Services/Docker/StackFolders.cs`, `FoundStack.cs` |
| Docker in the interface: wording, the stacks on a server's page | `Controls/DockerVisuals.cs`, `DockerStacks.cs` |
| Search, filter and order of the stacks: the rules, the bar | `Services/Docker/StackFilter.cs`, `StackSort.cs`, `Controls/StackFilterBar.xaml(.cs)` |
| Start, stop, restart, recreate, up, down and remove: the menus and the question first, the progress | `Controls/DockerActions.cs`, `DockerOperationView.cs` |
| Picking which containers to update | `Controls/UpdateDialog.cs` |
| The three-dot button and its menu items | `Controls/RowMenu.cs` |
| Storage and disks: what is asked, how the answer is read, when a partition is nearly full, and when it is looked at | `Services/Storage/*` |
| What needs the user, in the lists: the note under a name, and the popup's "Needs attention" list | `Controls/AttentionVisuals.cs`, `AttentionList.cs` |
| Every partition and every disk, on a server's page; the grid both are in | `Controls/StorageList.cs`, `DiskList.cs`, `LineGrid.cs` |
| Reading and editing the SSH config | `Services/Config/*` |
| Settings (the kit's versioned store, with Reset) | `ViewModels/UserSettings.cs`, `Classes/SettingsManager.cs`, `Classes/SettingsMigrations.cs` |
| Interface text (7 languages) | `Localization/Catalogs/*.json`, `Classes/AppLanguages.cs` |
| What both interfaces show: texts, figures, the overall status, what needs attention | `Services/Presentation/*` |
| "Our other apps" page | `external/promo` submodule, imported in the csproj |

`Models/`, `Services/` (except `SshProcess`, `SshLauncher`, `DemoSsh` and `WindowsMachine`) and `Classes/SettingsMigrations.cs` stay free of Windows APIs, so the harnesses in `tests/` run them on Linux and the Linux app's core is built from them. A change there changes both apps.

## Behaviour

- **The list holds only servers the user added,** one at a time: picked from their SSH config (`%UserProfile%\.ssh\config` and the files it includes, re-read when it changes) or entered new, which writes them there. It starts empty. What the SSH config lists and the user hasn't added appears only in the Add dialog. Names with wildcards and `Match` sections are rules, not servers.
- **Every server in the list is connected to, and no other.** Remove from list disconnects it and leaves the SSH config alone; Delete from SSH config, on the server's page, asks first and does both. Reset settings empties the list.
- **This PC** (`Server.IsThisPc`) stands above the servers, on by default; its menu, its page and Settings hide it, and Settings brings it back. It is read from Windows directly, at the servers' pace, and not at all while hidden. It has no SSH entry, can't be moved, and plays no part in the tray dot or the status line. Its Terminal button opens an ordinary terminal. Wi-Fi has no known speed here either.
- **Display names** are the app's own and optional. The SSH name (`Server.Alias`) stays the identity everywhere and is what `ssh` is given; `Server.Name` is what the user sees. A server whose entry is read-only can still have one.
- **Readings** (CPU, memory, disk, network) are taken every second while the flyout is open or the window is visible, and every 10 seconds otherwise, so a window opens with its graphs filled in. A reading is an average since the one before, so the background part of a graph has ten-second steps. The last minute is kept, in memory only.
- **Priority:** the app's `ssh.exe` processes always run below normal priority and in Windows' efficiency mode, so games and other work go first; so does the app itself while no window of it shows. Terminals the user opens are ordinary programs. Not the lowest priority: a starved connection would look lost.
- **Tray icon:** green when every server is online, amber when one needs attention, no dot when the list is empty or the first answers aren't in. No notifications.
- **An unreachable or lost server is tried again** after 2, 5, 15, 30, then every 60 seconds, and at once when a window opens. A silent connection counts as lost after about 15 seconds.
- **What needs the user waits for the user:** a refused sign-in (repeating it could get the PC banned), an unknown or changed server identity, a config error, a missing `ssh.exe`. Retry, an edit to that server, or a change to `known_hosts` tries again.
- **Identity checks are never skipped** (`StrictHostKeyChecking=yes`): an unknown server is confirmed by the user in Terminal, never by the app.
- **A server that isn't Linux** connects but shows "No readings", which is not a warning. Terminal works everywhere.
- **Server order:** dragging a server on Overview, or Move up and Move down in its menu, sets the order everywhere. It is the app's own setting; the SSH config is never rearranged, because order there can decide which options apply. New servers come last.
- **Server layout:** Line graphs (default), Bar graphs, Graph boxes or Tiles, one setting for the popup and Overview, chosen with the buttons at the top of either. All but Tiles show the last minute.
- **Several disks:** a list shows the busiest disk's percentage and all disks' rate, as for one. A server's page names the busiest beside its graph's figure and lists each disk by name (never by activity, so none moves), the first six until the user asks for all. Containers have no disks of their own to list.
- **Limits:** servers don't report a disk's highest speed, so its percentage is how much of the time the busiest disk was working. The network percentage is the fuller direction of the busiest card against its link speed; where a card in use has no known speed (most virtual machines, containers), the server's page asks for it and Edit keeps it (`AddedServer.LinkMegabits`), and until then only the rate shows. A speed the server reports always wins. This PC on Wi-Fi shows only the rate.
- **Containers** are measured from their control group (their own use, against their own limits), because `/proc` there shows the whole host.
- **Docker and storage:** by itself the app only looks; it starts, stops, pulls, recreates or removes something only when the user picks that. Every rule, such as what counts as failing, as an update or as nearly full, is in [.agents/guides/docker-and-storage.md](.agents/guides/docker-and-storage.md): read it before changing either.
- **The editor changes only what the user changed.** Comments, order, line endings and options it doesn't know stay byte for byte; a new server goes above the first wildcard section, because in SSH config the first value wins; a rename follows into other servers' `ProxyJump`. Entries that share a section or come from an included file are read-only. The version before each edit is kept as `config.before-tray-control`.
- **Tray click or double-click** opens the flyout. Double-click deliberately does the same as a click. In the icon's menu, Open opens the flyout and Details the window.

## Conventions and gotchas

- **`ssh.exe` needs overlapped pipes.** Started with ordinary redirected pipes (`System.Diagnostics.Process`), Windows' OpenSSH signs in and then passes no output on. Never replace `SshProcess` with `Process`.
- **The script in `ProbeScript` goes through three parsers** (Windows' command line, the user's login shell, `sh`), so it holds no quotes, backslashes or `!`, uses only what BusyBox has, and starts no process in its loop except `cat`. The readings harness checks the characters and runs it for real.
- **Anything slow on a server is a job** (`ProbeClient.RunJobAsync`): a script sent as input, so it may hold quotes, which runs in the background and sends its lines between the readings' answers. Never put such work in the loop itself.
- The service and `Server` objects are used on the UI thread only. `Changed` means a list or state change, and views rebuild on it; `ReadingChanged` comes every second, and views update their texts in place.
- Never contact a real server from a test. `docs/development.md` has the container servers to test against.
- The kit's [Gotchas](external/winui-app-kit/README.md#gotchas) apply here and are not repeated (among them the `TrayControlForServers.Windows` namespace shadowing). This app's identity values are the constants at the top of `MainWindow.xaml.cs` and never change.
- **Product name:** "Tray Control for Servers" everywhere users look. The package identity, exe, namespace, data folder and mutex `TrayControlForServers`, startup task id and hidden host window title "Tray Control for Servers Host" are permanent once 1.0.0 ships.
- **Package identities:** the Store identity `DynamicSolutionsCA.TrayControlforServers` (with a small "for", as Partner Center assigned it) and the dev identity `TechnicallyReal.TrayControlForServers` (DIST-3) live in the manifest and `windows-build.json`; change them together. The publishers and what `--store-identity` needs are in `docs/development.md`.
- **Every user-visible string goes through the catalogs,** in all seven, never as a `kit.` key; models and services store keys, not text, and language changes apply live without re-navigating. Details in [.agents/guides/localization.md](.agents/guides/localization.md).
- **Packaging and icons:** winui-app-kit's `build/build-msix.ps1`, driven by `windows-build.json`, and devkit's `npm run icons` from the masters in `assets/brand/` (`icon.svg`, `icon-mono.svg`, `icons.json`); the icon output is committed and never edited by hand. Details in `docs/development.md`.

## Commands

Run from Linux with submodules initialised (`git submodule update --init`); setup is in `docs/development.md`.

| Command | Proves | Does not prove |
| --- | --- | --- |
| `npm run verify:desktop` | The app compiles on Windows (Debug), XAML included | That it packages or runs |
| `npm run package:desktop:dev` | A signed dev package builds | That it installs or runs |
| `npm run install:desktop` | The dev-identity package installs and launches (the usual way to test: stop the Store copy first, remove the dev copy and restart the Store copy afterwards) | Behaviour; check it in the running app |
| `npm run install:desktop -- --store-identity` | A build installs over the Store copy (only when an update-over-Store test is asked for; the Store never updates it again, so return to the Store build afterwards) | Behaviour |
| `npm run package:desktop` | An unsigned Store package builds, manifest strings resolved for every language | Signing; that it runs |
| `npm test` | Every harness under `tests/` passes on Linux: the SSH config editor, the script and its figures, the Docker and storage scripts and rules, the connection rules, and the settings file | What needs Windows, `ssh.exe` or the installed app (see each README) |
| `npm run validate` | The Linux gate: format, notices, kit workflow tag, gitignore, icons, l10n, listing, screenshot and hero checks, then `npm test` | A Windows compile; also run `verify:desktop` |
| `npm run format` | Rewrites C# outside `external/` to the kit's style | Behaviour |
| `npm run verify:linux` | The Linux core compiles, and the Linux interface's style and unit tests pass | The tray, terminals or updates on a real desktop |
| `npm run package:linux` | The AppImage builds and starts | The same |

`docs/development.md` describes each check `validate` runs and the commands that rewrite generated files (`format`, `icons`, `hero`, `shots:render`). Before finishing a change, run `npm run validate`, and `npm run verify:desktop` and `npm run verify:linux` for the apps it touches; use the `desktop` skill for builds and installs.

## Release

Use the `release` skill. A `v*` tag creates a GitHub Release with the free Linux AppImage (`build-msix.yml`; the paid Windows app attaches no package) and uploads a Store draft (`store-publish.yml`); submitting the draft is a separate manual run, described in `docs/development.md`. The skill ends by bringing the website's Tray Control for Servers pages (product page, privacy policy, images) in line with the release and deploying them (REL-9, D-133), without waiting to be asked.

## Guidance map

| Guide, doc, or skill | Read or use when | Governs |
| --- | --- | --- |
| [docs/development.md](docs/development.md) | Building, checking, versioning, or changing where the app writes data | Build setup, data locations |
| [docs/linux.md](docs/linux.md) | Anything about the Linux version: desktops, limits, data, packaging, checks | `linux/**` |
| [.agents/guides/ui-conventions.md](.agents/guides/ui-conventions.md) | Any window, page, flyout, row or card | `TrayControlForServers/**/*.xaml(.cs)`, `TrayControlForServers/Controls/**` |
| [.agents/guides/docker-and-storage.md](.agents/guides/docker-and-storage.md) | Anything about containers, image updates, partitions, or the "Needs attention" list | `TrayControlForServers/Services/Docker/**`, `TrayControlForServers/Services/Storage/**` and their controls |
| [.agents/guides/localization.md](.agents/guides/localization.md) | Any user-visible text, a language, or the language setting; what stays English; translation review status | `TrayControlForServers/Localization/**`, `Classes/AppLanguages.cs`, `release-notes/**` |
| [WinUI App Kit README](external/winui-app-kit/README.md) | Using any kit API or shared XAML | `external/winui-app-kit/**` (read only) |
| [Windows build tools README](https://github.com/Dynamic-Solutions-Canada/windows-build-tools) | A Windows build, install or packaging problem | `windows-build.json`, the kit's `scripts/windows-build` |
| [store-assets/microsoft/listings.md](store-assets/microsoft/listings.md), [store-assets/README.md](store-assets/README.md) | Changing Store listing text, anything a listing claim depends on, or the screenshots | `store-assets/**` |
| `desktop` skill | Building, verifying or installing locally | Local Windows builds |
| `release` skill | Cutting a release | `Directory.Build.props`, `release-notes/**`, tags |

## Keeping docs current

| What changed | Update |
| --- | --- |
| A file, service or control added, moved or removed | The Architecture table above |
| A UI pattern, shared style or control | `.agents/guides/ui-conventions.md` |
| An npm command | The Commands table above, `docs/development.md`, the `desktop` skill |
| Where the app writes data, or a new kind of data | The data table in `docs/development.md` |
| When the app connects, reads, retries or waits | Behaviour above, `tests/TrayControlForServers.Connection.Tests/`, the claims in `store-assets/microsoft/listings.md` |
| The script, or how a figure is calculated | `tests/TrayControlForServers.Readings.Tests/`, the usage tooltips in the catalogs |
| What is asked of Docker or done with it, or what counts as failing or an update | `.agents/guides/docker-and-storage.md`, `tests/TrayControlForServers.Docker.Tests/`, the claims in `store-assets/microsoft/listings.md` |
| Which partitions are shown, or when one is nearly full | `.agents/guides/docker-and-storage.md`, `tests/TrayControlForServers.Storage.Tests/`, the claims in `store-assets/microsoft/listings.md` |
| How the SSH config is read or edited | Behaviour above, `tests/TrayControlForServers.Config.Tests/`, the data section of `docs/development.md` |
| A workflow, or what CI runs | The CI section of `docs/development.md` |
| A feature, wording or setting of the Windows app | The Linux interface (`linux/`), or a line in `docs/linux.md` saying why it differs |
| A setting's shape | A step in `Classes/SettingsMigrations.cs` and a scenario in `tests/TrayControlForServers.Settings.Tests/` |
| winui-app-kit pin bumped | The `uses:` tag in both Store workflows; the kit's `.editorconfig` if it changed, then `npm run format` |
| A language or catalog rule, or a native-speaker review | `.agents/guides/localization.md`, the `localization` block in `windows-build.json` |
| A NuGet package added, removed or updated | Nothing for the notices: the packaging script writes them; `npm run notices` (in `validate`) fails if a licence can't be shipped |
| A feature, requirement, language or privacy behaviour users can see | Behaviour above, `README.md`, `store-assets/microsoft/listings.json` and the claims in `listings.md` |
| Release workflow or packaging | The `release` skill and the Releases section of `docs/development.md` |
| A guide or skill moved or removed | The guidance map above and every skill that names it |
