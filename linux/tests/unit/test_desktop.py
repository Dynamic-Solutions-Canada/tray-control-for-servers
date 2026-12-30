"""What the app leaves on the desktop, and the programs it starts."""

import os
import subprocess
import sys
from unittest import mock

from linux_app_kit import kwin, processes, registration, terminal
from linux_app_kit.autostart import Autostart

from .support import HomeTest


class PopupCaptionTests(HomeTest):
    """What the popup's title tells the KWin script."""

    def test_place(self):
        with mock.patch.object(kwin, "_uses_native_pixels", return_value=False):
            self.assertEqual("tray-popup -5 20 logical", kwin.popup_caption((-5, 20)))
        self.assertEqual("tray-popup pointer", kwin.popup_caption(None))


class RegistrationTests(HomeTest):
    """The menu entry, and starting at sign-in."""

    def setUp(self):
        super().setUp()
        self.menu = self.home / ".local/share/applications/ca.example.app.desktop"
        self.autostart = self.home / ".config/autostart/ca.example.app.desktop"

    def use_image(self, name):
        """Run from an AppImage with this name."""
        image = self.home / name
        image.write_bytes(b"")
        os.environ["APPIMAGE"] = str(image)
        return image

    def test_from_source_nothing_is_added(self):
        registration.register(self.identity)
        registration.set_autostart(self.identity, True)
        self.assertFalse(self.menu.exists() or self.autostart.exists())

    def test_menu_follows_the_file(self):
        self.use_image("first.AppImage")
        registration.register(self.identity)
        moved = self.use_image("second.AppImage")
        registration.register(self.identity)
        self.assertIn(f'Exec="{moved}"\n', self.menu.read_text())
        self.assertEqual(b"picture", (self.home / ".local/share/icons/hicolor/256x256/apps/ca.example.app.png").read_bytes())

    def test_hidden_while_a_manager_has_an_entry(self):
        image = self.use_image("my 100% app.appimage")
        registration.register(self.identity)
        self.assertNotIn("NoDisplay", self.menu.read_text())

        # As Gear Lever writes it, as AppImageLauncher does, and as this kit quotes it.
        other = self.menu.with_name("example.desktop")
        for command in (f"env DESKTOPINTEGRATION=1 '{image}'", f'"{image}" %U', registration.quote_argument(str(image))):
            other.write_text(f"[Desktop Entry]\nType=Application\nName=Example\nExec={command}\n")
            registration.register(self.identity)
            self.assertIn("NoDisplay=true\n", self.menu.read_text(), command)
            self.assertNotIn("StartupWMClass", self.menu.read_text())
            subprocess.run(["desktop-file-validate", self.menu], check=True)
            other.unlink()
            registration.register(self.identity)
            self.assertNotIn("NoDisplay", self.menu.read_text())

    def test_unrelated_entries_do_not_hide_it(self):
        image = self.use_image("app.AppImage")
        self.menu.parent.mkdir(parents=True)
        for name, text in {
            "hidden": f"[Desktop Entry]\nExec={image}\nNoDisplay=true\n",
            "argument": f"[Desktop Entry]\nExec=editor {image}\n",
            "action": f"[Desktop Entry]\nExec=editor\n[Desktop Action x]\nExec={image}\n",
            "gone": "[Desktop Entry]\nExec=/gone.AppImage\n",
            "broken": '[Desktop Entry]\nExec="\n',
        }.items():
            self.menu.with_name(f"{name}.desktop").write_text(text)
        self.menu.with_name("binary.desktop").write_bytes(b"\xff\xfe")
        registration.register(self.identity)
        self.assertNotIn("NoDisplay", self.menu.read_text())

    def test_autostart_on_and_off(self):
        image = self.use_image("app.AppImage")
        registration.set_autostart(self.identity, True)
        self.assertIn(f'Exec="{image}" --background\n', self.autostart.read_text())
        registration.set_autostart(self.identity, False)
        registration.set_autostart(self.identity, False)
        self.assertFalse(self.autostart.exists())

    def test_autostart_follows_the_desktops_settings(self):
        self.use_image("app.AppImage")
        self.assertTrue(Autostart(self.identity).apply(True, is_first_run=True))
        entry = self.autostart.read_text()
        self.assertTrue(Autostart(self.identity).apply(True, is_first_run=False))

        # Turned off there, in each of the ways desktops do it.
        for changed in (entry.replace("enabled=true", "enabled=false"), entry + "Hidden=true\n"):
            self.autostart.write_text(changed)
            starts = Autostart(self.identity)
            self.assertFalse(starts.apply(True, is_first_run=False))
            self.assertFalse(starts.apply(False, is_first_run=False))
            self.assertEqual(changed, self.autostart.read_text())
            self.autostart.write_text(changed)
        self.autostart.unlink()
        starts = Autostart(self.identity)
        self.assertFalse(starts.apply(True, is_first_run=False))
        self.assertFalse(self.autostart.exists())

        # The app's own switch turns it on again.
        self.assertFalse(starts.apply(False, is_first_run=False))
        self.assertTrue(starts.apply(True, is_first_run=False))
        self.assertEqual(entry, self.autostart.read_text())

    def test_autostart_follows_a_moved_file(self):
        self.use_image("first.AppImage")
        registration.set_autostart(self.identity, True)
        moved = self.use_image("second.AppImage")
        self.assertTrue(Autostart(self.identity).apply(True, is_first_run=False))
        self.assertIn(f'Exec="{moved}" --background\n', self.autostart.read_text())

    def test_entries_are_valid(self):
        self.use_image('it\'s 100% "mine" $HOME `x` \\.AppImage')
        registration.register(self.identity)
        subprocess.run(["desktop-file-validate", self.menu], check=True)

    def test_quoting(self):
        self.assertEqual('"/a b/50%%"', registration.quote_argument("/a b/50%"))
        self.assertEqual('"/\\\\$x"', registration.quote_argument("/$x"))
        with self.assertRaises(ValueError):
            registration.quote_argument("/a\nExec=evil")


