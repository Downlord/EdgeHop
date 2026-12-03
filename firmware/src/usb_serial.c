// USB for chips without a USB device controller (ESP32-C6, C3, ...).
// Their built-in USB-Serial-JTAG port can only be a serial port, so such a
// dongle can be the master but never a slave. The HID functions are stubs.
#include "usb_dev.h"
#include "soc/soc_caps.h"

#if !SOC_USB_OTG_SUPPORTED

#include <stdarg.h>
#include <stdio.h>
#include "driver/usb_serial_jtag.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"

#define CMD_LINE_LEN 128
static usb_line_cb_t s_line_cb;
static SemaphoreHandle_t s_tx_mutex;

static void rx_task(void *arg)
{
    static char line[CMD_LINE_LEN];
    size_t pos = 0;
    bool overflow = false;
    uint8_t buf[64];
    (void)arg;
    for (;;) {
        int n = usb_serial_jtag_read_bytes(buf, sizeof(buf), portMAX_DELAY);
        for (int i = 0; i < n; i++) {
            char c = (char)buf[i];
            if (c == '\n' || c == '\r') {
                if (pos > 0 && !overflow) {
                    line[pos] = 0;
                    s_line_cb(line);
                }
                pos = 0;
                overflow = false;
            } else if (pos < CMD_LINE_LEN - 1) {
                line[pos++] = c;
            } else {
                overflow = true;
            }
        }
    }
}

void usb_start_cdc(usb_line_cb_t cb)
{
    s_line_cb = cb;
    s_tx_mutex = xSemaphoreCreateMutex();
    usb_serial_jtag_driver_config_t cfg = { .tx_buffer_size = 2048, .rx_buffer_size = 4096 };
    ESP_ERROR_CHECK(usb_serial_jtag_driver_install(&cfg));
    xTaskCreate(rx_task, "cmd", 6144, NULL, 6, NULL);
}

void usb_cdc_printf(const char *fmt, ...)
{
    char buf[160];
    va_list ap;
    if (!s_tx_mutex) return;
    va_start(ap, fmt);
    int n = vsnprintf(buf, sizeof(buf) - 1, fmt, ap);
    va_end(ap);
    if (n < 0) return;
    if (n > (int)sizeof(buf) - 2) n = sizeof(buf) - 2;
    buf[n++] = '\n';
    xSemaphoreTake(s_tx_mutex, portMAX_DELAY);
    // No waiting: if nobody reads the port the buffer fills up and output is dropped.
    usb_serial_jtag_write_bytes(buf, n, 0);
    xSemaphoreGive(s_tx_mutex);
}

// Test slave: a slave on such a chip cannot be a keyboard or mouse. It prints
// what it would have sent to its PC as "!" lines on the serial port instead,
// which is enough to test the radio link.
static bool s_kbd_down, s_consumer_down;
static uint8_t s_buttons;

bool usb_can_hid(void) { return false; }
void usb_start_hid(void) {}

void hid_set_keyboard(uint8_t mod, const uint8_t keys[6])
{
    s_kbd_down = mod != 0;
    for (int i = 0; i < 6; i++) s_kbd_down |= keys[i] != 0;
    usb_cdc_printf("!K %02X %02X %02X %02X %02X %02X %02X", mod, keys[0], keys[1], keys[2], keys[3], keys[4], keys[5]);
}

void hid_set_pointer(uint16_t x, uint16_t y, uint8_t buttons, int8_t wheel, int8_t pan)
{
    s_buttons = buttons;
    usb_cdc_printf("!M %u %u %02X %d %d", x, y, buttons, wheel, pan);
}

void hid_set_consumer(uint16_t usage)
{
    s_consumer_down = usage != 0;
    usb_cdc_printf("!C %X", usage);
}

void hid_release_all(void)
{
    s_kbd_down = s_consumer_down = false;
    s_buttons = 0;
    usb_cdc_printf("!R");
}

void hid_wiggle(void) { usb_cdc_printf("!W"); }
bool hid_any_down(void) { return s_kbd_down || s_consumer_down || s_buttons != 0; }
uint8_t hid_leds(void) { return 0; }
bool hid_mounted(void) { return true; }
bool hid_suspended(void) { return false; }

#endif
