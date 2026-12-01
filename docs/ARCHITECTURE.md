# 架构设计

## 1. 总览

```text
┌─────────────────────────────────────────────────────────────┐
│ PaperDiff.App (WPF, net10.0-windows)                        │
│  MainWindow.xaml + MainViewModel + DiffRowViewModel         │
│  PaperParagraphView（文本/图片） / TableDiffPaneView（表格） │
│  ThemeManager / Dialog 调用 / 拖放 / 快捷键                  │
└──────────────────────────────┬──────────────────────────────┘
                               │ 引用（只消费 DiffResult）
┌──────────────────────────────▼──────────────────────────────┐
│ PaperDiff.Core (net10.0)                                    │
│  Docx/DocxDocumentReader + DocxStyleResolver                │
│  Diff/BlockAligner + TextDiffEngine + TableDiffBuilder       │
│       + DiffEngine（分类/统计/问题汇总）                     │
│  Export/MarkdownReportExporter + HtmlReportExporter          │
│       + NativeRedlineExporter（Docxodus）                    │
│  Models/DocumentModel + DiffModels                          │
└──────────────────────────────┬──────────────────────────────┘
                               │
┌──────────────────────────────▼──────────────────────────────┐
│ PaperDiff.Cli (net10.0)                                     │
│  inspect / compare / report / redline / benchmark            │
└─────────────────────────────────────────────────────────────┘
```

GUI 不直接访问 Open XML，不持有源文件流；它只拿到不可变的 `DiffResult` 数据。这让核心可以独立测试，也方便未来做服务化/CLI 扩展（虽然当前明确不引入 Web 服务）。

## 2. 文档解析

### 2.1 安全打开

`DocxDocumentReader.Read(path)`：

1. 校验扩展名；`.doc` 明确报 `legacy_doc`。
2. 计算 SHA-256，作为后续源文件完整性核对的基准。
3. 读取前 8 字节，识别 OLE/CFB 头（加密或旧二进制），报 `encrypted_or_binary`。
4. `FileStream(FileMode.Open, FileAccess.Read, FileShare.ReadWrite)` + `WordprocessingDocument.Open(stream, false)`，绝不写回。
5. 捕获 `OpenXmlPackageException`、`InvalidDataException`、`FileFormatException`，统一转为带错误代码的 `DocumentReadException`。

### 2.2 块级遍历

- 展开正文中的 `w:sdt`、`w:customXml`、`w:ins`、`w:moveTo`。
- 跳过 `w:del`、`w:moveFrom`，并统计修订数（额外用原始 XML 扫描兜底）。
- 处理 `w:p`、`w:tbl`；跳过 `w:sectPr`。
- 表格支持 `w:tr`/`w:tc`、`gridSpan`、`vMerge`，展开单元格内 SDT；嵌套表格按扁平文本处理并提示。

### 2.3 段落内容

`ParagraphContentReader` 递归遍历：

- `w:r` → 文本、tab、换行、分页、符号、域字符、脚注/尾注引用、drawing、VML picture、OMML、embedded object。
- `w:hyperlink`、`w:fldSimple`、`w:ins`、`w:moveTo`、`w:sdt`、`w:customXml`、`w:smartTag` 等容器。
- `w:del`、`w:moveFrom` 跳过。
- 跨 Run 文本合并为连续字符串；`TextRunSpan` 记录每个字符范围的最终格式。
- 对象在文本流中占一个 U+FFFC，并记录 `InlineObject`（类型、哈希、显示标签、脚注 id）。
- 域使用栈解析 `begin/instrText/separate/result/end`，记录 `FieldInfo`（类型、指令、结果、规范化哈希）。
- 脚注/尾注正文预先从 `FootnotesPart` / `EndnotesPart` 读入；正文引用生成对象和可见标签。

### 2.4 样式解析

`DocxStyleResolver` 读取 `styles.xml`：

