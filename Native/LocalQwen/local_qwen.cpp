#include "llama.h"
#include "ggml-backend.h"

#include <algorithm>
#include <cctype>
#include <cstring>
#include <exception>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#if defined(_WIN32)
#define QWEN_API extern "C" __declspec(dllexport)
#else
#define QWEN_API extern "C"
#endif

namespace {
std::mutex g_mutex;
llama_model * g_model = nullptr;
llama_context * g_context = nullptr;
llama_sampler * g_sampler = nullptr;
std::string g_last_error;
std::string g_runtime_info;
std::vector<ggml_backend_dev_t> g_selected_devices;
bool g_backend_initialized = false;

void set_error(const std::string & message) {
    g_last_error = message;
}

void release_model() {
    if (g_sampler != nullptr) {
        llama_sampler_free(g_sampler);
        g_sampler = nullptr;
    }
    if (g_context != nullptr) {
        llama_free(g_context);
        g_context = nullptr;
    }
    if (g_model != nullptr) {
        llama_model_free(g_model);
        g_model = nullptr;
    }
}

std::string to_lower(std::string value) {
    std::transform(value.begin(), value.end(), value.begin(), [](unsigned char character) {
        return static_cast<char>(std::tolower(character));
    });
    return value;
}

bool matches_backend(ggml_backend_dev_t device, int preferred_backend) {
    if (preferred_backend == 0) {
        return true;
    }

    const char * backend_name = ggml_backend_reg_name(ggml_backend_dev_backend_reg(device));
    const std::string name = to_lower(backend_name != nullptr ? backend_name : "");
    return (preferred_backend == 1 && name.find("vulkan") != std::string::npos) ||
           (preferred_backend == 2 && name.find("cuda") != std::string::npos);
}

ggml_backend_dev_t find_gpu_device(int preferred_backend) {
    for (size_t index = 0; index < ggml_backend_dev_count(); ++index) {
        ggml_backend_dev_t device = ggml_backend_dev_get(index);
        const enum ggml_backend_dev_type type = ggml_backend_dev_type(device);
        if ((type == GGML_BACKEND_DEVICE_TYPE_GPU || type == GGML_BACKEND_DEVICE_TYPE_IGPU) &&
            matches_backend(device, preferred_backend)) {
            return device;
        }
    }
    return nullptr;
}

llama_model * load_model(
    const char * model_path_utf8,
    ggml_backend_dev_t gpu_device,
    int gpu_layer_count) {
    g_selected_devices.clear();
    if (gpu_device != nullptr && gpu_layer_count != 0) {
        g_selected_devices.push_back(gpu_device);
        g_selected_devices.push_back(nullptr);
    }

    llama_model_params model_params = llama_model_default_params();
    if (gpu_device != nullptr) {
        model_params.devices = g_selected_devices.data();
        model_params.n_gpu_layers = gpu_layer_count;
    } else {
        model_params.devices = nullptr;
        model_params.n_gpu_layers = 0;
        model_params.split_mode = LLAMA_SPLIT_MODE_NONE;
        model_params.main_gpu = -1;
    }
    return llama_model_load_from_file(model_path_utf8, model_params);
}

bool token_to_string(const llama_vocab * vocab, llama_token token, std::string & output) {
    std::vector<char> piece(256);
    int32_t length = llama_token_to_piece(vocab, token, piece.data(), static_cast<int32_t>(piece.size()), 0, true);
    if (length < 0) {
        piece.resize(static_cast<size_t>(-length));
        length = llama_token_to_piece(vocab, token, piece.data(), static_cast<int32_t>(piece.size()), 0, true);
    }
    if (length < 0) {
        set_error("Failed to convert a generated token to UTF-8.");
        return false;
    }
    output.append(piece.data(), static_cast<size_t>(length));
    return true;
}
}

