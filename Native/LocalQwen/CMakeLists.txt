cmake_minimum_required(VERSION 3.21)

project(LocalQwen LANGUAGES C CXX)

if(MSVC)
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>DLL")
endif()

if(NOT DEFINED LLAMA_CPP_DIR)
    message(FATAL_ERROR "Set LLAMA_CPP_DIR to the pinned llama.cpp source directory.")
endif()

option(LOCALQWEN_ENABLE_VULKAN "Build the Vulkan GPU backend" ON)
option(LOCALQWEN_ENABLE_CUDA "Build the CUDA GPU backend" OFF)

set(BUILD_SHARED_LIBS ON CACHE BOOL "" FORCE)
set(LLAMA_BUILD_COMMON OFF CACHE BOOL "" FORCE)
set(LLAMA_BUILD_EXAMPLES OFF CACHE BOOL "" FORCE)
set(LLAMA_BUILD_SERVER OFF CACHE BOOL "" FORCE)
set(LLAMA_BUILD_TESTS OFF CACHE BOOL "" FORCE)
set(LLAMA_BUILD_TOOLS OFF CACHE BOOL "" FORCE)
set(GGML_BACKEND_DL ON CACHE BOOL "" FORCE)
set(GGML_CPU ON CACHE BOOL "" FORCE)
set(GGML_VULKAN ${LOCALQWEN_ENABLE_VULKAN} CACHE BOOL "" FORCE)
set(GGML_CUDA ${LOCALQWEN_ENABLE_CUDA} CACHE BOOL "" FORCE)
set(GGML_NATIVE OFF CACHE BOOL "" FORCE)
set(GGML_OPENMP OFF CACHE BOOL "" FORCE)
set(GGML_STATIC OFF CACHE BOOL "" FORCE)

add_subdirectory("${LLAMA_CPP_DIR}" llama.cpp)

add_library(LocalQwen SHARED local_qwen.cpp)
target_compile_features(LocalQwen PRIVATE cxx_std_17)
target_include_directories(LocalQwen PRIVATE "${LLAMA_CPP_DIR}/include")
target_include_directories(LocalQwen PRIVATE "${LLAMA_CPP_DIR}/ggml/include")
target_link_libraries(LocalQwen PRIVATE llama)

if(MSVC)
    target_compile_options(LocalQwen PRIVATE /utf-8 /EHsc)
endif()
