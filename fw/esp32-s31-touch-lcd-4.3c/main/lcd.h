#pragma once
// The panel: an 800x480 RGB565 frame buffer that is shown all the time.
#include <stdint.h>

#define LCD_W 800
#define LCD_H 480

void lcd_start(void);
uint16_t* lcd_fb(void);
void lcd_sync(const void* p, int bytes); // what was written there reaches the screen
int lcd_light(int percent); // the backlight, 2..100; below 0: only asks. Returns what it is
