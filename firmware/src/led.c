// Single WS2812 status LED driven through RMT. LED_GPIO < 0 disables it.
#include "led.h"
#include "driver/rmt_tx.h"

#ifndef LED_GPIO
#define LED_GPIO -1
#endif

#if LED_GPIO >= 0
static rmt_channel_handle_t s_chan;
static rmt_encoder_handle_t s_enc;
static uint8_t s_grb[3];
static uint32_t s_last = 0xFFFFFFFF;
#endif

void led_init(void)
{
#if LED_GPIO >= 0
    rmt_tx_channel_config_t cc = {
        .gpio_num = LED_GPIO,
        .clk_src = RMT_CLK_SRC_DEFAULT,
        .resolution_hz = 10000000,  // 0.1 us per tick
        .mem_block_symbols = 64,
        .trans_queue_depth = 2,
    };
    rmt_bytes_encoder_config_t ec = {
        .bit0 = { .level0 = 1, .duration0 = 3, .level1 = 0, .duration1 = 9 },
        .bit1 = { .level0 = 1, .duration0 = 9, .level1 = 0, .duration1 = 3 },
        .flags.msb_first = 1,
    };
    if (rmt_new_tx_channel(&cc, &s_chan) != ESP_OK) { s_chan = NULL; return; }
    if (rmt_new_bytes_encoder(&ec, &s_enc) != ESP_OK || rmt_enable(s_chan) != ESP_OK) { s_chan = NULL; return; }
    led_set(0, 0, 0);
#endif
}

void led_set(uint8_t r, uint8_t g, uint8_t b)
{
#if LED_GPIO >= 0
    uint32_t v = ((uint32_t)r << 16) | ((uint32_t)g << 8) | b;
    if (!s_chan || v == s_last) return;
    s_last = v;
    rmt_tx_wait_all_done(s_chan, 10);
    s_grb[0] = g; s_grb[1] = r; s_grb[2] = b;
    rmt_transmit_config_t tc = { .loop_count = 0 };
    rmt_transmit(s_chan, s_enc, s_grb, sizeof(s_grb), &tc);
#else
    (void)r; (void)g; (void)b;
#endif
}
