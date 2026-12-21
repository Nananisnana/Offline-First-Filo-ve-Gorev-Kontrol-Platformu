"""``CommandExecutor``: Command deseninde çağıran (invoker).

Gelen komutu sırayla denetler (plan 6.4):

1. ``processed_commands``'ta ``cmdId`` varsa yürütmez, önceki onayı ``duplicate`` olarak yeniden yollar
   (ayrıntıda önceki durum). Komut en çok bir kez yürütülür: araç için güvenli taraf budur.
2. ``now > expiresAt`` ise ``expired``: araç çevrimdışıyken verilmiş bayat komut yürütülmez.
3. Tip bilinmiyor ya da argüman geçersizse ``rejected``; adaptör gereken arayüzü gerçeklemiyorsa
   ``rejected`` (ayrıntı ``unsupported``).
4. Aksi halde ``accepted`` → yürüt → ``executed`` ya da ``failed``.

Her onay outbox'a yazılır (ağ yokken de kaybolmaz). ``accepted`` yürütmeden ÖNCE işlenmiş olarak
kaydedilir: süreç yürütme sırasında çökerse komut tekrar teslim edildiğinde yeniden yürütülmez.
"""

from __future__ import annotations

import time
from collections.abc import Callable
from typing import Protocol

import structlog

from fleet_agent.commands.registry import CommandFactory, UnknownCommandError
from fleet_agent.models import AckStatus, CommandAck, CommandEnvelope

log = structlog.get_logger("commands")

DETAIL_UNSUPPORTED = "unsupported"


class AckStore(Protocol):
    """Onayların yazıldığı yer: çalışma zamanında ``Outbox``."""

    async def processed_command(self, cmd_id: str) -> CommandAck | None: ...
    async def record_cmd_ack(self, ack: CommandAck) -> None: ...
    async def add_cmd_ack(self, ack: CommandAck) -> None: ...


class CommandExecutor:
    def __init__(
        self,
        vehicle: object,
        acks: AckStore,
        vehicle_id: str,
        clock: Callable[[], float] = time.time,
    ) -> None:
        self.vehicle = vehicle
        self.acks = acks
        self.vehicle_id = vehicle_id
        self._clock = clock

    def _ack(self, env: CommandEnvelope, status: AckStatus, detail: str | None = None) -> CommandAck:
        return CommandAck(
            cmd_id=env.cmd_id,
            vehicle_id=self.vehicle_id,
            status=status,
            at=int(self._clock() * 1000),
            detail=detail,
        )

    async def handle(self, env: CommandEnvelope) -> CommandAck:
        """Komutu işler ve son onayı döndürür."""
        previous = await self.acks.processed_command(env.cmd_id)
        if previous is not None:
            ack = self._ack(env, AckStatus.DUPLICATE, previous.status.value)
            await self.acks.add_cmd_ack(ack)
            log.info("command_duplicate", cmd_id=env.cmd_id, type=env.type, previous=previous.status.value)
            return ack

        if self._clock() * 1000 > env.expires_at:
            late_s = round(self._clock() - env.expires_at / 1000, 1)
            log.warning("command_expired", cmd_id=env.cmd_id, type=env.type, late_s=late_s)
            return await self._finish(env, AckStatus.EXPIRED, f"late_by_{late_s}s")

        try:
            command = CommandFactory.from_envelope(env)
        except UnknownCommandError:
            return await self._finish(env, AckStatus.REJECTED, "unknown_type")
        except ValueError as exc:
            return await self._finish(env, AckStatus.REJECTED, f"invalid_args: {exc}")

        if not isinstance(self.vehicle, command.requires):
            log.warning(
                "command_unsupported", cmd_id=env.cmd_id, type=env.type, requires=command.requires.__name__
            )
            return await self._finish(env, AckStatus.REJECTED, DETAIL_UNSUPPORTED)

        await self.acks.record_cmd_ack(self._ack(env, AckStatus.ACCEPTED))
        try:
            detail = await command.execute(self.vehicle)
        except Exception as exc:  # komutun hatası ajanı düşürmez; onaya yazılır
            detail = getattr(exc, "detail", None) or f"{type(exc).__name__}: {exc}"
            log.warning("command_failed", cmd_id=env.cmd_id, type=env.type, detail=detail)
            return await self._finish(env, AckStatus.FAILED, detail)
        log.info("command_executed", cmd_id=env.cmd_id, type=env.type, detail=detail)
        return await self._finish(env, AckStatus.EXECUTED, detail)

    async def _finish(self, env: CommandEnvelope, status: AckStatus, detail: str | None) -> CommandAck:
        ack = self._ack(env, status, detail)
        await self.acks.record_cmd_ack(ack)
        return ack
