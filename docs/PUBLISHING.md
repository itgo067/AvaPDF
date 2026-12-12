# 桌面发布策略

AvaPDF 采用 **Native AOT 优先、自包含 CoreCLR 兜底** 的 Windows 发布策略。日常开发、普通构建和普通 `dotnet publish` 不强制启用 AOT。

## 一键发布

```powershell
powershell -File eng/publish-desktop.ps1
```

脚本执行以下步骤：

1. 通过 `vswhere` 检测 Visual Studio C++ x64 工具链。
2. 以 Native AOT 发布桌面程序（工具链缺失时改为自包含 CoreCLR 发布）。
3. 三次启动桌面程序并测量主窗口创建耗时，统计 EXE、完整目录和 ZIP 体积，生成 JSON、Markdown 和不含 PDB 的 ZIP 包。
4. 用刚发布的桌面程序做 CLI 自检（`eng/test-desktop-cli.ps1`）：29 个工具入口逐个拉起窗口，用 `--auto` 真跑一遍「提取文本」和「TXT 转 PDF」，再用 `--self-test` 在进程内跑 11 项操作（压缩、转图片、裁剪、涂黑、水印、书签、提取文本、加解密、签名、验签）。
5. 任一环节失败即返回非零退出码；`-SkipCliCheck` 可以只发布不验证。

> 自检刻意跑在发布出来的程序上，而不是单独的测试工程：用户拿到的是这个二进制，
> 0.3.0/0.3.1 的 Native AOT 崩溃正是因为以前只测了一个独立的冒烟工程而漏掉的。

输出目录：

```text
artifacts/publish/win-x64-aot/       Native AOT 桌面程序
artifacts/publish/win-x64-coreclr/   自包含 CoreCLR 桌面程序
artifacts/publish/AvaPDF-win-x64-aot.zip
artifacts/metrics/win-x64-aot.json   完整机器可读指标
artifacts/metrics/win-x64-aot.md     可读指标摘要
```

启动耗时采用“进程启动到 `MainWindowHandle` 非零”的统一口径，连续测量三次。ZIP 不包含 PDB 调试符号。历史数据和本机基线见 [BENCHMARKS.md](BENCHMARKS.md)。

## CI 验证

工作流 `.github/workflows/desktop-aot.yml` 在 `main` 推送、相关 Pull Request 和手动触发时运行于 `windows-latest`。每次都会发布 Native AOT 桌面程序，然后执行三件事：三次窗口启动计时、29 个工具入口拉起、内建自检 11 项操作加两条端到端（提取文本、TXT 转 PDF）。工具链缺失、AOT 编译失败、任何一次窗口启动超时、自检失败或产物缺失都会使工作流失败，不会静默回退。

全部检查都跑在刚发布的那个可执行文件上，耗时约一分钟，不再额外编译独立的测试工程。

每次成功运行会将指标写入 Job Summary，并上传 ZIP、JSON 和 Markdown 指标，产物保留 14 天。

## CI 耗时优化

- `desktop-aot.yml` 只负责 `main` 和 Pull Request 的日常 AOT 验证，不再对 `v*` 标签重复发布；Release 的 Windows AOT 由 `release-installer.yml` 统一构建。
- 三个构建工作流使用 `setup-dotnet` 的 NuGet 缓存，依赖版本文件作为缓存键。
- Linux 的 AppImageTool 使用 Actions Cache，同时保留 SHA-256 校验。
- 同一工作流、同一分支出现新提交时自动取消过期运行，减少重复 AOT 编译。
- CI 使用 `-DisableNativeDebugSymbols`，避免为发布包不需要的原生 PDB 生成和写入调试信息；本地需要原生调试时不加此参数。

本机诊断构建中，关闭原生符号将总发布时间从约 503 秒降至 414 秒，其中 ILC 编译从约 462 秒降至 394 秒。实际 CI 收益取决于 runner 和缓存。

这些优化不减少单元测试、AOT 冒烟、GUI 启动、安装或卸载验证。

## Velopack 安装包

`eng/build-velopack.ps1` 把 Native AOT 目录、右键菜单扩展和 OCR 组件拼成一个 Velopack 安装包，同时生成更新包和 `releases.win.json`。Release 工作流将安装包、更新包、绿色版 AOT ZIP、OCR 组件 ZIP（Web/Linux 和手动导入用）和发布指标一并上传，供应用内一键更新使用。首次通过 `AvaPDF-win-Setup.exe` 安装后即可使用后续更新。Linux 的 DEB/AppImage 需要时手动运行 `linux-packages.yml`，不再随 Windows 发布自动上传。

## 自动创建 GitHub Release

`.github/workflows/create-release.yml` 在推送 `v*` 标签或手动输入版本标签时运行：

1. 校验标签格式；
2. 从 `CHANGELOG.md` 提取当前版本章节作为发布说明，并使用 `GITHUB_TOKEN` 创建 Release；
3. 预发布标签自动设置 prerelease；
4. 已存在的 Release 会用 `CHANGELOG.md` 覆盖标题与描述；随后的打包任务照常运行，资产上传带 `--clobber`，可以安全重跑。

Release 创建后，编排工作流显式调用 `release-installer.yml`，传入版本标签并完成构建、安装验证和产物上传。使用 `GITHUB_TOKEN` 创建 Release 不会自行触发其他工作流，因此不能仅依赖 `release: published`。自动发布不需要手动在 GitHub 页面先建 Release。

Linux 桌面包（DEB/AppImage）从 0.4.2 起**不再随发布自动构建**：Linux 方向转为 Web 宿主。需要旧版 Linux 包时手动运行 `linux-packages.yml` 并传入 `release_tag`，它会照旧把产物附到该版本。

## 强制要求 AOT

CI 或发布环境不允许回退时：

```powershell
powershell -File eng/publish-desktop.ps1 -RequireAot
```

此模式在缺少工具链或任何 AOT 验证失败时返回失败，不生成 CoreCLR 替代包。

## 环境要求

- .NET 10 SDK
- Windows PowerShell 5.1+ 或 PowerShell 7+
- Windows x64
- Visual Studio 2022 或兼容版本
- “使用 C++ 的桌面开发”工作负载及 MSVC x64 工具链

脚本通过 `vcvars64.bat` 建立原生链接环境，并设置 `IlcUseEnvironmentalTools=true`，避免依赖终端预先配置 MSVC PATH。

Ursa 2.3.0 的主题反射绑定和 `EnumSelector` 会产生已知的 `IL2026`、`IL3050`、`IL2075` 警告。AOT 发布仅将这三类警告设为不作为错误，并通过 `TrimmerSingleWarn=false` 保留完整警告明细；其他裁剪或 AOT 警告仍会阻断发布。

## 当前边界

Native AOT 不等于单一 EXE。Avalonia 的 Skia、HarfBuzz 和 OpenGL ES 原生库仍需随程序发布。AOT 冒烟测试通过 23 个场景覆盖当前 20 个工具，但新加入 OCR、更多 Office 格式、PDF/A、签名或第三方 Provider 时，必须扩展验证。普通 CoreCLR 单元测试仍是功能正确性的主要测试入口。
