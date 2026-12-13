#!/bin/bash
# 首次安装脚本自测：临时 HOME + 临时「应用程序」目录 + 替身 deploy.sh，不碰真实 /Applications 和 launchd。
# 用法：bash scripts/test-install.sh（需要本机已有「Reverie Local」签名身份）
set -uo pipefail
cd "$(dirname "$0")/.."
SRC="$PWD/scripts/install.sh"
TMP_ROOT=$(mktemp -d)
trap 'chmod -R u+w "$TMP_ROOT" 2>/dev/null; rm -rf "$TMP_ROOT"' EXIT
pass=0 fail=0
ok() { echo "ok - $1"; pass=$((pass+1)); }
bad() { echo "FAIL - $1"; fail=$((fail+1)); }

# 一个用「Reverie Local」签名的小 App 当安装包
APP="$TMP_ROOT/Reverie.app"
mkdir -p "$APP/Contents/MacOS"
cp /bin/echo "$APP/Contents/MacOS/Reverie"
cat > "$APP/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.local.reverie</string>
<key>CFBundleExecutable</key><string>Reverie</string>
<key>CFBundlePackageType</key><string>APPL</string>
</dict></plist>
P
# 和 app/build.sh 一样优先用本机专用签名钥匙串
SIGN_KC="${REVERIE_SIGN_KEYCHAIN:-$HOME/.config/reverie-codesign/reverie-sign.keychain-db}"
KC_ARGS=()
if [ -f "$SIGN_KC" ] && security unlock-keychain -p "" "$SIGN_KC" 2>/dev/null; then KC_ARGS=(--keychain "$SIGN_KC"); fi
codesign -f ${KC_ARGS[@]+"${KC_ARGS[@]}"} -s "${REVERIE_SIGN_IDENTITY:-Reverie Local}" "$APP" >/dev/null 2>&1 || { echo "没有可用的「Reverie Local」签名身份（先跑 bash scripts/make-cert.sh）"; exit 1; }

setup() { # <名字> <替身部署退出码>
  local c="$TMP_ROOT/$1"
  mkdir -p "$c/scripts" "$c/home" "$c/apps" "$c/log"
  cp "$SRC" "$c/scripts/install.sh"
  printf '#!/bin/bash\nprintf "%%s\\n" "$@" > "%s/log/deploy-args"\nexit %s\n' "$c" "$2" > "$c/scripts/deploy.sh"
  echo "$c"
}
run() { (HOME="$1/home" REVERIE_APPLICATIONS_DIR="$1/apps" bash "$1/scripts/install.sh" "$APP" --enable-autostart >"$1/log/out" 2>&1); }
plist() { echo "$1/home/Library/LaunchAgents/com.local.reverie.plist"; }
leftovers() { find "$1/apps" "$1/home/Library/LaunchAgents" -mindepth 1 -maxdepth 1 2>/dev/null | wc -l | tr -d ' '; }

c=$(setup fresh 0); run "$c"; code=$?
if [ $code -eq 0 ] && [ -x "$c/apps/Reverie.app/Contents/MacOS/Reverie" ] && plutil -lint "$(plist "$c")" >/dev/null \
   && [ "$(cat "$c/log/deploy-args")" = "$(printf '%s\n' "$APP" --enable-autostart)" ] && [ "$(leftovers "$c")" = 2 ]; then
  ok "全新安装：放好 App 和清单，交给 deploy.sh 开自启"; else bad "全新安装 (code=$code)"; cat "$c/log/out"; fi

c=$(setup installed 0); mkdir -p "$c/apps/Reverie.app"; run "$c"; code=$?
if [ $code -eq 1 ] && grep -q "已经装过" "$c/log/out" && [ ! -e "$c/log/deploy-args" ] && [ ! -e "$(plist "$c")" ]; then
  ok "已装过就拒绝，不动任何东西"; else bad "已装过 (code=$code)"; fi

c=$(setup no-apps-dir 0); chmod a-w "$c/apps"; run "$c"; code=$?; chmod u+w "$c/apps"
if [ $code -ne 0 ] && [ "$(leftovers "$c")" = 0 ] && [ ! -e "$c/log/deploy-args" ] && grep -q "已撤掉" "$c/log/out"; then
  ok "清单写好后放 App 失败：撤掉临时清单，不留半装状态"; else bad "中途失败清理 (code=$code left=$(leftovers "$c"))"; cat "$c/log/out"; fi
run "$c"; code=$?
if [ $code -eq 0 ] && [ -e "$(plist "$c")" ] && [ -d "$c/apps/Reverie.app" ]; then
  ok "中途失败后修好再跑，能装上"; else bad "失败后重跑 (code=$code)"; cat "$c/log/out"; fi

c=$(setup deploy-fails 1); run "$c"; code=$?
if [ $code -eq 1 ] && [ -d "$c/apps/Reverie.app" ] && [ -e "$(plist "$c")" ]; then
  ok "交给 deploy.sh 后失败：保留已安装状态，之后用 deploy.sh 重试"; else bad "部署失败 (code=$code)"; fi

echo "# $pass 过，$fail 败"
[ $fail -eq 0 ]
