// Radio protocol between master and slave dongles (ESP-NOW payload).
// Packet layout: pkt_hdr_t | payload | 8-byte HMAC tag.
#pragma once
#include <stdint.h>

#define PROTO_VERSION 1
#define PROTO_TAG_LEN 8
#define PROTO_MAX_PAYLOAD 16

enum {
    PKT_HELLO = 1,   // master -> slave: payload nonce(u32). Starts a new session.
    PKT_HELLO_ACK,   // slave -> master: payload nonce(u32) echoed, hdr.epoch = new session id
    PKT_KBD,         // payload: modifiers(u8), keys[6]
    PKT_PTR,         // payload: x(u16), y(u16), buttons(u8), wheel(i8), pan(i8)
    PKT_CONSUMER,    // payload: usage(u16), 0 = released
    PKT_RELEASE,     // no payload: release all keys and buttons
    PKT_HEARTBEAT,   // payload: flags(u8), see HB_*
    PKT_STATUS,      // slave -> master: leds(u8), flags(u8), see ST_*
    PKT_STALE,       // slave -> master: hdr.epoch echoes the rejected epoch
};

#define HB_ACTIVE 0x01  // this slave is the active screen
#define HB_WIGGLE 0x02  // keep-awake wiggle allowed

#define ST_MOUNTED   0x01
#define ST_SUSPENDED 0x02
#define ST_WIGGLE    0x04

typedef struct __attribute__((packed)) {
    uint8_t type;
    uint8_t ver;
    uint32_t epoch;  // session id chosen by the slave, 0 only in HELLO
    uint32_t seq;    // strictly increasing per sender within a session
} pkt_hdr_t;

typedef struct __attribute__((packed)) { uint8_t mod; uint8_t keys[6]; } pl_kbd_t;
typedef struct __attribute__((packed)) { uint16_t x, y; uint8_t buttons; int8_t wheel, pan; } pl_ptr_t;
