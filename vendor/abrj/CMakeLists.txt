cmake_minimum_required(VERSION 3.21)
project(ABRJPackageProvider VERSION 0.1.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_library(abrj_package_provider SHARED
    src/byte_source.cpp
    src/package_filesystem.cpp
    src/fih_package.cpp
    src/naps_outer_package.cpp
    src/naps_layout_reader.cpp
    src/cnt_filesystem.cpp
    src/naps_application_filesystem.cpp
    src/package_provider_c_api.cpp
)

target_include_directories(abrj_package_provider PUBLIC include)
target_compile_definitions(abrj_package_provider PRIVATE ABRJ_PACKAGE_PROVIDER_BUILD)
target_compile_features(abrj_package_provider PRIVATE cxx_std_20)
set_target_properties(abrj_package_provider PROPERTIES
    PREFIX ""
    OUTPUT_NAME "ABRJPackageProvider"
    CXX_VISIBILITY_PRESET hidden
    VISIBILITY_INLINES_HIDDEN YES
)

if(MSVC)
    target_compile_options(abrj_package_provider PRIVATE /W4 /permissive-)
else()
    target_compile_options(abrj_package_provider PRIVATE -Wall -Wextra -Wpedantic)
endif()
