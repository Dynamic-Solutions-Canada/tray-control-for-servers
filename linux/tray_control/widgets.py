"""Small building blocks that every view uses."""

from collections.abc import Callable, Sequence

from PySide6.QtCore import QEvent, QPoint, QRect, QRectF, QSize, Qt, Signal
from PySide6.QtGui import QAction, QFontMetrics, QPainter
from PySide6.QtWidgets import (
    QAbstractButton,
    QCheckBox,
    QComboBox,
    QFrame,
    QHBoxLayout,
    QLabel,
    QLayout,
    QMenu,
    QPushButton,
    QScrollArea,
    QSizePolicy,
    QSpinBox,
    QVBoxLayout,
    QWidget,
)

from .icons import icon, paint_icon
from .style import font, mix, style

ICON_BUTTON = 28


# Layouts


def column(*parts: QWidget | QLayout, spacing: int = 0, margins: tuple[int, int, int, int] = (0, 0, 0, 0)) -> QVBoxLayout:
    """Parts below each other."""
    return _fill(QVBoxLayout(), parts, spacing, margins)


def row(*parts: QWidget | QLayout, spacing: int = 0, margins: tuple[int, int, int, int] = (0, 0, 0, 0)) -> QHBoxLayout:
    """Parts beside each other."""
    return _fill(QHBoxLayout(), parts, spacing, margins)


def _fill(layout, parts, spacing, margins):
    layout.setSpacing(spacing)
    layout.setContentsMargins(*margins)
    for part in parts:
        if isinstance(part, QLayout):
            layout.addLayout(part)
        else:
            layout.addWidget(part)
    return layout


def clear(layout: QLayout) -> None:
    """Take everything out of a layout and delete it."""
    while item := layout.takeAt(0):
        if widget := item.widget():
            widget.hide()  # deleted only later, and until then it would still be drawn
            widget.deleteLater()
        elif inner := item.layout():
            clear(inner)
            inner.deleteLater()


def card(content: QLayout) -> QFrame:
    """A surface under related things."""
    frame = QFrame()
    frame.setProperty("card", True)
    frame.setLayout(content)
    return frame


def scroll_area(content: QWidget) -> QScrollArea:
    """Content that scrolls up and down when it doesn't fit."""
    area = QScrollArea()
    area.setWidgetResizable(True)
    area.setHorizontalScrollBarPolicy(Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
    area.setWidget(content)
    return area


# Texts


def label(text: str = "", kind: str = "body", is_quiet: bool = False, wraps: bool = False, is_selectable: bool = False) -> QLabel:
    """A text. is_quiet is for what explains something else; captions always are."""
    result = QLabel(text)
    result.setTextFormat(Qt.TextFormat.PlainText)  # names and messages come from servers
    result.setFont(font(kind))
    result.setProperty("quiet", is_quiet or kind == "caption")
    if wraps:
        result.setWordWrap(True)
        # Not Fixed: that caps it at the height Qt guesses before the width is known, and cuts off a long text.
        policy = QSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        policy.setHeightForWidth(True)
        result.setSizePolicy(policy)
    if is_selectable:
        result.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse | Qt.TextInteractionFlag.TextSelectableByKeyboard)
    return result


