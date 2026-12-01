# 正文富文本渲染（0.2.0）

PaperDiff 0.2.0 把阅读区从“文本差异行”扩展为结构化论文阅读器。核心仍是确定性的段落对齐 + 词/字符级 diff；富文本渲染只改变呈现方式，不改变比较结果。

## 数据流

```text
DOCX
  └─ DocxDocumentReader
       ├─ ParagraphBlock：spans / objects / alignment / 表格内段落
       ├─ TableBlock：Rows / Columns / gridSpan / vMerge / borders / shading
       └─ InlineObject.Images：DOCX 内嵌图片字节、content type、EMU→px 显示尺寸
            ↓
BlockAligner（图片独立段落会把对象签名纳入对齐 key）
            ↓
DiffEngine
  ├─ TextDiffEngine：文本 token diff + 图片 hash/尺寸变化
  ├─ TableDiffBuilder：行/单元格差异
  └─ DiffRow / InlineDiff / TableDiff
            ↓
DiffRowViewModel → ParagraphContentViewModel / TablePaneViewModel / InlineImageViewModel
            ↓
PaperParagraphView（文本、图片卡片、明确占位提示）
TableDiffPaneView（Grid 行列、合并单元格、列宽、边框、底纹、横向滚动）
```

## 阅读模式

| 模式 | VisibleRows 规则 |
|---|---|
| 全文模式 | 章节/类型/搜索筛选后的全部对齐行；未变化内容也显示。默认模式。 |
| 仅变化 | 只显示发生变化的行。 |
| 变化 + 上下文 | 变化行 + 前后 `ContextParagraphs` 个对齐行。 |

三种模式共用同一个 `ListBox` 和同一组对齐行，因此左右双栏、同步滚动、F9 风格的上一处/下一处差异、章节导航和修改列表不受影响。

## 页面渲染

- 页面使用 `ReaderBackground`（灰色阅读区）+ `PageBackground`（纸张）+ `PageBorder`。
- 每侧页面限宽，正文左右各 30 px 内边距；列表行之间不留垂直间隙，页面在垂直方向连续。
- 文本保留 Word 段落对齐、粗体、斜体、下划线、删除线、上下标、字号、字体、颜色、高亮。
- 标题、摘要、正文、图注、参考文献使用不同的段前/段后间距；标题字号来自 DOCX 字号。
- 图片在段落中的位置按对象顺序渲染；居中/右对齐图片段落会同步对齐图片卡片。
- 图片卡片限制最大宽度并保持宽高比；窄窗口下根据实际正文宽度重新计算显示宽度。

## 表格渲染

- 使用 DOCX `tblGrid/gridCol` 的 twips 宽度换算为 DIP，列宽按原始比例显示；缺失宽度时回退到均分/表格宽度。
- `w:gridSpan` → `Grid.ColumnSpan`；`w:vMerge` restart/continue → `Grid.RowSpan`，并跳过被覆盖的 continuation cell。
- 单元格边框、底纹、水平对齐、垂直对齐、行高和 `tblHeader` 表头标记会反映到渲染。
- 总宽度超过正文宽度时，表格在页宽内按比例缩小；超出约 1.65 倍页宽后才使用水平 `ScrollViewer`，避免普通三列表格也出现滚动条。
- 表格单元格变化沿用现有 `TableDiff`：旧版侧红/新侧绿，文本单元格继续显示词级 diff。
- 未声明显式边框时显示参考网格，并在表格副标题中说明；嵌套表格以扁平文本显示并提示。

## 图片差异

| 场景 | 提示 |
|---|---|
| 只在新版/旧版出现 | 新增 / 删除 |
| 同一位置图片字节变化 | 替换 |
| 字节相同但显示尺寸变化 | 尺寸变化 |
| 段落移动导致图片移动 | 移动 |
| 渲染位置变化（浮动/嵌入） | 行详情“图片版式变化” |

图片在 `InlineObject` 中以 `byte[] + ContentType + DisplayWidthPx/HeightPx + hash` 保存。图片解码延迟到 WPF 行真正实现化时进行，并按显示宽度限制解码分辨率，避免 20–50 页论文一次性解码全部图片。

## 明确不支持的内容

以下内容不会静默丢失，而是在正文位置显示带“⚠”的占位卡片，并附加到“覆盖范围与限制”：

- 图表、SmartArt、图形、文本框、OLE 嵌入对象；
- OMML 公式（显示可见公式文本，不进行数学排版）；
- 外链图片或损坏/无法解码的图片（显示格式与失败原因）；
- 嵌套表格（显示扁平文本，并提示结构未还原）。

浮动图片按段落顺序渲染，不还原相对页面边缘的绝对坐标；该限制会写入 issue。

## 验收检查表

在 20–50 页论文上人工检查：

- [ ] 打开文档后默认全文模式从标题页开始，可连续滚动到参考文献。
- [ ] 切换到“仅变化”后只保留变化行；切回全文后所有内容恢复。
- [ ] “变化+上下文”保留指定段数的前后文。
- [ ] 左右两栏页面背景、正文宽度和页边留白视觉居中。
- [ ] 表格行列、合并单元格、列宽、边框/底纹和单元格对齐可读；宽表出现水平滚动条。
- [ ] 表格单元格文本差异仍高亮，新增/删除行仍用红/绿区分。
- [ ] 正文图片可见，尺寸和段落居中关系基本保持。
- [ ] 图片新增、删除、替换和尺寸变化有明确角标，并出现在修改列表。
- [ ] 图表/公式/文本框/OLE/嵌套表格有明确提示，不静默消失。
- [ ] 上一处/下一处、章节导航、修改列表、双栏同步滚动仍可用。