- 文档默认 run/paragraph 属性。
- 段落样式 + `basedOn` 链。
- 字符样式 + `basedOn` 链。
- 直接格式（run/pPr）。
- 输出有效格式（粗体、斜体、下划线、删除线、上下标、字体、字号、颜色、高亮）和段落格式签名。
- 标题级别优先 `outlineLvl` / 样式，其次内置 Heading/标题 名称，最后使用编号/短行/粗体回退规则。
- 摘要、参考文献、图表标题使用中英文正则识别。

### 2.5 分类与章节

解析结束后 `ClassifyBlocks`：

- 维护标题栈，写入每个块的 `SectionPath`（例如 `2 Methods › 2.1 Dataset`）。
- 识别 Title、Heading、AbstractHeading、Abstract、Body、Caption、Reference。
- 生成 `Sections`，供 GUI 章节筛选和目录。

## 3. 对齐算法

### 3.1 精确锚点

`BlockAligner` 使用段落/表格的 `AlignmentText`（NFKC、空白折叠、大小写归一）作为 key，调用 `MyersDiff` 找精确相同锚点。

锚点不是无条件接受：对正文块检查 `SectionPath` 兼容性；相同文本但属于不兼容章节时，不作为锚点，交给 gap 对齐/移动检测。标题作为结构锚点可直接匹配。

### 3.2 Gap 对齐

两个锚点之间的未匹配块：

- 规模 ≤ 400,000 个 DP 单元格时，使用带 traceback 的动态规划。
- 删除/插入成本各 1.0；配对成本 `0.18 + (1 - similarity) * 1.15`，仅在相似度达阈值时允许。
- 相似度：字符 bigram Dice 0.60 + 长度比 0.25 + 公共前缀 0.15；正文跨章节时乘以 0.10 的强惩罚。
- 大规模 gap 用位置配对降级，避免时间/内存失控。

### 3.3 移动检测

对齐后：

- 收集只出现在旧版/新版的槽位。
- 候选数量可控时，按文本相似度（跨章节不惩罚）≥ 0.88 配对；数量很大时降级为精确文本配对。
- 每个移动组有 `MoveGroupId`；旧位置槽位标记 `IsMoveSource=true`，旧/新行互相记录 `MoveCounterpartRowIndex`。
- 旧位置行和新位置行都保留在文档顺序中，保证双栏内容不丢失；界面显示“移动”。

## 4. Token Diff

`TextDiffEngine`：

1. 将段落文本切成 token：
   - CJK：单字符；
   - 拉丁字母/数字：单词，允许 `'’-_` 和数字小数点；
   - 空白：连续空白 token；
   - 对象：U+FFFC；
   - 其他标点：单字符。
2. 按 `TextRunSpan` 的格式边界再切分，确保 token 的粗体/斜体/上下标准确。
3. 根据选项决定是否从编辑脚本中移除空白 token。
4. Myers 求编辑脚本；相同 token 比较对象哈希和格式。
5. 输出两侧 `DiffToken`：
   - 旧侧只会有 Equal/Deleted/ObjectChanged；
   - 新侧只会有 Equal/Inserted/ObjectChanged；
   - 格式变化是附加标志，不改变文本状态。
6. 超过 2500 个 token 的段落使用线性公共前后缀降级，防止极端文本导致 trace 内存过大。

## 5. 差异分类

`DiffEngine.BuildRow` 汇总每行：

- ChangeType：Unchanged / Added / Deleted / Modified / Moved。
- Category flags：Text、Formatting、Heading、Abstract、Caption、Reference、Table、Figure、Equation、Footnote、Field、Move、Structure、PageBreak。
- 表格：`TableDiffBuilder` 生成行/单元格差异。
- 域：比较 `FieldInfo.Hash`（引用字段只对可见结果 + citation item id 做规范化，忽略易变 citationID/uris）。
- 脚注：比较正文哈希和引用对象。
- 分页：计数和分节标志，默认忽略。
- 统计：新增/删除行、字符数、表格/图/公式/参考文献/域/脚注变化数、词数、耗时。

