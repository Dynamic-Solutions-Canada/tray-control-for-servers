"""The publisher's other apps, as on Windows."""

from linux_app_kit.promo import PromotedApp
from linux_app_kit.promo_service import PromoService
from PySide6.QtCore import QSize, Qt, QUrl
from PySide6.QtGui import QDesktopServices, QIcon
from PySide6.QtWidgets import QFrame, QGridLayout, QLabel, QVBoxLayout

from ..texts import t, texts
from ..widgets import button, clear, column, label
from .page import Page

_ICON = 40
_GAP = 16
_NARROWEST_TEXT = 240


class AppsPage(Page):
    """One card per app. The list is brought up to date each time the page is opened."""

    def __init__(self, promo: PromoService):
        super().__init__()
        self._promo = promo
        self._shown: object = None
        self._subtitle = label(is_quiet=True, wraps=True)
        self._cards = QVBoxLayout()
        self._cards.setSpacing(8)
        self._cards.setContentsMargins(0, 8, 0, 0)
        self.content.addWidget(self._subtitle)
        self.content.addLayout(self._cards)
        self.content.addStretch(1)
        promo.changed.connect(self._show_apps)

    def open(self) -> None:
        """The user came to the page."""
        self._show_apps()
        self._promo.refresh()

    def refresh(self) -> None:
        self.title.setText(t("kit.nav.other-apps"))
        self._subtitle.setText(t("linux.apps-subtitle"))
        self._shown = None
        self._show_apps()

    def _show_apps(self) -> None:
        apps = self._promo.apps(texts.locale)
        if apps == self._shown:
            return
        self._shown = apps
        clear(self._cards)
        for app in apps:
            self._cards.addWidget(_AppCard(app))


class _AppCard(QFrame):
    """An app's icon, name and description, with a button at the right, or below the text where that leaves it too little room."""

    def __init__(self, app: PromotedApp):
        super().__init__()
        self.setProperty("card", True)
        picture = QLabel()
        picture.setFixedSize(_ICON, _ICON)
        picture.setPixmap(QIcon(str(app.icon)).pixmap(QSize(_ICON, _ICON)))
        words = column(label(app.name, wraps=True), label(app.description, "caption", wraps=True), spacing=2)
        text = t("linux.apps-store") if app.is_store else t("linux.apps-website")
        self._button = button(text, lambda: QDesktopServices.openUrl(QUrl(app.address)))
        self._button.setAccessibleName(f"{text}, {app.name}")

        self._grid = QGridLayout(self)
        self._grid.setContentsMargins(16, 14, 16, 14)
        self._grid.setHorizontalSpacing(_GAP)
        self._grid.setVerticalSpacing(10)
        self._grid.setColumnStretch(1, 1)
        self._grid.addWidget(picture, 0, 0, Qt.AlignmentFlag.AlignVCenter)
        self._grid.addLayout(words, 0, 1, Qt.AlignmentFlag.AlignVCenter)
        self._is_button_below: bool | None = None
        self._place_button(is_below=False)

    def resizeEvent(self, event) -> None:
        super().resizeEvent(event)
        room = self.width() - 2 * 16 - _ICON - 2 * _GAP - self._button.sizeHint().width()
        self._place_button(room < _NARROWEST_TEXT)

    def _place_button(self, is_below: bool) -> None:
        if is_below == self._is_button_below:
            return
        self._is_button_below = is_below
        self._grid.removeWidget(self._button)
        if is_below:
            self._grid.addWidget(self._button, 1, 1, Qt.AlignmentFlag.AlignLeft)
        else:
            self._grid.addWidget(self._button, 0, 2, Qt.AlignmentFlag.AlignVCenter)
