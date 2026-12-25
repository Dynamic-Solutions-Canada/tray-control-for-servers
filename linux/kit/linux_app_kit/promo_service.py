"""The publisher's other apps for a page that shows them: at once from what is there, then the newest in the background."""

import logging
from pathlib import Path

from PySide6.QtCore import QObject, QThread, QTimer, Signal

from . import promo

logger = logging.getLogger(__name__)

_FIRST_WAIT = 1500


class _Job(QThread):
    """One refresh, away from the interface."""

    def __init__(self, folder: Path, parent: QObject):
        super().__init__(parent)
        self._folder = folder
        self.has_changed = False

    def run(self) -> None:
        try:
            self.has_changed = promo.refresh(self._folder, self.isInterruptionRequested)
        except promo.PromoError as error:
            logger.warning("The other apps: %s", error)
        except Exception:
            logger.exception("The other apps")


class PromoService(QObject):
    """Asks for the newest catalogue each time the page opens, and never by itself.

    Without a kept catalogue the page stays empty for a moment, so that the packaged one, which may be old, doesn't
    flash up right before the newest. When the answer is slow or doesn't come, the packaged one is shown.
    """

    changed = Signal()

    def __init__(self, own_id: str, packaged: Path, kept: Path, parent: QObject | None = None):
        super().__init__(parent)
        self._own_id = own_id
        self._packaged = packaged
        self._kept = kept
        self._job: _Job | None = None
        self._is_waiting = True

    def apps(self, locale: str) -> list[promo.PromotedApp]:
        """What to show now, in a language such as "fr-CA"."""
        kept = promo.load(self._kept, self._own_id, locale)
        return kept or ([] if self._is_waiting else promo.load(self._packaged, self._own_id, locale))

    def refresh(self) -> None:
        """The page was opened: look for a newer catalogue."""
        if self._job is None:
            self._job = _Job(self._kept, self)
            self._job.finished.connect(self._finish)
            self._job.start()
            QTimer.singleShot(_FIRST_WAIT, self._stop_waiting)

    def close(self) -> None:
        """Give up a refresh that is still going."""
        if self._job is not None:
            self._job.requestInterruption()
            self._job.wait(12_000)  # a request that got no answer gives up after 10 seconds

    def _stop_waiting(self) -> None:
        if self._is_waiting:
            self._is_waiting = False
            self.changed.emit()

    def _finish(self) -> None:
        job, self._job = self._job, None
        assert job is not None
        was_waiting, self._is_waiting = self._is_waiting, False
        if job.has_changed or was_waiting:
            self.changed.emit()
        job.deleteLater()