class ElidedLabel(QWidget):
    """A text that ends in "…" where there is no room for all of it, which its tooltip then has."""

    def __init__(self, text: str = "", kind: str = "body", is_quiet: bool = False, most_lines: int = 1, align=Qt.AlignmentFlag.AlignLeft):
        super().__init__()
        self._text = text
        self._is_quiet = is_quiet or kind == "caption"
        self._most_lines = most_lines
        self._align = align
        self._lines: list[str] = []
        self.setFont(font(kind))
        self.setAccessibleName(text)
        # With a fixed height Qt would never give it more than one line's.
        policy = QSizePolicy(QSizePolicy.Policy.Preferred, QSizePolicy.Policy.Preferred if most_lines > 1 else QSizePolicy.Policy.Fixed)
        policy.setHeightForWidth(most_lines > 1)
        self.setSizePolicy(policy)

    def set_text(self, text: str) -> None:
        """Change the text."""
        if text != self._text:
            self._text = text
            self.setAccessibleName(text)
            self._lines = []
            self.updateGeometry()
            self.update()

    def text(self) -> str:
        """All of it."""
        return self._text

    def sizeHint(self) -> QSize:
        metrics = QFontMetrics(self.font())
        return QSize(metrics.horizontalAdvance(self._text) + 2, metrics.height())

    def minimumSizeHint(self) -> QSize:
        return QSize(0, QFontMetrics(self.font()).height())

    def heightForWidth(self, width: int) -> int:
        return QFontMetrics(self.font()).height() * max(1, len(self._break(width)))

    def resizeEvent(self, event) -> None:
        self._lines = []
        is_cut = QFontMetrics(self.font()).horizontalAdvance(self._text) > self.width() * self._most_lines
        self.setToolTip(self._text if is_cut else "")

    def paintEvent(self, event) -> None:
        metrics = QFontMetrics(self.font())
        self._lines = self._lines or self._break(self.width())
        painter = QPainter(self)
        painter.setPen(style.secondary if self._is_quiet else style.text)
        top = (self.height() - metrics.height() * len(self._lines)) // 2
        for i, line in enumerate(self._lines):
            painter.drawText(QRect(0, top + i * metrics.height(), self.width(), metrics.height()), self._align | Qt.AlignmentFlag.AlignVCenter, line)

    def _break(self, width: int) -> list[str]:
        """The text in as many lines as it may take. A break comes at a space, or anywhere in a long word."""
        metrics = QFontMetrics(self.font())
        lines, rest = [], self._text
        while len(lines) < self._most_lines - 1 and metrics.horizontalAdvance(rest) > width:
            fitting = next((n for n in range(len(rest), 0, -1) if metrics.horizontalAdvance(rest[:n]) <= width), 1)
            space = rest.rfind(" ", 0, fitting + 1)
            end = space if space > 0 else fitting
            lines.append(rest[:end])
            rest = rest[end:].lstrip()
        return [*lines, metrics.elidedText(rest, Qt.TextElideMode.ElideRight, width)]


# Icons


_ICON_COLORS = {"problem": "caution", "disk": "caution", "update": "accent", "check": "good"}


class IconWidget(QWidget):
    """An icon that says at a glance what the text beside it says in words."""

    def __init__(self, name: str, size: int = 16, is_quiet: bool = False):
        super().__init__()
        self._name = name
        self._color = "secondary" if is_quiet else _ICON_COLORS.get(name, "text")
        self.setFixedSize(size, size)
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)

    def paintEvent(self, event) -> None:
        paint_icon(QPainter(self), self._name, QRectF(self.rect()), getattr(style, self._color))


class StatusDot(QWidget):
    """Green when a server is online, amber when it should be and isn't, and hollow while it isn't known."""

    def __init__(self, server: dict, size: int = 8):
        super().__init__()
        self._color = "caution" if server["needsAttention"] else "good" if server["state"] == "online" else None
        self.setFixedSize(size, size)
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        area = QRectF(self.rect())
        if self._color:
            painter.setPen(Qt.PenStyle.NoPen)
            painter.setBrush(getattr(style, self._color))
        else:
            painter.setPen(style.tertiary)
            area.adjust(1, 1, -1, -1)
        painter.drawEllipse(area)


class StatusBadge(QWidget):
    """A round picture of a server, filled when it is online and amber when it should be and isn't."""

    def __init__(self, server: dict, size: int = 40):
        super().__init__()
        self._icon = "computer" if server["isThisPc"] else "server"
        self._state = "caution" if server["needsAttention"] else "online" if server["state"] == "online" else ""
        self.setFixedSize(size, size)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        fill, ink = {
            "online": (style.accent, style.on_accent),
            "caution": (mix(style.card, style.caution, 0.2), style.caution),
        }.get(self._state, (style.hover, style.text))
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setBrush(fill)
        painter.drawEllipse(self.rect())
        side = self.width() * 0.45
        start = (self.width() - side) / 2
        paint_icon(painter, self._icon, QRectF(start, start, side, side), ink)


