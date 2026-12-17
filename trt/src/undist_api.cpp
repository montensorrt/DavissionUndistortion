#include "undist_api.h"

#include "undist_engine.h"
#include "undist_tables.h"

#include <cuda_runtime.h>

#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <exception>
#include <cstring>
#include <limits>
#include <memory>
#include <mutex>
#include <new>
#include <string>

// ===================================================================
// C ABI 实现：句柄 / 生命周期 / 参数校验 / 错误串
// 真正的计算在 undist::Engine（TRT）与 undist::build_tables（CPU）
// ===================================================================

struct undist_ctx {
    std::mutex mu;
    undist::Tables tables;
    std::unique_ptr<undist::Engine> engine;
    std::string error;
    undist_timing last{};
    undist_info info{};
    bool ready = false;
};

namespace {

constexpr int64_t kPackHeaderBytes = 64;
constexpr uint16_t kPackFormatVersion = 1;
constexpr uint16_t kPackHeaderSize = 64;

void SetError(undist_ctx* ctx, const std::string& msg) {
    if (ctx) ctx->error = msg;
}

void SetErrorText(char* buffer, int32_t capacity, const std::string& msg) {
    if (!buffer || capacity <= 0) return;
    const size_t max_copy = static_cast<size_t>(capacity - 1);
    const size_t n = msg.size() < max_copy ? msg.size() : max_copy;
    std::memcpy(buffer, msg.data(), n);
    buffer[n] = '\0';
}

uint16_t ReadU16(const uint8_t* p) {
    return static_cast<uint16_t>(p[0]) | (static_cast<uint16_t>(p[1]) << 8);
}

uint32_t ReadU32(const uint8_t* p) {
    return static_cast<uint32_t>(p[0]) |
           (static_cast<uint32_t>(p[1]) << 8) |
           (static_cast<uint32_t>(p[2]) << 16) |
           (static_cast<uint32_t>(p[3]) << 24);
}

int32_t ReadI32(const uint8_t* p) { return static_cast<int32_t>(ReadU32(p)); }

int64_t ReadI64(const uint8_t* p) {
    uint64_t v = 0;
    for (int i = 7; i >= 0; --i) v = (v << 8) | p[i];
    return static_cast<int64_t>(v);
}

void WriteU16(uint8_t* p, uint16_t v) {
    p[0] = static_cast<uint8_t>(v & 0xff);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xff);
}

void WriteU32(uint8_t* p, uint32_t v) {
    p[0] = static_cast<uint8_t>(v & 0xff);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xff);
    p[2] = static_cast<uint8_t>((v >> 16) & 0xff);
    p[3] = static_cast<uint8_t>((v >> 24) & 0xff);
}

void WriteI32(uint8_t* p, int32_t v) { WriteU32(p, static_cast<uint32_t>(v)); }

void WriteI64(uint8_t* p, int64_t v) {
    const uint64_t u = static_cast<uint64_t>(v);
    for (int i = 0; i < 8; ++i) p[i] = static_cast<uint8_t>((u >> (8 * i)) & 0xff);
}

