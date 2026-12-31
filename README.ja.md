<p align="center"><img src="./app/Resources/Reverie.iconset/icon_256x256.png" width="96" alt="Reverie"></p>

<h1 align="center">Reverie</h1>

<p align="center"><strong>歌詞も、AI の利用枠も、費用の目安もサブ画面に。</strong></p>

<p align="center"><a href="./README.md">English</a> · <a href="./README.zh-CN.md">中文</a> · <b>日本語</b></p>

<p align="center"><strong><a href="https://github.com/Rurutia-Artemis/Reverie/releases/tag/v0.3.0">Mac 版 DMG</a> · <a href="https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1">Windows x64 版</a></strong></p>

<p align="center">macOS 14 以降 · ユニバーサル DMG<br>Windows 10 バージョン 2004 以降 · x64 · インストーラーは未署名</p>

<p align="center">Mac 版はこのリポジトリで開発しています。Windows 版の開発： <a href="https://github.com/DUOROUNAI/Reverie">@DUOROUNAI</a></p>

コードを書いている途中で、今の曲名が気になる。Claude の利用枠はあと何分で戻るのか、確認したい。そのたびにウィンドウを切り替えずに済むよう、**Reverie は気になる情報をサブ画面にまとめます。**

モニターの下に置いたバー型ディスプレイや、スピーカーの小さな画面、使っていないモバイルモニターに。サブ画面がなくてもレイアウトを試せます。

<p align="center"><img src="docs/screenshots/music.gif" width="100%" alt="Mac 版：空模様の時計、再生画面、曲の切り替え"></p>

## 曲が変わると、画面の色も変わる

Mac で NetEase Cloud Music、Apple Music、Spotify、QQ Music に対応しています。再生していないときは、時刻に応じて空模様が変わる全画面時計を表示します。再生の開始・停止で時計と再生画面が切り替わり、曲が変わるとジャケットがめくれ、色の波が曲名を通り過ぎます。歌に合わせて歌詞が一行ずつせり上がり、今の一行が大きく明るくなります。翻訳があれば原文と一緒に表示。プレイヤーを手前に出さずに一時停止や曲送りもできます。

音楽だけなら AI アカウントは不要です。macOS 14.2 以降では NetEase Cloud Music と Apple Music でリアルタイムのスペクトラム表示も選べます。

## 自分の机に合わせて並べる

<p align="center"><img src="docs/screenshots/widgets.png" width="100%" alt="集中タイマー、システム情報、天気、利用枠のリセット、月間カレンダー"></p>

**Mac 版 v0.2.0 では、ウィジェットが 5 種類増えました。** 利用枠のリセットまでの時間、システム情報、天気、月間カレンダー、集中タイマーです。再生ボタン、歌詞、AI の利用状況、料金換算などと合わせて **13 種類** から選べます。

左に集中タイマー、その隣に天気と次のリセット時刻を置いてみてください。メイン画面の **Layout Studio** でドラッグすると周りが場所を空け、手を離すとグリッドに収まります。新しいウィジェットは S・M・L のほか、端をドラッグしてサイズを調整できます。横長、16:9、4:3、縦置きなど、画面の比率ごとに配置を保存できます。

<details>
<summary>Layout Studio と 16:9 の配置例</summary>

<p align="center"><img src="docs/screenshots/studio.png" width="90%" alt="Layout Studio と 16:9 の配置例"></p>

<p align="center"><img src="docs/screenshots/grid.png" width="75%" alt="Layout Studio と 16:9 の配置例"></p>

</details>

## 残りの利用枠と、料金に換算した目安

<p align="center"><img src="docs/screenshots/quota.png" width="100%" alt="Usage：Claude、Codex、Antigravity の利用枠とリセット時刻"></p>

**Usage** では Claude Code、Codex、Antigravity の利用状況とリセット時刻を確認できます。消費ペースが速いときは注意を表示します。DeepSeek、Kimi、OpenRouter など、別途 21 の連携先に手持ちのキーを登録できます。

<p align="center"><img src="docs/screenshots/cost.png" width="100%" alt="Spend：サービス別、モデル別、日別の API 料金換算"></p>

**Spend** は、この Mac の直近 7 日間または今月の利用量を API 単価で換算します。モデル別、日別の内訳をリング、ランキング、推移で表示します。**実際の請求額ではありません。**

設定の **Usage & Spend → Spend accounts** で、サービスごとに合計とアカウント別の表示を切り替えられます。別名や専用の設定フォルダも指定できます。Orca の Antigravity セッションも対象です。アカウント不明分は合計に含め、単価不明のリクエストは件数のみを表示します。契約の利用枠は合算しません。

## Windows では、音楽の合間に壁紙と時計を

