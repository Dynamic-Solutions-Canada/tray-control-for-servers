"""This computer and the servers in a list, in the layout the user chose. The popup and Overview both show it."""

from collections.abc import Callable

from PySide6.QtCore import QMimeData, QPoint, QRect, QSize, Qt, QTimer, Signal
from PySide6.QtGui import QDrag, QFontMetrics, QPainter, QPen
from PySide6.QtWidgets import QApplication, QFrame, QGridLayout, QHBoxLayout, QLabel, QSizePolicy, QVBoxLayout, QWidget

from .actions import open_terminal
from .core import Core
from .graphs import CapacityBar, HistoryBars, HistoryGraph
from .style import font, style
from .texts import t
from .widgets import Clickable, ElidedLabel, IconButton, IconWidget, StatusDot, TileLayout, clear, column, label, menu_button, row

FIGURES = ("cpu", "memory", "disk", "network")

_NAME_SHARE, _FIGURES_SHARE = 145, 325  # the table's columns
_TABLE_SPACING = 12
_EDGE = 10
_NARROWEST_TILE = 230
_DRAG_TYPE = "application/x-tray-control-server"


def _is_table(layout: str) -> bool:
    return layout in ("graphs", "bars")


# Figures


class _Figure(QWidget):
    """One of a server's figures: a text, and a picture that each layout draws and arranges in its own way."""

    def __init__(self, name: str, layout: str):
        super().__init__()
        self._explanation = t(f"usage.{name}-tip")
        self._label = t(f"usage.{name}")
        self._layout = layout
        align = Qt.AlignmentFlag.AlignHCenter if layout == "tiles" else Qt.AlignmentFlag.AlignLeft
        self._percent = ElidedLabel(kind="strong", align=align)
        self._rate = ElidedLabel(align=align)
        self._rate.setFont(font("caption"))  # in full colour, as it stands in for a percentage
        self.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)

        if layout == "bars":
            self._picture = HistoryBars(30)
            texts = QWidget()
            texts.setLayout(column(self._percent, self._rate))
            texts.setFixedWidth(QFontMetrics(font("caption")).horizontalAdvance("888 MB/s") + 2)  # so the bars keep their width
            line = row(self._picture, spacing=6)
            line.addWidget(texts, alignment=Qt.AlignmentFlag.AlignVCenter)
            self.setLayout(line)
        elif layout == "boxes":
            self._picture = HistoryGraph(50, fill=0.35, radius=4)
            grid = QGridLayout(self)
            grid.setContentsMargins(0, 0, 0, 0)
            box = QFrame()
            box.setProperty("inset", True)
            grid.addWidget(box, 0, 0)
            grid.addWidget(self._picture, 0, 0)
            name_label = ElidedLabel(t(f"usage.{name}"))
            name_label.setFont(font("caption"))  # in full colour, as it is on a graph
            texts = column(name_label, self._percent, self._rate, margins=(7, 5, 5, 0))
            texts.addStretch(1)
            grid.addLayout(texts, 0, 0)
        elif layout == "tiles":
            self._picture = CapacityBar(QSize(20, 56))
            middle = column(self._percent, self._rate)
            middle.addSpacing(4)
            middle.addWidget(self._picture, alignment=Qt.AlignmentFlag.AlignHCenter)
            middle.addSpacing(4)
            middle.addWidget(ElidedLabel(t(f"usage.{name}-short"), "caption", align=align))
            self.setLayout(middle)
        else:
            self._picture = HistoryGraph(16, fill=0.18)
            self.setLayout(column(self._percent, self._rate, self._picture, spacing=2))
        if layout in ("graphs", "tiles"):
            # Both kinds of text take the same height, so the pictures in a row line up.
            self._rate.setFixedHeight(self._percent.sizeHint().height())

    def show_figure(self, figure: dict) -> None:
        """Show its latest value."""
        percent, text, rate = figure["percent"], figure["percentText"], figure["rate"]
        if isinstance(self._picture, CapacityBar):
            self._picture.set_percent(percent)
        else:
            self._picture.show_values(figure["values"], percent)

        # There is room for one text, so the rate only stands in for a percentage that isn't known.
        self._percent.set_text(text or "")
        self._percent.setVisible(text is not None or rate is None)
        self._rate.set_text(rate or "")
        self._rate.setVisible(text is None and rate is not None)
        self.setToolTip(_wrapped("\n".join(part for part in (figure["details"], self._explanation) if part)))
        self.setAccessibleName(f"{self._label} {text or rate or ''}")


