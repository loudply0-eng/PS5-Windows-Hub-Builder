#!/usr/bin/env python3
"""Apply a pinned, minimal KytyPS5 source patch for read-only PKG/FPKG mounting."""
from pathlib import Path
import sys

root = Path(sys.argv[1]).resolve()

def replace_once(path: Path, old: str, new: str) -> None:
    source = path.read_text(encoding="utf-8")
    count = source.count(old)
    if count != 1:
        raise SystemExit(f"{path}: expected exactly one patch anchor, found {count}: {old[:90]!r}")
    path.write_text(source.replace(old, new, 1), encoding="utf-8", newline="\n")

archive = root / "src/common/archive.cpp"
replace_once(
    archive,
    '#include <algorithm>\n',
    '#include <algorithm>\n#include <array>\n#include <cstdio>\n#include <limits>\n'
    '#if KYTY_PLATFORM == KYTY_PLATFORM_WINDOWS\n#include <Windows.h>\n#endif\n'
)

backend = r'''
#if KYTY_PLATFORM == KYTY_PLATFORM_WINDOWS
// The provider is a separate C-ABI DLL so Kyty does not depend on the provider's C++ ABI.
// It exposes the same source-backed app0 tree used by the AnyPS5 integration.
class PkgArchiveReaderBackend final : public ArchiveReader {
public:
	using PackageHandle = void*;
	using AbiVersionFn = uint32_t(__cdecl*)();
	using OpenFn = PackageHandle(__cdecl*)(const char*, char*, uint64_t);
	using CloseFn = void(__cdecl*)(PackageHandle);
	using StatFn = int32_t(__cdecl*)(PackageHandle, const char*, uint64_t*, uint32_t*,
	                                 uint64_t*, char*, uint64_t);
	using ListCountFn = int32_t(__cdecl*)(PackageHandle, const char*, uint64_t*, char*, uint64_t);
	using ListItemFn = int32_t(__cdecl*)(PackageHandle, const char*, uint64_t, char*, uint64_t,
	                                     uint32_t*, uint64_t*, uint64_t*, char*, uint64_t);
	using ReadAtFn = int32_t(__cdecl*)(PackageHandle, uint64_t, uint64_t, uint8_t*, uint64_t,
	                                   uint64_t*, char*, uint64_t);

	~PkgArchiveReaderBackend() override {
		if (package_ != nullptr && close_ != nullptr) {
			close_(package_);
		}
		if (module_ != nullptr) {
			FreeLibrary(module_);
		}
	}

	bool Open(const std::filesystem::path& package_path) {
		std::array<wchar_t, 32768> executable_path {};
		const DWORD path_length = GetModuleFileNameW(
		    nullptr, executable_path.data(), static_cast<DWORD>(executable_path.size()));
		if (path_length == 0 || path_length >= executable_path.size()) {
			std::fprintf(stderr, "ABRJ PKG: cannot resolve the emulator executable path.\n");
			return false;
		}

		const std::filesystem::path executable(
		    std::wstring(executable_path.data(), path_length));
		const auto provider_path = executable.parent_path() / L"ABRJPackageProvider.dll";
		module_ = LoadLibraryExW(provider_path.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
		if (module_ == nullptr) {
			std::fprintf(stderr, "ABRJ PKG: ABRJPackageProvider.dll is missing beside kyty_emulator.exe.\n");
			return false;
		}

		const auto version = reinterpret_cast<AbiVersionFn>(
		    GetProcAddress(module_, "abrj_package_abi_version"));
		open_ = reinterpret_cast<OpenFn>(GetProcAddress(module_, "abrj_package_open_utf8"));
		close_ = reinterpret_cast<CloseFn>(GetProcAddress(module_, "abrj_package_close"));
		stat_ = reinterpret_cast<StatFn>(GetProcAddress(module_, "abrj_package_stat"));
		list_count_ = reinterpret_cast<ListCountFn>(
		    GetProcAddress(module_, "abrj_package_list_count"));
		list_item_ = reinterpret_cast<ListItemFn>(
		    GetProcAddress(module_, "abrj_package_list_item"));
		read_at_ = reinterpret_cast<ReadAtFn>(GetProcAddress(module_, "abrj_package_read_at"));

		if (version == nullptr || open_ == nullptr || close_ == nullptr || stat_ == nullptr ||
		    list_count_ == nullptr || list_item_ == nullptr || read_at_ == nullptr ||
		    version() != 1) {
			std::fprintf(stderr, "ABRJ PKG: package provider ABI is incomplete or incompatible.\n");
			FreeLibrary(module_);
			module_ = nullptr;
			return false;
		}

		std::array<char, 2048> error {};
		const auto utf8_path = PathToGenericString(std::filesystem::absolute(package_path));
		package_ = open_(utf8_path.c_str(), error.data(), error.size());
		if (package_ == nullptr) {
			std::fprintf(stderr, "ABRJ PKG: %s\n",
			             error[0] == '\0' ? "cannot open this PKG/FPKG format." : error.data());
			FreeLibrary(module_);
			module_ = nullptr;
			return false;
		}
		return true;
	}

	std::optional<Entry> Find(std::string_view member) override {
		if (package_ == nullptr) {
			return {};
		}
		const std::string path(member);
		uint64_t id = 0;
		uint64_t size = 0;
		uint32_t kind = 0;
		std::array<char, 2048> error {};
		const int32_t status = stat_(
		    package_, path.c_str(), &id, &kind, &size, error.data(), error.size());
		if (status == 0) {
			return {};
		}
		if (status != 1 || (kind != 1 && kind != 2)) {
			if (status < 0) {
				std::fprintf(stderr, "ABRJ PKG stat: %s\n", error.data());
			}
			return {};
		}
		return Entry {id, size, kind == 1};
	}

	std::vector<File::DirEntry> List(std::string_view member) override {
		std::vector<File::DirEntry> result;
		if (package_ == nullptr) {
			return result;
		}
		const std::string path(member);
		uint64_t count = 0;
		std::array<char, 2048> error {};
		if (list_count_(package_, path.c_str(), &count, error.data(), error.size()) != 0 ||
		    count > (1u << 20u)) {
			if (error[0] != '\0') {
				std::fprintf(stderr, "ABRJ PKG list: %s\n", error.data());
			}
			return result;
		}
		result.reserve(static_cast<size_t>(count));
		for (uint64_t index = 0; index < count; ++index) {
			std::array<char, 4096> name {};
			uint32_t kind = 0;
			uint64_t id = 0;
			uint64_t size = 0;
			error.fill('\0');
			if (list_item_(package_, path.c_str(), index, name.data(), name.size(), &kind,
			               &id, &size, error.data(), error.size()) != 0 ||
			    (kind != 1 && kind != 2) ||
			    std::find(name.begin(), name.end(), '\0') == name.end() || name[0] == '\0') {
				if (error[0] != '\0') {
					std::fprintf(stderr, "ABRJ PKG list item: %s\n", error.data());
				}
				return {};
			}
			result.push_back({std::string(name.data()), kind == 1});
		}
		return result;
	}

	uint64_t Read(uint64_t id, uint64_t offset, uint32_t size, void* data) override {
		if (package_ == nullptr || (data == nullptr && size != 0)) {
			return 0;
		}
		uint64_t bytes_read = 0;
		std::array<char, 2048> error {};
		// The provider C ABI returns zero on success and -1 on failure.
		if (read_at_(package_, id, offset, static_cast<uint8_t*>(data), size, &bytes_read,
		             error.data(), error.size()) != 0 ||
		    bytes_read > size) {
			if (error[0] != '\0') {
				std::fprintf(stderr, "ABRJ PKG range read: %s\n", error.data());
			}
			return 0;
		}
		return bytes_read;
	}

private:
	HMODULE module_ = nullptr;
	PackageHandle package_ = nullptr;
	CloseFn close_ = nullptr;
	OpenFn open_ = nullptr;
	StatFn stat_ = nullptr;
	ListCountFn list_count_ = nullptr;
	ListItemFn list_item_ = nullptr;
	ReadAtFn read_at_ = nullptr;
};

std::shared_ptr<ArchiveReader> OpenPkgArchive(const std::filesystem::path& path) {
	auto reader = std::make_shared<PkgArchiveReaderBackend>();
	return reader->Open(path) ? reader : nullptr;
}
#endif
'''
replace_once(
    archive,
    'std::shared_ptr<ArchiveReader> OpenZArchive(const std::filesystem::path& path) {\n'
    '\tauto reader = std::unique_ptr<ZArchiveReader>(ZArchiveReader::OpenFromFile(path));\n'
    '\treturn reader ? std::make_shared<ZArchiveReaderBackend>(std::move(reader)) : nullptr;\n'
    '}\n',
    'std::shared_ptr<ArchiveReader> OpenZArchive(const std::filesystem::path& path) {\n'
    '\tauto reader = std::unique_ptr<ZArchiveReader>(ZArchiveReader::OpenFromFile(path));\n'
    '\treturn reader ? std::make_shared<ZArchiveReaderBackend>(std::move(reader)) : nullptr;\n'
    '}\n\n' + backend
)