// 只做结构/索引范围校验；表来自原生 build_tables 或可信的配方加载器。
int ParseTablePack(const uint8_t* pack, int64_t pack_size, undist::Tables& out,
                   std::string& err) {
    if (!pack || pack_size < kPackHeaderBytes) {
        err = "UNDT 表包指针为空或长度不足 64 B";
        return UNDIST_ERR_TABLE_INVALID;
    }
    if (std::memcmp(pack, "UNDT", 4) != 0) {
        err = "UNDT 表包 magic 非法（期望 UNDT）";
        return UNDIST_ERR_TABLE_INVALID;
    }
    const uint16_t version = ReadU16(pack + 4);
    const uint16_t header_size = ReadU16(pack + 6);
    if (version != kPackFormatVersion) {
        err = "UNDT 表包 formatVersion 不支持";
        return UNDIST_ERR_TABLE_VERSION;
    }
    if (header_size != kPackHeaderSize) {
        err = "UNDT 表包 headerSize 非法";
        return UNDIST_ERR_TABLE_INVALID;
    }
    const int32_t width = ReadI32(pack + 8);
    const int32_t height = ReadI32(pack + 12);
    const int32_t variant = ReadI32(pack + 16);
    const int32_t channels = ReadI32(pack + 20);
    const int64_t pixels = ReadI64(pack + 24);
    const int64_t valid_pixels = ReadI64(pack + 32);
    const int64_t oob_pixels = ReadI64(pack + 40);
    const int64_t payload_bytes = ReadI64(pack + 48);
    const int64_t reserved = ReadI64(pack + 56);
    if (width <= 0 || height <= 0) {
        err = "UNDT 表包宽高非法";
        return UNDIST_ERR_TABLE_INVALID;
    }
    if (variant != undist::kTableVariantF) {
        err = "UNDT 表包 tableVariant 不支持";
        return UNDIST_ERR_TABLE_VERSION;
    }
    if (channels != 1) {
        err = "UNDT 表包只支持 channels=1";
        return UNDIST_ERR_UNSUPPORTED;
    }
    if (reserved != 0) {
        err = "UNDT 表包 reserved 必须为 0";
        return UNDIST_ERR_TABLE_INVALID;
    }
    const int64_t expected_pixels = static_cast<int64_t>(width) * height;
    if (pixels <= 0 || pixels != expected_pixels ||
        pixels > static_cast<int64_t>(std::numeric_limits<int32_t>::max()) - 16) {
        err = "UNDT 表包 pixelCount 非法或超出 int32 索引能力";
        return UNDIST_ERR_TABLE_INVALID;
    }
    if (valid_pixels < 0 || oob_pixels < 0 || valid_pixels + oob_pixels != pixels) {
        err = "UNDT 表包 valid/outOfBounds 统计非法";
        return UNDIST_ERR_TABLE_INVALID;
    }
    const int64_t expected_payload = pixels * 12;
    if (payload_bytes != expected_payload ||
        pack_size != kPackHeaderBytes + expected_payload) {
        err = "UNDT 表包长度与 pixelCount 不一致";
        return UNDIST_ERR_TABLE_INVALID;
    }

    out.width = width;
    out.height = height;
    out.pixels = pixels;
    out.valid_pixels = valid_pixels;
    out.out_of_bounds_pixels = oob_pixels;
    try {
        out.idx0.resize(static_cast<size_t>(pixels));
        out.fu.resize(static_cast<size_t>(pixels));
        out.fv.resize(static_cast<size_t>(pixels));
    } catch (const std::bad_alloc&) {
        err = "UNDT 表包主机内存分配失败";
        return UNDIST_ERR_OUT_OF_MEMORY;
    }
    const int64_t bytes = pixels * 4;
    std::memcpy(out.idx0.data(), pack + 64, static_cast<size_t>(bytes));
    std::memcpy(out.fu.data(), pack + 64 + bytes, static_cast<size_t>(bytes));
    std::memcpy(out.fv.data(), pack + 64 + 2 * bytes, static_cast<size_t>(bytes));

    int64_t counted_valid = 0;
    for (int64_t i = 0; i < pixels; ++i) {
        const int32_t v = out.idx0[static_cast<size_t>(i)];
        if (v == pixels) {
            continue;
        }
        if (v < 0 || static_cast<int64_t>(v) >= pixels) {
            err = "UNDT 表包 idx0 超出 [0, N] 范围";
            return UNDIST_ERR_TABLE_INVALID;
        }
        ++counted_valid;
    }
    if (counted_valid != valid_pixels) {
        err = "UNDT 表包 idx0 与 validPixels 统计不一致";
        return UNDIST_ERR_TABLE_INVALID;
    }
    return UNDIST_OK;
}

