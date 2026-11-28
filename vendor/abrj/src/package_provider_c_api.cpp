#define ABRJ_PACKAGE_PROVIDER_BUILD
#include "abrj/package_provider_abi.h"

#include "abrj/byte_source.hpp"
#include "abrj/naps_application_filesystem.hpp"

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <limits>
#include <memory>
#include <span>
#include <string>
#include <string_view>
#include <vector>

#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <Windows.h>
#endif

namespace {

struct PackageContext {
    explicit PackageContext(abrj::NapsApplicationMount mounted_package)
        : mount(std::move(mounted_package)),
          app0(mount.filesystem) {}

    abrj::NapsApplicationMount mount;
    std::shared_ptr<const abrj::IReadOnlyPackageFileSystem> app0;
};

void set_error(char* destination, const std::uint64_t capacity,
               const std::string_view message) noexcept {
    if (destination == nullptr || capacity == 0 ||
        capacity > static_cast<std::uint64_t>(
            (std::numeric_limits<std::size_t>::max)())) {
        return;
    }
    const auto count = std::min<std::size_t>(
        message.size(), static_cast<std::size_t>(capacity - 1));
    if (count != 0) std::memcpy(destination, message.data(), count);
    destination[count] = '\0';
}

std::filesystem::path path_from_utf8(const char* value) {
    if (value == nullptr || *value == '\0') {
        throw std::invalid_argument("Package path is empty.");
    }
    return std::filesystem::u8path(value);
}

PackageContext& context_from(abrj_package_handle package) {
    if (package == nullptr) {
        throw std::invalid_argument("Package handle is null.");
    }
    return *static_cast<PackageContext*>(package);
}

std::uint32_t public_kind(const abrj::PackageEntryKind kind) {
    switch (kind) {
    case abrj::PackageEntryKind::File:
        return ABRJ_PACKAGE_FILE;
    case abrj::PackageEntryKind::Directory:
        return ABRJ_PACKAGE_DIRECTORY;
    }
    throw abrj::PackageFilesystemError("Package entry has an unknown type.");
}

#if defined(_WIN32)
constexpr std::int32_t kExpectedKrakenAbi = 1;

using KrakenAbiVersionFunction = int(__cdecl*)();
using KrakenDecodeBlockFunction = int(__cdecl*)(
    const std::uint8_t* source,
    std::int32_t source_length,
    std::int32_t codec_flags,
    std::int32_t even_compressed_length,
    std::uint8_t* destination,
    std::int32_t destination_length);

class NativeAotKrakenDecoder final : public abrj::INapsBlockDecoder {
public:
    NativeAotKrakenDecoder(HMODULE module, KrakenDecodeBlockFunction decode)
        : module_(module), decode_(decode) {}

    ~NativeAotKrakenDecoder() override {
        if (module_ != nullptr) FreeLibrary(module_);
    }

