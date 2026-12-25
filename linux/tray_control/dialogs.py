"""Questions and forms on top of a window."""

from collections.abc import Callable
from pathlib import Path

from PySide6.QtCore import QSize, Qt
from PySide6.QtWidgets import (
    QCheckBox,
    QComboBox,
    QDialog,
    QFileDialog,
    QFrame,
    QHBoxLayout,
    QLabel,
    QLayout,
    QLineEdit,
    QListWidget,
    QListWidgetItem,
    QSizePolicy,
    QVBoxLayout,
    QWidget,
)

from .about import IDENTITY
from .core import Core
from .texts import plural, t
from .widgets import ElidedLabel, button, column, label, row, scroll_area

_WIDTH = 440


class FormDialog(QDialog):
    """A title, some content, and at the end the button that does it and Cancel.

    Enter presses the button that does it, unless is_primary_default is off, as for what can't be undone.
    """

    def __init__(self, parent: QWidget, title: str, primary: str, has_cancel: bool = True, is_primary_default: bool = True):
        super().__init__(parent.window())
        self.setWindowTitle(title)
        self.setModal(True)
        self.setMinimumWidth(_WIDTH)
        self.content = QVBoxLayout()
        self.content.setSpacing(10)
        self.content.setContentsMargins(24, 18, 24, 20)
        self.primary = button(primary, self.submit)
        self.cancel = button(t("kit.dialog.cancel"), self.reject)
        self.cancel.setAutoDefault(False)
        self.buttons = [self.primary, self.cancel] if has_cancel else [self.primary]
        """At the end of the dialog, all equally wide. Can be changed until the dialog shows."""
        self.starts_at: QWidget | None = None
        """What the keyboard starts at when it isn't the first thing in the dialog."""
        self._has_button_row = False
        self.set_primary_default(is_primary_default)
        outer = column()
        outer.addLayout(self.content)
        outer.addStretch(1)
        self.setLayout(outer)

    def setVisible(self, is_visible: bool) -> None:
        # Tab goes by what was added first, and the cursor starts there. So the buttons come after all the content.
        if is_visible and not self._has_button_row:
            self._has_button_row = True
            self.layout().addWidget(self._build_button_row())
            if self.focusWidget() is None:
                (self.starts_at or self._first_in_tab_order()).setFocus()
        super().setVisible(is_visible)

    def _first_in_tab_order(self) -> QWidget:
        first = self.nextInFocusChain()
        while first is not self and (first.focusPolicy() == Qt.FocusPolicy.NoFocus or not first.isVisibleTo(self)):
            first = first.nextInFocusChain()
        return first

    def _build_button_row(self) -> QWidget:
        line = row(spacing=8, margins=(24, 16, 24, 16))
        if len(self.buttons) == 1:
            line.addStretch(1)
        for added in self.buttons:
            added.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Fixed)
            line.addWidget(added, 1)
        area = QWidget()
        area.setObjectName("dialog-buttons")
        area.setAttribute(Qt.WidgetAttribute.WA_StyledBackground)
        area.setLayout(line)
        return area

    def set_primary_default(self, is_default: bool) -> None:
        """Whether Enter presses the button that does it, which it then shows by its colour."""
        self.primary.setAutoDefault(is_default)
        self.primary.setDefault(is_default)
        self.primary.setProperty("primary", is_default)
        self.primary.style().unpolish(self.primary)
        self.primary.style().polish(self.primary)

    def showEvent(self, event) -> None:
        self.fit()
        super().showEvent(event)

    def fit(self) -> None:
        """Be as high as the content needs at this width, which wrapped texts make hard to know beforehand."""
        self.layout().activate()
        width = max(self.width(), self.minimumWidth())
        self.resize(width, self.layout().totalHeightForWidth(width) if self.layout().hasHeightForWidth() else self.sizeHint().height())

    def submit(self) -> None:
        """The primary button was clicked. Forms check and save here."""
        self.accept()


def confirm(parent: QWidget, title: str, body: str, action: str) -> bool:
    """Ask before something that matters. True when the user wants it. Enter cancels, so it takes a decision to go on."""
    dialog = FormDialog(parent, title, action, is_primary_default=False)
    dialog.cancel.setDefault(True)
    dialog.starts_at = dialog.cancel
    dialog.content.addWidget(label(title, "section", wraps=True))
    dialog.content.addWidget(label(body, wraps=True))
    return dialog.exec() == QDialog.DialogCode.Accepted


