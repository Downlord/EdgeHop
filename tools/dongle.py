#!/usr/bin/env python3
"""Command-line helper for pairing and testing the dongles without the master app.

Needs pyserial (pip install pyserial).

  dongle.py ports                                list serial ports
  dongle.py -p COM7 id                           show role, MAC and firmware of a dongle
  dongle.py -p COM7 master [--channel 6]         make this dongle the master
  dongle.py -p COM8 pair --master-port COM7 --id 1
                                                 pair the dongle on COM8 as slave 1 (both plugged in)
  dongle.py -p COM7 peers                        list paired slaves and their link state
  dongle.py -p COM7 unpair --id 1                remove slave 1 from the master
  dongle.py -p COM7 demo --id 1                  draw a circle with the pointer on slave 1
  dongle.py -p COM7 type --id 1 "hello world"    type text on slave 1 (US layout)
  dongle.py -p COM7 monitor                      print link and status events
  dongle.py -p COM7 raw "PEER LIST"              send one raw command
  dongle.py -p COM7 factory                      erase the dongle's configuration
"""
import argparse
import math
import secrets
import sys
import time

import serial
from serial.tools import list_ports

SHIFT = 0x02
# US-layout characters -> (modifier, HID usage)
KEYMAP = {" ": (0, 0x2C), "\n": (0, 0x28), "\t": (0, 0x2B)}
for i, c in enumerate("abcdefghijklmnopqrstuvwxyz"):
    KEYMAP[c] = (0, 0x04 + i)
    KEYMAP[c.upper()] = (SHIFT, 0x04 + i)
for i, (c, s) in enumerate(zip("1234567890", "!@#$%^&*()")):
    KEYMAP[c] = (0, 0x1E + i)
    KEYMAP[s] = (SHIFT, 0x1E + i)
for i, (c, s) in enumerate(zip("-=[]\\", "_+{}|")):
    KEYMAP[c] = (0, 0x2D + i)
    KEYMAP[s] = (SHIFT, 0x2D + i)
for i, (c, s) in enumerate(zip(";'`,./", ':"~<>?')):
    KEYMAP[c] = (0, 0x33 + i)
    KEYMAP[s] = (SHIFT, 0x33 + i)


class Dongle:
    def __init__(self, port):
        # RTS must stay off: on an ESP32-C6 dongle, RTS on with DTR off resets the chip.
        self.ser = serial.Serial()
        self.ser.port, self.ser.baudrate, self.ser.timeout = port, 115200, 0.2
        self.ser.dtr, self.ser.rts = True, False
        self.ser.open()
        time.sleep(0.2)
        self.ser.reset_input_buffer()

    def send(self, line):
        self.ser.write((line + "\n").encode())

    def command(self, line, timeout=2.0):
        """Send an admin command; return the lines up to and including OK/ERR."""
        self.send(line)
        out, end = [], time.time() + timeout
        while time.time() < end:
            reply = self.ser.readline().decode(errors="replace").strip()
            if not reply or reply.startswith("!"):
                continue
            out.append(reply)
            if reply.startswith("OK") or reply.startswith("ERR"):
                return out
        raise TimeoutError(f"no answer to {line.split()[0]!r}")

    def ident(self):
        reply = self.command("ID")[-1]
        return dict(kv.split("=", 1) for kv in reply.split()[2:])

    def wait_up(self, slave_id, timeout=10.0):
        end = time.time() + timeout
        while time.time() < end:
            for reply in self.command("PEER LIST"):
                parts = reply.split()
                if parts[:2] == ["PEER", str(slave_id)] and parts[-1] == "UP":
                    return True
            time.sleep(0.3)
        return False


def expect_ok(lines):
    if not lines[-1].startswith("OK"):
        sys.exit("dongle answered: " + lines[-1])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("-p", "--port")
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("ports")
    sub.add_parser("id")
    p = sub.add_parser("master")
    p.add_argument("--channel", type=int, default=6)
    p = sub.add_parser("pair")
    p.add_argument("--master-port", required=True)
    p.add_argument("--id", type=int, required=True)
    sub.add_parser("peers")
    p = sub.add_parser("unpair")
    p.add_argument("--id", type=int, required=True)
    p = sub.add_parser("demo")
    p.add_argument("--id", type=int, required=True)
    p = sub.add_parser("type")
    p.add_argument("--id", type=int, required=True)
    p.add_argument("text")
    sub.add_parser("monitor")
    p = sub.add_parser("raw")
    p.add_argument("line")
    sub.add_parser("factory")
    args = ap.parse_args()

    if args.cmd == "ports":
        for port in list_ports.comports():
            print(f"{port.device:8} {port.vid or 0:04X}:{port.pid or 0:04X}  {port.description}")
        return
    if not args.port:
        sys.exit("--port is required")
    d = Dongle(args.port)

    if args.cmd == "id":
        print(d.ident())
    elif args.cmd == "master":
        expect_ok(d.command(f"ROLE MASTER {args.channel}"))
        d.command("REBOOT")
        print("Master role set. The dongle is restarting.")
    elif args.cmd == "pair":
        master = Dongle(args.master_port)
        mi, si = master.ident(), d.ident()
        if mi["role"] != "master":
            sys.exit(f"{args.master_port} is not a master dongle (run 'master' on it first)")
        key = secrets.token_hex(16)
        expect_ok(master.command(f"PEER ADD {args.id} {si['mac']} {key}"))
        expect_ok(d.command(f"PROV SLAVE {mi['mac']} {key} {mi['channel']} {args.id}"))
        d.command("REBOOT")
        print(f"Paired {si['mac']} as slave {args.id}. It restarts as a keyboard/mouse; move it to the slave PC.")
    elif args.cmd == "peers":
        print("\n".join(d.command("PEER LIST")[:-1]) or "no slaves paired")
    elif args.cmd == "unpair":
        expect_ok(d.command(f"PEER DEL {args.id}"))
    elif args.cmd == "raw":
        print("\n".join(d.command(args.line)))
    elif args.cmd == "factory":
        expect_ok(d.command("FACTORY"))
        print("Configuration erased. The dongle is restarting.")
    elif args.cmd == "monitor":
        while True:
            line = d.ser.readline().decode(errors="replace").strip()
            if line:
                print(line)
    elif args.cmd == "demo":
        if not d.wait_up(args.id):
            sys.exit(f"slave {args.id} is not reachable")
        start = time.time()
        while time.time() - start < 6:
            t = time.time() - start
            x = int(16384 + 6000 * math.cos(t * 2))
            y = int(16384 + 6000 * math.sin(t * 2))
            d.send(f"M {args.id} {x} {y} 0")
            if int(t * 100) % 10 == 0:
                d.send(f"H {args.id} 1")
            time.sleep(0.008)
        d.send(f"R {args.id}")
    elif args.cmd == "type":
        if not d.wait_up(args.id):
            sys.exit(f"slave {args.id} is not reachable")
        skipped = 0
        for ch in args.text:
            if ch not in KEYMAP:
                skipped += 1
                continue
            mod, usage = KEYMAP[ch]
            d.send(f"K {args.id} {mod:02X} {usage:02X}")
            time.sleep(0.012)
            d.send(f"K {args.id} 00")
            time.sleep(0.012)
        d.send(f"R {args.id}")
        if skipped:
            print(f"{skipped} character(s) not in the US layout were skipped")


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
    except (serial.SerialException, TimeoutError) as e:
        sys.exit(str(e))
