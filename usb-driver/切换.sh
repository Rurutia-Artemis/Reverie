#!/bin/bash
# 副屏驱动切换：旧「USB 副屏」→ 新「USB 副屏 1920」（同样桌面 2304×528、截屏 1920×440；固定签名不掉权限、每步写日志、尺寸不对不黑屏）。
#   bash 切换.sh          换成新驱动；3 分钟内没出画面自动退回旧的
#   bash 切换.sh --back   退回旧驱动
# 旧驱动一直留在 /Applications，不删。
set -uo pipefail
NEW_SRC="$(cd "$(dirname "$0")" && pwd)/build/USB 副屏 1920.app"
NEW="/Applications/USB 副屏 1920.app"; NEW_ID=local.usbpanel.native1920
OLD="/Applications/USB 副屏.app"; OLD_ID=local.usbpanel.unified
LOG="$HOME/Library/Containers/$NEW_ID/Data/Library/Logs/USB副屏1920.log"

quit() {  # $1 bundle id, $2 app 路径
  osascript -e "quit app id \"$1\"" >/dev/null 2>&1
  for _ in $(seq 20); do pgrep -f "$2/Contents/MacOS" >/dev/null || return 0; sleep 0.5; done
  pkill -f "$2/Contents/MacOS"; sleep 1
}
screens() { swift -e 'import AppKit; for s in NSScreen.screens { print("  ", s.localizedName, Int(s.frame.width), "×", Int(s.frame.height)) }' 2>/dev/null; }
login_item() {  # $1 要留的 app，$2 要去掉的 app 名
  osascript -e "tell application \"System Events\" to delete (every login item whose name is \"$2\")" >/dev/null 2>&1
  osascript -e "tell application \"System Events\" to make login item at end with properties {path:\"$1\", hidden:true}" >/dev/null 2>&1
}

if [ "${1:-}" = "--back" ]; then
  quit $NEW_ID "$NEW"; open "$OLD"; login_item "$OLD" "USB 副屏 1920"
  sleep 6; echo "已退回旧驱动（USB 副屏），开机自启也换回旧的。现在的屏幕："; screens; exit 0
fi

[ -d "$NEW_SRC" ] || { echo "找不到编好的新驱动：$NEW_SRC"; exit 1; }
[ -d "$NEW" ] && { quit $NEW_ID "$NEW"; /usr/bin/trash "$NEW"; }
ditto "$NEW_SRC" "$NEW"
mkdir -p "$(dirname "$LOG")"; : > "$LOG" 2>/dev/null

echo "1/3 关掉旧驱动（只关不删）…"; quit $OLD_ID "$OLD"
echo "2/3 打开新驱动「USB 副屏 1920」…"; open "$NEW"
echo
echo "   如果弹出「屏幕录制」授权：在系统设置里打开「USB 副屏 1920」的开关，"
echo "   系统问要不要重新打开时点「退出并重新打开」。要「辅助功能」也一样打开。"
echo
echo "3/3 等副屏出画面（最多 3 分钟）…"
ok=0
for i in $(seq 180); do
  if grep -q "第一帧" "$LOG" 2>/dev/null && screens | grep -q "2304 × 528"; then ok=1; break; fi
  # 授权后系统会让它退出重开；没在跑就帮它重新打开
  [ $((i % 10)) = 0 ] && ! pgrep -f "$NEW/Contents/MacOS" >/dev/null && open "$NEW"
  sleep 1
done

echo; echo "—— 新驱动日志 ——"; cat "$LOG" 2>/dev/null || echo "（没有日志：新驱动没起来）"; echo
if [ $ok = 1 ]; then
  login_item "$NEW" "USB 副屏"
  echo "成功：副屏已出画面（桌面 2304×528，截屏缩到屏幕真实的 1920×440），开机自启已换成「USB 副屏 1920」。现在的屏幕："; screens
  echo "要退回：bash \"$0\" --back"
else
  echo "3 分钟内没出画面，自动退回旧驱动。"
  quit $NEW_ID "$NEW"; open "$OLD"; sleep 6; screens
  echo "把上面的日志发给我。"
  exit 1
fi
