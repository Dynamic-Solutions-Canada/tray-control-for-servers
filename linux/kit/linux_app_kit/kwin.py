"""Putting the popup beside the tray icon on KDE Plasma.

On Wayland an app can't place its own windows. KWin can, through a small script that acts on this app's popup only. The
app loads it while it runs, unless the user turned that off, and nothing of it stays behind in the desktop's settings.
"""

import configparser
import logging
import os
from pathlib import Path

from PySide6.QtDBus import QDBus, QDBusConnection, QDBusInterface, QDBusMessage

from .files import write_private
from .identity import AppIdentity, is_kde, xdg_folder

logger = logging.getLogger(__name__)

_TEMPLATE = Path(__file__).parent / "kwin" / "popup.js"
_TIMEOUT = 2000


def popup_caption(click: tuple[int, int] | None) -> str:
    """The popup's window title, which tells the script where the icon was clicked, or without a click to use the
    pointer. No user sees it."""
    if click is None:
        return "tray-popup pointer"
    unit = "native" if _uses_native_pixels() else "logical"
    return f"tray-popup {click[0]} {click[1]} {unit}"


def _uses_native_pixels() -> bool:
    """Whether Plasma gives the place of a click in the screen's own pixels, as it does for older apps by default."""
    if os.environ.get("XDG_SESSION_TYPE") != "wayland":
        return False
    config = configparser.ConfigParser(interpolation=None, strict=False)
    try:
        config.read(xdg_folder("XDG_CONFIG_HOME", ".config") / "kdeglobals")
        return config.get("KScreen", "XwaylandClientsScale", fallback="true").lower() != "false"
    except configparser.Error:
        return True


class PopupHelper:
    """The KWin script, loaded and unloaded as the user wishes."""

    def __init__(self, identity: AppIdentity):
        self._app_id = identity.app_id
        self._file = xdg_folder("XDG_DATA_HOME", ".local/share") / identity.app_id / "kwin-popup.js"
        self._wanted = False

    @staticmethod
    def is_supported() -> bool:
        """Whether this desktop could use it."""
        return is_kde()

    def set_wanted(self, wanted: bool) -> None:
        """Turn it on or off."""
        self._wanted = wanted and self.is_supported()
        if self._wanted:
            self.ensure()
        elif self.is_supported():
            self.unload()

    def ensure(self) -> bool:
        """Make sure it is there, as KWin forgets it when it restarts. Returns whether popups will be placed."""
        if not self._wanted:
            return False
        if self._call("isScriptLoaded", self._app_id) is True:
            return True
        try:
            write_private(self._file, _TEMPLATE.read_text().replace("@APP_ID@", self._app_id).encode())
        except OSError as error:
            logger.warning("Couldn't write the popup helper: %s", error)
            return False
        self._call("loadScript", str(self._file), self._app_id)
        self._call("start")
        loaded = self._call("isScriptLoaded", self._app_id) is True
        logger.info("Popup helper %s", "loaded" if loaded else "couldn't be loaded")
        return loaded

    def unload(self) -> None:
        """Take it out of KWin again. Its file goes too."""
        self._call("unloadScript", self._app_id)
        self._file.unlink(missing_ok=True)

    def close(self) -> None:
        """The app ends: leave nothing behind in KWin."""
        if self._wanted:
            self.unload()

    @staticmethod
    def _call(method: str, *arguments: str):
        """Ask KWin something. None when it doesn't answer."""
        scripting = QDBusInterface("org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", QDBusConnection.sessionBus())
        scripting.setTimeout(_TIMEOUT)
        reply = scripting.callWithArgumentList(QDBus.CallMode.Block, method, list(arguments))
        if reply.type() == QDBusMessage.MessageType.ErrorMessage:
            logger.warning("KWin %s: %s", method, reply.errorMessage())
            return None
        values = reply.arguments()
        return values[0] if values else None
