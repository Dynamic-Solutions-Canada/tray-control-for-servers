"""The app's permanent names, and the one place its links are written down (BRAND-5)."""

import re
from pathlib import Path

from linux_app_kit.identity import AppIdentity

PACKAGE = Path(__file__).resolve().parent

REPOSITORY = "Dynamic-Solutions-Canada/tray-control-for-servers"
SOURCE_CODE = f"https://github.com/{REPOSITORY}"
SUPPORT = f"{SOURCE_CODE}/issues"
LICENSE = f"{SOURCE_CODE}/blob/main/LICENSE"
PRIVACY_POLICY = "https://www.dynamic-solutions.ca/privacy/tray-control-for-servers"

# In the AppImage these stand beside the package; in the repository, where they are made.
_BUNDLED = PACKAGE.parent / "resources"
_REPO = PACKAGE.parents[1]

NOTICES = _BUNDLED / "THIRD-PARTY-NOTICES.txt"


def _version() -> str:
    """The packaged version, or the repository's one version number (REL-1)."""
    packaged = _BUNDLED / "VERSION"
    if packaged.is_file():
        return packaged.read_text().strip()
    match = re.search(r"<Version>(.+?)</Version>", (_REPO / "Directory.Build.props").read_text())
    return match[1] if match else "0.0.0"


def _first_of(*paths: Path) -> Path:
    return next((path for path in paths if path.is_file()), paths[-1])


IDENTITY = AppIdentity(
    app_id="ca.dynamicsolutions.traycontrolforservers",
    name="Tray Control for Servers",
    version=_version(),
    repository=REPOSITORY,
    artifact="TrayControlForServers",
    icon=_first_of(_BUNDLED / "icon.png", _REPO / "assets/generated/icon-256.png"),
    comment="Your Linux servers at a glance, over SSH",
    categories="System;Monitor;",
)

PROMO_ID = "tray-control-for-servers"
"""This app in the catalogue of the publisher's apps, which it leaves out of its own page."""

PROMOTED_APPS = _first_of(_BUNDLED / "promoted-apps/apps.json", _REPO / "external/promo/Assets/PromotedApps/apps.json").parent

CORE = _first_of(PACKAGE.parent / "core/tray-control-core", _REPO / ".artifacts/linux/core/tray-control-core")