def show_problem(parent: QWidget, message: str) -> None:
    """Say why something didn't work."""
    dialog = FormDialog(parent, IDENTITY.name, t("linux.dismiss"), has_cancel=False)
    dialog.content.addWidget(label(message, wraps=True))
    dialog.exec()


# A server's fields


class _ServerForm(QWidget):
    """The fields of the Add and Edit dialogs. What each means when it is empty is its placeholder."""

    def __init__(self, core: Core, server: dict | None):
        super().__init__()
        edit = server["edit"] if server else None
        host = edit["host"] if edit else {}
        self._ssh_folder = Path(core.config_path).parent
        self._original_port = host.get("port")

        self.error = label(wraps=True)
        self.error.setProperty("problem", True)
        self.error.hide()
        self._display_name = self._field((edit or {}).get("displayName"), "editor.display-name-hint")
        self._name = self._field(host.get("alias"), "editor.name-hint")
        self._address = self._field(host.get("hostName"), "editor.address-hint")
        self._user = self._field(host.get("user"), "editor.user-hint")
        self._port = self._field(host.get("port"), None)
        self._port.setPlaceholderText("22")
        self._port.setFixedWidth(96)
        self._key = self._field(host.get("identityFile"), "editor.key-hint")
        browse = button(t("editor.browse"), self._browse)
        browse.setAutoDefault(False)
        self._jump = self._jump_box(core, host)
        self.link_speed = self._field((edit or {}).get("linkMegabits"), "editor.link-speed-hint")
        self._docker = QCheckBox(t("settings.docker"))
        self._docker.setChecked(edit["showDocker"] if edit else True)

        self._stack_folders = self._field((edit or {}).get("stackFolders"), "editor.stack-folders-hint")

        form = column(spacing=10)
        form.addWidget(self.error)
        form.addLayout(_labelled("editor.display-name", self._display_name))
        form.addLayout(_labelled("editor.name", self._name))
        form.addLayout(_labelled("editor.address", self._address))
        account = row(spacing=12)
        account.addLayout(_labelled("editor.user", self._user), 1)
        account.addLayout(_labelled("editor.port", self._port))
        form.addLayout(account)
        form.addLayout(_labelled("editor.key", row(self._key, browse, spacing=8), self._key))
        form.addLayout(_labelled("editor.jump", self._jump))
        if edit and edit["asksLinkSpeed"]:
            form.addLayout(_labelled("editor.link-speed", self.link_speed))
        # Only once the server is in the list, and while Settings shows containers at all.
        if edit and core.settings["showDocker"]:
            form.addWidget(self._docker)
            form.addLayout(_labelled("editor.stack-folders", self._stack_folders))
        if edit and edit["keptNote"]:
            form.addWidget(label(edit["keptNote"], "caption", wraps=True))
        self.setLayout(form)

        if edit and not edit["canEdit"]:
            for field in (self._name, self._address, self._user, self._port, self._key, browse, self._jump):
                field.setEnabled(False)

    @staticmethod
    def _field(value: object, hint: str | None) -> QLineEdit:
        field = QLineEdit("" if value is None else str(value))
        field.setCursorPosition(0)
        if hint:
            field.setPlaceholderText(t(hint))
        return field

    @staticmethod
    def _jump_box(core: Core, host: dict) -> QComboBox:
        box = QComboBox()
        box.addItem(t("editor.jump-none"), "")
        names = [name for name in core.list["configNames"] if name != host.get("alias")]
        jump = host.get("proxyJump")
        if jump and jump not in names:
            names.append(jump)  # written by hand, such as several servers; offered as it is
        for name in names:
            box.addItem(name, name)
        box.setCurrentIndex(max(box.findData(jump or ""), 0))
        return box

    def _browse(self) -> None:
        path, _ = QFileDialog.getOpenFileName(self, t("editor.key"), str(self._ssh_folder))
        if path:
            # The usual home for keys is written the usual way, which also works when the config is shared.
            self._key.setText(f"~/.ssh/{Path(path).name}" if Path(path).parent == Path.home() / ".ssh" else path)

    def values(self) -> dict:
        """What the fields say, as the core takes it, without the spaces that come along with pasting."""
        return {
            "displayName": self._display_name.text().strip(),
            "name": self._name.text().strip(),
            "address": self._address.text().strip(),
            "user": self._user.text().strip(),
            "port": self._port.text().strip(),
            "key": self._key.text().strip(),
            "jump": self._jump.currentData(),
            "linkSpeed": self.link_speed.text().strip(),
            "showDocker": self._docker.isChecked(),
            "stackFolders": self._stack_folders.text().strip(),
        }

    def focus_first(self) -> None:
        """Put the cursor in the first field."""
        self._display_name.setFocus()

    def show_error(self, message: str) -> None:
        """Say why it can't be saved, above the fields."""
        self.error.setText(message)
        self.error.show()
        if isinstance(dialog := self.window(), FormDialog):
            dialog.fit()


