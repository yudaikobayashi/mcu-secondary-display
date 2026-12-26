// The touch panel (GT911 on I2C 0: SDA 0, SCL 1, reset 46, INT 2), read 100 times a second. Every finger that
// comes down, moves or goes up is told to usb_touch, which passes it to the PC.
// Two fingers moved up or down change the backlight instead (the height of the screen = dark to bright); the PC is
// told to forget the fingers it knew (CANCEL) and hears nothing more until all are up.
#include "driver/i2c_master.h"
#include "esp_lcd_panel_io.h"
#include "esp_lcd_touch_gt911.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "lcd.h"

enum { UP, DOWN, MOVE, CANCEL };
void view_light(int percent);
void usb_touch(int what, int id, int x, int y);
static esp_lcd_touch_handle_t g_touch;

static void touch_task(void* arg)
{
  (void)arg;
  static struct
  {
    int on, chip, x, y; // chip: the controller's number of this finger
    int64_t seen;
  } f[5];
  int light = 0, light_y = 0, light_from = 0; // light: two fingers have the backlight
  TickType_t t = xTaskGetTickCount();
  for (;;)
  {
    esp_lcd_touch_point_data_t p[5];
    uint8_t n = 0;
    if (esp_lcd_touch_read_data(g_touch) != ESP_OK || esp_lcd_touch_get_data(g_touch, p, &n, 5) != ESP_OK)
      n = 0;
    int64_t now = esp_timer_get_time();
    for (int k = 0; k < n; k++)
    {
      int j = -1;
      for (int q = 0; q < 5; q++)
        if (f[q].on && f[q].chip == p[k].track_id)
          j = q;
      for (int q = 0; q < 5 && j < 0; q++)
        if (!f[q].on)
          j = q;
      if (j < 0)
        continue;
      int what = f[j].on ? MOVE : DOWN;
      f[j].chip = p[k].track_id, f[j].seen = now;
      if (what == MOVE && f[j].x == p[k].x && f[j].y == p[k].y)
        continue;
      f[j].on = 1, f[j].x = p[k].x, f[j].y = p[k].y;
      if (!light)
        usb_touch(what, j, f[j].x, f[j].y);
    }
    // the GT911 also says "no finger" when asked before its next sample is ready: only 40 ms of it is a release
    for (int q = 0; q < 5; q++)
      if (f[q].on && now - f[q].seen >= 40000)
      {
        f[q].on = 0;
        if (!light)
          usb_touch(UP, q, f[q].x, f[q].y);
      }
    int down = 0, y = 0;
    for (int q = 0; q < 5; q++)
      if (f[q].on)
        down++, y += f[q].y;
    if (down >= 2 && !light)
    {
      for (int q = 0; q < 5; q++)
        if (f[q].on)
          usb_touch(CANCEL, q, f[q].x, f[q].y);
      light = 1, light_y = y / down, light_from = lcd_light(-1);
    }
    else if (down >= 2)
      lcd_light(light_from + (light_y - y / down) * 100 / LCD_H);
    else if (light && down == 1) // one finger left: from here on with what it does
      light_y = y, light_from = lcd_light(-1), light = 2;
    else if (light && !down)
      light = 0, view_light(lcd_light(-1));
    xTaskDelayUntil(&t, pdMS_TO_TICKS(10));
  }
}

void touch_start(void)
{
  i2c_master_bus_handle_t bus;
  const i2c_master_bus_config_t bc = {.i2c_port = 0, .sda_io_num = 0, .scl_io_num = 1, .clk_source = I2C_CLK_SRC_DEFAULT,
                                      .glitch_ignore_cnt = 7, .flags.enable_internal_pullup = true};
  if (i2c_new_master_bus(&bc, &bus) != ESP_OK)
    return;
  static const uint8_t addr[2] = {ESP_LCD_TOUCH_IO_I2C_GT911_ADDRESS, ESP_LCD_TOUCH_IO_I2C_GT911_ADDRESS_BACKUP};
  for (int k = 0; k < 2 && !g_touch; k++) // the reset picks the address through INT
  {
    esp_lcd_panel_io_handle_t io;
    esp_lcd_panel_io_i2c_config_t ic = ESP_LCD_TOUCH_IO_I2C_GT911_CONFIG();
    ic.dev_addr = addr[k], ic.scl_speed_hz = 400000;
    if (esp_lcd_new_panel_io_i2c(bus, &ic, &io) != ESP_OK)
      return;
    esp_lcd_touch_io_gt911_config_t gc = {.dev_addr = addr[k]};
    const esp_lcd_touch_config_t tc = {.x_max = LCD_W, .y_max = LCD_H, .rst_gpio_num = 46, .int_gpio_num = 2, .driver_data = &gc};
    if (esp_lcd_touch_new_i2c_gt911(io, &tc, &g_touch) != ESP_OK)
      g_touch = NULL, esp_lcd_panel_io_del(io);
  }
  if (!g_touch)
  {
    ESP_LOGW("touch", "no touch controller");
    return;
  }
  xTaskCreatePinnedToCore(touch_task, "touch", 4096, NULL, 4, NULL, 0);
}
