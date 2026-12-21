# Derleme bağlamı repo köküdür (sim/ senaryo ve kayıtları imaja girer):
#   docker build -f agent/Dockerfile .
FROM python:3.12-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1 \
    PIP_DISABLE_PIP_VERSION_CHECK=1

WORKDIR /app

# Önce bağımlılıklar (katman önbelleği), sonra kod
COPY agent/pyproject.toml agent/pyproject.toml
RUN mkdir -p agent/fleet_agent && touch agent/fleet_agent/__init__.py \
 && pip install ./agent && pip uninstall -y fleet-agent
COPY agent/fleet_agent agent/fleet_agent
RUN pip install --no-deps ./agent

COPY sim /app/sim

# Root olmayan kullanıcı; outbox adlandırılmış volume'de (/data)
RUN useradd --system --uid 10001 --home /app agent \
 && mkdir -p /data && chown agent /data
USER agent
VOLUME /data

ENV DATA_DIR=/data \
    SCENARIOS_DIR=/app/sim/scenarios \
    RECORDINGS_DIR=/app/sim/recordings

ENTRYPOINT ["fleet-agent", "run"]
