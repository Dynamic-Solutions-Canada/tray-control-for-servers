"""Telling a desktop without a tray from one whose panel is only starting or restarting."""

from PySide6.QtCore import QObject, QTimer, Signal

_PATIENCE = 10 * 1000


class TrayAbsence(QObject):
    """Hears whether the tray icon is shown, and says so only once it has been missing for 10 seconds."""

    missing = Signal(bool)
    """Nothing shows the icon. True the first time when nothing ever did, so the user has no other way in."""

    over = Signal()
    """The icon is shown, at first or again."""

    def __init__(self, parent: QObject | None = None):
        super().__init__(parent)
        self._was_ever_shown = False
        self._was_reported = False
        self._timer = QTimer(self)
        self._timer.setSingleShot(True)
        self._timer.setInterval(_PATIENCE)
        self._timer.timeout.connect(self._report)

    def set_shown(self, is_shown: bool) -> None:
        """What TrayIcon.shown_changed says."""
        if is_shown:
            self._was_ever_shown = True
            self._timer.stop()
            self.over.emit()
        else:
            self._timer.start()

    def _report(self) -> None:
        is_only_way_in = not self._was_ever_shown and not self._was_reported
        self._was_reported = True
        self.missing.emit(is_only_way_in)
