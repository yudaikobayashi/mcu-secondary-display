# A second screen for a PC on the ESP32-S31-Touch-LCD-4.3C. See README.md.
cmake_minimum_required(VERSION 3.22)
include($ENV{IDF_PATH}/tools/cmake/project.cmake)
idf_build_set_property(MINIMAL_BUILD ON)
project(mcu_secondary_display)
