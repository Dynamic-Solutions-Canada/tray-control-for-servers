"""Files that are always either the old or the new version, and that only the user can read."""

import contextlib
import json
import logging
import os
import tempfile
from pathlib import Path
from typing import Any

logger = logging.getLogger(__name__)


def write_private(path: Path, content: bytes, mode: int = 0o600) -> None:
    """Replace a file in one step. On failure the old one is still there and the error is raised.

    A link is followed, so a settings folder kept elsewhere stays linked.
    """
    path = path.resolve()
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    descriptor, temporary = tempfile.mkstemp(prefix=f".{path.name}.", dir=path.parent)
    try:
        with os.fdopen(descriptor, "wb") as stream:
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(temporary, mode)
        os.replace(temporary, path)
    except BaseException:
        with contextlib.suppress(FileNotFoundError):
            os.unlink(temporary)
        raise


class Preferences:
    """A few choices about this computer's desktop, as a small JSON file. An unreadable one counts as empty."""

    def __init__(self, path: Path):
        self._path = path
        self._values: dict[str, Any] = {}
        try:
            values = json.loads(path.read_bytes())
            if isinstance(values, dict):
                self._values = values
        except FileNotFoundError:
            pass
        except (OSError, ValueError) as error:
            logger.warning("Couldn't read %s: %s", path.name, error)

    def flag(self, name: str) -> bool | None:
        """A yes or no, or None when the user hasn't chosen."""
        value = self._values.get(name)
        return value if isinstance(value, bool) else None

    def set(self, name: str, value: bool) -> None:
        """Keep a choice. When it can't be saved it still counts until the app ends."""
        self._values[name] = value
        try:
            write_private(self._path, (json.dumps(self._values, indent=2) + "\n").encode())
        except OSError as error:
            logger.warning("Couldn't save %s: %s", self._path.name, error)
