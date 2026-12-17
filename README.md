# DavissionUndistortion —— 去畸变（UndistortionV2）

> **本分支 `v2` = UndistortionV2 版本**：在 V1 TensorRT 推理的基础上，把 12 个矩阵收敛为
> **UDR2 配方（`.bin` 内嵌紧凑表）**，新增 Session/Recipe 两层模型、可复用的四页 WPF 控件和
> 共享运行资源（常驻 TRT 实例 + 紧凑表资产缓存）。单像素结果与 V1 TRT 严格一致。
>
> **版本索引**：本仓库 `main` 分支只维护版本分支说明与上传规则
> （<https://github.com/montensorrt/DavissionUndistortion/blob/main/README.md>）。
> GPU V1 在 **`v1`** 分支（原 `main`，标签 `26453` / `v1-26513`）；CPU 在 **`cpu-v0`** 分支
> （标签 `26452`）；本分支是 **`v2`**，标签 `26513`。
>
> 本分支是 `Algorithms\undistortionV2` 的**白名单快照，单向同步**：真值源在工程目录，
> 改本仓库不会回流。目录规则见 [`UPLOAD_RULES.md`](UPLOAD_RULES.md)。
>
> **`26513` 标签说明**：`26513` 原指向 V1 GPU 的 batch 同步提交；按本次分支整理要求改指 V2，
> 原 V1 同步点保留为标签 `v1-26513`。

| 项 | 值 |
|---|---|
| 分支 | `v2`（UndistortionV2）· `v1`（GPU V1）· `cpu-v0`（CPU）· `main`（版本索引） |
| 标签 | `26513`（V2 附注标签；V1 原标签为 `v1-26513`） |
| 业务文件 | **74** 个（仓库文件共 **76** 个）/ 约 **0.7 MB** |
| 交付物 | `undist_api_v2.dll`（C ABI，98,816 B）+ `Undistortion.Contracts/Inference/Pipe/GUI`（.NET 8）+ `GUI.App` / `Test` / `Tools` |
| 运行时依赖 | TensorRT **10.14.1** / CUDA **12.8** / VC++ 2015-2022 x64 / .NET 8；OpenCvSharp 走 NuGet（不需要 cuDNN） |
| 验收 | V2 对 V1 TRT 40 图严格档 **0 差异**；V1 CPU 历史容差档 max=1 / PSNR 99.47 dB；共享实例批量首图复用 PASS |
| 数据 | **不随仓库提供**：`data/recipes/`、`botong25` 矩阵、`data/test` 测试图均需自备/现场生成 |

## 版本定位（与其它分支的区别）

| 维度 | `cpu-v0`（CPU） | `v1`（GPU V1） | `v2`（本分支） |
|---|---|---|---|
| 源码目录 | `Algorithms\undistortion_standaloneV0` | `Algorithms\undistortion` | `Algorithms\undistortionV2` |
| 推理实现 | AVX2 + FMA CPU | TensorRT 10.14 + CUDA 12.8 | TensorRT 10.14 + CUDA 12.8（算法与 V1 同源） |
| 运行期参数 | 12 个矩阵目录 | `UndistortionConfig`：矩阵目录 + 宽高 + DeviceId | `UndistortionConfig`：紧凑表 TablePack + 宽高 + DeviceId |
| 持久化 | 矩阵目录 | 无配方；每次从矩阵目录初始化 | UDR2 `.bin`（metadata + UNDT 紧凑表），表只加载不重新生成 |
| 上层形态 | C++ 测试/基准 + C# 示例 | Test/Tools/ATVTest，无 GUI | Contracts/Session/Recipe + Pipe + 四页 WPF 控件 + GUI.App |
| 批量 | 工具脚本 | Tools batch（递归/保持结构/中括号改名） | GUI 批量 + Tools verify/batch；可选参考比对与 JSON/CSV 报告 |
| 引擎/资产复用 | — | 交付层引擎缓存关闭 | 共享常驻 TRT 实例 + 紧凑表资产缓存；有前序实例时批量首图直接复用 |
| 数值验收 | 40 图 bit-exact | 40 图最大 ±1 LSB | 对 V1 TRT 40 图 0 差异；对 V1 CPU 历史档 4914 点、max=1 |

