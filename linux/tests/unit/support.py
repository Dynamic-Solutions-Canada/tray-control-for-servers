"""What several tests need."""

import tempfile
import unittest
from pathlib import Path
from unittest import mock

from linux_app_kit.identity import AppIdentity
from PySide6.QtWidgets import QApplication


def application() -> QApplication:
    """Qt's one application, without a screen."""
    return QApplication.instance() or QApplication(["test", "-platform", "offscreen"])


def wait_until(condition, seconds: float = 10) -> bool:
    """Let Qt work until something is true. False when it didn't become so in time."""
    from PySide6.QtCore import QDeadlineTimer, QEventLoop

    app, deadline = application(), QDeadlineTimer(int(seconds * 1000))
    while not condition() and not deadline.hasExpired():
        app.processEvents(QEventLoop.ProcessEventsFlag.WaitForMoreEvents, 50)
    return bool(condition())


class HomeTest(unittest.TestCase):
    """A test with a home folder of its own, and nothing of the real one in its environment."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.home = Path(folder.name)
        environment = mock.patch.dict("os.environ", {"HOME": str(self.home), "PATH": "/usr/bin:/bin", "XDG_RUNTIME_DIR": str(self.home)}, clear=True)
        environment.start()
        self.addCleanup(environment.stop)
        icon = self.home / "icon.png"
        icon.write_bytes(b"picture")
        self.identity = AppIdentity("ca.example.app", "Example", "1.2.3", "owner/example", "Example", icon)
