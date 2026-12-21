cmake_minimum_required(VERSION 3.22.1)
project(orbitbox CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(cardboard_dir ${CMAKE_CURRENT_SOURCE_DIR}/libraries/jni/${ANDROID_ABI})
set(alvr_dir ${CMAKE_CURRENT_SOURCE_DIR}/../build/alvr_client_core)

add_library(orbitbox SHARED src/main/cpp/vr_main.cpp)

target_compile_options(orbitbox PRIVATE -Wall -Wextra -Wno-unused-parameter)
target_include_directories(orbitbox PRIVATE ${alvr_dir} ${CMAKE_CURRENT_SOURCE_DIR}/../cardboard)
target_include_directories(orbitbox SYSTEM PRIVATE ../third_party/json/single_include)

target_link_libraries(orbitbox
    log android EGL GLESv3
    ${alvr_dir}/${ANDROID_ABI}/libalvr_client_core.so
    ${cardboard_dir}/libGfxPluginCardboard.so
)