def _labelled(key: str, field: QWidget | QLayout, target: QWidget | None = None) -> QVBoxLayout:
    """A field under its label."""
    text = QLabel(t(key))
    buddy = target or (field if isinstance(field, QWidget) else None)
    if buddy is not None:
        text.setBuddy(buddy)
        buddy.setAccessibleName(t(key))
    return column(text, field, spacing=4)


class _SaveDialog(FormDialog):
    """A form that stays open with the reason when it can't be saved, so nothing typed is lost."""

    def __init__(self, parent: QWidget, core: Core, title: str, primary: str, server: dict | None):
        super().__init__(parent, title, primary)
        self._core = core
        self._server = server
        self.form = _ServerForm(core, server)
        self.saved = ""

    def submit(self) -> None:
        values = self.form.values()
        self.primary.setEnabled(False)

        def answered(error: str | None) -> None:
            self.primary.setEnabled(True)
            if error is None:
                self.saved = values["name"]
                self.accept()
            else:
                self.form.show_error(error)

        if self._server is None:
            self._core.ask("addNew", answered, **values)
        else:
            self._core.ask("update", answered, alias=self._server["alias"], **values)


class _AddDialog(_SaveDialog):
    """Two steps: the servers in the SSH config that aren't in the list yet, then the fields for a new one."""

    def __init__(self, parent: QWidget, core: Core):
        super().__init__(parent, core, t("editor.add-title"), t("editor.add"), None)
        self._available = core.list["available"]
        self._is_picking = bool(self._available)
        self._picker = self._build_picker()
        self._back = button(t("add.back"), lambda: self._show(True))
        self._back.setAutoDefault(False)
        self.buttons.insert(1, self._back)
        self.content.addWidget(self._picker)
        self.content.addWidget(self.form)
        self._show(self._is_picking)

    def _build_picker(self) -> QWidget:
        listed = QListWidget()
        listed.setAccessibleName(t("nav.servers"))
        for server in self._available:
            item = QListWidgetItem(listed)
            item.setData(Qt.ItemDataRole.AccessibleTextRole, f"{server['alias']}, {server['address']}")
            texts = QWidget()
            texts.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
            texts.setLayout(column(ElidedLabel(server["alias"], "strong"), ElidedLabel(server["address"], "caption"), margins=(8, 5, 8, 5)))
            item.setSizeHint(QSize(0, texts.sizeHint().height()))
            listed.setItemWidget(item, texts)
        height = sum(listed.sizeHintForRow(i) for i in range(listed.count()))
        listed.setFixedHeight(min(height + 4, 320))
        listed.itemClicked.connect(lambda item: self._pick(listed.row(item)))
        listed.itemActivated.connect(lambda item: self._pick(listed.row(item)))
        picker = QWidget()
        picker.setLayout(column(label(t("add.pick"), wraps=True), listed, spacing=12))
        return picker

    def _pick(self, index: int) -> None:
        if self.saved:
            return  # a click can also activate
        self.saved = self._available[index]["alias"]

        def answered(error: str | None) -> None:
            if error is None:
                self.accept()
            else:
                self.saved = ""
                show_problem(self, error)

        self._core.ask("addFromConfig", answered, alias=self.saved)

    def _show(self, is_picking: bool) -> None:
        self._is_picking = is_picking
        self._picker.setVisible(is_picking)
        self.form.setVisible(not is_picking)
        self._back.setVisible(not is_picking and bool(self._available))
        self.primary.setText(t("add.new" if is_picking else "editor.add"))
        self.set_primary_default(not is_picking)
        if not is_picking:
            self.form.focus_first()
        self.fit()

    def submit(self) -> None:
        if self._is_picking:
            self._show(False)
        else:
            super().submit()


def add_server(parent: QWidget, core: Core) -> str | None:
    """Add a server to the list. Returns its SSH name, or None when the user cancelled."""
    dialog = _AddDialog(parent, core)
    return dialog.saved if dialog.exec() == QDialog.DialogCode.Accepted else None


