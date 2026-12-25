"""What the views do with the keyboard, the mouse, and a list that changes at the wrong moment."""

from unittest import mock

from linux_app_kit.files import Preferences
from linux_app_kit.promo_service import PromoService
from PySide6.QtCore import QObject, QPoint, QPointF, Qt, QTimer, Signal
from PySide6.QtGui import QGuiApplication, QWheelEvent
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QLabel, QLineEdit, QWidget

from tray_control import dialogs
from tray_control.dialogs import _ServerForm
from tray_control.pages.server import ServerPage
from tray_control.pages.settings import SettingsPage
from tray_control.server_list import ServerList
from tray_control.style import style
from tray_control.widgets import Clickable, IconButton, row
from tray_control.window import DetailsWindow

from .support import HomeTest, application, wait_until


class FakeCore(QObject):
    """The connection to the core, without one: it only remembers what it was asked."""

    hello = Signal(dict)
    texts_changed = Signal(dict)
    settings_changed = Signal(dict)
    list_changed = Signal(dict)
    page_changed = Signal(dict)
    reading = Signal(dict)

    def __init__(self):
        super().__init__()
        self.config_path = "/home/someone/.ssh/config"
        self.settings = {"theme": "system", "layout": "graphs", "showDocker": True, "warnFromPercentFull": 90, "warnBelowFreeGigabytes": 50}
        self.asked = []
        self.show("a", "b")

    def show(self, *names):
        """List servers with these names."""
        shared = {"state": "failed", "stateText": "", "stateLine": "", "needsAttention": True, "isThisPc": False}
        rows = [{**shared, "alias": name, "name": name, "summary": "", "note": [], "badges": [], "figures": None} for name in names]
        self.list = {"rows": rows, "available": [], "configNames": [], "serverCount": len(rows), "statusLine": "", "attention": []}
        self.list_changed.emit(self.list)

    def __getattr__(self, name):
        if name.startswith("_"):
            raise AttributeError(name)
        return lambda *values, **details: self.asked.append((name, values, details))


def disk(name: str, percent: int = 1) -> dict:
    """A disk as the core describes it."""
    figures = {"percent": percent, "percentText": f"{percent}%", "read": "1 MB/s", "write": "0 KB/s", "values": [1, percent]}
    return {"id": name, "name": name, "detail": "/mnt", "tip": name, "summary": f"{name} {percent}", **figures}


def server_page(*disks: dict) -> dict:
    """An online server's page with these disks."""
    card = {"value": "1", "level": None, "caption": "", "values": [], "secondCaption": None, "secondValues": [], "top": 1}
    page = {"alias": "a", "isThisPc": False, "name": "a", "state": "online", "stateText": "", "needsAttention": False, "detail": ""}
    return {**page, "cards": [card] * 4, "disks": list(disks), "asksLinkSpeed": False, "storage": [], "docker": None, "connection": None}


