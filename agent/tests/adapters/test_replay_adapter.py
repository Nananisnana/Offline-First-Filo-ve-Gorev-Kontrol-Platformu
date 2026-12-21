"""ReplayAdapter'a özgü davranış. Ortak sözleşme (``test_contract.py``) registry'deki her adaptöre
zaten uygulanır; burada yalnız oynatıcıya özgü olanlar var."""

from __future__ import annotations

from pathlib import Path

import pytest

from fleet_agent.adapters.replay import COLUMNS, RecordedRow, RecordingError, ReplayAdapter, load_recording
from fleet_agent.config import AgentSettings
from fleet_agent.models import Metrics
from fleet_agent.ports import MissionExecutor, SafeActionExecutor, capabilities_of
from tests.conftest import SIM_DIR, FakeClock

HEADER = ",".join(COLUMNS)


def row(t: float, battery: float) -> RecordedRow:
    m = Metrics(battery_pct=battery, depth_m=1, heading_deg=90, speed_mps=0.5, pos_x=30, pos_y=10, temp_c=31)
    return RecordedRow(t, m)


def write(tmp_path: Path, text: str) -> Path:
    path = tmp_path / "rec.csv"
    path.write_text(text, encoding="utf-8")
    return path


def test_repodaki_kayit_dosyasi_gecerlidir() -> None:
    rows = load_recording(SIM_DIR / "recordings" / "pool_run_01.csv")
    assert len(rows) > 100
    assert rows[0].t_offset_s == 0


def test_yalniz_telemetri_yetenegi_vardir(settings: AgentSettings) -> None:
    adapter = ReplayAdapter.from_settings(settings.model_copy(update={"adapter": "replay"}))
    assert capabilities_of(adapter) == ["telemetry"]
    assert not isinstance(adapter, MissionExecutor)
    assert not isinstance(adapter, SafeActionExecutor)


async def test_satir_gecen_sureye_gore_secilir_ve_sonda_basa_doner() -> None:
    clock = FakeClock()
    adapter = ReplayAdapter([row(0, 90), row(1, 89), row(2, 88)], clock=clock)
    await adapter.start()
    seen = []
    for _ in range(7):
        seen.append((await adapter.read_sample()).m.battery_pct)
        clock.advance(1)
    assert seen == [90, 89, 88, 90, 89, 88, 90]  # döngü süresi 3 sn: son kare ile ilk kare çakışmaz


async def test_zaman_damgasi_kayittan_degil_saatten_gelir_ve_kesin_artar() -> None:
    clock = FakeClock(start=1_800_000_000.0)
    adapter = ReplayAdapter([row(0, 90), row(10, 80)], clock=clock)
    await adapter.start()
    first = await adapter.read_sample()
    second = await adapter.read_sample()  # saat ilerlemeden ikinci okuma
    assert first.ts == 1_800_000_000_000
    assert second.ts == first.ts + 1


async def test_yeniden_baslatinca_kayit_bastan_oynar_damga_geri_gitmez() -> None:
    clock = FakeClock()
    adapter = ReplayAdapter([row(0, 90), row(1, 89), row(2, 88)], clock=clock)
    await adapter.start()
    clock.advance(1.5)
    before = await adapter.read_sample()
    await adapter.stop()
    await adapter.start()
    after = await adapter.read_sample()
    assert (before.m.battery_pct, after.m.battery_pct) == (89, 90)
    assert after.ts > before.ts


@pytest.mark.parametrize(
    ("text", "match"),
    [
        ("t,battery_pct\n0,1\n", "başlık"),
        (f"{HEADER}\n", "hiç satır yok"),
        (f"{HEADER}\n0,1,2,3\n", "sütun"),
        (f"{HEADER}\n0,90,1,90,0.5,x,10,31\n", "sayı olmayan"),
        (f"{HEADER}\n0,nan,1,90,0.5,30,10,31\n", "sonlu olmayan"),
        (f"{HEADER}\n1,90,1,90,0.5,30,10,31\n1,90,1,90,0.5,30,10,31\n", "kesin artmalı"),
    ],
)
def test_bozuk_kayit_aciliste_anlasilir_hatayla_reddedilir(tmp_path: Path, text: str, match: str) -> None:
    with pytest.raises(RecordingError, match=match):
        load_recording(write(tmp_path, text))


def test_olmayan_kayit_dosyasi_anlasilir_hata_verir(settings: AgentSettings) -> None:
    with pytest.raises(RecordingError, match="okunamadı"):
        ReplayAdapter.from_settings(settings.model_copy(update={"recording": "yok.csv"}))
