// USB for chips with a USB device controller (ESP32-S3, S2): serial port or keyboard/mouse.
#include "usb_dev.h"
#include "soc/soc_caps.h"

#if SOC_USB_OTG_SUPPORTED

#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include "esp_mac.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "tinyusb.h"
#include "tusb_cdc_acm.h"
#include "class/hid/hid_device.h"

// Development IDs from the pid.codes test range. Replace before distributing.
#define USB_VID 0x1209
#define USB_PID_CDC 0x0001
#define USB_PID_HID 0x0002

static char s_serial[13];
static const char s_lang[] = {0x09, 0x04};  // English (US)
static const char *s_strings[] = {
    s_lang,
    "EdgeHop",
    "EdgeHop Dongle",
    s_serial,
    "EdgeHop",
};

static void make_serial(void)
{
    uint8_t mac[6];
    esp_read_mac(mac, ESP_MAC_WIFI_STA);
    snprintf(s_serial, sizeof(s_serial), "%02X%02X%02X%02X%02X%02X", mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);
}

// ---------------------------------------------------------------- CDC mode

#define CMD_LINE_LEN 128
static usb_line_cb_t s_line_cb;
static QueueHandle_t s_line_q;
static SemaphoreHandle_t s_tx_mutex;

static const tusb_desc_device_t s_cdc_dev_desc = {
    .bLength = sizeof(tusb_desc_device_t),
    .bDescriptorType = TUSB_DESC_DEVICE,
    .bcdUSB = 0x0200,
    .bDeviceClass = TUSB_CLASS_MISC,
    .bDeviceSubClass = MISC_SUBCLASS_COMMON,
    .bDeviceProtocol = MISC_PROTOCOL_IAD,
    .bMaxPacketSize0 = CFG_TUD_ENDPOINT0_SIZE,
    .idVendor = USB_VID,
    .idProduct = USB_PID_CDC,
    .bcdDevice = 0x0100,
    .iManufacturer = 1,
    .iProduct = 2,
    .iSerialNumber = 3,
    .bNumConfigurations = 1,
};

static const uint8_t s_cdc_cfg_desc[] = {
    TUD_CONFIG_DESCRIPTOR(1, 2, 0, TUD_CONFIG_DESC_LEN + TUD_CDC_DESC_LEN, 0, 100),
    TUD_CDC_DESCRIPTOR(0, 4, 0x81, 8, 0x02, 0x82, 64),
};

