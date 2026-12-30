"""The app in the user's menu, and starting it at sign-in. Everything is in the user's own folders."""

import logging
import os
import shlex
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


def _entry(identity: AppIdentity, image: Path, arguments: str = "", extra: str = "", is_hidden: bool = False) -> bytes:
    """A desktop entry that starts the AppImage. A hidden one isn't in the menu, and leaves the windows to the entry that is."""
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
        f"{'NoDisplay=true' if is_hidden else f'StartupWMClass={identity.app_id}'}\n"
        f"{extra}"
    ).encode()


def _write_if_changed(path: Path, content: bytes) -> None:
    try:
        if path.read_bytes() == content:
            return
    except OSError:
        pass
    write_private(path, content, mode=0o644)


def _read_entry(path: Path) -> dict[str, str]:
    """The keys of a desktop entry's main group, or none when it can't be read."""
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except (OSError, ValueError):
        return {}
    keys: dict[str, str] = {}
    group = ""
    for line in lines:
        if line.startswith("["):
            group = line.strip()
        elif group == "[Desktop Entry]" and "=" in line and not line.startswith("#"):
            key, value = line.split("=", 1)
            keys[key.strip()] = value.strip()
    return keys


def _program(command: str) -> str:
    """The program an Exec line starts, past an env in front of it, or nothing when the line makes no sense."""
    try:
        # As in quote_argument, the file format's own backslashes come off before the argument's.
        words = shlex.split(command.replace("\\\\", "\\"))
    except ValueError:
        return ""
    if words and os.path.basename(words[0]) == "env":
        words = [word for word in words[1:] if "=" not in word.split("/", 1)[0]]
    return words[0].replace("%%", "%") if words else ""


def _is_same_file(path: str, image: Path) -> bool:
    try:
        return path.startswith("/") and os.path.samefile(path, image)
    except OSError:
        return False


def _is_in_menu_already(own: Path, image: Path) -> bool:
    """Whether another entry in the user's menu opens this AppImage, as Gear Lever and AppImageLauncher add one.

    The entries are read because no signal is reliable: Gear Lever sets DESKTOPINTEGRATION only in its own entry,
    so it is missing when the app starts at sign-in or restarts into an update.
    """
    for path in own.parent.glob("*.desktop"):
        if path == own:
            continue
        keys = _read_entry(path)
        is_shown = "true" not in (keys.get("NoDisplay", "").lower(), keys.get("Hidden", "").lower())
        if is_shown and _is_same_file(_program(keys.get("Exec", "")), image):
            return True
    return False


def register(identity: AppIdentity) -> None:
    """Put the app and its icon in the menu, pointing at the AppImage itself. Follows it when the file was moved.

    When an AppImage manager already put it there, this entry is hidden instead of left out. The manager's may not
    say which windows are its own, and KDE would then tie them to the entry inside the AppImage's temporary mount.
    """
    image = appimage()
    if image is None:
        return
    data = xdg_folder("XDG_DATA_HOME", ".local/share")
    try:
        _write_if_changed(data / f"icons/hicolor/256x256/apps/{identity.app_id}.png", identity.icon.read_bytes())
        own = data / f"applications/{identity.app_id}.desktop"
        _write_if_changed(own, _entry(identity, image, is_hidden=_is_in_menu_already(own, image)))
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
