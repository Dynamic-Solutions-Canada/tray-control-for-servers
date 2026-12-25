"""Who the app is, given once and used by every part of the kit."""

import os
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class AppIdentity:
    """The app's permanent names. Changing one after a release breaks what installed copies left on the desktop."""

    app_id: str
    """Reverse domain name; also the desktop entry, the icon and the Wayland window class."""

    name: str
    """What users call it."""

    version: str

    repository: str
    """Owner and name on GitHub, where releases are looked for."""

    artifact: str
    """What its AppImage files start with (LAYOUT-12)."""

    icon: Path
    """A 256 pixel PNG."""

    comment: str = ""
    categories: str = "Utility;"

    @property
    def config_folder(self) -> Path:
        """Settings and the log, readable by the user only (CONF-6, LOG-5)."""
        return xdg_folder("XDG_CONFIG_HOME", ".config") / self.app_id

    @property
    def cache_folder(self) -> Path:
        """What can be fetched again if the user deletes it."""
        return xdg_folder("XDG_CACHE_HOME", ".cache") / self.app_id


def xdg_folder(variable: str, default: str) -> Path:
    """One of the desktop's folders. The specification says to ignore a relative path in the variable."""
    value = os.environ.get(variable, "")
    return Path(value) if value.startswith("/") else Path.home() / default


def desktops() -> set[str]:
    """The names the running desktop goes by, in capitals, such as {"KDE"} or {"UBUNTU", "GNOME"}."""
    return {name for name in os.environ.get("XDG_CURRENT_DESKTOP", "").upper().split(":") if name}


def is_kde() -> bool:
    """Whether this is KDE Plasma."""
    return "KDE" in desktops()
