# ZEN NITRO для Windows

Антицензурный VPN-клиент, порт Android-версии 3.9.5, доведённый до 3.9.7 (кольчуга против резки UDP, нейросеть без смены нод) ([codercat9-cyber/zen-nitro](https://github.com/codercat9-cyber/zen-nitro)) на C# / .NET 9 / WPF с доработками по спецификации `client_hardening_spec.md`.
Интерфейс — по слепку `docs/ДИЗАЙН-И-ИНТЕРФЕЙС.md`, логика — 1-в-1 с Kotlin: подписки, каскад отката, fail-closed, броня 3.9.5, белые списки, режим через телефон, самопроверка `audit`, журнал и терминал.

## Раскладка

```
ZEN NITRO\
  ZenNitro.exe              клиент (single-file, нужен .NET 9 Desktop Runtime)
  cores\                    ядра
    sing-box.exe            1.14.4 — TUN, маршрутизация, DNS, Clash API
    libcronet.dll           из комплекта sing-box
    xray.exe                26.11.9 — XHTTP, mKCP, VLESS Encryption, Finalmask, группы провайдера
    amneziawg-go.exe        v3.1.20260828 — WireGuard / AWG 1.0–3 (собран из исходников)
    wintun.dll              драйвер TUN (подпись WireGuard LLC)
    zapret2\                DPI-щит: winws2 + WinDivert + Lua-стратегии (v1.0.7)
    licenses\               лицензии всех ядер
    VERSIONS.txt            версии и контрольные суммы
  rules\                    geosite-ru / geoip-ru / geosite-ads (.srs, офлайн)
  data\                     создаётся при запуске: settings.json, nodes.json, awg.json, warp.json, journal\
  src\
    ZenNitro.sln
    ZenNitro.Core\          логика без UI
      Model\                Node, AwgProfile
      Parsing\              ссылки, конфиги Xray/sing-box, AWG (.conf, vpn://)
      Config\               сборщики конфигов sing-box 1.14 и Xray, Cloudflare, шум «как у Amnezia»
      Engines\              процессы ядер, Job Object, Clash API, zapret2, AWG (UAPI + netsh), kill switch (WFP), системный прокси
      Net\                  DoH-резолвер, физический интерфейс, пинги/проверка линии, WARP, X25519
      Tunnel.cs             подключение, каскад, сторож канала, статистика
      Subscriptions.cs      загрузка подписок (несколько клиентов, HWID, заглушки)
      Terminal.cs           команды «zen>»
    ZenNitro.App\           WPF: главная (кольцо), настройки (плитки), журнал и терминал, трей
    ZenNitro.Check\         проверки: матрица конфигов и сквозной тест
  tools\
    publish.ps1             сборка exe в корень (-SelfContained, -Check)
```

## Сборка и проверка

```powershell
.\tools\publish.ps1 -Check          # сборка + 160 проверок: sing-box check, xray -test, winws2 --dry-run, AWG, X25519, обучение нейросети
dotnet run --project src\ZenNitro.Check -c Release -- e2e "C:\Users\KOT\Desktop\ZEN NITRO"   # сквозной тест (режим прокси, локальные серверы)
```

## Что умеет

- **ZEN NEURO — нейросеть на линии.** Две маленькие MLP (31→24→8 и 26→16→1), учатся прямо на компьютере по исходам своих решений, наружу ничего не шлют. Раз в секунду смотрят телеметрию: RTT и скачки, поток, «поток встал», провалы проверки, дозвоны ядра и сигнатуры ТСПУ — заморозку соединений на 16–20 КБ и шквал RST. Лечат сами: перезапуск Xray без разрыва, другое ядро, нарезка приветствия, другая стратегия щита, **пересборка пакетов на лету** (броня вкл/выкл, конфиг заново, свежий поток), выход через WARP, переподъём. **Ноды нейросеть не меняет** (06.12.2026): только настройки и форма пакетов; порядок каскада — по правилам (последняя удача, затем пинг), каскад включает сам человек. Пока опыта мало — опора на правила каскада Android.
- **WARP одной кнопкой**: аккаунт регистрируется сам; авто-WARP включает выход через WARP для ИИ, если OpenAI режет регион ноды, и сам откатывает, если Cloudflare не видит `warp=on`.
- **Antigravity и консоль**: вход `127.0.0.1:3067` (как у Karing) + `HTTP_PROXY/HTTPS_PROXY/ALL_PROXY` и `NO_PROXY` для локальных адресов; автолечение мёртвых локальных прокси.
- **Правила / Глобально** на главной; «Выбить чужих VPN» (со списком и подтверждением) и «Вернуть интернет».
- Ядра гасятся мягко (Ctrl+C) — TUN-адаптер снимает само ядро; «призраки» wintun убираются, при занятом имени берётся следующее (ZenTun, ZenTun2…).
- Ядра: sing-box + Xray (выбор по транспорту, откат на второе ядро), AmneziaWG, DPI-щит zapret2 (6 пресетов + автоподбор).
- Режимы: TUN, TUN + прокси, только прокси (с системным прокси Windows), VPN + щит.
- WARP: регистрация, «WARP на выходе» ноды (весь трафик или только ИИ-сервисы), «WARP напрямую» через AWG с мусором перед рукопожатием.
- **Fail-closed без утечек (3.9.5 + client hardening)**: на старте `sing-box` `route.final` стоит на `selector` `proxy-sel` с дефолтом `block` и открывается через Clash API (с секретом) только после проверки канала через `probe-in`; при переподъёме, смене ноды и падении ядра WFP-блок ставится ДО остановки старого туннеля (с kill switch держит до восстановления, без kill switch — до 90 с с честным снятием).
- **Самопроверка `audit` (`SelfAudit`)**: стучится без пароля во все локальные порты (`Xray`, `probe-in`, `mixed-in`, `3067`) и Clash API, проверяет `route.final`, `selector=block`, IPv6 reject, `sniff`, порядок правил (домены строго выше IP), `strict_route`, шифрованный `boot-dns` и split-DNS (`.local/.lan`).
- **Броня 3.9.5**: Xray лёгкий отпечаток `hellochrome_120`, нарезка ClientHello через `finalmask.tcp` (`fragment`), строгий порядок `finalmask.udp` для Hysteria2 `[salamander, noise, udphop]`, AntiMl (случайный keepalive, Reality целым приветствием, `xmux` `maxConnections=2` для XHTTP), `tcpUserTimeout=12000`, `BoostRaw` для групп провайдера, `sniffing` на входе Xray, `xudp`, QUIC-блок, Cloudflare-safe отпечаток.
- **Туннель через телефон по USB/Wi-Fi (`Engine = 2`)**: ПК поднимает свой TUN и гонит весь трафик и DNS в прокси Zen Nitro на телефоне (`PcTunnelConfig` + автопоиск шлюза USB-модема).
- **Диагностика 3.9.5**: `CoreNoise` (безвредный шум ядер не красит журнал красным), `CoreAutopsy` (побайтовый разбор ошибок: TCP SYN + контроль `ya.ru` + детект поддельного RST ТСПУ + hex-дамп TLS/SOCKS5 + `#AUTOPSY`), `NetCheck` (параллельная проверка всех физических адаптеров через `IP_UNICAST_IF`), `WatchBrain` (контекстный бандит Thompson sampling с жёсткими рамками, когда `ZEN NEURO` выключена).
- **DNS и маршрутизация 3.9.5**: Split-DNS для `.local/.lan/.home.arpa/.internal/.localdomain`, опциональный Fake-IP (`cache_file` `store_fakeip: true`), отдельный `AdBlock` (`geosite-ads.srs`), пользовательские списки (Блок / Через туннель / Напрямую — домены и IP/CIDR раздельно).
- Белые списки: аварийные ноды, прикрытие разрешённым доменом.
- Защита: kill switch на WFP (динамическая сессия — ничего не остаётся в системе), РУ и выбранные программы (`process_name` / `process_path`) мимо туннеля, проверка утечек и `audit`.
- Журнал в формате Android (`┌── … └── ✔/✖`, `#DIAG`, `#AUTOPSY`), терминал `zen>`, трей, автозапуск через Планировщик, 8 тем, надпись готикой.

Права администратора нужны всегда (TUN, WinDivert, WFP) — exe просит их сам.
Чужой VPN с TUN (Karing и т. п.) перед подключением выключать: два TUN дерутся за маршруты, клиент предупредит в журнале.
