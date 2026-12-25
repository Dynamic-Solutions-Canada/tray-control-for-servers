"""A server's containers on its page: one box per compose stack, which opens."""

from PySide6.QtCore import QSignalBlocker, Signal
from PySide6.QtGui import QActionGroup, QPainter
from PySide6.QtWidgets import QFrame, QLineEdit, QMenu, QSizePolicy, QVBoxLayout, QWidget

from .actions import container_entries, open_log
from .core import Core
from .icons import icon
from .operation_view import OperationView
from .style import style
from .texts import t
from .widgets import Clickable, ElidedLabel, IconButton, IconWidget, card, clear, column, label, menu_button, row

_SHOWS = ("all", "failing", "updates", "stopped")
_SORTS = ("status", "name", "updates")


class StackFilterBar(QWidget):
    """Search, what to show and in which order, and opening or closing all of them."""

    changed = Signal()
    all_toggled = Signal()

    def __init__(self, core: Core):
        super().__init__()
        self._core = core
        self.show_only = "all"
        self._search = QLineEdit()
        self._search.setClearButtonEnabled(True)
        self._search_icon = self._search.addAction(icon("search", style.secondary), QLineEdit.ActionPosition.TrailingPosition)
        self._search.textChanged.connect(lambda _text: self.changed.emit())
        self._menu = IconButton("filter", "", self._open_menu)
        self._toggle = IconButton("expand", "", self.all_toggled.emit)
        line = row(self._search, spacing=4)
        line.addWidget(self._menu)
        line.addWidget(self._toggle)
        self.setLayout(line)

    @property
    def text(self) -> str:
        """What is searched for."""
        return self._search.text().strip()

    @property
    def is_active(self) -> bool:
        """Whether something may be hidden."""
        return bool(self.text) or self.show_only != "all"

    def clear(self) -> None:
        """Look for nothing, as for another server."""
        with QSignalBlocker(self._search):
            self._search.clear()
        self.show_only = "all"

    def refresh(self, are_all_open: bool) -> None:
        """Say what the buttons stand for now, in the current language and colours."""
        self._search.setPlaceholderText(t("stacks.search"))
        self._search.setAccessibleName(t("stacks.search"))
        self._search_icon.setIcon(icon("search", style.secondary))
        self._toggle.set_icon("collapse" if are_all_open else "expand")
        self._toggle.set_tooltip(t("stacks.collapse-all" if are_all_open else "stacks.expand-all"))
        # The menu hides which filter is on, so its icon has to say that one is.
        is_filtered = self.show_only != "all"
        self._menu.color = "accent" if is_filtered else None
        self._menu.set_tooltip(f"{t('stacks.menu')}  ·  {t(f'stacks.show-{self.show_only}')}" if is_filtered else t("stacks.menu"))
        self._menu.update()

    def _open_menu(self) -> None:
        menu = QMenu(self)
        shows = QActionGroup(menu)
        for name in _SHOWS:
            action = menu.addAction(t(f"stacks.show-{name}"))
            action.setCheckable(True)
            action.setChecked(name == self.show_only)
            action.triggered.connect(lambda _checked, name=name: self._show_only(name))
            shows.addAction(action)
        menu.addSeparator()
        sorts = QActionGroup(menu)
        for name in _SORTS:
            action = menu.addAction(t(f"stacks.sort-{name}"))
            action.setCheckable(True)
            action.setChecked(name == self._core.settings["stackSort"])
            action.triggered.connect(lambda _checked, name=name: self._core.change_settings(stackSort=name))
            sorts.addAction(action)
        menu.popup(self._menu.mapToGlobal(self._menu.rect().bottomLeft()))

    def _show_only(self, name: str) -> None:
        self.show_only = name
        self.changed.emit()


