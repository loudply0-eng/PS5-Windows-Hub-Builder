#include "prx/libc/include/AppArchive.hpp"
#include "prx/libc/include/General.hpp"

#include <zarchive/zarchivereader.h>

#include <algorithm>
#include <limits>
#include <map>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <string_view>
#include <unordered_map>
#include <array>
#include <vector>
#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

namespace {

struct Archive {
    std::mutex mutex;
    bool opened = false;
    std::unique_ptr<ZArchiveReader> reader;
    std::filesystem::path path;
    std::filesystem::path app0;
#ifdef _WIN32
    HMODULE packageModule = nullptr;
    void* package = nullptr;
    std::mutex packagePathMutex;
    std::unordered_map<std::uint64_t, std::string> packagePathsById;
    std::uint32_t (__cdecl* packageAbiVersion)() = nullptr;
    void (__cdecl* packageClose)(void*) = nullptr;
    std::int32_t (__cdecl* packageStat)(void*, const char*, std::uint64_t*, std::uint32_t*, std::uint64_t*, char*, std::uint64_t) = nullptr;
    std::int32_t (__cdecl* packageListCount)(void*, const char*, std::uint64_t*, char*, std::uint64_t) = nullptr;
    std::int32_t (__cdecl* packageListItem)(void*, const char*, std::uint64_t, char*, std::uint64_t, std::uint32_t*, std::uint64_t*, std::uint64_t*, char*, std::uint64_t) = nullptr;
    std::int32_t (__cdecl* packageReadAt)(void*, std::uint64_t, std::uint64_t, std::uint8_t*, std::uint64_t, std::uint64_t*, char*, std::uint64_t) = nullptr;
#endif
};

Archive& State() {
    static auto* archive = new Archive;
    return *archive;
}


#ifdef _WIN32
std::wstring AppArchivePackageEnvironment() {
    const DWORD required = GetEnvironmentVariableW(L"ABRJ_APP0_PKG", nullptr, 0);
    if (required == 0) return {};
    if (required > 32768) throw std::runtime_error("ABRJ_APP0_PKG exceeds the Windows path limit");
    std::wstring value(required, L'\0');
    const DWORD copied = GetEnvironmentVariableW(L"ABRJ_APP0_PKG", value.data(), required);
    if (copied == 0 || copied >= required) throw std::runtime_error("Cannot read ABRJ_APP0_PKG");
    value.resize(copied);
    return value;
}

std::string WideToUtf8(const std::wstring& value) {
    if (value.empty()) return {};
    const int required = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS,
        value.data(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    if (required <= 0) throw std::runtime_error("Cannot encode the package path as UTF-8");
    std::string result(static_cast<std::size_t>(required), '\0');
    if (WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, value.data(),
            static_cast<int>(value.size()), result.data(), required, nullptr, nullptr) != required)
        throw std::runtime_error("Cannot encode the package path as UTF-8");
    return result;
}

std::filesystem::path HostExecutableDirectory() {
    std::vector<wchar_t> path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
    if (length == 0 || length >= path.size()) throw std::runtime_error("Cannot resolve the AnyPS5 executable path");
    return std::filesystem::path(std::wstring(path.data(), length)).parent_path();
}

void LoadPackageProvider(Archive& archive, const std::wstring& packagePath) {
    const auto library = HostExecutableDirectory() / L"ABRJPackageProvider.dll";
    archive.packageModule = LoadLibraryExW(library.c_str(), nullptr,
        LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!archive.packageModule) {
        throw std::runtime_error("ABRJPackageProvider.dll is missing beside AnyPS5: " + library.string());
    }
    const auto symbol = [&](const char* name) {
        auto address = GetProcAddress(archive.packageModule, name);
        if (!address) throw std::runtime_error(std::string("ABRJPackageProvider.dll is missing export ") + name);
        return address;
    };
    archive.packageAbiVersion = reinterpret_cast<decltype(archive.packageAbiVersion)>(symbol("abrj_package_abi_version"));
    archive.packageClose = reinterpret_cast<decltype(archive.packageClose)>(symbol("abrj_package_close"));
    archive.packageStat = reinterpret_cast<decltype(archive.packageStat)>(symbol("abrj_package_stat"));
    archive.packageListCount = reinterpret_cast<decltype(archive.packageListCount)>(symbol("abrj_package_list_count"));
    archive.packageListItem = reinterpret_cast<decltype(archive.packageListItem)>(symbol("abrj_package_list_item"));
    archive.packageReadAt = reinterpret_cast<decltype(archive.packageReadAt)>(symbol("abrj_package_read_at"));
    constexpr std::uint32_t expectedAbi = 1;
    if (archive.packageAbiVersion() != expectedAbi)
        throw std::runtime_error("ABRJPackageProvider.dll ABI version mismatch");
    const auto utf8Path = WideToUtf8(packagePath);
    std::array<char, 2048> error{};
    archive.package = reinterpret_cast<void* (__cdecl*)(const char*, char*, std::uint64_t)>(
        symbol("abrj_package_open_utf8"))(utf8Path.c_str(), error.data(), error.size());
    if (!archive.package) {
        throw std::runtime_error(std::string("Cannot mount PS5 PKG/FPKG: ") + error.data());
    }
    archive.path = std::filesystem::path(packagePath);
}

template <typename Function>
void CheckPackageProviderResult(const Function& function, const char* operation) {
    if (function == nullptr) throw std::logic_error(std::string(operation) + ": package provider is not initialized");
}
#endif

std::string PathRelativeUtf8(const std::string& value) {
    return value;
}

std::string_view PackageKindName(std::uint32_t kind) {
    if (kind == 1) return "file";
    if (kind == 2) return "directory";
    return "unknown";
}

bool SameComponent(std::string_view left, std::string_view right) {
    if (left.size() != right.size()) return false;
    const auto fold = [](unsigned char value) { return value >= 'A' && value <= 'Z' ? value + ('a' - 'A') : value; };
    for (std::size_t i = 0; i < left.size(); ++i) if (fold(left[i]) != fold(right[i])) return false;
    return true;
}

Archive& Opened() {
    auto& archive = State();
    {
        std::lock_guard lock(archive.mutex);
        if (archive.opened) return archive;
    }
    const auto app0 = ResolveDiskPath_nid_no_patch("/app0").lexically_normal();
    std::lock_guard lock(archive.mutex);
    if (archive.opened) return archive;
    archive.app0 = app0;
#ifdef _WIN32
    const auto packagePath = AppArchivePackageEnvironment();
    if (!packagePath.empty()) {
        LoadPackageProvider(archive, packagePath);
        archive.opened = true;
        return archive;
    }
#endif
    auto candidate = app0;
    candidate += ".zar";
    std::error_code error;
    if (std::filesystem::is_regular_file(candidate, error)) {
        archive.reader.reset(ZArchiveReader::OpenFromFile(candidate));
        if (!archive.reader) throw std::runtime_error("app0.zar is not a readable ZArchive: " + candidate.string());
        archive.path = candidate;
    }
    archive.opened = true;
    return archive;
}

bool ArchiveRelative(const Archive& archive, const std::filesystem::path& hostPath, std::string& relative) {
    const auto normal = hostPath.lexically_normal();
    auto part = normal.begin();
    for (const auto& component : archive.app0) {
        if (part == normal.end() || !SameComponent(part->generic_string(), component.generic_string())) return false;
        ++part;
    }
    relative.clear();
    for (; part != normal.end(); ++part) {
        const auto name = part->generic_string();
        if (name.empty() || name == ".") continue;
        if (name == "..") return false;
        if (!relative.empty()) relative += '/';
        relative += name;
    }
    return true;
}

struct AppArchiveOpenFile {
    AppArchiveNode node;
    std::uint64_t position = 0;
    std::mutex mutex;
};

std::mutex g_descriptorMutex;
std::map<int, std::shared_ptr<AppArchiveOpenFile>> g_descriptors;

std::shared_ptr<AppArchiveOpenFile> Attached(int descriptor) {
    std::lock_guard lock(g_descriptorMutex);
    const auto found = g_descriptors.find(descriptor);
    return found == g_descriptors.end() ? nullptr : found->second;
}

ZArchiveReader& Reader(std::uint64_t handle) {
    auto& archive = Opened();
    if (!archive.reader) throw std::logic_error("ZArchive handle " + std::to_string(handle) + " used without a ZArchive");
    return *archive.reader;
}

}

