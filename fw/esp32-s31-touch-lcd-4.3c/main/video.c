// Moving pictures: JPEG frames, decoded by the chip's JPEG hardware and drawn enlarged by a whole factor in the
// middle of the screen. While frames arrive the name (view.c) is not drawn; 2 s without one and it is back, but not
// while a sender says it is still there (video_stay): a slow link shows the last frame.
//
// Whoever brings frames (usb.c) gets a buffer (video_buffer) and hands it over full (video_give). Baseline JPEG, at
// most 800x480, sides a multiple of 16.
#include <stdio.h>
#include <string.h>

#include "driver/jpeg_decode.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "lcd.h"
#include "view.h"

#define IN_MAX (256 * 1024)
static uint8_t* g_dec; // the frame being decoded
static volatile int g_dec_n; // > 0: g_dec holds a frame for the task
static uint8_t* g_out;
static size_t g_out_size;
static TaskHandle_t g_task;
static jpeg_decoder_handle_t g_jpeg;
static unsigned g_frames, g_dropped, g_bad, g_us, g_w, g_h, g_copied;
static SemaphoreHandle_t g_lock;
static volatile int g_stay;
static int g_direct; // a frame has gone straight into the screen

void video_stay(int on) { g_stay = on; }

uint8_t* video_buffer(void) // room for one frame, for whoever brings frames
{
  const jpeg_decode_memory_alloc_cfg_t in = {.buffer_direction = JPEG_DEC_ALLOC_INPUT_BUFFER};
  size_t got;
  return g_task ? jpeg_alloc_decoder_mem(IN_MAX, &in, &got) : NULL;
}
int video_room(void) { return IN_MAX; }

// Hands over the frame in *buf (n bytes); *buf is another buffer afterwards. While the frame before is still being
// decoded it waits up to wait_ms; returns 0 when this one was thrown away.
int video_give(uint8_t** buf, int n, int wait_ms)
{
  for (;; wait_ms--)
  {
    xSemaphoreTake(g_lock, portMAX_DELAY);
    if (!g_dec_n)
      break;
    xSemaphoreGive(g_lock);
    if (wait_ms <= 0)
      return g_dropped++, 0;
    vTaskDelay(1);
  }
  uint8_t* t = *buf;
  *buf = g_dec, g_dec = t;
  g_dec_n = n;
  xSemaphoreGive(g_lock);
  xTaskNotifyGive(g_task);
  return 1;
}

static int show(int n)
{
  jpeg_decode_picture_info_t info;
  if (jpeg_decoder_get_info(g_dec, n, &info) != ESP_OK || info.width > LCD_W || info.height > LCD_H || !info.width || !info.height)
    return 0;
  const jpeg_decode_cfg_t cfg = {.output_format = JPEG_DECODE_OUT_FORMAT_RGB565, .rgb_order = JPEG_DEC_RGB_ELEMENT_ORDER_BGR,
                                 .conv_std = JPEG_YUV_RGB_CONV_STD_BT601};
  uint32_t got = 0;
  int w = info.width, h = info.height, stride = (w + 15) & ~15;
  // a frame as large as the screen goes straight into it
  if (w == LCD_W && h == LCD_H && !g_copied)
  {
    if (jpeg_decoder_process(g_jpeg, &cfg, g_dec, n, (uint8_t*)lcd_fb(), LCD_W * LCD_H * 2, &got) == ESP_OK)
      return g_direct = 1, g_w = w, g_h = h, 1;
    if (g_direct)
      return 0; // it has worked before: this frame is bad
    g_copied = 1; // not possible: by way of g_out from now on
  }
  if (jpeg_decoder_process(g_jpeg, &cfg, g_dec, n, g_out, g_out_size, &got) != ESP_OK)
    return 0;
  int k = LCD_W / w < LCD_H / h ? LCD_W / w : LCD_H / h;
  int ox = (LCD_W - w * k) / 2, oy = (LCD_H - h * k) / 2;
  uint16_t* fb = lcd_fb();
  if ((unsigned)w != g_w || (unsigned)h != g_h) // another size: black around it
  {
    memset(fb, 0, LCD_W * LCD_H * 2);
    lcd_sync(fb, LCD_W * LCD_H * 2);
    g_w = w, g_h = h;
  }
  const uint16_t* src = (const uint16_t*)g_out;
  for (int y = 0; y < h; y++, src += stride)
  {
    uint16_t* d = fb + (oy + y * k) * LCD_W + ox;
    if (k == 1)
      memcpy(d, src, w * 2);
    else
      for (int x = 0; x < w; x++)
        for (int q = 0; q < k; q++)
          *d++ = src[x];
    d = fb + (oy + y * k) * LCD_W + ox;
    for (int q = 1; q < k; q++)
      memcpy(d + q * LCD_W, d, w * k * 2);
  }
  lcd_sync(fb + oy * LCD_W, h * k * LCD_W * 2);
  return 1;
}

static void video_task(void* arg)
{
  (void)arg;
  int on = 0;
  int64_t last = 0;
  for (;;)
  {
    ulTaskNotifyTake(pdTRUE, pdMS_TO_TICKS(200));
    int n = g_dec_n;
    if (n)
    {
      if (!on)
        on = 1, g_w = g_h = 0, view_hold(1);
      int64_t t = esp_timer_get_time();
      if (show(n))
        g_frames++;
      else
        g_bad++;
      last = esp_timer_get_time();
      g_us = (unsigned)(last - t);
      g_dec_n = 0;
    }
    else if (on && !g_stay && esp_timer_get_time() - last > 2000000)
      on = 0, view_hold(0);
  }
}

void video_stat(char* s, size_t n)
{
  snprintf(s, n, "video frames %u dropped %u bad %u last %ux%u %u us%s", g_frames, g_dropped, g_bad, g_w, g_h, g_us, g_copied ? " (copied)" : "");
}

void video_start(void)
{
  const jpeg_decode_engine_cfg_t ec = {.timeout_ms = 200};
  const jpeg_decode_memory_alloc_cfg_t in = {.buffer_direction = JPEG_DEC_ALLOC_INPUT_BUFFER},
                                       out = {.buffer_direction = JPEG_DEC_ALLOC_OUTPUT_BUFFER};
  size_t got;
  if (jpeg_new_decoder_engine(&ec, &g_jpeg) != ESP_OK)
  {
    ESP_LOGE("video", "no JPEG decoder");
    return;
  }
  g_dec = jpeg_alloc_decoder_mem(IN_MAX, &in, &got);
  g_out = jpeg_alloc_decoder_mem(LCD_W * LCD_H * 2, &out, &g_out_size);
  g_lock = xSemaphoreCreateMutex();
  if (!g_dec || !g_out)
  {
    ESP_LOGE("video", "no memory");
    return;
  }
  xTaskCreatePinnedToCore(video_task, "video", 8192, NULL, 4, &g_task, 1);
}
