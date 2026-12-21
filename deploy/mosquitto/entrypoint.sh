#!/bin/sh
# Parola dosyası elle üretilmez: MQTT_USERS="kullanıcı:parola,kullanıcı:parola" çiftlerinden
# her açılışta yeniden üretilir. Böylece repoda parola ya da hash bulunmaz.
set -eu

PASSWD=/mosquitto/data/passwd
: "${MQTT_USERS:?MQTT_USERS tanımlı değil}"

mkdir -p /mosquitto/data
rm -f "$PASSWD"
touch "$PASSWD"
chmod 0700 "$PASSWD"

old_ifs=$IFS
IFS=','
for pair in $MQTT_USERS; do
  user=${pair%%:*}
  pass=${pair#*:}
  if [ -z "$user" ] || [ "$user" = "$pair" ] || [ -z "$pass" ]; then
    echo "entrypoint: geçersiz MQTT_USERS girdisi (kullanıcı:parola beklenir)" >&2
    exit 1
  fi
  mosquitto_passwd -b "$PASSWD" "$user" "$pass"
done
IFS=$old_ifs

chown -R mosquitto:mosquitto /mosquitto/data
exec /usr/sbin/mosquitto -c /mosquitto/config/mosquitto.conf
