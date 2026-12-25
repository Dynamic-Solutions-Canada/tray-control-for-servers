"""The interface's wording, which the core sends in the user's language."""

import re

from PySide6.QtCore import QObject, Signal

_PLACEHOLDER = re.compile(r"\{\{(\w+)\}\}")


class _Texts(QObject):
    """Every text by its key. Windows write theirs again on changed."""

    changed = Signal()

    def __init__(self):
        super().__init__()
        self.languages: list[dict] = []
        self.locale = "en-US"
        """The language in use, such as "fr-CA"."""
        self._texts: dict[str, str] = {}
        self._singular: set[int] = set()

    def load(self, message: dict) -> None:
        self.languages = message["languages"]
        self.locale = message["locale"]
        self._texts = message["texts"]
        self._singular = set(message["singularCounts"])
        self.changed.emit()

    def get(self, key: str) -> str:
        return self._texts.get(key, key)

    def plural_key(self, key: str, count: int) -> str:
        return f"{key}.one" if count in self._singular else f"{key}.other"


texts = _Texts()


def t(key: str, **values: object) -> str:
    """The text for a key, with each {{name}} in it replaced by its value."""
    return _PLACEHOLDER.sub(lambda match: str(values.get(match[1], match[0])), texts.get(key))


def plural(key: str, count: int) -> str:
    """The text for a number of things, with {{count}} filled in."""
    return t(texts.plural_key(key, count), count=count)
