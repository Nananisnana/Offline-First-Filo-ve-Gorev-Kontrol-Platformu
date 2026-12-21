"""Üstel bekleme + rastgele sapma: 1 → 2 → 4 … → üst sınır saniye."""

from __future__ import annotations

import random


class Backoff:
    def __init__(
        self,
        initial: float = 1.0,
        maximum: float = 60.0,
        factor: float = 2.0,
        jitter: float = 0.2,
        rng: random.Random | None = None,
    ) -> None:
        if not (0 < initial <= maximum):
            raise ValueError("0 < initial <= maximum olmalı")
        self.initial, self.maximum, self.factor, self.jitter = initial, maximum, factor, jitter
        self._rng = rng or random.Random()
        self._attempt = 0

    def base_delay(self) -> float:
        """Sapmasız bekleme süresi (bir sonraki ``next()`` çağrısı için)."""
        return float(min(self.maximum, self.initial * self.factor**self._attempt))

    def next(self) -> float:
        delay = self.base_delay()
        self._attempt += 1
        if self.jitter:
            delay *= 1.0 + self._rng.uniform(-self.jitter, self.jitter)
        return float(min(self.maximum, max(0.0, delay)))

    def reset(self) -> None:
        self._attempt = 0
