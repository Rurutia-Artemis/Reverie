# 本地发行与回退

用户只需保留一个 `Reverie-版本-win-x64.exe`。它不联网，不需要管理员权限，也不会自动启动 Reverie。请先安装 Windows 10 版本 2004 或更新系统，并准备 [.NET 9 桌面运行时 x64](https://dotnet.microsoft.com/download/dotnet/9.0)。安装器由本机 .NET Framework 编译，能在安装正式程序前检查运行环境。

## 给使用者

1. 保存设置，从托盘退出 Reverie 并关闭模拟器。双击安装器，确认版本与安装位置，点「安装」。
2. 在 Windows 开始菜单搜索 **Reverie Simulator** 试用示例副屏。需要真实预览时点 **跟随本机**，可读取已保存设置并实际控制播放器。搜索 **Reverie** 可打开正式程序。常规入口和以前的便携版共用当前用户的设置，同一时间只运行一个常规实例。
3. 更新时双击新安装器，点「安装此版本」。安装器只保留上一版，重复安装完全相同的版本会保留已有回退点。
4. 要退回上一版，打开安装器点「回退」，再点一次可以切回。回退只换程序文件，设置格式是否向后兼容需要随版本检查。
5. 需要删除程序时，在安装器中点「卸载」并确认。它会移除受管的两个版本、指向安装目录的开始菜单入口及本程序设置的同路径登录启动项。保留 `%LOCALAPPDATA%\ReverieWin` 中的设置、缓存和凭据，也保留此前单独使用的便携版。要移除账号密钥时，先在「账号与接口」中清除。

程序目录在 `%LOCALAPPDATA%\Programs\Reverie for Windows\Current`。在安装目录额外放入的文件会随旧版目录移动，卸载或淘汰旧版后可在同级 `Retained-…` 中找回。如源文件或校验清单被修改，安装器会停止，保留原目录。开始菜单快捷方式受组织策略限制时，仍可从程序目录打开主程序。

## 给维护者

Windows 独立编号。在 [ReverieWin.csproj](../ReverieWin/ReverieWin.csproj) 更新 `Version`，再核对[移植对照](../docs/comparison.md)中的 Windows 版本。原作的 `app/VERSION` 只标识 Mac 对照基准。维护 Windows 时保留这个文件。

在仓库的 `windows` 目录用 PowerShell 运行以下命令。需要 .NET 9 SDK、已还原的依赖、Node.js 和 .NET Framework 4.x 编译器。

```powershell
node distribution/sync-design.mjs --check
node distribution/check-comparison.mjs
.\tests\Calibration\RunOffline.ps1
dotnet build ReverieWin --no-restore -c Release -p:DebugType=None -p:DebugSymbols=false -o _shots/director/release
.\distribution\Build.ps1 -ReleaseDir _shots/director/release -Test
.\distribution\SourceAudit.ps1
```

### 版本和发布

- 打包脚本从 Windows 项目取版本号，核对 EXE、DLL 和依赖清单。可选参数 `-Version` 只用于核对期望值。换版本后重新构建，保留已发布的同名文件和标签。
- 预览版使用 `X.Y.Z-preview.N` 并在发行页勾选预发布。用户可以手动下载。应用更新提醒和原仓库自动同步都会跳过预览版、草稿和缺少对应安装包的版本。
- 正式版使用 `X.Y.Z`。在 [Windows 发行页](https://github.com/DUOROUNAI/Reverie/releases) 选择已验收的 `windows-preview` 提交，创建 `windows-vX.Y.Z` 标签，附上 `Reverie-X.Y.Z-win-x64.exe` 和校验文件。首次正式版可与已发预览版的三段数字相同，之后递增。
- [原仓库同步任务](https://github.com/Rurutia-Artemis/Reverie/actions/workflows/windows-sync.yml) 在有新正式版时构建并校准。通过后仅同步该标签的 `windows/` 到原仓库 `windows` 分支。个人产品首页与安装包由 Windows 仓库维护。手动运行时默认只演练，若没有候选版本会使用固定的公开预览版。

### 安装包核对

- 产物在 `_shots/packages`，包含单文件安装器和独立 SHA-256 校验值。安装器未签名，校验值可核对传输完整性，不能代替发布者签名。安装前可用 `Get-FileHash -Algorithm SHA256` 比较。
- 使用 `Files.txt` 列出的程序依赖、说明及版权文件逐项打包。构建目录内其他内容一律不复制。程序会检查依赖清单、显眼的用户路径和部分凭据格式，拒绝夹带调试路径或校准程序。保留 `-p:DebugType=None`，只删除 PDB 文件仍可能在 DLL 中留下本机路径。
- 随包附上[原作非商业许可](../../LICENSE)及其 Required Notice、[历史 MIT 声明](../docs/attribution/Reverie-MIT.txt)、[NAudio](NAudio-MIT.txt)、[网易云进度适配参考实现](CloudMusicPlayer-MIT.txt)和 [Rounded M+ 1c](../../app/Resources/Fonts/M+Rounded1c-LICENSE.txt) 许可。使用原仓库的两份 Rounded M+ 字体。未随包分发方圆体、派生字形或生成工具。另见 [Microsoft SDK 许可入口](https://aka.ms/WinSDKLicenseURL)。发布前复核授权、签名和实屏显示。
- `-Test` 额外生成仅供演练的程序，在 `_shots/release-test` 的独立目录测试解包、逐文件校验、不同版本标记之间的升级/回退、中断恢复、异常清单与被篡改文件、卸载时保留额外文件。它不会启动正式程序、创建开始菜单项或写注册表。真实的旧版迁移、首次使用、快捷方式、卸载后登录及缺少运行时的提示仍需在干净 Windows 用户下实测。
- `SourceAudit.ps1` 检查当前 Git 跟踪文件和未忽略的新文件，可选 `-ReviewTerms` 传入需人工复核的称呼。它只显示路径、行号及类别，不输出命中原文。历史仅检查路径名。发源码前另建干净快照，排除本机目录、旧 Git 对象、单独的 `tools/MiniPanel` 和字体生成工具。人工核对截图、图标、示例数据、依赖授权及历史。脚本通过不代表已经全面脱敏。
