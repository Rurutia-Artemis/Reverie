# Reverie · macOS 副屏

先读 `docs/模块地图.md`、`docs/design.md`；入口、接口、测试、规矩有变同提地图。经典 2304×528 的未改页冻结图逐像素比；其他比例磁吸网格，版式只在主屏工作台编辑，改一页不串页，版式代码不含凭证。颜色走 `T.palette`，字号走 `T.Size`，只用方圆体，日文假名用 Rounded M+ 1c；Music/Usage/Spend 标题英文，设置文字 `L("中文","English")`，不翻歌名/歌词/日志；右上控件移入才显，不设翻页点，快捷键只留 ⌥↑/⌥↓。

- 目标副屏先 UUID 后名称，首次取最小非主屏；找不到就隐藏，绝不回主屏；非激活面板不抢焦点，不给副屏 ⌘Q。驱逐器只挪与副屏相交超 8px 的 0–24 层非系统窗口；移不动只提示，不藏面板；单实例持锁才清旧 stream，SIGTERM 正常退。鼠标隔栏常开，无辅助功能权限告知。
- 音乐只取允许来源并按来源与歌曲归并；不读网易云本地库、不读写收藏、不申请 Apple Music 自动化；保留封面、歌词和播放控制。适配器独立仓并固定版本，stream 的完整/增量/null 及按键契约看地图。真频谱只听当前播放进程，录音授权先问。
- 本机三家只查干净环境 CLI，不读令牌；联网凭证只在钥匙串，不能混到设置、版式、日志；重新登录走终端 `claude auth login` / `codex login` / `agy`，退出码成功不等于可取额度。保留各来源状态/失败旧值、Gemini 额度只看对应组；消费数据库只读，未知价跳过，价格改时升 `Pricing.version` 重建缓存；先加载缓存、只扫规定时间的增量。JSONL 只走 `Cost/JSONLReader.swift`，每块/文件局部 autoreleasepool，不自写 `read(upToCount:)`；内存与全量预算看地图；基准超过 400 MB 判失败，600 MB 告警、1.5 GB 受管重启。
- 根目录：`bash scripts/setup.sh`（拉固定适配器）、`bash app/build.sh`、`bash app/test.sh`、`bash app/test.sh remote`、`bash scripts/test-deploy-plan.sh`、`bash scripts/cost-bench.sh <tsv>`、`bash scripts/compare-pages.sh <主干App>`（副屏页逐字节对照）。设计验收出固定数据图，例如 `REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT_SIZE=1280x720 REVERIE_PRESET=auto REVERIE_SNAPSHOT=<输出PNG> app/Reverie.app/Contents/MacOS/Reverie`；实时图 `REVERIE_PAGE=cost` 与固定图分报。窗口 `swift scripts/check-window.swift`，健康加 `--assert-healthy`；构建、安装版和副屏显示分开核实。
- 只用稳定 `Reverie Local` 专用钥匙串身份，ad-hoc 不部署，签名/重建见地图。普通更新用 `bash scripts/deploy.sh app/Reverie.app` 保留原加载/自启/运行状态，首次明确开自启才加 `--enable-autostart`；回退 `bash scripts/rollback.sh <备份App>`，勿手改服务代替部署脚本。睡眠锁屏会触发验证回滚，按地图的防睡步骤做；真实安装、弹窗和改权限先问用户。
