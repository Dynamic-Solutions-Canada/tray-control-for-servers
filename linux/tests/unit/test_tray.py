"""The tray icon's picture and menu, as the desktop gets them."""

import unittest
from unittest import mock

from linux_app_kit import tray_absence
from linux_app_kit.tray import MenuItem, TrayIcon, _Menu, pixmaps_of
from linux_app_kit.tray_absence import TrayAbsence
from PySide6.QtGui import QColor, QImage

from .support import application, wait_until


class TrayTests(unittest.TestCase):
    """The parts of the protocol that don't need a desktop."""

    def test_colours_are_in_the_protocols_order(self):
        image = QImage(2, 1, QImage.Format.Format_ARGB32)
        image.fill(QColor(0x11, 0x22, 0x33, 0x44))
        self.assertEqual([[2, 1, bytes([0x44, 0x11, 0x22, 0x33] * 2)]], pixmaps_of([image]))

    def test_menu(self):
        chosen = []
        menu = _Menu(chosen.append)
        menu.set_items([MenuItem("open", "Open my_app"), MenuItem(), MenuItem("exit", "Exit")])
        self.assertEqual("Open my__app", menu._properties(1)["label"].value)
        self.assertEqual("separator", menu._properties(2)["type"].value)
        self.assertEqual({}, menu._properties(4))

        # The decorated methods keep the original in __wrapped__, which the desktop's calls end up in.
        clicked = _Menu.Event.__wrapped__
        clicked(menu, 3, "clicked", None, 0)
        clicked(menu, 1, "hovered", None, 0)
        clicked(menu, 9, "clicked", None, 0)
        self.assertEqual(["exit"], chosen)

    def test_closing_before_it_was_shown(self):
        application()
        TrayIcon("app").close()


class TrayAbsenceTests(unittest.TestCase):
    """When a missing tray is worth a word."""

    def setUp(self):
        application()
        patience = mock.patch.object(tray_absence, "_PATIENCE", 30)
        patience.start()
        self.addCleanup(patience.stop)
        self.absence, self.said = TrayAbsence(), []
        self.absence.missing.connect(self.said.append)

    def test_a_panel_that_is_only_starting(self):
        self.absence.set_shown(False)
        self.absence.set_shown(True)
        self.assertFalse(wait_until(lambda: self.said, 0.2))

    def test_a_desktop_without_a_tray(self):
        self.absence.set_shown(False)
        self.assertTrue(wait_until(lambda: self.said))
        self.absence.set_shown(False)
        self.assertTrue(wait_until(lambda: len(self.said) == 2))
        self.assertEqual([True, False], self.said)

    def test_a_tray_that_went_away_later(self):
        self.absence.set_shown(True)
        self.absence.set_shown(False)
        self.assertTrue(wait_until(lambda: self.said))
        self.assertEqual([False], self.said)
