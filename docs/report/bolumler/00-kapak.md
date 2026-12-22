---
title: "Offline-First Filo ve Görev Kontrol Platformu"
subtitle: "YMH 311 Yazılım Tasarımı ve Mimarisi — Dönem Projesi Raporu"
author: "Nisa APAYDIN"
date: "Aralık 2026"
lang: tr-TR
toc-title: "İçindekiler"
---

# Özet {.unnumbered}

Bu rapor, otonom araç filoları için geliştirilen bir izleme, görev yönetimi ve alarm platformunun mimari ve tasarım kararlarını, bu kararların kod içindeki karşılıklarını ve ölçümlerle doğrulanmasını anlatır. Araçlar tamamen simüle edilmiştir; her araç bir Docker konteynerinde çalışan bir Python ajanıdır.

Sistemin ana iddiası şudur: **araç ile istasyon arasındaki bağlantı kesildiğinde araç çalışmaya ve veri biriktirmeye devam eder; bağlantı gelince veri kayıpsız ve kopyasız aktarılır.** Bu iddia 5 dakikalık otomatik bir kesinti testiyle ölçülmüştür: kesintide üretilen 1.500 örneğin 1.500'ü veritabanına ulaşmış, kayıp 0, kopya 0, sıra boşluğu 0 çıkmıştır.

Mimari tek bir adla açıklanmaz. Her düzeyde ayrı bir soru vardır ve her soruya dersin mimari listesinden bir cevap seçilmiştir:

- Kontrol düzlemi **monolitik** ve **altı modüllü**dür.
- Her modül **N katmanlıdır**; istekler **MVC** controller'larıyla karşılanır.
- Araç ile sunucu **istemci-sunucu** ilişkisiyle ve **olay tabanlı** (MQTT) konuşur.
- Ajan içinde **veri merkezli** bir yapı vardır (SQLite outbox).
- Saha ile bulut arasında **tek yönlü dağıtık veritabanı çoğaltması** vardır.

Sekiz tasarım deseni (Strategy, Adapter, Factory, Observer, State, Command, Repository, Facade) somut bir proje problemine karşılık gelir; her biri kod konumu ve sınıf diyagramı parçasıyla verilmiştir. Tasarım ilkeleri otomatik testlerle korunur: modül sınırları için NetArchTest (A1-A5) ve import-linter (P1-P3), UML sınıf diyagramları için `check_diagrams.py`. Bilinçli bir sınır ihlalinin önce derleyicide, sonra mimari testte yakalandığı iki dal kanıt olarak repoda durur.

Kod, belgeler ve ölçüm dosyaları repodadır: <https://github.com/Nananisnana/Offline-First-Filo-ve-Gorev-Kontrol-Platformu>. Bütün ölçümler `docs/measurements/` altında JSON dosyası olarak saklıdır. Raporda geçen her sayı bu dosyalardan alınmıştır.

**Rapor düzeni.** Bölümler rubrik sırasını izler; her bölümün başında karşıladığı kriter yazılıdır. Ekler ADR'lerin tam metnini, REST ve MQTT sözleşmelerini ve demo adımlarını içerir.