def edit_server(parent: QWidget, core: Core, server: dict, start_at_link_speed: bool = False) -> str | None:
    """Change what the app keeps about a server and its entry in the SSH config. Returns its SSH name after saving."""
    dialog = _SaveDialog(parent, core, t("editor.edit-title", name=server["name"]), t("editor.save"), server)
    dialog.content.addWidget(dialog.form)
    if start_at_link_speed:
        dialog.form.link_speed.setFocus()
    return dialog.saved if dialog.exec() == QDialog.DialogCode.Accepted else None


def delete_server(parent: QWidget, core: Core, alias: str) -> None:
    """Ask, then delete a server from the SSH config, and so from the list."""
    if confirm(parent, t("delete.title", name=alias), t("delete.body"), t("delete.button")):
        core.ask("delete", lambda error: show_problem(parent, error) if error else None, alias=alias)


# Updating containers


class UpdateDialog(FormDialog):
    """Picking which containers to update, under their stacks. It is the question too, so nothing asks again."""

    MOST_LIST_HEIGHT = 380

    def __init__(self, parent: QWidget, name: str, groups: list[dict]):
        super().__init__(parent, t("update.title", name=name), "", is_primary_default=False)
        self.setMinimumWidth(500)
        self._choices: list[tuple[QCheckBox, dict]] = []
        self._groups: list[tuple[QCheckBox, list[QCheckBox]]] = []
        self.content.addWidget(label(t("update.body"), wraps=True))
        everything = QVBoxLayout()
        self.content.addLayout(everything)

        listed = QWidget()
        rows = column(spacing=4, margins=(0, 0, 12, 0))
        for group in groups:
            boxes = [self._build_choice(item) for item in group["items"]]
            if rows.count():
                rows.addSpacing(8)
            rows.addWidget(self._build_group(group["name"], [box for box, _line in boxes]))
            for _box, line in boxes:
                rows.addLayout(line)
        listed.setLayout(rows)
        area = scroll_area(listed)
        area.setFrameShape(QFrame.Shape.NoFrame)
        area.setFixedHeight(min(listed.sizeHint().height() + 4, self.MOST_LIST_HEIGHT))
        everything.addWidget(self._build_group(t("update.select-all"), [box for box, _item in self._choices]))
        self.content.addWidget(area)
        self._show()

    def picked(self) -> list[str]:
        """The names of the containers to update."""
        return [name for box, item in self._choices if box.isChecked() for name in item["containers"]]

    def _build_choice(self, item: dict) -> tuple[QCheckBox, QHBoxLayout]:
        box = QCheckBox(item["title"].replace("&", "&&"))
        box.setAccessibleName(", ".join(part for part in (item["fullName"], item["image"], item["note"]) if part))
        box.setEnabled(item["canPick"])
        box.setChecked(item["isPicked"])
        box.clicked.connect(self._show)
        self._choices.append((box, item))
        about = column(ElidedLabel(item["image"], "caption"), margins=(26, 0, 0, 0))
        if item["note"]:
            about.addWidget(label(item["note"], "caption", wraps=True))
        line = row(margins=(26, 0, 0, 0))
        line.addLayout(column(box, about))
        return box, line

    def _build_group(self, text: str, boxes: list[QCheckBox]) -> QCheckBox:
        """Ticks or unticks several at once, and shows a dash when only some are ticked."""
        group = QCheckBox(text.replace("&", "&&"))
        heading = group.font()
        heading.setBold(True)
        group.setFont(heading)

        def pick() -> None:
            possible = [box for box in boxes if box.isEnabled()]
            wanted = not all(box.isChecked() for box in possible)
            for box in possible:
                box.setChecked(wanted)
            self._show()

        group.clicked.connect(pick)
        self._groups.append((group, boxes))
        return group

    def _show(self) -> None:
        for group, boxes in self._groups:
            possible = [box for box in boxes if box.isEnabled()]
            ticked = sum(box.isChecked() for box in possible)
            group.setEnabled(bool(possible))
            state = Qt.CheckState.Unchecked if ticked == 0 else Qt.CheckState.Checked if ticked == len(possible) else Qt.CheckState.PartiallyChecked
            group.setCheckState(state)
        count = len(self.picked())
        self.primary.setText(plural("update.confirm", count))
        self.primary.setEnabled(count > 0)


def update_containers(parent: QWidget, core: Core, page: dict, before: Callable[[], None] = lambda: None) -> None:
    """Let the user pick which of a server's containers to update, and have it done."""
    dialog = UpdateDialog(parent, page["name"], page["docker"]["updates"])
    if dialog.exec() == QDialog.DialogCode.Accepted:
        before()
        core.send("updateContainers", alias=page["alias"], containers=dialog.picked())
