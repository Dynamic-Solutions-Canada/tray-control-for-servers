"""The publisher's other apps: reading the shared catalogue, and keeping a copy of the newest one. Nothing here uses Qt.

The catalogue is apps-promo's, the same one the Windows apps show. Its text and links are never trusted further than
needed: only https addresses are ever opened, and its icons are plain file names.
"""

import json
import logging
import re
import time
from collections.abc import Callable
from dataclasses import dataclass
from http.client import HTTPException
from pathlib import Path
from urllib.parse import urljoin, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener

from .files import write_private

logger = logging.getLogger(__name__)

MANIFEST = "apps.json"
_ADDRESS = "https://raw.githubusercontent.com/Dynamic-Solutions-Canada/apps-promo/main/Assets/PromotedApps/apps.json"
_STORE = "apps.microsoft.com"

_LARGEST_FILE = 1024 * 1024
_MOST_APPS = 50
_ONE_ANSWER = 10
_ALL_ANSWERS = 30

# The catalogue has one wording per language. Canadian English and French use the general ones.
_WORDINGS = {"es": "es-ES", "fr": "fr-FR", "de": "de-DE", "zh": "zh-CN", "pt": "pt-BR", "ja": "ja-JP"}


class PromoError(Exception):
    """The catalogue couldn't be read or fetched. The text is for the log, not for the user."""


@dataclass(frozen=True)
class PromotedApp:
    """One other app, ready to show."""

    name: str
    description: str
    address: str
    is_store: bool
    """Whether the address is the app's page in the Microsoft Store, rather than a website."""

    icon: Path


class _NoRedirects(HTTPRedirectHandler):
    """GitHub serves these files itself, so an answer that points elsewhere is a wrong one."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise PromoError("redirected")


def _open(url: str):
    # A name without a version or anything about the user: the request says only that some copy asked.
    return build_opener(_NoRedirects()).open(Request(url, headers={"User-Agent": "linux-app-kit-promo"}), timeout=_ONE_ANSWER)


def _entries(manifest: bytes) -> list[dict]:
    """The apps a catalogue lists. Raises PromoError when it isn't a catalogue."""
    try:
        content = json.loads(manifest)
    except ValueError as error:
        raise PromoError(f"not JSON: {error}") from error
    entries = content.get("apps") if isinstance(content, dict) else None
    if not isinstance(entries, list) or not 0 < len(entries) <= _MOST_APPS or not all(isinstance(entry, dict) for entry in entries):
        raise PromoError("no list of apps")
    return entries


def _icon_name(entry: dict) -> str:
    """The icon's file name. Raises PromoError for anything that could name a file elsewhere."""
    name = entry.get("icon")
    if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,80}\.png", name):
        raise PromoError("an icon isn't a simple file name")
    return name


def _is_web_address(address: object) -> bool:
    if not isinstance(address, str):
        return False
    try:
        parts = urlsplit(address)
    except ValueError:
        return False
    return parts.scheme == "https" and bool(parts.hostname) and not parts.username


def _address(entry: dict) -> str | None:
    """Where to send a Linux user: the app's Linux download, then its own website, then its page in a store.

    The catalogue's main link often opens the Store app, which Linux doesn't have. A website may well be the app itself,
    so it comes before a store that only has the Windows version.
    """
    linux, links = entry.get("linux"), entry.get("links")
    by_platform = {link.get("platform"): link.get("url") for link in links if isinstance(link, dict)} if isinstance(links, list) else {}
    wanted = (
        linux.get("url") if isinstance(linux, dict) else None,
        entry.get("destination"),
        by_platform.get("Web"),
        by_platform.get("Windows"),
    )
    return next((address for address in wanted if _is_web_address(address)), None)


def _description(entry: dict, locale: str) -> str:
    translated = entry.get("blurbs")
    text = translated.get(_WORDINGS.get(locale.split("-")[0].lower())) if isinstance(translated, dict) else None
    return text if isinstance(text, str) and text.strip() else str(entry.get("blurb", ""))


def load(folder: Path, own_id: str, locale: str) -> list[PromotedApp]:
    """The apps of the catalogue in a folder, except the one that asks. Empty when there is none that can be used."""
    try:
        entries = _entries((folder / MANIFEST).read_bytes())
    except FileNotFoundError:
        return []
    except (OSError, PromoError) as error:
        logger.warning("The apps in %s can't be shown: %s", folder.name, error)
        return []

    apps = []
    for entry in entries:
        name, address = entry.get("name"), _address(entry)
        if entry.get("appId") == own_id or not isinstance(name, str) or address is None:
            continue
        try:
            icon = folder / _icon_name(entry)
        except PromoError:
            continue
        apps.append(PromotedApp(name, _description(entry, locale), address, urlsplit(address).hostname == _STORE, icon))
    return apps


def refresh(folder: Path, is_cancelled: Callable[[], bool] = lambda: False, opener=_open) -> bool:
    """Fetch the newest catalogue into a folder. Returns whether it differs from the one there. Raises PromoError.

    The icons come first and the list last, so the list never names an icon that isn't there yet.
    """
    deadline = time.monotonic() + _ALL_ANSWERS

    def fetch(address: str) -> bytes:
        if is_cancelled() or time.monotonic() > deadline:
            raise PromoError("given up")
        with opener(address) as response:
            content = response.read(_LARGEST_FILE + 1)
        if len(content) > _LARGEST_FILE:
            raise PromoError("a file is too long")
        return content

    try:
        manifest = fetch(_ADDRESS)
        kept = folder / MANIFEST
        if kept.is_file() and kept.read_bytes() == manifest:
            return False
        for name in dict.fromkeys(_icon_name(entry) for entry in _entries(manifest)):
            write_private(folder / name, fetch(urljoin(_ADDRESS, name)))
        write_private(kept, manifest)
    except (OSError, HTTPException) as error:
        raise PromoError(f"fetching failed: {error}") from error
    return True
