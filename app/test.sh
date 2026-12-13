#!/bin/bash
# 运行逻辑测试和内存设置库测试，不启动应用。
set -e
cd "$(dirname "$0")"
mkdir -p .build/module-cache .build/swift-module-cache
export CLANG_MODULE_CACHE_PATH="$PWD/.build/module-cache"
export SWIFT_MODULE_CACHE_PATH="$PWD/.build/swift-module-cache"
if [ "${1:-}" = "remote" ]; then
  mkdir -p .build/remote-tests
  printf '%s\n' 'runRemoteProtocolTests()' > .build/remote-tests/main.swift
  swiftc Sources/Remote/RemoteProtocol.swift Tests/TestSupport.swift Tests/RemoteProtocolTests.swift .build/remote-tests/main.swift -o .build/remote-tests/runner
  .build/remote-tests/runner
  exit
fi
# 省电检查：频谱每秒更新 30 次，只许律动条那一小块（MusicPage.swift 的 LiveBeat）订阅，整页订阅会让整页每秒重算 30 次。
subs=$(grep -rn "@ObservedObject var spectrum" Sources || true)
bad=$(printf '%s\n' "$subs" | grep . | grep -v "Sources/UI/MusicPage.swift" || true)
if [ "$(printf '%s\n' "$subs" | grep -c .)" -gt 1 ] || ! awk '/^(private )?struct /{s=$0} /@ObservedObject var spectrum/{if (s !~ /struct LiveBeat/) exit 1}' Sources/UI/MusicPage.swift; then bad="${bad:-$subs}"; fi
if [ -n "$bad" ]; then echo "FAIL: 频谱只能由 MusicPage.swift 的 LiveBeat 订阅，其它地方改成普通属性往下传：$bad"; exit 1; fi
# 省电检查：不许再用每秒 30 次的计时器重画（律动条靠频谱数据驱动，不另开计时器）。
bad=$(grep -rnE "by: *1(\.0)? */ *30([^0-9]|$)" Sources || true)
if [ -n "$bad" ]; then echo "FAIL: 不要开每秒 30 次的 TimelineView，改成由数据变化驱动：$bad"; exit 1; fi
echo "PowerChecks passed"
# 分块读文件只许走 JSONLReader（每块一个 autoreleasepool）；自己写 read(upToCount:) 循环会让全量重扫读多少占多少内存。
if grep -rn "read(upToCount" Sources | grep -v "^Sources/Cost/JSONLReader.swift:"; then
  echo "FAIL: 上面这些地方自己写了分块读文件。改成 JSONLReader.read(url:from:body:)，它每块包一层 autoreleasepool。" >&2
  exit 1
fi
# 消费金额的颜色只跟来源走（Claude 橙、Codex 蓝、Antigravity 紫，总额用花得最多那家），不按金额分档、不用彩虹。
if grep -rnE "moneyColors|rainbow|costTotalStyle" Sources ../android/app/src/main; then
  echo "FAIL: 上面这些地方又按金额分档上色。总额改用 costLeadStyle(vm)，来源金额用 costProviderStyle(p)（安卓用 providerMoneyBrush）。" >&2
  exit 1
fi
# 英文版：副屏页面（Sources/UI）里给人看的中文都要写成 L("中文", "English")，否则切到 English 还剩中文。
bad=$(grep -rnE '"[^"]*[一-龥][^"]*"' Sources/UI | grep -vE '^[^:]+:[0-9]+:\s*//' | grep -v 'L(' | grep -v 'formatter(' || true)
if [ -n "$bad" ]; then echo "FAIL: 这些界面文字没写英文，改成 L(\"中文\", \"English\")（见 Sources/Settings/L10n.swift）：$bad" >&2; exit 1; fi
SOURCES=()
while IFS= read -r f; do SOURCES+=("$f"); done < <(find Sources -name '*.swift' ! -path 'Sources/App/ReverieApp.swift' | sort)
TESTS=()
while IFS= read -r f; do TESTS+=("$f"); done < <(find Tests -name '*.swift' | sort)
swiftc -lsqlite3 "${SOURCES[@]}" "${TESTS[@]}" -o .build/reverie-tests
.build/reverie-tests
