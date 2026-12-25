"""The app's icon in the desktop's tray.

Speaks the desktop's own protocols (StatusNotifierItem for the icon, dbusmenu for its menu) instead of using
QSystemTrayIcon, because only they tell where the icon was clicked. The D-Bus side has a thread of its own; Qt's
signals carry what the user does back to the interface's thread.
"""

import asyncio
import logging
import sys
import threading
from collections.abc import Sequence
from dataclasses import dataclass, field

from dbus_fast import BusType, Message, MessageType, PropertyAccess, Variant
from dbus_fast.aio import MessageBus
from dbus_fast.service import ServiceInterface, dbus_method, dbus_property, dbus_signal
from PySide6.QtCore import QObject, Signal
from PySide6.QtGui import QImage

logger = logging.getLogger(__name__)

_WATCHER = "org.kde.StatusNotifierWatcher"
_WATCHER_PATH = "/StatusNotifierWatcher"
_ITEM_PATH = "/StatusNotifierItem"
_MENU_PATH = "/Menu"


@dataclass(frozen=True)
class MenuItem:
    """A line of the icon's menu. One without a label is a separator."""

    action: str = ""
    label: str = ""


@dataclass(frozen=True)
class TrayState:
    """What the icon shows."""

    title: str
    tooltip: str = ""
    pixmaps: list = field(default_factory=list)
    """From pixmaps_of."""
    menu: Sequence[MenuItem] = ()


def pixmaps_of(images: Sequence[QImage]) -> list:
    """Pictures in several sizes as the protocol has them: width, height, and ARGB with the most significant byte first."""
    pixmaps = []
    for image in images:
        image = image.convertToFormat(QImage.Format.Format_ARGB32)
        data = bytearray(bytes(image.constBits())[: image.sizeInBytes()])
        if sys.byteorder == "little":
            data[0::4], data[1::4], data[2::4], data[3::4] = data[3::4], data[2::4], data[1::4], data[0::4]
        pixmaps.append([image.width(), image.height(), bytes(data)])
    return pixmaps


# The D-Bus interfaces. Their members are the protocols' own names and types, which the annotations declare.
# ruff: noqa: N802, F821, F722


class _Menu(ServiceInterface):
    """The menu, which the desktop draws. An item's number is its place, counted from 1."""

    def __init__(self, on_action):
        super().__init__("com.canonical.dbusmenu")
        self._on_action = on_action
        self._items: Sequence[MenuItem] = ()
        self._revision = 1

    def set_items(self, items: Sequence[MenuItem]) -> None:
        if list(items) != list(self._items):
            self._items = items
            self._revision += 1
            self.LayoutUpdated()

    def _properties(self, number: int) -> dict:
        if number == 0:
            return {"children-display": Variant("s", "submenu")}
        if not 1 <= number <= len(self._items):
            return {}
        label = self._items[number - 1].label
        if not label:
            return {"type": Variant("s", "separator")}
        return {"label": Variant("s", label.replace("_", "__"))}  # one underscore would mark a shortcut letter

    @dbus_property(access=PropertyAccess.READ)
    def Version(self) -> "u":
        return 3

    @dbus_property(access=PropertyAccess.READ)
    def TextDirection(self) -> "s":
        return "ltr"

    @dbus_property(access=PropertyAccess.READ)
    def Status(self) -> "s":
        return "normal"

    @dbus_property(access=PropertyAccess.READ)
    def IconThemePath(self) -> "as":
        return []

    @dbus_signal()
    def LayoutUpdated(self) -> "ui":
        return [self._revision, 0]

    @dbus_method()
    def GetLayout(self, parent: "i", depth: "i", names: "as") -> "u(ia{sv}av)":
        children = []
        if parent == 0 and depth != 0:
            numbers = range(1, len(self._items) + 1)
            children = [Variant("(ia{sv}av)", [number, self._properties(number), []]) for number in numbers]
        return [self._revision, [parent, self._properties(parent), children]]

    @dbus_method()
    def GetGroupProperties(self, numbers: "ai", names: "as") -> "a(ia{sv})":
        return [[number, self._properties(number)] for number in numbers or range(len(self._items) + 1)]

    @dbus_method()
    def GetProperty(self, number: "i", name: "s") -> "v":
        return self._properties(number).get(name, Variant("s", ""))

    @dbus_method()
    def Event(self, number: "i", event: "s", data: "v", timestamp: "u"):
        if event == "clicked" and 1 <= number <= len(self._items):
            self._on_action(self._items[number - 1].action)

    @dbus_method()
    def EventGroup(self, events: "a(isvu)") -> "ai":
        for number, event, _data, _timestamp in events:
            if event == "clicked" and 1 <= number <= len(self._items):
                self._on_action(self._items[number - 1].action)
        return []

    @dbus_method()
    def AboutToShow(self, number: "i") -> "b":
        return False

    @dbus_method()
    def AboutToShowGroup(self, numbers: "ai") -> "aiai":
        return [[], []]


