"""Colours and type. Everything follows the desktop's own palette, so the app fits in light and dark."""

from pathlib import Path

from PySide6.QtCore import QObject, Qt, Signal
from PySide6.QtGui import QColor, QFont, QGuiApplication, QPalette
from PySide6.QtWidgets import QApplication

# Where the blend has its pure colours, in percent, as on Windows: green up to the first, amber at the second, red from
# the third.
_GREEN, _AMBER, _RED = 75, 85, 95

# Darker on light backgrounds, so each keeps enough contrast.
_LEVELS_ON_DARK = (QColor("#4CC26A"), QColor("#F7B02C"), QColor("#F24E4E"))
_LEVELS_ON_LIGHT = (QColor("#1F8F45"), QColor("#C27400"), QColor("#C92A2A"))

_ASSETS = Path(__file__).parent / "assets"

_SCHEMES = {"light": Qt.ColorScheme.Light, "dark": Qt.ColorScheme.Dark}


def mix(one: QColor, other: QColor, share: float) -> QColor:
    """A colour between two; share is how far towards the other, held between 0 and 1."""
    share = min(max(share, 0.0), 1.0)
    return QColor.fromRgbF(*(a + (b - a) * share for a, b in zip(one.getRgbF()[:3], other.getRgbF()[:3], strict=True)))


def _own_palette(is_dark: bool) -> QPalette:
    """Neutral light or dark colours."""
    return QPalette(QColor("#2D2D30" if is_dark else "#EFEFEF"), QColor("#202124" if is_dark else "#F3F3F3"))


