"""Files that only the user can read."""

import json
import logging

from linux_app_kit import log
from linux_app_kit.files import Preferences, write_private

from .support import HomeTest


class FileTests(HomeTest):
    """Writing in one step, preferences and the log."""

    def test_private_and_whole(self):
        path = self.home / "new" / "file"
        write_private(path, b"one")
        write_private(path, b"two")
        self.assertEqual((b"two", 0o600, 0o700), (path.read_bytes(), path.stat().st_mode & 0o777, path.parent.stat().st_mode & 0o777))
        self.assertEqual([path], list(path.parent.iterdir()))

    def test_link_stays_a_link(self):
        real, link = self.home / "real", self.home / "link"
        real.write_text("old")
        link.symlink_to(real)
        write_private(link, b"new")
        self.assertTrue(link.is_symlink())
        self.assertEqual("new", real.read_text())

    def test_preferences(self):
        path = self.home / "interface.json"
        self.assertIsNone(Preferences(path).flag("popup"))
        Preferences(path).set("popup", False)
        self.assertIs(False, Preferences(path).flag("popup"))
        path.write_text(json.dumps({"popup": "yes"}))
        self.assertIsNone(Preferences(path).flag("popup"))
        path.write_text("{")
        with self.assertLogs(level="WARNING"):
            self.assertIsNone(Preferences(path).flag("popup"))

    def test_log_is_private_after_it_was_rolled(self):
        handler = log._PrivateFileHandler(self.home / "host.log", maxBytes=100, backupCount=1, encoding="utf-8")
        for _ in range(5):
            handler.emit(logging.LogRecord("a", logging.INFO, "", 0, "x" * 60, None, None))
        handler.close()
        files = sorted(self.home.glob("host.log*"))
        self.assertEqual(["host.log", "host.log.1"], [path.name for path in files])
        self.assertEqual({0o600}, {path.stat().st_mode & 0o777 for path in files})