QWEN_API int qwen_initialize(
    const char * model_path_utf8,
    const char * backend_directory_utf8,
    int context_size,
    int thread_count,
    int device_mode,
    int preferred_backend,
    int gpu_layer_count,
    int fallback_to_cpu) {
    std::lock_guard<std::mutex> lock(g_mutex);
    g_last_error.clear();

    if (model_path_utf8 == nullptr || model_path_utf8[0] == '\0') {
        set_error("The GGUF model path is empty.");
        return -1;
    }
    if (device_mode < 0 || device_mode > 2 || preferred_backend < 0 || preferred_backend > 2 ||
        gpu_layer_count < -1) {
        set_error("Invalid inference device settings.");
        return -2;
    }

    release_model();
    g_runtime_info.clear();

    if (!g_backend_initialized) {
        if (backend_directory_utf8 != nullptr && backend_directory_utf8[0] != '\0') {
            ggml_backend_load_all_from_path(backend_directory_utf8);
        }
        llama_backend_init();
        g_backend_initialized = true;
    }

    const bool cpu_requested = device_mode == 1 || gpu_layer_count == 0;
    ggml_backend_dev_t gpu_device = cpu_requested ? nullptr : find_gpu_device(preferred_backend);
    if (device_mode == 2 && gpu_device == nullptr && fallback_to_cpu == 0) {
        set_error("The requested GPU backend/device is not available.");
        return -3;
    }

    g_model = load_model(model_path_utf8, gpu_device, gpu_layer_count);
    bool used_cpu_fallback = false;
    if (g_model == nullptr && gpu_device != nullptr && fallback_to_cpu != 0) {
        g_model = load_model(model_path_utf8, nullptr, 0);
        used_cpu_fallback = g_model != nullptr;
        gpu_device = nullptr;
    }
    if (g_model == nullptr) {
        set_error(std::string("Failed to load GGUF model: ") + model_path_utf8);
        return -4;
    }

    if (gpu_device == nullptr) {
        g_runtime_info = used_cpu_fallback ? "CPU (GPU load failed; CPU fallback)" : "CPU";
    } else {
        const char * backend_name = ggml_backend_reg_name(ggml_backend_dev_backend_reg(gpu_device));
        const char * device_name = ggml_backend_dev_description(gpu_device);
        g_runtime_info = std::string(backend_name != nullptr ? backend_name : "GPU") +
            " / " + (device_name != nullptr ? device_name : "Unknown device") +
            " / GPU layers: " + (gpu_layer_count < 0 ? "all" : std::to_string(gpu_layer_count));
    }

    const int threads = thread_count > 0
        ? thread_count
        : std::max(1u, std::thread::hardware_concurrency());

    llama_context_params context_params = llama_context_default_params();
    context_params.n_ctx = context_size > 0 ? static_cast<uint32_t>(context_size) : 2048u;
    context_params.n_batch = context_params.n_ctx;
    context_params.n_threads = threads;
    context_params.n_threads_batch = threads;

    g_context = llama_init_from_model(g_model, context_params);
    if (g_context == nullptr) {
        set_error("Failed to create the llama.cpp inference context.");
        release_model();
        return -5;
    }

    g_sampler = llama_sampler_chain_init(llama_sampler_chain_default_params());
    if (g_sampler == nullptr) {
        set_error("Failed to create the llama.cpp sampler.");
        release_model();
        return -6;
    }
    llama_sampler_chain_add(g_sampler, llama_sampler_init_top_k(20));
    llama_sampler_chain_add(g_sampler, llama_sampler_init_top_p(0.8f, 1));
    llama_sampler_chain_add(g_sampler, llama_sampler_init_min_p(0.0f, 1));
    llama_sampler_chain_add(g_sampler, llama_sampler_init_temp(0.7f));
    llama_sampler_chain_add(g_sampler, llama_sampler_init_dist(LLAMA_DEFAULT_SEED));
    return 0;
}

