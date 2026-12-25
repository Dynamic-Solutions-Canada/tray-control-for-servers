# Linux core harness

Runs the Linux app's core (`linux/core/`) as the interface runs it, as a program of its own, and speaks to it in the same JSON lines. Its home folder is a temporary one, and `ssh` is replaced by a small script that runs the server's side in a local shell, so no server is contacted.

Covers: what the core says at the start, and in which language; adding, reading, editing, moving, removing and deleting servers; the reason shown for one that can't be reached; settings (private file, Reset, an unreadable file); requests that make no sense; ending with the interface; and Linux's own wording (every language, same placeholders, nothing that speaks of Windows).

Does not prove: the interface, which has its own tests in `linux/tests/unit/`; the real `ssh`; or a trimmed release build, which `linux/packaging/check-systems.sh` starts.

Run with `npm test`, or alone with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Core.Tests`.
