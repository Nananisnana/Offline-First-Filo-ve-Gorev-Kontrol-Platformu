# Telemetri kayıtları (`ReplayAdapter`)

`ADAPTER=replay` ile çalışan ajan bu klasördeki bir CSV dosyasını oynatır (`RECORDING`, varsayılan
`pool_run_01.csv`). Kayıt sonuna gelince başa döner; zaman damgası kayıttaki değil oynatma anının saatidir.

| Sütun | Birim |
|---|---|
| `t_offset_s` | Kaydın başından saniye (kesin artan) |
| `battery_pct` | % |
| `depth_m` | m |
| `heading_deg` | derece (0 = +y, saat yönünde) |
| `speed_mps` | m/s |
| `pos_x`, `pos_y` | Havuz çerçevesi, m (50 × 25) |
| `temp_c` | °C |

## `pool_run_01.csv`

198 satır, 1 Hz, yaklaşık 3 dakika 18 saniye: havuzun doğu yarısında (x 27-46 m, y 4-20 m) beş şeritli tarama
turu, 1,5 ve 2,5 m derinlikte. Elde gerçek araç olmadığından (plan bölüm 1.6) kayıt simülatörün fizik modeli
başka bir rotada, sabit tohumla bir kez koşturularak üretildi. Oynatıcı için bunun önemi yok: CSV'nin nereden
geldiğini bilmez, gerçek bir araçtan alınmış bir kayıt da aynı biçimde oynatılır.