class ViewTests(HomeTest):
    """The views, drawn without a screen."""

    def setUp(self):
        super().setUp()
        application()
        self.core = FakeCore()

    def test_enter_presses_the_button_and_not_its_row(self):
        pressed = []
        around, button = Clickable("Server"), IconButton("terminal", "Terminal", lambda: pressed.append("button"))
        around.setLayout(row(button))
        around.clicked.connect(lambda: pressed.append("row"))
        for key in (Qt.Key.Key_Return, Qt.Key.Key_Enter, Qt.Key.Key_Space):
            QTest.keyClick(button, key)
        self.assertEqual(["button"] * 3, pressed)

    def test_the_colours_follow_a_dark_desktop(self):
        """GNOME tells Qt after the start, and Qt then changes nothing but the title bar."""
        self.addCleanup(style.set_theme, "system")
        for scheme, is_dark in ((Qt.ColorScheme.Dark, True), (Qt.ColorScheme.Light, False)):
            with mock.patch.object(QGuiApplication, "styleHints") as hints:
                hints.return_value.colorScheme.return_value = scheme
                style.set_theme("system")
                self.assertEqual(is_dark, style.is_dark)
                style.set_theme("light" if is_dark else "dark")
                self.assertEqual(is_dark, not style.is_dark, "the user's own choice goes first")

    def test_enter_and_space_cancel_a_question(self):
        """What it asks about can't be undone, so it takes more than a habit to go on."""
        for key, is_wanted in ((Qt.Key.Key_Return, False), (Qt.Key.Key_Space, False), (None, True)):
            parent = QWidget()

            def answer(key=key):
                dialog = QApplication.activeModalWidget()
                if key is None:
                    dialog.primary.click()
                else:
                    QTest.keyClick(dialog.focusWidget(), key)

            QTimer.singleShot(50, answer)
            self.assertEqual(is_wanted, dialogs.confirm(parent, "Delete?", "It can't be undone.", "Delete"))

    def test_a_long_question_shows_all_its_text(self):
        """The last paragraph says how to get back what goes."""
        body = "Affected: one, two\n\n" + "Its containers are stopped and removed. " * 6 + "\n\nThe stack stays listed."
        heights = []

        def look():
            dialog = QApplication.activeModalWidget()
            text = next(text for text in dialog.findChildren(QLabel) if text.text() == body)
            heights.extend((text.heightForWidth(text.width()), text.height()))
            dialog.reject()

        QTimer.singleShot(50, look)
        dialogs.confirm(QWidget(), "Take it down?", body, "Compose down")
        self.assertEqual(heights[0], heights[1])

    def test_tab_reaches_a_dialogs_buttons_last(self):
        parent = QWidget()
        dialog = dialogs.FormDialog(parent, "Title", "Do it")
        first, second = QLineEdit(), QLineEdit()
        dialog.content.addWidget(first)
        dialog.content.addWidget(second)
        dialog.show()
        reached = [first]
        while len(reached) < 4:
            following = reached[-1].nextInFocusChain()
            while following.focusPolicy() == Qt.FocusPolicy.NoFocus:
                following = following.nextInFocusChain()
            reached.append(following)
        self.assertEqual([first, second, dialog.primary, dialog.cancel], reached)
        self.assertIs(first, dialog.focusWidget())
        dialog.close()

    def test_the_wheel_changes_no_setting(self):
        page = SettingsPage(self.core, Preferences(self.home / "interface.json"))
        page.refresh()
        page.show()
        for name in ("theme", "warnFromPercentFull"):
            control = page._controls[name]
            at, down = QPointF(5, 5), QPoint(0, -120)
            nothing = Qt.MouseButton.NoButton, Qt.KeyboardModifier.NoModifier, Qt.ScrollPhase.NoScrollPhase
            event = QWheelEvent(at, control.mapToGlobal(at), QPoint(), down, *nothing, False)
            application().sendEvent(control, event)
            self.assertFalse(event.isAccepted(), name)
        self.assertEqual([], self.core.asked)

    def test_a_dragged_server_stays_until_it_is_dropped(self):
        servers = ServerList(self.core, can_change=True)
        servers.refresh()
        dragged, gone = servers._rows[0], []
        dragged.destroyed.connect(lambda: gone.append(True))
        dragged.dragging.emit(True)
        self.core.show("b")
        servers.refresh()
        servers.rebuild()
        self.assertFalse(wait_until(lambda: gone, 0.1))
        dragged.dragging.emit(False)
        self.assertTrue(wait_until(lambda: gone))
        self.assertEqual(["b"], [shown.server["alias"] for shown in servers._rows])

    def test_a_renamed_server_stays_open(self):
        promo = PromoService("example", self.home / "packaged", self.home / "kept")
        window = DetailsWindow(self.core, Preferences(self.home / "interface.json"), promo, None)
        window.open_server("a")
        self.core.show("new", "b")
        window._server.renamed.emit("new")
        self.assertEqual(("new",), window._current)

    def _last_change(self) -> dict:
        """What the settings were last asked to change to."""
        return [details for name, _, details in self.core.asked if name == "change_settings"][-1]

    def test_the_window_comes_back_maximized(self):
        promo = PromoService("example", self.home / "packaged", self.home / "kept")
        window = DetailsWindow(self.core, Preferences(self.home / "interface.json"), promo, None)
        window.resize(900, 700)
        window.showMaximized()
        window.close()
        saved = self._last_change()
        self.assertEqual({"windowWidth": 900, "windowHeight": 700, "windowMaximized": True}, saved)

        self.core.settings.update(saved)
        again = DetailsWindow(self.core, Preferences(self.home / "interface.json"), promo, None)
        again.present()
        self.assertTrue(again.isMaximized())
        again.showNormal()
        again.close()
        self.assertFalse(self._last_change()["windowMaximized"])

    def test_pasted_spaces_dont_count(self):
        form = _ServerForm(self.core, None)
        form._address.setText(" 10.0.0.5 ")
        form._display_name.setText("  ")
        self.assertEqual(("10.0.0.5", ""), (form.values()["address"], form.values()["displayName"]))

    def test_many_disks_are_shown_in_part_until_asked_for(self):
        page = ServerPage(self.core)
        page.show_page(server_page(*[disk(f"sd{letter}") for letter in "abcdefgh"]))
        self.assertEqual([line.id for line in page._disk_lines], ["sda", "sdb", "sdc", "sdd", "sde", "sdf"])
        page._toggle_disks()
        self.assertEqual(8, len(page._disk_lines))
        page._toggle_disks()
        self.assertEqual(6, len(page._disk_lines))

    def test_a_disks_figures_change_in_place(self):
        page = ServerPage(self.core)
        page.show_page(server_page(disk("sda"), disk("sdb")))
        first = page._disk_lines[0]
        reading = {"alias": "a", "cards": None, "operations": None}
        page.show_reading({**reading, "disks": [disk("sda", 94), disk("sdb")]})
        self.assertIs(first, page._disk_lines[0])
        self.assertEqual("94%", first._percent.text())
        page.show_reading({**reading, "disks": [disk("sda"), disk("sdb"), disk("sdc")]})
        self.assertEqual(3, len(page._disk_lines))

    def test_one_disk_has_no_list(self):
        page = ServerPage(self.core)
        page.show_page(server_page())
        self.assertTrue(page._disk_list.isHidden())