void FillInfo(undist_ctx* ctx) {
    undist::Engine& e = *ctx->engine;
    undist_info& info = ctx->info;
    const double t_table = info.init_table_ms;
    const double t_engine = info.init_engine_ms;
    const double t_total = info.init_total_ms;
    std::memset(&info, 0, sizeof(info));
    info.table_bytes = e.table_bytes();
    info.engine_bytes = e.engine_bytes();
    info.device_bytes = e.device_bytes();
    info.table_bytes_per_pixel = 12.0;
    info.init_table_ms = t_table;
    info.init_engine_ms = t_engine;
    info.init_total_ms = t_total;
    info.width = e.width();
    info.height = e.height();
    info.channels = 1;
    info.memory_mode = e.memory_mode();
    info.table_variant = undist::kTableVariantF;
    info.sm_count = e.sm_count();
    std::snprintf(info.gpu_name, sizeof(info.gpu_name), "%s", e.gpu_name());
    std::snprintf(info.tensorrt_version, sizeof(info.tensorrt_version), "%s", e.trt_version());
}

} // namespace

extern "C" {

int32_t UNDIST_CALL undist_build_table_pack(const char* matrix_dir_utf8,
                                            int32_t width,
                                            int32_t height,
                                            uint8_t** out_pack,
                                            int64_t* out_size,
                                            char* error_utf8,
                                            int32_t error_capacity) {
    if (error_utf8 && error_capacity > 0) error_utf8[0] = '\0';
    if (!out_pack || !out_size) {
        SetErrorText(error_utf8, error_capacity, "out_pack/out_size 不能为空");
        return UNDIST_ERR_INVALID_ARG;
    }
    *out_pack = nullptr;
    *out_size = 0;
    if (!matrix_dir_utf8 || matrix_dir_utf8[0] == '\0' || width <= 0 || height <= 0) {
        SetErrorText(error_utf8, error_capacity, "矩阵目录/宽高非法");
        return UNDIST_ERR_INVALID_ARG;
    }

    undist::Tables tables;
    std::string err;
    int code = UNDIST_OK;
    try {
        code = undist::build_tables(matrix_dir_utf8, width, height, tables, err, 0);
    } catch (const std::bad_alloc&) {
        code = UNDIST_ERR_OUT_OF_MEMORY;
        err = "构建紧凑表时内存分配失败";
    } catch (const std::exception& e) {
        code = UNDIST_ERR_INIT_FAILED;
        err = std::string("构建紧凑表异常: ") + e.what();
    }
    if (code != UNDIST_OK) {
        SetErrorText(error_utf8, error_capacity, err.empty() ? "矩阵加载失败" : err);
        return code;
    }

    const int64_t payload = tables.bytes();
    const int64_t total = kPackHeaderBytes + payload;
    if (tables.width != width || tables.height != height ||
        tables.pixels <= 0 || total < kPackHeaderBytes || total <= 0 ||
        static_cast<uint64_t>(total) > static_cast<uint64_t>(std::numeric_limits<size_t>::max())) {
        SetErrorText(error_utf8, error_capacity, "表包尺寸非法");
        return UNDIST_ERR_TABLE_INVALID;
    }
    auto* pack = static_cast<uint8_t*>(std::malloc(static_cast<size_t>(total)));
    if (!pack) {
        SetErrorText(error_utf8, error_capacity, "表包内存分配失败");
        return UNDIST_ERR_OUT_OF_MEMORY;
    }

    std::memset(pack, 0, kPackHeaderBytes);
    std::memcpy(pack, "UNDT", 4);
    WriteU16(pack + 4, kPackFormatVersion);
    WriteU16(pack + 6, kPackHeaderSize);
    WriteI32(pack + 8, width);
    WriteI32(pack + 12, height);
    WriteI32(pack + 16, undist::kTableVariantF);
    WriteI32(pack + 20, 1);
    WriteI64(pack + 24, tables.pixels);
    WriteI64(pack + 32, tables.valid_pixels);
    WriteI64(pack + 40, tables.out_of_bounds_pixels);
    WriteI64(pack + 48, payload);
    WriteI64(pack + 56, 0);
    const int64_t n = tables.pixels;
    std::memcpy(pack + kPackHeaderBytes, tables.idx0.data(),
                static_cast<size_t>(n * 4));
    std::memcpy(pack + kPackHeaderBytes + n * 4, tables.fu.data(),
                static_cast<size_t>(n * 4));
    std::memcpy(pack + kPackHeaderBytes + n * 8, tables.fv.data(),
                static_cast<size_t>(n * 4));
    *out_pack = pack;
    *out_size = total;
    return UNDIST_OK;
}

void UNDIST_CALL undist_free_table_pack(void* pack) {
    std::free(pack);
}

int32_t UNDIST_CALL undist_create_from_table_pack(const uint8_t* pack,
                                                  int64_t pack_size,
                                                  const undist_options* options,
                                                  const char* engine_cache_path_utf8,
                                                  undist_ctx** out_ctx) {
    if (!out_ctx) return UNDIST_ERR_INVALID_ARG;
    *out_ctx = nullptr;

    undist_ctx* ctx = new (std::nothrow) undist_ctx();
    if (!ctx) return UNDIST_ERR_OUT_OF_MEMORY;
    *out_ctx = ctx;   // 失败也回写：调用方可 get_error 后再 release

    undist_options opt{};
    opt.memory_mode = 1;
    opt.device_id = 0;
    opt.channels = 1;
    opt.log_level = 0;
    if (options) opt = *options;

    const int channels = (opt.channels == 0) ? 1 : opt.channels;
    if (channels != 1) {
        SetError(ctx, "只支持单通道（channels=1）去畸变");
        return UNDIST_ERR_UNSUPPORTED;
    }
    if (!pack) {
        SetError(ctx, "表包指针为空");
        return UNDIST_ERR_INVALID_ARG;
    }

    std::lock_guard<std::mutex> lock(ctx->mu);
    std::string err;
    const auto t0 = std::chrono::steady_clock::now();
    int code = UNDIST_OK;
    try {
        code = ParseTablePack(pack, pack_size, ctx->tables, err);
    } catch (const std::bad_alloc&) {
        code = UNDIST_ERR_OUT_OF_MEMORY;
        err = "表包主机表准备时内存分配失败";
    }
    const auto t1 = std::chrono::steady_clock::now();
    ctx->info.init_table_ms =
        std::chrono::duration<double, std::milli>(t1 - t0).count();
    if (code != UNDIST_OK) {
        SetError(ctx, err.empty() ? "表包校验失败" : err);
        return code;
    }

    try {
        ctx->engine = std::make_unique<undist::Engine>();
    } catch (const std::bad_alloc&) {
        SetError(ctx, "引擎对象内存分配失败");
        return UNDIST_ERR_OUT_OF_MEMORY;
    }
    const std::string cache = engine_cache_path_utf8 ? engine_cache_path_utf8 : "";
    code = ctx->engine->initialize(ctx->tables, opt.memory_mode, cache, opt.device_id,
                                   opt.log_level, err);
    const auto t2 = std::chrono::steady_clock::now();
    ctx->info.init_engine_ms =
        std::chrono::duration<double, std::milli>(t2 - t1).count();
    ctx->info.init_total_ms =
        std::chrono::duration<double, std::milli>(t2 - t0).count();
    if (code != UNDIST_OK) {
        SetError(ctx, err.empty() ? "引擎初始化失败" : err);
        return code;
    }

    FillInfo(ctx);
    ctx->ready = true;
    return UNDIST_OK;
}

int32_t UNDIST_CALL undist_process(undist_ctx* ctx,
                                   const uint8_t* src,
                                   int32_t src_stride,
                                   uint8_t* dst,
                                   int32_t dst_stride,
                                   int32_t host_flags,
                                   undist_timing* out_timing) {
    if (!ctx) return UNDIST_ERR_INVALID_HANDLE;
    std::lock_guard<std::mutex> lock(ctx->mu);
    if (!ctx->ready) {
        SetError(ctx, "引擎未就绪");
        return UNDIST_ERR_NOT_READY;
    }
    if (!src || !dst) {
        SetError(ctx, "src/dst 指针为空");
        return UNDIST_ERR_INVALID_IMAGE;
    }
    if (src_stride < ctx->info.width || dst_stride < ctx->info.width) {
        SetError(ctx, "stride 小于图像宽度");
        return UNDIST_ERR_INVALID_IMAGE;
    }
    if (host_flags != 0 && host_flags != 1) {
        SetError(ctx, "host_flags 仅支持 0 或 1");
        return UNDIST_ERR_INVALID_ARG;
    }

    std::string err;
    undist_timing timing{};
    const int code = ctx->engine->infer(src, src_stride, dst, dst_stride,
                                        host_flags == 1, timing, err);
    if (code != UNDIST_OK) {
        SetError(ctx, err.empty() ? "推理失败" : err);
        return code;
    }
    ctx->last = timing;
    if (out_timing) *out_timing = timing;
    return UNDIST_OK;
}

int32_t UNDIST_CALL undist_bench_kernel(undist_ctx* ctx,
                                        const uint8_t* src,
                                        int32_t iterations,
                                        undist_timing* out_timing) {
    if (!ctx) return UNDIST_ERR_INVALID_HANDLE;
    if (!out_timing) return UNDIST_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(ctx->mu);
    if (!ctx->ready) {
        SetError(ctx, "引擎未就绪");
        return UNDIST_ERR_NOT_READY;
    }
    if (!src || iterations < 1) {
        SetError(ctx, "bench_kernel 参数非法");
        return UNDIST_ERR_INVALID_ARG;
    }
    std::string err;
    undist_timing timing{};
    const int code = ctx->engine->bench_kernel(src, iterations, timing, err);
    if (code != UNDIST_OK) {
        SetError(ctx, err.empty() ? "bench 失败" : err);
        return code;
    }
    *out_timing = timing;
    return UNDIST_OK;
}

int32_t UNDIST_CALL undist_get_info(undist_ctx* ctx, undist_info* out_info) {
    if (!ctx) return UNDIST_ERR_INVALID_HANDLE;
    if (!out_info) return UNDIST_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(ctx->mu);
    *out_info = ctx->info;
    return UNDIST_OK;
}

int32_t UNDIST_CALL undist_get_last_timing(undist_ctx* ctx, undist_timing* out_timing) {
    if (!ctx) return UNDIST_ERR_INVALID_HANDLE;
    if (!out_timing) return UNDIST_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(ctx->mu);
    *out_timing = ctx->last;
    return UNDIST_OK;
}

int32_t UNDIST_CALL undist_set_memory_mode(undist_ctx* ctx, int32_t memory_mode) {
    if (!ctx) return UNDIST_ERR_INVALID_HANDLE;
    if (memory_mode != 0 && memory_mode != 1) return UNDIST_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(ctx->mu);
    if (!ctx->ready) return UNDIST_ERR_NOT_READY;
    std::string err;
    const int code = ctx->engine->set_memory_mode(memory_mode, err);
    if (code != UNDIST_OK) {
        SetError(ctx, err.empty() ? "切换内存模式失败" : err);
        return code;
    }
    ctx->info.memory_mode = ctx->engine->memory_mode();
    return UNDIST_OK;
}

const char* UNDIST_CALL undist_get_error(undist_ctx* ctx) {
    if (!ctx) return "undist_ctx is null";
    return ctx->error.c_str();
}

int32_t UNDIST_CALL undist_host_register(void* ptr, int64_t bytes) {
    if (!ptr || bytes <= 0) return UNDIST_ERR_INVALID_ARG;
    const cudaError_t e = cudaHostRegister(ptr, static_cast<size_t>(bytes),
                                           cudaHostRegisterDefault);
    return e == cudaSuccess ? UNDIST_OK : UNDIST_ERR_INIT_FAILED;
}

void UNDIST_CALL undist_host_unregister(void* ptr) {
    if (ptr) cudaHostUnregister(ptr);
}

void UNDIST_CALL undist_release(undist_ctx* ctx) {
    delete ctx;
}

} // extern "C"
