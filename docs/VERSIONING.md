# 版本管理

AvaPDF 使用 **MinVer 8.0.0**，以 Git 标签作为正式版本的唯一来源，不在项目文件中重复维护产品版本号。

## 规则

- 正式版本使用带注释标签：`v0.1.0`、`v0.2.0`。
- 预发布版本使用：`v0.2.0-alpha.1`、`v0.2.0-beta.1`、`v0.2.0-rc.1`。
- 标签之后的未发布提交由 MinVer 自动增加修订号、预发布标识和提交高度。
- MinVer 将版本写入程序集、文件信息和包版本，不需要手动修改 `Version`。
- CI 使用 `fetch-depth: 0` 获取完整历史与标签。

## 版本展示与发布产物

- 设置页的「关于」区块提供「关于 AvaPDF」按钮，打开关于窗口。
- 关于窗口读取 `AssemblyInformationalVersionAttribute`，显示语义化版本和短提交哈希。
- `eng/publish-desktop.ps1` 从发布 EXE 的 `ProductVersion` 读取同一版本。
- ZIP 命名为 `AvaPDF-<version>-win-x64-aot.zip`，CoreCLR 回退包使用 `coreclr` 后缀。
- 发布指标 JSON/Markdown 同时记录版本、提交哈希、文件版本、体积和启动耗时。
- CI 上传带版本号的 ZIP，并通过通配符匹配，不另行拼接版本。

## 发布新版本

```bash
dotnet test AvaPDF.slnx -c Release --nologo
powershell -File eng/publish-desktop.ps1 -RequireAot   # 连发布产物一起验证，含 CLI 自检与 --self-test
git status --short --branch
git tag -a v0.1.0 -m "AvaPDF 0.1.0"
```

只跑单测是不够的：它们跑在 CoreCLR 上，看不见 Native AOT 下的反射禁用、裁剪和原生互操作问题。发布产物自检的口径见 [PUBLISHING.md](PUBLISHING.md)。

将标签和提交推送到同一远程仓库后，GitHub Actions 会按该提交和标签计算相同版本。创建标签前，应先完成测试、文档和提交；不要在标签之后继续追加本应属于该版本的改动。

推送 `v*` 标签还会触发 `.github/workflows/create-release.yml`，自动创建对应的 GitHub Release，并附上 `CHANGELOG.md` 中当前版本的章节；含 `-` 的预发布标签会标记为 prerelease。若 Release 已存在，工作流会用 `CHANGELOG.md` 重新覆盖标题与描述，随后照常派发 Windows 打包任务（上传带 `--clobber`，重复运行不会留下重复资产）。修正日志后重跑同一标签可以刷新页面，代价是重打一次包。

章节写作约定：

- 标题下一行直接写本次变更，不要写“包含上一版本的全部功能”这类指向旧版的句子。那段文字会被原样拷到 Release 页面，而页面上并没有上一版本的锚点，链接是断的，信息也是冗余的。
- 只想说明“本版相比上一版没有功能变化”时，直接写一句事实，例如“仅修复依赖问题，界面与行为无变化。”
- 只有工作流、文档这类不需要单独发版的改动，先记在 `## [Unreleased]` 下，不占版本号；下一次有代码变动时把内容并入新版本章节。`create-release.yml` 只匹配 `## [x.y.z]`，不会把 `Unreleased` 当成版本次标题。

Release 创建后，编排工作流会显式调用 Windows 发布工作流，继续构建并上传：

- Windows 单安装包（Velopack，内置右键菜单与 OCR 组件）、Velopack 更新包和 Native AOT 绿色版 ZIP；
- 可选 OCR 组件压缩包；
- 启动耗时、体积等发布指标。

Linux DEB 和 AppImage 自 0.4.2 起不再自动构建（Linux 方向转为 Web 宿主），需要时手动运行 `linux-packages.yml` 并传入标签。

手动创建 Release 或从 Actions 页面运行 `Create GitHub Release` 也可以达到相同效果。
