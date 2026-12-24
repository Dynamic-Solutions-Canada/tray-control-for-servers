# Connection tests

Runs the real monitoring service, connection and failure rules against a stand-in for ssh (`FakeSsh.cs`), with time a hundred times faster: what connects, when readings are taken, what is retried and what waits, and how edits inside and outside the app are picked up.

Run it with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Connection.Tests` from the repository root, or with every other harness through `npm test`.

**Does not prove:** anything about `ssh.exe` itself, its process or its pipes (`SshProcess`, `SshLauncher`); check those in the installed app.
