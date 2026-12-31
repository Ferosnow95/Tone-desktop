cmake_minimum_required(VERSION 3.20)
project(tone_afx CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

file(STRINGS ${CMAKE_CURRENT_SOURCE_DIR}/sources.txt TONE_AFX_SOURCES)

add_library(tone_afx STATIC ${TONE_AFX_SOURCES})
target_include_directories(tone_afx PUBLIC include PRIVATE compat src)
foreach(module Bass Bundle Common Eq Reverb SpectrumAnalyzer StereoWidening)
  foreach(part lib src)
    if(IS_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}/third_party/lvm/${module}/${part})
      target_include_directories(tone_afx PRIVATE third_party/lvm/${module}/${part})
    endif()
  endforeach()
endforeach()
target_compile_definitions(tone_afx PRIVATE _USE_MATH_DEFINES NOMINMAX)
