---
name: release-publish
description: 在 TvFileExplorer 包含功能/代码修改或上次发布失败后推送到远程时，强制根据本地提交自动计算三段式版本号（vMAJOR.MINOR.PATCH）、同步 csproj 与程序版本、功能更新时同步更新 README（readme.md/readme_en.md）、生成发布报告并自动打 tag 推送以触发 GitHub Actions 发布流程（纯文档/规则改动且上次发布成功时无需打 tag；未推送的本地开发期间不要提前升版本）。USE FOR：在本仓库推送包含功能/代码改动的提交、上次发布失败后重新发版、打 tag、生成版本报告、准备发布提交；判断改动属于大/中/小版本。DO NOT USE FOR：只读版本历史查询、尚未准备推送/发版的本地开发修改、上次发布成功且仅修改文档/skills/规则的推送。
---

# TvFileExplorer 版本发布与远程推送规则

本项目采用**条件强制打 tag 发版**机制，版本号统一以 `TvFileExplorer.csproj` 的 `<ApplicationDisplayVersion>` 为单一来源，同步到 Android APK 的 `versionName`、程序内「设置 → 关于」版本显示以及 Git annotated tag `vMAJOR.MINOR.PATCH`。
推送 tag 后，`.github/workflows/release-android.yml` 会校验 tag 与 csproj 版本一致、校验 `AndroidManifest.xml` 未硬编码版本、读取 tag 内附带的发布报告、注入 `versionName` / `versionCode` 打包 APK 并自动发布 GitHub Release。

## 何时触发升版本与打 tag

- **仅在准备推送到远程时执行**：本地开发、连续修改、尚未要求推送到远程期间，**保持 `TvFileExplorer.csproj` 的 `<ApplicationDisplayVersion>` 不变，不要提前升版本，也不要手工打临时 tag**。
- 一批改动包含多次本地提交时，推送到远程前按自上一个 tag 以来的**全部本地提交**一次性归类计算新版本，而不是每个小提交都发一版。
- **满足以下任一条件时，推送到远程必须执行本技能并打 tag**（除非用户明确说明“只推送分支，不发版/不打 tag”）：
  1. **功能/代码修改**：本次推送包含程序功能新增、交互/界面变更、缺陷修复、资源/清单/依赖或构建产物相关修改；
  2. **上次发布失败**：最近一次 GitHub Actions 发布流程失败（例如最新 tag 对应的 Release 未成功发布），本次推送用于修复发布问题并重新触发发布。
- **无需打 tag 的情况**：若上次发布已成功，且本次推送仅包含纯文档（`readme*.md`、`需求.md` 等）、注释、agent skills（`.agents/`）或仓库规则（`AGENTS.md`）等非功能改动，直接推送分支即可，不需要升版本或打 tag。

## 版本格式与档位

三段式 `vMAJOR.MINOR.PATCH`，三段必须齐全（如 `v1.0.0`、`v0.2.0`、`v0.1.1`）；不再使用 `v0.1`、`v1.0` 这类两段式（旧两段 tag 如 `v0.1` 按 `0.1.0` 解析）。

| 改动类型 | 规则 | 示例 |
|---|---|---|
| **大更新**：破坏性变更、重大功能里程碑、架构重写（**须用户明确指示**） | 主版本号 +1，次、修订号归零 | `v0.2.3` → `v1.0.0` |
| **功能更新**：新增功能、行为变化、界面增强（`feat:` / 新增 / 支持） | 次版本号 +1，修订号归零 | `v0.1.1` → `v0.2.0` |
| **小 bug 修复与维护**：缺陷修复、发布流水线修复、重构（`fix:` / `refactor:` / `chore:`） | 修订号 +1 | `v0.1.0` → `v0.1.1` |

- 没有用户明确指示，**不得**擅自提升主版本号；不确定归入哪一档时先询问用户。
- 触发发版时必须递增版本并打新 tag，绝不覆盖已有 tag。

## 推送发布标准步骤

在 Windows PowerShell 下执行 git 命令前，始终先设置 UTF-8 输出编码，避免中文提交信息乱码：

```powershell
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
```

### 1. 检查工作区、同步 README 并提交本地改动

