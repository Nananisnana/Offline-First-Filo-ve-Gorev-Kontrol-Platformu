import json

import pytest
from pydantic import ValidationError

from fleet_agent.models import (
    CommandEnvelope,
    ConfigMessage,
    Metrics,
    Rule,
    SampleRecord,
    StateMessage,
    TelemetryMessage,
)

M = Metrics(battery_pct=77.2, depth_m=1.8, heading_deg=92.1, speed_mps=0.6, pos_x=12.3, pos_y=4.1, temp_c=41)


def test_telemetri_mesaji_kabloda_camelcase_metrikler_snake_case() -> None:
    msg = TelemetryMessage(vehicle_id="veh-01", sent_at=2, samples=[SampleRecord(seq=1, ts=1, m=M)])
    data = json.loads(msg.to_json())
    assert data["v"] == 1
    assert data["vehicleId"] == "veh-01"
    assert data["sentAt"] == 2
    assert data["samples"][0]["m"]["battery_pct"] == 77.2


def test_telemetri_mesaji_en_az_bir_en_cok_200_ornek_tasir() -> None:
    with pytest.raises(ValidationError):
        TelemetryMessage(vehicle_id="v", sent_at=0, samples=[])
    many = [SampleRecord(seq=i, ts=i, m=M) for i in range(1, 202)]
    with pytest.raises(ValidationError):
        TelemetryMessage(vehicle_id="v", sent_at=0, samples=many)


def test_komut_zarfi_plandaki_ornekten_okunur() -> None:
    raw = (
        '{"v":1,"cmdId":"9b1e","type":"mission.start","issuedAt":1766300000000,'
        '"expiresAt":1766300060000,"issuedBy":"operator@fleet.local","args":{"missionId":"m1"}}'
    )
    env = CommandEnvelope.model_validate_json(raw)
    assert env.cmd_id == "9b1e"
    assert env.expires_at - env.issued_at == 60_000
    assert env.args["missionId"] == "m1"


def test_config_mesaji_varsayilan_eylem_alarm_uretmektir() -> None:
    raw = (
        '{"v":1,"configVersion":7,"sampleIntervalS":1.0,"rules":[{"id":"low-battery",'
        '"metric":"battery_pct","op":"<","threshold":20,"forSeconds":10,"cooldownSeconds":300,'
        '"severity":"warning"}]}'
    )
    cfg = ConfigMessage.model_validate_json(raw)
    assert cfg.config_version == 7
    assert cfg.rules[0].for_seconds == 10
    assert cfg.rules[0].actions[0].type == "raise_alarm"


def test_gecersiz_isleç_reddedilir() -> None:
    with pytest.raises(ValidationError):
        Rule(id="r", metric="battery_pct", op="!=", threshold=1)  # type: ignore[arg-type]


def test_metrik_degeri_adiyla_okunur_bilinmeyen_metrik_hata_verir() -> None:
    assert M.value("depth_m") == 1.8
    with pytest.raises(KeyError):
        M.value("altitude")


def test_lwt_durum_mesaji_yalniz_cevrimdisi_bilgisini_tasir() -> None:
    lwt = json.loads(StateMessage(vehicle_id="veh-01", online=False, reason="lwt").to_json())
    assert lwt["online"] is False
    assert lwt["reason"] == "lwt"
