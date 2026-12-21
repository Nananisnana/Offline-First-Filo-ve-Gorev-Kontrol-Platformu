"""Komut satırı: ``fleet-agent run``."""

from __future__ import annotations

import asyncio

import typer

from fleet_agent import __version__

app = typer.Typer(add_completion=False, help="Offline-first filo ajanı")


@app.command()
def version() -> None:
    """Sürümü yazar."""
    typer.echo(__version__)


@app.command()
def run() -> None:
    """Ajanı ortam değişkenlerindeki ayarlarla çalıştırır."""
    from fleet_agent.config import AgentSettings
    from fleet_agent.runtime import AgentRuntime

    settings = AgentSettings()  # değerler ortam değişkenlerinden gelir
    asyncio.run(AgentRuntime(settings).run())


if __name__ == "__main__":
    app()
