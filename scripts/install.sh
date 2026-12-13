#!/bin/bash
# 首次安装：把编好的 Reverie.app 放进 /Applications、写好开机项清单，再交给 deploy.sh 做签名核对、启动和窗口健康检查。
# 用法：bash scripts/install.sh app/Reverie.app [--enable-autostart]
# 已经装过（/Applications/Reverie.app 或开机项清单已存在）就拒绝，以后更新一律用 deploy.sh。
# 交给 deploy.sh 之前任何一步失败，都删掉本次新放的 App 和清单，可以直接重跑。
# REVERIE_APPLICATIONS_DIR 只给 scripts/test-install.sh 用，把安装目录指到临时目录；正式安装不要设。
set -euo pipefail
usage() { echo "用法: install.sh <Reverie.app> [--enable-autostart]" >&2; exit 2; }
[[ $# -ge 1 && $# -le 2 ]] || usage
candidate=$1
autostart=0
if [[ $# -eq 2 ]]; then [[ $2 == --enable-autostart ]] || usage; autostart=1; fi

script_dir=$(cd "$(dirname "$0")" && pwd)
install="${REVERIE_APPLICATIONS_DIR:-/Applications}/Reverie.app"
agent_dir="$HOME/Library/LaunchAgents"
agent_plist="$agent_dir/com.local.reverie.plist"
service="gui/$(id -u)/com.local.reverie"

if [[ -e $install || -L $install || -e $agent_plist || -L $agent_plist ]]; then
    echo "已经装过 Reverie；更新请用 bash scripts/deploy.sh <Reverie.app>" >&2
    exit 1
fi
[[ -x $candidate/Contents/MacOS/Reverie ]] || { echo "找不到编好的程序：$candidate（先跑 bash app/build.sh）" >&2; exit 1; }
# 和 deploy.sh 同一套要求：稳定的「Reverie Local」签名，否则辅助功能授权每次重编都会丢。
/usr/bin/codesign --verify --deep --strict "$candidate"
# 先存下输出再找：直接接 grep -q 会在 pipefail 下因 codesign 收到 SIGPIPE 而误判失败。
signature=$(/usr/bin/codesign -dvv "$candidate" 2>&1) || signature=
printf '%s\n' "$signature" | /usr/bin/grep -qx "Authority=${REVERIE_SIGN_IDENTITY:-Reverie Local}" || {
    echo "签名不是「${REVERIE_SIGN_IDENTITY:-Reverie Local}」：先跑 bash scripts/make-cert.sh，再重新 bash app/build.sh" >&2
    exit 1
}

# 两份产物先写到各自目标旁边的临时名，都写好、校验过再改名到位；失败时只删本次建的东西。
staged_app= staged_plist= placed_app=0 placed_plist=0 handed_over=0
cleanup() {
    local code=$? left=
    set +e  # 每项清理各自执行，一项失败不影响后面几项
    if [[ $handed_over == 0 ]]; then
        # 先撤正式位置上的 App 和清单（决定能否重跑），再删临时文件
        if [[ $placed_app == 1 ]]; then /bin/rm -rf "$install" || left+=" $install"; fi
        if [[ $placed_plist == 1 ]]; then /bin/rm -f "$agent_plist" || left+=" $agent_plist"; fi
        if [[ -n $staged_app ]]; then /bin/rm -rf "$staged_app" || left+=" $staged_app"; fi
        if [[ -n $staged_plist ]]; then /bin/rm -f "$staged_plist" || left+=" $staged_plist"; fi
        if [[ -n $left ]]; then
            echo "首次安装没完成，以下文件没删掉，请手动删除后重跑 install.sh：$left" >&2
        elif [[ $code != 0 ]]; then
            echo "首次安装没完成，已撤掉本次放进去的文件，处理好问题后可以直接重跑 install.sh" >&2
        fi
    fi
    return $code
}
trap cleanup EXIT

mkdir -p "$agent_dir"
staged_plist=$(/usr/bin/mktemp "$agent_dir/.com.local.reverie.plist.XXXXXX")
cat > "$staged_plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>com.local.reverie</string>
  <key>ProgramArguments</key>
  <array>
    <string>/Applications/Reverie.app/Contents/MacOS/Reverie</string>
  </array>
  <key>EnvironmentVariables</key>
  <dict>
    <key>REVERIE_ACCESSORY</key><string>1</string>
  </dict>
  <key>RunAtLoad</key>
  <true/>
  <key>KeepAlive</key>
  <dict>
    <key>SuccessfulExit</key><false/>
  </dict>
  <key>ProcessType</key>
  <string>Interactive</string>
</dict>
</plist>
PLIST
/usr/bin/plutil -lint "$staged_plist" >/dev/null

staged_app=$(/usr/bin/mktemp -d "$(dirname "$install")/.Reverie.app.XXXXXX")
/usr/bin/ditto "$candidate" "$staged_app"
/usr/bin/codesign --verify --deep --strict "$staged_app"

/bin/mv "$staged_app" "$install"; staged_app=; placed_app=1
/bin/mv "$staged_plist" "$agent_plist"; staged_plist=; placed_plist=1

# 放好之后走正常部署：核对签名、按需开机自启、启动并检查副屏窗口。
# 从这里起是「已安装」状态：deploy.sh 检查不过会退回到刚放好的这一份，之后用 deploy.sh 重试即可。
if [[ $autostart == 1 ]]; then
    handed_over=1
    exec /bin/bash "$script_dir/deploy.sh" "$candidate" --enable-autostart
fi
# 没要开机自启：清单里的 RunAtLoad 会让下次登录自动启动，所以交给 deploy.sh 之前先禁用这个登录项。
# deploy.sh 记下「已禁用」后，成功或退回都恢复成禁用；之后手动打开这一次。
/bin/launchctl disable "$service"
handed_over=1
/bin/bash "$script_dir/deploy.sh" "$candidate"
/usr/bin/open -a "$install"
echo "已安装并启动；没开开机自启。以后想开：bash scripts/deploy.sh app/Reverie.app --enable-autostart"
