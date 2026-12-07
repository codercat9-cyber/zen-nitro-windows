#!/bin/bash
# =============================================================================
#  sync-linux-repo.sh — снимок Linux-клиента для репозитория zen-nitro-linux.
#
#  Linux-клиент живёт здесь, в общем решении с Windows (одно ядро ZenNitro.Core).
#  Репозиторий zen-nitro-linux — самостоятельная копия того, что нужно для
#  сборки под Linux: ядро, окно Avalonia, проверки, linux/, документация.
#
#      tools/sync-linux-repo.sh <рабочая копия zen-nitro-linux>
#
#  Копирует поверх (bin/obj не берёт), удаляет в цели то, чего нет в источнике,
#  — кроме .git. Коммит делает человек (или вызывающий скрипт).
# =============================================================================
set -euo pipefail
SRC="$(cd "$(dirname "$(readlink -f "$0")")/.." && pwd)"
DST="${1:?укажите рабочую копию zen-nitro-linux}"
[ -d "$DST/.git" ] || [ -f "$DST/.git" ] || { echo "$DST — не git-репозиторий"; exit 1; }

EXC=(--exclude bin --exclude obj --exclude '*.user' --exclude .vs)
mkdir -p "$DST/src" "$DST/docs"
for p in ZenNitro.Core ZenNitro.Desktop ZenNitro.Check; do
  rsync -a --delete "${EXC[@]}" "$SRC/src/$p/" "$DST/src/$p/"
done
install -m 0644 "$SRC/src/Directory.Build.props" "$DST/src/Directory.Build.props"
rsync -a --delete "$SRC/linux/" "$DST/linux/"
install -m 0644 "$SRC/docs/LINUX.md" "$DST/docs/LINUX.md"
install -m 0644 "$SRC/LICENSE" "$DST/LICENSE"
install -m 0755 "$SRC/tools/build-linux.sh" "$DST/build-linux.sh"
install -m 0644 "$SRC/linux/README.repo.md" "$DST/README.md"
cat > "$DST/.gitignore" <<'EOF'
bin/
obj/
dist/
*.user
.vs/
EOF
echo "Снимок из $(git -C "$SRC" rev-parse --short HEAD) → $DST"
