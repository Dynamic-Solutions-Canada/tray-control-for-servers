"""Puts the AppImage together. Runs inside the builder container; package.sh starts it."""

import compileall
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from collections.abc import Iterator
from pathlib import Path
from py_compile import PycInvalidationMode

ROOT = Path("/src")
SOURCE = ROOT / "linux"
BUILT = ROOT / ".artifacts/linux"
LICENSES = SOURCE / "packaging/licenses"
SITE = Path("/opt/site")
PYTHON = "python3.11"
APP_ID = "ca.dynamicsolutions.traycontrolforservers"

# These must be the user's own: the C library, the graphics drivers and what those share with us.
FROM_HOST = re.compile(
    r"^(?:ld-linux|lib(?:c|m|pthread|dl|rt|resolv|util|anl)\.so|libstdc\+\+\.|libgcc_s\.|lib(?:GL|EGL|GLX|GLdispatch|OpenGL|gbm|drm|vulkan)[.-]?)"
)

# Of everything Qt brings, what an app of widgets needs. The GTK theme would bring all of GTK.
QT_PLUGINS = {
    "platforms": {"libqwayland.so", "libqxcb.so", "libqoffscreen.so"},
    "platformthemes": {"libqxdgdesktopportal.so"},
    "platforminputcontexts": {"libcomposeplatforminputcontextplugin.so", "libibusplatforminputcontextplugin.so"},
    "imageformats": {"libqsvg.so"},
    "iconengines": None,
    "wayland-shell-integration": None,
    "wayland-decoration-client": None,
    "wayland-graphics-integration-client": None,
    "xcbglintegrations": None,
}
PYSIDE_MODULES = {"QtCore", "QtGui", "QtWidgets", "QtNetwork", "QtDBus", "QtSvg"}
NOT_CODE = shutil.ignore_patterns("__pycache__", "*.pyc", "*.pyi", "test", "tests", "idlelib", "tkinter", "ensurepip", "lib2to3", "pydoc_data")


def run(*command: object, **options) -> str:
    """Run a program, and return what it printed."""
    return subprocess.run([str(part) for part in command], check=True, text=True, stdout=subprocess.PIPE, **options).stdout


def copy_app(appdir: Path, version: str) -> None:
    """Our own files: the interface, the kit, the core, and what the desktop shows of the app."""
    app = appdir / "usr/app"
    shutil.copytree(SOURCE / "tray_control", app / "tray_control", ignore=NOT_CODE)
    shutil.copytree(SOURCE / "kit/linux_app_kit", app / "linux_app_kit", ignore=NOT_CODE)
    shutil.copy2(SOURCE / "packaging/start.py", app)
    (app / "core").mkdir()
    shutil.copy2(BUILT / "core/tray-control-core", app / "core")
    resources = app / "resources"
    resources.mkdir()
    icon = ROOT / "assets/generated/icon-256.png"
    shutil.copy2(icon, resources / "icon.png")
    shutil.copy2("/etc/ssl/certs/ca-certificates.crt", resources)
    shutil.copytree(ROOT / "external/promo/Assets/PromotedApps", resources / "promoted-apps")
    (resources / "VERSION").write_text(version + "\n")

    shutil.copy2(SOURCE / "packaging/AppRun", appdir)
    shutil.copy2(icon, appdir / f"{APP_ID}.png")
    (appdir / ".DirIcon").symlink_to(f"{APP_ID}.png")
    # AppImage managers copy this entry; StartupWMClass is how the desktop then knows which windows belong to it.
    entry = appdir / f"{APP_ID}.desktop"
    entry.write_text(
        "[Desktop Entry]\nType=Application\nName=Tray Control for Servers\nExec=AppRun\n"
        f"Icon={APP_ID}\nTerminal=false\nCategories=System;Monitor;\nStartupWMClass={APP_ID}\nX-AppImage-Version={version}\n"
    )
    run("desktop-file-validate", entry)


def copy_python(appdir: Path) -> None:
    """Python with its standard library, and the parts of Qt that are used."""
    (appdir / "usr/bin").mkdir()
    shutil.copy2(f"/usr/bin/{PYTHON}", appdir / "usr/bin")
    shutil.copytree(f"/usr/lib/{PYTHON}", appdir / f"usr/lib/{PYTHON}", ignore=NOT_CODE)
    site = appdir / "usr/app/site"
    site.mkdir()
    for package in ("dbus_fast", "shiboken6"):
        shutil.copytree(SITE / package, site / package, ignore=NOT_CODE)

    pyside = site / "PySide6"
    pyside.mkdir()
    for path in (SITE / "PySide6").iterdir():
        is_module = path.name.split(".")[0] in PYSIDE_MODULES and path.suffix == ".so"
        if is_module or path.name in ("__init__.py", "_config.py", "_git_pyside_version.py") or path.name.startswith("libpyside6.abi3"):
            shutil.copy2(path, pyside)
    for folder, wanted in QT_PLUGINS.items():
        source = SITE / "PySide6/Qt/plugins" / folder
        target = pyside / "Qt/plugins" / folder
        target.mkdir(parents=True)
        for path in source.glob("*.so"):
            if wanted is None or path.name in wanted:
                shutil.copy2(path, target)


def programs_in(folder: Path) -> Iterator[Path]:
    """Every program and library."""
    for path in folder.rglob("*"):
        if path.is_file() and not path.is_symlink():
            with path.open("rb") as stream:
                if stream.read(4) == b"\x7fELF":
                    yield path