static void cdc_rx_cb(int itf, cdcacm_event_t *event)
{
    static char line[CMD_LINE_LEN];
    static size_t pos;
    static bool overflow;
    uint8_t buf[64];
    size_t n = 0;
    (void)event;
    while (tinyusb_cdcacm_read(itf, buf, sizeof(buf), &n) == ESP_OK && n > 0) {
        for (size_t i = 0; i < n; i++) {
            char c = (char)buf[i];
            if (c == '\n' || c == '\r') {
                if (pos > 0 && !overflow) {
                    line[pos] = 0;
                    xQueueSend(s_line_q, line, 0);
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

static void line_task(void *arg)
{
    static char line[CMD_LINE_LEN];
    (void)arg;
    for (;;) {
        if (xQueueReceive(s_line_q, line, portMAX_DELAY) == pdTRUE) s_line_cb(line);
    }
}

void usb_start_cdc(usb_line_cb_t cb)
{
    make_serial();
    s_line_cb = cb;
    s_line_q = xQueueCreate(64, CMD_LINE_LEN);
    s_tx_mutex = xSemaphoreCreateMutex();

    const tinyusb_config_t cfg = {
        .device_descriptor = &s_cdc_dev_desc,
        .string_descriptor = s_strings,
        .string_descriptor_count = sizeof(s_strings) / sizeof(s_strings[0]),
        .external_phy = false,
        .configuration_descriptor = s_cdc_cfg_desc,
    };
    ESP_ERROR_CHECK(tinyusb_driver_install(&cfg));

    const tinyusb_config_cdcacm_t acm = {
        .usb_dev = TINYUSB_USBDEV_0,
        .cdc_port = TINYUSB_CDC_ACM_0,
        .rx_unread_buf_sz = 512,
        .callback_rx = cdc_rx_cb,
    };
    ESP_ERROR_CHECK(tusb_cdc_acm_init(&acm));
    xTaskCreate(line_task, "cmd", 6144, NULL, 6, NULL);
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
    // If nobody reads the port the buffer fills up and output is dropped.
    tinyusb_cdcacm_write_queue(TINYUSB_CDC_ACM_0, (const uint8_t *)buf, n);
    tinyusb_cdcacm_write_flush(TINYUSB_CDC_ACM_0, 0);
    xSemaphoreGive(s_tx_mutex);
}

// ---------------------------------------------------------------- HID mode

enum { RID_KEYBOARD = 1, RID_POINTER = 2, RID_CONSUMER = 3 };

static const uint8_t s_hid_report_desc[] = {
    TUD_HID_REPORT_DESC_KEYBOARD(HID_REPORT_ID(RID_KEYBOARD)),
    TUD_HID_REPORT_DESC_ABSMOUSE(HID_REPORT_ID(RID_POINTER)),
    TUD_HID_REPORT_DESC_CONSUMER(HID_REPORT_ID(RID_CONSUMER)),
};

static const tusb_desc_device_t s_hid_dev_desc = {
    .bLength = sizeof(tusb_desc_device_t),
    .bDescriptorType = TUSB_DESC_DEVICE,
    .bcdUSB = 0x0200,
    .bDeviceClass = 0,
    .bDeviceSubClass = 0,
    .bDeviceProtocol = 0,
    .bMaxPacketSize0 = CFG_TUD_ENDPOINT0_SIZE,
    .idVendor = USB_VID,
    .idProduct = USB_PID_HID,
    .bcdDevice = 0x0100,
    .iManufacturer = 1,
    .iProduct = 2,
    .iSerialNumber = 3,
    .bNumConfigurations = 1,
};

static const uint8_t s_hid_cfg_desc[] = {
    TUD_CONFIG_DESCRIPTOR(1, 1, 0, TUD_CONFIG_DESC_LEN + TUD_HID_DESC_LEN, TUSB_DESC_CONFIG_ATT_REMOTE_WAKEUP, 100),
    TUD_HID_DESCRIPTOR(0, 4, HID_ITF_PROTOCOL_NONE, sizeof(s_hid_report_desc), 0x81, 16, 1),
};

typedef struct {
    uint8_t rid;  // RID_KEYBOARD or RID_CONSUMER
    union {
        struct { uint8_t mod; uint8_t keys[6]; } k;
        uint16_t usage;
    };
} hid_evt_t;

static QueueHandle_t s_evt_q;
static TaskHandle_t s_hid_task;
static portMUX_TYPE s_mux = portMUX_INITIALIZER_UNLOCKED;
static struct { uint16_t x, y; uint8_t buttons; int16_t wheel, pan; bool dirty; } s_ptr;
static volatile bool s_kbd_down, s_consumer_down;
static volatile uint8_t s_leds;

uint8_t const *tud_hid_descriptor_report_cb(uint8_t instance)
{
    (void)instance;
    return s_hid_report_desc;
}

uint16_t tud_hid_get_report_cb(uint8_t instance, uint8_t report_id, hid_report_type_t type, uint8_t *buffer, uint16_t reqlen)
{
    (void)instance; (void)report_id; (void)type; (void)buffer; (void)reqlen;
    return 0;
}

void tud_hid_set_report_cb(uint8_t instance, uint8_t report_id, hid_report_type_t type, uint8_t const *buffer, uint16_t bufsize)
{
    (void)instance;
    // Keyboard LED state (Num/Caps/Scroll Lock) from the host.
    if (type == HID_REPORT_TYPE_OUTPUT && bufsize >= 1) {
        if (report_id == RID_KEYBOARD) s_leds = buffer[0];
        else if (report_id == 0 && bufsize >= 2 && buffer[0] == RID_KEYBOARD) s_leds = buffer[1];
    }
}

void tud_hid_report_complete_cb(uint8_t instance, uint8_t const *report, uint16_t len)
{
    (void)instance; (void)report; (void)len;
    if (s_hid_task) xTaskNotifyGive(s_hid_task);
}

static int8_t clamp8(int16_t v) { return v > 127 ? 127 : (v < -127 ? -127 : (int8_t)v); }

static void hid_task(void *arg)
{
    int64_t last_wake = 0;
    (void)arg;
    for (;;) {
        ulTaskNotifyTake(pdTRUE, pdMS_TO_TICKS(5));
        bool pending = uxQueueMessagesWaiting(s_evt_q) > 0 || s_ptr.dirty;
        if (!pending) continue;

        if (!tud_mounted() || tud_suspended()) {
            // Input for a sleeping host wakes it up but is not typed afterwards.
            int64_t now = esp_timer_get_time();
            if (tud_mounted() && now - last_wake > 500000) {
                tud_remote_wakeup();
                last_wake = now;
            }
            xQueueReset(s_evt_q);
            portENTER_CRITICAL(&s_mux);
            s_ptr.dirty = false; s_ptr.wheel = 0; s_ptr.pan = 0; s_ptr.buttons = 0;
            portEXIT_CRITICAL(&s_mux);
            s_kbd_down = s_consumer_down = false;
            continue;
        }
        if (!tud_hid_ready()) continue;  // woken again by the report-complete callback

        hid_evt_t e;
        if (xQueueReceive(s_evt_q, &e, 0) == pdTRUE) {
            if (e.rid == RID_KEYBOARD) tud_hid_keyboard_report(RID_KEYBOARD, e.k.mod, e.k.keys);
            else tud_hid_report(RID_CONSUMER, &e.usage, sizeof(e.usage));
        } else if (s_ptr.dirty) {
            uint16_t x, y; uint8_t b; int8_t w, p;
            portENTER_CRITICAL(&s_mux);
            x = s_ptr.x; y = s_ptr.y; b = s_ptr.buttons;
            w = clamp8(s_ptr.wheel); p = clamp8(s_ptr.pan);
            s_ptr.wheel -= w; s_ptr.pan -= p;
            s_ptr.dirty = (s_ptr.wheel != 0 || s_ptr.pan != 0);
            portEXIT_CRITICAL(&s_mux);
            tud_hid_abs_mouse_report(RID_POINTER, b, (int16_t)x, (int16_t)y, w, p);
        }
    }
}

void usb_start_hid(void)
{
    make_serial();
    s_evt_q = xQueueCreate(64, sizeof(hid_evt_t));
    const tinyusb_config_t cfg = {
        .device_descriptor = &s_hid_dev_desc,
        .string_descriptor = s_strings,
        .string_descriptor_count = sizeof(s_strings) / sizeof(s_strings[0]),
        .external_phy = false,
        .configuration_descriptor = s_hid_cfg_desc,
    };
    ESP_ERROR_CHECK(tinyusb_driver_install(&cfg));
    xTaskCreate(hid_task, "hid", 4096, NULL, 10, &s_hid_task);
}

static void push_evt(const hid_evt_t *e)
{
    if (xQueueSend(s_evt_q, e, 0) != pdTRUE) {
        // Queue full (host not polling): keep only the newest state.
        xQueueReset(s_evt_q);
        xQueueSend(s_evt_q, e, 0);
    }
    xTaskNotifyGive(s_hid_task);
}

void hid_set_keyboard(uint8_t mod, const uint8_t keys[6])
{
    hid_evt_t e = { .rid = RID_KEYBOARD };
    bool down = mod != 0;
    e.k.mod = mod;
    memcpy(e.k.keys, keys, 6);
    for (int i = 0; i < 6; i++) down |= keys[i] != 0;
    s_kbd_down = down;
    push_evt(&e);
}

void hid_set_pointer(uint16_t x, uint16_t y, uint8_t buttons, int8_t wheel, int8_t pan)
{
    if (x > 32767) x = 32767;
    if (y > 32767) y = 32767;
    portENTER_CRITICAL(&s_mux);
    s_ptr.x = x; s_ptr.y = y; s_ptr.buttons = buttons & 0x1F;
    s_ptr.wheel += wheel; s_ptr.pan += pan;
    s_ptr.dirty = true;
    portEXIT_CRITICAL(&s_mux);
    xTaskNotifyGive(s_hid_task);
}

void hid_set_consumer(uint16_t usage)
{
    hid_evt_t e = { .rid = RID_CONSUMER, .usage = usage };
    s_consumer_down = usage != 0;
    push_evt(&e);
}

void hid_release_all(void)
{
    static const uint8_t none[6] = {0};
    xQueueReset(s_evt_q);
    hid_set_keyboard(0, none);
    hid_set_consumer(0);
    portENTER_CRITICAL(&s_mux);
    s_ptr.buttons = 0; s_ptr.wheel = 0; s_ptr.pan = 0; s_ptr.dirty = true;
    portEXIT_CRITICAL(&s_mux);
    xTaskNotifyGive(s_hid_task);
}

void hid_wiggle(void)
{
    // A few pixels on any common resolution, then back to where it was.
    const uint16_t step = 64;
    portENTER_CRITICAL(&s_mux);
    uint16_t x = s_ptr.x, y = s_ptr.y;
    uint8_t b = s_ptr.buttons;
    portEXIT_CRITICAL(&s_mux);
    hid_set_pointer(x >= 32767 - step ? x - step : x + step, y, b, 0, 0);
    vTaskDelay(pdMS_TO_TICKS(60));
    hid_set_pointer(x, y, b, 0, 0);
}

bool hid_any_down(void) { return s_kbd_down || s_consumer_down || s_ptr.buttons != 0; }
uint8_t hid_leds(void) { return s_leds; }
bool hid_mounted(void) { return tud_mounted(); }
bool hid_suspended(void) { return tud_suspended(); }
bool usb_can_hid(void) { return true; }

#endif
