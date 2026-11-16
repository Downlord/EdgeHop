// Line-based command interpreter on the USB serial port.
// See firmware/README.md for the command reference.
#include "cmd.h"
#include <stdlib.h>
#include <string.h>
#include "config.h"
#include "esp_mac.h"
#include "esp_system.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "proto.h"
#include "radio.h"
#include "usb_dev.h"

#define MAX_ARGS 10

static bool s_master_running;

void cmd_set_master_running(bool running) { s_master_running = running; }

static int hexval(char c)
{
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

// Parses exactly n bytes of hex; ':' and '-' separators are allowed.
static bool parse_hex(const char *s, uint8_t *out, size_t n)
{
    size_t i = 0;
    while (*s) {
        if (*s == ':' || *s == '-') { s++; continue; }
        int hi = hexval(s[0]), lo = s[1] ? hexval(s[1]) : -1;
        if (hi < 0 || lo < 0 || i >= n) return false;
        out[i++] = (uint8_t)(hi << 4 | lo);
        s += 2;
    }
    return i == n;
}

static bool parse_num(const char *s, int base, long min, long max, long *out)
{
    char *end;
    long v = strtol(s, &end, base);
    if (end == s || *end != 0 || v < min || v > max) return false;
    *out = v;
    return true;
}

static const char *role_name(void)
{
    return g_cfg.role == ROLE_MASTER ? "master" : g_cfg.role == ROLE_SLAVE ? "slave" : "none";
}

static void reboot_soon(void)
{
    vTaskDelay(pdMS_TO_TICKS(200));  // let the reply leave first
    esp_restart();
}

static void cmd_admin(int argc, char **argv)
{
    long a, b;
    uint8_t mac[6], key[16];

    if (!strcmp(argv[0], "ID")) {
        esp_read_mac(mac, ESP_MAC_WIFI_STA);
        usb_cdc_printf("OK ID mac=%02X:%02X:%02X:%02X:%02X:%02X role=%s channel=%u id=%u fw=%s hid=%d", mac[0], mac[1],
                       mac[2], mac[3], mac[4], mac[5], role_name(), g_cfg.channel, g_cfg.id, FW_VERSION, usb_can_hid());
    } else if (!strcmp(argv[0], "ROLE") && argc == 3 && !strcmp(argv[1], "MASTER")) {
        // ROLE MASTER <channel>   (takes effect after REBOOT)
        if (!parse_num(argv[2], 10, 1, 13, &a)) { usb_cdc_printf("ERR channel"); return; }
        if (g_cfg.role != ROLE_MASTER) memset(&g_cfg, 0, sizeof(g_cfg));
        g_cfg.role = ROLE_MASTER;
        g_cfg.channel = (uint8_t)a;
        usb_cdc_printf(config_save() == ESP_OK ? "OK" : "ERR save");
    } else if (!strcmp(argv[0], "PROV") && argc == 6 && !strcmp(argv[1], "SLAVE")) {
        // PROV SLAVE <master_mac> <key> <channel> <id>   (takes effect after REBOOT)
        if (!usb_can_hid()) { usb_cdc_printf("ERR no usb hid"); return; }
        if (!parse_hex(argv[2], mac, 6) || !parse_hex(argv[3], key, 16) || !parse_num(argv[4], 10, 1, 13, &a) ||
            !parse_num(argv[5], 10, 1, 250, &b)) {
            usb_cdc_printf("ERR args");
            return;
        }
        memset(&g_cfg, 0, sizeof(g_cfg));
        g_cfg.role = ROLE_SLAVE;
        g_cfg.channel = (uint8_t)a;
        g_cfg.id = (uint8_t)b;
        memcpy(g_cfg.master_mac, mac, 6);
        memcpy(g_cfg.key, key, 16);
        usb_cdc_printf(config_save() == ESP_OK ? "OK" : "ERR save");
    } else if (!strcmp(argv[0], "PEER") && argc >= 2 && g_cfg.role == ROLE_MASTER) {
        if (!strcmp(argv[1], "LIST")) {
            for (int i = 0; i < MAX_PEERS; i++) {
                const peer_cfg_t *p = &g_cfg.peers[i];
                if (!p->used) continue;
                usb_cdc_printf("PEER %u %02X:%02X:%02X:%02X:%02X:%02X %s", p->id, p->mac[0], p->mac[1], p->mac[2],
                               p->mac[3], p->mac[4], p->mac[5], radio_master_peer_up(p->id) ? "UP" : "DOWN");
            }
            usb_cdc_printf("OK");
        } else if (!strcmp(argv[1], "ADD") && argc == 5) {
            // PEER ADD <id> <mac> <key>
            int slot = -1;
            if (!parse_num(argv[2], 10, 1, 250, &a) || !parse_hex(argv[3], mac, 6) || !parse_hex(argv[4], key, 16)) {
                usb_cdc_printf("ERR args");
                return;
            }
            // An entry with the same id or MAC is replaced.
            for (int i = 0; i < MAX_PEERS; i++) {
                peer_cfg_t *p = &g_cfg.peers[i];
                if (p->used && (p->id == a || !memcmp(p->mac, mac, 6))) {
                    memset(p, 0, sizeof(*p));
                    if (s_master_running) radio_master_peer_changed(i);
                }
            }
            for (int i = 0; i < MAX_PEERS && slot < 0; i++)
                if (!g_cfg.peers[i].used) slot = i;
            if (slot < 0) { usb_cdc_printf("ERR full"); return; }
            g_cfg.peers[slot].used = 1;
            g_cfg.peers[slot].id = (uint8_t)a;
            memcpy(g_cfg.peers[slot].mac, mac, 6);
            memcpy(g_cfg.peers[slot].key, key, 16);
            if (config_save() != ESP_OK) { usb_cdc_printf("ERR save"); return; }
            if (s_master_running) radio_master_peer_changed(slot);
            usb_cdc_printf("OK");
        } else if (!strcmp(argv[1], "DEL") && argc == 3) {
            if (!parse_num(argv[2], 10, 1, 250, &a)) { usb_cdc_printf("ERR args"); return; }
            for (int i = 0; i < MAX_PEERS; i++) {
                if (g_cfg.peers[i].used && g_cfg.peers[i].id == a) {
                    memset(&g_cfg.peers[i], 0, sizeof(g_cfg.peers[i]));
                    config_save();
                    if (s_master_running) radio_master_peer_changed(i);
                    usb_cdc_printf("OK");
                    return;
                }
            }
            usb_cdc_printf("ERR unknown id");
        } else {
            usb_cdc_printf("ERR syntax");
        }
    } else if (!strcmp(argv[0], "FACTORY")) {
        config_erase();
        usb_cdc_printf("OK");
        reboot_soon();
    } else if (!strcmp(argv[0], "REBOOT")) {
        usb_cdc_printf("OK");
        reboot_soon();
    } else {
        usb_cdc_printf("ERR unknown command");
    }
}

// Input commands are not acknowledged; they run at up to a few hundred per second.
static bool cmd_input(int argc, char **argv)
{
    long id, v[6];
    if (strlen(argv[0]) != 1 || argc < 2 || !strchr("KMCRH", argv[0][0])) return false;
    if (!s_master_running || !parse_num(argv[1], 10, 1, 250, &id)) return true;

    switch (argv[0][0]) {
    case 'K': {  // K <id> <modifiers hex> [up to 6 key usages, hex]
        pl_kbd_t k = {0};
        if (argc < 3 || argc > 9 || !parse_num(argv[2], 16, 0, 255, &v[0])) break;
        k.mod = (uint8_t)v[0];
        for (int i = 3; i < argc; i++) {
            if (!parse_num(argv[i], 16, 0, 255, &v[0])) return true;
            k.keys[i - 3] = (uint8_t)v[0];
        }
        radio_master_send((uint8_t)id, PKT_KBD, &k, sizeof(k));
        break;
    }
    case 'M': {  // M <id> <x 0-32767> <y 0-32767> <buttons hex> [wheel] [pan]
        pl_ptr_t p = {0};
        if (argc < 5 || argc > 7 || !parse_num(argv[2], 10, 0, 32767, &v[0]) ||
            !parse_num(argv[3], 10, 0, 32767, &v[1]) || !parse_num(argv[4], 16, 0, 31, &v[2])) break;
        v[3] = v[4] = 0;
        if (argc > 5 && !parse_num(argv[5], 10, -127, 127, &v[3])) break;
        if (argc > 6 && !parse_num(argv[6], 10, -127, 127, &v[4])) break;
        p.x = (uint16_t)v[0]; p.y = (uint16_t)v[1]; p.buttons = (uint8_t)v[2];
        p.wheel = (int8_t)v[3]; p.pan = (int8_t)v[4];
        radio_master_send((uint8_t)id, PKT_PTR, &p, sizeof(p));
        break;
    }
    case 'C': {  // C <id> <consumer usage hex, 0 = release>
        uint16_t usage;
        if (argc != 3 || !parse_num(argv[2], 16, 0, 0xFFFF, &v[0])) break;
        usage = (uint16_t)v[0];
        radio_master_send((uint8_t)id, PKT_CONSUMER, &usage, sizeof(usage));
        break;
    }
    case 'R':  // R <id>
        radio_master_send((uint8_t)id, PKT_RELEASE, NULL, 0);
        break;
    case 'H': {  // H <id> <flags hex: 1 = active screen, 2 = wiggle allowed>
        uint8_t flags;
        if (argc != 3 || !parse_num(argv[2], 16, 0, 255, &v[0])) break;
        flags = (uint8_t)v[0];
        radio_master_send((uint8_t)id, PKT_HEARTBEAT, &flags, 1);
        break;
    }
    }
    return true;
}

void cmd_on_line(char *line)
{
    char *argv[MAX_ARGS], *save = NULL;
    int argc = 0;
    for (char *t = strtok_r(line, " \t", &save); t && argc < MAX_ARGS; t = strtok_r(NULL, " \t", &save)) argv[argc++] = t;
    if (argc == 0) return;
    if (!cmd_input(argc, argv)) cmd_admin(argc, argv);
}
