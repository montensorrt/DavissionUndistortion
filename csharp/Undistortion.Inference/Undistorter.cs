using OpenCvSharp;

namespace Undistortion.Inference;

/// <summary>
/// 去畸变（TensorRT）推理节点 —— Mat 进、Mat 出，全程内存态，不落盘。
/// V2 的初始化参数是紧凑表（<see cref="UndistortionConfig.TablePack"/>），不再读取矩阵目录。
/// </summary>
public sealed class Undistorter : IDisposable
{
    private IntPtr _handle;
    private bool _disposed;

    /// <summary>运行期信息（尺寸 / 表与显存占用 / GPU / TRT 版本）</summary>
    public UndistortionInfo Info { get; }

    /// <summary>最近一次推理的分段耗时（纯原生口径，不含托管侧开销）</summary>
    public UndistortionTiming LastTiming { get; private set; } = new();

    /// <summary>由紧凑表初始化：校验表包 → 构建 TRT 引擎 → 表上传显存。</summary>
    public unsafe Undistorter(UndistortionConfig config)
    {
        config.Validate();
        UndistortionTablePack.Validate(config.TablePack.Span, scanIndices: true);

        var options = new NativeMethods.OptionsNative
        {
            memory_mode = 1,
            device_id = config.DeviceId,
            channels = 1,
            log_level = 0,
        };

        int rc;
        fixed (byte* pack = config.TablePack.Span)
        {
            rc = NativeMethods.undist_create_from_table_pack(
                (IntPtr)pack, config.TablePack.Length, ref options, null, out _handle);
        }
        if (rc != (int)UndistErrorCode.Ok)
        {
            string message = NativeMethods.ReadError(_handle);
            ReleaseHandle();
            throw new UndistortionException((UndistErrorCode)rc, message);
        }

        Info = QueryInfo();
    }

    /// <summary>处理一张图，返回新分配的输出 Mat（调用方负责 Dispose）。</summary>
    public Mat Process(Mat src)
    {
        var dst = new Mat(Info.Height, Info.Width, MatType.CV_8UC1);
        try
        {
            Process(src, dst);
            return dst;
        }
        catch
        {
            dst.Dispose();
            throw;
        }
    }

    /// <summary>处理一张图，写入调用方复用的输出 Mat。</summary>
    public void Process(Mat src, Mat dst)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);

        using Mat? clone = src.IsContinuous() ? null : src.Clone();
        Mat input = clone ?? src;

        ValidateImage(input, nameof(src));
        ValidateImage(dst, nameof(dst));

        int rc = NativeMethods.undist_process(_handle, input.Data, (int)input.Step(),
                                              dst.Data, (int)dst.Step(), 0,
                                              out NativeMethods.TimingNative timing);
        if (rc != (int)UndistErrorCode.Ok)
            throw new UndistortionException((UndistErrorCode)rc, NativeMethods.ReadError(_handle));

        LastTiming = new UndistortionTiming
        {
            H2dMs = timing.h2d_ms,
            InferMs = timing.infer_ms,
            D2hMs = timing.d2h_ms,
            TotalMs = timing.total_ms,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseHandle();
        GC.SuppressFinalize(this);
    }

    ~Undistorter() => ReleaseHandle();

    private UndistortionInfo QueryInfo()
    {
        int rc = NativeMethods.undist_get_info(_handle, out NativeMethods.InfoNative native);
        if (rc != (int)UndistErrorCode.Ok)
            throw new UndistortionException((UndistErrorCode)rc, NativeMethods.ReadError(_handle));

        string gpu;
        string trt;
        unsafe
        {
            gpu = NativeMethods.Utf8From(native.gpu_name, 96);
            trt = NativeMethods.Utf8From(native.tensorrt_version, 32);
        }

        return new UndistortionInfo
        {
            Width = native.width,
            Height = native.height,
            Channels = native.channels,
            TableBytes = native.table_bytes,
            EngineBytes = native.engine_bytes,
            DeviceBytes = native.device_bytes,
            TableBytesPerPixel = native.table_bytes_per_pixel,
            InitTableMs = native.init_table_ms,
            InitEngineMs = native.init_engine_ms,
            InitTotalMs = native.init_total_ms,
            PinnedStaging = native.memory_mode == 1,
            SmCount = native.sm_count,
            GpuName = gpu,
            TensorRtVersion = trt,
        };
    }

    private void ValidateImage(Mat mat, string paramName)
    {
        if (mat.Empty())
            throw new ArgumentException("图像为空", paramName);
        if (mat.Type() != MatType.CV_8UC1)
            throw new ArgumentException($"仅支持 CV_8UC1，实际 {mat.Type()}", paramName);
        if (mat.Width != Info.Width || mat.Height != Info.Height)
            throw new ArgumentException(
                $"尺寸不符：期望 {Info.Width}x{Info.Height}，实际 {mat.Width}x{mat.Height}", paramName);
        if (!mat.IsContinuous())
            throw new ArgumentException("必须是连续内存", paramName);
    }

    private void ReleaseHandle()
    {
        if (_handle == IntPtr.Zero) return;
        NativeMethods.undist_release(_handle);
        _handle = IntPtr.Zero;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Undistorter));
    }
}
