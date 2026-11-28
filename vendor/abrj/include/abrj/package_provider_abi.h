#ifndef ABRJ_PACKAGE_PROVIDER_ABI_H
#define ABRJ_PACKAGE_PROVIDER_ABI_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#  if defined(ABRJ_PACKAGE_PROVIDER_BUILD)
#    define ABRJ_PACKAGE_API __declspec(dllexport)
#  else
#    define ABRJ_PACKAGE_API __declspec(dllimport)
#  endif
#else
#  define ABRJ_PACKAGE_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define ABRJ_PACKAGE_PROVIDER_ABI_VERSION 1

typedef void* abrj_package_handle;

enum abrj_package_entry_kind {
    ABRJ_PACKAGE_FILE = 1,
    ABRJ_PACKAGE_DIRECTORY = 2
};

ABRJ_PACKAGE_API uint32_t abrj_package_abi_version(void);

/*
 * Opens a read-only .pkg/.fpkg and mounts its virtual app0 view.
 * error_utf8 is optional; when supplied it receives a NUL-terminated UTF-8
 * diagnostic. The returned handle owns the original package file handle.
 */
ABRJ_PACKAGE_API abrj_package_handle abrj_package_open_utf8(
    const char* package_path_utf8,
    char* error_utf8,
    uint64_t error_capacity);

ABRJ_PACKAGE_API void abrj_package_close(abrj_package_handle package);

/* Returns 1 when found, 0 when absent, and -1 on error. */
ABRJ_PACKAGE_API int32_t abrj_package_stat(
    abrj_package_handle package,
    const char* relative_path_utf8,
    uint64_t* entry_id,
    uint32_t* entry_kind,
    uint64_t* entry_size,
    char* error_utf8,
    uint64_t error_capacity);

/* Lists direct children. Count and item calls are stable for the handle life. */
ABRJ_PACKAGE_API int32_t abrj_package_list_count(
    abrj_package_handle package,
    const char* relative_directory_utf8,
    uint64_t* entry_count,
    char* error_utf8,
    uint64_t error_capacity);

ABRJ_PACKAGE_API int32_t abrj_package_list_item(
    abrj_package_handle package,
    const char* relative_directory_utf8,
    uint64_t index,
    char* name_utf8,
    uint64_t name_capacity,
    uint32_t* entry_kind,
    uint64_t* entry_id,
    uint64_t* entry_size,
    char* error_utf8,
    uint64_t error_capacity);

/*
 * Reads an arbitrary range from one indexed regular file. Returns 1 on a
 * successful request, including EOF (bytes_read == 0), and -1 on error.
 */
ABRJ_PACKAGE_API int32_t abrj_package_read_at(
    abrj_package_handle package,
    uint64_t entry_id,
    uint64_t offset,
    uint8_t* destination,
    uint64_t destination_capacity,
    uint64_t* bytes_read,
    char* error_utf8,
    uint64_t error_capacity);

#ifdef __cplusplus
}
#endif

#endif