_KEYBOARD = (Qt.FocusReason.TabFocusReason, Qt.FocusReason.BacktabFocusReason, Qt.FocusReason.ShortcutFocusReason)


class IconButton(QAbstractButton):
    """A button that is only an icon. Its name is its tooltip and what a screen reader says."""

    def __init__(self, name: str, tooltip: str, on_click: Callable[[], None] | None = None, icon_size: int = 16):
        super().__init__()
        self._name = name
        self._icon_size = icon_size
        self._shows_focus = False
        self.color: str | None = None
        """One of the style's colours in place of the text's."""
        self.set_tooltip(tooltip)
        self.setFixedSize(ICON_BUTTON, ICON_BUTTON)
        self.setFocusPolicy(Qt.FocusPolicy.TabFocus)
        self.setAttribute(Qt.WidgetAttribute.WA_Hover)
        if on_click is not None:
            self.clicked.connect(lambda: on_click())

    def set_tooltip(self, tooltip: str) -> None:
        """What it does, in words."""
        self.setToolTip(tooltip)
        self.setAccessibleName(tooltip)

    def focusInEvent(self, event) -> None:
        self._shows_focus = event.reason() in _KEYBOARD
        super().focusInEvent(event)

    def keyPressEvent(self, event) -> None:
        # Qt's buttons only take Space, and Enter would go on to the row around it.
        if event.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter):
            self.click()
        else:
            super().keyPressEvent(event)

    def set_icon(self, name: str) -> None:
        """Show another icon."""
        self._name = name
        self.update()

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        area = QRectF(self.rect()).adjusted(0.5, 0.5, -0.5, -0.5)
        if self.underMouse() or self.isDown() or self.isChecked():
            painter.setPen(Qt.PenStyle.NoPen)
            painter.setBrush(style.line)
            painter.drawRoundedRect(area, 4, 4)
        if self.hasFocus() and self._shows_focus:
            painter.setPen(style.accent)
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawRoundedRect(area, 4, 4)
        margin = (self.width() - self._icon_size) / 2
        color = style.tertiary if not self.isEnabled() else getattr(style, self.color) if self.color else style.text
        paint_icon(painter, self._name, QRectF(margin, margin, self._icon_size, self._icon_size), color)


class Switch(QCheckBox):
    """A setting that is on or off, which it also says in words."""

    _TRACK = QSize(40, 20)
    _GAP = 12

    def __init__(self, on_text: str, off_text: str):
        super().__init__()
        self._words = {True: on_text, False: off_text}
        self.setSizePolicy(QSizePolicy.Policy.Fixed, QSizePolicy.Policy.Fixed)
        self.setAttribute(Qt.WidgetAttribute.WA_Hover)

    def sizeHint(self) -> QSize:
        metrics = self.fontMetrics()
        widest = max(metrics.horizontalAdvance(word) for word in self._words.values())
        return QSize(self._TRACK.width() + self._GAP + widest + 4, max(self._TRACK.height(), metrics.height()) + 8)

    def hitButton(self, at: QPoint) -> bool:
        return self.rect().contains(at)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        width, height = self._TRACK.width(), self._TRACK.height()
        track = QRectF(1.5, (self.height() - height) / 2 + 0.5, width - 1, height - 1)
        is_on = self.isChecked()
        painter.setPen(style.accent if is_on else style.secondary)
        painter.setBrush(style.accent if is_on else style.hover if self.underMouse() else style.field)
        painter.drawRoundedRect(track, track.height() / 2, track.height() / 2)
        knob = 7 if self.underMouse() else 6
        middle = track.right() - height / 2 if is_on else track.left() + height / 2
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setBrush(style.on_accent if is_on else style.secondary)
        painter.drawEllipse(QRectF(middle - knob, track.center().y() - knob, 2 * knob, 2 * knob))

        words = QRect(width + self._GAP, 0, self.width() - width - self._GAP, self.height())
        painter.setPen(style.text)
        painter.drawText(words, Qt.AlignmentFlag.AlignVCenter, self._words[is_on])
        if self.hasFocus():
            painter.setPen(style.accent)
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawRoundedRect(QRectF(self.rect()).adjusted(0.5, 0.5, -0.5, -0.5), 5, 5)


