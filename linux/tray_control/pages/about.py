"""What this is, which version, its updates, links and log."""

from linux_app_kit.update_service import UpdateService, UpdateState
from PySide6.QtCore import QSize, Qt, QUrl, Signal
from PySide6.QtGui import QDesktopServices, QIcon
from PySide6.QtWidgets import QApplication, QFrame, QLabel, QLayout, QPushButton, QVBoxLayout

from .. import about
from ..actions import open_file
from ..texts import t
from ..widgets import button, card, clear, column, label, link, row
from .page import Page

_EDGES = (16, 14, 16, 14)


class AboutPage(Page):
    """The one place where an update is installed from."""

    restart_requested = Signal()

    def __init__(self, updates: UpdateService | None):
        super().__init__()
        self._updates = updates
        self._body = QVBoxLayout()
        self._body.setSpacing(8)
        self.content.addLayout(self._body)
        self.content.addStretch(1)
        if updates is not None:
            updates.changed.connect(self.refresh)

    def refresh(self) -> None:
        had_focus = (focus := QApplication.focusWidget()) is not None and self.isAncestorOf(focus)
        self.title.setText(t("kit.nav.about"))
        clear(self._body)
        if had_focus:
            self.setFocus()  # or it would move on to another part of the window
        self._body.addWidget(self._identity())
        if self._updates is not None:
            self._body.addWidget(self._update_card(self._updates))
        self._body.addWidget(self._links())
        text = column(label(t("kit.about.diagnostics")), label(str(about.IDENTITY.config_folder), "caption", wraps=True, is_selectable=True))
        self._body.addWidget(_card(text, button(t("kit.about.open-logs-folder"), lambda: open_file(str(about.IDENTITY.config_folder)), "folder")))

    def _identity(self) -> QFrame:
        picture = QLabel()
        picture.setPixmap(QIcon(str(about.IDENTITY.icon)).pixmap(QSize(64, 64)))
        version = "kit.about.version" if self._updates else "kit.about.version-unpackaged"
        words = column(
            label(about.IDENTITY.name, "subtitle", wraps=True),
            label(t(version, version=about.IDENTITY.version), is_quiet=True, is_selectable=True),
            spacing=4,
        )
        words.addSpacing(8)
        words.addWidget(label(t("AppDescription"), wraps=True))
        line = row(spacing=16, margins=_EDGES)
        line.addWidget(picture, alignment=Qt.AlignmentFlag.AlignTop)
        line.addLayout(words, 1)
        return card(line)

    @staticmethod
    def _links() -> QFrame:
        links = column(label(t("kit.about.links")), spacing=2, margins=_EDGES)
        for key, address in (
            ("kit.about.source-code", about.SOURCE_CODE),
            ("kit.about.privacy-policy", about.PRIVACY_POLICY),
            ("kit.about.support", about.SUPPORT),
            ("kit.about.license", about.LICENSE),
        ):
            links.addWidget(link(t(key), lambda address=address: QDesktopServices.openUrl(QUrl(address))))
        if about.NOTICES.is_file():
            links.addWidget(link(t("kit.about.third-party-notices"), lambda: open_file(str(about.NOTICES))))
        return card(links)

    def _update_card(self, updates: UpdateService) -> QFrame:
        """What is known about updates, and the one thing to do about it."""
        version = updates.release.version if updates.release else ""
        check = (t("kit.about.check-for-updates"), updates.check)
        install = (t("linux.update-download"), updates.install)
        text, action = {
            UpdateState.IDLE: ("", check),
            UpdateState.CHECKING: (t("kit.about.checking"), None),
            UpdateState.CURRENT: (t("kit.about.up-to-date"), check),
            UpdateState.CHECK_FAILED: (t("kit.about.check-failed"), check),
            UpdateState.AVAILABLE: (t("kit.about.update-available", version=version), install),
            UpdateState.INSTALLING: (t("linux.update-downloading", percent=t("unit.percent", percent=updates.percent)), None),
            UpdateState.INSTALL_FAILED: (t("linux.update-failed"), install),
            UpdateState.INSTALLED: (t("linux.update-ready", version=version), (t("linux.update-restart"), self.restart_requested.emit)),
        }[updates.state]
        icon = "refresh" if action == check else ""
        words = column(label(t("kit.about.updates")), label(text, "caption", wraps=True), spacing=2)
        return _card(words, button(action[0], action[1], icon, is_primary=updates.release is not None) if action else None)


def _card(words: QLayout, action: QPushButton | None) -> QFrame:
    """A card with its button at the right."""
    line = row(spacing=16, margins=_EDGES)
    line.addLayout(words, 1)
    if action is not None:
        line.addWidget(action, alignment=Qt.AlignmentFlag.AlignVCenter)
    return card(line)
