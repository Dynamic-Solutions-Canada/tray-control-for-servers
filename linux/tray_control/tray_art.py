"""The tray icon's picture, the same as on Windows: two servers, and a dot that says how they are."""

from PySide6.QtCore import QPointF, QRectF, Qt
from PySide6.QtGui import QColor, QImage, QPainter, QPen

_DOTS = {"online": QColor(34, 197, 94), "attention": QColor(245, 158, 11)}

# What panels ask for at scales from 100% to 300%.
_SIZES = (16, 22, 24, 32, 44, 48, 64)


def tray_images(status: str, is_dark_panel: bool) -> list[QImage]:
    """The picture in every size, for "idle", "online" or "attention"."""
    return [_draw(size, status, is_dark_panel) for size in _SIZES]


def _draw(size: int, status: str, is_dark_panel: bool) -> QImage:
    image = QImage(size, size, QImage.Format.Format_ARGB32)
    image.fill(Qt.GlobalColor.transparent)
    painter = QPainter(image)
    painter.setRenderHint(QPainter.RenderHint.Antialiasing)
    painter.scale(size, size)  # so the rest is in shares of the icon

    ink = QColor("white" if is_dark_panel else "#1B1B1B")
    if status == "idle":
        ink.setAlpha(150)
    _draw_servers(painter, ink)

    if dot := _DOTS.get(status):
        center = QPointF(0.80, 0.78)
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setCompositionMode(QPainter.CompositionMode.CompositionMode_Clear)
        painter.drawEllipse(center, 0.25, 0.25)  # a gap, whatever the panel's colour
        painter.setCompositionMode(QPainter.CompositionMode.CompositionMode_SourceOver)
        painter.setBrush(dot)
        painter.drawEllipse(center, 0.20, 0.20)
    painter.end()
    return image


def _draw_servers(painter: QPainter, ink: QColor) -> None:
    for top in (0.10, 0.54):
        painter.setBrush(Qt.BrushStyle.NoBrush)
        painter.setPen(QPen(ink, 0.085))
        painter.drawRoundedRect(QRectF(0.06, top, 0.88, 0.36), 0.10, 0.10)

        middle = top + 0.18
        painter.setPen(QPen(ink, 0.09, Qt.PenStyle.SolidLine, Qt.PenCapStyle.RoundCap))
        painter.drawLine(QPointF(0.44, middle), QPointF(0.62, middle))
        painter.setPen(Qt.PenStyle.NoPen)
        painter.setBrush(ink)
        painter.drawEllipse(QPointF(0.25, middle), 0.06, 0.06)
