# 规则说明

本文件是 `montensorrt/DavissionUndistortion` 仓库 **`v1` 分支（GPU V1 版本，原 `main`）** 的上传边界与核验口径。
仓库整理后，`main` 分支只维护版本索引与上传规则；V2 在 `v2` 分支，CPU 在 `cpu-v0` 分支。
基线来自 `Algorithms\masktoolV0\document\MaskTool_上传GitHub规则与逻辑_V2.html`
（GOLDENLINE 白名单机制 + MaskTool 规则 1~6），按本工程目录结构做最小必要替换。

| 项 | 值 |
|---|---|
| 真值源 | `<工作区>\Algorithms\undistortion`（**不是** git 仓库，单向同步） |
| 目标仓库 | `https://github.com/montensorrt/DavissionUndistortion.git` |
| 目标分支 | `v1`（**GPU V1**：TensorRT + CUDA 推理；V2 在 `v2`，CPU 在 `cpu-v0`，`main` 仅版本索引） |
| 目标标签 | `v1-26513`（附注标签，保留原 V1 的 `26513` 同步点；`26513` 现指向 V2；首版 GPU 快照为 `26453`） |
| 同步方向 | **单向**：工程目录 → 仓库。改代码改工程目录，别改仓库后指望下次同步保留 |
| 仓库根 | 对应 `Algorithms\undistortion\` 这一层（不是 `csharp\`） |

---

## 规则 1 —— 屏蔽路径（按目录名匹配，任何层级生效）

遍历时直接剪枝，不进入以下目录：

```text
trt/build/            # CMake/Ninja 产物 + 引擎缓存（本机实测 29 文件 / 8 MB）
trt/build-*/  trt/out/
csharp/**/bin/  csharp/**/obj/  csharp/**/output/  csharp/.vs/
document/data/preview/            # 大图预览（实测 1 文件 / 20 MB）
bin/  obj/  .vs/  out/  dist/  build/  publish/  _out/  _logs/  __pycache__/
node_modules/  .mimocode/  .zcode/  .tmp_strip/  .vscode/  tu/
```

| 目录 | 文件数 | 体积 | 理由 |
|---|---:|---:|---|
| `trt/build/` | 29 | 8 MB | 构建产物 + 引擎缓存（`.engine` 绑定 GPU 架构与 TRT 版本，可再生） |
| `document/data/preview/` | 1 | 20 MB | 预览大图，属运行期产物 |
| `csharp/**/bin`、`obj`、`output` | 白名单排除 | — | `.gitignore` 与提交清单双重排除 |

> **注意**：`obj/` 会被 .NET 还原/构建**自动写回**。提交前必须用显式文件清单对拍，
> 不能凭“我刚才看过了”。

---

## 规则 2 —— 工程根白名单

`Algorithms\undistortion` 根下只取这 7 类：

| 条目 | 取什么 | 理由 |
|---|---|---|
| `README.md` | 工程自述（本次加“仓库说明 + GPU 版本”头部） | 第一入口 |
| `.gitignore` | 排除规则 | 第二道保险 |
| `csharp/` | 4 个 C# 项目 + `thirdpart/undist_api.dll` + `document/`（3 份 HTML） | 交付层 |
| `trt/` | `CMakeLists.txt` + `include/` 3 + `src/` 3 + `tests/` 1 | 原生库源码（**不含 build/**） |
| `scripts/` | 7 个 `.ps1` + 1 个 `.py` | 构建/测试/验收/批处理 |
| `tools/` | 3 个 `.py` | 批处理校验/对比/出图 |
| `document/` | 101~105 HTML + `assets/` 4 图 + `data/` 8 份实测数据 | 设计与验收产出 |
| `prompt/` | `deploy_api.md`、`安装包.md`、`方案分析梳理.md`、`测试统计耗时.md`、`测试.md` | 需求原文留档（`github.md` 除外） |

### 规则 3 —— 逐类白名单（等价于逐文件）

| 路径 | 文件 | 说明 |
|---|---|---|
| `csharp/Undistortion.Inference/` | `Undistorter.cs`、`UndistortionConfig.cs`、`UndistortionInfo.cs`、`UndistortionException.cs`、`NativeMethods.cs`、`Undistortion.Inference.csproj` | 5 源 + 1 工程 |
| `csharp/Undistortion.Test/` | `Program.cs`、`Undistortion.Test.csproj` | 最小调用链 |
| `csharp/Undistortion.Tools/` | `Program.cs`、`ImageComparer.cs`、`BatchRunner.cs`、`Undistortion.Tools.csproj` | 验收 + 批处理工具 |
| `csharp/Undistortion.ATVTest/` | `Program.cs`、`Undistortion.ATVTest.csproj` | ATV 锡球批量测试 |
| `csharp/thirdpart/` | `undist_api.dll`（88,064 B）、`README.md` | **交付快照**，客户端不编译也能跑 |
| `csharp/document/` | `UNDIST-106/107/108-*.html` | C# 侧文档 |
| `csharp/` | `Directory.Build.props`、`Undistortion.sln` | 公共属性 + 解决方案 |
| `trt/include/` | `undist_api.h`、`undist_engine.h`、`undist_tables.h` | C ABI + 引擎 + 表 |
| `trt/src/` | `undist_api.cpp`、`undist_engine.cpp`、`undist_tables.cpp` | 实现 |
| `trt/tests/` | `test_undist_api.cpp` | 原生四口径验收程序 |
| `scripts/` | `_env.ps1`、`build_native.ps1`、`link_matrix.ps1`、`run_test.ps1`、`run_verify.ps1`、`run_acceptance.ps1`、`run_batch.ps1`、`undist_batch.py` | 8 个 |
| `tools/` | `check_batch_output.py`、`crosscheck_batch.py`、`make_before_after.py` | 3 个 |
| `document/` | `UNDIST-101~105-*.html`、`assets/*.jpg` ×4、`data/*.json|csv` ×8 | 17 个 |

**为什么 `thirdpart/undist_api.dll` 要入库**：客户端没有 VS/CMake/CUDA SDK，
靠这一个 88 KB 的文件就能跑；`trt/build/` 里的同名产物反而不入库（可重建、且含缓存）。

---

## 规则 4 —— 其余一律不传

| 条目 | 体积 | 排除理由 |
|---|---:|---|
| `trt/build/`（含 `cache/*.engine`） | 8 MB | 规则 1：构建产物 + 引擎缓存 |
| `document/data/preview/sample_pinned.bmp` | 20 MB | 规则 1：预览大图 |
| `prompt/github.md` | 1,108 B | 规则 5：上传指令，正文含**凭据文件路径**，不入库 |
| `csharp/**/bin|obj|output` | — | 规则 1：构建产物 |
| 工作区级 `dataset/`、`document/`、`github/` | — | 不在本工程根下，天然不遍历 |

---

## 规则 5 —— 凭据红线（硬规则，无例外）

- 令牌来源：V1 的 `26513` 同步使用环境变量 `GITHUB_TOKEN`（仅注入推送进程、不落盘）；
  首版 `26453` 使用**工作区级** `github\person-access-token.md`（**不在本工程目录内**，天然不被遍历）；
- 令牌**只允许**出现在推送命令的进程参数里（`http.extraheader`），用完即失效于进程；
  **不得**写入 `.git/config`、不得写进任何文件、不得进提交历史；
- 推送使用 `-c credential.helper=` 关闭凭据缓存，避免被 Windows 凭据管理器留存；
- 推完自检：`git remote -v` 不应含令牌；`git config -l | findstr -i token` 应为空；
- 本工程 `.gitignore` 已包含 `*access-token*`、`*access_token*`、`*secret*`、`.env*` 作为第二道保险。

---

## 规则 6 —— 变更记录纪律

- 每次同步在仓库根 `README.md` 的“快照统计”块里更新文件数/体积/时间；
- 同步记录：`26453`（首版 GPU 快照）、`26513`（batch + ATVTest + tools，2026-12-17）；
- 标签只在**内容冻结**时打；按 2026-12-17 分支整理要求，`26513` 改指 `v2`，原 V1 同步点保留为 `v1-26513`；
  除此之外不移动既有标签；
- 修复记录写进工程 `document/` 的文档，不要只写在提交信息里。

---

## 上传逻辑（五步）

```text
[1/5] 白名单枚举     按规则 2/3 列出文件（本次 64 个业务文件）
[2/5] 逐文件比对     以上一版 v1（旧 main）为基线 → 增量（本次 14 个新增 + 2 个修改 + 仓库自述刷新）
[3/5] 敏感信息体检   凭据 0；本机绝对路径仅出现在 document/data/*.json 的实测记录与 ATVTest 默认矩阵路径里（见下）
[4/5] 逐字节复制     复制到临时目录（不放工程目录，工程目录不建 .git）
[5/5] 写自述文件     README.md（仓库说明 + GPU 版本）/ UPLOAD_RULES.md / .gitattributes
```

推送（令牌只在第 2 条命令里出现，不落盘）：

```powershell
# 0) 在临时目录准备发布仓库（工程目录不建 .git）
git init -b main
git add -A
git commit -m "feat(gpu): 同步 batch 批处理、ATVTest 与校验工具（26513）"
git remote add origin https://github.com/montensorrt/DavissionUndistortion.git

# 1) 推送 V1 分支
git -c credential.helper= -c http.extraheader="AUTHORIZATION: basic <base64(x-access-token:TOKEN)>" push -u origin v1

# 2) 打附注标签（V1 同步点；原 26513 标签已按分支整理要求改指 V2）
git tag -a v1-26513 -m "Undistortion V1 同步 · 原 26513（GPU 版本 / TensorRT 10.14 + CUDA 12.8；batch + ATVTest + tools）"
git -c credential.helper= -c http.extraheader="AUTHORIZATION: basic <同上>" push origin v1-26513
```

---

## 核验清单（提交前 / 推送后）

| # | 检查点 | 判据 | 本次实测 |
|---|---|---|---|
| 1 | 业务文件数 | 64 | ✅ 64 |
| 2 | 业务体积 | ≈3.3 MB | ✅ 约 3.3 MB（66 文件） |
| 3 | 无排除路径混入 | `git status --porcelain` 不出现 `trt/build`、`preview`、`bin/`、`obj/` | ✅ |
| 4 | 凭据 0 | 文件名/内容扫描无 `ghp_`、`PRIVATE KEY`、`token=` | ✅ |
| 5 | 无二进制大件 | 最大文件 `*.jpg` 755,137 B；`undist_api.dll` 88,064 B | ✅ |
| 6 | 仓库根自述 | `README.md` + `UPLOAD_RULES.md` + `.gitignore` + `.gitattributes` | ✅ 4 件 |
| 7 | 分支/标签 | `v1` + 附注标签 `v1-26513`（`26513` 现已指向 V2） | ✅（推送后核对） |

### 已知但不阻断的事项

- `document/data/*.json` 的实测记录里含**本机绝对路径**（`E:\algrithm\project\botong\davissionNew\...`）。
  这是测量证据的一部分（记录当时的数据目录），不含凭据；如需脱敏可改为相对路径后重新同步。
- `csharp/Undistortion.ATVTest/Program.cs` 的默认矩阵目录保留了本机绝对路径
  （`E:\algrithm\project\botong\davissionNew\Algorithms\undistortion_standaloneV0\botong25`），
  运行时可传 `--matrix` 覆盖；不含凭据，不影响构建。
- 文档文件名保留历史编号 `UndistortionV1`（101~104），与目录名 `undistortion` 不一致，属历史命名，不影响构建。
