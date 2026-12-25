"""Pictures of a figure: line graph, bars and gauge. Decoration for a figure written beside them."""

from collections.abc import Sequence

from PySide6.QtCore import QPointF, QRectF, QSize, Qt
from PySide6.QtGui import QColor, QPainter, QPainterPath, QPen, QPolygonF
from PySide6.QtWidgets import QSizePolicy, QWidget

from .style import style

READINGS = 60  # in a minute, which is what a graph spans
BARS = 10


def draw_line(painter: QPainter, values: Sequence[float], top: float, area: QRectF, pen: QPen, fill: float = 0) -> None:
    """Draw readings as a line that ends at the right edge, so it grows leftwards.

    top is the value at the top of the area, and fill how solid the area under the line is.
    """
    if len(values) < 2:
        return
    inset = pen.widthF() / 2
    step = area.width() / (READINGS - 1)
    left = area.right() - (len(values) - 1) * step
    height = area.height() - 2 * inset
    line = QPolygonF([QPointF(left + i * step, area.top() + inset + height * (1 - min(max(value / top, 0), 1))) for i, value in enumerate(values)])
    painter.setRenderHint(QPainter.RenderHint.Antialiasing)
    if fill:
        color = QColor(pen.color())
        color.setAlphaF(fill)
        below = QPolygonF([QPointF(line.first().x(), area.bottom()), *line, QPointF(line.last().x(), area.bottom())])
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setBrush(color)
        painter.drawPolygon(below)
    painter.setBrush(Qt.BrushStyle.NoBrush)
    painter.setPen(pen)
    painter.drawPolyline(line)


def _line_pen(color: QColor) -> QPen:
    return QPen(color, 1.5, Qt.PenStyle.SolidLine, Qt.PenCapStyle.FlatCap, Qt.PenJoinStyle.RoundJoin)


class _Picture(QWidget):
    """Shows the last values it was given, and lets clicks through to what it is on."""

    def __init__(self):
        super().__init__()
        self._values: Sequence[float] = ()
        self._percent: float | None = None
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
        self.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)

    def show_values(self, values: Sequence[float], percent: float | None) -> None:
        """Show a minute of values from 0 to 100. percent is how full it is now, for the colour, or None for no limit."""
        self._values, self._percent = values, percent
        self.update()


class HistoryGraph(_Picture):
    """The last minute as a small filled line, in the colour of its latest level."""

    def __init__(self, height: int, fill: float, radius: int = 0):
        super().__init__()
        self._fill, self._radius = fill, radius
        self.setFixedHeight(height)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        area = QRectF(self.rect())
        if self._radius:
            corners = QPainterPath()
            corners.addRoundedRect(area, self._radius, self._radius)
            painter.setClipPath(corners)
        # Something to stand on, so a graph with no readings yet doesn't look like a hole.
        painter.fillRect(QRectF(area.left(), area.bottom() - 1, area.width(), 1), style.line)
        draw_line(painter, self._values, 100, area, _line_pen(style.level(self._percent)), self._fill)


class HistoryBars(_Picture):
    """The last minute as upright bars, each in its own level's colour. The one at the right is now."""

    def __init__(self, height: int):
        super().__init__()
        self.setFixedHeight(height)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        painter.setPen(Qt.PenStyle.NoPen)
        width = (self.width() - (BARS - 1)) / BARS
        first = BARS - len(self._values)
        for i, value in enumerate(self._values, start=first):
            height = max(1.5, self.height() * min(max(value, 0), 100) / 100)
            painter.setOpacity(1 if i == BARS - 1 else 0.55)
            painter.setBrush(style.level(value if self._percent is not None else None))
            painter.drawRoundedRect(QRectF(i * (width + 1), self.height() - height, width, height), 0.5, 0.5)


class CapacityBar(QWidget):
    """A gauge that fills in the colour of its level: from the bottom, or from the left when it is lying."""

    def __init__(self, size: QSize, is_lying: bool = False, is_progress: bool = False):
        super().__init__()
        self._percent: float | None = 0
        self._is_progress = is_progress  # then full is good, so it has no level
        self._is_lying = is_lying
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
        self.setFixedHeight(size.height())
        if is_lying:
            self.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        else:
            self.setFixedWidth(size.width())

    def set_percent(self, percent: float | None) -> None:
        """How full, or None to show nothing, as there is no limit."""
        self._percent = percent
        self.update()

    def paintEvent(self, event) -> None:
        if self._percent is None:
            return
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        corners = QPainterPath()
        corners.addRoundedRect(QRectF(self.rect()), 2, 2)
        painter.setClipPath(corners)
        color = style.accent if self._is_progress else style.level(self._percent)
        track = QColor(color)
        track.setAlphaF(0.22)
        painter.fillRect(self.rect(), track)
        share = min(max(self._percent, 0), 100) / 100
        used = (
            QRectF(0, 0, self.width() * share, self.height())
            if self._is_lying
            else QRectF(0, self.height() * (1 - share), self.width(), self.height() * share)
        )
        painter.fillRect(used, color)


class UsageGraph(QWidget):
    """A large graph with a filled line and, when there are two, a dashed one."""

    def __init__(self):
        super().__init__()
        self._card: dict = {"values": [], "secondValues": [], "top": 1}
        self.setFixedHeight(56)

    def show_card(self, card: dict) -> None:
        """Show a card's values."""
        self._card = card
        self.update()

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        area = QRectF(self.rect())
        painter.fillRect(QRectF(0, area.bottom() - 1, area.width(), 1), style.line)
        second = QPen(style.secondary, 1.5, Qt.PenStyle.CustomDashLine)
        second.setDashPattern([3, 2])
        draw_line(painter, self._card["secondValues"], self._card["top"], area, second)
        draw_line(painter, self._card["values"], self._card["top"], area, _line_pen(style.accent), 0.18)


class LineKey(QWidget):
    """A short piece of a graph's line, before what it stands for."""

    def __init__(self, is_dashed: bool):
        super().__init__()
        self._is_dashed = is_dashed
        self.setFixedSize(14, 8)

    def paintEvent(self, event) -> None:
        pen = QPen(style.secondary if self._is_dashed else style.accent, 2, Qt.PenStyle.CustomDashLine if self._is_dashed else Qt.PenStyle.SolidLine)
        if self._is_dashed:
            pen.setDashPattern([2.5, 1.5])
        painter = QPainter(self)
        painter.setPen(pen)
        painter.drawLine(0, 4, 14, 4)
