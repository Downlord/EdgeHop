#include "radio.h"
#include <string.h>
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_now.h"
#include "esp_random.h"
#include "esp_timer.h"
#include "esp_wifi.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "mbedtls/md.h"
#include "mbedtls/sha256.h"
#include "proto.h"
#include "usb_dev.h"

static const char *TAG = "radio";

#define RELEASE_TIMEOUT_MS 500     // slave: release everything after this much silence
#define WIGGLE_GRANT_MS 30000      // slave: a wiggle heartbeat is valid this long
#define WIGGLE_PERIOD_MS 30000     // slave: time between wiggles, and idle time before one
#define HELLO_PERIOD_MS 500        // master: retry interval while a slave is down
#define MAX_SEND_FAILS 10          // master: consecutive failed sends before a link is down

#define PKT_MAX (sizeof(pkt_hdr_t) + PROTO_MAX_PAYLOAD + PROTO_TAG_LEN)

typedef struct {
    uint8_t kind;  // 0 = received packet, 1 = send result
    uint8_t mac[6];
    int8_t rssi;
    uint8_t ok;
    uint8_t len;
    uint8_t data[PKT_MAX];
} radio_evt_t;

static QueueHandle_t s_q;
static SemaphoreHandle_t s_lock;

static int64_t now_ms(void) { return esp_timer_get_time() / 1000; }

// ------------------------------------------------------------ packet auth

// The HMAC key is derived from the link key so the two uses stay separate.
static void derive_auth_key(const uint8_t key[16], uint8_t out[32])
{
    static const char label[] = "edgehop-auth-v1";
    mbedtls_sha256_context c;
    mbedtls_sha256_init(&c);
    mbedtls_sha256_starts(&c, 0);
    mbedtls_sha256_update(&c, (const uint8_t *)label, sizeof(label) - 1);
    mbedtls_sha256_update(&c, key, 16);
    mbedtls_sha256_finish(&c, out);
    mbedtls_sha256_free(&c);
}

static void compute_tag(const uint8_t akey[32], const uint8_t *msg, size_t len, uint8_t tag[PROTO_TAG_LEN])
{
    uint8_t full[32];
    mbedtls_md_hmac(mbedtls_md_info_from_type(MBEDTLS_MD_SHA256), akey, 32, msg, len, full);
    memcpy(tag, full, PROTO_TAG_LEN);
}

static bool tag_ok(const uint8_t akey[32], const uint8_t *pkt, size_t len)
{
    uint8_t tag[PROTO_TAG_LEN], diff = 0;
    compute_tag(akey, pkt, len - PROTO_TAG_LEN, tag);
    for (int i = 0; i < PROTO_TAG_LEN; i++) diff |= tag[i] ^ pkt[len - PROTO_TAG_LEN + i];
    return diff == 0;
}

static void send_pkt(const uint8_t mac[6], const uint8_t akey[32], uint8_t type, uint32_t epoch, uint32_t seq,
                     const void *payload, uint8_t plen)
{
    uint8_t buf[PKT_MAX];
    pkt_hdr_t h = { .type = type, .ver = PROTO_VERSION, .epoch = epoch, .seq = seq };
    if (plen > PROTO_MAX_PAYLOAD) return;
    memcpy(buf, &h, sizeof(h));
    if (plen) memcpy(buf + sizeof(h), payload, plen);
    compute_tag(akey, buf, sizeof(h) + plen, buf + sizeof(h) + plen);
    esp_now_send(mac, buf, sizeof(h) + plen + PROTO_TAG_LEN);
}

// ------------------------------------------------------------ common setup

static void on_recv(const esp_now_recv_info_t *info, const uint8_t *data, int len)
{
    radio_evt_t e = { .kind = 0 };
    if (len < (int)(sizeof(pkt_hdr_t) + PROTO_TAG_LEN) || len > (int)PKT_MAX) return;
    memcpy(e.mac, info->src_addr, 6);
    e.rssi = info->rx_ctrl ? info->rx_ctrl->rssi : 0;
    e.len = (uint8_t)len;
    memcpy(e.data, data, len);
    xQueueSend(s_q, &e, 0);
}

