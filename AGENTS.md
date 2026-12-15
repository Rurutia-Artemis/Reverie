# Reverie

入口、接口、测试或规矩变更同提 docs/模块地图.md。
界面只取 docs/design.md。经典 2304×528 未改页冻结图逐像素比，其他比例磁吸，主屏工作台编辑，改页隔离，版式不含凭证。T.palette、T.Size、方圆体，假名 Rounded M+ 1c；Music/Usage/Spend 英文，界面默认中文，设置 L("中文","English")，不译歌名歌词日志。菜单栏统一图标列与方圆体并分三组（页面 / 主题与副屏 / 设置与退出）；右上移入显，无翻页点，全局快捷键只留可选 ⌥↑/⌥↓。
副屏先 UUID 后名称，首次取最小外接非主屏（跳过笔记本内置屏），缺失就隐藏，不回主屏、不抢焦点、不接 ⌘Q。驱逐只限相交超 8px 的 0–24 层非系统窗口，失败提示不藏面板；持锁才清旧 stream，SIGTERM 正常退。鼠标隔栏与全局快捷键按设置开关控制（老安装迁移保持开启，新装默认关闭），缺权限提示。音乐只取允许来源（新装默认网易云/Apple Music/Spotify/QQ 音乐），按来源和歌曲合并，禁读网易云本地库、读写收藏、申请 Apple Music 自动化；网易云搜索不盲取无匹配结果覆盖原封面。独立适配器锁版本，真实频谱仅在显式开启时听播放进程（歌词暂空绝不触发系统录音）。
三家用干净 CLI（仅透传代理白名单变量），不读令牌；联网凭证仅钥匙串，禁入日志设置版式。终端重登 claude auth login / codex login / agy，登录成功不等于额度，失败保留来源和旧值，Gemini 按组。消费库只读，按系统时区归日（缓存记录时区，离屏 fixture 锁定时区），未知价跳过，改价升 Pricing.version 重建缓存；先缓存再限时增量。JSONL 只走 Cost/JSONLReader.swift，块和文件局部 autoreleasepool，禁另写 read(upToCount:)。基准 >400 MB 失败，600 MB 告警，1.5 GB 受管重启。
bash scripts/setup.sh 固定适配器；bash app/build.sh；bash app/test.sh [remote]；bash scripts/test-deploy-plan.sh；bash scripts/cost-bench.sh <tsv>；bash scripts/compare-pages.sh <主干App>；swift scripts/check-window.swift --assert-healthy。固定图 REVERIE_FIXTURE=quota-design、实时图 REVERIE_PAGE=cost、安装和副屏分别核验。仅 Reverie Local 稳定签名，禁 ad-hoc 部署；bash scripts/deploy.sh app/Reverie.app 保留加载、自启和运行状态，仅获准首次开自启用 --enable-autostart。bash scripts/rollback.sh <备份App> 回退，不手改服务，防睡锁屏。实装、弹窗、权限先确认。
