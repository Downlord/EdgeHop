#pragma once
#include <stdbool.h>
#include <stdint.h>
#include "config.h"

// Slave: receive input from the paired master and feed the HID layer.
void radio_start_slave(void);
bool radio_slave_linked(void);
bool radio_slave_active(void);  // real input within the last second

// Master: forward input to paired slaves.
void radio_start_master(void);
// Sends one packet to the slave with this id. Returns false if the id is
// unknown or the link to that slave is down.
bool radio_master_send(uint8_t id, uint8_t type, const void *payload, uint8_t len);
bool radio_master_peer_up(uint8_t id);
// Apply a peer that was added to or removed from g_cfg.peers[slot].
void radio_master_peer_changed(int slot);
