# SoundComfort
# Copyright (c) icscodesings. All rights reserved.
cmake_minimum_required(VERSION 3.20)
project(SoundComfort VERSION 0.1.0 LANGUAGES C CXX)
if(WIN32)
  enable_language(RC)
endif()

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
  set(CMAKE_BUILD_TYPE Release)
endif()

if(MSVC)
  add_compile_options(/W4 /permissive- /utf-8)
  # Static CRT so the APO DLL has no runtime dependency inside audiodg.exe.
  set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
else()
  add_compile_options(-Wall -Wextra -Wno-unused-parameter)
endif()

add_library(sc_engine STATIC
  engine/src/Dsp.cpp
  engine/src/LoudnessMeter.cpp
  engine/src/VoiceDetector.cpp
  engine/src/Limiter.cpp
  engine/src/MultibandCompressor.cpp
  engine/src/Engine.cpp)
target_include_directories(sc_engine PUBLIC engine/include)
set_target_properties(sc_engine PROPERTIES POSITION_INDEPENDENT_CODE ON)

option(SC_BUILD_TESTS "Build engine tests and tools" ON)
if(SC_BUILD_TESTS)
  enable_testing()
  add_executable(sc_tests engine/tests/EngineTests.cpp)
  target_link_libraries(sc_tests PRIVATE sc_engine)
  add_test(NAME engine COMMAND sc_tests)

  add_executable(sc_offline tools/offline/OfflineMain.cpp)
  target_link_libraries(sc_offline PRIVATE sc_engine)
  target_include_directories(sc_offline PRIVATE tools/common)
endif()

if(WIN32)
  add_subdirectory(apo)
endif()