class _Icon(ServiceInterface):
    """The icon itself."""

    def __init__(self, app_id: str, on_activated):
        super().__init__("org.kde.StatusNotifierItem")
        self._app_id = app_id
        self._on_activated = on_activated
        self._state = TrayState("")

    def set_state(self, state: TrayState) -> None:
        before, self._state = self._state, state
        if state.pixmaps != before.pixmaps:
            self.NewIcon()
        if (state.title, state.tooltip) != (before.title, before.tooltip):
            self.NewToolTip()

    @dbus_property(access=PropertyAccess.READ)
    def Category(self) -> "s":
        return "ApplicationStatus"

    @dbus_property(access=PropertyAccess.READ)
    def Id(self) -> "s":
        return self._app_id

    @dbus_property(access=PropertyAccess.READ)
    def Title(self) -> "s":
        return self._state.title

    @dbus_property(access=PropertyAccess.READ)
    def Status(self) -> "s":
        return "Active"

    @dbus_property(access=PropertyAccess.READ)
    def WindowId(self) -> "i":
        return 0

    @dbus_property(access=PropertyAccess.READ)
    def IconName(self) -> "s":
        return ""

    @dbus_property(access=PropertyAccess.READ)
    def IconPixmap(self) -> "a(iiay)":
        return self._state.pixmaps

    @dbus_property(access=PropertyAccess.READ)
    def ToolTip(self) -> "(sa(iiay)ss)":
        return ["", [], self._state.title, self._state.tooltip]

    @dbus_property(access=PropertyAccess.READ)
    def ItemIsMenu(self) -> "b":
        return False

    @dbus_property(access=PropertyAccess.READ)
    def Menu(self) -> "o":
        return _MENU_PATH

    @dbus_signal()
    def NewIcon(self):
        pass

    @dbus_signal()
    def NewToolTip(self):
        pass

    @dbus_method()
    def Activate(self, x: "i", y: "i"):
        self._on_activated(x, y)

    @dbus_method()
    def SecondaryActivate(self, x: "i", y: "i"):
        self._on_activated(x, y)

    @dbus_method()
    def ContextMenu(self, x: "i", y: "i"):
        pass  # every desktop that shows the icon draws its menu itself

    @dbus_method()
    def Scroll(self, delta: "i", orientation: "s"):
        pass


class TrayIcon(QObject):
    """The icon for as long as the app runs. It comes back by itself when the desktop's panel restarts."""

    activated = Signal(int, int)
    """Clicked at this place on the screen, in the desktop's own units (see kwin.py)."""

    action = Signal(str)
    """An item of its menu was picked."""

    shown_changed = Signal(bool)
    """Whether the desktop has a tray that shows it. Sent once at the start, and when that changes."""

    def __init__(self, app_id: str, parent: QObject | None = None):
        super().__init__(parent)
        self._icon = _Icon(app_id, self.activated.emit)
        self._menu = _Menu(self.action.emit)
        self._bus: MessageBus | None = None
        self._is_shown: bool | None = None
        self._loop = asyncio.new_event_loop()
        self._thread = threading.Thread(target=self._run, name="tray", daemon=True)

    def start(self, state: TrayState) -> None:
        """Show the icon."""
        self._apply(state)
        self._thread.start()

    def update(self, state: TrayState) -> None:
        """Change what it shows."""
        self._loop.call_soon_threadsafe(self._apply, state)

    def close(self) -> None:
        """Take the icon away, if it was ever shown."""
        if not self._thread.is_alive():
            self._loop.close()
            return
        self._loop.call_soon_threadsafe(self._loop.stop)
        self._thread.join(timeout=2)

    # The rest runs on the tray's own thread.

    def _run(self) -> None:
        asyncio.set_event_loop(self._loop)
        task = self._loop.create_task(self._connect())
        task.add_done_callback(self._connected)
        self._loop.run_forever()
        if self._bus is not None:
            self._bus.disconnect()

    def _connected(self, task: asyncio.Task) -> None:
        if not task.cancelled() and (error := task.exception()):
            logger.warning("No tray icon: %s", error)
            self._set_shown(False)

    def _apply(self, state: TrayState) -> None:
        self._icon.set_state(state)
        self._menu.set_items(state.menu)

    async def _connect(self) -> None:
        self._bus = await MessageBus(bus_type=BusType.SESSION).connect()
        self._bus.export(_ITEM_PATH, self._icon)
        self._bus.export(_MENU_PATH, self._menu)
        self._bus.add_message_handler(self._on_message)
        await self._call(
            "org.freedesktop.DBus",
            "/org/freedesktop/DBus",
            "org.freedesktop.DBus",
            "AddMatch",
            "s",
            [f"type='signal',interface='org.freedesktop.DBus',member='NameOwnerChanged',arg0='{_WATCHER}'"],
        )
        await self._register()

    def _on_message(self, message: Message) -> None:
        """The panel started or stopped."""
        if message.message_type == MessageType.SIGNAL and message.member == "NameOwnerChanged" and message.body[0] == _WATCHER:
            if message.body[2]:
                self._loop.create_task(self._register())
            else:
                self._set_shown(False)

    async def _register(self) -> None:
        reply = await self._call(_WATCHER, _WATCHER_PATH, _WATCHER, "RegisterStatusNotifierItem", "s", [_ITEM_PATH])
        self._set_shown(reply.message_type != MessageType.ERROR)

    async def _call(self, destination: str, path: str, interface: str, member: str, signature: str, body: list) -> Message:
        assert self._bus is not None
        return await self._bus.call(Message(destination=destination, path=path, interface=interface, member=member, signature=signature, body=body))

    def _set_shown(self, is_shown: bool) -> None:
        if is_shown != self._is_shown:
            self._is_shown = is_shown
            logger.info("The desktop %s the tray icon", "shows" if is_shown else "doesn't show")
            self.shown_changed.emit(is_shown)
