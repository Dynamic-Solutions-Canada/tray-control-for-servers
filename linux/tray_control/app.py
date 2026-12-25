"""The app: the tray icon, the popup, the window, and what connects them."""

import argparse
import logging
import signal
import sys
from pathlib import Path

from linux_app_kit import registration
from linux_app_kit.autostart import Autostart
from linux_app_kit.files import Preferences
from linux_app_kit.identity import desktops
from linux_app_kit.kwin import PopupHelper
from linux_app_kit.log import start_logging
from linux_app_kit.processes import end_quietly_without_files
from linux_app_kit.promo_service import PromoService
from linux_app_kit.single_instance import SingleInstance
from linux_app_kit.tray import MenuItem, TrayIcon, TrayState, pixmaps_of
from linux_app_kit.tray_absence import TrayAbsence
from linux_app_kit.update_service import UpdateService, UpdateState, start_again
from PySide6.QtCore import QObject, QTimer
from PySide6.QtGui import QIcon
from PySide6.QtWidgets import QApplication

from .about import CORE, IDENTITY, PROMO_ID, PROMOTED_APPS
from .actions import open_file
from .core import Core
from .pages.settings import POPUP_BESIDE_ICON
from .popup import Popup
from .style import style
from .texts import t, texts
from .tray_art import tray_images
from .window import DetailsWindow

logger = logging.getLogger(__name__)


class App(QObject):
    """Lives from the start to Exit."""

    def __init__(self, application: QApplication, instance: SingleInstance, starts_quietly: bool, ssh: Path | None):
        super().__init__()
        self._application = application
        self._instance = instance
        self._starts_quietly = starts_quietly
        self._is_first_list = True
        self._is_first_run = False
        self._replaced_settings: str | None = None
        self._last_click: tuple[int, int] | None = None
        folder = IDENTITY.config_folder
        self._preferences = Preferences(folder / "interface.json")
        self._helper = PopupHelper(IDENTITY)
        self._helper.set_wanted(self._preferences.flag(POPUP_BESIDE_ICON) is True)
        self._autostart = Autostart(IDENTITY)
        self._updates = UpdateService(IDENTITY, self) if registration.appimage() else None

        self._promo = PromoService(PROMO_ID, PROMOTED_APPS, IDENTITY.cache_folder / "promoted-apps", self)

        self._core = Core(CORE, folder, ssh, self)
        self._popup = Popup(self._core)
        self._window = DetailsWindow(self._core, self._preferences, self._promo, self._updates)
        self._tray = TrayIcon(IDENTITY.app_id, self)
        self._tray_absence = TrayAbsence(self)
        self._connect()

    def start(self) -> None:
        """Start the core, whose first messages bring up the rest."""
        registration.register(IDENTITY)
        self._core.start()
        if self._updates is not None:
            self._updates.start()

    def _connect(self) -> None:
        self._instance.shown.connect(self._window.present)
        self._core.hello.connect(self._welcome)
        self._core.texts_changed.connect(texts.load)
        self._core.settings_changed.connect(self._apply_settings)
        self._core.list_changed.connect(lambda _message: self._show_list())
        texts.changed.connect(self._show_status)
        style.changed.connect(self._show_status)
        self._tray.activated.connect(self._toggle_popup)
        self._tray.action.connect(self._do)
        self._tray.shown_changed.connect(self._tray_absence.set_shown)
        self._tray_absence.missing.connect(self._explain_missing_tray)
        self._tray_absence.over.connect(lambda: self._window.notices.dismiss("no-tray"))
        self._popup.details_requested.connect(self._open_details)
        self._window.restart_requested.connect(self._restart)
        self._window.popup_place_changed.connect(self._place_popup)
        self._application.aboutToQuit.connect(self._close)
        if self._updates is not None:
            self._updates.changed.connect(self._show_update)

    # The core

    def _welcome(self, message: dict) -> None:
        self._replaced_settings = message["replacedSettings"]
        self._is_first_run = message["isFirstRun"]
        if self._is_first_run:
            self._starts_quietly = False

    def _show_list(self) -> None:
        """The list comes last of the core's first messages, so the texts are there."""
        self._show_status()
        if self._replaced_settings:
            text = t("kit.settings.reset-notice", file=self._replaced_settings)
            self._replaced_settings = None
            notices = self._window.notices
            notices.show_notice("reset", "info", text, [(t("linux.dismiss"), lambda: notices.dismiss("reset"))])

    def _apply_settings(self, settings: dict) -> None:
        style.set_theme(settings["theme"])
        starts = self._autostart.apply(settings["startAtLogin"], self._is_first_run)
        if starts != settings["startAtLogin"]:
            self._core.change_settings(startAtLogin=starts)

    def _show_status(self) -> None:
        """Show how the servers are in the tray, and at the start the window."""
        listed = self._core.list
        state = TrayState(
            IDENTITY.name,
            listed["statusLine"],
            pixmaps_of(tray_images(listed["tray"], self._is_panel_dark())),
            (
                MenuItem("popup", t("nav.servers")),
                MenuItem("window", t("menu.open")),
                MenuItem(),
                MenuItem("logs", t("menu.logs")),
                MenuItem("exit", t("menu.exit")),
            ),
        )
        if not self._is_first_list:
            self._tray.update(state)
        elif self._core.config_path and self._core.settings:
            self._is_first_list = False
            self._tray.start(state)
            self._ask_about_popup()
            if not self._starts_quietly:
                self._window.present()

    @staticmethod
    def _is_panel_dark() -> bool:
        """GNOME's bar is dark in every theme; elsewhere panels follow the theme."""
        return "GNOME" in desktops() or style.is_dark

    # The user

    def _toggle_popup(self, x: int, y: int) -> None:
        self._last_click = (x, y)
        self._popup.toggle(x, y, is_placed=self._helper.ensure())

    def _open_popup(self) -> None:
        """Asked for in the menu, which doesn't say where the icon is, so it opens where it last did."""
        if self._last_click is None:
            self._popup.toggle(0, 0, is_placed=False)
        else:
            self._toggle_popup(*self._last_click)

    def _do(self, action: str) -> None:
        if action == "popup":
            self._open_popup()
        elif action == "window":
            self._window.present()
        elif action == "logs":
            open_file(str(IDENTITY.config_folder))
        elif action == "exit":
            self._application.quit()

    def _open_details(self, alias: str | None) -> None:
        if alias is None:
            self._window.go_to("overview")
        else:
            self._window.open_server(alias)
        self._window.present()

    def _explain_missing_tray(self, is_only_way_in: bool) -> None:
        """Say in the window why there is no icon, and open it when the user has no other way in."""
        self._window.notices.show_notice("no-tray", "problem", t("linux.no-tray"), [])
        if is_only_way_in:
            self._window.present()

    def _ask_about_popup(self) -> None:
        """On KDE, offer the popup's place once. The user can change it later in Settings."""
        if not PopupHelper.is_supported() or self._preferences.flag(POPUP_BESIDE_ICON) is not None:
            return
        actions = [
            (t("linux.popup-turn-on"), lambda: self._place_popup(True)),
            (t("linux.popup-not-now"), lambda: self._place_popup(False)),
        ]
        self._window.notices.show_notice("popup", "info", t("linux.popup-ask"), actions)

    def _place_popup(self, beside_icon: bool) -> None:
        self._preferences.set(POPUP_BESIDE_ICON, beside_icon)
        self._helper.set_wanted(beside_icon)
        self._window.notices.dismiss("popup")
        self._window.refresh()

    # Updates and the end

    def _show_update(self) -> None:
        updates = self._updates
        assert updates is not None
        if updates.state is UpdateState.AVAILABLE and updates.release is not None:
            text = t("linux.update-notice", version=updates.release.version)
            self._window.notices.show_notice("update", "update", text, [(t("kit.nav.about"), lambda: self._window.go_to("about"))])
        else:
            self._window.notices.dismiss("update")

    def _restart(self) -> None:
        self._close()
        self._instance.release()
        start_again([])
        self._application.quit()

    def _close(self) -> None:
        self._application.aboutToQuit.disconnect(self._close)
        self._popup.hide()
        self._window.hide()
        self._tray.close()
        self._helper.close()
        self._core.close()
        self._promo.close()
        if self._updates is not None:
            self._updates.close()  # last, as it may wait for an answer from the network


