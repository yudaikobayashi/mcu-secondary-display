# MCU Secondary Display

A microcontroller board with an LCD as a secondary display of a Windows PC, over USB.

- 800x480, up to 60 frames a second.
- Windows sees one more monitor: any window can be put on it.
- Touch: gestures with an action each (media keys, key combinations, programs), or a touch screen, or a trackpad.
- Two fingers up or down on the display: the backlight.

Supported board: [Waveshare ESP32-S31-Touch-LCD-4.3C](https://www.waveshare.com/esp32-s31-touch-lcd-4.3c.htm).

## How it works

| Step | Where | With |
|---|---|---|
| One more monitor for Windows | PC | [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver) |
| Its picture and the mouse pointer, when they change | PC, `app/Capture.cs` | Desktop Duplication (DXGI) |
| Scale to 800x480, JPEG, quality by what the link carries | PC, `app/Screen.cs` | SkiaSharp |
| Frames to the board, fingers back | USB, `app/Links.cs`, `main/usb.c` | CDC ACM (a serial port), high speed |
| JPEG straight into the frame buffer | board, `main/video.c` | the chip's JPEG decoder |
| What fingers do | PC, `app/Touch.cs` | media keys, key presses, touch injection, mouse moves |

## Setup

1. **Firmware.** ESP-IDF 6.1, through the board's USB-C port:

       cd fw/esp32-s31-touch-lcd-4.3c
       idf.py build flash

2. **Cable.** Connect the board's J3 to the PC as a USB device.

3. **Virtual display.** Install the [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver)
   and give it the resolution 856x480 in `vdd_settings.xml`:

       <resolution><width>856</width><height>480</height><refresh_rate>60</refresh_rate></resolution>

   The panel's pixels are not square: 856x480 has its shape. Choose that resolution for the new monitor in the
   Windows display settings. Without a virtual display the app shows the first monitor.

4. **App.** Windows 11, .NET 10 SDK:

       dotnet publish app -c Release -o app/publish
       app/publish/mcu-secondary-display.exe

   An icon appears in the notification area. Its menu: Screen (send the screen or not), the touch mode, Settings
   (the action of each gesture), Start with Windows, Quit.

## Touch

| Mode | Fingers |
|---|---|
| Gestures | Tap, double tap, hold, swipe left / right / up / down: an action each. At first: tap play / pause, left / right next / previous track, up / down volume. What was done shows for a moment in the middle of the display. |
| Touch Screen | Touch what is shown. |
| Trackpad | Move the mouse pointer; tap to click, hold to right-click. |
| Off | Nothing. |

The settings are kept in `%LOCALAPPDATA%\mcu-secondary-display\settings.json`.

## License

MIT. The font is Inter (SIL Open Font License, `tools/inter`).
