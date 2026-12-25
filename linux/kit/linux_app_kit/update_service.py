"""Looking for updates in the background, and installing one when the user asks."""

import logging
from enum import Enum

from PySide6.QtCore import QObject, QThread, QTimer, Signal

from . import updates
from .identity import AppIdentity
from .processes import start_detached
from .registration import appimage

logger = logging.getLogger(__name__)

_FIRST_CHECK = 15 * 1000
_BETWEEN_CHECKS = 6 * 60 * 60 * 1000


class UpdateState(Enum):
    """Where the app is with updates."""

    IDLE = "idle"
    CHECKING = "checking"
    CURRENT = "current"
    CHECK_FAILED = "check-failed"
    AVAILABLE = "available"
    INSTALLING = "installing"
    INSTALL_FAILED = "install-failed"
    INSTALLED = "installed"


class _Job(QThread):
    """A check, or with a release its installation, away from the interface."""

    progress = Signal(int)

    def __init__(self, identity: AppIdentity, release: updates.Release | None, parent: QObject):
        super().__init__(parent)
        self._identity = identity
        self.release = release
        self.is_install = release is not None
        self.has_failed = True
        """Until it has come to its end, so that nothing unexpected can pass for success."""

    def run(self) -> None:
        try:
            if self.release is None:
                self.release = updates.check(self._identity)
            elif image := appimage():
                updates.install(self.release, image, self.progress.emit, self.isInterruptionRequested)
            else:
                raise updates.UpdateError("not running from an AppImage")
            self.has_failed = False
        except updates.UpdateError as error:
            logger.warning("Update: %s", error)
        except Exception:
            logger.exception("Update")


class UpdateService(QObject):
    """Checks shortly after the start and then every 6 hours; downloads and installs only through install()."""

    changed = Signal()

    def __init__(self, identity: AppIdentity, parent: QObject | None = None):
        super().__init__(parent)
        self._identity = identity
        self._job: _Job | None = None
        self.state = UpdateState.IDLE
        self.release: updates.Release | None = None
        self.percent = 0
        self._timer = QTimer(self)
        self._timer.setInterval(_BETWEEN_CHECKS)
        self._timer.timeout.connect(self.check)

    def start(self) -> None:
        """Begin the regular checks. Only an AppImage can be updated, so nothing is asked when running from source."""
        if appimage() is not None:
            QTimer.singleShot(_FIRST_CHECK, self.check)
            self._timer.start()

    def check(self) -> None:
        """Look for a newer version now, unless something is going on or one is waiting for the next start."""
        if self._job is None and self.state is not UpdateState.INSTALLED:
            self._begin(None, UpdateState.CHECKING)

    def install(self) -> None:
        """Download and install the version that was found."""
        if self._job is None and self.release is not None and self.state is not UpdateState.INSTALLED:
            self.percent = 0
            self._begin(self.release, UpdateState.INSTALLING)

    def close(self) -> None:
        """Give up a download that is still going."""
        self._timer.stop()
        if self._job is not None:
            self._job.requestInterruption()
            self._job.wait(35_000)  # a request that got no answer gives up after 30 seconds

    def _begin(self, release: updates.Release | None, state: UpdateState) -> None:
        job = _Job(self._identity, release, self)
        job.progress.connect(self._show_progress)
        job.finished.connect(self._finish)
        self._job, self.state = job, state
        self.changed.emit()
        job.start()

    def _show_progress(self, percent: int) -> None:
        self.percent = percent
        self.changed.emit()

    def _finish(self) -> None:
        job, self._job = self._job, None
        assert job is not None
        if job.is_install:
            self.state = UpdateState.INSTALL_FAILED if job.has_failed else UpdateState.INSTALLED
        elif job.has_failed:
            self.state = UpdateState.CHECK_FAILED
        else:
            self.release = job.release
            self.state = UpdateState.AVAILABLE if job.release else UpdateState.CURRENT
        job.deleteLater()
        self.changed.emit()


def restart_command(arguments: list[str]) -> list[str] | None:
    """How to start the installed version, or None when running from source."""
    image = appimage()
    return None if image is None else [str(image), *arguments]


def start_again(arguments: list[str]) -> None:
    """Start the app anew. Call last, once the single instance was released."""
    if command := restart_command(arguments):
        try:
            start_detached(command)
        except OSError as error:
            logger.error("Couldn't start again: %s", error)
