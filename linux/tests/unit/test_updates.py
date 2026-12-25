"""Finding and installing updates."""

import hashlib
import io
import json
import os
from email.message import Message
from http.client import IncompleteRead
from unittest import mock
from urllib.request import Request

from linux_app_kit import registration, updates
from linux_app_kit.update_service import UpdateService, UpdateState
from linux_app_kit.updates import Release, UpdateError

from .support import HomeTest, application, wait_until

HEADER = b"\x7fELF\x02\x01\x01\x00AI\x02" + bytes(7) + b"\x3e\x00"
OLD, NEW = HEADER + b"old", HEADER + b"new version" * 50_000


class FindingTests(HomeTest):
    """What counts as an update."""

    def answer(self, tag="v1.3.0", **asset):
        """What GitHub says about its latest release."""
        file = {"name": f"Example-{tag[1:]}-linux-x64.AppImage", "digest": "sha256:" + "a" * 64, "size": 10, **asset}
        return {"tag_name": tag, "assets": [{"name": "SHA256SUMS"}, file]}

    def test_newer_version(self):
        release = updates.newer_release(self.identity, self.answer("v1.10.0"))
        self.assertEqual("1.10.0", release.version)
        self.assertEqual("https://github.com/owner/example/releases/download/v1.10.0/Example-1.10.0-linux-x64.AppImage", release.url)

    def test_nothing_newer(self):
        for tag in ("v1.2.3", "v1.2.2", "v0.9.9"):
            self.assertIsNone(updates.newer_release(self.identity, self.answer(tag)), tag)
        self.assertIsNone(updates.newer_release(self.identity, {**self.answer(), "prerelease": True}))

    def test_release_for_windows_only(self):
        self.assertIsNone(updates.newer_release(self.identity, {"tag_name": "v2.0.0", "assets": []}))

    def test_unusable_answers(self):
        for answer in (self.answer(digest=None), self.answer(digest="md5:1"), self.answer(size=0), self.answer(size="5"), self.answer("v1.x.0"), {}):
            with self.assertRaises(UpdateError):
                updates.newer_release(self.identity, answer)

    def test_no_network_or_not_json(self):
        def fail(url):
            raise OSError("no route")

        for opener in (fail, lambda url: io.BytesIO(b"<html>"), lambda url: io.BytesIO(b" " * (3 * 1024 * 1024))):
            with self.assertRaises(UpdateError):
                updates.check(self.identity, opener)

    def test_check(self):
        asked = []
        release = updates.check(self.identity, lambda url: asked.append(url) or io.BytesIO(json.dumps(self.answer()).encode()))
        self.assertEqual((["https://api.github.com/repos/owner/example/releases/latest"], "1.3.0"), (asked, release.version))

    def test_redirects_stay_with_github(self):
        handler, request = updates._OnlyGitHub(), Request("https://github.com/a")
        followed = handler.redirect_request(request, None, 302, "", Message(), "https://release-assets.githubusercontent.com/a?b")
        self.assertEqual("release-assets.githubusercontent.com", followed.host)
        for address in (
            "http://github.com/a",
            "https://github.com.example.com/a",
            "https://github.com:8443/a",
            "https://user@github.com/a",
            "file:///etc/passwd",
        ):
            with self.assertRaises(UpdateError, msg=address):
                handler.redirect_request(request, None, 302, "", Message(), address)


