# 部署到懒猫微服（LPK / Docker）

记录日期：2026-12-04。目标：把 `AvaPDF.Web`（Blazor Server）部署到懒猫微服。本文只记录**从官方开发者手册核对过的结论**，未验证的地方单独列在「待实测」里。

## 一、先明确：微服上的「Docker」是 LPK，不是裸 docker-compose

官方手册里写得很清楚：

- 微服上跑的是 **LPK（lzcapp）应用包**：一个（或多个）容器 + `lzc-manifest.yml` 描述运行结构，由系统负责安装、鉴权、域名、健康检测、数据持久化。
- 想按传统 NAS 方式用 Docker / docker-compose，官方指引是用 **LightOS** 或 KVM（适合自用/调试，不适合分发给普通用户）。
- 结论：**发布形态做 LPK**；同时保留一份 `docker-compose.yml` 用于本机开发与自托管，两者共用同一个镜像。

LPK 的关键能力（都在 manifest 里声明）：

| 需求 | 对应字段 |
| --- | --- |
| 应用容器镜像 | `application.image`（支持 `embed:<alias>`，由 `lzc-build.yml.images` 从 `images/Dockerfile` 构建） |
| 入站域名 | `application.subdomain` |
| HTTP 路由 | `application.routes` / `upstreams`（可设 `fix_websocket_header`、`trim_url_suffix` 等） |
| 持久化数据 | 容器内写 `/lzcapp/var`、`/lzcapp/cache` 自动保留；映射其他路径用 `services.<name>.binds`（只接受 `/lzcapp/...`） |
| 资源上限 | `services.<name>.cpus`、`mem_limit`、`shm_size` |
| 健康检测 | `application.health_check`（默认由系统注入，**不要随便替换**） |
| 登录用户身份 | 入站请求自动带 `X-HC-User-ID`（未登录会被清空并跳登录页） |
| 用户组 | `X-HC-User-Groups`（lzcos 1.6.3+，JSON 数组，组名 Base64） |
| 设备标识 | `X-HC-Device-ID`、`X-HC-Device-Version` |
| 免登 / 静默登录 | `application.oidc_redirect_path` + OIDC，或系统注入的免密登录 |
| 多入口 | `application.entries` |
| GPU | `application.gpu_accel`（挂 `/dev/dri`，只有 Intel 核显可用；**对 Paddle OCR 没用**，那是 CUDA 的语义） |

### 对我们最重要的一条：身份不用自己写

`lzc-ingress` 在转发前会写入 `X-HC-User-ID`，且**鉴权失败时会清空这些头**，所以后端可以「直接信任」它。这正好替我们解决 Web 上最麻烦的一件事：

- 任务、临时文件、下载令牌都以 `X-HC-User-ID` 为 owner；
- 不需要自己做登录页、注册、密码、Session；
- 我在 `docs/WEB_HOST_RESEARCH.md` 里设计的 `OwnerUserId` 字段可以直接来自这个头。

注意：`X-HC-User-Ticket` 官方标注「未来会改成需显式权限申请」，不要依赖它。

## 二、镜像设计

Blazor Server 是 JIT 运行（SignalR/Blazor 不支持 Native AOT），所以用运行时镜像 + 自包含/框架依赖都可：

```dockerfile
# images/Dockerfile（LPK 的 images 目录）
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/AvaPDF.Web/AvaPDF.Web.csproj -c Release -o /out \
    -p:PublishTrimmed=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# OfficeIMO 输出/渲染中文需要字体；OCR 原生库依赖 libgomp/libstdc++
RUN apt-get update \
 && apt-get install -y --no-install-recommends fonts-noto-cjk libgomp1 \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
ENTRYPOINT ["dotnet", "AvaPDF.Web.dll"]
```

要点：

- **不要用 alpine**：Paddle 的 linux-x64 原生库是 glibc 构建（`runtime.linux-x64.mkl`），musl 下加载不了；Debian 基础镜像（.NET 10 默认）最稳。
- 镜像里**不放 OCR 组件**（解压约 340 MB），挂到 `/lzcapp/var/ocr`，升级应用不用重传 120 MB，也不会把镜像撑大。
- 字体是必须的：没有 CJK 字体，PDF 渲染与文本转换会出方框（桌面版为此嵌了 DroidSansFallback，服务器侧用 `fonts-noto-cjk` 更省事）。
- `DOTNET_EnableDiagnostics=0` 减少容器内的诊断端口与额外内存。

## 三、`lzc-manifest.yml` 草案

```yml
# package.yml（LPK v2 的静态元数据）
package: cloud.lazycat.app.avapdf
version: 0.1.0
name: AvaPDF
description: 本地 PDF 工具台（Web 版）
locales:
  zh-CN: { name: AvaPDF, description: 本地 PDF 工具台（Web 版） }
  en:    { name: AvaPDF, description: Local PDF toolbox (web) }
```

