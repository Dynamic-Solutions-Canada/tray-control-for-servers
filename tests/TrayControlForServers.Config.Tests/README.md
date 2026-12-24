# SSH config tests

Runs the real config reader and editor (`Services/Config/`) on text and on real files in a temporary folder: lossless round trips, what counts as a server, edits, renames, new sections, removals, line endings, included files, the backup, links, and which values are refused.

Run it with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Config.Tests` from the repository root, or with every other harness through `npm test`.

**Does not prove:** that Windows' `ssh.exe` reads the result, or that a file keeps its Windows permissions; check those in the installed app.
