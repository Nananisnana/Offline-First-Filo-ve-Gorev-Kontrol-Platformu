"""Bileşim kökü: bileşenleri kurar ve ``asyncio.TaskGroup`` ile birlikte çalıştırır."""

from __future__ import annotations

from fleet_agent.config import AgentSettings


class AgentRuntime:
    def __init__(self, settings: AgentSettings) -> None:
        self.settings = settings

    async def run(self) -> None:
        raise NotImplementedError("Faz 1")
