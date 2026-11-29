cmake_minimum_required(VERSION 3.24)
project(BasaltTracy LANGUAGES CXX)

include(FetchContent)

get_property(multiConfig GLOBAL PROPERTY GENERATOR_IS_MULTI_CONFIG)
if(NOT multiConfig)
    set(CMAKE_BUILD_TYPE Release)
endif()

set(TRACY_ENABLE ON)
set(TRACY_STATIC OFF)
set(TRACY_ON_DEMAND OFF)
set(TRACY_ONLY_LOCALHOST ON)
set(TRACY_NO_BROADCAST ON)

if(MSVC)
    set(CMAKE_MSVC_RUNTIME_LIBRARY MultiThreaded)
endif()

FetchContent_Declare(tracy
    URL https://codeload.github.com/wolfpld/tracy/tar.gz/refs/tags/v0.15.0
    URL_HASH SHA256=3D57DA54AA67D7875DA1E8FECD0BD5957675CEF73C27DD52BFFB6AB8D290A5E6
    DOWNLOAD_EXTRACT_TIMESTAMP FALSE
)
FetchContent_MakeAvailable(tracy)

if(WIN32)
    include(WindowsSymbolRetry.cmake)
endif()

add_custom_target(BasaltTracyClient
    COMMAND ${CMAKE_COMMAND} -E make_directory "${CMAKE_BINARY_DIR}/client"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:TracyClient>"
            "${CMAKE_BINARY_DIR}/client/${CMAKE_SHARED_LIBRARY_PREFIX}TracyClient${CMAKE_SHARED_LIBRARY_SUFFIX}"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "${tracy_SOURCE_DIR}/LICENSE" "${CMAKE_BINARY_DIR}/client/Tracy-LICENSE.txt"
    DEPENDS TracyClient
    VERBATIM
)
