"""Draws the app's windows into PNG files without a desktop, for a look at a change: npm run preview:linux.

Runs the real interface with the core built with pretend servers. Usage: preview.py <core> <fixture> <ssh config> <out>
[light|dark] [language]
"""

import os
import shutil
import sys
import tempfile
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"

from linux_app_kit.files import Preferences
from linux_app_kit.promo_service import PromoService
from PySide6.QtCore import QEventLoop, QTimer
from PySide6.QtWidgets import QApplication

from tray_control import dialogs
from tray_control.about import PROMO_ID, PROMOTED_APPS
from tray_control.core import Core
from tray_control.popup import Popup
from tray_control.style import style
from tray_control.texts import texts
from tray_control.window import DetailsWindow

LAYOUTS = ("graphs", "bars", "boxes", "tiles")


def wait(milliseconds: int) -> None:
    """Let the app run."""
    loop = QEventLoop()
    QTimer.singleShot(milliseconds, loop.quit)
    loop.exec()


def main() -> None:
    """Take every picture."""
    core_program, fixture, config, out = (Path(argument).resolve() for argument in sys.argv[1:5])
    theme = sys.argv[5] if len(sys.argv) > 5 else "dark"
    language = sys.argv[6] if len(sys.argv) > 6 else "en-US"
    out.mkdir(parents=True, exist_ok=True)
    os.environ["TRAY_CONTROL_DEMO"] = str(fixture)
    home = Path(tempfile.mkdtemp())
    (home / ".ssh").mkdir()
    shutil.copy(config, home / ".ssh/config")

    application = QApplication([])
    application.setQuitOnLastWindowClosed(False)
    style.start()
    core = Core(core_program, home / "config", home / ".ssh")
    core.texts_changed.connect(texts.load)
    core.settings_changed.connect(lambda settings: style.set_theme(settings["theme"]))
    popup = Popup(core)
    promo = PromoService(PROMO_ID, PROMOTED_APPS, home / "promoted-apps")
    window = DetailsWindow(core, Preferences(home / "interface.json"), promo, None)
    core.start()
    while not core.list["available"]:
        wait(100)
    wait(300)

    def shoot(widget, name: str) -> None:
        widget.grab().save(str(out / f"{name}.png"))

    core.change_settings(theme=theme, language=language, startAtLogin=False, checkImageUpdates=True)
    window.present()
    window.resize(980, 880)  # the pretend screen is smaller
    wait(300)
    shoot(window, "empty")
    dialog = dialogs._AddDialog(window, core)
    dialog.show()
    wait(200)
    shoot(dialog, "add-pick")
    dialog._show(False)
    wait(200)
    shoot(dialog, "add-form")
    dialog.close()

    for name in [server["alias"] for server in core.list["available"]]:
        core.send("addFromConfig", alias=name)
    popup.open((0, 0), is_placed=True)
    wait(12000)
    for layout in LAYOUTS:
        core.change_settings(layout=layout)
        wait(1300)
        bar = popup._scroll.verticalScrollBar()
        print(layout, "scrolls by", bar.maximum(), popup.size())
        shoot(popup, f"popup-{layout}")
        shoot(window, f"overview-{layout}")
    popup.close()

    def shoot_down(server: dict) -> None:
        """The Edit dialog, the question before a stack is taken down, and that stack when it is."""
        dialog = dialogs._SaveDialog(window, core, "Edit", "Save", server)
        dialog.content.addWidget(dialog.form)
        dialog.form._stack_folders.setText("/servers")
        dialog.show()
        wait(200)
        shoot(dialog, "edit-web")
        dialog.submit()
        wait(2500)
        inner = window._server.scroll.widget()
        stack = next(stack for stack in window._server._page["docker"]["stacks"] if stack["id"] == "proxy")
        question = next(action for action in stack["actions"] if action["verb"] == "down")["confirm"]
        print(question["title"], question["body"], sep="\n")
        core.send("act", alias="web", verb="down", stack="proxy")
        for _ in range(40):
            wait(1000)
            if any(stack["id"] == "proxy" and stack["folder"] for stack in window._server._page["docker"]["stacks"]):
                break
        window._server._stacks._opened["proxy"] = True
        window._server._stacks._build()
        wait(200)
        shoot(inner, "down-web")

    for server in list(core.list["rows"]):
        window.open_server(server["alias"])
        wait(1500)
        name = server["alias"].replace(" ", "-")
        shoot(window, f"page-{name}")
        inner = window._server.scroll.widget()
        shoot(inner, f"page-{name}-all")
        page = window._server._page
        if page["docker"] and page["docker"]["updates"]:
            dialog = dialogs.UpdateDialog(window, page["name"], page["docker"]["updates"])
            dialog.show()
            wait(200)
            shoot(dialog, f"update-{name}")
            containers = dialog.picked()
            dialog.close()
            core.send("updateContainers", alias=server["alias"], containers=containers)
            wait(3500)
            shoot(inner, f"operation-{name}")
        if server["alias"] == "web":
            shoot_down(server)
    for page in ("apps", "about", "settings"):
        window.go_to(page)
        wait(2000 if page == "apps" else 300)  # there is no network, so it shows the packaged ones after a moment
        shoot(window, page)
        shoot(window._pages.currentWidget().scroll.widget(), f"{page}-all")
    core.close()
    promo.close()
    shutil.rmtree(home)


main()