class _Style(QObject):
    """The app's colours now. Widgets that keep a colour take it again on changed."""

    changed = Signal()

    def __init__(self):
        super().__init__()
        self._applied = ""
        self._wanted = Qt.ColorScheme.Unknown

    def start(self) -> None:
        """Style the app, and follow the desktop from now on."""
        application = QApplication.instance()
        application.setStyle("Fusion")
        QGuiApplication.styleHints().colorSchemeChanged.connect(self._take_colors)
        application.paletteChanged.connect(self.refresh)
        self._take_colors()

    def set_theme(self, theme: str) -> None:
        """ "light", "dark", or anything else to follow the desktop."""
        self._wanted = _SCHEMES.get(theme, Qt.ColorScheme.Unknown)
        QGuiApplication.styleHints().setColorScheme(self._wanted)
        self._take_colors()

    def _take_colors(self) -> None:
        """Use the desktop's colours where it has some for the wanted scheme, and neutral ones otherwise.

        KDE has its own. On GNOME, Qt hears that the desktop is dark only after the start, and then changes the title
        bar but not the colours. Other desktops can't switch at all.
        """
        scheme = self._wanted if self._wanted != Qt.ColorScheme.Unknown else QGuiApplication.styleHints().colorScheme()
        QApplication.setPalette(QPalette())
        is_qt_default = self.window == QApplication.style().standardPalette().color(QPalette.ColorRole.Window)
        is_wrong = scheme != Qt.ColorScheme.Unknown and self.is_dark != (scheme == Qt.ColorScheme.Dark)
        if is_qt_default or is_wrong:
            QApplication.setPalette(_own_palette(is_dark=scheme == Qt.ColorScheme.Dark))
        self.refresh()

    def refresh(self) -> None:
        """Take the palette's colours again."""
        sheet = _SHEET.format(
            text=self.text.name(),
            secondary=self.secondary.name(),
            card=self.card.name(),
            line=self.line.name(),
            edge=self.edge.name(QColor.NameFormat.HexArgb),
            control=self.control.name(),
            control_hover=self.control_hover.name(),
            hover=self.hover.name(),
            window=self.window.name(),
            field=self.field.name(),
            accent=self.accent.name(),
            link=self.link.name(),
            accent_hover=mix(self.accent, self.window, 0.12).name(),
            assets=_ASSETS.as_posix(),
            theme="dark" if self.is_dark else "light",
            problem=self.level(_RED).name(),
            on_accent=self.on_accent.name(),
            disabled=mix(self.window, self.text, 0.4).name(),
        )
        if sheet != self._applied:
            self._applied = sheet
            QApplication.instance().setStyleSheet(sheet)
            self.changed.emit()

    @staticmethod
    def _palette(role: QPalette.ColorRole) -> QColor:
        return QGuiApplication.palette().color(QPalette.ColorGroup.Active, role)

    @property
    def text(self) -> QColor:
        return self._palette(QPalette.ColorRole.WindowText)

    @property
    def window(self) -> QColor:
        return self._palette(QPalette.ColorRole.Window)

    @property
    def is_dark(self) -> bool:
        return self.window.lightnessF() < self.text.lightnessF()

    @property
    def secondary(self) -> QColor:
        """For what explains something else; still readable by itself."""
        return mix(self.window, self.text, 0.72)

    @property
    def tertiary(self) -> QColor:
        return mix(self.window, self.text, 0.5)

    @property
    def card(self) -> QColor:
        """A surface on the window."""
        return mix(self.window, QColor("white"), 0.06 if self.is_dark else 0.7)

    @property
    def field(self) -> QColor:
        """Where something can be typed. A line along its bottom tells it from a button."""
        return self.control if self.is_dark else QColor("white")

    @property
    def control(self) -> QColor:
        """A button."""
        return self.hover if self.is_dark else mix(self.card, QColor("white"), 0.8)

    @property
    def control_hover(self) -> QColor:
        """A button under the pointer."""
        return mix(self.card, self.text, 0.12 if self.is_dark else 0.04)

    @property
    def edge(self) -> QColor:
        """Around a surface. As on Windows, a fill is enough in the dark, and light surfaces have a faint line."""
        return QColor(0, 0, 0, 0) if self.is_dark else mix(self.window, self.text, 0.07)

    @property
    def line(self) -> QColor:
        """Between the rows of a table, and around what floats, such as a menu."""
        return mix(self.window, self.text, 0.13)

    @property
    def hover(self) -> QColor:
        return mix(self.card, self.text, 0.07)

    @property
    def accent(self) -> QColor:
        return self._palette(QPalette.ColorRole.Highlight)

    @property
    def link(self) -> QColor:
        """The accent for text, which has to stand out from the window more than a filled button does."""
        return mix(self.accent, self.text, 0.35)

    @property
    def on_accent(self) -> QColor:
        return self._palette(QPalette.ColorRole.HighlightedText)

    def level(self, percent: float | None) -> QColor:
        """The colour for how full something is, or a quiet grey for something without a limit."""
        if percent is None:
            return self.tertiary
        green, amber, red = _LEVELS_ON_DARK if self.is_dark else _LEVELS_ON_LIGHT
        if percent < _AMBER:
            return mix(green, amber, (percent - _GREEN) / (_AMBER - _GREEN))
        return mix(amber, red, (percent - _AMBER) / (_RED - _AMBER))

    @property
    def good(self) -> QColor:
        return self.level(0)

    @property
    def caution(self) -> QColor:
        return self.level(_AMBER)


def font(kind: str) -> QFont:
    """The desktop's font as "body", "strong", "caption", "section", "subtitle" or "title", in the sizes Windows gives them."""
    value = QFont(QApplication.font())
    size = value.pointSizeF()
    if kind == "caption":
        value.setPointSizeF(size * 0.88)
    elif kind == "title":
        value.setPointSizeF(size * 2)
    elif kind == "subtitle":
        value.setPointSizeF(size * 1.43)
    if kind in ("strong", "section", "subtitle", "title"):
        value.setWeight(QFont.Weight.DemiBold)
    return value