<a href="https://github.com/DUOROUNAI/Reverie"><img src="https://raw.githubusercontent.com/DUOROUNAI/Reverie/33a7014955fde10dccbf72e2ddaab07fd6c8e75b/windows/showcase/clock.png" width="100%" alt="Windows 版：夕焼けの壁紙と時計（DUOROUNAI 作）"></a>

[DUOROUNAI](https://github.com/DUOROUNAI/Reverie) が別のリポジトリで開発・配布している Windows 版です。再生中は歌詞を表示し、停止後は壁紙と時計を切り替えたり、壁紙のままにしたりできます。今回の Mac 版のアニメーションは Windows 版には含まれません。Wallpaper Engine との連携、手前のアプリに合わせたページ切り替え、デスクトップマスコットを避ける時計にも対応しています。

Windows 版は Mac 版に対応する 13 種類と Windows 独自の 18 種類、計 **31 種類** のウィジェットを収録。Spend はローカルのトークン使用量を集計し、個別の台帳は別に表示します。上の画像は Windows 版の表示例です。[機能の比較](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/docs/comparison.md) · [Windows 版のビルド方法](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/README.md)

## インストール

**[Mac 版 v0.3.0](https://github.com/Rurutia-Artemis/Reverie/releases/tag/v0.3.0)** · macOS 14 以降。ユニバーサル DMG を開き、Reverie を「アプリケーション」にドラッグします。Apple シリコンと Intel の両方に対応していますが、Intel 実機では未検証です。

1. 初回起動時に Layout Studio でプリセットを選びます。サブ画面がなければ仮想画面で試せます。Music、Usage、Spend はメニューバーから切り替えます。
2. macOS でサブ画面を拡張ディスプレイに設定します。専用ドライバが必要な USB 接続の小型パネルは、ディスプレイとして認識されるか先に確認してください。
3. 設定の **Display & System** で表示先を選びます。他のウィンドウを動かしたくない場合は **Move stray windows off the display** をオフにします。ポインタの制限、ページ切り替えのショートカット（`⌥↑ / ⌥↓`）、ログイン時の起動は個別に設定できます。

表示言語は初期設定の中国語と英語から選べます。テーマはダーク、ライト、バター、ピンク、またはシステム設定に合わせられます。AI の利用枠を表示するには [Claude Code](https://claude.com/claude-code)、[Codex CLI](https://github.com/openai/codex)、Antigravity（`agy`）のうち使うものにログインしてください。

**[Windows x64 版 0.2.1](https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1)** · Windows 10 バージョン 2004 以降（Windows 11 を含む）。[.NET 9 デスクトップ ランタイム x64](https://dotnet.microsoft.com/download/dotnet/9.0) を入れ、リリースページから `.exe` を選びます。インストーラーは**未署名**です。同じページに SHA-256 が掲載されています。サブ画面がなくても Reverie Simulator のオフラインサンプルを試せます。

以下の権限、プライバシー、ビルド手順は **Mac 版** のものです。[Windows 版の使い方](https://github.com/DUOROUNAI/Reverie#第一次使用) · [変更履歴](CHANGELOG.md)

> [!TIP]
> ウィジェットや色を変えたい、新しいデータソースを足したい——そんなときは AI コーディングエージェントに任せられます。**[AI エージェントで Reverie をカスタマイズする](docs/customize-with-ai.ja.md)** を参照してください。

<details>
<summary><strong>Mac 版の権限とデータの取得先</strong></summary>

### 求められる許可

- **アクセシビリティ** — サブディスプレイに来た他のウィンドウをメイン側へ戻すため、および（オンにした場合）ポインタの侵入を防ぐため。
- **システムオーディオの録音** — 明示的にリアルタイムスペクトラムへ切り替えた場合のみ。再生中の音楽アプリ（NetEase / Apple Music）の音だけを聞き、録音も保存もしません。歌詞がないだけで録音の許可を求めることはありません。
- **ログイン項目** — 自動起動を有効にした場合のみ。システム設定で無効にするとメニューバーに通知が出ます。

### データの取得先と通信

- 再生中の情報は macOS の MediaRemote から、[mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) 経由で取得します。
- 歌詞と高解像度ジャケットは「曲名 + アーティスト」で NetEase の公開 API から取得します。
- 天気は [Open-Meteo](https://open-meteo.com)（CC BY 4.0）から取得し、送るのは都市の座標（小数 2 桁）だけです。都市の検索では入力した名前を Open-Meteo と Apple の地名検索に送ります。位置情報は使いません。都市を選ばなければ通信しません。
- 1 日 1 回、GitHub に新しいバージョンがあるか確認します。通知するだけで自動ダウンロードはしません。設定 → Display & System でオフにできます。
- 使用量は `claude -p`（制御リクエスト `get_usage`。プロンプトは送らず、クォータも消費しません）、`codex app-server`（`account/rateLimits/read`）、`agy usage --json` を起動して読みます。Reverie はそれらのトークンを使いも保存もしません。Claude のプラン倍率を得るため、Claude Code がキーチェーンに保存している項目を `/usr/bin/security` で読み、プラン欄だけを取り出します。項目内のトークンは使わず、キャッシュもログ出力もしません。プランバッジは 設定 → Accounts & APIs で手動でも選べます。
- 任意の使用量 API は、入力したキーで各社の API を呼びます。キーは macOS のキーチェーンにだけ保存し、設定・レイアウト・ログには残しません。
- 支出は `~/.claude/projects/**/*.jsonl`、`~/.codex/sessions/**/*.jsonl`、`~/.codex/archived_sessions/**/*.jsonl`、Antigravity のローカルセッション DB（読み取りのみ）から計算し、料金は [models.dev](https://models.dev) を使います。差分キャッシュは `~/Library/Application Support/Reverie/` にあります。
- **設定 → Usage & Spend → Spend accounts** では初期状態ですべてのアカウントを合算します。サービスごとに絞り込み、ローカルの別名や専用設定フォルダを指定できます。Orca のローカル Antigravity セッション DB も対象とし、セッションとターンの情報から判別できる場合は匿名のアカウント別に集計します。帰属不明分は合計に含め、価格不明のリクエストは件数のみ表示します。契約の利用枠は合算しません。

</details>

<details>
<summary><strong>Mac 版のビルド、テスト、アンインストール</strong></summary>

### ソースからビルド

Xcode Command Line Tools（macOS 14.2 以降の SDK）が必要です。

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # mediaremote-adapter を取得してビルド（コミット固定）
bash scripts/make-cert.sh    # 初回のみ：自己署名のコード署名証明書「Reverie Local」を作る
REVERIE_ALLOW_ADHOC=0 bash app/build.sh            # app/Reverie.app ができる
bash app/test.sh
codesign --verify --deep --strict app/Reverie.app
```

ソースから初めてインストールするときは上記の確認後に次のコマンドを実行します。自動起動が不要なら `--enable-autostart` を外してください。

```bash
bash scripts/install.sh app/Reverie.app --enable-autostart  # 初回インストール：/Applications に入れてログイン時に起動
```

以後の更新は、ビルドし直して `bash scripts/deploy.sh app/Reverie.app` を実行します。新しいビルドに入れ替えてパネルのウィンドウを確認し、問題があれば旧版に戻します。

証明書が要る理由：macOS はアクセシビリティの許可を署名 ID に紐づけます。署名 ID が安定していれば再ビルドしても許可が残りますが、証明書がなければ上記のビルドは停止します。

初回起動時に、メイン以外の最も小さい**外部**ディスプレイ（ノート Mac の内蔵画面は除外）を選んで記憶します。変更は 設定 → Display & System から。新規インストールではポインタロックと `⌥↑ / ⌥↓` グローバルショートカットは既定でオフです。

**ディスプレイ要件**：macOS が標準の拡張ディスプレイとして認識できる画面（HDMI / USB-C 接続のサブ画面、バー型ディスプレイ、Sidecar iPad など）が必要です。専用ドライバが必要な一部 USB 画面ではそのまま使えない場合があります。

AI エージェントへ：常設の作業フォルダでビルドし、テストに失敗がないことと署名を確認してください。インストールとログイン時の起動は事前に確認し、ログインと権限の許可は本人に任せてください。

### 開発

```bash
bash app/test.sh                                              # 単体テスト
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # 固定データで描画（バイト単位で再現可能）
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # 実データを任意サイズで描画
swift scripts/check-window.swift                              # いまサブディスプレイにあるウィンドウ
```

プロジェクトのルールは `AGENTS.md`、モジュールマップは `docs/模块地图.md`、デザイン仕様は `docs/design.md`（いずれも中国語。AI エージェントは問題なく読めます）。デザイントークンは `app/Sources/UI/Theme.swift`。

### アンインストール

DMG から入れた場合：設定 → Display & System で自動起動をオフにし、Reverie を終了して「アプリケーション」からゴミ箱へ移します。ソースから入れた場合：

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# 任意：キャッシュ・ログ・設定も削除する場合
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

</details>

<details>
<summary><strong>Android 連携（試験版）</strong></summary>

リポジトリには実験的なネイティブ Android クライアント（`android/`、Kotlin + Jetpack Compose）と macOS 側の LAN WebSocket サーバ（`app/Sources/Remote/`）を残しています。仕様は [docs/android/README.md](docs/android/README.md) と [docs/android/protocol.md](docs/android/protocol.md) を参照してください。Android 実機での検証は完了していません。Mac 側では既定でオフになっており、設定画面に有効化するスイッチはまだありません。

</details>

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