## 6. GUI

### 6.1 单一虚拟化列表

中间和右侧不是两个独立 ScrollViewer，而是**同一个 ListBox 的左右两列**。这样：

- 双栏共享滚动位置，段落天然对齐。
- WPF `VirtualizingStackPanel` + Recycling 只实现可见行，长文档不会创建全部视觉树。
- 新增/删除行在缺失侧显示 `（无对应段落）`，不破坏另一侧文档顺序。
- `ScrollUnit=Pixel` 允许长段落整行滚动。

### 6.2 渲染

- 阅读区使用灰色 `ReaderBackground` + 左右两栏 `PageBackground` 纸张；正文固定左右页边距，列表行之间无垂直间隙，因此页面在视觉上连续。
- `PaperParagraphView` 是自绘 ContentControl：把 `DiffToken` 转成 `Run`，设置背景/前景/删除线/上下标/粗斜体、字号和段落对齐；没有图片数据时不创建图片控件。
- 图片以 `InlineImageViewModel` 延迟解码，按 DOCX EMU 尺寸和正文可用宽度缩放；卡片角标提示新增/删除/替换/尺寸变化/移动。
- 公式、图表、文本框、OLE、外链/损坏图片渲染为带 `⚠` 的明确占位卡片，而非静默丢弃。
- 表格用 `TableDiffPaneView` 的代码构建 `Grid`：按 `tblGrid` 列宽、`gridSpan`、`vMerge` 设置行列跨度；宽表放在水平 `ScrollViewer` 中滚动；旧/新侧分别着色。
- “全文 / 仅变化 / 变化+上下文”只改变 `VisibleRows` 的筛选，不改变底层 DiffResult；三种模式共享同一个 ListBox，因此同步滚动、差异导航和章节导航保持有效。
- 主题资源全部用 `DynamicResource`；切换主题时重建行 ViewModel，确保自绘 token 颜色刷新。
- 目录/修改列表/审查进度在左侧固定面板。

### 6.3 交互

- 自动比较：选择第二个文件或拖入两个文件后触发。
- 交换新旧版本会重新比较。
- 搜索/分类/章节/上下文变化时只重建轻量 ViewModel 列表，不重新解析文档。
- 修改类型、章节筛选只影响视图；审查状态在 `DiffRow` 上，导出时读取。
- 比较/导出在后台 `Task.Run` 执行，UI 线程不被阻塞，带取消按钮。
- 源文件在比较结束后再次计算 SHA-256；若与开始时不同，会添加明确告警。

## 7. 导出

- Markdown：元数据、摘要、选项、覆盖提示、逐条修改、内联 `<del>/<ins>`、表格、审查状态。
- HTML：单文件、内嵌 CSS、无外部资源、打印样式；逐条修改和表格差异。
- Word：Docxodus 生成真实修订；导出后库级接受/拒绝校验；界面展示覆盖范围与兼容性提示。

## 8. 错误与限制

- 所有无法解析/不支持的元素通过 `DocumentIssue` 进入 UI/报告，不允许静默丢弃。
- 覆盖提示按错误代码合并旧版/新版，避免重复。
- 崩溃只写本地 `%LocalAppData%\PaperDiff\crash.log`（异常堆栈，不含文档内容）。
- 详细限制见 README 与用户指南。

## 9. 扩展点

- 新增文档元素：在 `ParagraphContentReader` 加对象/域解析，在 `DiffEngine` 分类。
- 新增语言分词：在 `TextDiffEngine.TokenizePlain` 增加语言/脚本分支。
- 新导出格式：实现 `IReportExporter` 风格的类，GUI 只需加命令。
- CLI：直接调用 `DiffEngine` + `Export`，不经过 WPF。
- 未来可加入安装包/代码签名，但不改变核心。
