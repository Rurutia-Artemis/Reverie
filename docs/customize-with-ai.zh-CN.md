# 用 AI 助手改造 Reverie

<p><a href="./customize-with-ai.md">English</a> · <b>中文</b> · <a href="./customize-with-ai.ja.md">日本語</a></p>

Reverie 的仓库是照「让 AI 来改」整理的：项目规矩、模块地图、样式规范都写成了文件，AI 编程助手（Claude Code、Codex、Cursor 等）读完就知道该改哪个文件、怎么验。你不需要会 Swift，会说清楚想要什么就行。

## 1. 准备（只做一次）

1. 按 [README](../README.zh-CN.md#安装) 装好，确认 `bash app/build.sh` 能编过。
2. 在仓库根目录打开你的 AI 助手，例如 `cd Reverie && claude` 或 `codex`。
3. 助手会自动读到 `AGENTS.md`（Claude Code 经 `CLAUDE.md` 读到同一份）。用别的助手时，第一句先让它读这三份：`AGENTS.md`（规矩）、`docs/模块地图.md`（每块代码管什么、怎么测）、`docs/design.md`（颜色、字号、间距）。文件是中文的，助手都读得懂，你用什么语言跟它说都行。

## 2. 怎么提需求

说清三件事：**改什么**、**在哪一页 / 哪种屏**、**怎么算改好**。可以直接照抄改改：

- 「音乐页的歌词再大一号，当前句加粗。改完出带鱼屏和 16:9 两张图给我看。」
- 「新加一套薄荷绿主题，副屏和设置窗口一起改，浅色深色的文字对比度都要够。」
- 「我的副屏是 1920×480，把默认版式调成左边时钟、中间额度、右边消费。」
- 「接一个新的额度来源 XXX，接口文档在 <链接>；密钥存钥匙串，照现有的 DeepSeek 写法来。」
- 「额度页加一个积木，显示离 5 小时额度重置还剩多久。」

小窍门：大一点的改动先让它讲方案——「先说你打算改哪些文件、怎么验，等我说可以再动手」。

## 3. 让它自己验，别只听它说

每次改完，让它跑完下面这些再交给你：

- **编译和测试**：`bash app/build.sh`、`bash app/test.sh` 都要过。
- **出图看效果**：Reverie 能用固定的假数据离屏出图，不用真插副屏。例如
  `REVERIE_FIXTURE=quota-design REVERIE_THEME=pink REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie`
  场景名、主题、语言（`REVERIE_LANG=en`）、屏幕尺寸（`REVERIE_SNAPSHOT_SIZE=1280x720`）等开关都列在 `docs/design.md` 最后一节。
- **原样页不被带坏**：改了副屏画面又想确认别的页没变，先用改动前的代码编一份 App 放到别处，再跑 `bash scripts/compare-pages.sh <改动前的 Reverie.app>`，逐像素对比。

一句话版本：「改完跑 build 和 test，出改动前后的对比图给我看；有没过的就直说，别说做完了。」

## 4. 装到自己的 Mac 上

第一次装用 `bash scripts/install.sh app/Reverie.app --enable-autostart`（README 里那一步）。之后每次改完更新：

```bash
caffeinate -d -i bash scripts/deploy.sh app/Reverie.app
```

它会装新版、检查副屏上的窗口是否正常，不正常就自动退回旧版。部署时别让 Mac 睡眠或锁屏（上面的 `caffeinate` 就是防这个），不然检查失败也会退回。部署成功后旧版不留；想留后路，部署前自己复制一份 `/Applications/Reverie.app`，需要时 `bash scripts/rollback.sh <那份 App>`。

## 5. 提醒 AI 守住的几条规矩

这些 `AGENTS.md` 里都写了，助手一般会照做，提一句更稳：

- 密钥只存 macOS 钥匙串，不写进设置、版式文件或日志。
- Claude / Codex / Antigravity 的会话记录和数据库只读，不改。
- 颜色从 `T.palette`、字号从 `T.Size` 取，不在页面里写死数字。
- 设置窗口的文字写成 `L("中文", "English")`，两种语言一起加。
- 用 `Reverie Local` 证书签名再部署；临时签名的包装上去，每次都得重新授权「辅助功能」。

## 6. 改坏了怎么办

- **代码**：每个需求开一个分支（`git checkout -b 我的改动`）。不满意就先 `git stash -u` 把没提交的改动收起来（或者 `git commit` 存在分支上），再 `git checkout main` 回去；直接切分支会把没提交的改动一起带过去。
- **装上去的 App**：切回能用的提交，重新 `bash app/build.sh` 再部署；或者用你留的旧 App 执行 `bash scripts/rollback.sh`。
- **版式**：工作台右上角有撤销、重做和「恢复」。

## 7. 想贡献回来

欢迎提 PR。附上改动前后的截图和 `bash app/test.sh` 的结果就好。贡献的内容按同一份[许可证](../LICENSE)发布：禁止商用，保留作者署名。
