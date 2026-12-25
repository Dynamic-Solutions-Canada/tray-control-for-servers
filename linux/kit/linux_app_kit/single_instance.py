"""One copy of the app per user: a second start asks the running one to show itself."""

import os
from pathlib import Path

from PySide6.QtCore import QLockFile, QObject, Signal
from PySide6.QtNetwork import QLocalServer, QLocalSocket

from .identity import xdg_folder

_PATIENCE = 1000


def _shared_files(app_id: str) -> Path:
    """Where the copies of the app find each other, without an ending. No other user can write there.

    Never /tmp: another user could make the folder first, and keep the app from starting.
    """
    if runtime := os.environ.get("XDG_RUNTIME_DIR"):
        return Path(runtime) / app_id
    folder = xdg_folder("XDG_CACHE_HOME", ".cache") / app_id
    folder.mkdir(mode=0o700, parents=True, exist_ok=True)
    return folder / "app"  # a socket's path may only have about 100 characters


class SingleInstance(QObject):
    """Claim with claim(); the copy that has it hears about later starts through shown."""

    shown = Signal()

    def __init__(self, app_id: str, parent: QObject | None = None):
        super().__init__(parent)
        files = _shared_files(app_id)
        self._address = f"{files}.socket"
        self._lock = QLockFile(f"{files}.lock")
        self._lock.setStaleLockTime(0)  # held for as long as the app runs, which can be weeks
        self._server = QLocalServer(self)
        self._server.setSocketOptions(QLocalServer.SocketOption.UserAccessOption)
        self._server.newConnection.connect(self._accept)

    def claim(self) -> bool:
        """Become the running copy. False when there is one already."""
        if not self._lock.tryLock(100):
            return False
        QLocalServer.removeServer(self._address)  # left behind by a copy that was killed
        self._server.listen(self._address)
        return True

    def show_running(self) -> None:
        """Ask the running copy to show itself."""
        socket = QLocalSocket()
        socket.connectToServer(self._address)
        if socket.waitForConnected(_PATIENCE):
            socket.disconnectFromServer()

    def release(self) -> None:
        """Let another copy start, such as the updated one."""
        self._server.close()
        self._lock.unlock()

    def _accept(self) -> None:
        while socket := self._server.nextPendingConnection():
            socket.deleteLater()  # that it connected says it all
            self.shown.emit()
