"""The publisher's other apps."""

import io
import json
from unittest import mock

from linux_app_kit import promo
from linux_app_kit.promo import PromoError
from linux_app_kit.promo_service import PromoService

from tray_control.pages.apps import AppsPage, _AppCard

from .support import HomeTest, application, wait_until

STORE = "https://apps.microsoft.com/detail/1"


def entry(app="other", **changes):
    """One app of a catalogue."""
    links = [{"platform": "Windows", "url": STORE, "label": "Microsoft Store"}]
    shared = {"appId": app, "name": app.title(), "blurb": "English", "blurbs": {"fr-FR": "Français"}, "icon": f"{app}.png"}
    return {**shared, "destination": "ms-windows-store://pdp/?ProductId=1", "links": links, **changes}


def catalogue(*entries) -> bytes:
    """What apps.json holds."""
    return json.dumps({"apps": list(entries)}).encode()


class CatalogueTests(HomeTest):
    """What is shown of a catalogue, and how a newer one is fetched."""

    def setUp(self):
        super().setUp()
        self.folder = self.home / "kept"

    def load(self, *entries, locale="en-US"):
        """Show a catalogue of these."""
        self.folder.mkdir(exist_ok=True)
        (self.folder / "apps.json").write_bytes(catalogue(*entries))
        return promo.load(self.folder, "own", locale)

    def fetch(self, *entries, **options):
        """Refresh from a catalogue of these. Returns whether it changed, and what was asked for."""
        asked = []

        def opener(address):
            asked.append(address.rsplit("/", 1)[1])
            return io.BytesIO(catalogue(*entries) if address.endswith(".json") else b"picture")

        return promo.refresh(self.folder, opener=opener, **options), asked

    def test_own_app_is_left_out(self):
        self.assertEqual(["Other"], [app.name for app in self.load(entry("own"), entry())])

    def test_description_in_the_language(self):
        for locale, expected in (("fr-CA", "Français"), ("fr-FR", "Français"), ("en-CA", "English"), ("de-DE", "English")):
            self.assertEqual(expected, self.load(entry(), locale=locale)[0].description, locale)

    def test_where_a_linux_user_is_sent(self):
        web = {"platform": "Web", "url": "https://web.example.com"}
        store = {"platform": "Windows", "url": STORE}
        for changes, expected in (
            ({}, STORE),
            ({"links": [store, web]}, web["url"]),
            ({"links": [store, web], "destination": "https://main.example.com"}, "https://main.example.com"),
            ({"destination": "https://main.example.com", "linux": {"url": "https://linux.example.com"}}, "https://linux.example.com"),
        ):
            app = self.load(entry(**changes))[0]
            self.assertEqual((expected, expected == STORE), (app.address, app.is_store))

    def test_nothing_but_web_addresses_is_opened(self):
        for address in ("file:///etc/passwd", "http://example.com", "ms-windows-store://pdp", "https://user@example.com", "https://[", 5, None):
            self.assertEqual([], self.load(entry(destination=address, links=[{"platform": "Web", "url": address}])), address)

    def test_an_unusable_catalogue_shows_nothing(self):
        self.folder.mkdir()
        for content in (b"", b"<html>", b"[]", b'{"apps": []}', b'{"apps": [1]}'):
            (self.folder / "apps.json").write_bytes(content)
            self.assertEqual([], promo.load(self.folder, "own", "en-US"), content)

    def test_refresh_fetches_only_what_changed(self):
        self.assertEqual((True, ["apps.json", "other.png"]), self.fetch(entry()))
        self.assertEqual((False, ["apps.json"]), self.fetch(entry()))
        self.assertEqual(b"picture", promo.load(self.folder, "own", "en-US")[0].icon.read_bytes())

    def test_a_failed_refresh_keeps_the_old_list(self):
        self.fetch(entry())
        for broken in (entry("new", icon="../new.png"), entry("new", icon="new.svg"), entry("new", icon=None)):
            with self.assertRaises(PromoError):
                self.fetch(broken)
        with self.assertRaises(PromoError):
            self.fetch(entry("new"), is_cancelled=lambda: True)
        self.assertEqual(["Other"], [app.name for app in promo.load(self.folder, "own", "en-US")])
        self.assertEqual({"apps.json", "other.png"}, {path.name for path in self.folder.iterdir()})


class PageTests(HomeTest):
    """The page and its cards."""

    def setUp(self):
        super().setUp()
        application()
        self.packaged = self.home / "packaged"
        self.packaged.mkdir()
        (self.packaged / "apps.json").write_bytes(catalogue(entry()))
        self.page = AppsPage(PromoService("own", self.packaged, self.home / "kept"))

    def test_without_a_network_the_packaged_apps_show(self):
        with mock.patch.object(promo, "refresh", side_effect=PromoError("no network")):
            self.page.open()
            self.assertEqual(0, self.page._cards.count())
            self.assertTrue(wait_until(lambda: self.page._cards.count() == 1))
        self.page._promo.close()

    def test_the_button_goes_below_in_a_narrow_card(self):
        app = promo.load(self.packaged, "own", "en-US")[0]
        card = _AppCard(app)
        card.show()
        for width, is_below in ((800, False), (340, True), (800, False)):
            card.resize(width, 200)
            application().processEvents()
            self.assertEqual(is_below, card._is_button_below, width)
