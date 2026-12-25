"""Runs the packaged app with nothing but its own files. Started by AppRun."""

import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE / "site")]

from tray_control.app import main  # noqa: E402

if __name__ == "__main__":
    sys.exit(main())
