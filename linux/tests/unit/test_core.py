"""The connection to the core, with a small script in the core's place, and the wording it sends."""

import os
import sys
import unittest
from unittest import mock

from linux_app_kit.single_instance import SingleInstance

from tray_control import core as core_module
from tray_control.core import Core
from tray_control.texts import plural, t, texts

from .support import HomeTest, application, wait_until

# Answers like the core, says what it was asked, and ends by itself on "die".
FAKE = f"""#!{sys.executable}
import json, sys
def say(**message): print(json.dumps(message), flush=True)
print("INFO|Test|started", file=sys.stderr, flush=True)
say(type="hello", configPath="/config")
print("not a message", flush=True)
for line in sys.stdin:
    request = json.loads(line)
    say(type="reading", asked=request)
    if request["command"] == "die": sys.exit(3)
    if "id" in request: say(type="reply", id=request["id"], error=request.get("why"))
open(sys.argv[2] + "/ended", "w").close()
"""


class CoreTests(HomeTest):
    """Asking, hearing, and starting it again."""

    def setUp(self):
        super().setUp()
        application()
        program = self.home / "core"
        program.write_text(FAKE)
        program.chmod(0o755)
        restart = mock.patch.object(core_module, "_RESTART_AFTER", (0,))
        restart.start()
        self.addCleanup(restart.stop)
        logs = self.assertLogs(level="INFO")
        self.logs = logs.__enter__()
        self.addCleanup(logs.__exit__, None, None, None)

        self.core = Core(program, self.home)
        self.hellos, self.asked = [], []
        self.core.hello.connect(self.hellos.append)
        self.core.reading.connect(lambda message: self.asked.append(message["asked"]))
        self.core.start()
        self.assertTrue(wait_until(lambda: self.hellos))

    def test_answers(self):
        answers = []
        self.core.ask("remove", lambda error: answers.append(("remove", error)), why="It is in use.")
        self.core.ask("retry", lambda error: answers.append(("retry", error)), alias="web")
        self.assertTrue(wait_until(lambda: len(answers) == 2))
        self.assertEqual([("remove", "It is in use."), ("retry", None)], answers)
        self.assertEqual({"command": "retry", "id": 2, "alias": "web"}, self.asked[1])
        self.core.close()

    def test_started_again_with_what_was_open(self):
        self.core.set_viewer("window", True)
        self.core.open_page("web", text="mail")
        self.core.send("die")
        self.assertTrue(wait_until(lambda: len(self.asked) == 5))
        self.assertEqual([request["command"] for request in self.asked], ["viewer", "openPage", "die", "viewer", "openPage"])
        self.assertEqual(self.asked[1], self.asked[4])
        self.core.close()

    def test_no_answer_when_it_stops(self):
        """Forms wait for the answer, so there is one either way."""
        answers = []
        self.core.ask("die", lambda error: None)
        self.assertTrue(wait_until(lambda: len(self.hellos) == 2))

        self.core._process.kill()
        self.core.ask("update", answers.append)
        self.assertTrue(wait_until(lambda: answers))
        self.assertTrue(wait_until(lambda: len(self.hellos) == 3))
        with mock.patch.object(self.core._process, "state", return_value=None):
            self.core.ask("update", answers.append)
        self.assertEqual(1, len(answers), "not while the one who asks is still busy")
        self.assertTrue(wait_until(lambda: len(answers) == 2))
        self.assertEqual({"linux.core-stopped"}, set(answers))
        self.core.close()

    def test_closing_lets_it_finish(self):
        self.core.close()
        self.assertTrue((self.home / "ended").exists())
        self.assertFalse(wait_until(lambda: len(self.hellos) > 1, 0.3))
        self.assertIn("INFO:core:Test|started", self.logs.output)


class TextTests(unittest.TestCase):
    """Filling in the wording."""

    def test_values_and_plurals(self):
        wording = {"hi": "{{name}} on {{host}}", "n.one": "{{count}} server", "n.other": "{{count}} servers"}
        texts.load({"locale": "en-US", "languages": [], "texts": wording, "singularCounts": [1]})
        self.assertEqual("{{host}} on {{host}}", t("hi", name="{{host}}"))
        self.assertEqual(["1 server", "2 servers", "0 servers"], [plural("n", count) for count in (1, 2, 0)])
        self.assertEqual("missing.key", t("missing.key"))


class SingleInstanceTests(HomeTest):
    """A second start."""

    def test_second_start_shows_the_first(self):
        application()
        first, second, shown = SingleInstance("app"), SingleInstance("app"), []
        first.shown.connect(lambda: shown.append(True))
        self.assertTrue(first.claim())
        self.assertFalse(second.claim())
        second.show_running()
        self.assertTrue(wait_until(lambda: shown))
        first.release()
        self.assertTrue(second.claim())
        second.release()

    def test_without_a_runtime_folder(self):
        """Where other users can write, one of them could keep the app from starting."""
        application()
        del os.environ["XDG_RUNTIME_DIR"]
        first, second = SingleInstance("app"), SingleInstance("app")
        self.assertTrue(first.claim())
        self.assertFalse(second.claim())
        first.release()
        folder = self.home / ".cache" / "app"
        self.assertEqual(0o700, folder.stat().st_mode & 0o777)
