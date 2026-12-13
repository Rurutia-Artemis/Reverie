#!/bin/bash
# publish.sh 接 Roadstar 发布门的测试：临时仓库 + 替身发布门（假 HOME），只在临时仓库里建 public 分支，不推送、不联网。
#   bash scripts/test-publish-gate.sh
set -u
# 先清掉继承的仓库定位变量，建夹具仓库时才不会写进调用方的仓库
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_COMMON_DIR GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES GIT_NAMESPACE GIT_PREFIX
SRC_SCRIPT="$(cd "$(dirname "$0")" && pwd)/publish.sh"
TMP_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/reverie-publish-test.XXXXXX")" || { echo "建不了临时目录" >&2; exit 2; }
TMP_ROOT="$(cd "$TMP_ROOT" && pwd -P)" && [ -n "$TMP_ROOT" ] && [ -d "$TMP_ROOT" ] || { echo "临时目录解析失败" >&2; exit 2; }
trap 'rm -rf "$TMP_ROOT"' EXIT
pass=0; failn=0
ok() { echo "ok - $1"; pass=$((pass+1)); }
bad() { echo "not ok - $1"; failn=$((failn+1)); }
G() { git -c user.name=t -c user.email=t@t "$@"; }

setup() {
  local c="$TMP_ROOT/$1"
  mkdir -p "$c/repo/scripts" "$c/home/.claude/skills/roadstar/scripts" "$c/log" "$c/tmp"
  cp "$SRC_SCRIPT" "$c/repo/scripts/publish.sh"
  printf '# 项目\n\n## Obsidian 共享项目记忆\n私人\n' > "$c/repo/CLAUDE.md"
  echo "committed" > "$c/repo/README.md"
  printf '# 规矩\n- 公开规则，真实安装按全局确认\n- 工作区 %s/x\n- `memory_context` 私人\n' "$c/repo" > "$c/repo/AGENTS.md"
  mkdir -p "$c/repo/docs/sub" && echo "子目录私人规矩" > "$c/repo/docs/sub/AGENTS.md"
  printf 'android/build/\n' > "$c/repo/.gitignore"
  mkdir -p "$c/repo/docs/roadstar/s" && echo "主人原话" > "$c/repo/docs/roadstar/s/brief.md"
  G -C "$c/repo" init -q -b "${2:-main}" && G -C "$c/repo" add -A && G -C "$c/repo" commit -q -m init
  cat > "$c/home/.claude/skills/roadstar/scripts/release-gate" <<EOF
#!/bin/sh
for a in "\$@"; do echo "\$a"; done > "$c/log/gate-args"
exit \${GATE_CODE:-0}
EOF
  chmod +x "$c/home/.claude/skills/roadstar/scripts/release-gate"
  echo "$c"
}
run() { (cd "$1/repo" && HOME="$1/home" TMPDIR="$1/tmp" GATE_CODE="$2" GIT_CONFIG_GLOBAL=/dev/null PATH="${3:-$PATH}" \
  bash scripts/publish.sh "test" >"$1/log/out" 2>&1); }
has_public() { git -C "$1/repo" show-ref --verify --quiet refs/heads/public; }

c=$(setup no-gate); rm "$c/home/.claude/skills/roadstar/scripts/release-gate"
run "$c" 0; code=$?
if [ $code -ne 0 ] && ! has_public "$c" && grep -q "发布门没装" "$c/log/out"; then ok "门没装按拒绝"; else bad "门没装 (code=$code)"; cat "$c/log/out"; fi

c=$(setup refuse)
run "$c" 1; code=$?
if [ $code -ne 0 ] && ! has_public "$c" && [ -s "$c/log/gate-args" ]; then ok "门拒绝就不导出"; else bad "门拒绝 (code=$code)"; fi

# 放行：参数是本仓库和 HEAD；导出的是提交内容，不含工作区改动和被忽略的编译产物
c=$(setup allow)
echo "dirty" > "$c/repo/README.md"; mkdir -p "$c/repo/android/build"; echo junk > "$c/repo/android/build/x"
run "$c" 0; code=$?
sha=$(git -C "$c/repo" rev-parse HEAD)
expect=$(printf '%s\n' --repo "$c/repo" --commit "$sha" --artifact-commit "$sha")
files=$(git -C "$c/repo" ls-tree -r --name-only public 2>/dev/null | tr '\n' ,)
if [ $code -eq 0 ] && [ "$(head -6 "$c/log/gate-args")" = "$expect" ] \
   && [ "$(git -C "$c/repo" show public:README.md 2>/dev/null)" = committed ] \
   && [ "$files" = ".gitignore,AGENTS.md,CLAUDE.md,README.md,scripts/publish.sh," ] \
   && ! git -C "$c/repo" show public:CLAUDE.md | grep -q 私人 \
   && ! git -C "$c/repo" show public:AGENTS.md | grep -q 私人 \
   && git -C "$c/repo" show public:AGENTS.md | grep -q "公开规则，真实安装先问用户" \
   && git -C "$c/repo" show public:AGENTS.md | grep -q "工作区 <repo>/x" \
   && [ -z "$(git -C "$c/repo" worktree list | sed 1d)" ]; then
  ok "放行：导出提交内容，不带工作区改动和忽略的产物"; else bad "放行 (code=$code files=$files)"; cat "$c/log/out"; fi

