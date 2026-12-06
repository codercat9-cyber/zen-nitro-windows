# ZEN NITRO для Linux — на общем ядре с Windows

Решение от 06.12.2026: Linux-клиент живёт в этом же решении и использует то же
ядро `ZenNitro.Core`, что Windows. Логика (подписки, конфиги sing-box/Xray,
каскад, сторож, ZEN NEURO, журнал, терминал, audit) одна на обе системы, а не
«похожая». Различается только системный слой и окно.

## Устройство

```
src/
  ZenNitro.Core/            net9.0-windows + net9.0 (Linux)
    Platform/Win/…          WFP, wintun, реестр, Job Object, iphlpapi — только Windows
    Platform/Linux/…        nftables, ip, resolvectl, gsettings, SO_BINDTODEVICE — только Linux
  ZenNitro.App/             WPF — Windows
  ZenNitro.Desktop/         Avalonia — Linux (и при желании Windows): тот же дизайн
  ZenNitro.Check/           проверки ядра
linux/
  zen-nitro-setup.sh        разовая настройка прав (через pkexec)
  zen-nitro-helper.sh       корневой помощник: белый список команд, ничего лишнего
  zen-nitro.desktop         ярлык
```

Сборка Linux: `dotnet publish src/ZenNitro.Desktop -c Release -r linux-x64
--self-contained -p:PublishSingleFile=true` → один файл `ZenNitro`, .NET ставить не надо.

## Права на Linux (без Python и без пароля на каждое подключение)

Разовая настройка `zen-nitro-setup.sh` (через pkexec, пароль один раз):

- Копирует `sing-box` и `amneziawg-go` в `/usr/local/libexec/zen-nitro/`:
  - владелец — root;
  - перед копированием сверяется sha256 с `cores/VERSIONS.txt`;
  - копиям даётся `setcap cap_net_admin,cap_net_raw,cap_net_bind_service+ep`.
  
  Ядро поднимает TUN и маршруты от имени пользователя. Корень ядру не нужен, поэтому корнем нельзя что-то записать через `cache_file`.
- Ставит `zen-nitro-helper.sh` там же, владелец root, с `sudoers` NOPASSWD только на этот файл. Команды помощника:
  - `ks-on` / `ks-off` — kill switch на nftables. Таблица `inet zen_nitro`:
    - drop всего исходящего, кроме lo, `zentun*`/`zenawg*` и метки ядра (sing-box `route.default_mark`);
    - DHCP проходит;
    - локальная сеть — по выбору.
  - `awg-addr` / `awg-route` / `awg-down` — адреса и маршруты интерфейса AmneziaWG. Аргументы проверяются по шаблонам.
  - `dns-flush` — `resolvectl flush-caches`.
- Щит zapret2 остаётся службой `zen-nfqws.service`, её `nfqws-control.sh` уже на месте.

## Сопоставление системного слоя

| Windows | Linux |
|---|---|
| KillSwitch (WFP) | nftables через помощника |
| wintun (TUN ядра) | TUN sing-box `auto_route` + `strict_route` (ядро с CAP_NET_ADMIN) |
| AwgEngine: wintun + netsh | amneziawg-go (CAP_NET_ADMIN) + UAPI-сокет + помощник: адрес и маршруты |
| ProcessJob (Job Object) | группа процессов + PR_SET_PDEATHSIG, погасить всё при выходе |
| ProcEngine: Ctrl+C | SIGINT → SIGTERM → SIGKILL |
| SystemProxy (WinINet, реестр) | gsettings org.gnome.system.proxy + переменные в ~/.config/environment.d |
| TunJanitor (призраки wintun) | удалить брошенные zentun*/zenawg* (`ip link del` через помощника) |
| VpnCleaner (чужие VPN) | `/proc`: процессы чужих VPN, интерфейсы tun*/wg*; DNS — resolvectl |
| Physical (iphlpapi, IP_UNICAST_IF) | NetworkInterface + `/proc/net/route`, SO_BINDTODEVICE |
| Paths: *.exe | без .exe; данные — ~/.local/share/zen-nitro |
| ZapretEngine: winws2 | служба zen-nfqws (nfqws2 + Lua), профили — в nfqws-strategy |

## Чек-лист

- [ ] Ядро на два таргета; Win-файлы — в Platform/Win; сборка Windows не изменилась.
- [ ] Platform/Linux: KillSwitch, Physical, ProcessJob, ProcEngine, SystemProxy, TunJanitor, VpnCleaner, AwgEngine, Paths.
- [ ] ZapretEngine для Linux через zen-nfqws.
- [ ] linux/: setup, helper, ярлык.
- [ ] ZenNitro.Desktop (Avalonia): главная с кольцом, шторка серверов, настройки плитками, журнал и терминал, трей, 8 тем, готика.
- [ ] ZenNitro.Check проходит под Linux: sing-box check, xray -test, nfqws2 --dry-run.
- [ ] Комплект: ZenNitro + cores/ (Linux-бинарники) + rules/; ярлык на рабочем столе; старая сборка — в архив.
