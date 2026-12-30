# BS21 512 KB HID bridge. This custom sample is built independently
# of the SDK product samples selected by Kconfig.
set(SLE_MOUSE_PROBE_DIR "${CMAKE_CURRENT_SOURCE_DIR}")
message(STATUS "SLE_MOUSE_PROBE_DIR: ${SLE_MOUSE_PROBE_DIR}")
if(NOT EXISTS "${SLE_MOUSE_PROBE_DIR}/sle_mouse_probe.c")
    message(FATAL_ERROR "sle_mouse_probe.c not found in ${SLE_MOUSE_PROBE_DIR}")
endif()
set(V7_GM "${PROJECT_SOURCE_DIR}/open_source/GmSSL3.1.1")
set(SOURCES_LIST ${SLE_MOUSE_PROBE_DIR}/sle_mouse_probe.c ${V7_GM}/src/aes.c ${SLE_MOUSE_PROBE_DIR}/pm_compat.c ${SLE_MOUSE_PROBE_DIR}/boot_trace.c)
set(HEADER_LIST ${V7_GM}/include ${SLE_MOUSE_PROBE_DIR})
set(SOURCES "${SOURCES}" ${SOURCES_LIST} PARENT_SCOPE)
set(PUBLIC_HEADER "${PUBLIC_HEADER}" ${HEADER_LIST} PARENT_SCOPE)
