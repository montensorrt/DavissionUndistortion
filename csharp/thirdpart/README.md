# thirdpart —— 我们自己生成的原生库

本目录**只放**「由本仓库构建产出、需要随交付一起走」的原生二进制。
第三方运行时（TensorRT / CUDA / OpenCvSharp）**不放这里**，按下表分三类获取。

## 依赖三分类

| 类别 | 依赖 | 获取方式 | 落点 |
|---|---|---|---|
| ① 系统安装 | TensorRT **10.14.1.48**、CUDA **12.8**、VC++ 2015-2022 x64 运行时 | 官方安装包装到系统，配 `PATH` | 系统路径 |
| ② NuGet | OpenCvSharp4 / OpenCvSharp4.runtime.win **4.13.0.20260627** | `PackageReference` 自动还原 | 构建输出 |
| ③ 本目录 | `undist_api_v2.dll`（本仓库 CMake 构建） | `scripts/build_native.ps1` 自动同步 | `csharp/thirdpart/` |

一句话：**能装系统的装系统，能走 NuGet 的走 NuGet，只有“我们自己造的”才放这里。**

## undist_api_v2.dll

| 项 | 值 |
|---|---|
| 来源 | `trt/`（CMake + Ninja + MSVC x64） |
| 大小 | 98,816 B |
| SHA256 | `D0CA3FF8B2B7DA9A956271C2F0A3176748BA15EA7F2DB630ADE74A1B3AB37ECF` |
| 直接依赖 | `nvinfer_10.dll`、`cudart64_12.dll`、`MSVCP140/VCRUNTIME140/VCRUNTIME140_1` |
| 更新方式 | `scripts/build_native.ps1` 构建成功后**自动**拷贝一份到这里 |

手工同步（一般不需要）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build_native.ps1
# 或 Copy-Item trt\build\undist_api_v2.dll csharp\thirdpart\ -Force
```

> 这个 DLL 是**构建产物但需要入库**：客户端不装 Visual Studio / CUDA SDK / CMake，拷走即可用。
> `.gitignore` 里已用 `!csharp/thirdpart/*.dll` 显式保住它。

## 不要放这里的东西

| 文件 | 体积 | 原因 |
|---|---:|---|
| `nvinfer_10.dll` | 412 MB | 超 GitHub 单文件 100 MB 硬限制；且受 NVIDIA 许可约束 |
| `cudart64_12.dll` | ~0.5 MB | 随 CUDA 安装包，避免版本错配 |
| `OpenCvSharpExtern.dll` | 65 MB | 走 NuGet（`OpenCvSharp4.runtime.win`），不要手工拷贝 |
| `cudnn*_9.dll` | ≥ 1 GB | 本项目不需要 cuDNN |
| `cublas64_12 / cublasLt64_12` | 768 MB | 不需要，构建与推理照常 |

完整说明见 V2 工程 [`README.md`](../../README.md) 与 [`document/UNDIST-202`](../../document/UNDIST-202-去畸变UndistortionV2_实现与算法验收报告_20261217.html)。

## 与 V1 的区别

V2 的原生交付文件名是 `undist_api_v2.dll`，ABI 与 V1 的 `undist_api.dll` 独立：
V2 运行期只接受紧凑表（`undist_create_from_table_pack`），不再用矩阵目录初始化；
两代 DLL 不能混用，也**不会**在同一部署目录里互相覆盖。
