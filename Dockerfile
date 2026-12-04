# AvaPDF Web（Blazor Server）容器镜像。
# 构建：docker compose up --build（或 docker build -t avapdf-web .）
# 运行时用 -v 挂 /data，上传与结果都写在卷里。
#
# 说明：
# - 用 glibc 基础镜像：Paddle 的 linux-x64 原生库不支持 musl(alpine)。
# - Blazor Server / SignalR 不支持 Native AOT，所以这里保持 JIT；不要加 PublishAot。
# - OCR 组件在镜像里直接构建并拷进 /app/ocr/v1，容器开箱即可识别扫描件（镜像因此大约多 650 MB）。

# syntax=docker/dockerfile:1

# ---------- 1. 应用 ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0.403 AS build
WORKDIR /src

# 先只拷贝工程文件，让 restore 命中缓存；MinVer 在无 git 历史的构建里跳过。
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/AvaPDF.Domain/AvaPDF.Domain.csproj src/AvaPDF.Domain/
COPY src/AvaPDF.Application/AvaPDF.Application.csproj src/AvaPDF.Application/
COPY src/AvaPDF.Images.Skia/AvaPDF.Images.Skia.csproj src/AvaPDF.Images.Skia/
COPY src/AvaPDF.Pdf.OfficeIMO/AvaPDF.Pdf.OfficeIMO.csproj src/AvaPDF.Pdf.OfficeIMO/
COPY src/AvaPDF.Web/AvaPDF.Web.csproj src/AvaPDF.Web/
RUN dotnet restore src/AvaPDF.Web/AvaPDF.Web.csproj

COPY src/ src/
RUN dotnet publish src/AvaPDF.Web/AvaPDF.Web.csproj \
        -c Release \
        -o /out \
        -p:UseAppHost=false \
        -p:MinVerSkip=true

# ---------- 2. OCR 组件（原生库 + 模型） ----------
# 用同一个打包工具产出目录，容器里不需要 zip、也不需要启动时解包。
FROM mcr.microsoft.com/dotnet/sdk:10.0.403 AS ocr
WORKDIR /src
COPY global.json ./
COPY eng/ocr-component/ eng/ocr-component/
COPY src/AvaPDF.Domain/ src/AvaPDF.Domain/
COPY src/AvaPDF.Application/ src/AvaPDF.Application/
COPY src/AvaPDF.Ocr.PaddleSharp/ src/AvaPDF.Ocr.PaddleSharp/
RUN dotnet publish eng/ocr-component/OcrComponentPack.csproj -c Release -r linux-x64 -o /packer
RUN dotnet /packer/OcrComponentPack.dll /ocr-out linux-x64 --skip-archive

# ---------- 3. 运行 ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# 中文渲染/PDF 输出需要 CJK 字体，否则文字会变方框。
RUN apt-get update \
    && apt-get install -y --no-install-recommends fonts-noto-cjk libgomp1 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /out ./

# OCR 默认可用：组件目录随镜像一起进来。
COPY --from=ocr /ocr-out/component /app/ocr/v1

# LD_LIBRARY_PATH 提前指向原生库目录，dlopen 才能按名字找到 Paddle/OpenCV 的 .so。
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_EnableDiagnostics=0 \
    AvaPDF__RootDirectory=/data \
    AvaPDF__OcrRootDirectory=/app/ocr \
    LD_LIBRARY_PATH=/app/ocr/v1/native

RUN mkdir -p /data && chown -R $APP_UID:$APP_UID /data
USER $APP_UID

EXPOSE 8080
ENTRYPOINT ["dotnet", "AvaPDF.Web.dll"]
