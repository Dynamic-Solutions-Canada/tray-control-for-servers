"""The app's one log file (LOG-5)."""

import logging
import logging.handlers
import os
import sys
from pathlib import Path

LARGEST = 1024 * 1024


class _PrivateFileHandler(logging.handlers.RotatingFileHandler):
    """Keeps the file, and the previous one it is rolled to, readable by the user only."""

    def _open(self):
        def opener(path: str, flags: int) -> int:
            return os.open(path, flags, 0o600)

        return open(self.baseFilename, self.mode, encoding=self.encoding, opener=opener)


def start_logging(folder: Path) -> Path:
    """Log to host.log in the folder, and to the terminal when there is one.

    At 1 MiB the file becomes host.log.1, replacing the previous one. Returns the file's path.
    """
    folder.mkdir(parents=True, exist_ok=True, mode=0o700)
    path = folder / "host.log"
    formatter = logging.Formatter("%(asctime)s|%(levelname)s|%(name)s|%(message)s")
    handlers: list[logging.Handler] = [_PrivateFileHandler(path, maxBytes=LARGEST, backupCount=1, encoding="utf-8")]
    if sys.stderr is not None and sys.stderr.isatty():
        handlers.append(logging.StreamHandler())

    for handler in handlers:
        handler.setFormatter(formatter)
    logging.basicConfig(level=logging.INFO, handlers=handlers)

    def log_unexpected(kind, error, trace) -> None:
        logging.getLogger("app").critical("Unexpected error", exc_info=(kind, error, trace))

    sys.excepthook = log_unexpected
    return path
