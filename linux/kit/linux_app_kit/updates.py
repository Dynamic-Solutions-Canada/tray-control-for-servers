"""Finding, checking and installing a new version of the AppImage (DIST-10). Nothing here uses Qt.

Only GitHub is asked, only for this app's own repository, and only a file with the right name, size and SHA-256 digest
is ever installed. The version before is kept beside it.
"""

import hashlib
import json
import logging
import os
import re
import shutil
import stat
import tempfile
import time
from collections.abc import Callable
from dataclasses import dataclass
from http.client import HTTPException
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener

from .identity import AppIdentity

logger = logging.getLogger(__name__)

_LARGEST_ANSWER = 2 * 1024 * 1024
_LARGEST_IMAGE = 1024 * 1024 * 1024
_LONGEST_DOWNLOAD = 60 * 60
_BLOCK = 256 * 1024
_HOSTS = ("api.github.com", "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com")


class UpdateError(Exception):
    """An update couldn't be found or installed. The text is for the log, not for the user."""


@dataclass(frozen=True)
class Release:
    """A newer version, and what its file must be."""

    version: str
    url: str
    sha256: str
    size: int


class _OnlyGitHub(HTTPRedirectHandler):
    """Follows a redirect only to where GitHub keeps its files."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        parts = urlsplit(newurl)
        if parts.scheme != "https" or parts.hostname not in _HOSTS or parts.port not in (None, 443) or parts.username:
            raise UpdateError("redirected to somewhere else than GitHub")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def _open(url: str):
    # A name without a version or anything about the user: the request says only that some copy asked.
    return build_opener(_OnlyGitHub()).open(Request(url, headers={"User-Agent": "linux-app-kit-updater"}), timeout=30)


def version_key(version: str) -> tuple[int, int, int]:
    """A version to compare by. Raises UpdateError for anything but three numbers."""
    match = re.fullmatch(r"(\d{1,6})\.(\d{1,6})\.(\d{1,6})", version)
    if not match:
        raise UpdateError(f"not a version: {version[:40]!r}")
    return (int(match[1]), int(match[2]), int(match[3]))


def newer_release(identity: AppIdentity, answer: object) -> Release | None:
    """The release GitHub describes, or None when it isn't newer or has no Linux file."""
    if not isinstance(answer, dict) or answer.get("draft") or answer.get("prerelease"):
        return None
    tag = answer.get("tag_name")
    if not isinstance(tag, str) or not tag.startswith("v"):
        raise UpdateError("the release has no version tag")
    version = tag[1:]
    if version_key(version) <= version_key(identity.version):
        return None

    name = f"{identity.artifact}-{version}-linux-x64.AppImage"
    assets = answer.get("assets")
    asset = next((a for a in assets if isinstance(a, dict) and a.get("name") == name), None) if isinstance(assets, list) else None
    if asset is None:
        return None  # a release for Windows only

    digest, size = asset.get("digest"), asset.get("size")
    if not isinstance(digest, str) or not re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
        raise UpdateError("the release's file has no digest")
    if not isinstance(size, int) or not 0 < size <= _LARGEST_IMAGE:
        raise UpdateError("the release's file has no usable size")

    # Built here rather than taken from the answer.
    url = f"https://github.com/{identity.repository}/releases/download/{tag}/{name}"
    return Release(version, url, digest.removeprefix("sha256:"), size)


def check(identity: AppIdentity, opener=_open) -> Release | None:
    """Ask GitHub for a newer version. Raises UpdateError."""
    try:
        with opener(f"https://api.github.com/repos/{identity.repository}/releases/latest") as response:
            raw = response.read(_LARGEST_ANSWER + 1)
        if len(raw) > _LARGEST_ANSWER:
            raise UpdateError("the answer is too long")
        return newer_release(identity, json.loads(raw))
    except (OSError, HTTPException, ValueError) as error:  # no network, an HTTP error, a broken answer, or not JSON
        raise UpdateError(f"checking failed: {error}") from error


def _require_replaceable(image: Path) -> None:
    """Raise UpdateError unless this is the user's own AppImage in a folder they can write to."""
    try:
        information = image.lstat()
        with image.open("rb") as stream:
            header = stream.read(20)
    except OSError as error:
        raise UpdateError(f"the app's file can't be read: {error}") from error
    if not stat.S_ISREG(information.st_mode) or information.st_uid != os.getuid() or not os.access(image.parent, os.W_OK):
        raise UpdateError("the app's file isn't the user's to replace")
    if not _is_appimage(header):
        raise UpdateError("the app's file isn't an AppImage")


def _is_appimage(header: bytes) -> bool:
    """Whether a file's first 20 bytes are those of a type 2 AppImage for 64-bit Intel and AMD."""
    return header[:4] == b"\x7fELF" and header[8:11] == b"AI\x02" and header[18:20] == b"\x3e\x00"


def install(release: Release, image: Path, progress: Callable[[int], None] = lambda percent: None, is_cancelled=lambda: False, opener=_open) -> None:
    """Download a release, check it, and put it in the app's place. Raises UpdateError and changes nothing on failure.

    The running app keeps its own copy open, so it goes on until it is restarted. progress gets a percentage.
    """
    _require_replaceable(image)
    try:
        descriptor, temporary = tempfile.mkstemp(prefix=f".{image.name}.", dir=image.parent)
    except OSError as error:
        raise UpdateError(f"no room for the download: {error}") from error

    download = Path(temporary)
    try:
        with os.fdopen(descriptor, "wb") as output, opener(release.url) as response:
            _receive(release, response, output, progress, is_cancelled)
            output.flush()
            os.fsync(output.fileno())
        download.chmod(0o755)

        _keep_previous(image)
        os.replace(download, image)
    except (OSError, HTTPException) as error:
        raise UpdateError(f"installing failed: {error}") from error
    finally:
        download.unlink(missing_ok=True)
    logger.info("Installed version %s", release.version)


def _keep_previous(image: Path) -> None:
    """Keep the installed version beside itself, as a hidden file."""
    previous = image.with_name(f".{image.name}.previous")
    previous.unlink(missing_ok=True)
    try:
        os.link(image, previous, follow_symlinks=False)
    except OSError:  # some drives, such as those formatted for Windows, have no hard links
        try:
            shutil.copyfile(image, previous)
        except OSError:
            previous.unlink(missing_ok=True)
            raise


def _receive(release: Release, response, output, progress, is_cancelled) -> None:
    """Copy the download, and raise UpdateError unless it is exactly the release's file."""
    digest = hashlib.sha256()
    received, header, last = 0, b"", -1
    deadline = time.monotonic() + _LONGEST_DOWNLOAD
    # read1 returns what has arrived. read would wait for a whole block, and a slow download couldn't be cancelled.
    while block := response.read1(_BLOCK):
        if is_cancelled():
            raise UpdateError("cancelled")
        if time.monotonic() > deadline:
            raise UpdateError("the download took too long")
        received += len(block)
        if received > release.size:
            raise UpdateError("the download is too long")
        header = (header + block[:20])[:20]
        digest.update(block)
        output.write(block)
        percent = received * 100 // release.size
        if percent != last:
            last = percent
            progress(percent)
    if received != release.size or digest.hexdigest() != release.sha256 or not _is_appimage(header):
        raise UpdateError("the download isn't the released file")
