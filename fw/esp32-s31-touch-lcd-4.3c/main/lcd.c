// The panel of the ESP32-S31-Touch-LCD-4.3C: 800x480, 16-bit RGB, frame buffer in PSRAM, backlight on GPIO 47.
#include <string.h>

#include "driver/ledc.h"
#include "esp_cache.h"
#include "esp_lcd_panel_ops.h"
#include "esp_lcd_panel_rgb.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "lcd.h"

void lcd_sync(const void* p, int bytes)
{
  esp_cache_msync((void*)p, bytes, ESP_CACHE_MSYNC_FLAG_DIR_C2M | ESP_CACHE_MSYNC_FLAG_UNALIGNED);
}

static uint16_t* g_fb;
uint16_t* lcd_fb(void) { return g_fb; }

static int g_light = 60;

int lcd_light(int percent)
{
  if (percent >= 0)
  {
    g_light = percent < 2 ? 2 : percent > 100 ? 100 : percent;
    ledc_set_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0, 1023 * g_light / 100);
    ledc_update_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0);
  }
  return g_light;
}

void lcd_start(void)
{
  esp_lcd_panel_handle_t panel;
  const esp_lcd_rgb_panel_config_t pc = {
    .clk_src = LCD_CLK_SRC_DEFAULT,
    .data_width = 16,
    .in_color_format = LCD_COLOR_FMT_RGB565,
    .out_color_format = LCD_COLOR_FMT_RGB565,
    .num_fbs = 1,
    .dma_burst_size = 128,
    .hsync_gpio_num = 44, .vsync_gpio_num = 45, .de_gpio_num = 43, .pclk_gpio_num = 40, .disp_gpio_num = -1,
    .data_gpio_nums = {8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 33, 34, 35, 36},
    .timings = {.pclk_hz = 26000000, .h_res = LCD_W, .v_res = LCD_H,
                .hsync_pulse_width = 4, .hsync_back_porch = 8, .hsync_front_porch = 8,
                .vsync_pulse_width = 4, .vsync_back_porch = 8, .vsync_front_porch = 8,
                .flags.pclk_active_neg = true},
    .flags.fb_in_psram = true,
  };
  ESP_ERROR_CHECK(esp_lcd_new_rgb_panel(&pc, &panel));
  void* fb;
  ESP_ERROR_CHECK(esp_lcd_rgb_panel_get_frame_buffer(panel, 1, &fb));
  g_fb = fb;
  memset(g_fb, 0, LCD_W * LCD_H * 2); // black before it lights up
  lcd_sync(g_fb, LCD_W * LCD_H * 2);
  ESP_ERROR_CHECK(esp_lcd_panel_reset(panel));
  ESP_ERROR_CHECK(esp_lcd_panel_init(panel));
  vTaskDelay(pdMS_TO_TICKS(50));
  const ledc_timer_config_t lt = {.speed_mode = LEDC_LOW_SPEED_MODE, .duty_resolution = LEDC_TIMER_10_BIT,
                                  .timer_num = LEDC_TIMER_0, .freq_hz = 5000, .clk_cfg = LEDC_AUTO_CLK};
  ESP_ERROR_CHECK(ledc_timer_config(&lt));
  const ledc_channel_config_t lc = {.gpio_num = 47, .speed_mode = LEDC_LOW_SPEED_MODE, .channel = LEDC_CHANNEL_0,
                                    .timer_sel = LEDC_TIMER_0, .duty = 1023 * g_light / 100, .flags.output_invert = 1};
  ESP_ERROR_CHECK(ledc_channel_config(&lc));
}
