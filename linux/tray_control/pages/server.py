"""One server: how it is, its last minute, its storage, its containers and its SSH config entry."""

from datetime import datetime

from PySide6.QtCore import QLocale, QSize, Qt, QTimer, Signal
from PySide6.QtWidgets import QFrame, QGridLayout, QSizePolicy, QVBoxLayout, QWidget

from ..actions import open_file, open_terminal
from ..core import Core
from ..dialogs import delete_server, edit_server, update_containers
from ..graphs import CapacityBar, HistoryGraph, LineKey, UsageGraph
from ..server_list import FIGURES
from ..stacks import DockerStacks, StackFilterBar
from ..texts import t
from ..widgets import ElidedLabel, IconWidget, StatusBadge, button, card, clear, column, label, row
from .page import Page, section

_SEARCH_PAUSE = 150
_WIDEST_NAME = 380  # nearly half, so that the pictures beside the names stay long enough to compare
_DISKS_AT_FIRST = 6
_RATE_WIDTH = 72  # enough for any rate, so that the graphs keep their width


class _UsageCard(QFrame):
    """A figure with a large graph. Its captions double as the key to the lines."""

    def __init__(self, name: str, detail: dict):
        super().__init__()
        self.setProperty("card", True)
        self.setToolTip(f"<qt>{t(f'usage.{name}-tip')}</qt>")
        self._value = label(kind="strong")
        self._level = ElidedLabel(kind="caption", align=Qt.AlignmentFlag.AlignRight)
        self._graph = UsageGraph()
        self._first = ElidedLabel(kind="caption")
        self._second = ElidedLabel(kind="caption")
        top = row(IconWidget(name, is_quiet=True), label(t(f"usage.{name}"), "caption"), spacing=8)
        top.addWidget(self._level, 1)
        top.addWidget(self._value)
        key = row(spacing=6)
        self._first_key, self._second_key = LineKey(is_dashed=False), LineKey(is_dashed=True)
        for part in (self._first_key, self._first, self._second_key, self._second):
            key.addWidget(part)
        key.addStretch(1)
        self.setLayout(column(top, self._graph, key, spacing=6, margins=(14, 10, 14, 12)))
        self.show_detail(detail)

    def show_detail(self, detail: dict) -> None:
        """Show new values."""
        self._value.setText(detail["value"])
        self._level.set_text(f"{detail['level']}  ·" if detail["level"] else "")
        self._first.set_text(detail["caption"])
        self._second.set_text(detail["secondCaption"] or "")
        for part in (self._first_key, self._second_key, self._second):
            part.setVisible(detail["secondCaption"] is not None)  # one line needs no key
        self._graph.show_card(detail)


class _DiskLine:
    """A disk's parts in the list of them, for one line of its grid."""

    def __init__(self, disk: dict, grid: QGridLayout, line: int):
        self.id = disk["id"]
        self._name = label(disk["name"])
        self._detail = ElidedLabel(disk["detail"], kind="caption")
        title = QWidget()
        title.setLayout(row(IconWidget("disk", is_quiet=True), self._name, spacing=8))
        title.layout().addWidget(self._detail, 1)
        title.setMaximumWidth(_WIDEST_NAME)
        title.setToolTip(disk["tip"])
        self._graph = HistoryGraph(20, fill=0.18)
        self._graph.setMinimumWidth(64)
        self._percent = label(kind="strong")
        self._read, self._write = label(kind="caption"), label(kind="caption")
        for i, part in enumerate((title, self._graph, self._percent, self._read, self._write)):
            grid.addWidget(part, line, i)
        self.show_disk(disk)

    def show_disk(self, disk: dict) -> None:
        """Show new figures."""
        self._name.setAccessibleName(disk["summary"])
        self._graph.show_values(disk["values"], disk["percent"])
        self._percent.setText(disk["percentText"])
        self._read.setText(disk["read"])
        self._write.setText(disk["write"])


