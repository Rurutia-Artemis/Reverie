#!/bin/bash
# 建一个自签的代码签名证书「Reverie Local」，放进专用签名钥匙串（空口令，只放这张证书），
# 让每次编译的签名身份都一样，「辅助功能」「自动化」授权不会因为重编而失效。
# 不放登录钥匙串：那里的证书会被清掉，codesign 取私钥时还会弹授权框把编译卡住。
# 已有 ~/.config/reverie-codesign/id.p12（口令 reverie）就沿用它，签名身份不变。
set -e
NAME=${REVERIE_SIGN_IDENTITY:-Reverie Local}
DIR="$HOME/.config/reverie-codesign"
KC="${REVERIE_SIGN_KEYCHAIN:-$DIR/reverie-sign.keychain-db}"
mkdir -p "$DIR"
TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
# 能真签一个文件、严格校验通过、签名者就是这张证书才算可用。自签证书不设系统信任（那一步要弹密码框）：
# 不受信任时 find-identity -v 不列它，但签名和 build.sh 的严格校验都照样通过。
can_sign() {
  cp /usr/bin/true "$TMP/probe" && codesign --force --keychain "$KC" --sign "$NAME" "$TMP/probe" 2>/dev/null \
    && codesign --verify --strict "$TMP/probe" 2>/dev/null \
    && codesign -dvv "$TMP/probe" 2>&1 | grep -q "Authority=$NAME"
}
READY=0
if [ -f "$KC" ] && security unlock-keychain -p "" "$KC" 2>/dev/null && can_sign; then READY=1; fi
if [ "$READY" = 0 ]; then
# 老版本只把证书放在登录钥匙串、没留 id.p12：不自动导出（security export 会把整串钥匙串的身份和私钥都导出来），
# 也不新建同名证书（签名身份一换，「辅助功能」授权就失效）。停下，请本人在钥匙串访问里只导出那一张。
if [ ! -f "$DIR/id.p12" ] && security find-certificate -c "$NAME" "$HOME/Library/Keychains/login.keychain-db" >/dev/null 2>&1; then
  echo "登录钥匙串里已有旧证书 ${NAME}。为保持签名身份不变：打开「钥匙串访问」，在「我的证书」里右键 ${NAME} →「导出」，" >&2
  echo "存成 $DIR/id.p12、口令填 reverie，然后重新运行本脚本。" >&2
  exit 1
fi
if [ ! -f "$DIR/id.p12" ]; then
  openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=$NAME" \
    -addext "keyUsage=critical,digitalSignature" -addext "extendedKeyUsage=critical,codeSigning" \
    -keyout "$TMP/key.pem" -out "$TMP/cert.pem" 2>/dev/null
  # macOS 的 security 只认老式加密的 p12（OpenSSL 3 默认格式导不进）。
  openssl pkcs12 -export -keypbe PBE-SHA1-3DES -certpbe PBE-SHA1-3DES -macalg sha1 \
    -inkey "$TMP/key.pem" -in "$TMP/cert.pem" -out "$DIR/id.p12" -passout pass:reverie
fi
[ -f "$KC" ] || security create-keychain -p "" "$KC"
security set-keychain-settings "$KC"
security unlock-keychain -p "" "$KC"
security import "$DIR/id.p12" -k "$KC" -P reverie -T /usr/bin/codesign >/dev/null
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "" "$KC" >/dev/null
fi
can_sign || { echo "证书没建成：试签失败" >&2; exit 1; }
# 已装着 Reverie 时，新证书必须和装着的那份签名是同一张（比对叶证书指纹），否则「辅助功能」授权会失效；
# 确实要换身份（之后重新授权）就加 REVERIE_NEW_IDENTITY=1。
leaf() { codesign -d -r- "$1" 2>&1 | sed -n 's/.*certificate leaf = H"\([0-9a-f]*\)".*/\1/p'; }
INSTALLED="${REVERIE_INSTALLED_APP:-/Applications/Reverie.app}"
if [ -d "$INSTALLED" ] && [ "${REVERIE_NEW_IDENTITY:-0}" != "1" ]; then
  OLD=$(leaf "$INSTALLED"); NEW=$(leaf "$TMP/probe")
  if [ -n "$OLD" ] && [ "$OLD" != "$NEW" ]; then
    echo "这张证书（指纹 ${NEW}）和已装 Reverie 的签名（${OLD}）不是同一张，用它签名会让「辅助功能」授权失效。" >&2
    echo "请换成原来那张；确定要换身份就加 REVERIE_NEW_IDENTITY=1 重跑。" >&2
    # 被拒的这张不能留在构建用的钥匙串里（build.sh 按名字签名会用到它）：整个专用钥匙串删掉，换回原证书再跑会重建。
    security delete-keychain "$KC" 2>/dev/null || rm -f "$KC"
    exit 1
  fi
fi
[ "$READY" = 1 ] && echo "已有证书 ${NAME}" || echo "证书 ${NAME} 已就绪：${KC}"