更完整的版本时间线、标签和文件说明见 `main` 分支的
[README](https://github.com/montensorrt/DavissionUndistortion/blob/main/README.md) 与
[VERSION_HISTORY](https://github.com/montensorrt/DavissionUndistortion/blob/main/VERSION_HISTORY.md)。

## 快照统计（本次同步实测）

| 项 | 值 |
|---|---|
| 仓库文件总数 | **76**（业务 74 + 根自述 `UPLOAD_RULES.md`、`.gitattributes`） |
| 体积 | 约 **0.7 MB**（`git ls-files` 量级；最大单文件 175,857 B） |
| C# | 7 个项目 / 44 文件（源码 + csproj + props/sln + `thirdpart` DLL/README） |
| 原生 | `trt/` 7 文件（CMake + 3 头 + 3 源） |
| 文档 | 4 份 HTML（UNDIST-201~204）+ 10 个实测数据文件 |
| 脚本 | `scripts/` 6 个 `.ps1` |
| 需求留档 | `prompt/v2.md` 1 个 |
| 交付快照 | `csharp/thirdpart/undist_api_v2.dll`（98,816 B） |
| 最大单文件 | `document/UNDIST-201-*.html` = 175,857 B |
| 同步时间 | 2026-12-17 |

**已排除**：`trt/build/`（构建产物 + 引擎缓存）、`csharp/**/bin|obj|output`、`data/`（配方/矩阵/测试图/UI 状态）、
`prompt/github.md`（上传指令）、`document/data/preview/`。逐项规则见 [`UPLOAD_RULES.md`](UPLOAD_RULES.md)。

---

## 工程 README（原文）
### UndistortionV2 实施说明（UNDIST-201 / 203）


本目录是按 [`document/UNDIST-201`](document/UNDIST-201-去畸变UndistortionV2_紧凑表配方与GUI重构设计_20261217.html)
落地的 V2 实现，并已按
[`document/UNDIST-203`](document/UNDIST-203-去畸变UndistortionV2_实例共用与共享表资产缓存_20261217.html)
加入共享常驻实例与紧凑表资产缓存；GUI 参数回填问题分析与修复见
[`document/UNDIST-204`](document/UNDIST-204-去畸变UndistortionV2_GUI参数回填问题分析与修复_20261217.html)。
V1（`Algorithms/undistortion`）保持不变，作为算法回归基线。

## 1. 实现范围

- **原生**：`undist_build_table_pack`（12 矩阵 → UNDT 紧凑表）、`undist_create_from_table_pack`（只从紧凑表初始化 TRT）、
  `undist_process` 等；V2 运行期不再用矩阵目录初始化。输出 DLL：`undist_api_v2.dll`。
- **C# 算法层**：`UndistortionConfig` 改为 `TablePack + Width + Height + DeviceId`；新增 `UndistortionTableBuilder`。
- **配方层**：`UndistortionRecipe` / UDR2 `.bin` Codec / 实例化 `UndistortionSession` / 校验与就绪度。
- **管道**：单图调试、冻结配方批量测试、严格与 V1 历史容差两档比对、JSON/CSV 报告、失败现场保留的 tmp 运行目录。
- **共享运行资源**：`UndistortionRunResources` 跨调试/批量/管道/控件共享常驻 TRT 实例，并按表 SHA 共享紧凑表资产缓存；
  批量第一张图在前序已建立实例时直接复用，不重建引擎、不重做 240 MiB 表校验。
- **GUI**：完整工作区控件（左图像 + 右侧四页 + 工具栏/状态/悬浮日志）、四个页面、注入 Session 的 `GUI.App`；
  工作区默认持有共享资源，也支持宿主注入同一实例以跨控件共用。
- **CLI**：`Undistortion.Test`（构建配方/单图/UDR2 契约/批量/共享复用验收入口）、`Undistortion.Tools`（verify 与保留 V1 中括号改名的 batch）。

设计细节、决策记录和验收标准见设计文档；本轮实测结果见
[`document/UNDIST-202`](document/UNDIST-202-去畸变UndistortionV2_实现与算法验收报告_20261217.html)，
共享实例/表资产缓存的实现与验收见
[`document/UNDIST-203`](document/UNDIST-203-去畸变UndistortionV2_实例共用与共享表资产缓存_20261217.html)。

## 2. 构建

前置：Windows x64、.NET 8、VS2022/MSVC、CUDA 12.8、TensorRT 10.14、OpenCV 仅用于 C# 图像 I/O（NuGet OpenCvSharp）。

```powershell
# 1) 原生 DLL（undist_api_v2.dll）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Algorithms\undistortionV2\scripts\build_native.ps1

# 2) 全部 C# 项目
dotnet build Algorithms\undistortionV2\csharp\Undistortion.sln -c Release
```

可执行文件：

```text
Algorithms\undistortionV2\csharp\Undistortion.GUI.App\bin\Release\net8.0-windows\Undistortion.GUI.App.exe
Algorithms\undistortionV2\csharp\Undistortion.Test\bin\Release\net8.0\Undistortion.Test.exe
Algorithms\undistortionV2\csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe
```

部署时保留 `undist_api_v2.dll` 与 GUI 输出目录在一起；CUDA/TensorRT 运行库由机器环境提供。

## 3. 第一次使用

GUI 启动后是空草稿，不会自动加载上次配方。四种页面的顺序是：加载配方 → 去畸变调试 → 导出配方 → 批量测试。

1. **加载配方**：
   - 选 `.bin`：后台读取，UI 线程替换草稿，不初始化 TRT；
   - 或选矩阵目录，填写 Width/Height，构建紧凑表并载入草稿。
2. **去畸变调试**：选一张无损灰度图（bmp/png/tif/tiff），确认 DeviceId（会写回草稿），运行并查看左侧原图/结果和耗时。
   调试会建立/复用共享的常驻 TRT 实例与表资产缓存；之后进入批量测试时，第一张图会直接复用该实例。
3. **导出配方**：填写 ProductModel/Notes，选择路径；导出是 GUI 唯一的 `.bin` 写盘出口。
4. **批量测试**：单独加载冻结 `.bin`，填图像根目录、必须的输出目录、可选参考目录，选择严格/历史容差档后预检、执行。
   不填参考目录时不产生参考 PASS/FAIL。用于批量输出的图像会按相对目录/原文件名写盘。
   如果前面已经调试/预热过同一表，批量第一张图直接复用常驻实例；如果直接批量且尚无实例，第一张图创建一次，后续图像全部复用。

本工作区已生成一个可直接加载的本地配方（未入库，见 `.gitignore`）：

```text
Algorithms/undistortionV2/data/recipes/botong25_5120x4096.bin
大小:      251,658,815 B（表体 251,658,304 B，另有 88 B UDR2 头与 metadata）
表 SHA256: 843fd6e051ff18f83cd3d09b1b9ff58b4de75784a98ab83a3206be1757d70036
```

如果该文件不存在，可用下面的 Test 命令或 GUI“从矩阵目录新建”重新生成：

```powershell
$test = "Algorithms\undistortionV2\csharp\Undistortion.Test\bin\Release\net8.0\Undistortion.Test.exe"
& $test recipe --matrix "Algorithms\undistortion_standaloneV0\botong25" `
               --width 5120 --height 4096 --device 0 `
               --out "Algorithms\undistortionV2\data\recipes\botong25_5120x4096.bin" `
               --temp "Algorithms\undistortionV2\data\tmp"
```

## 4. 命令行入口

```powershell
# 构建 UDR2 配方 / UDR2 契约（round-trip、错误 magic、损坏表包）
$test = "Algorithms\undistortionV2\csharp\Undistortion.Test\bin\Release\net8.0\Undistortion.Test.exe"
& $test recipe --matrix <矩阵目录> --width 5120 --height 4096 --out <配方.bin> --temp <tmp>
& $test contract --matrix <矩阵目录> --width 5120 --height 4096 --out <配方.bin> --temp <tmp>

# 单图
& $test run --recipe <配方.bin> --image <图.bmp> --out <结果.bmp> --temp <tmp>

# 批量验收；--profile strict|legacy
& $test verify --recipe <配方.bin> --raw <原始图像目录> --ref <参考目录> --out <输出目录> `
              --profile strict --temp <tmp>

# 共享实例/表资产缓存验证：调试先建立实例，批量第一张图必须直接复用
& $test reuse --recipe <配方.bin> --image <单图.bmp> --raw <至少2张图的目录> --out <输出目录> `
              --json <reuse-summary.json> --temp <tmp>

# 离线验证工具；batch 保留 V1 的中括号生产改名语义
$tools = "Algorithms\undistortionV2\csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
& $tools verify --recipe <配方.bin> --raw <图像目录> --ref <参考目录> --out <输出目录> --profile strict
& $tools batch --recipe <配方.bin> --raw <图像目录> --out <输出目录> --pattern *.bmp --ext .png --name-bracket 4
```

关于命名：GUI 批量测试保持相对目录与原文件名；Tools `batch` 保留 V1 的生产改名规则。这是两套有意分开的页面/CLI 语义。

## 5. 数据与 tmp

```text
Algorithms/undistortionV2/data/
├─ recipes/      # 默认配方目录（*.bin 不入库）
├─ tmp/          # 运行期临时目录
│  └─ runs/<yyyyMMdd-HHmmss-xxxxxx>/
└─ settings.json # 仅 UI 状态（窗口、页签、最近路径/表单默认值）
```

- 每次调试/批量运行一个独立 `runs/<id>` 目录；**成功自动删除，失败/取消保留**，保留目录有 `run.json` 和 `logs.txt`。
- 工具栏“清空 tmp”只删除可识别的运行目录；应用启动时会清理超过 7 天的旧运行目录。
- 批量的用户输出目录、导出的配方、另存结果不属于 tmp。导出原子替换使用的同目录 `.tmp` 文件会在导出结束时消失。
- Session 的状态只存在内存，关闭应用不自动保存草稿；界面关闭时只保存 settings.json。

### 5.1 参数记忆与回填（UNDIST-204 修复）

- 修复前 `UndistortionUiState.Save` 用 camelCase 序列化，而 `Load` 使用未配置命名策略的反序列化，
  导致 `settings.json` 所有字段都落回默认值：重启后窗口、页签、配方路径、矩阵目录、导入宽高、
  调试图像、导出路径和批量页路径等全部丢失。
- 现统一使用同一套 `JsonSerializerOptions`（camelCase + 大小写不敏感）读写；启动顺序为
  `settings.json → UndistortionUiState → 各页面 ApplyState → 控件`，关闭时 `Closing/Unloaded → CaptureState → 写盘`。
- `document/data/accept_gui_state_smoke.txt` 记录回归结果；`GUI.App.exe --smoke-state` 会写入全部字段、
  构造工作区并回填、重新保存后逐字段比对。
- 会恢复：窗口/页签/日志显隐；最近配方路径、矩阵目录与导入宽高；调试图像路径；导出路径；
  批量配方路径、图像根/输出根/参考根、比对档位及表单项默认值。
- 不会自动恢复：当前配方草稿内容（含 DeviceId、ProductModel、Notes、紧凑表）、批量已加载的冻结配方、
  当前调试结果。启动后仍需点击“加载到草稿/加载配方”；这是 UNDIST-201 的明确边界，不是回填遗漏。
- 旧版本错误写出的 `settings.json` 无法恢复历史字段；升级后首次使用需重新填写一次，之后正常记忆。

## 6. 已执行的验证

可复现验收（重新生成同机 V1 TRT 基线、严格/历史两档、UDR2 契约、共享实例复用、GUI smoke，并把报告复制到 `document/data`）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Algorithms\undistortionV2\scripts\run_acceptance.ps1
```

2026-12-17，本机 NVIDIA GeForce RTX 5060 Laptop GPU / TensorRT 10.14.1 / CUDA 12.8.61：

| 验证 | 结果 |
|---|---|
| 全原生 + C# 解决方案构建 | 0 warning / 0 error |
| V1/V2 单图探针 | max=0、diff=0 |
| V2 对 **V1 TRT**，40 图，严格档 | **PASS**：差异 0 / 838,860,800 像素，max=0，≥2=0 |
| V2 对 **V1 CPU**，40 图，历史容差档 | **PASS**：差异 4914，max=1，ratio=5.858e-6，≥2=0，PSNR min 99.472 dB |
| UDR2 contract（round-trip / bad magic / bad table） | PASS |
| 共享实例/表资产缓存（2 图，调试后批量） | **PASS**：engine create=1、reuse=1，批量第一张图 reuse=true；表资产 miss=1、hit≥1 |
| 失败场景 tmp 保留 | 处理失败后保留 `run.json` / `logs.txt`；exit=1 |
| Tools batch（2 图） | PASS |
| GUI `--smoke`（窗口 + 加载配方） | PASS |
| GUI `--smoke-headless`（构造四页控件） | PASS |
| GUI `--smoke-state`（15 个 UI 状态字段回填 + 再保存） | **PASS**：`state-ok`，路径与默认值均保留 |

严格档的算法结论：V2 使用 V1 同源计算的紧凑表，并通过表包直接初始化；在相同 CUDA/TensorRT 环境下，40 图与 V1 TRT **逐像素完全相同**，
证明本次表持久化/加载改造没有改变单像素结果。

> V1 TRT 基线已在同机重新生成（40 图），V2 与 V1 CPU 的历史容差数值也与 V1 文档记录一致。
> 详细指标、哈希与命令见 UNDIST-202 / UNDIST-203 / UNDIST-204 报告及 `document/data/` 下的证据
> （含 `accept_reuse_summary.json`、`accept_reuse_batch_report.json` 与 `accept_gui_state_smoke.txt`）。

## 7. 已知限制 / 与设计基线有关的说明

- **一份配方一套表**；不同机型/镜头/分辨率需要不同配方。表变体固定 F、单通道。
- **DeviceId 在配方中**；调试页修改写回草稿，导出后固化；批量只读其冻结值，不提供运行时覆盖。
- **配方不压缩**；5120×4096 的 UDR2 文件为 251,658,815 B（约 240.0 MiB）。源矩阵不进配方，配方不含源矩阵路径。
- **运行时无矩阵目录**：矩阵目录只在导入构建表时读取。
- **V2 原生表加载**将 UNDT 数组复制到 host 的 `Tables` 再上传显存；这是相对设计建议“直接视图”保守实现，单像素不受影响，
  代价是初始化时多一份约 240 MiB 的 host 临时内存。该点可在后续性能阶段优化。
- **引擎/表资产缓存**：V2 进程内共享一个 `UndistortionRunResources`（工作区默认持有，宿主可注入共享）。同一
  表 SHA + 宽高 + DeviceId 复用常驻 TRT 实例；紧凑表资产按表 SHA 缓存，不重复做 SHA/索引扫描。
  换表/换宽高/换 DeviceId 时重建；批处理结束后实例保留供后续页面/批次复用，工作区或宿主释放时销毁。
  加载配方仍不自动初始化 TRT：若批量是首个操作且此前没有调试/预热，第一张图会创建一次，后续全部复用；
  可用 `UndistortionRunResources.WarmUp(recipe)` 显式预热以让批量的第一张图直接复用。
- **并发**：同一共享资源串行使用；批处理在整个批处理期间持有运行锁，调试/其它管道会排队等待当前批次结束。
- **GUI 自动化**只做构造/窗口显示/加载配方 smoke；算法一致性通过 Test/Pipe 的 40 图严格/历史回归验证，未复刻 V1 的点击流自动化。
- GUI 输入/输出采用无损格式（bmp/png/tif/tiff）；不支持 JPEG 作为批量测试默认格式。
- GUI 批量测试要求输出目录；Tools `verify` 同样要求 `--out`，不提供“无输出只比对”的旧 CLI 分支。
- Tools 保留 V1 中括号改名 batch；GUI 批量永远保持原文件名。
- V1 未修改；两代原生 DLL 名称与 ABI 独立，不能混用同一套 `UndistortionConfig`。
