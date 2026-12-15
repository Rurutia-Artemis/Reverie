<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="Reverie：余っている小さなサブディスプレイが、音楽パネルと AI 使用量ダッシュボードになる">
</p>

<p align="center"><a href="./README.md">English</a> · <a href="./README.zh-CN.md">中文</a> · <b>日本語</b></p>

# Reverie

小さなサブディスプレイを「再生中」パネルと AI 使用量ダッシュボードに変える、macOS のメニューバー常駐アプリです。

<p align="center"><img src="docs/screenshots/music.png" width="100%" alt="音楽ページ：ジャケット、曲名、再生位置、操作ボタンと同期歌詞"></p>
<p align="center"><img src="docs/screenshots/quota.png" width="100%" alt="使用量ページ：Claude、Codex、Antigravity の利用上限リングとプラン表示"></p>
<p align="center"><img src="docs/screenshots/cost.png" width="100%" alt="支出ページ：合計リングと 3 社のモデル別支出、日別の棒グラフ"></p>

**3 つのページ**を ⌥↑ / ⌥↓ またはメニューバーのアイコンで切り替えます（マウスはサブ画面に入りません）。

- **音楽** — ジャケット、曲名、同期歌詞（翻訳付きも可）、再生位置、前へ / 再生 / 次へ。NetEase Cloud Music、Apple Music、Spotify、QQ Music に対応し、どのアプリを対象にするかは自分で選べます。背景はジャケットをぼかしたもので、曲ごとにページの色が変わります。再生中アプリのリアルタイムスペクトラムも表示できます。
- **使用量** — Claude Code、Codex、Antigravity の利用上限（5 時間、週、Fable などモデル別、Codex のクレジット残高）、プランバッジ、周期の進み具合、「消費が速い」警告。この Mac の `claude`、`codex`、`agy` CLI から読み取ります。ほかに 21 種の使用量 / 残高 API（DeepSeek、Kimi、Z.ai GLM、MiniMax、OpenRouter など）を自分のキーで有効にできます。
- **支出** — ローカルの Claude Code / Codex / Antigravity の使用量を **API 料金に換算**したらいくらか。モデル別、直近 7 日または今月。表示はリング・ランキング・推移の 3 種類。（定額プランで実際に払うのは月額なので、これは参考値であって請求額ではありません。）

テーマ：ダーク、ライト、バター、ピンク、またはシステムに合わせる。表示言語は中国語 / 英語。

## どんな画面サイズでも、レイアウトは自由に

2304×528 のバー型ディスプレイ向けに設計しています。それ以外の画面（16:9、4:3、縦型など）ではページがスナップグリッドに並び、メイン画面の **レイアウトスタジオ** で自由に組み替えられます。ウィジェットをドラッグ、端を引いてサイズ変更、空きマスの「＋」で追加。プレビューは実寸で描いたパネルそのものです。

<p align="center"><img src="docs/screenshots/studio.png" width="80%" alt="設定のレイアウトスタジオ：使用量ページのライブプレビューとサムネイル付きのウィジェット一覧"></p>
<p align="center"><img src="docs/screenshots/grid.png" width="60%" alt="16:9 画面に並べた使用量ページ（ピンクテーマ）"></p>

## 仕組み

<p align="center">
  <img src="./assets/readme/workflow.svg" width="100%" alt="3 つのローカルソースが 3 ページに対応：macOS の再生中情報 → 音楽、claude・codex・agy CLI と任意の使用量 API → 使用量、ローカルのセッション記録を models.dev の料金で換算 → 支出">
</p>

## インストール

