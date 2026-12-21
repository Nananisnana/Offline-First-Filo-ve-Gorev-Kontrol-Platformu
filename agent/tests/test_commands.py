"""CommandExecutor: tekrar, süre, yetenek denetimleri ve onay sırası (plan 6.4, ADR-10)."""

from __future__ import annotations

import asyncio
import json
from pathlib import Path
from typing import Any

import pytest

from fleet_agent.adapters.sim.adapter import SimAdapter
from fleet_agent.adapters.sim.scenario import Scenario
from fleet_agent.commands.executor import CommandExecutor
from fleet_agent.commands.registry import CommandFactory, UnknownCommandError
from fleet_agent.models import AckStatus, CommandAck, CommandEnvelope, SafeAction
from fleet_agent.outbox import KIND_CMD_ACK, Outbox
from tests.conftest import FakeClock
from tests.test_ports import OnlyTelemetry

# .NET tarafındaki CommandTypes.All ile aynı liste (sözleşme)
SERVER_COMMAND_TYPES = {
    "mission.assign",
    "mission.start",
    "mission.pause",
    "mission.resume",
    "mission.abort",
    "vehicle.stop",
    "vehicle.surface",
    "agent.ping",
}

MISSION_ID = "6f1b5a8e-0000-4000-8000-000000000001"


def envelope(
    clock: FakeClock,
    type_: str,
    args: dict[str, Any] | None = None,
    *,
    ttl_s: float = 60,
    cmd_id: str = "c-1",
) -> CommandEnvelope:
    now_ms = int(clock() * 1000)
    return CommandEnvelope(
        cmd_id=cmd_id,
        type=type_,
        issued_at=now_ms,
        expires_at=now_ms + int(ttl_s * 1000),
        issued_by="operator@fleet.local",
        args=args or {},
    )


def assign_args() -> dict[str, Any]:
    return {"missionId": MISSION_ID, "waypoints": [{"x": 10, "y": 5, "depth": 1, "speed": 1}]}


class SpySim(SimAdapter):
    def __init__(self, clock: FakeClock) -> None:
        super().__init__(Scenario(name="t", params={"noise": False}), "veh-01", clock=clock)
        self.safe_actions: list[SafeAction] = []

    async def safe_action(self, action: SafeAction) -> None:
        self.safe_actions.append(action)
        await super().safe_action(action)


@pytest.fixture
async def outbox(tmp_path: Path) -> Outbox:
    async with Outbox(tmp_path / "outbox.db") as box:
        yield box  # type: ignore[misc]


async def acks_in_outbox(outbox: Outbox) -> list[tuple[str, str | None]]:
    async with outbox.db.execute(
        "SELECT payload FROM outbox WHERE kind = ? ORDER BY seq", (KIND_CMD_ACK,)
    ) as cur:
        rows = await cur.fetchall()
    return [(json.loads(r[0])["status"], json.loads(r[0])["detail"]) for r in rows]


def test_factory_sunucunun_bildigi_butun_tipleri_uretir() -> None:
    assert set(CommandFactory.types()) == SERVER_COMMAND_TYPES


def test_factory_bilinmeyen_tipte_hata_verir() -> None:
    with pytest.raises(UnknownCommandError):
        CommandFactory.from_envelope(envelope(FakeClock(), "self.destruct"))


async def test_gecerli_komut_once_accepted_sonra_executed_onayi_yazar(outbox: Outbox) -> None:
    clock = FakeClock()
    sim = SpySim(clock)
    executor = CommandExecutor(sim, outbox, "veh-01", clock=clock)

    ack = await executor.handle(envelope(clock, "vehicle.surface"))

    assert ack.status == AckStatus.EXECUTED
    assert sim.safe_actions == [SafeAction.SURFACE]
    assert await acks_in_outbox(outbox) == [("accepted", None), ("executed", None)]


async def test_suresi_gecmis_komut_yurutulmez(outbox: Outbox) -> None:
    clock = FakeClock()
    sim = SpySim(clock)
    executor = CommandExecutor(sim, outbox, "veh-01", clock=clock)
    env = envelope(clock, "vehicle.stop", ttl_s=10)

    clock.advance(10.5)  # araç çevrimdışıydı; komut bağlanınca geldi
    ack = await executor.handle(env)

    assert ack.status == AckStatus.EXPIRED
    assert ack.detail == "late_by_0.5s"
    assert sim.safe_actions == []
    assert await acks_in_outbox(outbox) == [("expired", "late_by_0.5s")]


async def test_ayni_cmd_id_bir_kez_yurutulur(outbox: Outbox) -> None:
    clock = FakeClock()
    sim = SpySim(clock)
    executor = CommandExecutor(sim, outbox, "veh-01", clock=clock)
    env = envelope(clock, "vehicle.stop")

    await executor.handle(env)
    again = await executor.handle(env)  # broker yeniden teslim etti

    assert again.status == AckStatus.DUPLICATE
    assert again.detail == "executed"
    assert sim.safe_actions == [SafeAction.STOP]
    assert [s for s, _ in await acks_in_outbox(outbox)] == ["accepted", "executed", "duplicate"]


