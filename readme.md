# 📺 TvFileExplorer — Android 电视文件管理器

[English](readme_en.md)

一个基于 **.NET for Android** 的原生电视文件管理器，专为 Android TV / 电视盒子设计，全面优化遥控器 D-pad 焦点导航体验。

## ✨ 功能特性

- 📁 **文件浏览与管理** — 浏览内部存储与外部 U 盘/SD 卡，支持复制、移动、删除、重命名、新建文件夹、多选批量操作与名称搜索
- ⊞ **网格 / 列表双视图** — 支持记忆视图模式、排序方式与隐藏文件偏好；列表视图展示文件大小、最后修改时间与创建时间
- 🌐 **网上邻居 (SMB & FTP)** — 支持 SMB1/2/3 与原生零依赖 FTP 协议；支持局域网扫描、连接成功自动记忆并固定到主界面左侧快捷导航，支持远程浏览、下载、上传、删除及下载安装 APK；下载同名文件前弹窗对比本地/远程文件大小与日期并确认是否覆盖
- 🖼️ **文件预览** — 支持本地图片、音频、视频、文本等常见格式预览及系统应用打开
- 📦 **APK 安装** — 支持解析本地 APK 信息并直接安装
- 🔄 **在线检查升级** — 主菜单与设置页均支持检查 GitHub Releases 最新版本，显示更新日志、校验 SHA-256 完整性，并一键下载到 `Download` 目录直接安装；设置页自动同步显示与发布 tag 一致的应用版本号
- 🎮 **TV 遥控器优化** — 自定义 D-pad 边界防越界导航，进入子目录自动聚焦首个文件/文件夹，避免焦点乱跳
- 🎨 **主题切换** — 支持浅色 / 深色 / 跟随系统主题即时热切换
- 🌍 **多语言支持** — 支持中英文切换，默认跟随系统语言，支持在设置页手动切换并持久化保存、即时热生效

## 🏗️ 技术架构

| 层级 | 技术 | 说明 |
|------|------|------|
| UI | Android XML Layouts + Activity + RecyclerView | 原生 TV 焦点管理、大屏横屏适配 |
| MVVM | CommunityToolkit.Mvvm | 源生成器，兼容 TrimMode=full |
| DI | Microsoft.Extensions.DependencyInjection | .NET 内置依赖注入容器 |
| SMB | SMBLibrary | 纯 C# SMB1/SMB2/SMB3 客户端 |
| FTP | 原生 TCP 实现 (`AndroidFtpService`) | 零第三方依赖，支持 UTF-8、EPSV/PASV、MLSD/LIST |

## 📦 构建要求

- .NET 10.0 SDK
- Android SDK (API 30+)
- Android workload: `dotnet workload install android`

## 🔧 本地构建

```bash
# 还原依赖
dotnet restore

# Debug 构建
dotnet build -c Debug -f net10.0-android

# Release 构建 APK
dotnet publish -c Release -f net10.0-android -p:AndroidPackageFormat=apk
```

## 🚀 版本管理与自动发布

本项目采用三段式语义化版本 `vMAJOR.MINOR.PATCH`（例如 `v0.2.0`、`v1.0.0`）：

- **大更新**（破坏性变更、重大架构更新）→ 主版本号 +1
- **功能更新**（新增功能、界面/交互显著增强）→ 次版本号 +1
- **小 bug 修复与维护**（缺陷修复、重构、文档、CI）→ 修订号 +1

推送到远程前运行发布脚本（或通过 `release-publish` Skill 自动执行）：

```powershell
# 预览下一个版本号与发布报告
./build/Publish-Release.ps1 -DryRun

# 自动同步 csproj 版本、写入 CHANGELOG.md、创建附带报告的 annotated tag 并推送触发 CI 发布
./build/Publish-Release.ps1
```

推送 `v*` 标签会自动触发 [.github/workflows/release-android.yml](.github/workflows/release-android.yml)：校验脚本与版本一致性、编译签名 APK、使用 `aapt2` 验证元数据、生成含 SHA-256 的 `release-metadata.json`，并自动发布 GitHub Release。

> 如需自动使用正式签名，请在仓库 **Settings → Secrets and variables → Actions** 配置：`ANDROID_KEYSTORE_B64`、`ANDROID_KEYSTORE_PASS`、`ANDROID_KEY_ALIAS`、`ANDROID_KEY_ALIAS_PASS`。

## 📥 下载

前往 [Releases](https://github.com/qiuhaotc/TvFileExplorer/releases) 页面下载最新 APK，变更记录见 [CHANGELOG.md](CHANGELOG.md)。

## 🤝 贡献

欢迎提交 Issue 和 Pull Request！

## 📄 许可

MIT License
