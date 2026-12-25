"""The connection to the core: a program of its own that does everything but the interface.

They exchange one JSON object per line. The core's messages are in linux/core/Protocol/Messages.cs, and what it can be
asked is in linux/core/Host/Session.Requests.cs.
"""

import json
import logging
from collections.abc import Callable
from pathlib import Path
from typing import Any

from linux_app_kit.processes import child_environment
from PySide6.QtCore import QLocale, QObject, QProcess, QProcessEnvironment, QTimer, Signal

from .texts import t

logger = logging.getLogger(__name__)
core_logger = logging.getLogger("core")

Json = dict[str, Any]

# Seconds before a core that stopped is started again. The last one repeats.
_RESTART_AFTER = (1, 5, 30)
_LEVELS = {"INFO": logging.INFO, "WARN": logging.WARNING, "ERROR": logging.ERROR, "FATAL": logging.CRITICAL}


class Core(QObject):
    """Runs the core, keeps what it last said, and passes on what the user does."""

    hello = Signal(dict)
    texts_changed = Signal(dict)
    settings_changed = Signal(dict)
    list_changed = Signal(dict)
    page_changed = Signal(dict)
    reading = Signal(dict)

    def __init__(self, program: Path, config: Path, ssh: Path | None = None, parent: QObject | None = None):
        super().__init__(parent)
        self.settings: Json = {}
        self.list: Json = {"tray": "idle", "statusLine": "", "serverCount": 0, "rows": [], "attention": [], "available": [], "configNames": []}
        self.config_path = ""
        self._answers: dict[int, Callable[[str | None], None]] = {}
        self._last_id = 0
        self._viewers: set[str] = set()
        self._page: Json | None = None
        self._starts = 0
        self._is_closing = False

        locale = QLocale.system()
        arguments = ["--config", str(config), "--languages", ",".join(locale.uiLanguages()), "--decimal", locale.decimalPoint()]
        if ssh is not None:
            arguments += ["--ssh", str(ssh.absolute())]
        environment = QProcessEnvironment()
        for name, value in child_environment().items():
            environment.insert(name, value)

        self._process = QProcess(self)
        self._process.setProgram(str(program))
        self._process.setArguments(arguments)
        self._process.setProcessEnvironment(environment)
        self._process.readyReadStandardOutput.connect(self._read)
        self._process.readyReadStandardError.connect(self._read_log)
        self._process.finished.connect(lambda code, status: self._ended(f"exit code {code}"))
        self._process.errorOccurred.connect(self._failed)
        self._process.setWorkingDirectory(str(Path.home()))  # not whatever folder the app was started in

    def start(self) -> None:
        """Start the core. Its messages come by themselves."""
        self._process.start()

    def close(self) -> None:
        """End the core, which saves and disconnects first."""
        self._is_closing = True
        self._process.closeWriteChannel()
        if not self._process.waitForFinished(5000):
            self._process.kill()
            self._process.waitForFinished(1000)

    # Asking

    def send(self, command: str, **details: Any) -> bool:
        """Ask for something that needs no answer. False when the core isn't running."""
        if self._process.state() != QProcess.ProcessState.Running:
            return False
        self._process.write((json.dumps({"command": command, **details}) + "\n").encode())
        return True

    def ask(self, command: str, answer: Callable[[str | None], None], **details: Any) -> None:
        """Ask for something, and hear why it wasn't done, in words for the user, or None when it was."""
        self._last_id += 1
        self._answers[self._last_id] = answer
        if not self.send(command, id=self._last_id, **details):
            QTimer.singleShot(0, self._give_up_waiting)

    def set_viewer(self, viewer: str, is_open: bool) -> None:
        """A window that shows readings opened or closed. They come every second only while there is one."""
        (self._viewers.add if is_open else self._viewers.discard)(viewer)
        self.send("viewer", viewer=viewer, isOpen=is_open)

    def open_page(self, alias: str, text: str = "", show: str = "all") -> None:
        """Hear about one server in detail, with only the stacks the user looks for."""
        self._page = {"alias": alias, "text": text, "show": show}
        self.send("openPage", **self._page)

    def close_page(self) -> None:
        """No server's page is open any more."""
        if self._page is not None:
            self._page = None
            self.send("closePage")

    def change_settings(self, **changes: Any) -> None:
        """Change some settings; settings_changed follows."""
        self.send("changeSettings", **changes)

    # Hearing

    def _read(self) -> None:
        while self._process.canReadLine():
            line = bytes(self._process.readLine().data())
            try:
                message = json.loads(line)
            except ValueError:
                logger.error("Not a message: %r", line[:200])
                continue
            self._handle(message)

    def _handle(self, message: Json) -> None:
        kind = message["type"]
        if kind == "hello":
            self.config_path = message["configPath"]
            self.hello.emit(message)
        elif kind == "texts":
            self.texts_changed.emit(message)
        elif kind == "settings":
            self.settings = message
            self.settings_changed.emit(message)
        elif kind == "list":
            self.list = message
            self.list_changed.emit(message)
        elif kind == "page":
            self.page_changed.emit(message)
        elif kind == "reading":
            self.reading.emit(message)
        elif kind == "reply" and (answer := self._answers.pop(message["id"], None)):
            answer(message["error"])

    def _read_log(self) -> None:
        """The core's log lines go into the app's one log."""
        for line in bytes(self._process.readAllStandardError().data()).decode(errors="replace").splitlines():
            level, separator, text = line.partition("|")
            core_logger.log(_LEVELS.get(level, logging.ERROR), text if separator and level in _LEVELS else line)

    # Ending

    def _failed(self, error: QProcess.ProcessError) -> None:
        if error == QProcess.ProcessError.FailedToStart:
            self._ended(self._process.errorString())

    def _ended(self, reason: str) -> None:
        """It should never end by itself. Start it again, and tell it what was open."""
        if self._is_closing:
            return
        wait = _RESTART_AFTER[min(self._starts, len(_RESTART_AFTER) - 1)]
        self._starts += 1
        logger.error("The core ended (%s); starting it again in %s s", reason, wait)
        self._give_up_waiting()
        QTimer.singleShot(wait * 1000, self._start_again)

    def _give_up_waiting(self) -> None:
        """Tell everyone who waits for an answer that none will come."""
        waiting, self._answers = self._answers, {}
        for answer in waiting.values():
            answer(t("linux.core-stopped"))

    def _start_again(self) -> None:
        if self._is_closing:
            return
        self._process.start()
        if self._process.waitForStarted(3000):
            for viewer in self._viewers:
                self.send("viewer", viewer=viewer, isOpen=True)
            if self._page is not None:
                self.send("openPage", **self._page)
