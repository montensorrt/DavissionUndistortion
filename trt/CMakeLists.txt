cmake_minimum_required(VERSION 3.20)
project(undistortion_v2 LANGUAGES CXX)

# ===================================================================
# 去畸变 V2 —— TensorRT 推理库
# V1 只保留矩阵目录初始化；V2 增加 UNDT 紧凑表构建与表包初始化。
# ===================================================================

if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE "Release")
endif()

find_package(CUDAToolkit REQUIRED)

if(NOT DEFINED TENSORRT_ROOT)
    if(DEFINED ENV{TENSORRT_ROOT})
        set(TENSORRT_ROOT $ENV{TENSORRT_ROOT})
    else()
        set(TENSORRT_ROOT "C:/Program Files/NVIDIA GPU Computing Toolkit/TensorRT/v10.14.1.48")
    endif()
endif()
if(NOT EXISTS "${TENSORRT_ROOT}/include/NvInfer.h")
    message(FATAL_ERROR "TensorRT headers not found under: ${TENSORRT_ROOT}/include")
endif()

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(MSVC)
    add_compile_options(/utf-8 /MP /wd4828 /wd4819)
    add_compile_definitions(_CRT_SECURE_NO_WARNINGS NOMINMAX WIN32_LEAN_AND_MEAN)
    set(CMAKE_CXX_FLAGS_RELEASE "${CMAKE_CXX_FLAGS_RELEASE} /O2 /MD")
endif()

# -------------------------------------------------------------------
# undist_api_v2.dll —— V2 唯一交付物（C ABI，独立 DLL 名称）
# -------------------------------------------------------------------
add_library(undist_api_v2 SHARED
    src/undist_tables.cpp
    src/undist_engine.cpp
    src/undist_api.cpp
)

target_include_directories(undist_api_v2
    PUBLIC  ${CMAKE_CURRENT_SOURCE_DIR}/include
    PRIVATE ${TENSORRT_ROOT}/include ${CUDAToolkit_INCLUDE_DIRS}
)

target_link_directories(undist_api_v2 PRIVATE "${TENSORRT_ROOT}/lib")
target_link_libraries(undist_api_v2 PRIVATE nvinfer_10 CUDA::cudart)
target_compile_definitions(undist_api_v2 PRIVATE UNDIST_API_EXPORTS)

# 只导出 undist_api.h 里显式 __declspec(dllexport) 的 C 符号。
set_target_properties(undist_api_v2 PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    OUTPUT_NAME "undist_api_v2"
)

message(STATUS "===========================================")
message(STATUS "undistortionV2 native build")
message(STATUS "  Build Type : ${CMAKE_BUILD_TYPE}")
message(STATUS "  TensorRT   : ${TENSORRT_ROOT}")
message(STATUS "  CUDA       : ${CUDAToolkit_VERSION}")
message(STATUS "===========================================")
