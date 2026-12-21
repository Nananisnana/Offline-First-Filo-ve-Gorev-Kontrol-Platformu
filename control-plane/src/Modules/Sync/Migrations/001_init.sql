-- Sync modülü (ADR-07). İki tablo; hangisinin dolacağı örneğin moduna bağlıdır.

-- Saha (MODE=field): her akış için son başarılı gönderimin imleci. Bulut toplunun tamamını onaylayınca
-- (HTTP 200) imleç ilerler; hata olursa imleç yerinde kalır ve aynı aralık yeniden gönderilir (alıcı yinelemeleri atlar).
CREATE TABLE sync.cursors (
  stream          text        PRIMARY KEY,
  last_seq        bigint      NOT NULL DEFAULT 0,
  last_success_at timestamptz,
  last_error      text,
  last_error_at   timestamptz,
  updated_at      timestamptz NOT NULL DEFAULT now()
);

-- Bulut (MODE=cloud): hangi saha örneğinden hangi akışın en son ne zaman ve ne kadar geldiği.
CREATE TABLE sync.inbound (
  stream           text        NOT NULL,
  instance_id      text        NOT NULL,
  last_to_seq      bigint      NOT NULL,
  last_received_at timestamptz NOT NULL,
  batches          bigint      NOT NULL DEFAULT 0,
  total_accepted   bigint      NOT NULL DEFAULT 0,
  total_duplicates bigint      NOT NULL DEFAULT 0,
  PRIMARY KEY (stream, instance_id)
);
