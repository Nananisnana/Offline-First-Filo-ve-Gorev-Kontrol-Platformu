-- Araç outbox tavanını aşınca en eski telemetriyi siler ve DataDropped{fromSeq,toSeq} olayı yollar.
-- Bu tablo o olayları saklar: check_integrity sıra boşluğunu "açıklanmış düşürme" ile "kayıp" diye ayırır.
-- event_id birincil anahtar: aynı olay ikinci kez gelirse ON CONFLICT DO NOTHING (yinelemeye dayanıklı alıcı).
CREATE TABLE telemetry.dropped_ranges (
  event_id    uuid        PRIMARY KEY,
  vehicle_id  text        NOT NULL,
  from_seq    bigint      NOT NULL,
  to_seq      bigint      NOT NULL,
  count       int         NOT NULL,
  reason      text,
  occurred_at timestamptz NOT NULL,
  received_at timestamptz NOT NULL DEFAULT now(),
  CHECK (from_seq <= to_seq)
);
CREATE INDEX ix_dropped_ranges_vehicle ON telemetry.dropped_ranges (vehicle_id, from_seq);
