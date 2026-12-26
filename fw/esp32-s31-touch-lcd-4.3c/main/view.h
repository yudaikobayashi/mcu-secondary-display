#pragma once
// What the screen shows while no video comes: the display's name. Also keeps the backlight setting in flash.

// 1: something else (video.c) has the screen; 0: the name again.
void view_hold(int on);
void view_light(int percent); // sets the backlight (2..100) and keeps it in flash
void view_start(void);