static void on_sent(const esp_now_send_info_t *info, esp_now_send_status_t status)
{
    radio_evt_t e = { .kind = 1, .ok = status == ESP_NOW_SEND_SUCCESS };
    if (!info || !info->des_addr) return;
    memcpy(e.mac, info->des_addr, 6);
    xQueueSend(s_q, &e, 0);
}

static void add_peer(const uint8_t mac[6], const uint8_t key[16])
{
    esp_now_peer_info_t p = { .channel = 0, .ifidx = WIFI_IF_STA, .encrypt = true };
    memcpy(p.peer_addr, mac, 6);
    memcpy(p.lmk, key, 16);
    if (esp_now_is_peer_exist(mac)) esp_now_del_peer(mac);
    esp_err_t err = esp_now_add_peer(&p);
    if (err != ESP_OK) ESP_LOGE(TAG, "add peer failed: %s", esp_err_to_name(err));
}

static void radio_common_init(bool with_send_cb)
{
    uint8_t ch = g_cfg.channel >= 1 && g_cfg.channel <= 13 ? g_cfg.channel : 1;
    wifi_init_config_t wc = WIFI_INIT_CONFIG_DEFAULT();
    s_q = xQueueCreate(32, sizeof(radio_evt_t));
    s_lock = xSemaphoreCreateMutex();
    ESP_ERROR_CHECK(esp_netif_init());
    ESP_ERROR_CHECK(esp_event_loop_create_default());
    ESP_ERROR_CHECK(esp_wifi_init(&wc));
    ESP_ERROR_CHECK(esp_wifi_set_storage(WIFI_STORAGE_RAM));
    ESP_ERROR_CHECK(esp_wifi_set_mode(WIFI_MODE_STA));
    ESP_ERROR_CHECK(esp_wifi_start());
    ESP_ERROR_CHECK(esp_wifi_set_ps(WIFI_PS_NONE));  // lowest latency
    ESP_ERROR_CHECK(esp_wifi_set_channel(ch, WIFI_SECOND_CHAN_NONE));
    ESP_ERROR_CHECK(esp_now_init());
    ESP_ERROR_CHECK(esp_now_register_recv_cb(on_recv));
    if (with_send_cb) ESP_ERROR_CHECK(esp_now_register_send_cb(on_sent));
}

// ------------------------------------------------------------ slave

static struct {
    uint8_t akey[32];
    uint32_t epoch, rx_seq, tx_seq;
    int64_t last_rx, last_input, wiggle_until, last_wiggle, last_stale;
} s_sl;

bool radio_slave_linked(void) { return s_sl.epoch != 0 && now_ms() - s_sl.last_rx < 3000; }
bool radio_slave_active(void) { return s_sl.last_input != 0 && now_ms() - s_sl.last_input < 1000; }

