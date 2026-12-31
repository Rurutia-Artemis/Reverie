#!/bin/bash
# 录动效视频：bash scripts/motion-reel.sh <输出目录> [music] [flow] [quota] [cost] [board]；不写场景就录 music quota cost board，几段同时录。
# REVERIE_THEME / REVERIE_LANG / REVERIE_COST_STYLE / REVERIE_COVER 和出固定图时一样用；REEL_MOTION=gentle 录「减弱动态效果」的样子；REEL_PACE 是放慢几倍来录（默认 4，成片仍是原速）；
# board（一屏混搭）可用 REEL_SIZE=1280x720 换副屏比例。
# flow 是音乐页的开始、停止、换歌、打断走一遍（可用 REEL_SIZE）。
# frames:start|stop|start-flip|stop-flip|song|song-back|song-flip|song-skip|title-first 不录像，离屏逐帧出一张联系表（REEL_STEP 每帧几秒，默认 0.08）。frames:measure 量开始、停止各多久完全停住，封面离时钟最近多远。
# gaps 是黄油粉色、自由版式、键盘连按走一遍；go:<页>:<页>… 按顺序翻，隔 REEL_GAP 秒。turn 是翻页走一遍；use|reset|reset-flip|period|period-back|period-flip|spend|board-turn 各录一个动作（-flip 是半路打断）。frames:turn:<从>:<到>[:<半路改去>] 出翻页联系表（music clock quota cost board board2 desk desk2，可接着写更多页，隔 REEL_GAP 秒按一下），frames:turn-measure[:<从>:<到>] 量各方向多久停稳、字离别的东西最近多少。
# 需要 ffmpeg。窗口藏在桌面底下，不打扰正在用的屏幕；只用示例数据。
set -euo pipefail
[ $# -ge 1 ] || { sed -n '2,7p' "$0" >&2; exit 2; }
cd "$(dirname "$0")/.."
B=.codex-build/motion-reel; mkdir -p "$B"
# 不带优化、只重编改过的文件，第二次起很快。
{ find app/Sources -name '*.swift' ! -name ReverieApp.swift; echo scripts/motion-reel/main.swift; } | sort > "$B/sources.txt"
python3 - "$B" <<'PY'
import json, sys, pathlib
b = pathlib.Path(sys.argv[1]); m = {"": {"swift-dependencies": str(b / "main.swiftdeps")}}
for s in (b / "sources.txt").read_text().split():
    o = str(b / s.replace("/", "_")[:-6]); m[s] = {"object": o + ".o", "swift-dependencies": o + ".swiftdeps", "dependencies": o + ".d"}
(b / "map.json").write_text(json.dumps(m))
PY
xargs swiftc -Onone -incremental -j 4 -module-name ReverieReel -output-file-map "$B/map.json" -emit-dependencies \
  -target "$(uname -m)-apple-macos14.0" -module-cache-path "$B/cache" -framework SwiftUI -framework AppKit -lsqlite3 -o "$B/reel" < "$B/sources.txt"
mkdir -p "$1"; OUT="$(cd "$1" && pwd)"; shift
[ $# -gt 0 ] || set -- music quota cost board
PIDS=()
for scene in "$@"; do
  case "$scene" in frames:*)      # 不录像，按弹簧逐帧离屏画成一张联系表
    REEL_FRAMES="${scene#frames:}" REEL_OUT="$OUT/$(tr : - <<<"${scene#frames:}")-${REEL_SIZE:-2304x528}.png" "$B/reel" & PIDS+=($!); continue ;;
  esac
  {
    REEL="$scene" REEL_OUT="$B/$scene.mov" "$B/reel" | sed "s/^/${scene}：/"
    ffmpeg -v error -y -i "$B/$scene.mov" -r 60 -c:v libx264 -crf 14 -preset medium -pix_fmt yuv420p -movflags +faststart "$OUT/$scene.mp4"
    rm -f "$B/$scene.mov"
  } & PIDS+=($!)
done
for pid in "${PIDS[@]}"; do wait "$pid"; done