class ChoiceBox(QComboBox):
    """A list to choose from on a page that scrolls. The wheel scrolls the page and never changes the choice."""

    def __init__(self):
        super().__init__()
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)

    def wheelEvent(self, event) -> None:
        event.ignore()


class NumberBox(QSpinBox):
    """A number on a page that scrolls. The wheel scrolls the page and never changes the number."""

    def __init__(self):
        super().__init__()
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)

    def wheelEvent(self, event) -> None:
        event.ignore()


def button(text: str, on_click: Callable[[], None], icon_name: str = "", is_primary: bool = False) -> QPushButton:
    """An ordinary button. A primary one is what most people came for."""
    result = QPushButton(text)
    result.setProperty("primary", is_primary)
    result.setSizePolicy(QSizePolicy.Policy.Fixed, QSizePolicy.Policy.Fixed)
    if icon_name:
        result.setIcon(icon(icon_name, style.on_accent if is_primary else style.text))
        result.setText(f"\u2002{text}")  # Qt leaves too little room after an icon
        result.setAccessibleName(text)
    result.clicked.connect(lambda: on_click())
    return result


def link(text: str, on_click: Callable[[], None]) -> QPushButton:
    """A button that looks like a link, for something that opens elsewhere."""
    result = button(text, on_click)
    result.setProperty("link", True)
    result.setCursor(Qt.CursorShape.PointingHandCursor)
    return result


class Clickable(QFrame):
    """A row or tile that can be clicked as a whole, or with Enter. Buttons in it keep their own clicks."""

    clicked = Signal()

    def __init__(self, name: str, tooltip: str = "", rest: str | None = None):
        super().__init__()
        self._rest = rest
        """The style's colour it has when the pointer is elsewhere, or None for none."""
        self.is_current = False
        """Whether what it opens is open now, which it marks."""
        self._shows_focus = False
        self._is_pressed = False
        self._pressed_at = QPoint()
        self.setAccessibleName(name)
        self.setToolTip(tooltip)
        self.setFocusPolicy(Qt.FocusPolicy.TabFocus)
        self.setAttribute(Qt.WidgetAttribute.WA_Hover)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        area = QRectF(self.rect()).adjusted(0.5, 0.5, -0.5, -0.5)
        fill = None
        if self._is_pressed:
            fill = style.line
        elif self.underMouse() or self.is_current:
            fill = style.hover
        elif self._rest:
            fill = getattr(style, self._rest)
        painter.setPen(style.accent if self.hasFocus() and self._shows_focus else style.edge if self._rest else Qt.PenStyle.NoPen)
        painter.setBrush(fill if fill is not None else Qt.BrushStyle.NoBrush)
        painter.drawRoundedRect(area, 5, 5)
        if self.is_current:
            painter.setPen(Qt.PenStyle.NoPen)
            painter.setBrush(style.accent)
            painter.drawRoundedRect(QRectF(0, self.height() / 2 - 8, 3, 16), 1.5, 1.5)

    def focusInEvent(self, event) -> None:
        self._shows_focus = event.reason() in _KEYBOARD
        super().focusInEvent(event)

    def mousePressEvent(self, event) -> None:
        if event.button() == Qt.MouseButton.LeftButton:
            self._is_pressed, self._pressed_at = True, event.position().toPoint()
            self.update()

    def mouseReleaseEvent(self, event) -> None:
        was_pressed, self._is_pressed = self._is_pressed, False
        self.update()
        if was_pressed and event.button() == Qt.MouseButton.LeftButton and self.rect().contains(event.position().toPoint()):
            self.clicked.emit()

    def keyPressEvent(self, event) -> None:
        if event.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter, Qt.Key.Key_Space):
            self.clicked.emit()
        else:
            super().keyPressEvent(event)

    def changeEvent(self, event) -> None:
        if event.type() == QEvent.Type.EnabledChange:
            self._is_pressed = False
        super().changeEvent(event)


