"""What a click on the tray icon opens: the servers, and what needs the user."""

import time

from linux_app_kit.kwin import popup_caption
from PySide6.QtCore import QEvent, QRectF, Qt, QTimer, Signal
from PySide6.QtGui import QGuiApplication, QPainter
from PySide6.QtWidgets import QSizePolicy, QVBoxLayout, QWidget

from .about import IDENTITY
from .attention import AttentionList
from .core import Core
from .layout_picker import LayoutPicker
from .server_list import ServerList
from .style import style
from .texts import t, texts
from .widgets import ElidedLabel, button, clear, label, row, scroll_area

_WIDTH = 560
_EDGE_GAP = 9

# A click on the tray icon first takes the focus from an open popup, which closes it. It must not open it again.
_JUST_CLOSED = 0.3


class Popup(QWidget):
    """Beside the tray icon where the desktop lets the app do that, and otherwise an ordinary window."""

    details_requested = Signal(object)
    """The full window was asked for: a server's page, or with None the list."""

    def __init__(self, core: Core):
        super().__init__()
        self._core = core
        self._is_placed = False
        self._closed_at = 0.0
        self.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground)

        self._title = label(kind="strong")
        self._layouts = LayoutPicker(core)
        self._header = QWidget()
        header = row(self._title, spacing=8, margins=(18, 8, 12, 6))
        header.addStretch(1)
        header.addWidget(self._layouts)
        self._header.setLayout(header)

        self._list = ServerList(core, can_change=False)
        self._list.opened.connect(lambda server: self._open(server["alias"]))
        self._list.launched.connect(self.dismiss)
        self._attention = AttentionList(core, self._open, self.dismiss)
        content = QWidget()
        self._content = QVBoxLayout(content)
        self._content.setContentsMargins(0, 0, 0, 0)
        self._content.setSpacing(0)
        listed = QWidget()
        listed_layout = QVBoxLayout(listed)
        listed_layout.setContentsMargins(8, 0, 8, 8)
        listed_layout.addWidget(self._list)
        self._content.addWidget(listed)
        self._content.addWidget(self._attention)
        self._content.addStretch(1)
        self._scroll = scroll_area(content)
        self._scroll.setStyleSheet("QScrollArea, QScrollArea > QWidget > QWidget { background: transparent; }")

        self._status = ElidedLabel(kind="caption")
        self._status.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        self._footer = QWidget()
        self._footer_layout = row(spacing=12, margins=(18, 9, 10, 10))
        self._footer.setLayout(self._footer_layout)

        outer = QVBoxLayout(self)
        outer.setContentsMargins(1, 1, 1, 1)
        outer.setSpacing(0)
        outer.addWidget(self._header)
        outer.addWidget(self._scroll, 1)
        outer.addWidget(self._footer)

        core.list_changed.connect(lambda _message: self._refresh())
        core.settings_changed.connect(lambda _message: self._refresh())
        core.reading.connect(self._show_reading)
        texts.changed.connect(self._relabel)
        style.changed.connect(self._rebuild)
        self._relabel()

    # Opening and closing

    def toggle(self, x: int, y: int, is_placed: bool) -> None:
        """The tray icon was clicked at a place. is_placed says that the desktop will put the popup there."""
        if self.isVisible():
            self.dismiss()
        elif time.monotonic() - self._closed_at > _JUST_CLOSED:
            self.open((x, y), is_placed)

    def open(self, click: tuple[int, int] | None, is_placed: bool) -> None:
        """Show it, in front if it is open already. click is where the icon is, or None when that isn't known."""
        self._is_placed = is_placed
        # Without help the desktop puts it anywhere, so it then has a title bar to be moved and closed by.
        self.setWindowFlags(Qt.WindowType.Window | (Qt.WindowType.FramelessWindowHint if is_placed else Qt.WindowType.Widget))
        self.setWindowTitle(popup_caption(click) if is_placed else IDENTITY.name)
        self._refresh(force=True)
        self.show()
        self.raise_()
        self.activateWindow()
        self.setFocus()
        QTimer.singleShot(0, self._fit)  # new rows know their real height only once they are shown
        self._core.set_viewer("popup", True)

    def dismiss(self) -> None:
        """Close it."""
        self.close()

    def closeEvent(self, event) -> None:
        self._closed_at = time.monotonic()
        self._core.set_viewer("popup", False)
        super().closeEvent(event)

    def changeEvent(self, event) -> None:
        if event.type() == QEvent.Type.ActivationChange and self._is_placed and self.isVisible() and not self.isActiveWindow():
            # A menu or question of its own takes the focus too, and then the popup stays.
            QTimer.singleShot(0, self._close_if_left)
        super().changeEvent(event)

    def _close_if_left(self) -> None:
        application = QGuiApplication
        if self.isVisible() and application.focusWindow() is None and application.modalWindow() is None:
            self.dismiss()

    def keyPressEvent(self, event) -> None:
        if event.key() == Qt.Key.Key_Escape:
            self.dismiss()
        else:
            super().keyPressEvent(event)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        painter.setBrush(style.window)
        if self._is_placed:
            painter.setPen(style.line)
            painter.drawRoundedRect(QRectF(self.rect()).adjusted(0.5, 0.5, -0.5, -0.5), 9, 9)
        else:
            painter.fillRect(self.rect(), style.window)
        self._paint_footer(painter)
        if self._attention.isVisible():
            top = self._attention.mapTo(self, self._attention.rect().topLeft()).y()
            if top < self._footer.y():
                painter.fillRect(1, top, self.width() - 2, 1, style.line)

    def _paint_footer(self, painter: QPainter) -> None:
        """The footer's own surface, with the window's round corners at the bottom."""
        radius = 8 if self._is_placed else 0
        area = QRectF(1, self._footer.y(), self.width() - 2, self.height() - self._footer.y() - 1)
        painter.save()
        painter.setClipRect(area)
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setBrush(style.card)
        painter.drawRoundedRect(area.adjusted(0, -radius, 0, 0), radius, radius)
        painter.restore()
        painter.fillRect(1, self._footer.y(), self.width() - 2, 1, style.edge)

    # Content

    def _open(self, alias: str | None) -> None:
        self.dismiss()
        self.details_requested.emit(alias)

    def _relabel(self) -> None:
        self._title.setText(t("nav.servers"))
        self._footer_layout.removeWidget(self._status)
        clear(self._footer_layout)
        self._footer_layout.addWidget(self._status, 1)
        details = button(t("flyout.details"), lambda: self._open(None), "open")
        details.setToolTip(t("flyout.details-tip"))
        self._footer_layout.addWidget(details)
        self._refresh()

    def _rebuild(self) -> None:
        self._relabel()
        self._list.rebuild()
        self._attention.rebuild()

    def _refresh(self, force: bool = False) -> None:
        if not (force or self.isVisible()):
            return  # it is refreshed when it opens
        self._list.refresh()
        self._attention.refresh()
        self._layouts.refresh()
        # Without servers the list's own message already says so.
        self._status.set_text(self._core.list["statusLine"] if self._core.list["serverCount"] else "")
        self._fit()
        QTimer.singleShot(0, self._fit)

    def _fit(self) -> None:
        """Be as high as the content, up to the whole screen; only then does it scroll."""
        content = self._scroll.widget()
        width = _WIDTH - 2
        content.setFixedWidth(width)
        self._content.activate()
        height = self._content.heightForWidth(width) if self._content.hasHeightForWidth() else self._content.sizeHint().height()
        content.setFixedHeight(height)  # by itself it would ask for more, as wrapped texts guess their height
        height += self._header.sizeHint().height() + self._footer.sizeHint().height() + 2
        screen = self.screen() or QGuiApplication.primaryScreen()
        height = min(height, screen.availableGeometry().height() - 2 * _EDGE_GAP)
        self.setFixedSize(_WIDTH, height)

    def _show_reading(self, reading: dict) -> None:
        if self.isVisible():
            self._list.show_reading(reading)
