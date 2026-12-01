# 测试与验收记录

## 1. 自动化测试

命令：

```powershell
.\scripts\test.cmd
# 或
dotnet test tests\PaperDiff.Tests\PaperDiff.Tests.csproj
```

当前结果：**33 passed / 0 failed**（.NET 10.0.15，xUnit，2026-12-01 本机运行；0 个跳过）。0.2.0 的图片解析/显示尺寸和图片尺寸差异测试均已通过。

发布构建已在 Windows PowerShell 5.1 下通过：`PaperDiff.App`、`PaperDiff.Cli` 均成功发布，便携 zip 为 `dist/PaperDiff-0.2.0-win-x64.zip`。此前 `build.ps1` 的 UTF-8 无 BOM 编码问题已通过改为纯 ASCII 脚本修复并验证。

测试文件：

- `ParserTests`：学术元素分类、统计、跨 Run 文本、源文件只读、损坏/加密/旧版文件错误代码、相同文本不同 XML。
- `TextDiffTests`：英文词级、中文按字、格式差异、忽略空白/换行、对象哈希变化、超长段落降级。
- `DiffEngineTests`：段落插入不级联、段落移动、表格结构/单元格、引用与交叉引用域、上下标、中英文混合、格式忽略、相同文件、源文件 SHA 不变、性能烟测。
- `ExportTests`：Markdown/HTML 内容与落盘、原生修订接受/拒绝校验、相同输入导出的行为。

## 2. 测试夹具

由 `tests/generate_test_data.py` 确定性生成（无网络），位于 `tests/TestData/`。

| 文件 | 覆盖点 |
|---|---|
| `paper_old.docx` / `paper_new.docx` | 标题/摘要/关键词/正文/多级标题/参考文献；单词、数字、单位、句子改写；段落新增/删除/移动；表格单元格与新增行；图片替换；OMML 公式；上下标；脚注文本变化；Zotero 引用域；交叉引用域；批注；已有修订；页眉；分页；中英文混合。 |
| `alignment_old.docx` / `alignment_new.docx` | 插入两个段落、删除一个段落、移动一个段落、若干精确锚点；验证后续段落不级联误判。 |
| `format_old.docx` / `format_new.docx` | 粗体、斜体、上下标、段落缩进、双空格。 |
| `table_old.docx` / `table_new.docx` | 单元格修改、新增行、结构变化。 |
| `field_old.docx` / `field_new.docx` | Zotero 引用结果/记录 ID 变化、交叉引用结果变化。 |
| `zh_en_old.docx` / `zh_en_new.docx` | 中文按字差异、英文词级、重复段落对齐、插入新段落。 |
| `xml_only_a.docx` / `xml_only_b.docx` | 完全相同可见文本、不同 Run 拆分、不同包元数据；验证零差异。 |
| `perf_old.docx` / `perf_new.docx` | 约 280 段 / 接近 30 页的合成论文；32 处修改；预热性能。 |
| `corrupt.docx`、`encrypted.docx`、`empty.docx`、`legacy.doc` | 损坏 ZIP、OLE/CFB 加密头、空文件、旧版 `.doc` 的明确错误。 |

> `encrypted.docx` 是用 OLE/CFB 文件头构造的**拒绝路径样本**，不是一份真实加密论文；验证的是“不会静默失败”的安全行为。

## 3. 关键断言

- **源文件完整性**：比较前后 SHA-256 与最后写入时间一致；原生修订导出前后源文件 SHA 一致。
- **段落对齐**：在 B 后插入新段、删除 D、移动 E，A/B/C/F 仍为 Unchanged；移动组两侧都保留，并关联。
- **准确分类**：论文样例必须同时命中最少 Table / Figure / Equation / Footnote / Reference / Abstract / Heading / Move。
- **移动检测**：Results 的 Ablation 段移到 Discussion 后，识别为 Moved 而非“修改标题 + 新增 + 删除”。
- **跨 Run**：`xml_only_a/b` 无差异，证明不会因 Run 拆分产生虚假差异。
- **中文/英文**：中文插入 token 为“改/进”，英文单位变化能识别 `/` 删除和上标字符插入。
- **Track Changes**：库级接受全部修订 == 新版接受视图；拒绝全部修订 == 旧版接受视图（主体文本与表格文本的规范化比较）。
- **错误处理**：损坏/加密/空/旧版文件均抛出带错误代码的异常，GUI 显示中文错误信息。

## 4. Microsoft Word 独立验收

详见 [WORD_VALIDATION.md](WORD_VALIDATION.md)。

- 环境：Microsoft Word 16.0。
- 操作：Word 打开 PaperDiff 导出的 `tracked.docx`，`Revisions.AcceptAll()` / `RejectAll()`，保存并读取 `Content.Text`；输入旧版/新版也先接受已有修订作为期望文本。
- 结果：接受 = 新版（通过），拒绝 = 旧版（通过）；Word 报告 28 个修订条目。
- 覆盖：主体段落和表格文本；不覆盖页眉页脚、批注内容、页面渲染和二进制结构。
- Word 仅用于独立验收，不是 PaperDiff 的运行依赖；该验收是手工/一次性 PowerShell COM 步骤，未加入产品运行路径。

## 5. 手工 GUI 验收

0.1.0 已完成的本地检查（截图见 `docs/screenshots/`）：

- 深色/浅色主题均能正常渲染；文本、表格、背景、边框、下拉框可读。
- 选择两个文件自动比较；交换版本；重新比较。
- 目录、修改列表、审查进度、覆盖提示可见。
- 仅显示变化、上下文、搜索、分类筛选、章节筛选、字号按钮。
- 上一处/下一处、审查勾选、复制原文/修改后。
- 表格差异双栏渲染，单元格红/绿高亮，新增行在旧版侧留空。
- 导出 Markdown/HTML/Word 的底层路径已由自动化测试/CLI 验证；GUI 的保存对话框未做 UI 自动化。
- 长文档虚拟化采用单一 ListBox + VirtualizingStackPanel；已用 280 段性能夹具验证核心耗时，未做 WPF 逐帧帧率测量。

0.2.0 待手工验收项（自动化测试已通过；WPF/GUI 尚未启动验收）：

- [ ] 全文/仅变化/变化+上下文模式、上下文段数、搜索、分类筛选、章节筛选、字号按钮。
- [ ] 页面居中布局：灰色阅读背景、白色页面、正文留白连续。
- [ ] 表格按行列/合并单元格/列宽/边框渲染，宽表内部横向滚动。
- [ ] 正文图片显示；新增/删除/替换/尺寸变化角标；不支持对象显示明确占位提示。
- [ ] 打开 20–50 页论文可完整滚动到参考文献，双栏同步、目录和修改列表仍可用。

## 6. 未自动化/未覆盖

- 没有 WPF UI 自动化测试（例如 UIA 点击每个按钮）；主要交互为手工 + 截图。
- 没有在真实 30 页 SCI 投稿 PDF/Word 上做大规模统计；测试夹具是合成的。
- 没有验证所有 Zotero/EndNote 版本、所有 Word 域组合；只覆盖典型引用/交叉引用。
- 没有验证 Word 365 之外的 Word 版本。
- 没有代码签名/安装包签名验证。
- 没有长时间（数小时）内存泄漏测试。

## 7. 复现

```powershell
# 生成夹具（需要 Python 3.12 + python-docx + Pillow）
python tests/generate_test_data.py

# 核心测试
.\scripts\test.cmd

# 性能
.\scripts\benchmark.cmd
```
