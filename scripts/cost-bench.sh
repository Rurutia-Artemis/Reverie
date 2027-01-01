#!/bin/bash
# 消费统计基准（只读记录，不碰 Reverie 的缓存文件）：
#   bash scripts/cost-bench.sh <out.tsv>                       扫本机真实记录，打印用时和最高内存（超过 400 MB 失败），汇总写进 tsv
#   bash scripts/cost-bench.sh --freeze <快照目录> [MB]          把本机记录冻结成一份快照（同盘 APFS 克隆，不占空间），前后版本对照都扫它；
#                                                              给了 MB 就只挑扫描范围内最近改过的记录，凑到这么多为止（让占内存的旧版也能跑完）
#   bash scripts/cost-bench.sh --snapshot <快照目录> <out.tsv>   扫冻结快照
#   bash scripts/cost-bench.sh --app <快照目录> <out.tsv> [秒]    照 App 第一次统计的档位和存进度的办法扫；给了秒数就在那时中断，再从存下的进度接着扫完
#   bash scripts/cost-bench.sh --two-step <快照目录> <out.tsv>   在快照的一次性副本里把最近改过的 40 个记录文件截掉后半（含半行），
#                                                              扫一次；补全后在旧缓存上增量扫第二次。快照本身不动，副本用完删掉
set -euo pipefail
cd "$(dirname "$0")/.."
MARK=.cost-bench-snapshot
B=app/.build/cost-bench
build() {
  mkdir -p "$B"
  swiftc -O app/Sources/Cost/CostModel.swift app/Sources/Cost/ProtoWire.swift app/Sources/Cost/AntigravityReader.swift app/Sources/Cost/JSONLReader.swift \
    app/Sources/Cost/SpendAccounts.swift app/Sources/Cost/OrcaAccountIndex.swift app/Sources/Cost/CostDedup.swift app/Sources/Cost/CostStore.swift app/Sources/Cost/PricingCatalog.swift app/Sources/App/ReverieLog.swift app/Sources/Settings/L10n.swift \
    scripts/cost-bench/main.swift -o "$B/bench"
}
# 只认 --freeze 建的快照；先解析成真实目录，传链接进来也不会在原快照上动手。
snapshot() { [ -d "$1" ] && [ ! -L "$1" ] && [ -f "$1/$MARK" ] || { echo "不是 --freeze 建的快照目录（也不能是链接）：$1" >&2; exit 1; }; }
case "${1:-}" in
  --freeze)
    snap=$2; budget=${3:-}; [ -e "$snap" ] && { echo "已存在：$snap" >&2; exit 1; }
    for d in .claude/projects .codex/sessions .codex/archived_sessions .gemini/antigravity-cli/conversations; do
      src=$(cd "$HOME/$d" && pwd -P); mkdir -p "$snap/$(dirname "$d")"
      if [ -z "$budget" ]; then cp -cRp "$src" "$snap/$d" 2>/dev/null || cp -Rp "$src" "$snap/$d"; continue; fi
      mkdir -p "$snap/$d"; left=$(( budget * 1048576 / 4 ))   # 四类目录各分四分之一
      # SQLite 库连同它的 -wal / -shm 一起挑、一起复制，按主库（有 -wal 时取两者较新）的修改时间排序。
      while IFS= read -r f; do
        group=("$f"); for x in "$f-wal" "$f-shm"; do [ -e "$x" ] && group+=("$x"); done
        size=$(stat -f %z "${group[@]}" | awk '{s+=$1} END {print s}'); [ "$size" -le "$left" ] || continue; left=$((left - size))
        for g in "${group[@]}"; do
          rel=${g#"$src"/}; mkdir -p "$snap/$d/$(dirname -- "$rel")"; cp -cp "$g" "$snap/$d/$rel" 2>/dev/null || cp -p "$g" "$snap/$d/$rel"
        done
      done < <(find "$src" -type f \( -name '*.jsonl' -o -name '*.db' \) -print0 | while IFS= read -r -d '' f; do
                 m=$(stat -f %m "$f"); [ -e "$f-wal" ] && { w=$(stat -f %m "$f-wal"); [ "$w" -gt "$m" ] && m=$w; }
                 [ "$m" -ge $(( $(date +%s) - 34 * 86400 )) ] && printf '%s %s\n' "$m" "$f"
               done | sort -rn | cut -d' ' -f2-)
    done
    date > "$snap/$MARK"; echo "快照：$snap"; du -sh "$snap" ;;
  --snapshot)
    snapshot "$2"; build; "$B/bench" "$2" "$3" ;;
  --app)
    snapshot "$2"; build; progress=$(mktemp -d "${TMPDIR:-/tmp}/cost-bench.XXXXXX"); trap 'rm -rf "$progress"' EXIT
    "$B/bench" --app "$2" "$3" "$progress/cost-progress.json" ${4:+"$4"} ;;
  --two-step)
    snapshot "$2"; out=$3; build
    real=$(cd "$2" && pwd -P); work="$real.work-$$"; [ -e "$work" ] && { echo "已存在：$work" >&2; exit 1; }
    trap 'rm -rf "$work"' EXIT
    cp -cRp "$real/" "$work" 2>/dev/null || cp -Rp "$real/" "$work"
    [ -d "$work" ] && [ ! -L "$work" ] || { echo "副本没建成目录" >&2; exit 1; }
    full="$work/.full"; mkdir "$full"; pairs="$full/pairs.tsv"; : > "$pairs"; i=0; cut_bytes=0
    while IFS= read -r f; do
      i=$((i+1)); mv "$f" "$full/$i.jsonl"
      size=$(stat -f %z "$full/$i.jsonl"); head -c $((size / 2)) "$full/$i.jsonl" > "$f"
      touch -r "$full/$i.jsonl" "$f"; cut_bytes=$((cut_bytes + size - size / 2))
      printf '%s\t%s\n' "$f" "$full/$i.jsonl" >> "$pairs"
    done < <(find "$work/.claude/projects" "$work/.codex/sessions" "$work/.codex/archived_sessions" -name '*.jsonl' -size +20k -mtime -34 -print0 | xargs -0 stat -f '%m %N' | sort -rn | head -40 | cut -d' ' -f2-)
    [ "$i" -gt 0 ] || { echo "一个文件都没截短，对照无效" >&2; exit 1; }
    echo "截短 $i 个文件，第一次少读 $((cut_bytes >> 20)) MB" >&2
    "$B/bench" --two-step "$work" "$out" "$pairs" ;;
  *) build; "$B/bench" "$HOME" "${1:-/dev/stdout}" ;;
esac