class DockerStacks(QWidget):
    """The stacks, open where a container fails or an action shows until the user says otherwise."""

    open_changed = Signal()

    def __init__(self, core: Core, filters: StackFilterBar):
        super().__init__()
        self._core = core
        self._filters = filters
        self._alias = ""
        self._opened: dict[str, bool] = {}
        # The same during a search, which opens the stacks with a match inside. Kept apart, so that ending the search
        # brings back how the list was, and forgotten when the text changes.
        self._opened_in_search: dict[str, bool] = {}
        self._searched = ""
        self._page: dict = {}
        self._operations: dict[str, OperationView] = {}
        self._layout = QVBoxLayout(self)
        self._layout.setContentsMargins(0, 0, 0, 0)
        self._layout.setSpacing(4)

    def show_page(self, page: dict) -> None:
        """Show a server's containers."""
        if page["alias"] != self._alias:
            self._alias = page["alias"]
            self._opened.clear()
        if self._filters.text != self._searched:
            self._searched = self._filters.text
            self._opened_in_search.clear()
        self._page = page
        self._build()

    def show_progress(self, operations: list[dict]) -> None:
        """Show how far what is being done is, without building anything again."""
        for operation in operations:
            if view := self._operations.get(operation["stack"]):
                view.show_progress(operation)

    @property
    def are_all_open(self) -> bool:
        """Whether every stack that is shown is open."""
        stacks = self._page["docker"]["stacks"] if self._page else []
        return bool(stacks) and all(self._is_open(stack) for stack in stacks)

    def toggle_all(self) -> None:
        """Open every stack that is shown, or close them when they all are open."""
        is_open = not self.are_all_open
        for stack in self._page["docker"]["stacks"]:
            self._choices[stack["id"]] = is_open
        self._build()

    @property
    def _choices(self) -> dict[str, bool]:
        return self._opened_in_search if self._searched else self._opened

    def _is_open(self, stack: dict) -> bool:
        return self._choices.get(stack["id"], stack["startsOpen"])

    def _build(self) -> None:
        clear(self._layout)
        self._operations.clear()
        docker = self._page["docker"]
        for operation in docker["looseOperations"]:
            self._layout.addWidget(self._operation(operation))
        for message in (docker["note"], docker["message"]):
            if message:
                self._layout.addWidget(card(row(label(message, is_quiet=True, wraps=True), margins=(14, 12, 14, 12))))
        for stack in docker["stacks"]:
            if stack["heading"]:
                heading = label(stack["heading"], "caption")
                heading.setContentsMargins(2, 4 if self._layout.count() == 0 else 10, 0, 2)
                self._layout.addWidget(heading)
            self._layout.addWidget(self._stack(stack))
        self.open_changed.emit()

    def _operation(self, operation: dict) -> OperationView:
        view = OperationView(operation, lambda: self._core.send("closeResult", alias=self._alias, stack=operation["stack"]))
        self._operations[operation["stack"]] = view
        return view

    def _stack(self, stack: dict) -> QFrame:
        is_open = self._is_open(stack)
        header = Clickable(f"{stack['name']}, {stack['summary']}")
        header.clicked.connect(lambda: self._toggle(stack))
        line = row(spacing=8, margins=(16, 9, 14, 9))
        line.addWidget(IconWidget("stack", is_quiet=True))
        line.addSpacing(4)
        line.addWidget(ElidedLabel(stack["name"], "strong"), 1)
        if stack["icon"] != "none":
            line.addWidget(IconWidget(stack["icon"], 14))
        line.addWidget(label(stack["summary"], "caption"))
        line.addWidget(self._menu(stack["name"], stack["actions"], stack["id"], {"stack": stack["id"]}))
        line.addWidget(IconWidget("chevron-up" if is_open else "chevron-down", 12))
        header.setLayout(line)

        content = column(header)
        if is_open:
            rows = column(spacing=8, margins=(16, 14, 14, 16))
            content.addWidget(_Line())
            if stack["operation"]:
                rows.addWidget(self._operation(stack["operation"]))
            if stack["folder"]:
                rows.addWidget(ElidedLabel(stack["folder"], "caption"))
            for container in stack["containers"]:
                rows.addWidget(self._container(container, stack["id"]))
            content.addLayout(rows)
        return card(content)

    def _toggle(self, stack: dict) -> None:
        self._choices[stack["id"]] = not self._is_open(stack)
        self._build()

    def _container(self, container: dict, stack: str) -> QWidget:
        """Its icon, its name over its image, what it is doing, its log, and what can be done to it."""
        names = QWidget()
        names.setLayout(column(ElidedLabel(container["name"]), ElidedLabel(container["image"], "caption")))
        states = QWidget()
        states_column = column(spacing=2)
        states_column.addLayout(_state(container["stateText"], "problem" if container["hasProblem"] else None))
        if container["hasUpdate"]:
            states_column.addLayout(_state(t("docker.update-available"), "update"))
        states.setLayout(states_column)
        for part in (names, states):
            part.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        line = row(spacing=0)
        line.addWidget(IconWidget("container", is_quiet=True))
        line.addSpacing(12)
        line.addWidget(names, 3)
        line.addSpacing(12)
        line.addWidget(states, 2)
        line.addSpacing(12)
        line.addWidget(IconButton("file", t("docker.logs-name", name=container["fullName"]), lambda: self._open_log(container["id"])))
        line.addWidget(self._menu(container["fullName"], container["actions"], stack, {"container": container["id"]}))
        result = QWidget()
        result.setLayout(line)
        return result

    def _menu(self, name: str, actions: list[dict], stack: str, target: dict) -> QWidget:
        """The three dots, or as much room where nothing can be done, so that everything stays aligned."""
        if not actions:
            room = QWidget()
            room.setFixedWidth(28)
            return room

        def open_stack() -> None:
            self._opened[stack] = self._opened_in_search[stack] = True  # where the progress shows

        entries = container_entries(self._core, self, self._alias, actions, target, open_stack)
        return menu_button(t("row.menu-name", name=name), lambda: entries)

    def _open_log(self, container: str) -> None:
        open_log({"alias": self._alias, "isThisPc": self._page["isThisPc"]}, container, self)


class _Line(QFrame):
    """Between a stack's header and its containers."""

    def __init__(self):
        super().__init__()
        self.setFixedHeight(1)

    def paintEvent(self, event) -> None:
        QPainter(self).fillRect(self.rect(), style.line)


def _state(text: str, icon_name: str | None):
    """What a container is doing. Long wordings wrap, so none is cut off."""
    line = row(spacing=6)
    if icon_name:
        line.addWidget(IconWidget(icon_name, 12))
    line.addWidget(label(text, "caption", wraps=True), 1)
    return line
