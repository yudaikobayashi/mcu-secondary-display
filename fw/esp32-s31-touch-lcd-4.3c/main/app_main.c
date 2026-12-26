// A second screen for a PC on the ESP32-S31-Touch-LCD-4.3C: shows the JPEG frames the PC sends over USB (usb.c,
// video.c) and tells it what fingers do (touch.c).
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "driver/uart.h"
#include "esp_heap_caps.h"
#include "esp_log.h"
#include "esp_system.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "lcd.h"
#include "nvs_flash.h"
#include "view.h"

void video_start(void);
void video_stat(char* s, size_t n);
void touch_start(void);
void usb_start(void);

// ---- the serial port (USB-C, 921600 baud), for looking into it: "shot", "stat", "light <2..100>", "reset" ----
static void say(const char* fmt, ...)
{
  char b[180];
  va_list ap;
  va_start(ap, fmt);
  int n = vsnprintf(b, sizeof b - 2, fmt, ap);
  va_end(ap);
  if (n > (int)sizeof b - 3)
    n = (int)sizeof b - 3;
  b[n++] = '\r', b[n++] = '\n';
  uart_write_bytes(UART_NUM_0, b, n);
}

static void shot(void) // the screen in run lengths: "px <y> <count>:<color> ..."
{
  const uint16_t* fb = lcd_fb();
  for (int y = 0; y < LCD_H; y++)
  {
    char line[140];
    int n = 0;
    for (int x = 0; x < LCD_W;)
    {
      uint16_t c = fb[y * LCD_W + x];
      int k = 1;
      while (x + k < LCD_W && fb[y * LCD_W + x + k] == c)
        k++;
      n += snprintf(line + n, sizeof line - n, " %X:%X", k, c);
      x += k;
      if (n > 120 || x >= LCD_W)
        say("px %d%s", y, line), n = 0;
    }
  }
}

static void serial_line(char* line)
{
  if (!strcmp(line, "shot"))
    shot(), say("ok");
  else if (!strcmp(line, "stat"))
    say("internal RAM free %u, PSRAM free %u", (unsigned)heap_caps_get_free_size(MALLOC_CAP_INTERNAL),
        (unsigned)heap_caps_get_free_size(MALLOC_CAP_SPIRAM)),
      video_stat(line, 120), say("%s", line), say("ok");
  else if (!strncmp(line, "light ", 6))
    view_light(atoi(line + 6)), say("ok %d", lcd_light(-1));
  else if (!strcmp(line, "reset"))
  {
    say("ok rebooting");
    uart_wait_tx_done(UART_NUM_0, pdMS_TO_TICKS(100));
    esp_restart();
  }
  else
    say("err what?");
}

static void serial_task(void* arg)
{
  (void)arg;
  static char line[200];
  int n = 0;
  for (;;)
  {
    uint8_t c;
    if (uart_read_bytes(UART_NUM_0, &c, 1, portMAX_DELAY) != 1)
      continue;
    if (c == '\r' || c == '\n')
    {
      line[n] = 0;
      if (n)
        n = 0, serial_line(line);
    }
    else if (n < (int)sizeof line - 1)
      line[n++] = (char)c;
  }
}

void app_main(void)
{
  ESP_ERROR_CHECK(uart_driver_install(UART_NUM_0, 1024, 8192, 0, NULL, 0));
  esp_err_t e = nvs_flash_init();
  if (e == ESP_ERR_NVS_NO_FREE_PAGES || e == ESP_ERR_NVS_NEW_VERSION_FOUND)
  {
    ESP_ERROR_CHECK(nvs_flash_erase());
    e = nvs_flash_init();
  }
  ESP_ERROR_CHECK(e);
  lcd_start();
  view_start();
  video_start();
  usb_start();
  touch_start();
  xTaskCreatePinnedToCore(serial_task, "serial", 8192, NULL, 2, NULL, 0);
}
