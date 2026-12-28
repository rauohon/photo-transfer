#!/usr/bin/env bash
# 화면 캡처 테스트: ./shot.sh <데이터폴더> <출력폴더> <장면...>
#   장면: main picked preview pcpreview picker newfolder addr favs favedit saved big small reading locked none settings settings+latest update+... (+로 조합: preview+big)
set -u
DATA="$1"; OUT="$2"; shift 2
EXE="$(dirname "$0")/../src/bin/Debug/net10.0-windows/PhotoTransfer.exe"
mkdir -p "$OUT"
for scene in "$@"; do
  extra=()
  [[ "$scene" == *reading* ]] && extra=(--fake-delay 1500)
  timeout 90 "$EXE" --fake "$DATA/phone" --settings "$DATA/settings.json" \
    --shot "$OUT/$scene.png" --scene "$scene" "${extra[@]}"
  if [[ -f "$OUT/$scene.png" ]]; then echo "ok   $scene"; else echo "FAIL $scene (exit $?)"; fi
done
