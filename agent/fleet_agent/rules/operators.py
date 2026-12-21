"""Karşılaştırma işleçleri. Kural metni yalnız bu sözlükteki işleçleri kullanabilir (ADR-09).

İşleç bir sözlükten seçilir, ``eval`` ya da yüklenen kod yoktur: araca gelen kural veri olarak kalır.
Yeni işleç = sözlüğe bir satır + ``models.Operator`` tipine bir değer.
"""

from __future__ import annotations

import operator
from collections.abc import Callable

Comparison = Callable[[float, float], bool]

OPERATORS: dict[str, Comparison] = {
    "<": operator.lt,
    "<=": operator.le,
    ">": operator.gt,
    ">=": operator.ge,
    "==": operator.eq,
}


def compare(op: str, value: float, threshold: float) -> bool:
    try:
        fn = OPERATORS[op]
    except KeyError:
        raise ValueError(f"bilinmeyen işleç: {op}") from None
    return fn(value, threshold)
