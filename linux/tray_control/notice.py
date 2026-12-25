"""A bar across the top of the window that says something the user should know."""

from collections.abc import Callable

from PySide6.QtWidgets import QVBoxLayout, QWidget

from .widgets import IconWidget, button, card, clear, label, row


class NoticeArea(QWidget):
    """The notices that apply now, each with buttons. Each has a name, so it shows only once."""

    def __init__(self):
        super().__init__()
        self._notices: dict[str, tuple[str, str, list[tuple[str, Callable[[], None]]]]] = {}
        self._layout = QVBoxLayout(self)
        self._layout.setContentsMargins(36, 12, 36, 0)
        self._layout.setSpacing(8)
        self.hide()

    def show_notice(self, name: str, icon: str, text: str, actions: list[tuple[str, Callable[[], None]]]) -> None:
        """Show a notice, or change the one with this name."""
        self._notices[name] = (icon, text, actions)
        self._build()

    def dismiss(self, name: str) -> None:
        """Take a notice away."""
        if self._notices.pop(name, None):
            self._build()

    def _build(self) -> None:
        clear(self._layout)
        for icon, text, actions in self._notices.values():
            line = row(IconWidget(icon, 16), spacing=10, margins=(12, 9, 12, 9))
            line.addWidget(label(text, wraps=True), 1)
            for title, action in actions:
                line.addWidget(button(title, action))
            self._layout.addWidget(card(line))
        self.setVisible(bool(self._notices))
