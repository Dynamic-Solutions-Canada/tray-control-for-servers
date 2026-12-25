"""The app's icons: small drawings in the text's own colour, so they suit every theme and scale."""

from functools import lru_cache

from PySide6.QtCore import QByteArray, QRectF, Qt
from PySide6.QtGui import QColor, QIcon, QImage, QPainter, QPixmap
from PySide6.QtSvg import QSvgRenderer

# Each on a canvas of 16 by 16. Lines first; a path that starts with "fill:" is filled.
_LINES = {
    "terminal": ["M2 3.5h12a.8.8 0 0 1 .8.8v7.4a.8.8 0 0 1-.8.8H2a.8.8 0 0 1-.8-.8V4.300a.8.8 0 0 1 .8-.8z", "M4 6.300l2 1.700-2 1.700",
                 "M8 9.800h3.500"],
    "more": ["fill:M8 1.800a1.200 1.200 0 1 0 0 2.400a1.200 1.200 0 1 0 0-2.400zM8 6.800a1.200 1.200 0 1 0 0 2.400a1.200 1.200 0 1 0 0-2.400z"
             "M8 11.800a1.200 1.200 0 1 0 0 2.400a1.200 1.200 0 1 0 0-2.400z"],
    "problem": ["M8 2.200L14.600 13.600H1.400z", "M8 6.500v3.300", "M8 11.700v.1"],
    "update": ["M8 13.500V3", "M3.800 7.200L8 3l4.200 4.200"],
    "cpu": ["M4.200 4.200h7.600v7.600H4.200z", "M6.600 6.600h2.800v2.800H6.600z", "M6 1.800v2.400M10 1.800v2.400M6 11.800v2.400M10 11.800v2.400",
            "M1.800 6h2.400M1.800 10h2.400M11.800 6h2.400M11.800 10h2.400"],
    "memory": ["M1.500 4.200h13v7H12.800v1.600H3.200v-1.600H1.500z", "M4.500 6.500v2.400", "M8 6.500v2.400", "M11.500 6.500v2.400"],
    "network": ["M5.800 1.800h4.400v3.600H5.800z", "M1.800 10.600h4.400v3.600H1.800z", "M9.800 10.600h4.400v3.600H9.800z",
                "M8 5.400V8", "M4 10.600V8h8v2.600"],
    "disk": ["M3.600 3h8.800l2 6v3.200a.8.8 0 0 1-.8.8H2.400a.8.8 0 0 1-.8-.8V9z", "M1.800 9h12.400", "M11.500 11h.4"],
    "close": ["M3.800 3.800l8.400 8.400", "M12.200 3.800l-8.400 8.400"],
    "check": ["M2.800 8.600l3.400 3.400 7-7.600"],
    "clock": ["M8 1.600a6.400 6.400 0 1 0 0 12.800a6.400 6.400 0 1 0 0-12.800z", "M8 4.500V8l2.400 1.500"],
    "search": ["M6.800 2.200a4.600 4.600 0 1 0 0 9.200a4.600 4.600 0 1 0 0-9.200z", "M10.200 10.200L14 14"],
    "filter": ["M2 2.800H14L9.500 8.300V13.500L6.500 11.500V8.300z"],
    "chevron-down": ["M3.500 6l4.500 4.500L12.500 6"],
    "chevron-up": ["M3.500 10.500L8 6l4.500 4.500"],
    "expand": ["M3 5.500l5 5 5-5"],
    "collapse": ["M3 10.500l5-5 5 5"],
    "add": ["M8 3v10", "M3 8h10"],
    "edit": ["M10.800 2.800l2.400 2.400L5.600 12.800 2.600 13.400l.6-3z", "M9.200 4.400l2.400 2.400"],
    "delete": ["M2.800 4.200h10.400", "M6 4.200V2.600h4v1.600", "M4.200 4.200l.6 9.200h6.400l.6-9.200"],
    "file": ["M4 1.800h5l3.200 3.200v9.200H4z", "M9 1.800V5h3.200"],
    "home": ["M2.400 7.600L8 2.600l5.600 5", "M4 6.400v7h8v-7"],
    "server": ["M2.500 2.800h11v4.200h-11z", "M2.500 9h11v4.200h-11z", "M5 4.900h.1", "M5 11.100h.1", "M8 4.900h3", "M8 11.100h3"],
    "stack": ["M8 1.800L14.500 5.200L8 8.600L1.500 5.200z", "M1.500 8.200L8 11.600L14.500 8.200", "M1.500 11.200L8 14.600L14.500 11.200"],
    "container": ["M8 1.500L13.800 4.600V11.400L8 14.500L2.200 11.400V4.600z", "M2.200 4.600L8 7.700L13.800 4.600", "M8 7.700V14.500",
                  "M5.100 3.050L10.900 6.150"],
    "computer": ["M2 3h12v8H2z", "M6 13.500h4", "M8 11v2.500"],
    "settings": ["M6.7 3.2L7.0 1.5L9.0 1.5L9.3 3.2L10.5 3.7L11.9 2.7L13.3 4.1L12.3 5.5L12.8 6.7L14.5 7.0L14.5 9.0"
                 "L12.8 9.3L12.3 10.5L13.3 11.9L11.9 13.3L10.5 12.3L9.3 12.8L9.0 14.5L7.0 14.5L6.7 12.8L5.5 12.3L4.1 13.3"
                 "L2.7 11.9L3.7 10.5L3.2 9.3L1.5 9.0L1.5 7.0L3.2 6.7L3.7 5.5L2.7 4.1L4.1 2.7L5.5 3.7z",
                 "M8 5.800a2.200 2.200 0 1 0 0 4.400a2.200 2.200 0 1 0 0-4.400z"],
    "open": ["M9.200 2.500H13.500V6.800", "M13.200 2.800L8 8", "M6.500 3.500H2.500V13.500H12.500V9.500"],
    "folder": ["M1.800 3.500h4.400l1.500 1.700h6.500v7.800H1.800z"],
    "refresh": ["M13.300 6.500A5.600 5.600 0 0 0 3.200 5", "M3 2.300V5.200H5.900",
                "M2.700 9.500A5.600 5.600 0 0 0 12.800 11", "M13 13.700V10.800H10.100"],
    "reset": ["M3 6.200A5.600 5.600 0 1 1 2.700 9.500", "M2.600 2.900V6.400H6.100"],
    "gift": ["M2 5.200h12v2.600H2z", "M3 7.800v5.600h10V7.800", "M8 5.200v8.200",
             "M8 5.200C5.500 5.200 4.300 4.500 4.300 3.500S6.800 1.700 8 5.200C9.200 1.700 11.700 2.500 11.700 3.500S10.500 5.200 8 5.200"],
    "info": ["M8 1.600a6.400 6.400 0 1 0 0 12.800a6.400 6.400 0 1 0 0-12.800z", "M8 7.400v4", "M8 4.700v.3"],
    "graphs": ["fill:M0 11L5 5L9 9L16 1V4L9 12L5 8L0 14Z"],
    "bars": ["fill:M0 9H3V16H0ZM4.300 5H7.300V16H4.300ZM8.600 11H11.600V16H8.600ZM13 1H16V16H13Z"],
    "boxes": ["fill:M0 1H16V15H0ZM1.500 2.500H14.500V6L10.500 10L6 6L1.500 10.500Z"],
    "tiles": ["fill:M0 0H7V7H0ZM9 0H16V7H9ZM0 9H7V16H0ZM9 9H16V16H9Z"],
}  # fmt: skip


@lru_cache(maxsize=256)
def _renderer(name: str, color: str) -> QSvgRenderer:
    paths = "".join(
        f'<path d="{path[5:]}" fill="{color}" fill-rule="evenodd"/>'
        if path.startswith("fill:")
        else f'<path d="{path}" fill="none" stroke="{color}" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>'
        for path in _LINES[name]
    )
    return QSvgRenderer(QByteArray(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16">{paths}</svg>'.encode()))


def paint_icon(painter: QPainter, name: str, area: QRectF, color: QColor) -> None:
    """Draw an icon into an area."""
    _renderer(name, color.name()).render(painter, area)


def icon(name: str, color: QColor) -> QIcon:
    """An icon for a control that draws its own, sharp up to a scale of 300%."""
    result = QIcon()
    for size in (16, 24, 32, 48):
        image = QImage(size, size, QImage.Format.Format_ARGB32_Premultiplied)
        image.fill(Qt.GlobalColor.transparent)
        painter = QPainter(image)
        paint_icon(painter, name, QRectF(0, 0, size, size), color)
        painter.end()
        result.addPixmap(QPixmap.fromImage(image))
    return result
