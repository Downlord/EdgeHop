#pragma once
#include <stdbool.h>
#include <stdint.h>
#include "esp_err.h"

#ifndef FW_VERSION
#define FW_VERSION "dev"
#endif

typedef enum { ROLE_NONE = 0, ROLE_MASTER = 1, ROLE_SLAVE = 2 } role_t;

#define MAX_PEERS 6  // ESP-NOW limit for encrypted peers

typedef struct {
    uint8_t used;
    uint8_t id;
    uint8_t mac[6];
    uint8_t key[16];
} peer_cfg_t;

typedef struct {
    uint32_t magic;
    uint8_t role;
    uint8_t channel;
    uint8_t id;             // slave: own id
    uint8_t master_mac[6];  // slave: paired master
    uint8_t key[16];        // slave: link key
    peer_cfg_t peers[MAX_PEERS];  // master: paired slaves
} config_t;

extern config_t g_cfg;

void config_load(void);
esp_err_t config_save(void);
void config_erase(void);
// One-shot flag: boot into provisioning (USB serial) mode once.
void config_set_prov_flag(void);
bool config_take_prov_flag(void);
