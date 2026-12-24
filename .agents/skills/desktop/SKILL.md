---
name: desktop
description: Build, verify, or install the Tray Control for Servers Windows desktop app from Linux through the shared disposable Windows build bridge. Use for local desktop development, not releases or Store publishing.
---

# Windows desktop development

Goal: the requested build, compile check or install, run through the shared bridge with evidence of the result.

1. Read the [shared Windows build tools](https://github.com/Dynamic-Solutions-Canada/windows-build-tools) guide for how the bridge stages, signs and installs, and the Commands section of [AGENTS.md](../../../AGENTS.md) for what each command proves here.
2. Make sure the submodules are present (`git submodule update --init`); a build without them fails in ways that look like code errors.
3. Pick the root npm command that matches the request: `verify:desktop` to compile, `package:desktop:dev` for a signed dev package, `package:desktop` for an unsigned Store package, `install:desktop` to build, install the dev-identity package and launch. "Rebuild and try it" means that command: first stop the running Store copy (its processes only, never uninstall it); when the test ends, remove the dev package (`Get-AppxPackage TechnicallyReal.TrayControlForServers | Remove-AppxPackage`), confirm only the Store copy remains, and start it again if it was running. Until then, say in every report that the dev copy is still installed. `install:desktop -- --store-identity` (over the Store copy) only when Ryan asks for an update-over-Store test: the Store never updates that package again, so return to the Store build afterwards (docs/development.md says how without losing settings). Add `-- --skip-build` to `install:desktop` only when asked to reinstall the last package.
4. Let the bridge own staging, dev version allocation, shared signing, in-place update, launch and cleanup. Do not recreate these steps by hand or edit tracked versions for a dev build. Never uninstall or change the publisher to work around an error, and report build errors without suppressing warnings.

Report: the resulting version and the runtime evidence available. A compile or install dry run does not show the app works. If an install was requested, verify the installed version and the running package where possible.
