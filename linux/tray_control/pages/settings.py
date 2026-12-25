"""The user's settings. A change counts at once."""

from linux_app_kit.files import Preferences
from linux_app_kit.kwin import PopupHelper
from PySide6.QtCore import QSignalBlocker, Qt, Signal
from PySide6.QtWidgets import QCheckBox, QComboBox, QSizePolicy, QSpinBox, QVBoxLayout, QWidget

from ..core import Core
from ..dialogs import confirm
from ..texts import t, texts
from ..widgets import ChoiceBox, NumberBox, Switch, button, card, clear, column, label
from .page import Page, section

POPUP_BESIDE_ICON = "popupBesideIcon"


class SettingsPage(Page):
    """Everything the core keeps, and what is only about this desktop."""

    popup_place_changed = Signal(bool)

    def __init__(self, core: Core, preferences: Preferences):
        super().__init__()
        self._core = core
        self._preferences = preferences
        self._controls: dict[str, QWidget] = {}
        self._body = QVBoxLayout()
        self._body.setSpacing(8)
        self.content.addLayout(self._body)
        self.content.addStretch(1)

    def refresh(self) -> None:
        self.title.setText(t("kit.settings.title"))
        clear(self._body)
        self._controls.clear()

        behaviour = [self._switch("kit.settings.start-with-windows", "startAtLogin"), self._switch("settings.this-pc", "showThisPc")]
        if PopupHelper.is_supported():
            behaviour.append(self._popup_switch())
        self._group("settings.behaviour", *behaviour, is_first=True)
        self._group(
            "disk.title",
            self._number("settings.disk-percent", "warnFromPercentFull", 50, 99),
            self._number("settings.disk-free", "warnBelowFreeGigabytes", 1, 100_000),
            label(t("settings.disk-note"), "caption", wraps=True),
        )
        self._group(
            "docker.title",
            self._switch("settings.docker", "showDocker"),
            self._switch("settings.image-updates", "checkImageUpdates", "settings.image-updates-note"),
        )
        self._group(
            "settings.appearance",
            self._choice(
                "kit.settings.language", "language", [("", t("kit.settings.use-system-setting"))] + [(x["id"], x["name"]) for x in texts.languages]
            ),
            self._choice(
                "kit.settings.app-theme", "theme", [("system", t("kit.settings.use-system-setting")), *_named("kit.settings", ("light", "dark"))]
            ),
        )
        self._group("settings.reset", self._reset_part())
        self.show_settings()

    def show_settings(self) -> None:
        """Show the settings as they are, which may have changed elsewhere."""
        for name, control in self._controls.items():
            value = self._core.settings.get(name)
            with QSignalBlocker(control):
                if isinstance(control, QCheckBox):
                    control.setChecked(bool(value))
                elif isinstance(control, QComboBox):
                    control.setCurrentIndex(max(control.findData(value or ""), 0))
                elif isinstance(control, QSpinBox) and not control.hasFocus():
                    control.setValue(int(value or 0))

    def _group(self, title: str, *parts, is_first: bool = False) -> None:
        self._body.addWidget(section(t(title), is_first))
        self._body.addWidget(card(column(*parts, spacing=12, margins=(16, 14, 16, 14))))

    def _choice(self, key: str, name: str, options: list[tuple[str, str]]):
        box = ChoiceBox()
        for value, text in options:
            box.addItem(text, value)
        box.setMinimumWidth(220)
        box.setSizePolicy(QSizePolicy.Policy.Fixed, QSizePolicy.Policy.Fixed)
        box.activated.connect(lambda _index: self._core.change_settings(**{name: box.currentData()}))
        self._controls[name] = box
        return _labelled(key, box)

    def _number(self, key: str, name: str, lowest: int, highest: int):
        box = NumberBox()
        box.setRange(lowest, highest)
        box.setFixedWidth(320)
        box.setKeyboardTracking(False)  # only once the user is done typing
        box.valueChanged.connect(lambda value: self._core.change_settings(**{name: value}))
        self._controls[name] = box
        return _labelled(key, box)

    def _switch(self, key: str, name: str, note: str = ""):
        box = _new_switch()
        box.clicked.connect(lambda checked: self._core.change_settings(**{name: checked}))
        self._controls[name] = box
        return _labelled(key, box, note)

    def _popup_switch(self):
        box = _new_switch()
        box.setChecked(self._preferences.flag(POPUP_BESIDE_ICON) is not False)
        box.clicked.connect(self.popup_place_changed.emit)
        return _labelled("linux.popup-place", box, "linux.popup-place-note")

    def _reset_part(self):
        return column(
            label(t("kit.settings.reset-header"), wraps=True),
            label(t("kit.settings.reset-desc"), "caption", wraps=True),
            button(t("kit.settings.reset-button"), self._reset, "reset"),
            spacing=8,
        )

    def _reset(self) -> None:
        if confirm(
            self, t("kit.settings.reset-question"), f"{t('kit.settings.reset-body')}\n\n{t('settings.reset-kept')}", t("kit.settings.reset-confirm")
        ):
            self._core.send("reset")


def _named(prefix: str, names: tuple[str, ...]) -> list[tuple[str, str]]:
    return [(name, t(f"{prefix}.{name}")) for name in names]


def _new_switch() -> Switch:
    return Switch(t("kit.settings.on"), t("kit.settings.off"))


def _labelled(key: str, control: QWidget, note: str = ""):
    """A control under what it is for, and what that means under both."""
    control.setAccessibleName(t(key))
    part = column(label(t(key), wraps=True), spacing=5)
    # Aligned, as Qt otherwise takes the control's width for the most the part can have and allots the texts' heights for that.
    part.addWidget(control, alignment=Qt.AlignmentFlag.AlignLeft)
    if note:
        part.addWidget(label(t(note), "caption", wraps=True))
    return part