replace_once(
    archive,
    'constexpr ArchiveFormat Formats[] = {{".zar", OpenZArchive}};',
    '#if KYTY_PLATFORM == KYTY_PLATFORM_WINDOWS\n'
    'constexpr ArchiveFormat Formats[] = {{".zar", OpenZArchive}, {".pkg", OpenPkgArchive},\n'
    '                                      {".fpkg", OpenPkgArchive}};\n'
    '#else\n'
    'constexpr ArchiveFormat Formats[] = {{".zar", OpenZArchive}};\n'
    '#endif'
)

test = root / "tests/ArchiveFileTests.cpp"
replace_once(
    test,
    '  Check(Common::IsSupportedArchive(archive_path) &&\n'
    '            Common::IsSupportedArchive("GAME.ZAR") &&\n'
    '            !Common::IsSupportedArchive("game.zip"),\n'
    '        "select an archive backend by supported extension");',
    '  Check(Common::IsSupportedArchive(archive_path) &&\n'
    '            Common::IsSupportedArchive("GAME.ZAR") &&\n'
    '            !Common::IsSupportedArchive("game.zip"),\n'
    '        "select an archive backend by supported extension");\n'
    '#if KYTY_PLATFORM == KYTY_PLATFORM_WINDOWS\n'
    '  Check(Common::IsSupportedArchive("GAME.PKG") &&\n'
    '            Common::IsSupportedArchive("GAME.FPKG"),\n'
    '        "select direct PKG and FPKG archive backends on Windows");\n'
    '#endif'
)

main = root / "src/main.cpp"
replace_once(
    main,
    '::printf("kyty_emulator --game <dir|elf|zar> [options]\\\\n\\\\n");',
    '::printf("kyty_emulator --game <dir|elf|zar|pkg|fpkg> [options]\\\\n\\\\n");'
)
replace_once(
    main,
    '"  --game <dir|elf|zar>                 Game directory, ELF, or ZArchive to load.\\\\n");',
    '"  --game <dir|elf|zar|pkg|fpkg>       Game directory, ELF, ZArchive, or PS5 PKG/FPKG.\\\\n");'
)

print("Applied Windows-only, read-only PKG/FPKG ArchiveReader bridge to KytyPS5.")
