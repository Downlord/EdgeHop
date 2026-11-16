#pragma once
#include <stdbool.h>
#include <stdint.h>

// --- USB serial mode (master dongle, unpaired dongle, provisioning) ---
typedef void (*usb_line_cb_t)(char *line);
void usb_start_cdc(usb_line_cb_t cb);
void usb_cdc_printf(const char *fmt, ...) __attribute__((format(printf, 1, 2)));

// --- USB HID mode (slave dongle) ---
bool usb_can_hid(void);      // false on chips that can only be a USB serial port (ESP32-C6, C3)
void usb_start_hid(void);
void hid_set_keyboard(uint8_t mod, const uint8_t keys[6]);
void hid_set_pointer(uint16_t x, uint16_t y, uint8_t buttons, int8_t wheel, int8_t pan);
void hid_set_consumer(uint16_t usage);
void hid_release_all(void);
void hid_wiggle(void);       // short pointer nudge and back, blocks ~60 ms
bool hid_any_down(void);
uint8_t hid_leds(void);
bool hid_mounted(void);
bool hid_suspended(void);
