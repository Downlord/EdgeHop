// One firmware for every dongle. The stored role decides what it becomes:
//   no role  -> USB serial, waits to be given a role
//   master   -> USB serial, forwards input from the PC app over ESP-NOW
//   slave    -> USB keyboard/mouse, plays back input received over ESP-NOW
// Holding BOOT for 3 s restarts a dongle once into USB serial mode so a slave
// can be paired again. (Holding BOOT while plugging in does not work: that
// starts the chip's ROM download mode instead of this firmware.)
#include "cmd.h"
#include "config.h"
#include "driver/gpio.h"
#include "esp_log.h"
#include "esp_system.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "led.h"
#include "nvs_flash.h"
#include "radio.h"
#include "usb_dev.h"

#if CONFIG_IDF_TARGET_ESP32C6 || CONFIG_IDF_TARGET_ESP32C3
#define BOOT_BUTTON GPIO_NUM_9
#else
#define BOOT_BUTTON GPIO_NUM_0
#endif

static const char *TAG = "main";
static bool s_hid_mode, s_provisioning;

static void ui_task(void *arg)
{
    int held = 0, tick = 0;
    (void)arg;
    gpio_config_t io = { .pin_bit_mask = 1ULL << BOOT_BUTTON, .mode = GPIO_MODE_INPUT, .pull_up_en = GPIO_PULLUP_ENABLE };
    gpio_config(&io);
    for (;;) {
        vTaskDelay(pdMS_TO_TICKS(100));
        tick++;

        held = gpio_get_level(BOOT_BUTTON) == 0 ? held + 1 : 0;
        if (held >= 30) {
            led_set(40, 40, 40);
            config_set_prov_flag();
            vTaskDelay(pdMS_TO_TICKS(300));
            esp_restart();
        }

        bool blink = (tick / 5) & 1;
        if (s_hid_mode) {
            if (radio_slave_active()) led_set(0, 40, 0);       // green: receiving input
            else if (radio_slave_linked()) led_set(0, 0, 12);  // blue: paired, idle
            else led_set(blink ? 30 : 0, 0, 0);                // red blink: master not heard
        } else if (g_cfg.role == ROLE_MASTER && !s_provisioning) {
            led_set(10, 10, 10);                               // white: master
        } else {
            led_set(blink ? 30 : 0, blink ? 20 : 0, 0);        // yellow blink: waiting for pairing
        }
    }
}

void app_main(void)
{
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND) {
        ESP_ERROR_CHECK(nvs_flash_erase());
        err = nvs_flash_init();
    }
    ESP_ERROR_CHECK(err);

    config_load();
    s_provisioning = config_take_prov_flag();
    led_init();
    ESP_LOGI(TAG, "fw %s role %d provisioning %d", FW_VERSION, g_cfg.role, s_provisioning);

    if (g_cfg.role == ROLE_SLAVE && !s_provisioning && usb_can_hid()) {
        s_hid_mode = true;
        usb_start_hid();
        radio_start_slave();
    } else if (g_cfg.role == ROLE_SLAVE && !s_provisioning) {
        // Test slave on a chip without USB keyboard/mouse: prints received input on the serial port.
        s_hid_mode = true;
        usb_start_cdc(cmd_on_line);
        radio_start_slave();
    } else {
        usb_start_cdc(cmd_on_line);
        if (g_cfg.role == ROLE_MASTER) {
            radio_start_master();
            cmd_set_master_running(true);
        }
    }
    xTaskCreate(ui_task, "ui", 3072, NULL, 3, NULL);
}
