# SoundComfort APO (Windows only)
# Copyright (c) icscodesings. All rights reserved.
add_library(SoundComfortApo SHARED
  src/Dll.cpp
  src/SoundComfortApo.cpp
  src/SharedMemory.cpp
  src/SoundComfortApo.def
  src/SoundComfortApo.rc)
target_link_libraries(SoundComfortApo PRIVATE sc_engine ole32 advapi32 shell32 uuid)
target_compile_definitions(SoundComfortApo PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
if(MINGW)
  target_link_options(SoundComfortApo PRIVATE -static -static-libgcc -static-libstdc++)
endif()
set_target_properties(SoundComfortApo PROPERTIES PREFIX "" OUTPUT_NAME "SoundComfortApo")

add_executable(sc_apo_host_test tests/ApoHostTest.cpp)
target_link_libraries(sc_apo_host_test PRIVATE ole32 uuid)
target_compile_definitions(sc_apo_host_test PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
if(MINGW)
  target_link_options(sc_apo_host_test PRIVATE -static -static-libgcc -static-libstdc++)
endif()
