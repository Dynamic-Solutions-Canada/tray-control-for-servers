"""What every page of the window has in common."""

from PySide6.QtCore import Qt
from PySide6.QtWidgets import QLabel, QVBoxLayout, QWidget

from ..widgets import label, scroll_area

WIDEST = 960


class Page(QWidget):
    """A title and sections below each other, which scroll together."""

    def __init__(self):
        super().__init__()
        inner = QWidget()
        inner.setObjectName("page")
        inner.setMaximumWidth(WIDEST)
        self.content = QVBoxLayout(inner)
        self.content.setContentsMargins(36, 12, 36, 36)
        self.content.setSpacing(8)
        self.title = label(kind="title", wraps=True)
        self.title.setContentsMargins(0, 0, 0, 12)
        self.content.addWidget(self.title)
        self.scroll = scroll_area(inner)
        self.scroll.setAlignment(Qt.AlignmentFlag.AlignHCenter)
        outer = QVBoxLayout(self)
        outer.setContentsMargins(0, 0, 0, 0)
        outer.addWidget(self.scroll)

    def refresh(self) -> None:
        """Show everything anew, such as in another language or other colours."""


def section(text: str = "", is_first: bool = False) -> QLabel:
    """A heading over a part of a page. The first one stands right under the title."""
    heading = label(text, "section")
    heading.setContentsMargins(2, 0 if is_first else 16, 0, 2)
    return heading
