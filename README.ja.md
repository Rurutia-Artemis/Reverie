<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="Reverie：余っている小さなサブディスプレイが、音楽パネルと AI 使用量ダッシュボードになる">
</p>

<p align="center"><a href="./README.md">English</a> · <a href="./README.zh-CN.md">中文</a> · <b>日本語</b> · <a href="./windows/">Windows</a></p>

# Reverie

小さなサブディスプレイを「再生中」パネルと AI 使用量ダッシュボードに変える、macOS のメニューバー常駐アプリです。

<p align="center"><img src="docs/screenshots/music.gif" width="100%" alt="音楽ページ：ジャケット、曲名、再生位置、操作ボタンと同期歌詞"></p>
<p align="center"><img src="docs/screenshots/quota.png" width="100%" alt="使用量ページ：Claude、Codex、Antigravity の利用上限リングとプラン表示"></p>
<p align="center"><img src="docs/screenshots/cost.png" width="100%" alt="支出ページ：合計リングと 3 社のモデル別支出、日別の棒グラフ"></p>

**3 つのページ**をメニューバーのアイコンから切り替えます（設定でグローバルショートカット `⌥↑ / ⌥↓` や「ポインタをサブ画面に入れない」ロックもオンにできます）。

- **音楽** — ジャケット、曲名、同期歌詞（翻訳付きも可）、再生位置、前へ / 再生 / 次へ。新規インストールでは NetEase Cloud Music、Apple Music、Spotify、QQ Music が既定で有効で、設定から選べます。背景はジャケットをぼかしたもので、曲ごとにページの色が変わります。リアルオーディオスペクトラムも表示可能（現在は NetEase / Apple Music に対応し、それ以外の再生アプリや歌詞なしの曲ではアニメーション波形に自動フォールバックします）。
- **使用量** — Claude Code、Codex、Antigravity の利用上限（5 時間、週、Fable などモデル別、Codex のクレジット残高）、プランバッジ、周期の進み具合、「消費が速い」警告。この Mac の `claude`、`codex`、`agy` CLI から読み取ります（プロキシ環境変数を引き継ぎます）。ほかに 21 種の使用量 / 残高 API（DeepSeek、Kimi、Z.ai GLM、MiniMax、OpenRouter など）を自分のキーで有効にできます。
- **支出** — ローカルの Claude Code / Codex / Antigravity の使用量を **API 料金に換算**したらいくらか。お使いのシステムのタイムゾーンに合わせて日別集計し、モデル別・直近 7 日または今月を表示。リング・ランキング・推移の 3 種類。（定額プランで実際に払うのは月額なので、これは参考値であって請求額ではありません。）

テーマ：ダーク、ライト、バター、ピンク、またはシステムに合わせる。初期表示は中国語 UI で、設定右上から英語へ切り替え可能。フォントは同梱の阿里妈妈方圆体を使用します。

## どんな画面サイズでも、レイアウトは自由に

2304×528 のバー型ディスプレイ向けに設計しています。それ以外の画面（16:9、4:3、縦型など）ではページがスナップグリッドに並び、メイン画面の **レイアウトスタジオ** で自由に組み替えられます。ウィジェット一覧からドラッグして追加、端を引いてサイズ変更、ドラッグで移動。プレビューは実寸で描いたパネルそのものです。800×480 の小型画面、1920×480 や 2560×720 のバー型、480×1920 の縦長バーまで、画面いっぱいに表示します。

ウィジェットは 13 種類：使用量カード、リセットまでの時間、支出合計、支出の内訳、ジャケット、再生操作、歌詞とスペクトラム、今日の概要、時計、天気、カレンダー、Mac の状態（CPU、メモリ、ネットワーク、ディスク、バッテリー）、集中タイマー。

<p align="center"><img src="docs/screenshots/widgets.png" width="100%" alt="集中タイマー、Mac の状態、天気、リセットまでの時間、カレンダーで組んだページ"></p>

<p align="center"><img src="docs/screenshots/studio.png" width="80%" alt="設定のレイアウトスタジオ：使用量ページのライブプレビューとサムネイル付きのウィジェット一覧"></p>
<p align="center"><img src="docs/screenshots/grid.png" width="60%" alt="16:9 画面に並べた使用量ページ（ピンクテーマ）"></p>

## 仕組み

<p align="center">
  <img src="./assets/readme/workflow.svg" width="100%" alt="3 つのローカルソースが 3 ページに対応：macOS の再生中情報 → 音楽、claude・codex・agy CLI と任意の使用量 API → 使用量、ローカルのセッション記録を models.dev の料金で換算 → 支出">
</p>

## インストール