async def test_islenmis_komut_kaydi_yeniden_acilista_korunur(tmp_path: Path) -> None:
    clock = FakeClock()
    env = envelope(clock, "agent.ping")
    async with Outbox(tmp_path / "o.db") as box:
        await CommandExecutor(OnlyTelemetry(), box, "veh-01", clock=clock).handle(env)
    async with Outbox(tmp_path / "o.db") as box:
        previous = await box.processed_command(env.cmd_id)
        again = await CommandExecutor(OnlyTelemetry(), box, "veh-01", clock=clock).handle(env)
    assert previous is not None and previous.status == AckStatus.EXECUTED
    assert previous.detail == "pong"
    assert again.status == AckStatus.DUPLICATE


async def test_gereken_arayuz_yoksa_unsupported_reddedilir(outbox: Outbox) -> None:
    clock = FakeClock()
    executor = CommandExecutor(OnlyTelemetry(), outbox, "veh-01", clock=clock)

    surface = await executor.handle(envelope(clock, "vehicle.surface", cmd_id="a"))
    assign = await executor.handle(envelope(clock, "mission.assign", assign_args(), cmd_id="b"))
    ping = await executor.handle(envelope(clock, "agent.ping", cmd_id="c"))

    assert (surface.status, surface.detail) == (AckStatus.REJECTED, "unsupported")
    assert (assign.status, assign.detail) == (AckStatus.REJECTED, "unsupported")
    assert (ping.status, ping.detail) == (AckStatus.EXECUTED, "pong")


async def test_bilinmeyen_tip_ve_gecersiz_arguman_reddedilir(outbox: Outbox) -> None:
    clock = FakeClock()
    executor = CommandExecutor(SpySim(clock), outbox, "veh-01", clock=clock)

    unknown = await executor.handle(envelope(clock, "self.destruct", cmd_id="a"))
    no_id = await executor.handle(envelope(clock, "mission.start", {}, cmd_id="b"))
    bad_wp = await executor.handle(
        envelope(clock, "mission.assign", {"missionId": MISSION_ID, "waypoints": []}, cmd_id="c")
    )

    assert (unknown.status, unknown.detail) == (AckStatus.REJECTED, "unknown_type")
    assert no_id.status == AckStatus.REJECTED and (no_id.detail or "").startswith("invalid_args")
    assert bad_wp.status == AckStatus.REJECTED


async def test_gorev_yuklu_degilse_gorev_komutu_failed(outbox: Outbox) -> None:
    clock = FakeClock()
    executor = CommandExecutor(SpySim(clock), outbox, "veh-01", clock=clock)

    ack = await executor.handle(envelope(clock, "mission.start", {"missionId": MISSION_ID}))

    assert (ack.status, ack.detail) == (AckStatus.FAILED, "mission_not_loaded")


async def test_gorev_komutlari_sirayla_yurutulur_ve_olay_uretir(outbox: Outbox) -> None:
    clock = FakeClock()
    sim = SpySim(clock)
    executor = CommandExecutor(sim, outbox, "veh-01", clock=clock)

    assert (
        await executor.handle(envelope(clock, "mission.assign", assign_args(), cmd_id="1"))
    ).status == "executed"
    for i, type_ in enumerate(("mission.start", "mission.pause", "mission.resume"), start=2):
        ack = await executor.handle(envelope(clock, type_, {"missionId": MISSION_ID}, cmd_id=str(i)))
        assert ack.status == AckStatus.EXECUTED, type_
    abort = await executor.handle(
        envelope(clock, "mission.abort", {"missionId": MISSION_ID, "reason": "x"}, cmd_id="9")
    )
    start_again = await executor.handle(
        envelope(clock, "mission.start", {"missionId": MISSION_ID}, cmd_id="10")
    )

    assert abort.status == AckStatus.EXECUTED
    assert (start_again.status, start_again.detail) == (AckStatus.FAILED, "invalid_state:aborted")
    types = []
    while not sim.events.empty():
        types.append(sim.events.get_nowait().type)
    assert types == ["MissionAccepted", "MissionStarted", "MissionPaused", "MissionResumed", "MissionAborted"]


class _Gate(OnlyTelemetry):
    """Ping'i bekleten araç: yürütme sırasında süreç "çöker" (görev iptal edilir)."""

    def __init__(self) -> None:
        self.started = asyncio.Event()
        self.release = asyncio.Event()


async def test_yurutme_sirasinda_cokme_komutu_ikinci_kez_yurutmez(
    outbox: Outbox, monkeypatch: pytest.MonkeyPatch
) -> None:
    from fleet_agent.commands import handlers

    clock = FakeClock()
    vehicle = _Gate()
    calls = 0

    async def slow_ping(self: handlers.AgentPingCommand, v: Any) -> str | None:
        nonlocal calls
        calls += 1
        vehicle.started.set()
        await vehicle.release.wait()
        return "pong"

    monkeypatch.setattr(handlers.AgentPingCommand, "execute", slow_ping)
    executor = CommandExecutor(vehicle, outbox, "veh-01", clock=clock)
    env = envelope(clock, "agent.ping")

    task = asyncio.create_task(executor.handle(env))
    await vehicle.started.wait()
    task.cancel()
    with pytest.raises(asyncio.CancelledError):
        await task

    again = await executor.handle(env)
    assert (again.status, again.detail) == (AckStatus.DUPLICATE, "accepted")
    assert calls == 1


async def test_onay_semasi() -> None:
    ack = CommandAck(cmd_id="c", vehicle_id="veh-01", status=AckStatus.EXECUTED, at=1, detail=None)
    assert json.loads(ack.to_json()) == {
        "v": 1,
        "cmdId": "c",
        "vehicleId": "veh-01",
        "status": "executed",
        "at": 1,
        "detail": None,
    }