1. 运行 `git status -sb` 与 `git branch --show-current`，确认不在 detached HEAD 状态。
2. **功能更新必同步 README**：若自上次发布以来包含**功能更新**（新增功能、显著界面/交互变更、架构或发布流程变化），提交前**必须同步更新** `readme.md` 与 `readme_en.md` 中的对应功能特性或使用说明，确保文档与程序能力保持一致。
3. 如果工作区仍有属于本次发布的未提交改动，先审查 `git diff --stat` 并提交到本地分支（推荐使用 Conventional Commits 前缀如 `feat:`、`fix:`、`refactor:`、`docs:`，严禁提交 `*.keystore`、密钥或 `bin/`/`obj/` 产物）。
4. 执行 `git fetch origin --tags` 同步远端标签，防止 tag 冲突。

### 2. 预览版本计划与发布报告

执行只读预览脚本：

```powershell
& ./build/New-ReleasePlan.ps1 | Format-List PreviousTag, NextTag, BumpLevel, BumpReason, CommitCount
(& ./build/New-ReleasePlan.ps1).ReportMarkdown
```

- 若 `CommitCount` 为 `0` 且本地分支未领先远端，停止并告知用户当前没有可发布的新提交。
- 检查 `NextTag` 和 `BumpLevel` 是否准确反映了全部本地提交的整体改动级别：
  - 若需要指定级别（例如提交信息未写 `feat:` 前缀，但实际包含新功能），使用 `-BumpOverride major|minor|patch`。
  - 若用户明确指定了目标版本（例如首次正式发布 `v1.0.0`），使用 `-OverrideVersion v1.0.0`。
- 若原始提交信息较零散，可整理一份精炼清晰的中文发布报告（保留 `## vX.Y.Z (YYYY-MM-DD)` 标题与分类要点）保存至临时文件（如 `obj/release-report.md`，UTF-8 无 BOM），通过 `-ReportFile` 传给发布脚本。

### 3. 一键更新版本、自动打 tag 并推送触发发布

先用 `-DryRun` 确认计划无误，再执行正式推送（除非用户已在指令中明确要求直接推送，否则遇到主版本升级或档位存疑时先向用户确认）：

```powershell
# 预览（不修改文件、不打 tag、不推送）
& ./build/Publish-Release.ps1 -DryRun

# 正式执行：更新 TvFileExplorer.csproj + CHANGELOG.md -> 提交 -> 自动打 annotated tag -> 推送分支与 tag
& ./build/Publish-Release.ps1
```

常用参数：
- `-BumpOverride major|minor|patch`：显式指定递增档位
- `-OverrideVersion v1.0.0`：显式指定目标版本（必须符合 `vMAJOR.MINOR.PATCH`）
- `-ReportFile obj/release-report.md`：使用润色后的 Markdown 发布报告作为 `CHANGELOG.md` 条目与 tag 正文
- `-SkipPush`：仅在本地完成版本更新、提交与打 tag，暂不推送远程

`Publish-Release.ps1` 会自动完成以下动作并逐项校验：
1. 同步修改 `TvFileExplorer.csproj` 的 `<ApplicationDisplayVersion>` 为 `MAJOR.MINOR.PATCH`，并通过 `dotnet msbuild TvFileExplorer.csproj -getProperty:ApplicationDisplayVersion` 校验生效。
2. 将本次发布报告写入 `CHANGELOG.md` 顶部并创建发布提交：`chore(release): publish vX.Y.Z`。
3. 自动创建带完整报告正文的 annotated tag：`git tag -a vX.Y.Z -F ...`（绝不覆盖已有 tag）。
4. 自动执行 `git push origin HEAD` 与 `git push origin vX.Y.Z`，直接触发 GitHub Actions 的 `Android Release` 工作流。

### 4. 输出发布结果

完成后向用户简明回报：
- 推送的分支与提交 SHA
- 同步后的 `<ApplicationDisplayVersion>` 与推送的 tag（`vX.Y.Z`）
- 本次发布报告摘要
- 已自动触发 `.github/workflows/release-android.yml` 构建签名 APK 并发布 GitHub Release。