def _wrapped(text: str) -> str:
    """A tooltip as rich text, which wraps; plain ones become one long line."""
    escaped = text.replace("&", "&amp;").replace("<", "&lt;").replace("\n", "<br>")
    return f"<qt>{escaped}</qt>"


# Rows


class ServerRow(Clickable):
    """One server: its name with a dot, its buttons, and its figures or, in their place, what its state is."""

    dragging = Signal(bool)
    """The user began or ended dragging it. It must not be deleted in between."""

    def __init__(self, server: dict, layout: str, on_open: Callable[[dict], None], on_launched: Callable[[], None], menu: IconButton | None):
        name, summary = server["name"], server["summary"]
        super().__init__(
            ", ".join(part for part in (name, server["stateText"], summary) if part),
            "\n".join(part for part in (t("row.details-tip", name=name), summary) if part),
            rest="card" if layout == "tiles" else None,
        )
        self.server = server
        self.menu = menu
        self.can_be_dragged = False
        self._figures: list[_Figure] = []
        self.clicked.connect(lambda: on_open(self.server))

        def terminal() -> None:
            if open_terminal(self.server, self.window()):
                on_launched()

        is_table = _is_table(layout)
        buttons = row()
        if not is_table:
            buttons.addLayout(_marks(server["badges"], spacing=5))
            buttons.addSpacing(4)
        buttons.addWidget(IconButton("terminal", t("row.terminal-name", name=name), terminal))
        if menu is not None:
            buttons.addWidget(menu)

        name_line = QHBoxLayout()
        name_line.setSpacing(8)
        name_line.addWidget(StatusDot(server))
        name_line.addWidget(ElidedLabel(name, "strong", most_lines=2 if is_table else 1), 1)
        name_line.addLayout(buttons)

        names = QWidget()
        names.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        names_column = column(name_line, spacing=1)
        if is_table and server["note"]:
            note = _marks(server["note"], spacing=6)
            note.setContentsMargins(16, 0, 0, 2)  # under the name, past its dot
            names_column.addLayout(note)
        names.setLayout(names_column)

        details = self._build_details(server, layout)
        if is_table:
            # Only the figures keep a distance to the lines above and below: a note then makes few rows higher.
            details.setContentsMargins(0, 7, 0, 7)
            line = row(spacing=8, margins=(_EDGE, 0, _EDGE, 0))
            line.addWidget(names, _NAME_SHARE, Qt.AlignmentFlag.AlignVCenter)
            line.addWidget(details, _FIGURES_SHARE, Qt.AlignmentFlag.AlignVCenter)
            self.setLayout(line)
        else:
            stacked = column(names, details, spacing=3, margins=(_EDGE, 5, _EDGE, 10))
            stacked.addStretch(1)
            self.setLayout(stacked)

    def _build_details(self, server: dict, layout: str) -> QWidget:
        if server["figures"] is None:
            return label(server["stateLine"], "caption", wraps=True)
        details = QWidget()
        details.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        line = row(spacing=_TABLE_SPACING if _is_table(layout) else 6)
        for name in FIGURES:
            figure = _Figure(name, layout)
            self._figures.append(figure)
            line.addWidget(figure, 1)
        details.setLayout(line)
        self.show_figures(server["figures"])
        return details

    def show_figures(self, figures: list[dict]) -> None:
        """Show a new reading, without rebuilding anything."""
        for shown, figure in zip(self._figures, figures, strict=False):
            shown.show_figure(figure)

    def mouseMoveEvent(self, event) -> None:
        moved = (event.position().toPoint() - self._pressed_at).manhattanLength()
        if self._is_pressed and self.can_be_dragged and moved >= QApplication.startDragDistance():
            self._is_pressed = False
            self.update()
            data = QMimeData()
            data.setData(_DRAG_TYPE, self.server["alias"].encode())
            drag = QDrag(self)
            drag.setMimeData(data)
            drag.setPixmap(self.grab())
            drag.setHotSpot(self._pressed_at)
            self.dragging.emit(True)
            drag.exec(Qt.DropAction.MoveAction)  # returns when it was dropped; everything else goes on until then
            self.dragging.emit(False)


