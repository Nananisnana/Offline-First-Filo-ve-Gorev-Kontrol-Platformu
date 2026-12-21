import random

import pytest

from fleet_agent.backoff import Backoff


def test_sapmasiz_bekleme_1den_60a_katlanarak_artar_ve_tavanda_kalir() -> None:
    b = Backoff(initial=1, maximum=60, jitter=0)
    assert [b.next() for _ in range(8)] == [1, 2, 4, 8, 16, 32, 60, 60]


def test_reset_beklemeyi_basa_dondurur() -> None:
    b = Backoff(initial=1, maximum=60, jitter=0)
    b.next()
    b.next()
    b.reset()
    assert b.next() == 1


def test_sapma_sinirlar_icinde_kalir() -> None:
    b = Backoff(initial=4, maximum=60, jitter=0.2, rng=random.Random(3))
    d = b.next()
    assert 3.2 <= d <= 4.8


def test_gecersiz_sinirlar_reddedilir() -> None:
    with pytest.raises(ValueError):
        Backoff(initial=10, maximum=5)
