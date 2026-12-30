include(${CMAKE_CURRENT_LIST_DIR}/goalc/CMakeLists.txt)
include(${CMAKE_CURRENT_LIST_DIR}/offline/CMakeLists.txt)

add_executable(rejak-startup-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_startup.cpp)
target_link_libraries(rejak-startup-test PRIVATE common)

add_executable(rejak-trophy-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_rejak_trophies.cpp
        ${CMAKE_CURRENT_LIST_DIR}/../game/external/rejak_debug.cpp
        ${CMAKE_CURRENT_LIST_DIR}/../game/external/rejak_trophies.cpp)
target_link_libraries(rejak-trophy-test PRIVATE common fmt)

add_executable(rejak-gamepad-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_gamepad_input.cpp)
target_link_libraries(rejak-gamepad-test PRIVATE runtime)

add_executable(rejak-jak2-prompts-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_jak2_prompts.cpp)
target_link_libraries(rejak-jak2-prompts-test PRIVATE runtime)

add_executable(rejak-jak2-textures-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_jak2_textures.cpp)
target_link_libraries(rejak-jak2-textures-test PRIVATE common)

add_executable(rejak-jak2-trials-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_jak2_trials.cpp
        ${CMAKE_CURRENT_LIST_DIR}/../game/external/jak2_trials.cpp)
target_link_libraries(rejak-jak2-trials-test PRIVATE common)

add_executable(rejak-seed-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_seed_world.cpp)
target_link_libraries(rejak-seed-test PRIVATE rejak_seed_geometry)

add_executable(rejak-jak3-input-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_jak3_input.cpp)
target_link_libraries(rejak-jak3-input-test PRIVATE runtime)

add_executable(rejak-music-fade-test EXCLUDE_FROM_ALL
        ${CMAKE_CURRENT_LIST_DIR}/rejak/test_music_fade.cpp)
target_link_libraries(rejak-music-fade-test PRIVATE runtime)

add_executable(goalc-test
        ${CMAKE_CURRENT_LIST_DIR}/emitter_util.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_main.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_reader.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_goos.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_listener_deci2.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_kernel_jak1.cpp
        ${CMAKE_CURRENT_LIST_DIR}/all_jak1_symbols.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_type_system.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_x86.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_avx.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_neon.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_arm64.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_arm64_memory.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_emitter_arm64_alu.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_sky_blend.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_goal_trampolines_arm64.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_common_util.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_pretty_print.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_math.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_zstd.cpp
        ${CMAKE_CURRENT_LIST_DIR}/test_zydis.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/FormRegressionTest.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_AtomicOpBuilder.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_FormBeforeExpressions.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_FormExpressionBuild.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_FormExpressionBuild2.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_FormExpressionBuild3.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_FormExpressionBuildLong.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_InstructionDecode.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_InstructionParser.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_gkernel_jak1_decomp.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_math_decomp.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_DataParser.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_DisasmVifDecompile.cpp
        ${CMAKE_CURRENT_LIST_DIR}/decompiler/test_VuDisasm.cpp
        ${CMAKE_CURRENT_LIST_DIR}/common/formatter/test_formatter.cpp
        ${GOALC_TEST_FRAMEWORK_SOURCES}
        ${GOALC_TEST_CASES}
        )

target_link_libraries(goalc-test common runtime compiler gtest decomp Zydis capstone libzstd_static tree-sitter)

add_executable(test_image_resize ${CMAKE_CURRENT_LIST_DIR}/common/test_image_resize.cpp)
target_link_libraries(test_image_resize common)

# Requires a real OpenGL context and locally extracted Jak 1 levels.
add_executable(test_level_unload EXCLUDE_FROM_ALL ${CMAKE_CURRENT_LIST_DIR}/test_level_unload.cpp)
target_link_libraries(test_level_unload PRIVATE runtime)

if(WIN32)
  target_link_libraries(goalc-test mman)
endif()

#gtest_discover_tests(goalc-test WORKING_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR})

if(UNIX AND CMAKE_COMPILER_IS_GNUCXX AND CODE_COVERAGE)
  set(BUILD_ARGS "-w" "dupbuild=warn")
  include(CodeCoverage)
  append_coverage_compiler_flags()
  setup_target_for_coverage_lcov(NAME goalc-test_coverage
                                 EXECUTABLE goalc-test --gtest_color=yes
                                 DEPENDENCIES goalc-test
                                 EXCLUDE "third-party/*" "/usr/include/*")
endif()
