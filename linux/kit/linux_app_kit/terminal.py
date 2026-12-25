"""Running a command in the user's own terminal app, for which Linux has no single way."""

import logging
import os
import shlex
import shutil
from collections.abc import Sequence

from .identity import desktops
from .processes import start_detached

logger = logging.getLogger(__name__)

# The words between each terminal and the command it is to run. Those that take the command as one text aren't here,
# as nothing may parse it again.
_BEFORE_COMMAND = {
    "xdg-terminal-exec": [],
    "konsole": ["-e"],
    "ptyxis": ["--new-window", "--"],
    "gnome-terminal": ["--"],
    "kgx": ["--"],
    "xfce4-terminal": ["-x"],
    "mate-terminal": ["-x"],
    "tilix": ["-e"],
    "terminator": ["-x"],
    "ghostty": ["-e"],
    "kitty": [],
    "alacritty": ["-e"],
    "foot": [],
    "wezterm": ["start", "--"],
    "x-terminal-emulator": ["-e"],
    "xterm": ["-e"],
}

_OF_DESKTOP = {"KDE": ["konsole"], "GNOME": ["ptyxis", "gnome-terminal", "kgx"], "XFCE": ["xfce4-terminal"], "MATE": ["mate-terminal"]}

# Runs the command given as arguments. When it ends with the code in $hold_on, or with any code when that is empty, says
# $hold_text and waits for Enter, because the terminal would otherwise close before anyone could read what it said.
_HOLD = '"$@"; code=$?; if [ "${hold_on:-$code}" = "$code" ]; then printf "\\n%s " "$hold_text"; read -r answer; fi; exit "$code"'


class NoTerminalError(Exception):
    """No terminal app was found."""


def find_terminal() -> list[str]:
    """The terminal to use and the words that go before a command.

    First what the user chose ($TERMINAL, then the desktop's own setting), then the desktop's own app, then any.
    """
    chosen = shlex.split(os.environ.get("TERMINAL", ""))
    if chosen and shutil.which(chosen[0]):
        return [*chosen, *_BEFORE_COMMAND.get(os.path.basename(chosen[0]), ["-e"])]

    own = [name for desktop in sorted(desktops()) for name in _OF_DESKTOP.get(desktop, [])]
    for name in ["xdg-terminal-exec", *own, *_BEFORE_COMMAND]:
        if path := shutil.which(name):
            return [path, *_BEFORE_COMMAND[name]]
    raise NoTerminalError


def run_in_terminal(command: Sequence[str], hold_on: int | None, hold_text: str) -> None:
    """Open a terminal with a command. Each part is passed on as it is; no shell reads it.

    hold_on is the exit code after which the window stays until the user presses Enter, or None for every one;
    hold_text says so.
    Raises NoTerminalError or OSError.
    """
    terminal = find_terminal()
    logger.info("Terminal: %s", os.path.basename(terminal[0]))
    held = ["env", f"hold_on={'' if hold_on is None else hold_on}", f"hold_text={hold_text}", "sh", "-c", _HOLD, "sh", *command]
    start_detached([*terminal, *held])