ソースからビルドします。必要なもの：macOS 14 以降（スペクトラムは 14.2 以降、ビルドには 14.2 以降の SDK）、Xcode Command Line Tools、`cmake`。使用量 / 支出ページには、ログイン済みの [Claude Code](https://claude.com/claude-code)、[Codex CLI](https://github.com/openai/codex)、Antigravity（`agy`）のいずれかが必要です。

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # mediaremote-adapter を取得してビルド（コミット固定）
bash scripts/make-cert.sh    # 初回のみ：自己署名のコード署名証明書「Reverie Local」を作る
bash app/build.sh            # app/Reverie.app ができる
bash scripts/install.sh app/Reverie.app --enable-autostart  # 初回インストール：/Applications に入れてログイン時に起動
```

以後の更新は、ビルドし直して `bash scripts/deploy.sh app/Reverie.app` を実行します。新しいビルドに入れ替えてパネルのウィンドウを確認し、問題があれば旧版に戻します。

証明書が要る理由：macOS はアクセシビリティの許可を署名 ID に紐づけます。署名 ID が安定していれば再ビルドしても許可が残りますが、証明書がないと `build.sh` はアドホック署名に落ち、ビルドのたびに許可をやり直すことになります。

初回起動時に、メイン以外で一番小さいディスプレイを選んで記憶します。変更は 設定 → Display & System から。

> [!TIP]
> ウィジェットや色を変えたい、新しいデータソースを足したい——そんなときは AI コーディングエージェントに任せられます。**[AI エージェントで Reverie をカスタマイズする](docs/customize-with-ai.ja.md)** を参照してください。

## 求められる許可

- **アクセシビリティ** — サブディスプレイに来た他のウィンドウをメイン側へ戻し、ポインタがサブディスプレイに入らないようにする。
- **システムオーディオの録音** — スペクトラムを有効にした場合のみ。再生中のアプリの音だけを聞き、録音も保存もしません。
- **ログイン項目** — 自動起動を有効にした場合のみ。

## プライバシー

すべてローカルで動きます。

- 再生中の情報は macOS の MediaRemote から、[mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) 経由で取得します。
- 歌詞と高解像度ジャケットは「曲名 + アーティスト」で NetEase の公開 API から取得します。
- 使用量は `claude -p`（制御リクエスト `get_usage`。プロンプトは送らず、クォータも消費しません）、`codex app-server`（`account/rateLimits/read`）、`agy usage --json` を起動して読みます。Reverie はそれらのトークンを使いも保存もしません。Claude のプラン倍率を得るため、Claude Code がキーチェーンに保存している項目を `/usr/bin/security` で読み、プラン欄だけを取り出します。項目内のトークンは使わず、キャッシュもログ出力もしません。プランバッジは 設定 → Accounts で手動でも選べます。
- 任意の使用量 API は、入力したキーで各社の API を呼びます。キーは macOS のキーチェーンにだけ保存し、設定・レイアウト・ログには残しません。
- 支出は `~/.claude/projects/**/*.jsonl`、`~/.codex/sessions/**/*.jsonl`、`~/.codex/archived_sessions/**/*.jsonl`、Antigravity のローカルセッション DB（読み取りのみ）から計算し、料金は [models.dev](https://models.dev) を使います。差分キャッシュは `~/Library/Application Support/Reverie/` にあります。

## 開発

```bash
bash app/test.sh                                              # 単体テスト
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # 固定データで描画（バイト単位で再現可能）
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # 実データを任意サイズで描画
swift scripts/check-window.swift                              # いまサブディスプレイにあるウィンドウ
```

プロジェクトのルールは `AGENTS.md`、モジュールマップは `docs/模块地图.md`、デザイン仕様は `docs/design.md`（いずれも中国語。AI エージェントは問題なく読めます）。デザイントークンは `app/Sources/UI/Theme.swift`。

## クレジット

- [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) — macOS 15.4 以降での再生中情報の取得
- [CodexBar](https://github.com/steipete/CodexBar) — CLI の問い合わせ方法と料金表の参考
- フォント：阿里妈妈方圆体（Alimama FangYuanTi VF）© Taobao (China) Software Co., Ltd.、無償商用ライセンスに基づき同梱。日本語の仮名は M PLUS Rounded 1c（SIL Open Font License）

Anthropic、OpenAI、Google、NetEase および上記の各サービスとは関係ありません。各名称はそれぞれの所有者の商標です。

## ライセンス

[PolyForm Noncommercial 1.0.0](./LICENSE) © 2026 [Rurutia-Artemis](https://github.com/Rurutia-Artemis)

- **商用利用は禁止です。** 非商用であれば、無料で使用・改変・共有できます。
- **作者表示を必ず残してください。** 元のままでも改変版でも、共有するときは `LICENSE` の `Required Notice` の行（作者とプロジェクトのリンク）とライセンス条文を含めてください。
