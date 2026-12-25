"""Starting other programs from inside an AppImage."""

import ctypes
import os
import signal
import subprocess
from collections.abc import Sequence

# Set by the AppImage runtime or by our AppRun. They are about this app's bundled files, and would send other
# programs, and copies of this app that they start, to a mount that is gone once the app ends.
_OWN_VARIABLES = ("APPDIR", "APPIMAGE", "ARGV0", "OWD", "SSL_CERT_FILE", "QT_PLUGIN_PATH", "QT_QPA_PLATFORM_PLUGIN_PATH")


def child_environment() -> dict[str, str]:
    """The user's environment without what only this app needs."""
    environment = dict(os.environ)
    if "APPDIR" in environment:
        for name in _OWN_VARIABLES:
            environment.pop(name, None)
    return environment


def start_detached(command: Sequence[str]) -> None:
    """Start a program that lives on when the app ends. Raises OSError when it can't be started."""
    subprocess.Popen(
        command,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        env=child_environment(),
        cwd=os.path.expanduser("~"),
        start_new_session=True,
    )


def end_quietly_without_files() -> None:
    """End at once, without a crash report, when the AppImage's files disappear while the app still runs.

    At sign-out the desktop stops every process of the app together. The one that provides the files is often gone
    first, and whatever the app then reads next raises SIGBUS. The handler is the system's own _exit, because by then
    nothing of ours, Python included, can be read any more.
    """
    if "APPDIR" not in os.environ:
        return
    libc = ctypes.CDLL(None)
    libc.signal.argtypes = [ctypes.c_int, ctypes.c_void_p]
    libc.signal.restype = ctypes.c_void_p
    libc.signal(signal.SIGBUS, ctypes.cast(libc._exit, ctypes.c_void_p))
