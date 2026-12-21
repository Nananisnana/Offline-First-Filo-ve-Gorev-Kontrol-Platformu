from fleet_agent.config import AgentSettings
from fleet_agent.models import CommandEnvelope, StateMessage
from fleet_agent.uplink import Uplink

ENVELOPE = (
    '{"v":1,"cmdId":"c-1","type":"vehicle.stop","issuedAt":1,"expiresAt":2,'
    '"issuedBy":"operator@fleet.local","args":{}}'
)


def make(settings: AgentSettings, received: list[CommandEnvelope]) -> Uplink:
    async def on_command(env: CommandEnvelope) -> None:
        received.append(env)

    return Uplink(
        settings,
        state_provider=lambda: StateMessage(vehicle_id=settings.vehicle_id, online=True),
        on_command=on_command,
    )


async def test_kendi_cmd_konusundaki_gecerli_komut_isleyiciye_gider(settings: AgentSettings) -> None:
    received: list[CommandEnvelope] = []
    uplink = make(settings, received)

    await uplink._dispatch("fleet/veh-01/cmd", ENVELOPE.encode())

    assert [(e.cmd_id, e.type, e.expires_at) for e in received] == [("c-1", "vehicle.stop", 2)]


async def test_bozuk_mesaj_ve_baska_konu_yok_sayilir(settings: AgentSettings) -> None:
    received: list[CommandEnvelope] = []
    uplink = make(settings, received)

    await uplink._dispatch("fleet/veh-01/cmd", b"{bozuk")
    await uplink._dispatch("fleet/veh-01/cmd", b'{"v":2,"cmdId":"x"}')
    await uplink._dispatch("fleet/veh-02/cmd", ENVELOPE.encode())
    await uplink._dispatch("fleet/veh-01/config", ENVELOPE.encode())

    assert received == []


async def test_isleyici_hatasi_baglantiyi_dusurmez(settings: AgentSettings) -> None:
    async def boom(env: CommandEnvelope) -> None:
        raise RuntimeError("x")

    uplink = Uplink(
        settings, state_provider=lambda: StateMessage(vehicle_id="veh-01", online=True), on_command=boom
    )
    await uplink._dispatch("fleet/veh-01/cmd", ENVELOPE.encode())  # istisna dışarı sızmaz


async def test_config_konusu_config_isleyicisine_gider_baska_aracinki_gitmez(settings: AgentSettings) -> None:
    configs: list[bytes | bytearray | str] = []

    async def on_config(payload: bytes | bytearray | str) -> None:
        configs.append(payload)

    async def broken(payload: bytes | bytearray | str) -> None:
        raise RuntimeError("x")

    received: list[CommandEnvelope] = []
    uplink = make(settings, received)
    uplink._on_config = on_config
    await uplink._dispatch("fleet/veh-01/config", b'{"v":1,"configVersion":1}')
    await uplink._dispatch("fleet/veh-02/config", b'{"v":1,"configVersion":2}')
    assert configs == [b'{"v":1,"configVersion":1}']
    assert received == []

    uplink._on_config = broken
    await uplink._dispatch("fleet/veh-01/config", b"{}")  # istisna dışarı sızmaz