static void slave_handle(const radio_evt_t *e)
{
    pkt_hdr_t h;
    const uint8_t *pl = e->data + sizeof(h);
    size_t plen = e->len - sizeof(h) - PROTO_TAG_LEN;
    int64_t now = now_ms();

    if (e->kind != 0 || memcmp(e->mac, g_cfg.master_mac, 6) != 0) return;
    memcpy(&h, e->data, sizeof(h));
    if (h.ver != PROTO_VERSION || !tag_ok(s_sl.akey, e->data, e->len)) return;

    if (h.type == PKT_HELLO) {
        if (plen != 4) return;
        // New session: fresh id, counters reset, nothing left held down.
        do { s_sl.epoch = esp_random(); } while (s_sl.epoch == 0);
        s_sl.rx_seq = 0;
        s_sl.tx_seq = 0;
        s_sl.last_rx = now;
        hid_release_all();
        send_pkt(g_cfg.master_mac, s_sl.akey, PKT_HELLO_ACK, s_sl.epoch, 0, pl, 4);
        return;
    }
    if (s_sl.epoch == 0 || h.epoch != s_sl.epoch) {
        if (now - s_sl.last_stale > 100) {
            s_sl.last_stale = now;
            send_pkt(g_cfg.master_mac, s_sl.akey, PKT_STALE, h.epoch, 0, NULL, 0);
        }
        return;
    }
    if (h.seq <= s_sl.rx_seq) return;  // duplicate or replay
    s_sl.rx_seq = h.seq;
    s_sl.last_rx = now;

    switch (h.type) {
    case PKT_KBD:
        if (plen != sizeof(pl_kbd_t)) break;
        s_sl.last_input = now;
        hid_set_keyboard(pl[0], pl + 1);
        break;
    case PKT_PTR: {
        pl_ptr_t p;
        if (plen != sizeof(p)) break;
        memcpy(&p, pl, sizeof(p));
        s_sl.last_input = now;
        hid_set_pointer(p.x, p.y, p.buttons, p.wheel, p.pan);
        break;
    }
    case PKT_CONSUMER: {
        uint16_t usage;
        if (plen != 2) break;
        memcpy(&usage, pl, 2);
        s_sl.last_input = now;
        hid_set_consumer(usage);
        break;
    }
    case PKT_RELEASE:
        hid_release_all();
        break;
    case PKT_HEARTBEAT: {
        uint8_t st[2];
        if (plen != 1) break;
        s_sl.wiggle_until = (pl[0] & HB_WIGGLE) ? now + WIGGLE_GRANT_MS : 0;
        st[0] = hid_leds();
        st[1] = (hid_mounted() ? ST_MOUNTED : 0) | (hid_suspended() ? ST_SUSPENDED : 0) |
                (s_sl.wiggle_until ? ST_WIGGLE : 0);
        send_pkt(g_cfg.master_mac, s_sl.akey, PKT_STATUS, s_sl.epoch, ++s_sl.tx_seq, st, sizeof(st));
        break;
    }
    default:
        break;
    }
}

static void slave_task(void *arg)
{
    radio_evt_t e;
    (void)arg;
    for (;;) {
        if (xQueueReceive(s_q, &e, pdMS_TO_TICKS(50)) == pdTRUE) slave_handle(&e);

        int64_t now = now_ms();
        // Safety: never leave a key or button stuck when the master goes quiet.
        if (hid_any_down() && now - s_sl.last_rx > RELEASE_TIMEOUT_MS) hid_release_all();

        // Keep-awake wiggle: only while the master keeps granting it and nobody is using this PC.
        if (s_sl.wiggle_until && now >= s_sl.wiggle_until) s_sl.wiggle_until = 0;
        if (s_sl.wiggle_until && now - s_sl.last_input > WIGGLE_PERIOD_MS &&
            now - s_sl.last_wiggle > WIGGLE_PERIOD_MS && hid_mounted() && !hid_suspended()) {
            s_sl.last_wiggle = now;
            hid_wiggle();
        }
    }
}

void radio_start_slave(void)
{
    derive_auth_key(g_cfg.key, s_sl.akey);
    radio_common_init(false);
    add_peer(g_cfg.master_mac, g_cfg.key);
    xTaskCreate(slave_task, "radio", 4096, NULL, 9, NULL);
}

// ------------------------------------------------------------ master

typedef struct {
    bool used, up;
    uint8_t id, mac[6], akey[32];
    uint32_t epoch, tx_seq, rx_seq, nonce;
    int fails;
    int64_t last_hello;
} mpeer_t;

static mpeer_t s_peers[MAX_PEERS];

static mpeer_t *peer_by_mac(const uint8_t mac[6])
{
    for (int i = 0; i < MAX_PEERS; i++)
        if (s_peers[i].used && memcmp(s_peers[i].mac, mac, 6) == 0) return &s_peers[i];
    return NULL;
}

static mpeer_t *peer_by_id(uint8_t id)
{
    for (int i = 0; i < MAX_PEERS; i++)
        if (s_peers[i].used && s_peers[i].id == id) return &s_peers[i];
    return NULL;
}

static void peer_down(mpeer_t *p)
{
    if (p->up) usb_cdc_printf("!L %u DOWN", p->id);
    p->up = false;
    p->epoch = 0;
    p->fails = 0;
    p->last_hello = 0;  // retry right away
}

