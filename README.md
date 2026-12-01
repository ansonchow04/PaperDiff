# PaperDiff

面向科研人员的轻量级 Windows 学术论文 Word（`.docx`）版本对比工具。

> **English** — PaperDiff is a local-first Windows desktop app for comparing revisions of academic
> Word documents. It combines deterministic paragraph alignment with word/character-level Myers diff
> (no LLM), never uploads documents, and can export native Word Track Changes without requiring Word.
> The project is an early MVP; see [Known limitations](#已知限制如实说明) and
> [docs/TESTING.md](docs/TESTING.md) for verified coverage.

PaperDiff 完全在本地运行：不上传文档、不登录、不调用 API、不使用 LLM、不发送遥测。核心比较结果由确定性的段落对齐和词/字符级 Myers 差异算法产生；源文件以只读方式打开，程序从不会保存或覆盖原始文档。

**项目状态：** 0.2.0 / MIT License / Windows 11 x64 / 33 个自动化测试全部通过 / Release 便携版与 CLI 构建成功。

![PaperDiff 深色模式：目录、修改列表与双栏差异](docs/screenshots/paper-changes-dark.png)

> 截图为 0.1.0 的差异视图，用于说明导航与修改列表；0.2.0 已加入居中页面、全文模式、结构化表格和正文图片渲染。

## 当前交付状态

这是一个可运行的 MVP，包含：

- WPF 三栏界面（左侧目录/修改列表，中间旧版，右侧新版；单一虚拟化列表保证双栏同步滚动）。
- **全文阅读模式**：打开文档即可完整阅读整篇论文，并提供“全文 / 仅变化 / 变化+上下文”三种显示模式。
- **居中页面布局**：左右两栏都使用类似 Word/PDF 阅读器的页面画布、正文限宽与左右留白。
- **结构化表格渲染**：按文档表格网格渲染行列、跨列/跨行合并单元格、列宽、边框、底纹、单元格对齐和表头；宽表格可横向滚动。
- **正文图片渲染**：从 DOCX 内嵌图片读取字节和显示尺寸，在原文/修改后位置显示图片，并提示新增、删除、替换、尺寸变化或移动。
- 段落级对齐、段内英文单词级 / 中文按字级的细粒度差异、表格单元格差异、段落移动检测。
- 学术元素识别：标题层级、摘要、正文、图表标题、参考文献、脚注/尾注、域代码、文献引用字段、公式对象、图片对象。
- 忽略空白、换行/分页、格式，忽略/检测域代码、脚注、表格、段落移动等可配置开关。
- 上一处/下一处差异、可配置上下文、关键词搜索、修改类型筛选、章节筛选、字号调整、浅色/深色主题。
- 审查状态（已审查/待审查）、单处修改前后文本复制。
- Markdown / 独立 HTML 修改对照报告导出。
- Word 原生 Track Changes 修订 `.docx` 导出（不要求安装 Word）。
- 独立的命令行程序 `PaperDiff.Cli`，便于自动化测试和将来扩展 CLI。
- 33 个自动化测试全部通过（2026-12-01 本机运行，.NET 10.0.15），以及 Microsoft Word 16.0 的独立接受/拒绝修订验证。

## 快速开始（便携版）

1. 解压 `PaperDiff-0.2.0-win-x64.zip`（或直接使用 `dist/PaperDiff-win-x64/` 目录）。
2. 双击 `PaperDiff.exe`。不需要安装 .NET，也不需要 Microsoft Word。
3. 点击左侧/右侧的旧版、新版文件卡片，或把两个 `.docx` 拖入窗口。
4. 选择第二个文件后会自动开始比较；也可点击“开始比较/重新比较”。
5. 使用 `‹` / `›` 或 `F3` / `Shift+F3` 跳转差异。
6. 在“修改列表”中标记已审查；用“复制原文/复制修改后”复制单处文本。
7. 右上角导出 Markdown、HTML 报告或 `Word 修订` 文档。

也支持命令行参数直接打开两份文档：

```powershell
.\PaperDiff.exe old.docx new.docx
```

> 便携版是自包含单文件，首次启动要把原生依赖解压到当前用户的临时目录，因此冷启动约 1–2 秒；之后启动更快。

## 界面

| 深色模式表格差异 | 浅色模式 |
|---|---|
| ![表格差异](docs/screenshots/table-diff-dark.png) | ![浅色模式](docs/screenshots/table-diff-light.png) |

- 深色/浅色主题遵循 Windows 应用主题，也可用右上角 `◐` 切换。
- 左侧“目录”来自识别出的标题层级；“修改列表”展示所有变化及审查状态。
- 单列表同步滚动；显示模式提供全文、仅变化、变化+上下文。
- 删除内容使用红色背景/删除线，新增内容使用绿色背景；格式变化使用琥珀色提示；对象变化使用紫色提示。
- 图片以卡片显示，角标标识新增/删除/替换/尺寸变化；无法预览的图片格式，以及图表/文本框/OLE 对象，都会显示明确占位提示，不会静默消失。
- 页面画布使用灰色阅读背景、白色页面、固定正文宽度和左右留白；表格过宽时在表格内部横向滚动。

## 比较选项

比较选项面板中的更改需要点击“应用并比较”后生效：

| 选项 | 默认 | 说明 |
|---|---|---|
| 忽略空白字符 | 关 | 关闭时比较空格/制表符差异；打开时不报告仅空白差异。 |
| 忽略换行与分页 | 开 | 忽略段内软换行和分页符/段前分页差异。 |
| 忽略格式变化 | 关 | 打开后忽略粗体、斜体、字体、字号、颜色、上下标及段落格式变化。 |
| 检测域代码 | 开 | 检测 Zotero/EndNote/Mendeley 引用字段、交叉引用、页码等域代码内部变化；关闭后只看域结果。 |
| 比较脚注/尾注内容 | 开 | 检测脚注/尾注正文变化。 |
| 比较表格内容 | 开 | 检测单元格内容和表格结构变化。 |
| 检测段落移动 | 开 | 识别被移动的段落，并在旧位置/新位置之间建立关联。 |

## 学术元素覆盖范围

| 元素 | 支持方式 | 说明 |
|---|---|---|
| 标题层级 | 样式、outlineLvl、编号标题回退规则 | 支持 Title / Heading 1–9 / 中文“第 X 章”“一、”等。 |
| 摘要 / 关键词 | “Abstract / 摘要”标题识别 | 摘要段落继承 Abstract 分类。 |
| 参考文献 | “References / Bibliography / 参考文献”章节 | 章节后的段落标记为 Reference；支持新增/删除/修改。 |
| 正文 | 段落级对齐 + 段内 token diff | 英文按单词，中文按字符；标点、数字、单位分别处理。 |
| 表格 | 结构化渲染 + 行/单元格级比较 | 保留行列、跨行/跨列合并、列宽、边框、底纹和单元格对齐；宽表横向滚动；嵌套表格按扁平文本比较并明确提示。 |
| 图片 | 内嵌字节 + 显示尺寸 + SHA-256 | 在原文/修改后正文位置显示图片；提示新增、删除、替换、尺寸变化和移动；不联网读取外链图片。 |
| OMML 公式 | 规范化 OMML 哈希 + 可见公式文本 | 能检测公式变化；显示“公式不进行排版渲染”的明确占位提示。 |
| 图表 / SmartArt / 图形 | 对象哈希或图表 XML 哈希 | 检测对象变化并显示明确占位提示；不比较图表内部数据系列可视化。 |
| 文本框 | 内容哈希 | 显示“文本框不预览”提示，不做逐段比较。 |
| 脚注 / 尾注 | 脚注正文文本 + 引用对象哈希 | 支持内容与引用变化；不渲染脚注区。 |
| 域代码 | 域指令 + 域结果 | 识别 Zotero/EndNote 等文献字段、REF、PAGEREF、TOC 等；TOC 只提示不逐条分类。 |
| 上下标 | 解析为字符格式 | 默认参与格式比较；可关闭格式比较。 |
| 批注 | 检测并提示，不参与文本比较 | 批注锚点与内容不导出为修改项。 |
| 页眉/页脚 | 检测并提示，不参与正文比较 | 若存在内容会明确提示。 |
| 已有修订 | 按“接受修订”后的文本读取 | 会提示文档中已有修订数量。 |
| 内容控件 / SDT | 展开内容参与比较 | 会提示。 |

## 已知限制（如实说明）

- **核心差异引擎不比较页眉/页脚、批注正文和绝对页面坐标**；只在界面与报告中明确提示。原生 Track Changes 导出使用 Docxodus 深层引擎，可能覆盖更多元素，具体以导出时返回的兼容性提示为准。
- 正文图片按段落顺序和原显示尺寸渲染；浮动图片不还原相对页面边缘的绝对 X/Y 坐标，界面会提示这一点。
- 图片解码依赖 Windows 图像编解码器。EMF/WMF/常见位图通常可显示；无法解码的格式会显示带格式信息的占位提示，不会静默省略。
- 图表、SmartArt、文本框、OLE 嵌入对象和公式显示明确占位提示，不做像素级或图表数据级对比。
- 表格渲染覆盖直接表格属性、网格列宽、`gridSpan`、`vMerge`、边框、底纹和单元格对齐；由复杂表格样式继承得到的边框/底纹可能以参考网格或近似样式显示。嵌套表格按扁平文本呈现并提示。
- 只支持 `.docx/.docm/.dotx/.dotm`；旧版 `.doc`、加密/损坏文档会给出明确错误，不静默忽略。
- 对已有修订采用接受视图；段落标记级修订的极端场景可能留下空段落等排版 artifact。
- 目前没有云同步、账号、协作、自动保存审查状态或安装器；审查状态保存在当前会话内存中。
- 便携版未做代码签名。Windows Smart App Control 若处于强制模式，可能阻止未签名的本地构建程序；请使用可识别来源的构建产物或在测试环境中关闭该策略。
- **空闲内存未达到最初 <100 MB 的目标**：在本机实测单文件版空闲约 204 MB 工作集 / 116 MB 私有内存（见“实测性能”）。这是 WPF + .NET 自包含运行时的实际结果，已在报告中明确记录，不作为性能承诺。

## 实测性能

测试环境：Windows 11 10.0.26300，Intel Core i9-12900H，16 GB RAM，125% DPI，.NET 10.0.15，Release 自包含单文件。

| 指标 | 测量结果 | 目标 | 结论 |
|---|---|---|---|
| 冷启动（首次，单文件解压） | 1.35–1.68 s | < 2 s | 达到初步目标 |
| 热启动 | 0.95–1.02 s | < 2 s | 达到初步目标 |
| 空闲内存（约 5 s 后） | 204–207 MB 工作集 / 116 MB 私有 | < 100 MB | **未达到** |
| 30 页近似实验文档（280 段）比较 | 207–395 ms（预热后） | < 3 s | 达到初步目标 |
| 综合论文样例（31 块） | 80–128 ms（预热后） | — | — |
| 便携单文件大小 | 71.8 MB（约 68.5 MiB） | 轻量 | 可接受 |

详细测量方法、原始数据和优化过程见 [docs/PERFORMANCE.md](docs/PERFORMANCE.md)。

## Track Changes 导出验证

应用使用 [Docxodus](https://github.com/JSv4/Docxodus)（MIT）在本地生成真正的 `w:ins/w:del/w:moveFrom/w:moveTo` 标记，不依赖 Word。内置校验会以库方式接受/拒绝全部修订，并比较规范化正文。

另外使用本机 Microsoft Word 16.0 做了独立验证（详见 [docs/WORD_VALIDATION.md](docs/WORD_VALIDATION.md)）：

- 导出的修订文档能被 Word 正常打开。
- Word 报告 28 个修订条目（Docxodus 的 `GetRevisions` 统计为 36，二者计数口径不同）。
- **接受全部修订后的规范化正文 = 新版接受视图（通过）**。
- **拒绝全部修订后的规范化正文 = 旧版接受视图（通过）**。
- 验证覆盖主体段落与表格文本；不覆盖页眉页脚、批注内容、排版渲染和二进制结构。

## 架构

```text
PaperDiff.App (WPF, net10.0-windows)
    ├── MainWindow / ViewModels / PaperParagraphView / TableDiffPaneView
    └── 引用 PaperDiff.Core
PaperDiff.Core (net10.0)
    ├── Docx/       DOCX 解析、样式解析、Run 展平、对象/域/脚注识别
    ├── Diff/       段落 exact 锚点 + 分段 DP 对齐 + Myers token diff + 移动检测
    ├── Export/     Markdown / HTML / 原生 Track Changes
    └── Models/     文档、差异、统计模型
PaperDiff.Cli (net10.0)
    └── inspect / compare / report / redline / benchmark
```

核心引擎与 GUI 解耦；GUI 只消费 `DiffResult` 和行列 ViewModel。差异算法不使用 LLM，不依赖数据库或网络。架构细节见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)，正文渲染、表格/图片支持范围与验收清单见 [docs/RENDERING.md](docs/RENDERING.md)。

## 仓库结构

```text
src/PaperDiff.Core/      DOCX 解析、对齐、token diff、报告与原生修订导出
src/PaperDiff.App/       WPF 桌面界面与主题资源
src/PaperDiff.Cli/       inspect / compare / report / redline / benchmark
tests/PaperDiff.Tests/   xUnit 自动化测试
tests/TestData/          确定性生成的 DOCX 测试夹具
tests/TestAssets/        测试图片素材
scripts/                 build / test / benchmark / run-dev 脚本及 CMD 包装
docs/                    架构、调研、测试、性能、Word 验收与使用说明
dist/                    本地构建产物（不纳入版本控制）
```

`dist/`、`.dotnet/`、`.tools/` 与编译缓存已在 `.gitignore` 中排除；源码仓库不包含本地 SDK、临时工具或便携二进制。

## 从源码构建

构建环境：Windows 11 x64；只需安装 .NET 10 SDK（SDK 仅用于构建，最终自包含产物不需要目标机器安装 .NET）。

```powershell
# 1. 生成测试文档（可选，仓库已包含生成脚本；需要 Python 3 和 python-docx/Pillow）
python tests/generate_test_data.py

# 2. 测试
.\scripts\test.cmd

# 3. 构建便携版 + CLI + zip
.\scripts\build.cmd

# 4. 本地开发运行（使用仓库内 .dotnet，如存在）
.\scripts\run-dev.cmd
```

`build.ps1`/`build.cmd` 会把产物放在：

- `dist/PaperDiff-win-x64/PaperDiff.exe`：自包含单文件
- `dist/PaperDiff-0.2.0-win-x64.zip`：便携压缩包
- `dist/PaperDiff-CLI-win-x64/`：命令行工具

## 命令行工具

```powershell
PaperDiff.Cli.exe inspect paper.docx
PaperDiff.Cli.exe compare old.docx new.docx --all
PaperDiff.Cli.exe report old.docx new.docx report.md
PaperDiff.Cli.exe report old.docx new.docx report.html
PaperDiff.Cli.exe redline old.docx new.docx tracked-changes.docx
PaperDiff.Cli.exe benchmark old.docx new.docx --iterations 5
```

`redline` 命令返回码：0 表示导出且接受/拒绝校验通过；2 表示导出成功但校验未完全通过。所有命令均只读源文件。

## 测试

```powershell
.\scripts\test.cmd
```

33 个自动化测试覆盖：DOCX 解析/学术元素分类、图片字节与显示尺寸、表格网格元数据、跨 Run 文本、段落插入不级联、段落移动、中英文词/字符级 diff、图片内容/尺寸变化、空白/格式/分页开关、表格、引用/交叉引用域、脚注、批注/已有修订提示、损坏/加密/旧版文件错误、源文件完整性、Markdown/HTML 报告、原生修订接受/拒绝校验、性能烟测。测试文档由 [tests/generate_test_data.py](tests/generate_test_data.py) 确定性生成。

真实 Word 独立验收的步骤和结果见 [docs/WORD_VALIDATION.md](docs/WORD_VALIDATION.md)。Word 仅用于人工验收，不是运行时依赖。

## 隐私与安全

- 全部处理在本地进程内完成；代码不包含 HTTP 客户端、遥测、自动更新或登录逻辑。
- 程序不驻留后台，不注册开机启动项，不写系统服务。
- 源 DOCX 以 `FileAccess.Read` + 只读方式打开；原生导出前检查输出路径不能等于任一源文件。测试会比较比较前后源文件 SHA-256。
- 崩溃时仅在本机 `%LocalAppData%\PaperDiff\crash.log` 写入异常堆栈（不含文档内容），便于排查；不会上传。
- 原生修订文档中会写入作者名 `PaperDiff`，不包含 Windows 用户名；如需其他作者标识可修改实现或联系我们扩展设置。

## 第三方组件与许可证

| 组件 | 用途 | 许可证 |
|---|---|---|
| [DocumentFormat.OpenXml SDK](https://github.com/dotnet/Open-XML-SDK) | DOCX 解析 | MIT |
| [Docxodus](https://github.com/JSv4/Docxodus) | Word 原生 Track Changes 生成/接受/拒绝 | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp)（经 Docxodus 依赖） | 图像/导出基础 | MIT（Skia 部分 BSD-3-Clause） |
| [.NET Runtime](https://github.com/dotnet/runtime)（自包含发布） | 运行时 | MIT |
| xUnit / Microsoft.NET.Test.Sdk | 仅测试，不随发行版分发 | MIT/Apache-2.0 等 |

调研项目 [WinMerge](https://github.com/WinMerge/winmerge) 为 GPLv2，本项目只参考其交互理念，未复制其代码。其余参考项目与许可证评估见 [docs/RESEARCH.md](docs/RESEARCH.md) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

## 参与贡献与安全

- 开发、测试、提交规范见 [CONTRIBUTING.md](CONTRIBUTING.md)。
- 社区行为规范见 [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)。
- 安全问题请按 [SECURITY.md](SECURITY.md) 私密报告，不要在公开 issue 披露利用细节。
- 版本变更记录见 [CHANGELOG.md](CHANGELOG.md)。
- 请不要在公开 issue 中上传真实未发表论文、个人信息或密钥；请提供最小化脱敏复现文件。

## 许可证

PaperDiff 源码、文档、测试夹具与截图采用 MIT License，除非文件内另有说明，见 [LICENSE](LICENSE)。第三方组件保留各自许可证，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
