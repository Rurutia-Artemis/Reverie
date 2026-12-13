#!/bin/bash
# 编「USB 副屏 1920」：原厂 UsbDisplay 1.3.0 副本 + USBDisplay1920.dylib，用固定证书 Reverie Local 签名（权限不会因重编失效）。
# 用法：bash build.sh [输出目录] [原厂 UsbDisplay.app]
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
out=${1:-"$src/build"}
vendor=${2:-$HOME/Documents/RuruCode/备份/USB副屏/双程序回退/Applications/UsbDisplay.app}
app="$out/USB 副屏 1920.app"
kc="$HOME/.config/reverie-codesign/reverie-sign.keychain-db"
ident="Reverie Local"

[ -e "$app" ] && { echo "已存在：$app（先挪走）" >&2; exit 1; }
mkdir -p "$out"
ditto "$vendor" "$app"
info="$app/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Set :CFBundleIdentifier local.usbpanel.native1920' "$info"
/usr/libexec/PlistBuddy -c 'Set :CFBundleName USB 副屏 1920' "$info"
/usr/libexec/PlistBuddy -c 'Add :CFBundleDisplayName string USB 副屏 1920' "$info" 2>/dev/null || /usr/libexec/PlistBuddy -c 'Set :CFBundleDisplayName USB 副屏 1920' "$info"
plutil -lint -s "$info"
# 不带原厂的开机助手，开机自启只走系统登录项。
[ -d "$app/Contents/Library/LoginItems" ] && rm -rf "$app/Contents/Library/LoginItems"

xcrun clang -arch arm64 -O2 -Wall -Wextra -Werror -fobjc-arc -dynamiclib -mmacosx-version-min=27.0 \
  -Wl,-reexport_framework,AppKit -framework CoreImage -framework ScreenCaptureKit -framework CoreMedia -framework CoreVideo \
  -install_name @rpath/USBDisplay1920.dylib "$src/USBDisplay1920.m" -o "$app/Contents/Frameworks/USBDisplay1920.dylib"
xcrun lipo -thin arm64 "$vendor/Contents/MacOS/UsbDisplay" -output "$app/Contents/MacOS/UsbDisplay"
chmod u+w "$app/Contents/MacOS/UsbDisplay"
xcrun install_name_tool -change /System/Library/Frameworks/AppKit.framework/Versions/C/AppKit \
  @executable_path/../Frameworks/USBDisplay1920.dylib "$app/Contents/MacOS/UsbDisplay"

security unlock-keychain -p "" "$kc"
codesign -d --entitlements :- "$vendor" > "$out/entitlements.plist" 2>/dev/null
codesign --force --keychain "$kc" --sign "$ident" "$app/Contents/Frameworks/USBDisplay1920.dylib"
codesign --force --keychain "$kc" --sign "$ident" --entitlements "$out/entitlements.plist" "$app"
codesign --verify --deep --strict "$app"
sig=$(codesign -dvv "$app" 2>&1); [[ "$sig" == *"Authority=$ident"* ]] || { echo "签名不是 $ident" >&2; exit 1; }
rm "$out/entitlements.plist"
echo "编好：$app"
