# 技术路线调研与决策

## 1. 目标约束

- Windows 11 桌面、完全离线、无数据库/无 Web 服务/无 LLM。
- 启动快、空闲内存尽量低、源文件安全。
- DOCX 结构解析要可靠，尤其是跨 Word Run 文本、样式、表格、图片、公式、脚注、域。
- 核心引擎与 GUI 解耦，可自动化测试，未来可接 CLI。
- Track Changes 导出必须是真正的 Word 原生修订，不能用高亮伪造。

## 2. 候选路线

| 路线 | 优势 | 风险/代价 | 结论 |
|---|---|---|---|
| **C# + WPF + Open XML SDK + Docxodus** | WPF 原生 Windows；Open XML 对象模型完整；Docxodus 提供 MIT 的原生 Track Changes 引擎；自包含单文件部署；无浏览器运行时 | WPF 空闲内存偏高；自包含体积约 70 MB | **采用** |
| Tauri + Rust + TypeScript | Web 前端开发效率高；Rust 核心轻；安装包小 | 需要 WebView2；DOM 长文档虚拟化与双栏同步需自行打磨；DOCX/OOXML 库生态不如 .NET；Rust + 前端双栈维护成本高 | 否决为本项目默认路线 |
| Python + PySide6 | 开发速度快；Qt 控件成熟 | PySide6 打包体积大、冷启动和内存通常高于 WPF；py-docx 对域、脚注、修订、OMML 支持有限，需要大量 lxml 手写；打包 EXE 体积/兼容性风险 | 仅作为测试数据生成工具，不作 GUI |
| Microsoft Word COM Automation | `Application.CompareDocuments` 保真度最高；天然生成修订 | 必须安装 Word；COM 进程可能弹窗/挂起；不可作为唯一后端；测试机器之外不可控 | 作为可选验证手段，不作为默认依赖 |

WinMerge 的 GPLv2 交互理念（双栏、同步滚动、差异导航）可参考，但**没有复制其代码**，避免把 GPL 传染进 MIT 项目。

## 3. 开源项目与许可证

