# Windows 安装包与右键菜单

## 安装包

Windows 只发布一个安装包：基于 Velopack 的 `AvaPDF-win-Setup.exe`，内置右键菜单扩展和 OCR 组件。另发一个 Native AOT 绿色版 ZIP，解压即用、不自动更新。

安装包由已验证的 Native AOT 目录生成，不需要安装 .NET Runtime。

本机构建：

```powershell
powershell -File eng/publish-desktop.ps1 -RequireAot
powershell -File eng/build-ocr-component.ps1   # 可选 OCR 组件（约 120 MB）
powershell -File eng/build-velopack.ps1        # 单安装包，自动带上 shell/ 与 ocr/
```

产物：

```text
artifacts/velopack/AvaPDF-win-Setup.exe               安装包（单文件，内置右键菜单与 OCR）
artifacts/velopack/AvaPDF-<version>-full.nupkg        Velopack 更新包
artifacts/velopack/releases.win.json                  更新源
artifacts/publish/AvaPDF-<version>-win-x64-aot.zip    绿色版
```

安装包约 150 MB，按当前用户安装到 `%LOCALAPPDATA%\AvaPDF`，不需要管理员权限；提供开始菜单和桌面快捷方式。当前发布流程不保留上一版本的包，因此更新会下载完整包（约 150 MB）；以后需要时可加 Velopack delta 包减小更新体积。装完后：

- 自带 OCR 组件（`current\ocr\AvaPDF-ocr-win-x64-v1.zip`），首次使用扫描件识别时在本地解包安装到 `%LOCALAPPDATA%\AvaPDF\ocr`，全程不联网；
- 自带右键菜单扩展（`current\shell\AvaPDF.Shell.dll`），安装/更新钩子会把它同步到安装根目录的 `shell\` 并注册 COM；
- 后续版本通过 Velopack 一键更新，安装、更新、卸载都由同一个 `Update.exe` 管理。

绿色版 ZIP 不含 OCR 组件：首次识别扫描件时从 GitHub Releases 下载，或用「提取文本」里的「从文件安装…」导入 `AvaPDF-ocr-win-x64-v1.zip`。绿色版不支持应用内更新，更新时下载新的安装包或 ZIP。

安装后的目录结构：

```text
%LOCALAPPDATA%\AvaPDF\
  Update.exe
  AvaPDF.exe                 # Velopack 启动器，右键菜单指向它
  current\                   # 当前版本
    AvaPDF.Desktop.exe
    ocr\AvaPDF-ocr-win-x64-v1.zip
    shell\AvaPDF.Shell.dll
```

### 从旧版安装器迁移

0.5 及更早的 Windows 版本还发布过 Inno Setup 安装包（`*-win-x64-setup.exe` / `*-win-x64-full-setup.exe`）。这些版本没有 Velopack 布局，不能自动更新。升级到新版时：

1. 先卸载旧的 Inno 安装版（「设置 → 应用」里的 AvaPDF），避免旧卸载器清掉新版的右键菜单注册；
2. 下载并运行新的 `AvaPDF-win-Setup.exe`；
3. 之后所有版本都通过安装包自更新。已安装的 OCR 组件保存在 `%LOCALAPPDATA%\AvaPDF\ocr`，卸载旧版不会删除它。

0.5 及更早的应用没有这个判断，仍可能把 Velopack 的英文异常显示出来；遇到时直接用「查看更新」打开 Release 页下载安装包即可。新版应用检测到绿色版/非 Velopack 布局时会隐藏自更新按钮。

## 右键菜单

此功能仅属于传统安装包（Velopack）；MSIX／商店版不打包或注册该扩展，详见 [MSIX_PACKAGING.md](MSIX_PACKAGING.md)。

安装后为 PDF、支持的文档和图片注册一个动态 **AvaPDF 功能子菜单**：

- 单个 PDF：提取文本；
- 多个 PDF：合并 PDF，并进入界面确认顺序；
- 文档：转换或批量转换为 PDF；
- 单张图片：转换为 PDF；
- 多张图片：合并为 PDF，并进入界面确认顺序。

提取文本和转换会生成新文件，并在应用中显示进度、结果和警告；不会覆盖源文件。合并不自动执行。完整菜单矩阵和任务协议见 [SHELL_MENU.md](SHELL_MENU.md)。

主要注册位置：

```text
HKCU\Software\Classes\SystemFileAssociations\<支持的扩展名>\ShellEx\ContextMenuHandlers\AvaPDF
HKCU\Software\Classes\CLSID\{6F4A17D2-6A4B-4F1E-A6B3-0A9A0DFD0001}\InprocServer32
```

右键菜单由原生 C++ COM `IContextMenu + IShellExtInit` 处理器创建，模型与 7-Zip 一致，不依赖 `SubCommands`，也不需要安装 .NET Runtime。安装、更新和卸载钩子会维护稳定的 Shell DLL 路径和 `AppExecutable`；Shell DLL 内容变化或卸载时使用 Restart Manager 释放宿主进程，避免文件锁和 `.previous` 残留。

## 启动参数

```text
--file "<路径>"       载入文件，可重复使用
--file=<路径>
--tool optimize      打开指定工具
--tool=<工具标识>
```

支持 `--tool merge`、`watermark`、`encrypt`、`decrypt`、`word-to-pdf` 等稳定标识。普通启动参数不会自动执行任务。

Shell 快速任务使用 `--job "<任务文件>"`，任务文件中的 `autoRun` 决定是否直接执行；合并始终要求用户在界面确认。

## 安装验证

```powershell
powershell -File eng/test-velopack.ps1 -SetupPath <AvaPDF-win-Setup.exe 路径>
```

验证脚本会先确认机器上没有现有的默认安装，然后静默安装到独立测试目录，检查 `Update.exe`、`current\`、内置 OCR 组件与右键菜单扩展，验证卸载注册项、COM 注册、动态菜单场景、程序启动、右键提取文本及中文路径输出，最后静默卸载并检查清理结果。CI Release 工作流执行相同验证。

## Release 流程

`.github/workflows/release-installer.yml` 在 GitHub Release 发布后：

1. 检出对应标签及完整 Git 历史。
2. 运行单元测试和 Native AOT 发布验证。
3. 构建 OCR 组件。
4. 构建内置 OCR 的 Velopack 安装包。
5. 验证安装、右键菜单、启动和卸载。
6. 上传安装包、Velopack 更新包、`releases.win.json`、绿色版 ZIP、OCR 组件 ZIP 和指标文件到工作流产物及原 GitHub Release。

当前安装包**未进行代码签名**，Windows SmartScreen 可能提示未知发布者。正式发布建议配置受信任代码签名证书，并对 Setup 与 EXE 签名。
