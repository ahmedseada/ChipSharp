# The boards of the OpenThread simulation tests (ThreadSimulationTests.cs): node.c with ChipSharp's Thread core and its
# OpenThread port, once with the OpenThread that can lead and route (node-ftd) and once with the smaller one for end devices
# (node-mtd). OPENTHREAD is OpenThread's own folder, ESP-IDF's components/openthread/openthread; nothing is written there.
cmake_minimum_required(VERSION 3.16)
project(chipsharp-thread-simulation C CXX)

if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release)
endif()

set(OT_PLATFORM simulation CACHE STRING "" FORCE)
set(OT_THREAD_VERSION 1.4 CACHE STRING "" FORCE)
set(OT_JOINER ON CACHE STRING "" FORCE)
set(OT_COMMISSIONER ON CACHE STRING "" FORCE)
set(OT_TCP OFF CACHE STRING "" FORCE)
set(OT_RCP OFF CACHE BOOL "" FORCE)
set(OT_APP_CLI OFF CACHE BOOL "" FORCE)
set(OT_APP_NCP OFF CACHE BOOL "" FORCE)
set(OT_APP_RCP OFF CACHE BOOL "" FORCE)
set(BUILD_TESTING OFF CACHE BOOL "" FORCE)

# standard input is the tests', not a simulated serial port's
add_compile_definitions(OPENTHREAD_SIMULATION_UART_ENABLE=0)
add_subdirectory("${OPENTHREAD}" openthread EXCLUDE_FROM_ALL)

find_package(Threads REQUIRED)
set(SHARED "${CMAKE_CURRENT_LIST_DIR}/../../../src/ChipSharp.Runtime.Shared")
foreach(kind ftd mtd)
    string(TOUPPER ${kind} define)
    add_executable(node-${kind} node.c "${SHARED}/chipsharp_thread.c" "${SHARED}/chipsharp_thread_openthread.c")
    target_compile_definitions(node-${kind} PRIVATE OPENTHREAD_${define}=1)
    if(kind STREQUAL "mtd")
        # an end device's OpenThread has no commissioner
        target_compile_definitions(node-${kind} PRIVATE CHIPSHARP_THREAD_ADDS=0)
    endif()
    target_compile_options(node-${kind} PRIVATE -std=gnu17 -g -Wall -Wextra -Werror ${NODE_OPTIONS})
    target_include_directories(node-${kind} PRIVATE "${OPENTHREAD}/include" "${OPENTHREAD}/examples/platforms")
    target_link_options(node-${kind} PRIVATE ${NODE_OPTIONS})
    target_link_libraries(node-${kind} PRIVATE
        openthread-${kind} openthread-simulation openthread-${kind} openthread-simulation mbedcrypto Threads::Threads)
endforeach()
