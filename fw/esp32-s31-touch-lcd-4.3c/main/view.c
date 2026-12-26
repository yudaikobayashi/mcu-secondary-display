#include "view.h"

#include <string.h>

#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "lcd.h"
#include "name.h"
#include "nvs.h"

static int g_draw = 1; // the name is to be drawn
static int g_hold;
static volatile int g_light_save = -1;
static SemaphoreHandle_t g_lock;

void view_light(int percent) { g_light_save = lcd_light(percent); }

void view_hold(int on)
{
  xSemaphoreTake(g_lock, portMAX_DELAY); // a drawing under way ends first
  g_hold = on;
  if (!on)
    g_draw = 1;
  xSemaphoreGive(g_lock);
}

static void draw_name(void) // grey on black, in the middle
{
  uint16_t* fb = lcd_fb();
  memset(fb, 0, LCD_W * LCD_H * 2);
  for (int k = 0; k < NAME_W * NAME_H; k++)
  {
    int v = (k & 1 ? name_px[k >> 1] & 15 : name_px[k >> 1] >> 4) * 8; // 0..120
    fb[((LCD_H - NAME_H) / 2 + k / NAME_W) * LCD_W + (LCD_W - NAME_W) / 2 + k % NAME_W] = (uint16_t)((v >> 3) << 11 | (v >> 2) << 5 | v >> 3);
  }
  lcd_sync(fb, LCD_W * LCD_H * 2);
}

static void view_task(void* arg)
{
  (void)arg;
  for (;;)
  {
    xSemaphoreTake(g_lock, portMAX_DELAY);
    if (!g_hold && g_draw)
    {
      draw_name();
      g_draw = 0;
    }
    xSemaphoreGive(g_lock);
    if (g_light_save >= 0) // flash is slow: not on the touch task
    {
      nvs_handle_t h;
      if (nvs_open("display", NVS_READWRITE, &h) == ESP_OK)
      {
        nvs_set_u8(h, "light", (uint8_t)g_light_save);
        nvs_commit(h);
        nvs_close(h);
      }
      g_light_save = -1;
    }
    vTaskDelay(pdMS_TO_TICKS(33));
  }
}

void view_start(void)
{
  g_lock = xSemaphoreCreateMutex();
  nvs_handle_t h;
  uint8_t light;
  if (nvs_open("display", NVS_READONLY, &h) == ESP_OK)
  {
    if (nvs_get_u8(h, "light", &light) == ESP_OK)
      lcd_light(light);
    nvs_close(h);
  }
  xTaskCreatePinnedToCore(view_task, "view", 8192, NULL, 3, NULL, 0);
}
