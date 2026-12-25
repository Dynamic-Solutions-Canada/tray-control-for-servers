"""What the user had done to a stack: each image and container with what is happening to it, and what Docker said."""

from collections.abc import Callable

from PySide6.QtCore import QSize, Qt
from PySide6.QtWidgets import QFrame, QGridLayout, QProgressBar, QSizePolicy, QWidget

from .graphs import CapacityBar
from .widgets import ElidedLabel, IconButton, IconWidget, column, label, row, scroll_area

_ICONS = {"waiting": "clock", "done": "check", "failed": "problem"}


class OperationView(QFrame):
    """Stays until its result is closed. Progress shows in place; a change of state builds it again."""

    def __init__(self, operation: dict, close: Callable[[], None]):
        super().__init__()
        self.setProperty("inset", True)
        self._steps: list[_Step] = []
        self._title = label(operation["text"], wraps=True)
        line = row(spacing=10)
        if operation["state"] == "running":
            line.addWidget(_BusyBar())
        else:
            line.addWidget(IconWidget(_ICONS[operation["state"]], 16))
        line.addWidget(self._title, 1)
        if operation["closeLabel"]:
            line.addWidget(IconButton("close", operation["closeLabel"], close))

        self._grid = QGridLayout()
        self._grid.setHorizontalSpacing(10)
        self._grid.setVerticalSpacing(6)
        for index, share in enumerate((0, 4, 3, 3, 0)):
            self._grid.setColumnStretch(index, share)
        self._messages = label(kind="caption", wraps=True, is_selectable=True)
        self._message_area = scroll_area(self._messages)
        self._message_area.setMaximumHeight(160)
        self._message_area.setStyleSheet("background: transparent;")
        content = column(line, self._grid, self._message_area, spacing=8, margins=(12, 7, 12, 9))
        self.setLayout(content)
        self.show_progress(operation)

    def show_progress(self, operation: dict) -> None:
        """Show how far it is."""
        self._title.setText(operation["text"])
        for step in operation["steps"][len(self._steps) :]:
            self._steps.append(_Step(self._grid, len(self._steps), step))
        for shown, step in zip(self._steps, operation["steps"], strict=False):
            shown.show_step(step)
        if self._messages.text() != operation["messages"]:
            self._messages.setText(operation["messages"])  # setting it again would drop what the user selected
        self._message_area.setVisible(bool(operation["messages"]))
        self._message_area.setFixedHeight(min(self._messages.heightForWidth(max(self.width() - 40, 300)) + 4, 160))


class _BusyBar(QProgressBar):
    """Moves for as long as something runs."""

    def __init__(self):
        super().__init__()
        self.setRange(0, 0)
        self.setTextVisible(False)
        self.setFixedWidth(28)


class _Step:
    """One image or container: its name, what is happening, and for an image a bar with its percentage."""

    def __init__(self, grid: QGridLayout, index: int, step: dict):
        self._icons = {name: IconWidget(name, 12) for name in ("check", "problem")}
        self._state = ElidedLabel(kind="caption")
        self._bar = CapacityBar(QSize(0, 4), is_lying=True, is_progress=True)
        self._percent = ElidedLabel(kind="caption", align=Qt.AlignmentFlag.AlignRight)
        self._percent.setFixedWidth(40)
        place = QWidget()
        place.setFixedWidth(14)
        place.setLayout(row(*self._icons.values()))
        name = ElidedLabel(step["name"], "caption")
        for text in (name, self._state):
            text.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        for column_index, part in enumerate((place, name, self._state, self._bar, self._percent)):
            grid.addWidget(part, index, column_index)

    def show_step(self, step: dict) -> None:
        """Show how it goes."""
        self._icons["check"].setVisible(step["state"] == "done")
        self._icons["problem"].setVisible(step["state"] == "failed")
        self._state.set_text(step["text"])
        self._bar.set_percent((step["percent"] or 0) if step["isImage"] else None)
        self._percent.set_text(step["percentText"] or "")
