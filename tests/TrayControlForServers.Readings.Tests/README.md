# Readings tests

Runs the real maths (`Services/Metrics/`) on recorded counter shapes: hosts, containers with and without limits, disks, network cards, old kernels, restarts. The last scenario runs the real script in every shell the machine has and reads this machine with it.

Run it with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Readings.Tests` from the repository root, or with every other harness through `npm test`.

**Does not prove:** that the script works on every distribution. It was run by hand on NixOS, AnduinOS and Alpine (BusyBox).
