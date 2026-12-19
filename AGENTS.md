# TvFileExplorer 仓库规则

## 版本发布与远程推送

- **只在准备推送到远程时提升版本并打 tag**：本地开发、连续修改、尚未推送期间保持 `TvFileExplorer.csproj` 中的 `<ApplicationDisplayVersion>` 不变，不要每轮小改动都空转版本号。
- **条件强制规则**：在推送到远程（`git push`）时，满足以下**任一条件**才**必须**先执行 `.agents/skills/release-publish/SKILL.md`（`release-publish` skill）升版本、生成报告并打 tag 推送（除非用户明确指示“仅推送代码，不要发版/不要打 tag”）：
  1. **包含程序功能/代码修改**：自上次成功发布以来存在影响应用功能、交互/界面、缺陷修复、权限/清单或构建产物的代码变更；
  2. **上次远程发布失败**：最近一次 GitHub Actions 发布流水线失败（例如远程 Release 未生成），本次推送用于修复发布流程并重新触发发版。
- **无需强制打 tag 的场景**：若本次推送仅涉及纯文档（如 `readme*.md`）、注释、skills（`.agents/`）或仓库规则（`AGENTS.md`）等非功能改动，且上一次发布已成功，则**直接推送分支即可**，无需升版本或打 tag。
- **功能更新同步 README**：只要本次提交/发布包含新功能或显著界面交互变更，提交前**必须同步更新** `readme.md` 与 `readme_en.md` 中对应的功能说明。
- 版本号采用三段式语义化版本 `vMAJOR.MINOR.PATCH`（如 `v1.0.0`、`v0.2.0`、`v0.1.1`），不再使用两段式（如 `v0.1`）：
  - **大更新**（破坏性变更、重大架构重写、里程碑大版本；**须用户明确指示**）→ 主版本号 +1，次、修订号归零（`0.2.1` → `1.0.0`）。
  - **功能更新**（新增功能、交互/界面显著增强）→ 次版本号 +1，修订号归零（`0.1.1` → `0.2.0`）。
  - **小 bug 修复与维护**（缺陷修复、发布流水线修复、重构等）→ 修订号 +1（`0.1.0` → `0.1.1`）。
- 触发发版时，自动同步 `TvFileExplorer.csproj` 的 `<ApplicationDisplayVersion>`（如 `0.2.1`，程序内版本与 APK `versionName` 均与 tag 一致）、生成发布报告写入 `CHANGELOG.md`，并**自动创建附带报告正文的 annotated tag `vX.Y.Z`**，随后一并推送分支与该 tag，自动触发 `.github/workflows/release-android.yml` 构建并发布 GitHub Release。
- 不确定改动属于哪一档、或疑似需要提升主版本号时，先询问用户确认再执行推送。
- 完整步骤见 `.agents/skills/release-publish/SKILL.md`。
