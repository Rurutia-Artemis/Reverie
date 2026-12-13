# 任务书 T-A5：没接 5 寸副屏时 Mac 端照常运行、能安装（给 Codex）

先读：`CLAUDE.md`、`docs/模块地图.md`、`docs/android/方案.md`、`scripts/deploy.sh`、`scripts/check-window.swift`、`app/Sources/Screen/`、`app/Sources/App/AppDelegate.swift`、`app/Sources/Remote/`。

## 背景

主人以后用安卓手机（三星 S20）当桌面屏，5 寸副屏可能不接；但 5 寸副屏仍要完整支持（别的用户可能用）。现在的问题：

1. 找不到目标副屏时 Reverie 整个隐藏。推送服务本身是否还在跑要核实；要求是：只要「安卓副屏」开关开着，没副屏时推送照常（数据刷新、命令处理都照常）。
2. `scripts/deploy.sh` 的健康检查要求窗口在副屏上，副屏不在就判失败并回滚（今天实际发生：`Recovery failed at HEALTH_CHECK`，而且回滚后 launchd 代理没恢复）。

## 要做

1. 副屏缺失时：面板照旧隐藏（绝不退到主屏），其余照常；菜单栏提示文字区分「副屏未连接，安卓推送运行中 / 未开启」。副屏重新接上自动回到现在的行为。
2. `check-window.swift` / `deploy.sh` 健康检查：目标副屏存在时照旧检查窗口；目标副屏不存在时，改为检查进程在跑、由 launchd 管、（开关开着时）推送端口在监听，满足即通过，并在输出里写明「副屏未连接，按无副屏模式检查」。屏幕锁定 / 显示器睡眠时也按这条规则走，不再因此回滚。
3. 回滚路径修好：回滚后要恢复部署前的 launchd 加载 / 自启 / 运行状态（`scripts/test-deploy-plan.sh` 补用例覆盖「健康检查失败 → 回滚 → 代理恢复」）。
4. `bash app/build.sh`、`bash app/test.sh`、`bash scripts/test-deploy-plan.sh` 全部通过；fixture 截图和改动前逐字节一致。
5. 更新 `docs/模块地图.md`、`CHANGELOG.md`，报告写进 `docs/android/T-A5-report.md`。

## 不许做

不真的部署到 /Applications（部署由 Claude 做）；不提交 git；不改 `android/`、`AGENTS.md`、`CLAUDE.md`；不碰用户的 UserDefaults（测试用临时 suite）。

时间上限 2 小时；卡住超过 30 分钟就停，写清卡在哪。
