#include <Cli.hpp>
#include <io/NativePath.hpp>
#include <domain/Types.hpp>
#include <filesystem>
#include <iostream>
#include <limits>
#include <string>
#include <string_view>
#include <cstdlib>
#include <cerrno>
#include <vector>
#include <algorithm>
#include <cwchar>

#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

namespace Cli {

#ifdef _WIN32
namespace {

std::vector<wchar_t> BuildChildEnvironment(const std::wstring& packagePath) {
    LPWCH raw = GetEnvironmentStringsW();
    if (raw == nullptr) throw Domain::RelinkerException("Cannot read the parent process environment.");

    std::vector<std::wstring> entries;
    try {
        for (const wchar_t* cursor = raw; *cursor != L'\0';) {
            std::wstring entry(cursor);
            cursor += entry.size() + 1;
            const auto separator = entry.find(L'=', entry.empty() || entry.front() != L'=' ? 0 : 1);
            if (separator != std::wstring::npos) {
                const auto name = entry.substr(0, separator);
                if (!packagePath.empty() && _wcsicmp(name.c_str(), L"ABRJ_APP0_PKG") == 0) continue;
            }
            entries.push_back(std::move(entry));
        }
    } catch (...) {
        FreeEnvironmentStringsW(raw);
        throw;
    }
    FreeEnvironmentStringsW(raw);

    if (!packagePath.empty()) entries.emplace_back(L"ABRJ_APP0_PKG=" + packagePath);
    std::sort(entries.begin(), entries.end(), [](const auto& left, const auto& right) {
        return _wcsicmp(left.c_str(), right.c_str()) < 0;
    });

    std::size_t total = 1;
    for (const auto& entry : entries) total += entry.size() + 1;
    std::vector<wchar_t> result;
    result.reserve(total);
    for (const auto& entry : entries) {
        result.insert(result.end(), entry.begin(), entry.end());
        result.push_back(L'\0');
    }
    result.push_back(L'\0');
    return result;
}

}
#endif

int Autorun(const std::string& absPath, bool toWindows, const std::string& app0PackagePath) {
    if (!toWindows) {
        const auto path = Io::NativePath(absPath);
        constexpr auto executable = std::filesystem::perms::owner_exec | std::filesystem::perms::group_exec | std::filesystem::perms::others_exec;
        if ((std::filesystem::status(path).permissions() & executable) != executable)
            std::filesystem::permissions(path, executable, std::filesystem::perm_options::add);
    }

    int rawCode = 0;
    int exitCode = 0;

#ifdef _WIN32
    std::wstring command = L"\"" + Io::NativePath(absPath).wstring() + L"\"";
    auto environment = BuildChildEnvironment(app0PackagePath.empty() ? std::wstring{} : Io::NativePath(app0PackagePath).wstring());
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    const DWORD flags = environment.empty() ? 0 : CREATE_UNICODE_ENVIRONMENT;
    if (!CreateProcessW(nullptr, command.data(), nullptr, nullptr, FALSE, flags,
                        environment.empty() ? nullptr : environment.data(),
                        nullptr, &startup, &process))
        throw Domain::RelinkerException("Cannot run the output executable: " + absPath);
    if (WaitForSingleObject(process.hProcess, INFINITE) != WAIT_OBJECT_0) {
        const unsigned long waitError = GetLastError();
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        throw Domain::RelinkerException("Cannot wait for the output executable: " + absPath + " (error " + std::to_string(waitError) + ")");
    }
    unsigned long rawExitCode = 0;
    if (!GetExitCodeProcess(process.hProcess, &rawExitCode)) {
        const unsigned long exitError = GetLastError();
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        throw Domain::RelinkerException("Cannot read the output executable exit code: " + absPath + " (error " + std::to_string(exitError) + ")");
    }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    rawCode = static_cast<int>(rawExitCode);
    exitCode = rawCode;
    std::cout << "\nExit code: " << rawCode << '\n';
#else
    std::string cmd = "'";
    for (const char character : absPath) {
        if (character == '\'') cmd += "'\\''";
        else cmd += character;
    }
    cmd += '\'';
    rawCode = std::system(cmd.c_str());

    if (rawCode == -1) {
        const int runError = errno;
        throw Domain::RelinkerException("Cannot run or wait for the output executable: " + absPath + " (error " + std::to_string(runError) + ")");
    }
    const int signal = rawCode & 0x7F;
    exitCode = signal ? 128 + signal : (rawCode >> 8) & 0xFF;
    std::cout << "\nRaw exit code: " << rawCode << "; Unpacked: " << exitCode << '\n';
#endif

    const char* noPause = std::getenv("ANYPS5_AUTORUN_NO_PAUSE");
    if (!noPause || std::string_view(noPause) != "1") {
        std::cout << "\nPress Enter to exit...\n";
        std::cin.ignore((std::numeric_limits<std::streamsize>::max)(), '\n');
    }

    return exitCode;
}

}