QWEN_API int qwen_generate(
    const char * system_prompt_utf8,
    const char * user_prompt_utf8,
    int max_tokens,
    char * output_utf8,
    int output_capacity,
    int * prompt_tokens_output,
    int * generated_tokens_output) {
    std::lock_guard<std::mutex> lock(g_mutex);
    g_last_error.clear();

    if (prompt_tokens_output != nullptr) {
        *prompt_tokens_output = 0;
    }
    if (generated_tokens_output != nullptr) {
        *generated_tokens_output = 0;
    }

    if (g_model == nullptr || g_context == nullptr || g_sampler == nullptr) {
        set_error("LocalQwen is not initialized.");
        return -1;
    }
    if (user_prompt_utf8 == nullptr || user_prompt_utf8[0] == '\0') {
        set_error("The user prompt is empty.");
        return -2;
    }
    if (max_tokens <= 0 || output_utf8 == nullptr || output_capacity <= 0 ||
        prompt_tokens_output == nullptr || generated_tokens_output == nullptr) {
        set_error("Invalid generation arguments.");
        return -3;
    }

    try {
        const char * chat_template = llama_model_chat_template(g_model, nullptr);
        if (chat_template == nullptr) {
            set_error("The GGUF model does not contain a usable chat template.");
            return -4;
        }

        llama_chat_message messages[2];
        size_t message_count = 0;
        if (system_prompt_utf8 != nullptr && system_prompt_utf8[0] != '\0') {
            messages[message_count++] = {"system", system_prompt_utf8};
        }
        messages[message_count++] = {"user", user_prompt_utf8};

        int32_t formatted_length = llama_chat_apply_template(
            chat_template, messages, message_count, true, nullptr, 0);
        if (formatted_length < 0) {
            set_error("Failed to apply the GGUF chat template.");
            return -5;
        }

        std::vector<char> formatted(static_cast<size_t>(formatted_length) + 1u);
        formatted_length = llama_chat_apply_template(
            chat_template,
            messages,
            message_count,
            true,
            formatted.data(),
            static_cast<int32_t>(formatted.size()));
        if (formatted_length < 0) {
            set_error("Failed to render the GGUF chat template.");
            return -6;
        }

        std::string formatted_prompt(formatted.data(), static_cast<size_t>(formatted_length));
        formatted_prompt += "<think>\n\n</think>\n\n";

        const llama_vocab * vocab = llama_model_get_vocab(g_model);
        const int32_t prompt_token_count = -llama_tokenize(
            vocab, formatted_prompt.data(), static_cast<int32_t>(formatted_prompt.size()), nullptr, 0, true, true);
        if (prompt_token_count <= 0) {
            set_error("Failed to measure prompt tokens.");
            return -7;
        }

        std::vector<llama_token> prompt_tokens(static_cast<size_t>(prompt_token_count));
        const int32_t tokenized_count = llama_tokenize(
            vocab,
            formatted_prompt.data(),
            static_cast<int32_t>(formatted_prompt.size()),
            prompt_tokens.data(),
            prompt_token_count,
            true,
            true);
        if (tokenized_count < 0) {
            set_error("Failed to tokenize the UTF-8 prompt.");
            return -8;
        }
        *prompt_tokens_output = tokenized_count;

        if (tokenized_count + max_tokens > static_cast<int32_t>(llama_n_ctx(g_context))) {
            set_error("Prompt and maxTokens exceed the inference context size.");
            return -9;
        }

        llama_memory_clear(llama_get_memory(g_context), true);
        llama_sampler_reset(g_sampler);

        llama_batch batch = llama_batch_get_one(prompt_tokens.data(), tokenized_count);
        std::string response;
        int generated_token_count = 0;

        for (int generated = 0; generated < max_tokens; ++generated) {
            if (llama_decode(g_context, batch) != 0) {
                set_error("llama.cpp failed while decoding tokens.");
                return -10;
            }

            llama_token token = llama_sampler_sample(g_sampler, g_context, -1);
            if (llama_vocab_is_eog(vocab, token)) {
                break;
            }
            if (!token_to_string(vocab, token, response)) {
                return -11;
            }
            generated_token_count++;
            *generated_tokens_output = generated_token_count;
            batch = llama_batch_get_one(&token, 1);
        }

        if (response.size() + 1u > static_cast<size_t>(output_capacity)) {
            set_error("The UTF-8 output buffer is too small.");
            return -12;
        }

        std::memcpy(output_utf8, response.data(), response.size());
        output_utf8[response.size()] = '\0';
        return static_cast<int>(response.size());
    } catch (const std::exception & exception) {
        set_error(std::string("Native generation failed: ") + exception.what());
        return -13;
    } catch (...) {
        set_error("Native generation failed with an unknown error.");
        return -14;
    }
}

QWEN_API void qwen_shutdown() {
    std::lock_guard<std::mutex> lock(g_mutex);
    release_model();
    if (g_backend_initialized) {
        llama_backend_free();
        g_backend_initialized = false;
    }
    g_last_error.clear();
    g_runtime_info.clear();
    g_selected_devices.clear();
}

QWEN_API const char * qwen_get_last_error() {
    std::lock_guard<std::mutex> lock(g_mutex);
    return g_last_error.c_str();
}

QWEN_API const char * qwen_get_runtime_info() {
    std::lock_guard<std::mutex> lock(g_mutex);
    return g_runtime_info.c_str();
}
