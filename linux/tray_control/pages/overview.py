"""All servers, with everything that changes the list."""

from PySide6.QtCore import Signal
from PySide6.QtWidgets import QFrame, QWidget

from ..actions import open_file
from ..core import Core
from ..layout_picker import LayoutPicker
from ..server_list import ServerList
from ..texts import t
from ..widgets import button, card, clear, column, label, row
from .page import Page, section


class OverviewPage(Page):
    """The list, and the way to the SSH config it comes from."""

    add_requested = Signal()

    def __init__(self, core: Core):
        super().__init__()
        self._core = core
        self._heading = section(is_first=True)
        self._layouts = LayoutPicker(core)
        self.list = ServerList(core, can_change=True)
        header = row(spacing=8)
        header.addWidget(self._heading)
        header.addStretch(1)
        header.addWidget(self._layouts)
        self._card: QFrame = card(column(self.list, margins=(6, 6, 6, 6)))
        self._buttons = row(spacing=8)
        self._note = label(kind="caption", wraps=True)
        self.content.addLayout(header)
        self.content.addWidget(self._card)
        self.content.addWidget(self._note)
        self.content.addSpacing(8)
        self.content.addLayout(self._buttons)
        self.content.addWidget(QWidget(), 1)

    def show_list(self) -> None:
        """Show the core's list as it is now."""
        self._fit_card()
        self.list.refresh()
        self._layouts.refresh()

    def _fit_card(self) -> None:
        """Tiles are cards themselves, so there is none around them."""
        has_card = self._core.settings.get("layout") != "tiles"
        if self._card.property("card") != has_card:
            self._card.setProperty("card", has_card)
            self._card.style().unpolish(self._card)
            self._card.style().polish(self._card)
            edge = 6 if has_card else 0
            self._card.layout().setContentsMargins(edge, edge, edge, edge)

    def refresh(self) -> None:
        self.title.setText(t("nav.overview"))
        self._heading.setText(t("nav.servers"))
        self._note.setText(t("overview.note"))
        clear(self._buttons)
        self._buttons.addWidget(button(t("nav.add"), self.add_requested.emit, "add", is_primary=True))
        self._buttons.addWidget(button(t("overview.open-config"), lambda: open_file(self._core.config_path), "file"))
        self._buttons.addStretch(1)
        self._fit_card()
        self.list.rebuild()
        self._layouts.refresh()
