#include "config.h"
#include <string.h>
#include "nvs.h"
#include "nvs_flash.h"

#define CFG_MAGIC 0x4B564D31u  // "KVM1"
#define NS "kvm"

config_t g_cfg;

void config_load(void)
{
    nvs_handle_t h;
    size_t len = sizeof(g_cfg);
    memset(&g_cfg, 0, sizeof(g_cfg));
    if (nvs_open(NS, NVS_READONLY, &h) != ESP_OK) return;
    if (nvs_get_blob(h, "cfg", &g_cfg, &len) != ESP_OK || len != sizeof(g_cfg) || g_cfg.magic != CFG_MAGIC) {
        memset(&g_cfg, 0, sizeof(g_cfg));
    }
    nvs_close(h);
}

esp_err_t config_save(void)
{
    nvs_handle_t h;
    g_cfg.magic = CFG_MAGIC;
    esp_err_t err = nvs_open(NS, NVS_READWRITE, &h);
    if (err != ESP_OK) return err;
    err = nvs_set_blob(h, "cfg", &g_cfg, sizeof(g_cfg));
    if (err == ESP_OK) err = nvs_commit(h);
    nvs_close(h);
    return err;
}

void config_erase(void)
{
    nvs_handle_t h;
    memset(&g_cfg, 0, sizeof(g_cfg));
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    nvs_erase_all(h);
    nvs_commit(h);
    nvs_close(h);
}

void config_set_prov_flag(void)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    nvs_set_u8(h, "prov", 1);
    nvs_commit(h);
    nvs_close(h);
}

bool config_take_prov_flag(void)
{
    nvs_handle_t h;
    uint8_t v = 0;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return false;
    if (nvs_get_u8(h, "prov", &v) == ESP_OK && v) {
        nvs_erase_key(h, "prov");
        nvs_commit(h);
    }
    nvs_close(h);
    return v != 0;
}
