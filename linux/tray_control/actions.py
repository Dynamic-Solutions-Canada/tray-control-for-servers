"""What the user can do from more than one view: terminals, logs, files, containers."""

import logging
import re
from collections.abc import Callable

from linux_app_kit.terminal import NoTerminalError, run_in_terminal
from PySide6.QtCore import QUrl
from PySide6.QtGui import QDesktopServices
from PySide6.QtWidgets import QWidget

from .core import Core
from .dialogs import confirm, show_problem
from .texts import t

logger = logging.getLogger(__name__)

# ssh's own exit code for a connection it couldn't make; the window then stays, so the reason can be read.
_NOT_CONNECTED = 255

_LOG_LINES = 200


def open_terminal(server: dict, parent: QWidget) -> bool:
    """Open a terminal on a server, or an ordinary one on this computer. False when that isn't possible, which it says."""
    command = ["sh", "-c", 'exec "${SHELL:-sh}" -l'] if server["isThisPc"] else ["ssh", "--", server["alias"]]
    return _run(command, parent, hold_on=_NOT_CONNECTED)


def open_log(server: dict, container: str, parent: QWidget) -> bool:
    """Follow a container's log in a terminal. False when that isn't possible, which it says.

    The window waits at the end, because the log of a container that stopped ends at once.
    """
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", container):
        logger.error("Unusual container name")  # it becomes part of a command, and Docker allows nothing else
        return False
    follow = f"PATH=$PATH:/usr/local/bin:/snap/bin; docker logs --tail {_LOG_LINES} -f {container}"
    command = ["sh", "-c", follow] if server["isThisPc"] else ["ssh", "-t", "--", server["alias"], f"sh -c '{follow}'"]
    return _run(command, parent, hold_on=None)


def _run(command: list[str], parent: QWidget, hold_on: int | None) -> bool:
    try:
        run_in_terminal(command, hold_on=hold_on, hold_text=t("linux.press-enter"))
        return True
    except NoTerminalError:
        show_problem(parent, t("linux.no-terminal"))
    except OSError as error:
        logger.error("Terminal: %s", error)
        show_problem(parent, t("linux.no-terminal"))
    return False


def open_file(path: str) -> None:
    """Open a file or folder in the user's own app for it."""
    QDesktopServices.openUrl(QUrl.fromLocalFile(path))


def container_entries(
    core: Core, parent: QWidget, alias: str, actions: list[dict], target: dict, before: Callable[[], None] = lambda: None
) -> list[tuple[str, Callable[[], None] | None] | None]:
    """The menu entries for what can be done to a container or stack.

    target is {"container": name} or {"stack": name}. before runs once the user really wants it.
    """

    def do(action: dict) -> None:
        question = action["confirm"]
        if question is None or confirm(parent, question["title"], question["body"], question["button"]):
            before()
            core.send("act", alias=alias, verb=action["verb"], **target)

    return [(action["label"], (lambda action=action: do(action)) if action["isEnabled"] else None) for action in actions]