class InstallingTests(HomeTest):
    """Putting a new version in the old one's place."""

    def setUp(self):
        super().setUp()
        self.image = self.home / "My apps" / "Example.AppImage"
        self.image.parent.mkdir()
        self.image.write_bytes(OLD)
        self.release = Release("1.3.0", "https://example.com", hashlib.sha256(NEW).hexdigest(), len(NEW))

    def assert_untouched(self):
        """The old version is in place, and nothing else is left in the folder."""
        self.assertEqual(OLD, self.image.read_bytes())
        self.assertEqual([self.image], list(self.image.parent.iterdir()))

    def test_install(self):
        shown = []
        updates.install(self.release, self.image, shown.append, opener=lambda url: io.BytesIO(NEW))
        self.assertEqual(NEW, self.image.read_bytes())
        self.assertEqual(0o755, self.image.stat().st_mode & 0o777)
        self.assertEqual(OLD, (self.image.parent / ".Example.AppImage.previous").read_bytes())
        self.assertEqual((100, sorted(set(shown))), (shown[-1], shown))

    def test_wrong_downloads(self):
        changed = NEW[:-1] + b"!"
        for content in (changed, NEW[:-1], NEW + b"more", b""):
            with self.assertRaises(UpdateError):
                updates.install(self.release, self.image, opener=lambda url, content=content: io.BytesIO(content))
            self.assert_untouched()

    def test_right_digest_but_no_appimage(self):
        content = b"#!/bin/sh\n" * 10
        release = Release("1.3.0", "", hashlib.sha256(content).hexdigest(), len(content))
        with self.assertRaises(UpdateError):
            updates.install(release, self.image, opener=lambda url: io.BytesIO(content))
        self.assert_untouched()

    def test_drive_without_hard_links(self):
        with mock.patch("os.link", side_effect=PermissionError):
            updates.install(self.release, self.image, opener=lambda url: io.BytesIO(NEW))
        self.assertEqual(NEW, self.image.read_bytes())
        self.assertEqual(OLD, (self.image.parent / ".Example.AppImage.previous").read_bytes())

    def test_answer_cut_short(self):
        response = mock.MagicMock()
        response.__enter__.return_value.read1.side_effect = IncompleteRead(b"")
        with self.assertRaises(UpdateError):
            updates.install(self.release, self.image, opener=lambda url: response)
        self.assert_untouched()

    def test_slow_download_can_be_cancelled(self):
        """A few bytes that arrived are enough to notice, without waiting for a whole block."""
        response = mock.MagicMock()
        response.__enter__.return_value.read1.return_value = b"few"
        response.__enter__.return_value.read.side_effect = AssertionError("waits for a whole block")
        with self.assertRaisesRegex(UpdateError, "cancelled"):
            updates.install(self.release, self.image, is_cancelled=lambda: True, opener=lambda url: response)

    def test_cancelled(self):
        with self.assertRaises(UpdateError):
            updates.install(self.release, self.image, is_cancelled=lambda: True, opener=lambda url: io.BytesIO(NEW))
        self.assert_untouched()

    def test_only_an_appimage_is_replaced(self):
        self.image.write_bytes(b"#!/usr/bin/python3")
        with self.assertRaises(UpdateError):
            updates.install(self.release, self.image, opener=lambda url: self.fail("nothing may be downloaded"))


class ServiceTests(HomeTest):
    """What the user is told."""

    def setUp(self):
        super().setUp()
        application()
        self.service = UpdateService(self.identity)
        self.addCleanup(self.service.close)

    def finish(self, begin):
        """Do something in the background until it has ended."""
        begin()
        self.assertTrue(wait_until(lambda: self.service._job is None))
        return self.service.state

    def test_an_unexpected_error_is_a_failure(self):
        with mock.patch.object(updates, "check", side_effect=RuntimeError), self.assertLogs(level="ERROR"):
            self.assertIs(UpdateState.CHECK_FAILED, self.finish(self.service.check))

        self.service.release = Release("1.3.0", "", "", 1)
        os.environ["APPIMAGE"] = str(self.identity.icon)
        self.assertIsNotNone(registration.appimage())
        with mock.patch.object(updates, "install", side_effect=RuntimeError), self.assertLogs(level="ERROR"):
            self.assertIs(UpdateState.INSTALL_FAILED, self.finish(self.service.install))
        with mock.patch.object(updates, "install"):
            self.assertIs(UpdateState.INSTALLED, self.finish(self.service.install))