def main() -> int:
    """Run the app. Returns the exit code."""
    parser = argparse.ArgumentParser(prog=IDENTITY.name)
    parser.add_argument("--version", action="version", version=IDENTITY.version)
    parser.add_argument(registration.BACKGROUND_ARGUMENT, action="store_true", help="start in the tray, without a window")
    parser.add_argument("--ssh", type=Path, help=argparse.SUPPRESS)  # another .ssh folder, for testing
    options = parser.parse_args()

    QApplication.setDesktopFileName(IDENTITY.app_id)
    QApplication.setApplicationName(IDENTITY.app_id)
    # No display name: Qt would add it to every title, and the popup's title is read by its KWin helper.
    application = QApplication(sys.argv[:1])
    application.setWindowIcon(QIcon(str(IDENTITY.icon)))
    application.setQuitOnLastWindowClosed(False)

    instance = SingleInstance(IDENTITY.app_id)
    if not instance.claim():
        if not options.background:
            instance.show_running()
        return 0

    end_quietly_without_files()
    start_logging(IDENTITY.config_folder)
    logger.info("%s %s on %s", IDENTITY.name, IDENTITY.version, ", ".join(sorted(desktops())) or "an unknown desktop")
    style.start()
    app = App(application, instance, options.background, options.ssh)
    app.start()

    # Python only hears a signal between two of its own steps, so give it one now and then.
    signal.signal(signal.SIGTERM, lambda *_: application.quit())
    signal.signal(signal.SIGINT, lambda *_: application.quit())
    beat = QTimer()
    beat.timeout.connect(lambda: None)
    beat.start(500)
    return application.exec()
