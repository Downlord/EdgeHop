# EdgeHop — Specification

## 1. Original brief

I want to create a ESP32 based USB Device that connects to others and replicates mouse and keyboard input from a master to one or multiple slaves using wifi (they should build its own network).
There is a software for this: https://symless.com/synergy
But i want to build it using esp32 devices pluged into usb to simulate mouse and keyboard, because i can not install any software on the slave computer.

there needs to be a configuration appp where i can specify how master and slaves are physically setup so the mouse and keyboard is transmitted when i reach the edge of my screen (see https://symless.com/synergy/_next/image?url=%2Fsynergy%2Fmedia%2F6477791ec9b0327c0ba52b18_screenlayout.gif&w=1920&q=75).

other todos:
- find a project name
- create a website for it -- use githup pages for a start
- create a github repo for it
- home assistant connection to the device to toggle mouse wiggle while office area is occupied

## 2. Goal

Share one keyboard and mouse between a master PC and 2–4 slave PCs. Moving the cursor past a screen edge on the master hands input over to the neighbouring slave, as in Synergy. The slaves run no software: each one only sees a USB keyboard and mouse.

## 3. Decisions

| Topic | Decision |
|---|---|
| Master input capture | Windows app on the master PC |
| Master link | The app talks over USB serial to an ESP32-S3 dongle in the master PC |
| Slaves | 2–4 Windows PCs, one monitor each, one ESP32-S3 dongle each, USB ports not locked down |
| Wireless | ESP-NOW, encrypted, paired devices only, no router or access point |
| Layout editor | Inside the master app |
| Platforms | Master app for Windows first; input capture kept behind an interface so macOS/Linux can follow |
| Hardware | ESP32-S3 boards with native USB (USB-stick form factor preferred). The master dongle may also be an ESP32-C6, which can be a USB serial port but not a keyboard or mouse |
| Firmware | ESP-IDF with TinyUSB, built with PlatformIO; one firmware image, role set during pairing |
| Master app | Native Windows tray app (C# / .NET) |

## 4. Components

Signal path: keyboard/mouse → master PC → master app → USB serial → master dongle → ESP-NOW → slave dongle → USB HID → slave PC.

### 4.1 Master app (Windows)

- Runs in the tray and starts with Windows.
- Captures keyboard and mouse with low-level hooks. While a slave is active it swallows the events, so the master PC does not react, and takes the movement from how far each event tries to move the parked master cursor, so the pointer feels the same as on the master.
- Keeps a virtual cursor for the active slave screen, because a slave cannot report its real cursor position. The virtual cursor decides when the pointer leaves the slave again.
- Sends key, mouse and media events to the master dongle.
- Contains the layout editor, the pairing wizard and the settings (hotkeys, per-slave options).
- Should run elevated; otherwise Windows hides input from the hooks while an elevated window has focus. The first version starts unelevated.

### 4.2 Master dongle (ESP32-S3)

- Appears to the master PC as a USB serial device.
- Forwards events from the app to the addressed slave over ESP-NOW.
- Reports link state per slave (online, signal strength, packet loss) back to the app.

### 4.3 Slave dongle (ESP32-S3)

- Appears to the slave PC as a composite USB HID device:
  - keyboard,
  - absolute pointer with 5 buttons, vertical and horizontal wheel,
  - consumer control (volume, play/pause, next/previous, mute).
- The absolute pointer uses the range 0–32767 on both axes, so the cursor lands exactly where it crossed the edge regardless of the slave's pointer speed settings.
- Shows state on the on-board LED: unpaired, paired but idle, active.
- A new, unpaired dongle starts in provisioning mode (USB serial instead of HID). A paired slave returns to it once when BOOT is held for 3 s while it is running. Holding BOOT while plugging in does not work: that starts the chip's ROM download mode instead of the firmware.

## 5. Behaviour

### 5.1 Screen layout

- The editor shows the master's monitors (read from Windows) and one rectangle per slave.
- The user drags slave rectangles next to any edge of the master or of another slave.
- Each slave has: name, resolution (entered by hand, default 1920×1080), keyboard layout, paired dongle.
- Where two screens share only part of an edge, the crossing position maps proportionally along the shared part.
- The layout is stored on the master PC. The dongles do not need to know it.

### 5.2 Crossing an edge

1. The cursor reaches a master edge that has a neighbour.
2. The app parks and hides the master cursor, marks the slave as active and places the virtual cursor at the matching entry point.
3. All input goes to the slave until the virtual cursor crosses an edge back to the master or on to another slave.
4. On every switch, all keys and buttons held on the screen being left are released there.

Crossing is suppressed while a mouse button is held, so drags do not switch screens by accident.

### 5.3 Hotkeys (configurable)

| Action | Default |
|---|---|
| Jump to screen n | Ctrl+Alt+1 … 5 (1 = master) |
| Back to master | Ctrl+Alt+Home |
| Lock cursor to current screen | Scroll Lock |
| Type clipboard text on active slave | Ctrl+Alt+V |
| Send Ctrl+Alt+Del to active slave | Ctrl+Alt+End |

### 5.4 Clipboard text to slave

- One direction only: master to slave. The text is typed as keystrokes.
- Uses the keyboard layout configured for that slave (German and US in v1).
- Characters the layout cannot produce are skipped and counted; the app shows how many.
- Length limit of 10,000 characters, with a confirmation above 1,000. Escape cancels a running paste.

## 6. Wireless protocol

- ESP-NOW unicast on one fixed channel, set during pairing.
- Every packet carries a type, a sequence counter and the payload.
- Events are sent as full state (all pressed keys, all pressed buttons, absolute position), so a lost packet is corrected by the next one.
- Packet types: hello and hello-ack (start a session), keyboard state, pointer state, consumer key, release all, heartbeat (carries the "active screen" and "wiggle allowed" flags), status, stale session.
- Mouse movement is coalesced to at most 250 packets per second.
- Safety: the master sends a heartbeat every 100 ms to the active slave. A slave that hears nothing for 500 ms releases all keys and buttons.

### Security

- Each slave gets its own key during pairing; all traffic uses ESP-NOW encryption.
- A slave accepts packets only from its paired master address.
- Every packet also carries an 8-byte HMAC-SHA256 tag made with a key derived from the link key, so authenticity does not rest on ESP-NOW encryption alone.
- Replay protection: the slave picks a random session id when the master says hello, and accepts only packets with that id and a rising sequence counter. Recorded packets from an earlier session are rejected.
- ESP-NOW allows at most 6 encrypted peers, which caps one master at 6 slaves.
- Keys are stored in the dongle's flash. Flash encryption is optional and off by default.

## 7. Pairing

1. Plug the master dongle into the master PC. The app detects it and assigns the master role.
2. Plug a new dongle into the master PC. To re-pair a dongle that is already a slave, plug it in and hold BOOT for 3 s.
3. The app writes the master address, a new key, the channel and a name to it.
4. Move the dongle to the slave PC. It appears in the layout editor as online.

The same wizard removes or re-pairs a dongle and updates firmware over USB.

## 8. Targets

| Measure | Target |
|---|---|
| Added latency, master event to slave USB report | under 10 ms typical |
| Range | same room, about 10 m |
| Recovery after replugging a slave dongle | under 2 s |
| Stuck keys after link loss | none (500 ms timeout) |

## 9. Not in v1

- Clipboard from slave to master, files, images.
- Slaves with several monitors.
- Slaves running macOS or Linux.
- Master app on macOS or Linux.
- Mirroring Caps Lock / Num Lock state from the slave back to the master.
- Using the system without the master app (keyboard plugged directly into a dongle).

## 10. Milestones

1. Slave firmware: composite HID device, driven by test commands over serial.
2. Radio link: master dongle to one slave, encrypted, with heartbeat and release-on-timeout.
3. Master app core: capture, virtual cursor, one slave on a fixed edge.
4. Layout editor and several slaves.
5. Pairing wizard and firmware update.
6. Hotkeys, media keys, clipboard typing.
7. Mouse wiggle with Home Assistant.

State on 2026-11-16: the firmware for milestones 1, 2 and the wiggle builds; the app for milestones 3 to 7 builds and its core logic is unit-tested. One ESP32-C6 board runs the firmware as master: the serial protocol and the app's connection to it are verified on it. The radio link and the slave (USB keyboard/mouse) side have not run on hardware yet, because that needs an ESP32-S3 board. Firmware update from the app is not written, and hotkeys are edited in the settings file, not in the app.

## 11. Other todos

- Project name: EdgeHop (chosen 2026-11-16; not yet checked against existing products and trademarks).
- Create a website for it; GitHub Pages for a start.
- Create a GitHub repo for it.
- Home Assistant connection to toggle mouse wiggle while the office area is occupied (specified in section 12).

## 12. Mouse wiggle (keep slaves awake)

Purpose: the slaves stay awake while the office is occupied and the master PC is in use, and everything goes to sleep when it is not.

### Rules

- Only slaves are wiggled. The master PC is never wiggled and follows its own Windows sleep settings.
- The master app decides. Wiggle is on only while both are true:
  - Home Assistant reports the office area as occupied,
  - the master PC is awake and the app is running.
- When the master PC sleeps, shuts down or the app exits, wiggle stops on all slaves, and they go to sleep by their own Windows timers.
- One switch for all slaves, with a per-slave opt-out in the app settings.

### How it works

- The master app connects to Home Assistant over its WebSocket API with a long-lived access token and watches one configurable entity (for example `binary_sensor.office_occupancy`). No MQTT broker is needed and the dongles stay off the home network.
- Every second the master sends a heartbeat to each idle slave. It carries the "wiggle allowed" flag while wiggle is on, and also lets the app notice a replugged dongle and read signal strength.
- A slave wiggles only while heartbeats with that flag keep arriving. If none arrives for 30 s it stops by itself, which covers the master sleeping, crashing or being unplugged without any extra signalling.
- The app also sends an explicit "wiggle off" when Windows announces suspend or shutdown, and when occupancy ends, so the stop is immediate in the normal case.
- The wiggle: every 30 s the slave dongle moves the pointer by a few pixels and back (one unit of the 0–32767 range is less than a pixel and may not count as activity). It is skipped while that slave is the active screen or received real input in the last 30 s.
- If Home Assistant is unreachable, wiggle is off. The app has a manual override (on / off / follow Home Assistant) in the tray menu.

### Limits

- The wiggle keeps a slave awake but cannot wake one that is already asleep. Waking it needs a key press from the master, and USB wake must be enabled for the dongle on that slave.
- The master's own sleep is unchanged: if Windows on the master never sleeps while you are away, the slaves are kept awake as long as the office reads as occupied.
