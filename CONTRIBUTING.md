# Contributing to PaperDiff

感谢你愿意参与 PaperDiff。提交前请先阅读本文件；参与贡献即表示你同意以本项目的 MIT License 发布你的贡献。

## 开发环境

- Windows 11 x64（WPF 目标平台）。
- .NET 10 SDK；仓库 [global.json](global.json) 固定了 SDK 版本策略。
- 可选：Python 3.12 + `python-docx` + `Pillow`，仅在需要重新生成测试夹具时使用。测试夹具已提交到仓库。
- Microsoft Word **不是**构建或运行依赖；只有人工执行 Word 接受/拒绝验收时才需要。

## 获取与构建

```powershell
git clone <your-fork-url>
cd PaperDiff

# 测试
.\scripts\test.cmd

# 构建便携版、CLI 与 zip
.\scripts\build.cmd
```

如果本机没有安装 .NET 10，可以把 SDK 解压到仓库内 `.dotnet/`；`scripts/*.ps1` 会优先使用它。也可以直接使用 `dotnet` 命令：

```powershell
dotnet test tests\PaperDiff.Tests\PaperDiff.Tests.csproj -c Release
```

## 测试夹具

`tests/TestData/` 中的 `.docx` 是确定性生成并提交到仓库的测试夹具。修改夹具生成逻辑后：

```powershell
python tests/generate_test_data.py
```

请同时提交生成脚本与更新后的夹具，并在 PR 描述中说明新增/变化覆盖了哪些行为。不要手工修改二进制 `.docx` 而不更新生成脚本。

## 代码约定

- C# 使用 nullable reference types；Public API、模型和错误路径需有清晰命名/注释。
- 核心差异算法必须保持**确定性、可复现、本地运行**，不得引入 LLM、网络请求或数据库作为核心依赖。
- GUI 只消费 `PaperDiff.Core` 的 `DiffResult`；不要把 Open XML 解析逻辑放进 WPF 项目。
- 新增文档元素时：
  - 在 `DocxDocumentReader` / `ParagraphContentReader` 解析；
  - 在 `DiffEngine` 分类为合适的 `ChangeCategory`；
  - 在界面和 Markdown/HTML 报告中能明确展示或给出覆盖提示；
  - 增加对应测试夹具和测试。
- 对暂不支持的元素必须产生 `DocumentIssue`，不得静默丢弃。
- 不得在比较或导出流程中写入、覆盖、重命名源 `.docx`。
- 保持 `.ps1` 文件为 UTF-8 with BOM；Windows PowerShell 5.1 依赖 BOM 读取中文脚本。

## Pull Request 清单

- [ ] 说明变更目的、用户可见行为和限制。
- [ ] 增加/更新自动化测试；`dotnet test` 全部通过。
- [ ] 更新 README/docs/CHANGELOG（如适用）。
- [ ] 不包含源文档、个人路径、密钥或大型构建产物。
- [ ] 保持许可证与第三方声明完整。
- [ ] 如修改 Track Changes 导出，附上接受/拒绝验证结果。

## Issue 与安全

- 普通 bug/功能建议请使用 GitHub Issue 模板。
- 安全问题请按 [SECURITY.md](SECURITY.md) 私密报告，不要在公开 issue 中披露细节。
- 请不要在 issue 中上传真实未发表论文或包含个人信息的完整文档；请提供最小化、脱敏的复现夹具。

## 提交与分支

- 默认分支为 `main`；建议从 `feat/...`、`fix/...`、`docs/...` 分支提交 PR。
- Commit message 使用清晰的祈使句，例如 `fix: handle empty table rows`、`docs: document tracked-changes coverage`。
- 不强制单个 commit；合并前请确保测试通过。

## 发布（维护者）

1. 更新 `README.md`、`docs/PERFORMANCE.md`、[CHANGELOG.md](CHANGELOG.md) 中的版本/测量数据。
2. 运行 `.\scripts\test.cmd` 和 `.\scripts\build.cmd`。
3. 在干净环境验证 `dist/PaperDiff-win-x64/PaperDiff.exe`。
4. 提交版本变更，创建 annotated tag，例如 `git tag -a v0.1.0 -m "PaperDiff 0.1.0"`。
5. 推送 `main` 与 tag；在 GitHub Release 上传 `dist/PaperDiff-0.1.0-win-x64.zip`、单文件 exe 和 CLI exe，并附上已知限制。