def add_libraries(appdir: Path) -> set[Path]:
    """Add every library something needs, and tell each file where they are. Returns those that came from Debian."""
    libraries = appdir / "usr/lib"
    environment = {**os.environ, "LD_LIBRARY_PATH": f"{SITE}/PySide6/Qt/lib:{SITE}/PySide6:{SITE}/shiboken6"}
    core = appdir / "usr/app/core/tray-control-core"  # needs only what every system has, and changing it would break it
    waiting = [path for path in programs_in(appdir) if path != core]
    debian: set[Path] = set()
    while waiting:
        path = waiting.pop()
        result = subprocess.run(["ldd", path], env=environment, text=True, capture_output=True, check=False)
        for line in result.stdout.splitlines():
            name, separator, origin = line.strip().partition(" => ")
            if not separator or FROM_HOST.match(name):
                continue
            if origin.startswith("not found"):
                raise SystemExit(f"{path.name} needs {name}, which the builder image doesn't have")
            if (libraries / name).exists() or name.startswith(("libpyside6", "libshiboken6")):
                continue
            source = Path(origin.split(" (")[0])
            shutil.copy2(source.resolve(), libraries / name)
            waiting.append(libraries / name)
            if SITE not in source.parents:
                debian.add(source)

    site = appdir / "usr/app/site"
    for path in programs_in(appdir):
        if path == core:
            continue
        places = [libraries, site / "PySide6", site / "shiboken6"]
        search = ":".join("$ORIGIN/" + os.path.relpath(place, path.parent) for place in places)
        run("patchelf", "--set-rpath", search, path)
    return debian


def packages_in_core() -> list[str]:
    """The NuGet packages the core was built with. Each needs its licence in packaging/licenses, or this fails."""
    libraries = json.loads((SOURCE / "core/obj/project.assets.json").read_text())["libraries"]
    names = {library.split("/")[0] for library in libraries}
    return sorted(names - {"Microsoft.NET.ILLink.Tasks"})  # only used while building


def write_notices(appdir: Path, debian: set[Path]) -> None:
    """One file with the licence of everything that isn't ours (HYG-3)."""
    packages = {PYTHON, f"lib{PYTHON}-stdlib", "ca-certificates"}
    for library in debian:
        found = subprocess.run(["dpkg-query", "-S", f"*/{library.resolve().name}"], text=True, capture_output=True, check=False).stdout
        owners = {line.split(":")[0] for line in found.splitlines()}
        if not owners:
            raise SystemExit(f"No package, and so no licence, found for {library}")
        packages |= owners

    common = Path("/usr/share/common-licenses")
    parts = [
        ("Tray Control for Servers for Linux contains the software below.", ""),
        ("Qt 6 and PySide6, used under the LGPL, version 3. Their source code is at https://download.qt.io and "
         "https://code.qt.io/pyside/pyside-setup. They are separate files, which you may replace: "
         "extract this AppImage with --appimage-extract.",
         (common / "LGPL-3").read_text() + "\n" + (common / "GPL-3").read_text()),
        ("dbus-fast", next(SITE.glob("dbus_fast-*.dist-info/licenses/LICENSE")).read_text()),
        (".NET", (BUILT / "licenses/dotnet.txt").read_text(errors="replace")),
        *((name, (LICENSES / f"{name.lower()}.txt").read_text()) for name in packages_in_core()),
        ("AppImage runtime (https://github.com/AppImage/type2-runtime), with libfuse and squashfuse",
         (LICENSES / "appimage-runtime.txt").read_text()),
    ]  # fmt: skip
    for package in sorted(packages):
        parts.append((f"{package} (from Debian 12)", Path(f"/usr/share/doc/{package}/copyright").read_text(errors="replace")))
    line = "=" * 78
    text = "\n\n".join(f"{line}\n{title}\n{line}\n\n{body}".rstrip() for title, body in parts)
    (appdir / "usr/app/resources/THIRD-PARTY-NOTICES.txt").write_text(text + "\n")


def check(appdir: Path) -> None:
    """Start it far enough to load everything it uses."""
    environment = {"PATH": "/usr/bin:/bin", "HOME": "/tmp", "QT_QPA_PLATFORM": "offscreen", "APPDIR": str(appdir)}
    version = run(appdir / "AppRun", "--version", env=environment).strip()
    print(f"Starts, as version {version}")


def main() -> None:
    """Build it for the version given."""
    version = sys.argv[1]
    target = ROOT / f".artifacts/packages/{version}/TrayControlForServers-{version}-linux-x64.AppImage"
    with tempfile.TemporaryDirectory() as temporary:
        appdir = Path(temporary) / "AppDir"
        appdir.mkdir()
        copy_app(appdir, version)
        copy_python(appdir)
        debian = add_libraries(appdir)
        write_notices(appdir, debian)
        # The mounted image can't be written to, so without these Python would compile everything at every start.
        compileall.compile_dir(appdir / "usr", quiet=1, workers=4, stripdir=str(appdir), invalidation_mode=PycInvalidationMode.UNCHECKED_HASH)
        check(appdir)

        payload = Path(temporary) / "payload"
        run("mksquashfs", appdir, payload, "-noappend", "-all-root", "-comp", "zstd", "-Xcompression-level", "19", "-no-progress", "-quiet")
        finished = target.with_suffix(".new")
        with finished.open("wb") as image:
            for part in (BUILT / "runtime/runtime-x86_64", payload):
                with part.open("rb") as stream:
                    shutil.copyfileobj(stream, image)
        finished.chmod(0o755)
        finished.replace(target)
    digest = hashlib.sha256(target.read_bytes()).hexdigest()
    print(f"{target.relative_to(ROOT)}  {target.stat().st_size / 1e6:.0f} MB  sha256 {digest}")


main()