class ServerPage(Page):
    """Follows whichever server the core says is open."""

    renamed = Signal(str)
    """The user gave the open server another SSH name."""

    def __init__(self, core: Core):
        super().__init__()
        self._core = core
        self._page: dict | None = None
        self._cards: list[_UsageCard] = []
        self._shown: dict[str, object] = {}
        self._disks: list[dict] = []
        self._disk_lines: list[_DiskLine] = []
        self._shows_all_disks = False

        self._status = _Section(self.content)
        self._usage = _Section(self.content)
        self._disk_list = _Section(self.content)
        self._storage = _Section(self.content)
        self._docker_heading = section()
        self._filters = StackFilterBar(core)
        self._stacks = DockerStacks(core, self._filters)
        self._tools = row(spacing=8)
        self._tools.addWidget(self._filters, 1)
        self._update_place = row()
        self._update_place.setAlignment(Qt.AlignmentFlag.AlignRight)  # also when there is nothing to search beside it
        self._tools.addLayout(self._update_place)
        self._docker = QWidget()
        docker = column(self._docker_heading, self._tools, self._stacks, spacing=8)
        self._docker.setLayout(docker)
        self.content.addWidget(self._docker)
        self._checks = _Section(self.content)
        self._connection = _Section(self.content)
        self._end = _Section(self.content)
        self.content.addStretch(1)

        # A pause in typing, so that the list isn't built again for every letter.
        self._search_timer = QTimer(self)
        self._search_timer.setSingleShot(True)
        self._search_timer.setInterval(_SEARCH_PAUSE)
        self._search_timer.timeout.connect(self._ask)
        self._filters.changed.connect(self._search_timer.start)
        self._filters.all_toggled.connect(self._stacks.toggle_all)
        self._stacks.open_changed.connect(lambda: self._filters.refresh(self._stacks.are_all_open))

    @property
    def alias(self) -> str | None:
        """The server that is shown."""
        return self._page["alias"] if self._page else None

    def open(self, alias: str) -> None:
        """Show another server."""
        if alias != self.alias:
            self._filters.clear()
            self._core.open_page(alias)

    def close_page(self) -> None:
        """The user went to another page."""
        self._page = None
        self._core.close_page()

    def _ask(self) -> None:
        if self._page is not None:
            self._core.open_page(self._page["alias"], self._filters.text, self._filters.show_only)

    # Showing

    def show_page(self, page: dict) -> None:
        """Show what the core says about the server, building only what changed."""
        if self._page is None or page["alias"] != self._page["alias"]:
            self._shown.clear()
            self._shows_all_disks = False
            self.scroll.verticalScrollBar().setValue(0)
        self._page = page
        self.title.setText(page["name"])
        self._show_part("status", [page[key] for key in ("name", "isThisPc", "state", "stateText", "needsAttention", "detail")], self._build_status)
        self._show_part("usage", [page["state"], page["asksLinkSpeed"]], self._build_usage)
        self._show_cards(page["cards"])
        self._show_disks(page["disks"])
        self._show_part("storage", page["storage"], self._build_storage)
        self._show_part("docker", page["docker"], self._build_docker)
        self._show_part("connection", page["connection"], self._build_connection)

    def refresh(self) -> None:
        self._shown.clear()
        if self._page is not None:
            self.show_page(self._page)

    def show_reading(self, reading: dict) -> None:
        """Show the latest figures of the server."""
        if self._page is None or reading["alias"] != self._page["alias"]:
            return
        if reading["cards"] is not None:
            self._show_cards(reading["cards"])
        if reading["disks"] is not None:
            self._show_disks(reading["disks"])
        if reading["operations"] is not None:
            self._stacks.show_progress(reading["operations"])

    def _show_part(self, name: str, content: object, build) -> None:
        if name not in self._shown or self._shown[name] != content:
            self._shown[name] = content
            build()

    def _show_cards(self, details: list[dict]) -> None:
        for shown, detail in zip(self._cards, details, strict=False):
            shown.show_detail(detail)

    def _show_disks(self, disks: list[dict]) -> None:
        """Show the disks' figures, building the list only when a disk or what is known about it changed."""
        self._disks = disks
        self._show_part("disks", [[disk[key] for key in ("id", "name", "detail", "tip")] for disk in disks], self._build_disks)
        for line, disk in zip(self._disk_lines, disks, strict=False):
            line.show_disk(disk)

    def _build_disks(self) -> None:
        disks = self._disks
        self._disk_lines = []
        self._disk_list.start(t("disks.title"), is_shown=bool(disks))
        if not disks:
            return
        grid = QGridLayout()
        grid.setHorizontalSpacing(12)
        grid.setVerticalSpacing(12)
        grid.setColumnStretch(1, 1)
        grid.setColumnMinimumWidth(2, 44)
        for i, heading in ((1, "busy"), (3, "read"), (4, "write")):
            grid.addWidget(label(t(f"disks.{heading}"), "caption"), 0, i)
        grid.setColumnMinimumWidth(3, _RATE_WIDTH)
        grid.setColumnMinimumWidth(4, _RATE_WIDTH)
        shown = disks if self._shows_all_disks else disks[:_DISKS_AT_FIRST]
        self._disk_lines = [_DiskLine(disk, grid, i) for i, disk in enumerate(shown, start=1)]
        content = column(grid, spacing=12, margins=(16, 14, 16, 14))
        if len(disks) > _DISKS_AT_FIRST:
            text = t("disks.show-fewer") if self._shows_all_disks else t("disks.show-all", count=len(disks))
            more = row(button(text, self._toggle_disks))
            more.addStretch(1)
            content.addLayout(more)
        self._disk_list.add(card(content))

    def _toggle_disks(self) -> None:
        self._shows_all_disks = not self._shows_all_disks
        self._build_disks()

    def _build_status(self) -> None:
        page = self._page
        self._status.start(t("server.status"), is_first=True)
        texts = column(label(page["stateText"], "strong"), spacing=2)
        if page["detail"]:
            texts.addWidget(label(page["detail"], "caption", wraps=True))
        line = row(StatusBadge(page), spacing=16, margins=(16, 14, 16, 14))
        line.addLayout(texts, 1)
        if page["state"] == "failed":
            line.addWidget(button(t("server.retry"), lambda: self._core.send("retry", alias=page["alias"])))
        line.addWidget(button(t("server.terminal"), lambda: open_terminal(page, self), "terminal"))
        self._status.add(card(line))

        self._end.start()
        is_this = page["isThisPc"]
        self._end.layout.addSpacing(16)
        self._end.add_line(
            button(t("this-pc.hide" if is_this else "server.remove"), self._remove),
            label(t("this-pc.hide-note" if is_this else "server.remove-note"), "caption"),
        )

    def _build_usage(self) -> None:
        page = self._page
        self._cards = []
        self._usage.start(t("server.usage"), is_shown=page["state"] == "online")
        if page["state"] != "online":
            return
        grid = QGridLayout()
        grid.setSpacing(8)
        for i, (name, detail) in enumerate(zip(FIGURES, page["cards"], strict=True)):
            shown = _UsageCard(name, detail)
            shown.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
            self._cards.append(shown)
            grid.addWidget(shown, i // 2, i % 2)
        self._usage.layout.addLayout(grid)
        if page["asksLinkSpeed"]:
            self._usage.add_line(
                button(t("server.link-speed-enter"), lambda: self._edit(start_at_link_speed=True)),
                label(t("server.link-speed-ask"), "caption", wraps=True),
            )

    def _build_storage(self) -> None:
        partitions = self._page["storage"]
        self._storage.start(t("disk.title"), is_shown=bool(partitions))
        if not partitions:
            return
        # One grid for all: the paths are as wide as the longest, up to nearly half, and the bars get the rest.
        grid = QGridLayout()
        grid.setContentsMargins(16, 14, 16, 14)
        grid.setHorizontalSpacing(12)
        grid.setVerticalSpacing(12)
        grid.setColumnStretch(1, 1)
        grid.setColumnMinimumWidth(2, 44)
        for i, partition in enumerate(partitions):
            name = row(IconWidget(partition["icon"], is_quiet=True), spacing=8)
            path = ElidedLabel(partition["path"], most_lines=3)
            path.setMaximumWidth(_WIDEST_NAME)
            path.setAccessibleName(f"{partition['summary']}, {partition['space']}")
            name.addWidget(path, 1)
            if partition["isNearlyFull"]:
                name.addWidget(IconWidget("problem", 14))  # after the path, so that all paths line up
            bar = CapacityBar(QSize(0, 4), is_lying=True)
            bar.setMinimumWidth(64)
            bar.set_percent(partition["percent"])
            grid.addLayout(name, i, 0)
            grid.addWidget(bar, i, 1)
            grid.addWidget(label(partition["percentText"], "strong"), i, 2)
            grid.addWidget(label(partition["space"], "caption"), i, 3)
        self._storage.add(card(grid))

    def _build_docker(self) -> None:
        page, docker = self._page, self._page["docker"]
        self._docker.setVisible(docker is not None)
        self._checks.start(is_shown=docker is not None and docker["hasContainers"])
        if docker is None:
            return
        self._docker_heading.setText(t("docker.title"))
        self._filters.setVisible(docker["hasFilter"])
        clear(self._update_place)
        if docker["updates"]:
            self._update_place.addWidget(button(t("update.button"), lambda: update_containers(self, self._core, page)))
        self._stacks.show_page(page)

        note = docker["checksNote"]
        if note is None and docker["checkedAt"]:
            checked = datetime.fromisoformat(docker["checkedAt"]).astimezone()
            note = t("docker.checked", time=QLocale.system().toString(checked.replace(tzinfo=None), QLocale.FormatType.ShortFormat))
        parts: list[QWidget] = []
        if docker["canCheck"]:
            parts.append(button(t("docker.check"), lambda: self._core.send("checkImages", alias=page["alias"])))
        self._checks.add_line(*parts, label(note or "", "caption"))

    def _build_connection(self) -> None:
        connection = self._page["connection"]
        self._connection.start(t("server.connection"), is_shown=connection is not None)
        if connection is None:
            return
        grid = QGridLayout()
        grid.setHorizontalSpacing(24)
        grid.setVerticalSpacing(8)
        grid.setColumnStretch(1, 1)
        for i, detail in enumerate(connection["details"]):
            grid.addWidget(label(detail["label"], is_quiet=True), i, 0, Qt.AlignmentFlag.AlignTop)
            grid.addWidget(label(detail["value"], wraps=True, is_selectable=True), i, 1)
        content = column(grid, spacing=14, margins=(16, 14, 16, 14))
        if connection["note"]:
            content.addWidget(label(connection["note"], "caption", wraps=True))
        buttons = row(button(t("server.edit"), self._edit, "edit"), spacing=8)
        if connection["canEdit"]:
            buttons.addWidget(button(t("server.delete"), lambda: delete_server(self, self._core, self._page["alias"]), "delete"))
        buttons.addWidget(button(t("server.open-file"), lambda: open_file(connection["filePath"])))
        buttons.addStretch(1)
        content.addLayout(buttons)
        self._connection.add(card(content))

    # Acting

    def _edit(self, start_at_link_speed: bool = False) -> None:
        alias = self._page["alias"]
        if server := next((s for s in self._core.list["rows"] if s["alias"] == alias), None):
            saved = edit_server(self, self._core, server, start_at_link_speed)
            if saved and saved != alias:
                self.renamed.emit(saved)

    def _remove(self) -> None:
        if self._page["isThisPc"]:
            self._core.change_settings(showThisPc=False)
        else:
            self._core.send("remove", alias=self._page["alias"])


class _Section(QWidget):
    """A part of the page that is built again as a whole."""

    def __init__(self, into: QVBoxLayout):
        super().__init__()
        self.layout = QVBoxLayout(self)
        self.layout.setContentsMargins(0, 0, 0, 0)
        self.layout.setSpacing(8)
        into.addWidget(self)

    def start(self, heading: str = "", is_shown: bool = True, is_first: bool = False) -> None:
        """Empty it, and begin with its heading."""
        clear(self.layout)
        self.setVisible(is_shown)
        if heading:
            self.layout.addWidget(section(heading, is_first))

    def add(self, part: QWidget) -> None:
        """Add a part of the full width."""
        self.layout.addWidget(part)

    def add_line(self, *parts: QWidget) -> None:
        """Add parts beside each other, the last of which gets the room that is left."""
        line = row(*parts[:-1], spacing=12)
        line.addWidget(parts[-1], 1)
        self.layout.addLayout(line)