_SHEET = """
QWidget {{ color: {text}; }}
QMainWindow, QDialog, QMessageBox, QScrollArea, #page {{ background: {window}; }}
QScrollArea {{ border: none; }}
QFrame[card="true"] {{ background: {card}; border: 1px solid {edge}; border-radius: 8px; }}
QWidget#dialog-buttons {{ background: {card}; border-top: 1px solid {edge}; }}
QFrame[inset="true"] {{ background: {hover}; border: none; border-radius: 4px; }}
QLabel[quiet="true"] {{ color: {secondary}; }}
QPushButton[link="true"] {{ background: transparent; border: none; padding: 1px 0; color: {link}; text-align: left; }}
QPushButton[link="true"]:hover, QPushButton[link="true"]:focus {{ text-decoration: underline; }}
QLabel[problem="true"] {{ color: {problem}; }}
QToolTip {{ color: {text}; background: {card}; border: 1px solid {line}; padding: 5px; }}
QMenu {{ background: {card}; border: 1px solid {line}; padding: 4px; }}
QMenu::item {{ padding: 5px 22px; border-radius: 4px; }}
QMenu::item:selected {{ background: {hover}; }}
QMenu::item:disabled {{ color: {disabled}; }}
QMenu::separator {{ height: 1px; background: {line}; margin: 4px 6px; }}
QPushButton {{ background: {control}; border: 1px solid {edge}; border-radius: 5px; padding: 5px 13px; min-height: 18px; }}
QPushButton:hover {{ background: {control_hover}; }}
QPushButton:pressed {{ background: {hover}; color: {secondary}; }}
QPushButton:focus {{ border-color: {accent}; }}
QPushButton:disabled {{ color: {disabled}; }}
QPushButton[primary="true"] {{ background: {accent}; color: {on_accent}; border-color: {accent}; }}
QPushButton[primary="true"]:hover {{ background: {accent_hover}; border-color: {accent_hover}; }}
QPushButton[primary="true"]:focus {{ border-color: {text}; }}
QPushButton[primary="true"]:disabled {{ background: {line}; color: {disabled}; border-color: {line}; }}
QLineEdit, QSpinBox, QComboBox {{ background: {field}; border: 1px solid {edge}; border-bottom-color: {secondary}; border-radius: 5px;
    padding: 5px 8px; min-height: 18px; selection-background-color: {accent}; selection-color: {on_accent}; }}
QLineEdit:focus, QSpinBox:focus {{ border-bottom-color: {accent}; }}
QComboBox {{ background: {control}; border-bottom-color: {edge}; }}
QComboBox:hover {{ background: {control_hover}; }}
QComboBox:focus {{ border-color: {accent}; }}
QLineEdit:disabled, QSpinBox:disabled, QComboBox:disabled {{ color: {disabled}; background: {window}; }}
QComboBox QAbstractItemView {{ background: {card}; border: 1px solid {line}; selection-background-color: {hover}; selection-color: {text}; }}
QComboBox::drop-down {{ border: none; width: 26px; }}
QComboBox::down-arrow {{ image: url("{assets}/chevron-down-{theme}.svg"); width: 12px; height: 12px; }}
QSpinBox {{ padding-right: 24px; }}
QSpinBox::up-button, QSpinBox::down-button {{ border: none; background: transparent; width: 22px; }}
QSpinBox::up-arrow {{ image: url("{assets}/chevron-up-{theme}.svg"); width: 10px; height: 10px; }}
QSpinBox::down-arrow {{ image: url("{assets}/chevron-down-{theme}.svg"); width: 10px; height: 10px; }}
QCheckBox {{ spacing: 9px; padding: 2px 0; }}
QCheckBox::indicator {{ width: 15px; height: 15px; border: 1px solid {secondary}; border-radius: 4px; background: {field}; }}
QCheckBox::indicator:hover, QCheckBox:focus::indicator {{ border-color: {accent}; }}
QCheckBox::indicator:checked, QCheckBox::indicator:indeterminate {{ background: {accent}; border-color: {accent}; }}
QCheckBox::indicator:checked {{ image: url("{assets}/check.svg"); }}
QCheckBox::indicator:indeterminate {{ image: url("{assets}/dash.svg"); }}
QCheckBox::indicator:disabled {{ border-color: {line}; }}
QCheckBox:disabled {{ color: {disabled}; }}
QListWidget {{ background: transparent; border: none; outline: none; }}
QListWidget::item {{ border-radius: 5px; }}
QListWidget::item:hover {{ background: {hover}; }}
QListWidget::item:selected {{ background: {hover}; color: {text}; }}
QScrollBar:vertical {{ background: transparent; width: 10px; margin: 0; }}
QScrollBar::handle:vertical {{ background: {line}; border-radius: 3px; min-height: 28px; margin: 2px; }}
QScrollBar::handle:vertical:hover {{ background: {disabled}; }}
QScrollBar::add-line, QScrollBar::sub-line, QScrollBar::add-page, QScrollBar::sub-page {{ background: none; height: 0; }}
QProgressBar {{ background: {line}; border: none; border-radius: 2px; max-height: 4px; min-height: 4px; }}
QProgressBar::chunk {{ background: {accent}; border-radius: 2px; }}
"""

style = _Style()
