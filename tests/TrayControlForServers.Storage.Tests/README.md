# Storage tests

Runs the real storage script and rules (`Services/Storage/`): when a partition counts as nearly full or urgent, how ZFS datasets that share a pool are counted, and what counts as a change, and which disks are known by what is on them. The last scenario runs the real script in every shell the machine has, against pretend mounts, `df` and `zfs`. When a server is asked is in the connection tests.

Run it with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Storage.Tests` from the repository root, or with every other harness through `npm test`. With `-- --dump` after it, it prints the lines the app sends instead, for trying them on a real machine.

**Does not prove:** that a real ZFS answers as the pretend one does, or how this PC's drives are read (`WindowsMachine`).
