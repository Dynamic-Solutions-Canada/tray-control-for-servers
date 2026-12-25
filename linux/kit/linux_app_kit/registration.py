"""The app in the user's menu, and starting it at sign-in. Everything is in the user's own folders."""

import logging
import os
from pathlib import Path

from .files import write_private
from .identity import AppIdentity, xdg_folder

logger = logging.getLogger(__name__)

# Says that the desktop started the app, so it shows no window.
BACKGROUND_ARGUMENT = "--background"


def appimage() -> Path | None:
    """The AppImage file this app runs from, or None when it runs from source."""
    value = os.environ.get("APPIMAGE", "")
    return Path(value) if value.startswith("/") and os.path.isfile(value) else None


def quote_argument(value: str) -> str:
    """A path as an argument in a desktop entry's Exec line, which has rules of its own."""
    if any(ord(character) < 32 for character in value):
        raise ValueError("a path with control characters can't be in a desktop entry")
    for character in '\\"`$':
        value = value.replace(character, "\\" + character)
    # The file format unescapes backslashes once more, before the argument's own rules apply.
    return '"' + value.replace("\\", "\\\\").replace("%", "%%") + '"'


def _entry(identity: AppIdentity, image: Path, arguments: str = "", extra: str = "") -> bytes:
    comment = f"Comment={identity.comment}\n" if identity.comment else ""
    return (
        "[Desktop Entry]\n"
        "Type=Application\n"
        f"Name={identity.name}\n"
        f"{comment}"
        f"Exec={quote_argument(str(image))}{arguments}\n"
        f"Icon={identity.app_id}\n"
        "Terminal=false\n"
        f"Categories={identity.categories}\n"
        f"StartupWMClass={identity.app_id}\n"
        f"{extra}"
    ).encode()


def _write_if_changed(path: Path, content: bytes) -> None:
    try:
        if path.read_bytes() == content:
            return
    except OSError:
        pass
    write_private(path, content, mode=0o644)


def register(identity: AppIdentity) -> None:
    """Put the app and its icon in the menu, pointing at the AppImage itself. Follows it when the file was moved."""
    image = appimage()
    if image is None:
        return
    data = xdg_folder("XDG_DATA_HOME", ".local/share")
    try:
        _write_if_changed(data / f"icons/hicolor/256x256/apps/{identity.app_id}.png", identity.icon.read_bytes())
        _write_if_changed(data / f"applications/{identity.app_id}.desktop", _entry(identity, image))
    except (OSError, ValueError) as error:
        logger.warning("Couldn't add the app to the menu: %s", error)


def _autostart_file(identity: AppIdentity) -> Path:
    return xdg_folder("XDG_CONFIG_HOME", ".config") / f"autostart/{identity.app_id}.desktop"


def _is_autostart_on(entry: str) -> bool:
    """Whether the desktop follows this entry. Its own settings may have marked it as off instead of deleting it."""
    lines = {line.replace(" ", "").lower() for line in entry.splitlines()}
    return not lines & {"hidden=true", "x-gnome-autostart-enabled=false"}


def follow_autostart(identity: AppIdentity) -> bool:
    """Whether the app starts at sign-in, which the user may have changed in the desktop's settings.

    Leaves that choice alone, and only corrects an entry that points at where the AppImage was before.
    """
    path = _autostart_file(identity)
    try:
        entry = path.read_text(encoding="utf-8")
    except FileNotFoundError:
        return False
    except (OSError, ValueError) as error:
        logger.warning("Couldn't read whether to start at sign-in: %s", error)
        return False
    if not _is_autostart_on(entry):
        return False
    image = appimage()
    if image is not None and f"Exec={quote_argument(str(image))}" not in entry:
        set_autostart(identity, True)
    return True


def set_autostart(identity: AppIdentity, enabled: bool) -> None:
    """Start the app at sign-in, or don't. Does nothing when it runs from source."""
    image = appimage()
    path = _autostart_file(identity)
    try:
        if not enabled:
            path.unlink(missing_ok=True)
        elif image is not None:
            _write_if_changed(path, _entry(identity, image, f" {BACKGROUND_ARGUMENT}", "X-GNOME-Autostart-enabled=true\n"))
    except (OSError, ValueError) as error:
        logger.warning("Couldn't change starting at sign-in: %s", error)