extern "C" {

bool AppArchiveLookup_nid_no_patch(const std::filesystem::path& hostPath, AppArchiveNode* node) {
    if (node == nullptr) throw std::invalid_argument("AppArchiveLookup: null node");
    auto& archive = Opened();
    std::string relative;
    if (!ArchiveRelative(archive, hostPath, relative)) return false;
#ifdef _WIN32
    if (archive.package != nullptr) {
        CheckPackageProviderResult(archive.packageStat, "AppArchiveLookup");
        std::uint64_t id = 0;
        std::uint64_t size = 0;
        std::uint32_t kind = 0;
        std::array<char, 2048> error{};
        const int result = archive.packageStat(archive.package, relative.c_str(),
            &id, &kind, &size, error.data(), error.size());
        if (result < 0) throw std::runtime_error(std::string("ABRJ package stat failed: ") + error.data());
        if (result == 0) return false;
        if (kind != 1 && kind != 2) throw std::runtime_error("ABRJ package provider returned an invalid entry type");
        node->Handle = id;
        node->Directory = kind == 2;
        node->Size = node->Directory ? 0 : size;
        {
            std::lock_guard lock(archive.packagePathMutex);
            archive.packagePathsById[id] = relative;
        }
        return true;
    }
#endif
    if (!archive.reader) return false;
    const auto handle = archive.reader->LookUp(relative);
    if (handle == ZARCHIVE_INVALID_NODE) return false;
    node->Handle = static_cast<std::uint64_t>(handle);
    node->Directory = archive.reader->IsDirectory(handle);
    node->Size = node->Directory ? 0 : archive.reader->GetFileSize(handle);
    return true;
}

std::uint64_t AppArchiveRead_nid_no_patch(std::uint64_t handle, std::uint64_t offset, void* buffer, std::uint64_t length) {
    auto& archive = Opened();
#ifdef _WIN32
    if (archive.package != nullptr) {
        CheckPackageProviderResult(archive.packageReadAt, "AppArchiveRead");
        if (length == 0) return 0;
        if (buffer == nullptr) throw std::invalid_argument("AppArchiveRead: null buffer");
        std::uint64_t read = 0;
        std::array<char, 2048> error{};
        if (archive.packageReadAt(archive.package, handle, offset,
                static_cast<std::uint8_t*>(buffer), length, &read,
                error.data(), error.size()) != 0)
            throw std::runtime_error(std::string("ABRJ package read failed: ") + error.data());
        return read;
    }
#endif
    auto& reader = Reader(handle);
    const auto zarHandle = static_cast<ZArchiveNodeHandle>(handle);
    if (!reader.IsFile(zarHandle)) throw std::invalid_argument("AppArchiveRead: handle " + std::to_string(handle) + " is not a file");
    const auto size = reader.GetFileSize(zarHandle);
    if (length == 0 || offset >= size) return 0;
    if (buffer == nullptr) throw std::invalid_argument("AppArchiveRead: null buffer");
    const auto expected = std::min(length, size - offset);
    const auto read = reader.ReadFromFile(zarHandle, offset, length, buffer);
    if (read != expected) throw std::runtime_error("ZArchive is damaged: a compressed block of handle " + std::to_string(handle) + " cannot be read");
    return read;
}

std::vector<AppArchiveDirectoryEntry> AppArchiveList_nid_no_patch(std::uint64_t handle) {
    auto& archive = Opened();
#ifdef _WIN32
    if (archive.package != nullptr) {
        std::string relative;
        {
            std::lock_guard lock(archive.packagePathMutex);
            const auto found = archive.packagePathsById.find(handle);
            if (found == archive.packagePathsById.end())
                throw std::invalid_argument("AppArchiveList: unknown package entry handle " + std::to_string(handle));
            relative = found->second;
        }
        const auto path = relative.empty() ? archive.app0 : archive.app0 / std::filesystem::u8path(relative);
        return AppArchiveListDirectory_nid_no_patch(path);
    }
#endif
    auto& reader = Reader(handle);
    const auto zarHandle = static_cast<ZArchiveNodeHandle>(handle);
    if (!reader.IsDirectory(zarHandle)) throw std::invalid_argument("AppArchiveList: handle " + std::to_string(handle) + " is not a directory");
    std::vector<AppArchiveDirectoryEntry> entries;
    const auto count = reader.GetDirEntryCount(zarHandle);
    entries.reserve(count);
    for (std::uint32_t index = 0; index < count; ++index) {
        ZArchiveReader::DirEntry entry{};
        if (!reader.GetDirEntry(zarHandle, index, entry)) throw std::runtime_error("ZArchive is damaged: directory entry " + std::to_string(index) + " cannot be read");
        entries.push_back({std::string(entry.name), entry.isDirectory, 0, entry.size});
    }
    return entries;
}

std::vector<AppArchiveDirectoryEntry> AppArchiveListDirectory_nid_no_patch(const std::filesystem::path& hostPath) {
    auto& archive = Opened();
#ifdef _WIN32
    if (archive.package != nullptr) {
        std::string relative;
        if (!ArchiveRelative(archive, hostPath, relative))
            throw std::invalid_argument("AppArchiveListDirectory: path is outside the package-backed app0 root");
        AppArchiveNode directory{};
        if (!AppArchiveLookup_nid_no_patch(hostPath, &directory) || !directory.Directory)
            throw std::invalid_argument("AppArchiveListDirectory: path is not a package directory");
        CheckPackageProviderResult(archive.packageListCount, "AppArchiveListDirectory");
        CheckPackageProviderResult(archive.packageListItem, "AppArchiveListDirectory");
        std::uint64_t count = 0;
        std::array<char, 2048> error{};
        if (archive.packageListCount(archive.package, relative.c_str(), &count, error.data(), error.size()) != 0)
            throw std::runtime_error(std::string("ABRJ package list failed: ") + error.data());
        if (count > 250000) throw std::runtime_error("ABRJ package directory exceeds the 250,000-entry safety limit");
        std::vector<AppArchiveDirectoryEntry> result;
        result.reserve(static_cast<std::size_t>(count));
        for (std::uint64_t index = 0; index < count; ++index) {
            std::array<char, 4096> name{};
            std::uint32_t kind = 0;
            std::uint64_t id = 0;
            std::uint64_t size = 0;
            if (archive.packageListItem(archive.package, relative.c_str(), index,
                    name.data(), name.size(), &kind, &id, &size,
                    error.data(), error.size()) != 0)
                throw std::runtime_error(std::string("ABRJ package directory entry failed: ") + error.data());
            if (kind != 1 && kind != 2) throw std::runtime_error("ABRJ package provider returned an invalid child type");
            result.push_back({std::string(name.data()), kind == 2, id, size});
        }
        return result;
    }
#endif
    AppArchiveNode directory{};
    if (!AppArchiveLookup_nid_no_patch(hostPath, &directory) || !directory.Directory)
        throw std::invalid_argument("AppArchiveListDirectory: path is not an app0 archive directory");
    auto entries = AppArchiveList_nid_no_patch(directory.Handle);
    for (auto& entry : entries) {
        AppArchiveNode node{};
        std::u8string name;
        name.reserve(entry.Name.size());
        for (const unsigned char value : entry.Name) name.push_back(static_cast<char8_t>(value));
        if (!AppArchiveLookup_nid_no_patch(hostPath / std::filesystem::path(name), &node))
            throw std::runtime_error("app0 archive is damaged: directory child " + entry.Name + " cannot be looked up");
        entry.Handle = node.Handle;
        entry.Size = node.Size;
    }
    return entries;
}

std::vector<AppArchiveDirectoryEntry> AppArchiveListUnshadowedDirectory_nid_no_patch(const std::filesystem::path& hostPath, const std::vector<std::string>& hostNames) {
    auto entries = AppArchiveListDirectory_nid_no_patch(hostPath);
    entries.erase(std::remove_if(entries.begin(), entries.end(), [&hostNames](const AppArchiveDirectoryEntry& entry) {
        return std::any_of(hostNames.begin(), hostNames.end(), [&entry](const std::string& name) {
            return SameComponent(name, entry.Name);
        });
    }), entries.end());
    return entries;
}

bool AppArchiveNameMatches_nid_no_patch(const std::string& left, const std::string& right) {
    return SameComponent(left, right);
}

void AppArchiveReady_nid_no_patch() {
    (void)Opened();
}

void AppArchiveRefuseOnly_nid_no_patch(const std::filesystem::path& hostPath, const char* guestPath, const char* operation) {
#ifdef _WIN32
    if (Opened().package != nullptr) return;
#endif
    if (!AppArchiveOnly_nid_no_patch(hostPath)) return;
    NotImplemented_nid_no_patch((std::string(operation) + " " + guestPath + " in app0 package archive").c_str());
}

void AppArchiveRefuseMergedListing_nid_no_patch(const std::filesystem::path& hostPath, const char* guestPath) {
#ifdef _WIN32
    if (Opened().package != nullptr) return;
#endif
    if (AppArchiveHasDirectory_nid_no_patch(hostPath))
        NotImplemented_nid_no_patch((std::string("listing ") + guestPath + " merged with app0.zar").c_str());
}

void AppArchiveRefuseDescriptor_nid_no_patch(int descriptor, const char* operation) {
    if (AppArchiveDescriptor_nid_no_patch(descriptor, nullptr, nullptr)) NotImplemented_nid_no_patch((std::string(operation) + " of a file read from app0 archive").c_str());
}

std::filesystem::path AppArchivePath_nid_no_patch() {
    return Opened().path;
}

bool AppArchiveOnly_nid_no_patch(const std::filesystem::path& hostPath) {
    auto& archive = Opened();
    #ifdef _WIN32
    if (!archive.reader && archive.package == nullptr) return false;
#else
    if (!archive.reader) return false;
#endif
    std::error_code error;
    const auto status = std::filesystem::symlink_status(hostPath, error);
    if (std::filesystem::exists(status) || (error && error != std::errc::no_such_file_or_directory)) return false;
    AppArchiveNode node{};
    return AppArchiveLookup_nid_no_patch(hostPath, &node);
}

bool AppArchiveHasDirectory_nid_no_patch(const std::filesystem::path& hostPath) {
    AppArchiveNode node{};
    return AppArchiveLookup_nid_no_patch(hostPath, &node) && node.Directory;
}

void AppArchiveAttach_nid_no_patch(int descriptor, const AppArchiveNode& node) {
    if (node.Directory) throw std::invalid_argument("AppArchiveAttach: descriptor " + std::to_string(descriptor) + " cannot hold an app0.zar directory");
    auto file = std::make_shared<AppArchiveOpenFile>();
    file->node = node;
    std::lock_guard lock(g_descriptorMutex);
    g_descriptors[descriptor] = std::move(file);
}

void AppArchiveShare_nid_no_patch(int from, int to) {
    std::lock_guard lock(g_descriptorMutex);
    const auto found = g_descriptors.find(from);
    if (found == g_descriptors.end()) g_descriptors.erase(to);
    else g_descriptors[to] = found->second;
}

void AppArchiveDetach_nid_no_patch(int descriptor) {
    std::lock_guard lock(g_descriptorMutex);
    g_descriptors.erase(descriptor);
}

bool AppArchiveDescriptor_nid_no_patch(int descriptor, AppArchiveNode* node, std::uint64_t* position) {
    const auto file = Attached(descriptor);
    if (!file) return false;
    std::lock_guard lock(file->mutex);
    if (node != nullptr) *node = file->node;
    if (position != nullptr) *position = file->position;
    return true;
}

bool AppArchiveDescriptorRead_nid_no_patch(int descriptor, const AppArchiveBuffer* buffers, int count, const std::int64_t* offset, std::uint64_t* read) {
    const auto file = Attached(descriptor);
    if (!file) return false;
    if (read == nullptr || count < 0 || (buffers == nullptr && count != 0)) throw std::invalid_argument("AppArchiveDescriptorRead: invalid arguments for descriptor " + std::to_string(descriptor));
    if (offset != nullptr && *offset < 0) throw std::invalid_argument("AppArchiveDescriptorRead: negative offset for descriptor " + std::to_string(descriptor));
    std::lock_guard lock(file->mutex);
    auto cursor = offset != nullptr ? static_cast<std::uint64_t>(*offset) : file->position;
    std::uint64_t total = 0;
    for (int i = 0; i < count; ++i) {
        const auto done = AppArchiveRead_nid_no_patch(file->node.Handle, cursor, buffers[i].Base, buffers[i].Length);
        cursor += done;
        total += done;
        if (done < buffers[i].Length) break;
    }
    if (offset == nullptr) file->position = cursor;
    *read = total;
    return true;
}

bool AppArchiveDescriptorSeek_nid_no_patch(int descriptor, std::int64_t offset, int whence, std::int64_t* position) {
    const auto file = Attached(descriptor);
    if (!file) return false;
    if (position == nullptr) throw std::invalid_argument("AppArchiveDescriptorSeek: null position");
    std::lock_guard lock(file->mutex);
    constexpr auto limit = std::numeric_limits<std::int64_t>::max();
    std::int64_t base = 0;
    if (whence == 1) base = static_cast<std::int64_t>(file->position);
    else if (whence == 2) base = static_cast<std::int64_t>(file->node.Size);
    else if (whence != 0) throw std::invalid_argument("AppArchiveDescriptorSeek: invalid whence " + std::to_string(whence));
    if ((offset > 0 && base > limit - offset) || base + offset < 0) {
        *position = -1;
        return true;
    }
    file->position = static_cast<std::uint64_t>(base + offset);
    *position = base + offset;
    return true;
}

}