**[最新版をダウンロード](https://github.com/Rurutia-Artemis/Reverie/releases/latest)**（`Reverie-*.dmg`、macOS 14 以降、Apple シリコン / Intel 両対応）。開いて Reverie を「アプリケーション」にドラッグすれば使えます。Apple の公証済みなので、警告なしで起動します。

初回起動時にサブディスプレイを検出してレイアウトスタジオを開きます。プリセットを選べば準備完了です。サブディスプレイがまだなくても、仮想の画面で確認できます。ログイン時の自動起動は 設定 → Display & System でオンにします。使用量 / 支出ページには、ログイン済みの [Claude Code](https://claude.com/claude-code)、[Codex CLI](https://github.com/openai/codex)、Antigravity（`agy`）のいずれかが必要です（音楽ページだけなら不要）。スペクトラムは macOS 14.2 以降で動きます。

### ソースからビルド

Xcode Command Line Tools（macOS 14.2 以降の SDK）が必要です。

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

初回起動時に、メイン以外の最も小さい**外部**ディスプレイ（ノート Mac の内蔵画面は除外）を選んで記憶します。変更は 設定 → Display & System から。新規インストールではポインタロックと `⌥↑ / ⌥↓` グローバルショートカットは既定でオフです。

このページでは macOS 版を紹介します。[Windows 移植版](./windows/)のプレビューとビルド手順は中国語でご覧いただけます。同じ非商用ライセンスが適用されます。

**ディスプレイ要件**：macOS が標準の拡張ディスプレイとして認識できる画面（HDMI / USB-C 接続のサブ画面、バー型ディスプレイ、Sidecar iPad など）が必要です。専用ドライバが必要な一部 USB 画面ではそのまま使えない場合があります。

### アンインストール

DMG から入れた場合：設定 → Display & System で自動起動をオフにし、Reverie を終了して「アプリケーション」からゴミ箱へ移します。ソースから入れた場合：

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# 任意：キャッシュ・ログ・設定も削除する場合
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

> [!TIP]
> ウィジェットや色を変えたい、新しいデータソースを足したい——そんなときは AI コーディングエージェントに任せられます。**[AI エージェントで Reverie をカスタマイズする](docs/customize-with-ai.ja.md)** を参照してください。

## Android LAN クライアント（実験的）

リポジトリには実験的なネイティブ Android クライアント（`android/`、Kotlin + Jetpack Compose）と macOS 側の LAN WebSocket サーバ（`app/Sources/Remote/`）を残しています。仕様は [docs/android/README.md](docs/android/README.md) と [docs/android/protocol.md](docs/android/protocol.md) を参照してください。実機検証は未実施で macOS 側の設定 UI では現在無効化していますが、興味のある方が引き継いで開発できるよう公開しています。

## 求められる許可

- **アクセシビリティ** — サブディスプレイに来た他のウィンドウをメイン側へ戻すため、および（オンにした場合）ポインタの侵入を防ぐため。
- **システムオーディオの録音** — 明示的にリアルタイムスペクトラムへ切り替えた場合のみ。再生中の音楽アプリ（NetEase / Apple Music）の音だけを聞き、録音も保存もしません。歌詞表示中は要求しません。
- **ログイン項目** — 自動起動を有効にした場合のみ。

## プライバシー

すべてローカルで動きます。

- 再生中の情報は macOS の MediaRemote から、[mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) 経由で取得します。
- 歌詞と高解像度ジャケットは「曲名 + アーティスト」で NetEase の公開 API から取得します。
- 天気は [Open-Meteo](https://open-meteo.com)（CC BY 4.0）から取得し、送るのは都市の座標（小数 2 桁）だけです。都市の検索では入力した名前を Open-Meteo と Apple の地名検索に送ります。位置情報は使いません。都市を選ばなければ通信しません。
- 1 日 1 回、GitHub に新しいバージョンがあるか確認します。通知するだけで自動ダウンロードはしません。設定 → Display & System でオフにできます。
- 使用量は `claude -p`（制御リクエスト `get_usage`。プロンプトは送らず、クォータも消費しません）、`codex app-server`（`account/rateLimits/read`）、`agy usage --json` を起動して読みます。Reverie はそれらのトークンを使いも保存もしません。Claude のプラン倍率を得るため、Claude Code がキーチェーンに保存している項目を `/usr/bin/security` で読み、プラン欄だけを取り出します。項目内のトークンは使わず、キャッシュもログ出力もしません。プランバッジは 設定 → Accounts で手動でも選べます。
- 任意の使用量 API は、入力したキーで各社の API を呼びます。キーは macOS のキーチェーンにだけ保存し、設定・レイアウト・ログには残しません。
- 支出は `~/.claude/projects/**/*.jsonl`、`~/.codex/sessions/**/*.jsonl`、`~/.codex/archived_sessions/**/*.jsonl`、Antigravity のローカルセッション DB（読み取りのみ）から計算し、料金は [models.dev](https://models.dev) を使います。差分キャッシュは `~/Library/Application Support/Reverie/` にあります。
- **設定 → Usage & Spend → Spend accounts** では初期状態ですべてのアカウントを合算します。サービスごとに絞り込み、ローカルの別名や専用設定フォルダを指定できます。Orca のローカル Antigravity セッション DB も対象とし、セッションとターンの情報から判別できる場合は匿名のアカウント別に集計します。帰属不明分は合計に含め、価格不明のリクエストは件数のみ表示します。契約の利用枠は合算しません。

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
- 天気データ：[Open-Meteo](https://open-meteo.com)（CC BY 4.0）
- フォント：阿里妈妈方圆体（Alimama FangYuanTi VF）© Taobao (China) Software Co., Ltd.、無償商用ライセンスに基づき同梱。日本語の仮名は M PLUS Rounded 1c（SIL Open Font License）

Anthropic、OpenAI、Google、NetEase および上記の各サービスとは関係ありません。各名称はそれぞれの所有者の商標です。

## ライセンス（ソース公開・非商用）

[PolyForm Noncommercial 1.0.0](./LICENSE) © 2026 [Rurutia-Artemis](https://github.com/Rurutia-Artemis)（ソース公開ライセンス、OSI 定義のオープンソースではありません）

- **商用利用は禁止です。** 非商用であれば、無料で使用・改変・共有できます。
- **作者表示を必ず残してください。** 元のままでも改変版でも、共有するときは `LICENSE` の `Required Notice` の行（作者とプロジェクトのリンク）とライセンス条文を含めてください。
