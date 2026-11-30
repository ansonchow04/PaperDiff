# Word 原生 Track Changes 独立验收

## 1. 环境

| 项 | 值 |
|---|---|
| Microsoft Word | 16.0（桌面 Win32） |
| OS | Windows 11 10.0.26300 |
| PaperDiff 构建 | 0.1.0，Release |
| 输入 | `tests/TestData/paper_old.docx`、`paper_new.docx` |
| 导出 | `tracked.docx`（48,030 字节） |
| 导出引擎 | Docxodus 17.0.0（MIT），无 Word 参与生成 |

输入文档本身包含 2 处既有修订、2 条批注、页眉、脚注、公式、图片、表格、域，属于较复杂的组合样例。

## 2. 方法

1. 用 PaperDiff CLI 生成修订文件：

   ```powershell
   PaperDiff.Cli.exe redline paper_old.docx paper_new.docx tracked.docx
   ```

   CLI 内部先调用 Docxodus 生成 `w:ins`、`w:del`、`w:moveFrom`、`w:moveTo` 等原生修订标记，并做库级接受/拒绝预校验。

2. 另开 Microsoft Word COM，`Visible=false`、`DisplayAlerts=0`：

   - 打开旧版/新版，执行 `Revisions.AcceptAll()`，读取 `Document.Content.Text` 作为“旧版接受视图 / 新版接受视图”的期望文本。
   - 打开 `tracked.docx`，读取 `Revisions.Count`，执行 `AcceptAll()`，读取 `Content.Text`。
   - 重新打开 `tracked.docx`，执行 `RejectAll()`，读取 `Content.Text`。
   - 关闭文档时不保存；只对临时输出执行 `SaveAs2`，绝不覆盖输入。

3. 归约文本：删除所有空白字符（Word 的单元格边界/域结果表示会产生空白字符差异），再比较：

   - 接受全部修订 == 新版接受视图？
   - 拒绝全部修订 == 旧版接受视图？

4. 这一步是手工/一次性 PowerShell COM 验证，不是产品运行路径，也没有随发行版提供可能受 Word Protected View 影响的自动化脚本。

## 3. 实际结果

```text
Word revisions=28
accepted==new=True
rejected==old=True
lengths accepted/new/rejected/old = 2931/2931/2802/2802
```

- **接受全部修订后的规范化正文 = 新版接受视图：通过**
- **拒绝全部修订后的规范化正文 = 旧版接受视图：通过**
- Word 能正常打开 PaperDiff 导出的修订文档，没有修复提示/损坏提示。
- Docxodus 的 `GetRevisions` 统计为 36 条，Word 的 `Revisions.Count` 为 28 条。两者对“一条修订”的计数口径不同（格式化/移动/零散 run 的聚合方式不同），不影响接受/拒绝后的文本一致性。这个差异已记录，不把 36 当成 Word UI 的条目数承诺。

## 4. 覆盖范围

已验证：

- 主体段落的文本新增/删除/替换。
- 表格文本。
- 移动检测产生的修订。
- 已有修订文档的“先接受输入修订，再比较”路径。
- Field/公式/图片/脚注等对象在导出中的保留（没有出现 Word 打不开的损坏）。

**未覆盖**：

- 页眉/页脚接受/拒绝后的逐字比较。
- 批注内容的逐条保留/迁移。
- 页面布局、字体渲染、分页的像素级一致性。
- 二进制结构等价（修订文档必然包含额外 markup，不能与输入文件字节级相等）。
- Word for Mac、旧版 Word、WPS。
- 所有 OMML/DrawingML 组合；导出时 Docxodus 的兼容性警告会提示 under-tested 特性。

## 5. 结论

对于本测试集，PaperDiff 能在**不依赖 Word**的情况下生成可被 Word 正常打开、接受/拒绝语义正确的原生 Track Changes 文档；验收覆盖主体文本和表格文本，并在报告中明确声明未覆盖部分。这满足“不得通过破坏原文结构的方式伪造支持”的要求。