static void master_handle(const radio_evt_t *e)
{
    mpeer_t *p = peer_by_mac(e->mac);
    if (!p) return;

    if (e->kind == 1) {
        if (e->ok) p->fails = 0;
        else if (p->up && ++p->fails >= MAX_SEND_FAILS) peer_down(p);
        return;
    }

    pkt_hdr_t h;
    const uint8_t *pl = e->data + sizeof(h);
    size_t plen = e->len - sizeof(h) - PROTO_TAG_LEN;
    memcpy(&h, e->data, sizeof(h));
    if (h.ver != PROTO_VERSION || !tag_ok(p->akey, e->data, e->len)) return;

    switch (h.type) {
    case PKT_HELLO_ACK: {
        uint32_t nonce;
        if (plen != 4 || h.epoch == 0) break;
        memcpy(&nonce, pl, 4);
        if (p->nonce == 0 || nonce != p->nonce) break;  // not an answer to our latest HELLO
        p->nonce = 0;
        p->epoch = h.epoch;
        p->tx_seq = 0;
        p->rx_seq = 0;
        p->fails = 0;
        p->up = true;
        usb_cdc_printf("!L %u UP", p->id);
        break;
    }
    case PKT_STATUS:
        if (!p->up || plen != 2 || h.epoch != p->epoch || h.seq <= p->rx_seq) break;
        p->rx_seq = h.seq;
        usb_cdc_printf("!S %u %d %02X %02X", p->id, e->rssi, pl[0], pl[1]);
        break;
    case PKT_STALE:
        // The slave restarted or lost our session.
        if (p->up && h.epoch == p->epoch) peer_down(p);
        break;
    default:
        break;
    }
}

static void master_task(void *arg)
{
    radio_evt_t e;
    (void)arg;
    for (;;) {
        bool got = xQueueReceive(s_q, &e, pdMS_TO_TICKS(50)) == pdTRUE;
        xSemaphoreTake(s_lock, portMAX_DELAY);
        if (got) master_handle(&e);
        int64_t now = now_ms();
        for (int i = 0; i < MAX_PEERS; i++) {
            mpeer_t *p = &s_peers[i];
            if (!p->used || p->up || now - p->last_hello < HELLO_PERIOD_MS) continue;
            p->last_hello = now;
            do { p->nonce = esp_random(); } while (p->nonce == 0);
            send_pkt(p->mac, p->akey, PKT_HELLO, 0, 0, &p->nonce, 4);
        }
        xSemaphoreGive(s_lock);
    }
}

static void load_peer(int slot)
{
    mpeer_t *p = &s_peers[slot];
    const peer_cfg_t *c = &g_cfg.peers[slot];
    if (p->used) {
        esp_now_del_peer(p->mac);
        if (p->up) usb_cdc_printf("!L %u DOWN", p->id);
    }
    memset(p, 0, sizeof(*p));
    if (!c->used) return;
    p->used = true;
    p->id = c->id;
    memcpy(p->mac, c->mac, 6);
    derive_auth_key(c->key, p->akey);
    add_peer(c->mac, c->key);
}

void radio_start_master(void)
{
    radio_common_init(true);
    for (int i = 0; i < MAX_PEERS; i++) load_peer(i);
    xTaskCreate(master_task, "radio", 4096, NULL, 9, NULL);
}

void radio_master_peer_changed(int slot)
{
    if (!s_lock || slot < 0 || slot >= MAX_PEERS) return;
    xSemaphoreTake(s_lock, portMAX_DELAY);
    load_peer(slot);
    xSemaphoreGive(s_lock);
}

bool radio_master_send(uint8_t id, uint8_t type, const void *payload, uint8_t len)
{
    bool ok = false;
    if (!s_lock) return false;
    xSemaphoreTake(s_lock, portMAX_DELAY);
    mpeer_t *p = peer_by_id(id);
    if (p && p->up) {
        send_pkt(p->mac, p->akey, type, p->epoch, ++p->tx_seq, payload, len);
        ok = true;
    }
    xSemaphoreGive(s_lock);
    return ok;
}

bool radio_master_peer_up(uint8_t id)
{
    bool up = false;
    if (!s_lock) return false;
    xSemaphoreTake(s_lock, portMAX_DELAY);
    mpeer_t *p = peer_by_id(id);
    up = p && p->up;
    xSemaphoreGive(s_lock);
    return up;
}