def _marks(marks: list[dict], spacing: int) -> QHBoxLayout:
    """What needs the user, as small icons and texts beside each other."""
    line = row(spacing=spacing)
    for mark in marks:
        if mark["icon"] != "none":
            line.addWidget(IconWidget(mark["icon"], 13))
        text = ElidedLabel(mark["text"], "caption")
        if not mark["canShorten"]:
            text.setMinimumWidth(text.sizeHint().width())
        line.addWidget(text)
    line.addStretch(1)
    return line


def _table_heading() -> QWidget:
    """The figures' labels over their columns."""
    labels = row(spacing=_TABLE_SPACING)
    for name in FIGURES:
        text = ElidedLabel(t(f"usage.{name}"), "caption")
        text.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        labels.addWidget(text, 1)
    line = row(spacing=8, margins=(_EDGE, 2, _EDGE, 4))
    line.addWidget(QWidget(), _NAME_SHARE)
    figures = QWidget()
    figures.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
    figures.setLayout(labels)
    line.addWidget(figures, _FIGURES_SHARE)
    heading = QWidget()
    heading.setLayout(line)
    return heading


# The list


class ServerList(QWidget):
    """The rows, or a message in their place. Where it can be changed, each has a menu and can be dragged."""

    opened = Signal(dict)
    edit_requested = Signal(dict)
    launched = Signal()

    def __init__(self, core: Core, can_change: bool):
        super().__init__()
        self._core = core
        self._can_change = can_change
        self._rows: list[ServerRow] = []
        self._shown: object = None
        self._is_dragging = False
        self._drop: tuple[ServerRow, bool] | None = None
        self._layout = QVBoxLayout(self)
        self._layout.setContentsMargins(0, 0, 0, 0)
        self._layout.setSpacing(2)
        self.setAcceptDrops(can_change)
        self._marker = _DropMarker(self)

    def refresh(self) -> None:
        """Show the core's list. Rows are only built again when something about them other than the figures changed."""
        if self._is_dragging:
            return  # the end of it catches up
        servers = self._core.list["rows"]
        layout = self._core.settings.get("layout", "graphs")
        is_unreadable = self._core.list.get("isConfigUnreadable", False)
        content = (layout, is_unreadable, [{**server, "figures": server["figures"] is not None} for server in servers], t("nav.servers"))
        if content == self._shown:
            for shown, server in zip(self._rows, servers, strict=True):
                shown.server = server
                if server["figures"] is not None:
                    shown.show_figures(server["figures"])
            return
        self._shown = content
        self._build(servers, layout, is_unreadable)

    def rebuild(self) -> None:
        """Build the rows again, such as in new colours."""
        self._shown = None
        self.refresh()

    def _set_dragging(self, is_dragging: bool) -> None:
        if is_dragging:
            self._is_dragging = True
        else:
            QTimer.singleShot(0, self, self._end_drag)  # the row is still handling the mouse

    def _end_drag(self) -> None:
        self._is_dragging = False
        self.refresh()

    def show_reading(self, reading: dict) -> None:
        """Show a server's new figures in its row."""
        for shown in self._rows:
            if shown.server["alias"] == reading["alias"]:
                shown.show_figures(reading["figures"])

    def _build(self, servers: list[dict], layout: str, is_unreadable: bool) -> None:
        focused = next((r.server["alias"] for r in self._rows if r.menu is not None and r.menu.hasFocus()), None)
        clear(self._layout)
        self._rows = []
        if is_unreadable:
            self._layout.addWidget(self._message("list.unreadable"))

        movable = [server for server in servers if not server["isThisPc"]]
        for server in servers:
            menu = self._menu(server, movable) if self._can_change else None
            built = ServerRow(server, layout, self.opened.emit, self.launched.emit, menu)
            built.can_be_dragged = self._can_change and len(movable) > 1 and not server["isThisPc"]
            built.dragging.connect(self._set_dragging)
            self._rows.append(built)
        self._add_rows(layout)

        if not movable and not is_unreadable:
            self._layout.addWidget(self._message("list.empty" if self._can_change else "list.empty-popup"))

        # A change from a row's menu rebuilt the rows, so the button that had the focus is gone.
        for built in self._rows:
            if focused == built.server["alias"] and built.menu is not None:
                built.menu.setFocus()

    def _add_rows(self, layout: str) -> None:
        if layout == "tiles":
            tiles = QWidget()
            arranged = TileLayout(_NARROWEST_TILE)
            tiles.setLayout(arranged)
            for built in self._rows:
                arranged.addWidget(built)
            policy = QSizePolicy(QSizePolicy.Policy.Preferred, QSizePolicy.Policy.Preferred)
            policy.setHeightForWidth(True)
            tiles.setSizePolicy(policy)
            self._layout.addWidget(tiles)
            return

        # A heading over nothing but reasons and addresses would label the wrong thing.
        if _is_table(layout) and any(built.server["figures"] is not None for built in self._rows):
            self._layout.addWidget(_table_heading())
        for i, built in enumerate(self._rows):
            if _is_table(layout) and i > 0:
                self._layout.addWidget(_Divider())
            self._layout.addWidget(built)

    @staticmethod
    def _message(key: str) -> QLabel:
        text = label(t(key), is_quiet=True, wraps=True)
        text.setContentsMargins(_EDGE, 6, _EDGE, 8)
        return text

    # Changing the list

    def _menu(self, server: dict, movable: list[dict]) -> IconButton:
        """This computer always comes first and has nothing to edit, so it can only be hidden."""
        alias = server["alias"]
        if server["isThisPc"]:
            entries = [(t("this-pc.hide"), lambda: self._core.change_settings(showThisPc=False))]
        else:
            place = movable.index(server)

            def move(target: int, is_after: bool) -> Callable[[], None] | None:
                if not 0 <= target < len(movable):
                    return None
                return lambda: self._core.send("move", alias=alias, target=movable[target]["alias"], isAfter=is_after)

            entries = [
                (t("server.edit"), lambda: self.edit_requested.emit(server)),
                (t("row.move-up"), move(place - 1, False)),
                (t("row.move-down"), move(place + 1, True)),
                None,
                (t("server.remove"), lambda: self._core.send("remove", alias=alias)),
            ]
        return menu_button(t("row.menu-name", name=server["name"]), lambda: entries)

    def dragEnterEvent(self, event) -> None:
        if event.mimeData().hasFormat(_DRAG_TYPE) and isinstance(event.source(), ServerRow) and event.source() in self._rows:
            event.acceptProposedAction()

    def dragMoveEvent(self, event) -> None:
        self._drop = self._find_drop(event.position().toPoint())
        if self._drop is not None:
            is_tile = self._core.settings["layout"] == "tiles"
            self._marker.show_at(QRect(self._drop[0].mapTo(self, QPoint(0, 0)), self._drop[0].size()), self._drop[1], is_tile)
        event.acceptProposedAction()

    def dragLeaveEvent(self, event) -> None:
        self._marker.hide()

    def dropEvent(self, event) -> None:
        self._marker.hide()
        alias = bytes(event.mimeData().data(_DRAG_TYPE).data()).decode()
        if self._drop is not None and self._drop[0].server["alias"] != alias:
            self._core.send("move", alias=alias, target=self._drop[0].server["alias"], isAfter=self._drop[1])
        event.acceptProposedAction()

    def _find_drop(self, at: QPoint) -> tuple[ServerRow, bool] | None:
        """The server nearest to the pointer, and whether the pointer is past its middle."""
        candidates = [r for r in self._rows if r.can_be_dragged]
        if not candidates:
            return None

        def middle(candidate: ServerRow) -> QPoint:
            return candidate.mapTo(self, candidate.rect().center())

        nearest = min(candidates, key=lambda r: (middle(r) - at).manhattanLength())
        if self._core.settings["layout"] == "tiles":
            return nearest, at.x() > middle(nearest).x()
        return nearest, at.y() > middle(nearest).y()


class _Divider(QWidget):
    """A thin line between two rows of a table."""

    def __init__(self):
        super().__init__()
        self.setFixedHeight(1)

    def paintEvent(self, event) -> None:
        QPainter(self).fillRect(self.rect().adjusted(_EDGE, 0, -_EDGE, 0), style.line)


class _DropMarker(QWidget):
    """Shows where a dragged server will land."""

    def __init__(self, parent: QWidget):
        super().__init__(parent)
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
        self.hide()

    def show_at(self, item: QRect, is_after: bool, is_beside: bool) -> None:
        """Mark one side of a server: left or right of a tile, above or below a row."""
        if is_beside:
            self.setGeometry(item.right() + 3 if is_after else item.left() - 5, item.top(), 3, item.height())
        else:
            self.setGeometry(item.left(), item.bottom() if is_after else item.top() - 2, item.width(), 3)
        self.raise_()
        self.show()

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setPen(QPen(style.accent, 3))
        painter.fillRect(self.rect(), style.accent)
