"""The full window: a list of pages at the left, and the page."""

from linux_app_kit.files import Preferences
from linux_app_kit.promo_service import PromoService
from linux_app_kit.update_service import UpdateService
from PySide6.QtCore import QEvent, QSize, Qt, Signal
from PySide6.QtWidgets import QMainWindow, QSizePolicy, QStackedWidget, QVBoxLayout, QWidget

from .about import IDENTITY
from .core import Core
from .dialogs import add_server, edit_server
from .notice import NoticeArea
from .pages.about import AboutPage
from .pages.apps import AppsPage
from .pages.overview import OverviewPage
from .pages.server import ServerPage
from .pages.settings import SettingsPage
from .style import style
from .texts import t, texts
from .widgets import Clickable, ElidedLabel, IconWidget, clear, column, label, row, scroll_area

_NAVIGATION_WIDTH = 240
_FIRST_SIZE = QSize(980, 880)

OVERVIEW, APPS, ABOUT, SETTINGS = "overview", "apps", "about", "settings"


class DetailsWindow(QMainWindow):
    """Hidden, not ended, when the user closes it."""

    restart_requested = Signal()
    popup_place_changed = Signal(bool)

    def __init__(self, core: Core, preferences: Preferences, promo: PromoService, updates: UpdateService | None):
        super().__init__()
        self._core = core
        self._current: str | tuple[str] = OVERVIEW  # a server is its name in a tuple, so it can't be mixed up with a page
        self._navigation_shown: object = None
        self.setWindowTitle(IDENTITY.name)
        self.setMinimumSize(720, 480)
        self.resize(_FIRST_SIZE.boundedTo(self.screen().availableSize()))

        self.notices = NoticeArea()
        self._overview = OverviewPage(core)
        self._server = ServerPage(core)
        self._settings = SettingsPage(core, preferences)
        self._apps = AppsPage(promo)
        self._about = AboutPage(updates)
        self._pages = QStackedWidget()
        for page in (self._overview, self._server, self._apps, self._about, self._settings):
            self._pages.addWidget(page)

        self._navigation = QVBoxLayout()
        self._navigation.setSpacing(4)
        self._navigation.setContentsMargins(4, 12, 4, 4)
        self._fixed_navigation = QVBoxLayout()
        self._fixed_navigation.setSpacing(4)
        self._fixed_navigation.setContentsMargins(4, 4, 4, 8)
        servers = QWidget()
        servers.setLayout(self._navigation)
        side = column(scroll_area(servers))
        side.addLayout(self._fixed_navigation)
        navigation = QWidget()
        navigation.setFixedWidth(_NAVIGATION_WIDTH)
        navigation.setLayout(side)

        main = row(navigation)
        main.addLayout(column(self.notices, self._pages), 1)
        central = QWidget()
        central.setLayout(main)
        self.setCentralWidget(central)
        self._connect(core)

    def _connect(self, core: Core) -> None:
        core.list_changed.connect(lambda _message: self._show_list())
        core.settings_changed.connect(lambda _message: self._show_settings())
        core.page_changed.connect(self._show_page)
        core.reading.connect(self._show_reading)
        texts.changed.connect(self.refresh)
        style.changed.connect(self.refresh)
        self._overview.add_requested.connect(self.add_server)
        self._overview.list.opened.connect(lambda server: self.open_server(server["alias"]))
        self._overview.list.edit_requested.connect(lambda server: edit_server(self, core, server))
        self._server.renamed.connect(self.open_server)
        self._settings.popup_place_changed.connect(self.popup_place_changed)
        self._about.restart_requested.connect(self.restart_requested)

    # Going somewhere

    def present(self) -> None:
        """Bring it to the user."""
        size = QSize(self._core.settings.get("windowWidth", 0), self._core.settings.get("windowHeight", 0))
        if not self.isVisible() and size.width() >= self.minimumWidth() and size.height() >= self.minimumHeight():
            self.resize(size)
            if self._core.settings.get("windowMaximized", False):
                self.setWindowState(self.windowState() | Qt.WindowState.WindowMaximized)
        self.setWindowState(self.windowState() & ~Qt.WindowState.WindowMinimized)
        self.show()
        self.raise_()
        self.activateWindow()

    def go_to(self, page: str) -> None:
        """Open one of the pages that aren't about a server."""
        self._leave_server()
        self._current = page
        self._pages.setCurrentWidget({OVERVIEW: self._overview, APPS: self._apps, ABOUT: self._about, SETTINGS: self._settings}[page])
        if page == APPS:
            self._apps.open()
        self._build_navigation()

    def open_server(self, alias: str) -> None:
        """Open a server's page."""
        self._current = (alias,)
        self._server.open(alias)  # the page shows once the core has answered, so the last server doesn't flash up
        self._build_navigation()

    def add_server(self) -> None:
        """Let the user add a server, and show it."""
        if added := add_server(self, self._core):
            self.open_server(added)

    def _leave_server(self) -> None:
        if isinstance(self._current, tuple):
            self._server.close_page()

    # Showing

    def refresh(self) -> None:
        """Show everything anew, in the current language and colours."""
        self._navigation_shown = None
        for page in (self._overview, self._server, self._apps, self._about, self._settings):
            page.refresh()
        self._build_navigation()

    def _show_list(self) -> None:
        # The open server was removed or renamed.
        if isinstance(self._current, tuple) and all(server["alias"] != self._current[0] for server in self._core.list["rows"]):
            self.go_to(OVERVIEW)
        self._overview.show_list()
        self._build_navigation()

    def _show_settings(self) -> None:
        self._overview.show_list()
        self._settings.show_settings()

    def _show_page(self, page: dict) -> None:
        if self._current == (page["alias"],):
            self._server.show_page(page)
            if self._pages.currentWidget() is not self._server:
                self._pages.setCurrentWidget(self._server)
                self._server.setFocus()  # or its first button would look chosen

    def _show_reading(self, reading: dict) -> None:
        if self.isVisible():
            self._overview.list.show_reading(reading)
            self._server.show_reading(reading)

    def _build_navigation(self) -> None:
        servers = [{key: server[key] for key in ("alias", "name", "isThisPc")} for server in self._core.list["rows"]]
        content = (servers, self._current)
        if content == self._navigation_shown:
            return
        self._navigation_shown = content
        clear(self._navigation)
        clear(self._fixed_navigation)
        self._navigation.addWidget(self._entry("home", t("nav.overview"), self._current == OVERVIEW, lambda: self.go_to(OVERVIEW)))
        for server in (server for server in servers if server["isThisPc"]):
            self._navigation.addWidget(self._server_entry(server))
        heading = label(t("nav.servers"), "strong")
        heading.setContentsMargins(12, 9, 0, 7)
        self._navigation.addWidget(heading)
        for server in (server for server in servers if not server["isThisPc"]):
            self._navigation.addWidget(self._server_entry(server))
        self._navigation.addWidget(self._entry("add", t("nav.add"), False, self.add_server))
        self._navigation.addStretch(1)
        for icon, key, page in (("gift", "kit.nav.other-apps", APPS), ("info", "kit.nav.about", ABOUT), ("settings", "kit.settings.title", SETTINGS)):
            self._fixed_navigation.addWidget(self._entry(icon, t(key), self._current == page, lambda page=page: self.go_to(page)))

    def _server_entry(self, server: dict) -> "_NavigationEntry":
        alias = server["alias"]
        icon = "computer" if server["isThisPc"] else "server"
        return self._entry(icon, server["name"], self._current == (alias,), lambda: self.open_server(alias))

    @staticmethod
    def _entry(icon: str, text: str, is_current: bool, on_click) -> "_NavigationEntry":
        entry = _NavigationEntry(icon, text, is_current)
        entry.clicked.connect(on_click)
        return entry

    # The window itself

    def event(self, event) -> bool:
        if event.type() in (QEvent.Type.Show, QEvent.Type.Hide, QEvent.Type.WindowStateChange):
            is_seen = event.type() != QEvent.Type.Hide and self.isVisible() and not self.isMinimized()
            self._core.set_viewer("window", is_seen)
        return super().event(event)

    def closeEvent(self, event) -> None:
        # A maximized window keeps the size it goes back to beside it. Where the desktop doesn't tell, the one saved before.
        size = self.normalGeometry().size() if self.isMaximized() else self.size()
        if size.isEmpty():
            size = QSize(self._core.settings.get("windowWidth", 0), self._core.settings.get("windowHeight", 0))
        self._core.change_settings(windowWidth=size.width(), windowHeight=size.height(), windowMaximized=self.isMaximized())
        super().closeEvent(event)


class _NavigationEntry(Clickable):
    """A page to go to, with a mark when it is the open one."""

    def __init__(self, icon: str, text: str, is_current: bool):
        super().__init__(text)
        self.is_current = is_current
        line = row(IconWidget(icon, 16), spacing=14, margins=(12, 9, 10, 9))
        name = ElidedLabel(text)
        name.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        line.addWidget(name, 1)
        self.setLayout(line)
