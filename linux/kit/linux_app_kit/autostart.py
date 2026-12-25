"""Starting at sign-in, which the user can change in the app and in the desktop's own settings."""

from . import registration
from .identity import AppIdentity


class Autostart:
    """Lets whoever changed it last decide: the app's own switch, or the desktop's settings while the app didn't run."""

    def __init__(self, identity: AppIdentity):
        self._identity = identity
        self._is_on: bool | None = None

    def apply(self, wanted: bool, is_first_run: bool) -> bool:
        """Follow the app's switch whenever its settings are read or change.

        Returns what counts. When that isn't what was wanted, the switch should be changed to it.
        """
        if registration.appimage() is None:
            return wanted  # running from source, which nothing starts at sign-in
        if self._is_on is None and not is_first_run:
            self._is_on = registration.follow_autostart(self._identity)
            return self._is_on
        if wanted != self._is_on:
            registration.set_autostart(self._identity, wanted)
            self._is_on = wanted
        return wanted