    bool decode_kraken_block(
        const std::span<const std::uint8_t> encoded,
        const std::uint8_t codec_flags,
        const std::uint32_t even_length,
        const std::span<std::uint8_t> decoded_output) const override {
        constexpr std::size_t maximum_block_size = 0x40000;
        if (decode_ == nullptr || encoded.empty() ||
            encoded.size() > maximum_block_size || decoded_output.empty() ||
            decoded_output.size() > maximum_block_size ||
            even_length > encoded.size() ||
            encoded.size() > static_cast<std::size_t>(
                (std::numeric_limits<std::int32_t>::max)()) ||
            decoded_output.size() > static_cast<std::size_t>(
                (std::numeric_limits<std::int32_t>::max)())) {
            return false;
        }

        return decode_(
            encoded.data(),
            static_cast<std::int32_t>(encoded.size()),
            static_cast<std::int32_t>(codec_flags),
            static_cast<std::int32_t>(even_length),
            decoded_output.data(),
            static_cast<std::int32_t>(decoded_output.size())) == 0;
    }

private:
    HMODULE module_{nullptr};
    KrakenDecodeBlockFunction decode_{nullptr};
};

std::shared_ptr<const abrj::INapsBlockDecoder> load_native_kraken_decoder() {
    std::vector<wchar_t> executable_path(32768, L'\0');
    const auto length = GetModuleFileNameW(
        nullptr, executable_path.data(),
        static_cast<DWORD>(executable_path.size()));
    if (length == 0 ||
        length >= static_cast<DWORD>(executable_path.size())) {
        return {};
    }

    const std::filesystem::path executable(
        std::wstring(executable_path.data(), length));
    const auto plugin_path =
        executable.parent_path() / L"ABRJKrakenDecoder.dll";
    const auto module = LoadLibraryExW(
        plugin_path.c_str(), nullptr,
        LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (module == nullptr) return {};

    const auto version = reinterpret_cast<KrakenAbiVersionFunction>(
        GetProcAddress(module, "abrj_kraken_abi_version"));
    const auto decode = reinterpret_cast<KrakenDecodeBlockFunction>(
        GetProcAddress(module, "abrj_kraken_decode_block"));
    if (version == nullptr || decode == nullptr ||
        version() != kExpectedKrakenAbi) {
        FreeLibrary(module);
        return {};
    }

    return std::make_shared<NativeAotKrakenDecoder>(module, decode);
}
#endif

std::shared_ptr<const abrj::INapsBlockDecoder> native_kraken_decoder() {
#if defined(_WIN32)
    static const auto decoder = load_native_kraken_decoder();
    return decoder;
#else
    return {};
#endif
}

} // namespace

extern "C" {

std::uint32_t abrj_package_abi_version(void) {
    return ABRJ_PACKAGE_PROVIDER_ABI_VERSION;
}

abrj_package_handle abrj_package_open_utf8(
    const char* package_path_utf8,
    char* error_utf8,
    const std::uint64_t error_capacity) {
    try {
        const auto path = path_from_utf8(package_path_utf8);
        auto source = std::make_shared<abrj::ReadOnlyFileByteSource>(path);
        auto mounted = abrj::mount_naps_application_package(
            source, native_kraken_decoder());
        mounted.application_filesystem->require_directly_readable_files();
        return new PackageContext(std::move(mounted));
    } catch (const std::exception& error) {
        set_error(error_utf8, error_capacity, error.what());
        return nullptr;
    } catch (...) {
        set_error(error_utf8, error_capacity,
                  "Unknown error while opening the PS5 package.");
        return nullptr;
    }
}

void abrj_package_close(abrj_package_handle package) {
    delete static_cast<PackageContext*>(package);
}

std::int32_t abrj_package_stat(
    abrj_package_handle package,
    const char* relative_path_utf8,
    std::uint64_t* entry_id,
    std::uint32_t* entry_kind,
    std::uint64_t* entry_size,
    char* error_utf8,
    const std::uint64_t error_capacity) {
    try {
        if (relative_path_utf8 == nullptr || entry_id == nullptr ||
            entry_kind == nullptr || entry_size == nullptr) {
            throw std::invalid_argument("Package stat received a null argument.");
        }
        const auto found = context_from(package).app0->stat(relative_path_utf8);
        if (!found) return 0;
        *entry_id = found->id;
        *entry_kind = public_kind(found->kind);
        *entry_size = found->size;
        return 1;
    } catch (const std::exception& error) {
        set_error(error_utf8, error_capacity, error.what());
        return -1;
    } catch (...) {
        set_error(error_utf8, error_capacity,
                  "Unknown error while looking up a package path.");
        return -1;
    }
}

std::int32_t abrj_package_list_count(
    abrj_package_handle package,
    const char* relative_directory_utf8,
    std::uint64_t* entry_count,
    char* error_utf8,
    const std::uint64_t error_capacity) {
    try {
        if (relative_directory_utf8 == nullptr || entry_count == nullptr) {
            throw std::invalid_argument("Package list received a null argument.");
        }
        const auto entries = context_from(package).app0->list(
            relative_directory_utf8);
        *entry_count = entries.size();
        return 0;
    } catch (const std::exception& error) {
        set_error(error_utf8, error_capacity, error.what());
        return -1;
    } catch (...) {
        set_error(error_utf8, error_capacity,
                  "Unknown error while listing a package directory.");
        return -1;
    }
}

std::int32_t abrj_package_list_item(
    abrj_package_handle package,
    const char* relative_directory_utf8,
    const std::uint64_t index,
    char* name_utf8,
    const std::uint64_t name_capacity,
    std::uint32_t* entry_kind,
    std::uint64_t* entry_id,
    std::uint64_t* entry_size,
    char* error_utf8,
    const std::uint64_t error_capacity) {
    try {
        if (relative_directory_utf8 == nullptr || name_utf8 == nullptr ||
            name_capacity == 0 || entry_kind == nullptr ||
            entry_id == nullptr || entry_size == nullptr ||
            name_capacity > static_cast<std::uint64_t>(
                (std::numeric_limits<std::size_t>::max)())) {
            throw std::invalid_argument("Package list-item received an invalid argument.");
        }

        const auto entries = context_from(package).app0->list(
            relative_directory_utf8);
        if (index >= entries.size()) {
            throw std::out_of_range("Package directory index is outside the listing.");
        }

        const auto& entry = entries[static_cast<std::size_t>(index)];
        const auto separator = entry.path.find_last_of('/');
        const std::string_view name = separator == std::string::npos
            ? std::string_view(entry.path)
            : std::string_view(entry.path).substr(separator + 1);
        if (name.size() >= static_cast<std::size_t>(name_capacity)) {
            throw std::length_error("Package child name buffer is too small.");
        }
        std::memcpy(name_utf8, name.data(), name.size());
        name_utf8[name.size()] = '\0';
        *entry_kind = public_kind(entry.kind);
        *entry_id = entry.id;
        *entry_size = entry.size;
        return 0;
    } catch (const std::exception& error) {
        set_error(error_utf8, error_capacity, error.what());
        return -1;
    } catch (...) {
        set_error(error_utf8, error_capacity,
                  "Unknown error while reading a package directory entry.");
        return -1;
    }
}

std::int32_t abrj_package_read_at(
    abrj_package_handle package,
    const std::uint64_t entry_id,
    const std::uint64_t offset,
    std::uint8_t* destination,
    const std::uint64_t destination_capacity,
    std::uint64_t* bytes_read,
    char* error_utf8,
    const std::uint64_t error_capacity) {
    try {
        if (bytes_read == nullptr ||
            (destination == nullptr && destination_capacity != 0) ||
            destination_capacity > static_cast<std::uint64_t>(
                (std::numeric_limits<std::size_t>::max)())) {
            throw std::invalid_argument("Package read received an invalid buffer.");
        }
        *bytes_read = 0;
        const auto output = std::span<std::uint8_t>(
            destination, static_cast<std::size_t>(destination_capacity));
        *bytes_read = context_from(package).app0->read_at(
            entry_id, offset, output);
        return 0;
    } catch (const std::exception& error) {
        set_error(error_utf8, error_capacity, error.what());
        return -1;
    } catch (...) {
        set_error(error_utf8, error_capacity,
                  "Unknown error while reading a package range.");
        return -1;
    }
}

} // extern "C"