| 项目 | 许可证 | 本项目如何使用 |
|---|---|---|
| [WinMerge](https://github.com/WinMerge/winmerge) | GPLv2 | 仅参考交互模式，不复制代码 |
| [Docxodus](https://github.com/JSv4/Docxodus) | MIT | 作为 NuGet 依赖，生成/接受/拒绝 Word 原生 Track Changes；也用于兼容性检查 |
| [docx-diff](https://github.com/docx-diff/docx-diff) | MIT | 调研其 docx 差异思路；未直接引用代码 |
| [Python-Redlines](https://github.com/JSv4/Python-Redlines) | MIT（PyPI 元数据） | 调研其基于 Docxodus 的 redline 方案；未直接引用代码 |
| [tschnorpfeil/docdiff](https://github.com/tschnorpfeil/docdiff) | MIT | 调研 docx diff 实现；未直接引用代码 |
| [Open XML SDK](https://github.com/dotnet/Open-XML-SDK) | MIT | DOCX 解析、结构读取、导出校验 |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | MIT / Skia BSD-3-Clause | Docxodus 的传递依赖，随自包含运行时分发 |
| [.NET Runtime](https://github.com/dotnet/runtime) | MIT | 自包含发布运行时 |
| [DiffPlex](https://github.com/mmanela/diffplex) | Apache-2.0 | 评估过；由于本项目需要自定义 CJK/英文 token 化与 diff 状态，未引入 |

许可证文本与版权声明见 [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)。

## 4. 差异算法设计

### 4.1 为什么不用 LLM

需求要求确定性、可复现、离线、低资源。LLM 会引入不可控幻觉、网络依赖和随机性，因此只使用经典序列算法：

- 段落级：Myers 精确锚点 + 分段动态规划相似度对齐。
- 块内：自定义 token 化 + Myers 最长公共子序列编辑脚本。
- 移动：对齐后对未匹配段落做文本相似度匹配，建立 `moveFrom/moveTo` 关联。
- 表格：行级 Myers + 单元格 token diff。

### 4.2 段落对齐

1. 以规范化后的段落文本作为 key（空白折叠、Unicode NFKC、大小写归一）。
2. 用 Myers 找到精确相同的段落锚点。
3. 对锚点之间的 gap，使用带相似度权重的序列 DP 配对；相似度由字符 bigram Dice、长度比、公共前缀组成。
4. 增加**章节上下文**判断：正文段落的 section path 不兼容时，不允许仅凭相同文本跨章节配对；这样可避免“把 Results 的段落和新版 Discussion 的段落配成修改”，而让它进入移动检测。
5. 对未匹配段落做移动检测：先精确匹配，必要时做高阈值相似度匹配；在旧位置显示移出、在新位置显示移入，并互相标注。
6. 大 gap/大量未匹配段落有降级路径，避免 O(n²) 爆内存。

### 4.3 段内 token diff

- 英文/数字：按单词 token，保留数字、单位、标点边界。
- 中文：逐字符 token（CJK 统一表意文字、假名、韩文等）。
- 空白：单独 token；可配置忽略。
- 对象：U+FFFC 占位符 token，附对象哈希用于二次比较。
- 使用 Myers 编辑脚本；超过 2500 个 token 的极端长段落使用线性公共前后缀降级，避免 trace 内存爆炸。
- 输出两侧 token 列表，渲染时保留原文顺序；新增/删除只出现在对应侧。
- 格式差异映射到等文本 token：粗体/斜体/下划线/删除线/上下标/字体/字号/颜色。

### 4.4 跨 Run 处理

Open XML 中同一句文本常被拆成多个 `w:r`。解析器按段落遍历所有 Run，拼接为统一的字符流和格式 span，再做 diff；因此不会因为 Word 的 Run 拆分产生虚假差异。测试用例 `xml_only_a/b.docx` 特意用单 Run 与双 Run 表示相同文本，验证零差异。

## 5. Word 原生修订

### 5.1 采用 Docxodus

Docxodus 是 Open-Xml-PowerTools 的维护分支，MIT。其 `DocxCompare.Compare` 输出真实 `w:ins`、`w:del`、`w:moveFrom`、`w:moveTo` 标记；`RevisionProcessor.AcceptRevisions/RejectRevisions` 可在无 Word 环境接受/拒绝修订。PaperDiff 使用它生成独立 `.docx`，不依赖 Word COM。

设置要点（`src/PaperDiff.Core/Export/NativeRedlineExporter.cs`）：

- `AuthorForRevisions = 当前用户 / PaperDiff`。
- `DetectMoves = 用户的移动检测选项`。
- `PreAcceptInputRevisions = true`：先接受输入文档已有修订，再做比较。
- `CompareHeadersFooters = true`：导出引擎可覆盖页眉页脚（与核心 GUI 的范围不同，导出时会明确提示）。
- 导出前检查输出路径不等于源文件；写入临时文件后原子替换。
- 导出后执行库级接受/拒绝校验，比较主体段落和表格的规范化文本。
- 兼容性警告通过 `OnCompatibilityWarning` 和 `DocxDiff.InspectCompatibility` 暴露，不静默吞掉。

### 5.2 Word COM 评估

`Application.CompareDocuments(OriginalDocument, RevisedDocument, Destination, Granularity, CompareFormatting, CompareWhitespace, CompareTables, CompareHeaders, CompareFootnotes, CompareTextboxes, CompareFields, CompareComments, CompareMoves, RevisedAuthor, IgnoreAllComparisonWarnings)` 能生成高保真修订，但：

- 目标机器未必安装 Word。
- 自动化调用 Word 可能受保护视图、弹窗、许可证激活、进程挂起影响。
- 对便携、离线、低依赖的产品目标不合适作为必需路径。

因此 **Word COM 只用于本机独立验收**：打开 PaperDiff 导出的修订文档，执行 `Revisions.AcceptAll()` / `RejectAll()`，再与两版接受视图的 `Content.Text` 规范化比较。结果全部通过，见 [WORD_VALIDATION.md](WORD_VALIDATION.md)。

## 6. 最终技术栈

- UI：WPF，.NET 10，单窗口 + 单一虚拟化差异列表。
- 核心：.NET 10 类库，DocumentFormat.OpenXml 3.5.1。
- 原生修订：Docxodus 17.0.0。
- 测试：xUnit + 自生成 DOCX 测试夹具。
- 部署：`win-x64` 自包含单文件（无需目标机安装 .NET），外加 CLI。
- 图标：本地生成的 ICO。
- 无数据库、无 Web 服务、无遥测、无网络代码。

## 7. 参考链接

- WinMerge：https://github.com/WinMerge/winmerge
- Docxodus：https://github.com/JSv4/Docxodus
- docx-diff：https://github.com/docx-diff/docx-diff
- Python-Redlines：https://github.com/JSv4/Python-Redlines
- tschnorpfeil/docdiff：https://github.com/tschnorpfeil/docdiff
- Open XML SDK：https://github.com/dotnet/Open-XML-SDK
- DiffPlex：https://github.com/mmanela/diffplex
- Word.CompareDocuments API：https://learn.microsoft.com/office/vba/api/word.application.comparedocuments