class ProcessTests(HomeTest):
    """The environment of programs the app starts, and how the app ends."""

    def test_other_programs_dont_see_the_appimage(self):
        os.environ.update(APPDIR="/tmp/mount", APPIMAGE="/a", SSL_CERT_FILE="/tmp/mount/x", LANG="de_DE")
        environment = processes.child_environment()
        self.assertEqual("de_DE", environment["LANG"])
        self.assertFalse({"APPDIR", "APPIMAGE", "SSL_CERT_FILE"} & set(environment))

    def test_the_users_own_variables_stay(self):
        os.environ["SSL_CERT_FILE"] = "/mine"
        self.assertEqual("/mine", processes.child_environment()["SSL_CERT_FILE"])

    def test_no_crash_when_the_files_are_gone(self):
        code = "import os, signal; from linux_app_kit import processes; processes.end_quietly_without_files(); os.kill(os.getpid(), signal.SIGBUS)"
        environment = {"PYTHONPATH": ":".join(sys.path)}
        self.assertEqual(-7, subprocess.run([sys.executable, "-c", code], env=environment).returncode)
        self.assertEqual(7, subprocess.run([sys.executable, "-c", code], env={**environment, "APPDIR": "/x"}).returncode)


class TerminalTests(HomeTest):
    """Choosing a terminal, and what it is told to run."""

    def find(self, installed, desktop="", chosen=""):
        """The terminal used when these are installed."""
        os.environ.update(XDG_CURRENT_DESKTOP=desktop, TERMINAL=chosen)
        with mock.patch("shutil.which", lambda name: f"/usr/bin/{name}" if name in installed else None):
            return terminal.find_terminal()

    def test_choice(self):
        everything = {"xterm", "konsole", "gnome-terminal", "xdg-terminal-exec", "kitty"}
        self.assertEqual(["kitty", "--single-instance"], self.find(everything, "KDE", "kitty --single-instance"))
        self.assertEqual(["/usr/bin/xdg-terminal-exec"], self.find(everything, "KDE"))
        without = everything - {"xdg-terminal-exec"}
        self.assertEqual(["/usr/bin/konsole", "-e"], self.find(without, "KDE"))
        self.assertEqual(["/usr/bin/gnome-terminal", "--"], self.find(without, "ubuntu:GNOME"))
        self.assertEqual(["/usr/bin/xterm", "-e"], self.find({"xterm"}, "sway", "gone"))
        with self.assertRaises(terminal.NoTerminalError):
            self.find(set())

    def run_held(self, *command, hold_on=255):
        """Run what a terminal would be given, with Enter already pressed."""
        with mock.patch.object(terminal, "start_detached") as start, mock.patch.object(terminal, "find_terminal", lambda: ["term"]):
            terminal.run_in_terminal(command, hold_on, 'Press "Enter" $now')
        return subprocess.run(start.call_args[0][0][1:], input="\n", text=True, capture_output=True)

    def test_arguments_arrive_as_they_are(self):
        arguments = ["a b", "$(touch x)", "'\"", ";", ""]
        result = self.run_held("printf", "[%s]", *arguments)
        self.assertEqual(("".join(f"[{a}]" for a in arguments), 0), (result.stdout, result.returncode))

    def test_stays_open_after_a_failed_connection(self):
        result = self.run_held("sh", "-c", "exit 255")
        self.assertEqual(('\nPress "Enter" $now ', 255), (result.stdout, result.returncode))
        self.assertEqual("", self.run_held("sh", "-c", "exit 3").stdout)

    def test_stays_open_after_anything(self):
        for code in (0, 1, 255):
            result = self.run_held("sh", "-c", f"echo log; exit {code}", hold_on=None)
            self.assertEqual(('log\n\nPress "Enter" $now ', code), (result.stdout, result.returncode))
