# TvFileExplorer 仓库规则

## 版本发布与远程推送（推送时强制）

- **只在准备推送到远程时提升版本并打 tag**：本地开发、连续修改、尚未推送期间保持 `TvFileExplorer.csproj` 中的 `<ApplicationDisplayVersion>` 不变，不要每轮小改动都空转版本号。
- **强制规则**：任何时候将本地提交推送到远程（`git push`）都**必须**先执行 `.agents/skills/release-publish/SKILL.md`（`release-publish` skill），禁止跳过版本计算和打 tag 直接裸推代码到 `main`（除非用户明确指示“仅推送代码，不要发版/不要打 tag”）。
- 版本号采用三段式语义化版本 `vMAJOR.MINOR.PATCH`（如 `v1.0.0`、`v0.2.0`、`v0.1.1`），不再使用两段式（如 `v0.1`）：
  - **大更新**（破坏性变更、重大架构重写、里程碑大版本；**须用户明确指示**）→ 主版本号 +1，次、修订号归零（`0.2.1` → `1.0.0`）。
  - **功能更新**（新增功能、交互/界面显著增强）→ 次版本号 +1，修订号归零（`0.1.1` → `0.2.0`）。
  - **小 bug 修复与维护**（缺陷修复、重构、文档、skills、CI）→ 修订号 +1（`0.1.0` → `0.1.1`）。
- 推送前自动同步 `TvFileExplorer.csproj` 的 `<ApplicationDisplayVersion>`（如 `0.2.0`）、生成发布报告写入 `CHANGELOG.md`，并**自动创建附带报告正文的 annotated tag `vX.Y.Z`**，随后一并推送分支与该 tag，自动触发 `.github/workflows/release-android.yml` 构建并发布 GitHub Release。
- 不确定改动属于哪一档、或疑似需要提升主版本号时，先询问用户确认再执行推送。
- 完整步骤见 `.agents/skills/release-publish/SKILL.md`。