# 从别的仓库的钩子里调用（继承 GIT_DIR/GIT_WORK_TREE）：门查的仍是本仓库，public 建在本仓库，别的仓库不被改动
c=$(setup foreign)
mkdir -p "$c/other" && G -C "$c/other" init -q -b main && echo x > "$c/other/f" && G -C "$c/other" add -A && G -C "$c/other" commit -q -m o
(cd "$c/repo" && HOME="$c/home" TMPDIR="$c/tmp" GATE_CODE=0 GIT_CONFIG_GLOBAL=/dev/null GIT_DIR="$c/other/.git" GIT_WORK_TREE="$c/other"   bash scripts/publish.sh "test" >"$c/log/out" 2>&1); code=$?
sha=$(git -C "$c/repo" rev-parse HEAD)
expect=$(printf '%s\n' --repo "$c/repo" --commit "$sha" --artifact-commit "$sha")
if [ $code -eq 0 ] && [ "$(head -6 "$c/log/gate-args")" = "$expect" ] && has_public "$c"    && ! git -C "$c/other" show-ref --verify --quiet refs/heads/public && [ -z "$(git -C "$c/other" status --porcelain)" ]; then
  ok "继承别的仓库的 GIT_DIR 时仍查本仓库、不动别的仓库"; else bad "继承 GIT_DIR (code=$code)"; cat "$c/log/out"; fi

# 主干叫 master、没设 PUBLISH_NAME/PUBLISH_EMAIL：署名取放行提交的作者，导出成功
c=$(setup master master)
run "$c" 0; code=$?
if [ $code -eq 0 ] && has_public "$c" && [ "$(git -C "$c/repo" log -1 --format='%an <%ae>' public)" = "t <t@t>" ]; then
  ok "主干叫 master 时也能导出，署名取放行提交"; else bad "master (code=$code)"; cat "$c/log/out"; fi

# git archive 中途失败（吐出一个完整但缺文件的包后退出非 0，tar 照样解包成功）：整体失败，已有的 public 不变
c=$(setup broken-archive)
run "$c" 0; before=$(git -C "$c/repo" rev-parse public 2>/dev/null)
echo "next" > "$c/repo/README.md"; G -C "$c/repo" commit -qam next
mkdir -p "$c/fakebin"; real_git=$(command -v git)
printf '#!/bin/sh\nif [ "$1" = archive ]; then "%s" "$@" CLAUDE.md; exit 1; fi\nexec "%s" "$@"\n' "$real_git" "$real_git" > "$c/fakebin/git"
chmod +x "$c/fakebin/git"
run "$c" 0 "$c/fakebin:$PATH"; code=$?
if [ -n "$before" ] && [ $code -ne 0 ] && [ "$(git -C "$c/repo" rev-parse public)" = "$before" ]; then
  ok "归档中途失败就不更新 public"; else bad "归档失败 (code=$code before=$before)"; cat "$c/log/out"; fi

c=$(setup android-records)
mkdir -p "$c/repo/docs/android/rounds" "$c/repo/docs/android/verification"
for name in T-A2-report.md rounds/transcript.log verification/session.log; do
  printf '/%s/private/test\n' Users > "$c/repo/docs/android/$name"
done
echo protocol > "$c/repo/docs/android/protocol.md"
G -C "$c/repo" add docs && G -C "$c/repo" commit -qm records
run "$c" 0; code=$?
if [ $code -eq 0 ] && [ "$(git -C "$c/repo" ls-tree -r --name-only public -- docs/android)" = docs/android/protocol.md ]; then
  ok "安卓内部报告、执行和验证记录不进入导出树"; else bad "内部报告仍在或协议丢失 (code=$code)"; cat "$c/log/out"; fi

c=$(setup private-path)
printf '/%s/example/local.txt\n' Users | iconv -f UTF-8 -t UTF-16 > "$c/repo/private.md"
G -C "$c/repo" add private.md && G -C "$c/repo" commit -qm path
run "$c" 0; code=$?
if [ $code -ne 0 ] && ! has_public "$c" && grep -q 'private.md（本机绝对路径）' "$c/log/out"; then
  ok "残留本机路径阻止创建 public"; else bad "本机绝对路径未拦 (code=$code)"; cat "$c/log/out"; fi

c=$(setup private-key)
run "$c" 0; before=$(git -C "$c/repo" rev-parse public 2>/dev/null)
printf '%s%s\n' '-----BEGIN OPENSSH ' 'PRIVATE KEY-----' > "$c/repo/secret.txt"
G -C "$c/repo" add secret.txt && G -C "$c/repo" commit -qm key
run "$c" 0; code=$?
if [ -n "$before" ] && [ $code -ne 0 ] && [ "$(git -C "$c/repo" rev-parse public)" = "$before" ] &&
   grep -q 'secret.txt（疑似明文凭证）' "$c/log/out" && ! grep -q 'BEGIN OPENSSH' "$c/log/out"; then
  ok "疑似私钥只报文件名并且不更新已有 public"; else bad "疑似私钥未拦 (code=$code)"; cat "$c/log/out"; fi

c=$(setup token)
printf '%s%s\n' 'ghp_' '000000000000000000000000000000000000' > "$c/repo/old-token.txt"
G -C "$c/repo" add old-token.txt && G -C "$c/repo" commit -qm token
run "$c" 0; code=$?
if [ $code -ne 0 ] && ! has_public "$c" && grep -q 'old-token.txt（疑似明文凭证）' "$c/log/out"; then
  ok "疑似令牌阻止导出"; else bad "疑似令牌未拦 (code=$code)"; cat "$c/log/out"; fi

echo "# $pass 过，$failn 败"
[ $failn -eq 0 ]
