"""The part of the popup under the servers that names what needs the user."""

from collections.abc import Callable

from PySide6.QtCore import Qt
from PySide6.QtWidgets import QVBoxLayout, QWidget

from .actions import container_entries, open_log
from .core import Core
from .texts import t
from .widgets import Clickable, ElidedLabel, IconButton, IconWidget, clear, column, label, menu_button, row


class AttentionList(QWidget):
    """Each failing container with its log and what can be done about it, then each nearly full partition."""

    def __init__(self, core: Core, on_open: Callable[[str | None], None], on_launched: Callable[[], None]):
        super().__init__()
        self._core = core
        self._on_open = on_open
        self._on_launched = on_launched
        self._shown: object = None
        self._layout = QVBoxLayout(self)
        self._layout.setContentsMargins(8, 0, 8, 8)
        self._layout.setSpacing(2)

    def refresh(self) -> None:
        """Show what there is. Nothing when there is nothing."""
        items = self._core.list["attention"]
        self.setVisible(bool(items))
        content = (items, t("attention.title"))
        if content == self._shown:
            return
        self._shown = content
        clear(self._layout)
        heading = label(t("attention.title"), "strong")
        heading.setContentsMargins(10, 8, 10, 4)
        self._layout.addWidget(heading)
        for item in items:
            self._layout.addWidget(self._build(item))

    def rebuild(self) -> None:
        """Build it again, such as in new colours."""
        self._shown = None
        self.refresh()

    def _build(self, item: dict) -> QWidget:
        line = Clickable(f"{item['title']}, {item['detail']}")
        line.clicked.connect(lambda: self._on_open(item["alias"]))
        content = row(IconWidget("problem", 16), spacing=10, margins=(10, 4, 10, 5))
        content.addLayout(column(ElidedLabel(item["title"]), ElidedLabel(item["detail"], "caption")), 1)
        buttons = row()
        if item["container"] is not None:
            for button in self._buttons(item):
                buttons.addWidget(button, alignment=Qt.AlignmentFlag.AlignVCenter)
        content.addLayout(buttons)
        line.setLayout(content)
        return line

    def _buttons(self, item: dict) -> list[IconButton]:
        server = next((s for s in self._core.list["rows"] if s["alias"] == item["alias"]), None)
        if server is None:
            return []

        def show_log() -> None:
            if open_log(server, item["container"], self.window()):
                self._on_launched()

        buttons = [IconButton("file", t("docker.logs-name", name=item["title"]), show_log)]
        if item["actions"]:
            entries = container_entries(self._core, self.window(), item["alias"], item["actions"], {"container": item["container"]})
            buttons.append(menu_button(t("row.menu-name", name=item["title"]), lambda: entries))
        return buttons