```yml
# lzc-manifest.yml
application:
  subdomain: avapdf
  image: embed:app
  environment:
    - ASPNETCORE_URLS=http://0.0.0.0:8080
    - Ocr__RootDirectory=/lzcapp/var/ocr
    - Jobs__RootDirectory=/lzcapp/var/jobs
  routes:
    - /=http://app.cloud.lazycat.app.avapdf.lzcapp:8080
  upstreams:
    # 显式声明，避免 WebSocket 头大小写被改写后握手失败
    - location: /
      backend: http://app.cloud.lazycat.app.avapdf.lzcapp:8080
      fix_websocket_header: true

services:
  app:
    cpus: 4
    mem_limit: 8G
    # 组件与任务目录都在 /lzcapp/var 下，重启与升级都保留
```

要点与保留意见：

- `services.app` 是内置的 app service（文档：`application.run_as` 只作用于它）。用 `cpus`/`mem_limit` 给 OCR 设上限，别让一个扫描件把微服整机拖死。
- `routes` 转发时会**去掉路径前缀**；微服用子域名给应用，路径是 `/`，所以不影响 Blazor 的 `_framework/blazor.server.js` 与 `_content/...` 静态资源。若要挂到子路径，需要 `UsePathBase` + `<base href>`，建议不要给自己找麻烦。
- `health_check` 用系统默认，不要覆盖（会丢依赖检测）。不过 Blazor 页面在未登录时会被 ingress 跳转到登录页，健康检测是否因此判失败需要实测。
- 数据都在 `/lzcapp/var` 下，**不需要写 binds**；`binds` 只用于把 `/lzcapp/var/xxx` 映射到容器里别的路径。

## 四、OCR 组件怎么进微服

三条路，按推荐顺序：

1. **首启时由应用自动放置**（推荐）：镜像里带 `eng/build-ocr-component.ps1 -Runtime linux-x64` 产出的组件包（或下载后放入 `/lzcapp/var/ocr`），由 `IPdfOcrComponentInstaller` 在服务器本地校验安装。微服是内网设备，走 GitHub 下载不可靠，所以**随镜像带一份**更省事；代价是镜像 +120 MB。
2. 组件挂到 `/lzcapp/var/ocr/v1`（运维手动拷入）。适合不想让镜像变大、或想单独升级组件的场景。
3. 给应用加一个「上传组件包」的维护页（复用现有「从文件安装」代码）。适合远程维护。

无论哪条路，`PdfOcrOptions.DownloadUrl` 都应留空——服务器上不需要也不应该去 GitHub 拉。

## 五、开发与发布流程（lzc-cli）

```bash
lzc-cli box default          # 指向目标微服
lzc-cli project create avapdf -t <模板>
lzc-cli project deploy       # 构建镜像、部署、打印 Target URL
lzc-cli project info         # 看是否 running / 版本
lzc-cli project log -f       # 看日志
lzc-cli project release -o AvaPDF.lpk   # 产出可分发/上架的包
lzc-cli lpk install AvaPDF.lpk
```

- `lzc-build.yml` 里 `images.app` 指向 `images/Dockerfile`，`upstream-match: registry.lazycat.cloud`。
- manifest 里用 `embed:app` 引用构建出的镜像，`lzc-cli project deploy` 负责把镜像同步过去。

## 六、待实测（不要跳过）

| 项目 | 为什么要验 | 怎么验 |
| --- | --- | --- |
| 上传体积上限 | 文档没有写 ingress 的 body 上限；Kestrel 默认只有 30 MB | 从手机/浏览器上传 100 MB、300 MB PDF，看是否 413 |
| WebSocket 稳定性 | Blazor Server 全靠它；`fix_websocket_header` 只是头修正 | 打开页面后挂 10 分钟、切后台、断网重连，看电路是否恢复 |
| 健康检测与登录跳转 | 未登录访问 `/` 是 302，可能被判 unhealthy | 看「应用状态」是否长期 healthy |
| CPU 架构 | 文档与示例都是 amd64（jellyfin 用 `-amd64` 标签），未见 arm64 说明 | `lzc-cli project info` / 设备上 `uname -m` 确认 |
| OCR 峰值内存与 `mem_limit` 的关系 | 单页 0.7–1.4 GB；`mem_limit` 太小会被 OOM kill | 设 4G/8G 各跑一次 5 页扫描件，看容器是否被杀 |
| 反代对下载的影响 | 大文件下载是否被缓冲/超时 | 下载 100 MB 结果文件，测速与稳定性 |
| 多实例 | 若开 `multi_instance`，Blazor 电路与任务亲和怎么处理 | 先不开，单实例运行 |

以上前 4 条建议在「Hello World 骨架」阶段顺手验掉，别等到功能做完才发现上传被卡在 30 MB。
