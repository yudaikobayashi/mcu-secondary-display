idf_component_register(SRCS app_main.c view.c video.c usb.c touch.c lcd.c
                       INCLUDE_DIRS "."
                       PRIV_REQUIRES esp_driver_jpeg esp_timer esp_lcd esp_driver_i2c esp_driver_ledc esp_driver_gpio esp_driver_uart esp_mm esp_psram nvs_flash)
target_compile_options(${COMPONENT_LIB} PRIVATE -O2 -Wall -Wextra -Wno-missing-field-initializers)
