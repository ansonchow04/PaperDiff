# 性能与资源测量

## 1. 测试环境

| 项 | 值 |
|---|---|
| OS | Windows 11 10.0.26300 |
| CPU | Intel Core i9-12900H（14 核 / 20 线程） |
| 内存 | 16 GB |
| 显示缩放 | 125% |
| 构建 | .NET SDK 10.0.404 / Runtime 10.0.15，Release |
| 发布方式 | `win-x64` 自包含单文件，压缩，含原生 SkiaSharp |
| 测量日期 | 2026-11-30 |

数字是**本机实测**，不是性能承诺。后台程序、杀毒扫描、Word COM 残留进程会影响结果。

## 2. 便携单文件与启动

发布命令见 `scripts/build.ps1`。产物：

- `PaperDiff.exe`：71,778,568 字节（约 68.5 MiB）。
- 发布目录去除 PDB 后只保留可执行文件。

启动测量：带 125% DPI 的桌面，轮询 `MainWindowHandle != 0`。

| 场景 | 结果 |
|---|---|
| 冷启动（首次，单文件原生依赖解压） | 1,675 ms |
| 暖启动 | 947–1,018 ms |
| 早期硬件渲染版本冷启动 | 1,350 ms |

结论：冷/暖启动均低于 2 秒目标，但冷启动已接近上限。若用户机器开启实时防护，首次解压可能更慢。

## 3. 空闲内存

启动后等待约 5 秒，无文档加载，无用户操作：

| 指标 | 结果 |
|---|---|
| Working Set | 204–207 MB |
| Private Bytes | 116 MB |
| Peak Working Set | 204–207 MB |
| 线程数 | 22 |
| 托管堆（比较时的报告值） | 约 12–19 MB |

**未达到最初“空闲内存 < 100 MB”的目标。** 原因：

- WPF + .NET 自包含运行时本身有较大的原生/共享内存基线。
- 即使设置 `RenderOptions.ProcessRenderMode = SoftwareOnly`，WPF/Windows 仍加载部分 D3D/图形驱动模块；这些模块会计入 Working Set。
- 单文件发布包含并映射 .NET/Skia 等原生依赖。
- 托管堆很小，说明差异算法本身不是内存大头；主要成本在 UI 运行时。

已尝试的优化：

- `RenderOptions.ProcessRenderMode = SoftwareOnly`：Working Set 从约 293–366 MB 降到约 204 MB。
- Release 关闭并发 GC：降低后台 GC 线程与峰值；对本项目短生命周期比较影响很小。
- 单文件压缩：减小磁盘体积，不改变运行时内存。
- 不启用 WPF trimming（WPF 不支持完整裁剪），避免破坏反射/XAML。
- 单一虚拟化列表：不创建所有段落视觉树；长文档只实现可见行。

未达到目标的原因和结果已如实记录，没有将“<100 MB”写成已验证承诺。

## 4. 比较耗时

### 4.1 综合论文样例

31 个块，550/620 词，含表格、图片、公式、脚注、域、移动。

```text
第 1 次: 462.5 ms（JIT/首次路径）
第 2 次:  79.8 ms
第 3 次:  79.9 ms
第 4 次: 127.6 ms
第 5 次: 122.8 ms
预热后范围：约 80–128 ms
```

### 4.2 30 页近似夹具

`perf_old/new.docx`：约 280 段，8 个章节 + 40 条参考文献，32 处修改。

```text
第 1 次: 611.5 ms
第 2 次: 395.2 ms
第 3 次: 235.6 ms
第 4 次: 206.6 ms
第 5 次: 206.8 ms
预热后范围：约 207–395 ms
```

结论：核心比较远低于“30 页 < 3 秒”的初步目标。GUI 的单次比较状态栏观察值约 430 ms（含界面准备），仍低于 3 秒。

### 4.3 说明

- 上述耗时包含 DOCX 解析、段落对齐、token diff、表格/对象比较、结果模型构建，不包含 GUI 视觉树创建与渲染。
- 首次路径包含 JIT；不同机器可能相差数倍。
- 测试文档是合成 DOCX，XML 结构比真实投稿论文简单；真实文档的复杂样式/图表可能更慢。

## 5. 复现命令

```powershell
# 生成测试文档
python tests/generate_test_data.py

# Release 核心性能（CLI）
dotnet build src/PaperDiff.Cli/PaperDiff.Cli.csproj -c Release
src\PaperDiff.Cli\bin\Release\net10.0\PaperDiff.Cli.exe benchmark `
  tests\TestData\perf_old.docx tests\TestData\perf_new.docx --iterations 5

# 启动/内存（PowerShell）
$exe = "dist\PaperDiff-win-x64\PaperDiff.exe"
$p = Start-Process $exe -PassThru
# 轮询 MainWindowHandle 计时后：
Get-Process -Id $p.Id | Select-Object WorkingSet64,PrivateMemorySize64,PeakWorkingSet64
```

## 6. 结论与后续优化方向

- 启动、普通/长文档比较达到初步目标。
- 空闲内存未达到 <100 MB；这是当前 WPF 自包含路线的实际结果。
- 若未来必须接近 100 MB，可考虑：
  1. WinForms/Win32 原生 UI 或更轻的 UI 工具包；
  2. 不以自包含单文件发布，改用精简框架依赖 + 安装器；
  3. 缩减第三方依赖（例如将原生修订导出拆成独立可选进程/工具）；
  4. 使用 Windows 共享运行时并做更严格的渲染/缓存裁剪。
- 这些都需要重新评估兼容性、便携性与维护成本，当前版本未采用。
