#!/bin/bash
# 把当前工作树导出到孤儿分支 public（不带历史、不带私人文件），推到 GitHub 用。
# 用法：bash scripts/publish.sh "提交说明"；之后 git push origin public:main
# 第一步过 Roadstar 发布门（当前提交没进 main、工作区不干净、门没装都拒）；放行后只从这个提交的内容导出，
# 不读工作区，被 .gitignore 忽略的编译产物（如 android/build）也不会混进去。
set -eo pipefail  # 归档中途失败时管道整体失败，不拿残包去更新 public
cd "$(dirname "$0")/.."
# 继承来的仓库定位变量会让 git 查到、写到别的仓库，先清掉
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_COMMON_DIR GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES GIT_NAMESPACE GIT_PREFIX
COMMIT=$(git rev-parse --verify 'HEAD^{commit}')
RELEASE_GATE="$HOME/.claude/skills/roadstar/scripts/release-gate"
if [ ! -x "$RELEASE_GATE" ]; then
  echo "Roadstar 发布门没装，按拒绝处理（应在 ${RELEASE_GATE}）" >&2
  exit 1
fi
"$RELEASE_GATE" --repo "$PWD" --commit "$COMMIT" --artifact-commit "$COMMIT" --what "Reverie 导出公开分支 public"
MSG=${1:-"Update"}
EXPORT=$(mktemp -d)
SRC=$(mktemp -d)
trap 'rm -rf "$EXPORT" "$SRC"; git worktree remove --force "$EXPORT.wt" 2>/dev/null || true; git worktree prune' EXIT
git archive "$COMMIT" | tar -x -C "$SRC"
rsync -a --delete \
  --exclude .git --exclude .build --exclude 'app/.build' --exclude 'app/Reverie.app' \
  --exclude mediaremote-adapter --exclude 'design/directions/.build' --exclude 'design/directions/v1' \
  --exclude 'design/directions/out' --exclude docs/roundtable --exclude docs/roadstar --exclude CODEX_HANDOFF.md --exclude '/*/AGENTS.md' --exclude '/*/**/AGENTS.md' \
  --exclude "/docs/android/*report*" --exclude "/docs/android/rounds/" --exclude "/docs/android/verification/" \
  --exclude nowplaying_test --exclude nowplaying_test.swift --exclude .DS_Store --exclude '.claude' \
  --exclude 'app/Resources/ReverieIcon1024.tiff' \
  "$SRC/" "$EXPORT/"
# CLAUDE.md：去掉共享记忆那一节和本机路径；AGENTS.md：去掉共享记忆那条，「按全局确认」改成先问用户；CHANGELOG：本机路径改成 ~。
python3 - "$EXPORT" <<'PY'
import codecs, re, sys, os
from pathlib import Path
root = sys.argv[1]
home = os.path.expanduser("~")
repo = os.getcwd()
p = os.path.join(root, "CLAUDE.md")
s = open(p).read()
s = re.sub(r"\n## Obsidian 共享项目记忆.*", "\n", s, flags=re.S)
s = s.replace(repo, "<repo>").replace(home, "~")
open(p, "w").write(s)
p = os.path.join(root, "AGENTS.md")
if os.path.exists(p):
    lines = [l for l in open(p).read().splitlines(True) if "memory_context" not in l]
    s = "".join(lines).replace("按全局确认", "先问用户").replace(repo, "<repo>").replace(home, "~")
    open(p, "w").write(s)
for name in ["CHANGELOG.md", "README.md"]:
    p = os.path.join(root, name)
    if os.path.exists(p):
        s = open(p).read().replace(repo, "<repo>").replace(home, "~")
        s = re.sub(r"~/Documents/RuruCode/备份/", "<backup>/", s)
        open(p, "w").write(s)
# 在创建或改动 public 前扫描最终导出内容。只报文件名及类别，不打印匹配的秘密。
local_path = b"/" + b"Users/"
credential = re.compile(
    rb"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY-----"
    rb"|(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{35,}|"
    rb"sk-(?:proj-|ant-api[0-9]+-|live_)?[A-Za-z0-9_-]{24,}|AIza[A-Za-z0-9_-]{35}|AKIA[A-Z0-9]{16}|"
    rb"xox[baprs]-[A-Za-z0-9-]{20,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{16,})"
    rb"|(?i:bearer\s+[a-z0-9._~+/=-]{24,})"
    rb"|(?i:[\x22\x27]?(?:api[_-]?key|access[_-]?token|auth[_-]?token|secret[_-]?key|client[_-]?secret)"
    rb"[\x22\x27]?\s*[:=]\s*[\x22\x27][a-z0-9._~+/=-]{24,}[\x22\x27])"
)
issues = []
export = Path(root)
for path in export.rglob("*"):
    reason = None
    if path.is_symlink():
        target = Path(os.readlink(path))
        if target.is_absolute() or not (path.parent / target).resolve().is_relative_to(export):
            reason = "指向导出目录外的链接"
    elif path.is_file():
        data = path.read_bytes()
        if data.startswith((codecs.BOM_UTF32_LE, codecs.BOM_UTF32_BE)):
            data = data.decode("utf-32", errors="replace").encode()
        elif data.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)):
            data = data.decode("utf-16", errors="replace").encode()
        if b"\x00" not in data[:8192]:
            if local_path in data:
                reason = "本机绝对路径"
            elif credential.search(data):
                reason = "疑似明文凭证"
    if reason:
        issues.append((path.relative_to(export), reason))
if issues:
    for path, reason in issues:
        print(f"公开导出拒绝：{path}（{reason}）", file=sys.stderr)
    sys.exit(1)

PY
if git show-ref --verify --quiet refs/heads/public; then
  git worktree add -q "$EXPORT.wt" public
else
  git worktree add -q --detach "$EXPORT.wt"
  (cd "$EXPORT.wt" && git checkout -q --orphan public && git rm -rfq . >/dev/null 2>&1 || true)
fi
rsync -a --delete --exclude .git "$EXPORT/" "$EXPORT.wt/"
# 公开提交的署名：默认用放行那个提交的作者（主干叫 main 或 master 都行），邮箱建议用 GitHub 的 noreply（PUBLISH_EMAIL）。
export GIT_AUTHOR_NAME=${PUBLISH_NAME:-$(git log -1 --format=%an "$COMMIT")}
export GIT_COMMITTER_NAME=$GIT_AUTHOR_NAME
export GIT_AUTHOR_EMAIL=${PUBLISH_EMAIL:-$(git log -1 --format=%ae "$COMMIT")}
export GIT_COMMITTER_EMAIL=$GIT_AUTHOR_EMAIL
(cd "$EXPORT.wt" && git add -A && git commit -q -m "$MSG" && git log --oneline -1)
git worktree remove --force "$EXPORT.wt"
echo "分支 public 已更新；推送：git push origin public:main"
