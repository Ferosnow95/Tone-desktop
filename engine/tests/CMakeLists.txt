cmake_minimum_required(VERSION 3.20)
project(ToneTests CXX)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
# Static runtime, as the engine is built.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")
cmake_policy(SET CMP0091 NEW)

set(ROOT ${CMAKE_CURRENT_SOURCE_DIR}/../..)

if(DFXDSP_LIB)
  add_executable(null_test null_test.cpp)
  target_include_directories(null_test PRIVATE ${ROOT}/dsp/include)
  target_compile_definitions(null_test PRIVATE UNICODE _UNICODE NOMINMAX)
  target_link_libraries(null_test PRIVATE ${DFXDSP_LIB} ole32 oleaut32 winmm shlwapi advapi32 user32 uuid)
endif()
