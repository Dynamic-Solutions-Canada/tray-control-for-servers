"""Choosing how servers are shown, right on the views it changes. The popup and Overview share one choice."""

from PySide6.QtWidgets import QButtonGroup, QHBoxLayout, QWidget

from .core import Core
from .texts import t
from .widgets import IconButton

_LAYOUTS = ("graphs", "bars", "boxes", "tiles")


class LayoutPicker(QWidget):
    """A small button for each layout."""

    def __init__(self, core: Core):
        super().__init__()
        self._core = core
        self._buttons: dict[str, IconButton] = {}
        group = QButtonGroup(self)
        line = QHBoxLayout(self)
        line.setContentsMargins(0, 0, 0, 0)
        line.setSpacing(2)
        for name in _LAYOUTS:
            choice = IconButton(name, "", lambda name=name: core.change_settings(layout=name), icon_size=14)
            choice.setFixedWidth(32)
            choice.setCheckable(True)
            group.addButton(choice)
            line.addWidget(choice)
            self._buttons[name] = choice

    def refresh(self) -> None:
        """Show the choice, in the current language. Without servers there is nothing to choose for."""
        self.setAccessibleName(t("layout.title"))
        self.setVisible(bool(self._core.list["rows"]))
        for name, choice in self._buttons.items():
            choice.set_tooltip(t(f"layout.{name}"))
            choice.setChecked(name == self._core.settings.get("layout"))
