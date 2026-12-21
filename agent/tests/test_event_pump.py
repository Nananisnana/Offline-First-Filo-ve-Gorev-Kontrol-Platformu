import asyncio
from pathlib import Path

from fleet_agent.event_pump import EventPump
from fleet_agent.models import AgentEvent
from fleet_agent.outbox import KIND_EVENT, Outbox


async def test_kuyruktaki_olaylar_sirayla_ve_zamanlariyla_outboxa_yazilir(tmp_path: Path) -> None:
    queue: asyncio.Queue[AgentEvent] = asyncio.Queue()
    async with Outbox(tmp_path / "o.db") as outbox:
        pump = EventPump(queue, outbox)
        task = asyncio.create_task(pump.run())
        for i, t in enumerate(["MissionAccepted", "MissionStarted", "WaypointReached"]):
            queue.put_nowait(AgentEvent(type=t, occurred_at=1000 + i, data={"missionId": "m", "i": i}))
        await asyncio.wait_for(queue.join(), timeout=2)
        task.cancel()

        batch = await outbox.next_batch()
        assert batch is not None and batch.kind == KIND_EVENT
        rows = [AgentEvent.model_validate_json(r.payload) for r in batch.rows]
        assert [(e.type, e.occurred_at, e.data["i"]) for e in rows] == [
            ("MissionAccepted", 1000, 0),
            ("MissionStarted", 1001, 1),
            ("WaypointReached", 1002, 2),
        ]
        assert pump.pumped == 3
