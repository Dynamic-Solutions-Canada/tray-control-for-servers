# Docker tests

Runs the real Docker scripts and rules (`Services/Docker/`): which containers count as failing and which don't, which stacks are down and how they are found in the user's stack folders, how stacks are ordered, searched and filtered, which containers can be updated together, when an image has an update, and which images are checked and how often. It also covers what the user can have done to containers: which actions are offered, the scripts that carry them out with the stack's own compose files, when recreating is refused, how progress is read, and that an action goes on when the connection breaks. The scenarios with real scripts run them in every shell the machine has, against pretend `docker` and `curl` programs. When and how often a server is asked is in the connection tests.

Run it with `external/winui-app-kit/scripts/dotnet run --project tests/TrayControlForServers.Docker.Tests` from the repository root, or with every other harness through `npm test`. With `-- --dump [stack folder]` after it, or `-- --dump-action Recreate <project> [service]`, it prints the lines the app sends instead, for trying them on a machine with a real Docker.

**Does not prove:** that every Docker version answers the same way. The scripts were run by hand against Docker 29.10.
