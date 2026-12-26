// USB: the chip's high-speed port (the 4-pin socket J3 on the board) as a serial device of the PC. The PC sends
// frames, each 4 bytes of length (low byte first) and then the JPEG (video.c). The board sends what fingers do on
// the screen, 8 bytes each: 0xA5, 0 up / 1 down / 2 move / 3 forget this finger, the finger 0..4, 0, x and y (two
// bytes each, low first; 0..799, 0..479). A frame begins when the PC opens the port (DTR): what was half there is
// dropped.
#include <string.h>

#include "esp_log.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "tinyusb.h"
#include "tinyusb_cdc_acm.h"
#include "tinyusb_default_config.h"

uint8_t* video_buffer(void);
int video_room(void);
int video_give(uint8_t** buf, int n, int wait_ms);
void video_stay(int on);

static const char* TAG = "usb";
static SemaphoreHandle_t g_more;
static volatile int g_open, g_fresh;

void usb_touch(int what, int id, int x, int y)
{
  const uint8_t m[8] = {0xA5, (uint8_t)what, (uint8_t)id, 0, (uint8_t)x, (uint8_t)(x >> 8), (uint8_t)y, (uint8_t)(y >> 8)};
  if (!g_open)
    return;
  tinyusb_cdcacm_write_queue(TINYUSB_CDC_ACM_0, m, sizeof m);
  tinyusb_cdcacm_write_flush(TINYUSB_CDC_ACM_0, 0);
}

static void on_rx(int itf, cdcacm_event_t* e)
{
  (void)itf, (void)e;
  xSemaphoreGive(g_more);
}

static void on_line(int itf, cdcacm_event_t* e)
{
  (void)itf;
  int on = e->line_state_changed_data.dtr;
  if (on == g_open)
    return;
  ESP_LOGI(TAG, "video %s", on ? "connected" : "disconnected");
  g_open = on, g_fresh = 1;
  video_stay(on);
  xSemaphoreGive(g_more);
}

static void usb_task(void* arg) // not the USB stack's own task: this one waits for the decoder
{
  (void)arg;
  static uint8_t in[8192];
  uint8_t* buf = video_buffer();
  uint8_t h[4];
  int at = 0, bad = 0; // bytes of this frame so far, its 4 bytes of length included
  uint32_t n = 0;
  if (!buf)
    vTaskDelete(NULL);
  for (;;)
  {
    size_t got = 0;
    if (tinyusb_cdcacm_read(TINYUSB_CDC_ACM_0, in, sizeof in, &got) != ESP_OK || !got)
    {
      if (!xSemaphoreTake(g_more, pdMS_TO_TICKS(100)) && bad)
        at = 0, bad = 0; // after nonsense: what comes after a pause is a new frame
      continue;
    }
    if (g_fresh)
      g_fresh = 0, at = 0, bad = 0;
    for (const uint8_t* p = in; got && !bad;)
    {
      if (at < 4)
      {
        h[at++] = *p++, got--;
        if (at == 4)
          n = h[0] | h[1] << 8 | h[2] << 16 | (uint32_t)h[3] << 24, bad = !n || n > (uint32_t)video_room();
        continue;
      }
      size_t k = n - (at - 4) < got ? n - (at - 4) : got;
      memcpy(buf + at - 4, p, k);
      at += k, p += k, got -= k;
      if ((uint32_t)at - 4 == n)
        video_give(&buf, (int)n, 500), at = 0; // waits for the frame before: the sender slows down with us
    }
  }
}

void usb_start(void)
{
  g_more = xSemaphoreCreateBinary();
  const tinyusb_config_t tc = TINYUSB_DEFAULT_CONFIG();
  if (tinyusb_driver_install(&tc) != ESP_OK)
  {
    ESP_LOGE(TAG, "no USB");
    return;
  }
  const tinyusb_config_cdcacm_t ac = {.cdc_port = TINYUSB_CDC_ACM_0, .callback_rx = on_rx, .callback_line_state_changed = on_line};
  if (tinyusb_cdcacm_init(&ac) != ESP_OK)
  {
    ESP_LOGE(TAG, "no serial device");
    return;
  }
  xTaskCreatePinnedToCore(usb_task, "video_usb", 8192, NULL, 5, NULL, 1);
}
