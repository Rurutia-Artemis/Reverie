#!/usr/bin/env bash
# 用固定数据把副屏页面各画一遍，和基准版本逐字节对比；有一张不同就失败。
# 用法：bash scripts/compare-pages.sh <基准 Reverie.app> [新 Reverie.app，默认 app/Reverie.app]
# 基准一般用主干编出来的包（例如另一个工作副本里 bash app/build.sh 的产物）。
set -euo pipefail
cd "$(dirname "$0")/.."
BASE="${1:?用法：bash scripts/compare-pages.sh <基准 Reverie.app> [新 Reverie.app]}"
NEW="${2:-app/Reverie.app}"
OUT="$(mktemp -d)"
trap 'rm -rf "$OUT"' EXIT

SCENES=()
shoot() { # <包> <目录> <文件名> 环境变量...
  local app="$1" dir="$2" name="$3"; shift 3
  # 限时 60 秒；不依赖 timeout 命令（旧版 macOS 没有），用系统自带 perl 的 alarm。
  env "$@" REVERIE_SNAPSHOT="$dir/$name.png" /usr/bin/perl -e 'alarm shift; exec @ARGV' 60 "$app/Contents/MacOS/Reverie" >/dev/null 2>&1 || true
  [ "$dir" = "$OUT/base" ] && SCENES+=("$name")
  return 0
}

for side in base new; do
  app="$BASE"; [ "$side" = new ] && app="$NEW"
  mkdir -p "$OUT/$side"
  for f in music-playing quota-design quota-cn cost-design; do
    for t in night light; do shoot "$app" "$OUT/$side" "$f-$t" REVERIE_FIXTURE=$f REVERIE_THEME=$t; done
  done
  for s in rank trend; do shoot "$app" "$OUT/$side" "cost-$s" REVERIE_FIXTURE=cost-design REVERIE_COST_STYLE=$s; done
  for size in 1280x720 1024x768 720x1280; do
    for f in quota-design cost-design music-playing; do
      shoot "$app" "$OUT/$side" "$f-$size" REVERIE_FIXTURE=$f REVERIE_SNAPSHOT_SIZE=$size
    done
  done
done

# 每个场景两边都必须画出非空图，缺一张就算失败。
fail=0
for name in "${SCENES[@]}"; do
  a="$OUT/base/$name.png"; b="$OUT/new/$name.png"
  if [ ! -s "$a" ]; then echo "基准没画出：$name"; fail=1
  elif [ ! -s "$b" ]; then echo "新包没画出：$name"; fail=1
  elif [ "$(md5 -q "$a")" != "$(md5 -q "$b")" ]; then echo "不同：$name"; fail=1
  fi
done
count=${#SCENES[@]}
if [ "$fail" -ne 0 ]; then
  echo "FAIL: 页面和基准不一致。经典 2304×528 未改页必须逐像素相同；有意改动的页面先确认再换基准。"; exit 1
fi
echo "页面对照通过：$count 张与基准逐字节相同"