# Menus


def menu_button(tooltip: str, entries: Callable[[], Sequence[tuple[str, Callable[[], None] | None] | None]]) -> IconButton:
    """The three dots at the end of something. entries gives a label and what it does when the menu opens.

    One without anything to do is greyed out, and None is a separator.
    """
    result = IconButton("more", tooltip)

    def open_menu() -> None:
        menu = QMenu(result)
        menu.setAttribute(Qt.WidgetAttribute.WA_DeleteOnClose)
        for entry in entries():
            if entry is None:
                menu.addSeparator()
                continue
            action = QAction(entry[0].replace("&", "&&"), menu)
            action.setEnabled(entry[1] is not None)
            if entry[1] is not None:
                action.triggered.connect(lambda _checked=False, act=entry[1]: act())
            menu.addAction(action)
        menu.popup(result.mapToGlobal(QPoint(result.width() - menu.sizeHint().width(), result.height() + 2)))

    result.clicked.connect(open_menu)
    return result


# Tiles


class TileLayout(QLayout):
    """Equally wide tiles: as many beside each other as fit, never more than there are, so a few still fill the width.

    Tiles in a row share the height of the tallest.
    """

    GAP = 8

    def __init__(self, narrowest: int):
        super().__init__()
        self._narrowest = narrowest
        self._items: list = []

    def addItem(self, item) -> None:  # noqa: N802
        self._items.append(item)

    def count(self) -> int:
        """How many tiles there are."""
        return len(self._items)

    def itemAt(self, index: int):  # noqa: N802
        """A tile, or None."""
        return self._items[index] if 0 <= index < len(self._items) else None

    def takeAt(self, index: int):  # noqa: N802
        """A tile, which is then no longer in it, or None."""
        return self._items.pop(index) if 0 <= index < len(self._items) else None

    def hasHeightForWidth(self) -> bool:
        return True

    def heightForWidth(self, width: int) -> int:
        return self._arrange(QRect(0, 0, width, 0), is_real=False)

    def setGeometry(self, rect: QRect) -> None:  # noqa: N802
        super().setGeometry(rect)
        self._arrange(rect, is_real=True)

    def sizeHint(self) -> QSize:
        return QSize(self._narrowest, self.heightForWidth(self._narrowest * 2 + self.GAP))

    def minimumSize(self) -> QSize:  # noqa: N802
        """One tile wide; the height follows from the width."""
        return QSize(self._narrowest, 0)

    def _arrange(self, area: QRect, is_real: bool) -> int:
        """Place the tiles, or only find out how high they are together."""
        if not self._items:
            return 0
        columns = min(max((area.width() + self.GAP) // (self._narrowest + self.GAP), 1), len(self._items))
        width = (area.width() - (columns - 1) * self.GAP) // columns
        top = area.top()
        for start in range(0, len(self._items), columns):
            tiles = self._items[start : start + columns]
            height = max(tile.heightForWidth(width) if tile.hasHeightForWidth() else tile.sizeHint().height() for tile in tiles)
            if is_real:
                for i, tile in enumerate(tiles):
                    tile.setGeometry(QRect(area.left() + i * (width + self.GAP), top, width, height))
            top += height + self.GAP
        return top - self.GAP - area.top()
