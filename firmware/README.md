# Dongle firmware

One firmware for every dongle. The role stored on the dongle decides what it does:

| Stored role | USB device | Behaviour |
|---|---|---|
| none (new dongle) | serial port | waits to be given a role |
| master | serial port | takes input commands from the PC and sends them to the slaves over ESP-NOW |
| slave | keyboard + absolute pointer + media keys | plays back what the master sends |

Holding BOOT for 3 s restarts a dongle once into serial mode, so a slave can be paired again.

Slaves need an ESP32-S3 (or S2), because only those chips can act as a USB keyboard and mouse. The master can also be an ESP32-C6: its USB port can only be a serial port, which is all the master needs. On a C6 the `PROV SLAVE` command answers `ERR no usb hid`.

## Build and flash

Needs PlatformIO. Use the board's **UART** USB port for flashing; the other port (**USB**) is the one the firmware uses.

```
pio run                      # build for ESP32-S3
pio run -t upload            # flash
pio device monitor           # debug log on the UART port

pio run -e c6 -t upload      # build and flash the master-only ESP32-C6 variant
```

A C6 board is flashed and used through its one USB port. It shows up as "USB JTAG/serial debug unit".

Notes for C6 boards:

- The chip prints its boot log on the same USB port after every restart. The PC side must ignore lines that are not replies or events.
- Open the port with RTS off. RTS on with DTR off resets the chip. The app and `tools/dongle.py` do this.
- If `pio run -t upload` hangs on Windows, set the environment variable `PYTHONUTF8=1` first (the flasher's progress bar fails on a non-UTF-8 console).

Run these from PowerShell or cmd, not Git Bash: the ESP-IDF tool installer refuses to run under MSYS.

The status LED is a WS2812 on GPIO 48 (S3) or GPIO 8 (C6) by default. Change `LED_GPIO` in `platformio.ini` for other boards (38 on S3 DevKitC-1 v1.1, -1 for none).

| LED | Meaning |
|---|---|
| yellow, blinking | serial mode, waiting for pairing |
| white | master |
| red, blinking | slave, master not heard |
| blue | slave, linked and idle |
| green | slave, receiving input |

## Try it without the master app

`tools/dongle.py` (needs `pip install pyserial`) pairs and exercises the dongles. With both dongles plugged into the same PC by their USB ports:

```
python tools/dongle.py ports
python tools/dongle.py -p COM7 master --channel 6
python tools/dongle.py -p COM8 pair --master-port COM7 --id 1
```

Move the slave dongle to the other PC, then:

```
python tools/dongle.py -p COM7 peers
python tools/dongle.py -p COM7 demo --id 1
python tools/dongle.py -p COM7 type --id 1 "hello"
```

## Serial protocol

Text lines ending in `\n`, 115200 baud (the rate is ignored on USB).

Admin commands answer with `OK ...` or `ERR ...`:

| Command | Effect |
|---|---|
| `ID` | `OK ID mac=.. role=.. channel=.. id=.. fw=.. hid=0|1` (hid=0: this chip can only be a master) |
| `ROLE MASTER <channel>` | become master on WiFi channel 1–13; applies after `REBOOT` |
| `PROV SLAVE <master_mac> <key> <channel> <id>` | become slave; key is 32 hex digits; applies after `REBOOT` |
| `PEER ADD <id> <mac> <key>` | master: add or replace a slave (at most 6) |
| `PEER DEL <id>` | master: remove a slave |
| `PEER LIST` | master: `PEER <id> <mac> UP|DOWN` per slave, then `OK` |
| `REBOOT` | restart |
| `FACTORY` | erase role, pairing and keys, then restart |

Input commands (master only) are not acknowledged. Numbers are decimal unless marked hex.

| Command | Effect |
|---|---|
| `K <id> <mod hex> [key hex ...]` | full keyboard state: modifier bits and up to 6 HID key usages |
| `M <id> <x> <y> <buttons hex> [wheel] [pan]` | pointer state: x and y 0–32767, button bits, relative wheel steps |
| `C <id> <usage hex>` | consumer (media) key, 0 releases it |
| `R <id>` | release all keys and buttons |
| `H <id> <flags hex>` | heartbeat; flag 1 = active screen, 2 = wiggle allowed |

Events from the master dongle start with `!`:

| Event | Meaning |
|---|---|
| `!L <id> UP` / `!L <id> DOWN` | link to a slave came up or went down |
| `!S <id> <rssi> <leds hex> <flags hex>` | answer to a heartbeat: signal strength, lock-key LEDs, flags (1 = USB mounted, 2 = host asleep, 4 = wiggle granted) |

Rules the PC side must follow:

- While keys or buttons are held on a slave, send something to it at least every 500 ms (a heartbeat every 100 ms is the intended way). Otherwise the slave releases everything.
- For keep-awake wiggle, send `H <id> 2` at least every 30 s (the app sends a heartbeat to every idle slave once a second). The slave stops wiggling on its own when these stop.
- Input for a slave whose link is down is dropped.

## Not done yet

- USB vendor/product IDs are from the pid.codes test range and must be replaced before distributing.
- Firmware update over USB from the master app.
- Flash encryption for the stored keys.
