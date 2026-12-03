"""Draw the stylized isometric site images of the ESP32-S3 SuperMini and its printed case.

    python tools/site_art.py      -> docs/img/supermini.svg, docs/img/case.svg

Dimensions follow enclosure/esp32-s3-supermini/esp32s3_supermini_case.scad (board origin at the
lower left corner seen from above, USB-C towards +Y). Everything is drawn as axis aligned boxes in
an isometric projection, painted back to front.
"""
import math
import pathlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "docs" / "img"
K = 11.0                                   # pixels per millimetre
C, S = math.cos(math.radians(30)) * K, 0.5 * K

# ---- dimensions from the OpenSCAD model -------------------------------------------------------
PCB_W, PCB_L, PCB_T = 18.0, 22.52, 1.0
USB_W, USB_H, USB_X = 9.0, 3.2, 8.9
BTN_BOOT, BTN_RESET = (3.9, 14.1), (13.0, 14.1)
LED_PWR, LED_RGB = (8.4, 14.1), (14.4, 4.8)
CLR, WALL, FLOOR, UNDER, ABOVE, LID_T, LIP_H, LIP_CLR = 0.25, 1.2, 1.0, 1.0, 3.5, 1.2, 1.2, 0.12
WIRE_W = 12.0
IW, IL = PCB_W + 2 * CLR, PCB_L + 2 * CLR
OW, OL = IW + 2 * WALL, IL + 2 * WALL
PCB_Z = FLOOR + UNDER
TOP_Z = PCB_Z + PCB_T
BASE_H = TOP_Z + ABOVE


def P(p):
    """Board coordinate -> case coordinate."""
    return (p[0] + WALL + CLR, p[1] + WALL + CLR)


def proj(x, y, z):
    return ((x - y) * C, (x + y) * S - z * K)


def poly(points, fill, stroke=None, extra=""):
    pts = " ".join(f"{px:.1f},{py:.1f}" for px, py in (proj(*p) for p in points))
    st = f' stroke="{stroke}" stroke-width="0.6" stroke-linejoin="round"' if stroke else f' stroke="{fill}" stroke-width="0.4" stroke-linejoin="round"'
    return f'<polygon points="{pts}" fill="{fill}"{st}{extra}/>'


class Scene:
    def __init__(self):
        self.items = []   # (sort key, svg)

    def box(self, x0, y0, z0, x1, y1, z1, top, fy, fx, stroke=None, key=None):
        k = key if key is not None else ((x0 + x1) / 2 + (y0 + y1) / 2, z0)
        svg = "".join([
            poly([(x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)], fy, stroke),   # face towards +y
            poly([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], fx, stroke),   # face towards +x
            poly([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], top, stroke),  # top
        ])
        self.items.append((k, svg))

    def flat(self, pts, fill, key, stroke=None, extra=""):
        self.items.append((key, poly(pts, fill, stroke, extra)))

    def raw(self, svg, key):
        self.items.append((key, svg))

    def render(self, title, pad=14):
        xs, ys = [], []
        for _, s in self.items:
            for pair in s.split('points="')[1:]:
                for p in pair.split('"')[0].split():
                    a, b = p.split(",")
                    xs.append(float(a)); ys.append(float(b))
        x0, y0 = min(xs) - pad, min(ys) - pad
        w, h = max(xs) - min(xs) + 2 * pad, max(ys) - min(ys) + 2 * pad
        body = "\n".join(s for _, s in sorted(self.items, key=lambda i: i[0]))
        return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{x0:.0f} {y0:.0f} {w:.0f} {h:.0f}" '
                f'role="img"><title>{title}</title>\n{body}\n</svg>\n')


# ---- colours ------------------------------------------------------------------------------------
PCB = ("#3A64B8", "#2A4C93", "#213D78")
PAD = "#D9B15A"
METAL = ("#E1E5EA", "#AEB6C0", "#8D96A2")
CHIP = ("#2A2D33", "#1D1F24", "#16181C")
BTN = ("#F0F0EE", "#CFCFCB", "#B6B6B1")
CAP = ("#2C2C2C", "#1E1E1E", "#151515")
SMD = ("#C9A77A", "#A88A60", "#8F744F")
CASE = ("#ECECE8", "#C9C9C4", "#ADADA8")
CASE_IN = "#D6D6D1"
EDGE = "rgba(0,0,0,0.28)"


def board():
    s = Scene()
    s.box(0, 0, 0, PCB_W, PCB_L, PCB_T, *PCB, stroke=EDGE, key=(-1, 0))
    # castellated pads along both long edges, drawn on the top face and the visible +x edge
    for i in range(8):
        y = 2.4 + i * 2.54
        for x0, x1 in ((0.0, 1.3), (PCB_W - 1.3, PCB_W)):
            s.flat([(x0, y - 0.7, PCB_T), (x1, y - 0.7, PCB_T), (x1, y + 0.7, PCB_T), (x0, y + 0.7, PCB_T)], PAD, key=(0, 0))
        s.flat([(PCB_W, y - 0.55, 0), (PCB_W, y + 0.55, 0), (PCB_W, y + 0.55, PCB_T), (PCB_W, y - 0.55, PCB_T)], PAD, key=(0, 0))
    # ESP32-S3 chip with a pin-1 dot
    s.box(4.6, 4.6, PCB_T, 11.6, 11.6, PCB_T + 0.9, *CHIP, stroke="rgba(0,0,0,0.4)")
    cx, cy = proj(5.6, 5.6, PCB_T + 0.9)
    s.raw(f'<ellipse cx="{cx:.1f}" cy="{cy:.1f}" rx="3.2" ry="1.9" fill="#55595F"/>', key=(16.3, 2))
    # ceramic antenna at the cable end
    s.box(3.6, 0.7, PCB_T, 7.4, 2.3, PCB_T + 1.1, "#F1EBDD", "#D8CFBA", "#C2B89F", stroke="rgba(0,0,0,0.3)")
    # passives and regulator
    for (x, y) in ((13.2, 8.8), (13.2, 10.3), (2.0, 8.6), (2.0, 10.1), (10.4, 12.9), (12.9, 2.2)):
        s.box(x - 0.5, y - 0.3, PCB_T, x + 0.5, y + 0.3, PCB_T + 0.5, *SMD)
    s.box(13.6, 11.0, PCB_T, 16.4, 12.5, PCB_T + 1.0, *CHIP, stroke="rgba(0,0,0,0.4)")
    # BOOT and RESET buttons
    for (bx, by) in (BTN_BOOT, BTN_RESET):
        s.box(bx - 1.6, by - 1.25, PCB_T, bx + 1.6, by + 1.25, PCB_T + 1.2, *BTN, stroke="rgba(0,0,0,0.3)")
        s.box(bx - 0.7, by - 0.55, PCB_T + 1.2, bx + 0.7, by + 0.55, PCB_T + 1.6, *CAP)
    # power LED and RGB LED
    x, y = LED_PWR
    s.box(x - 0.8, y - 0.4, PCB_T, x + 0.8, y + 0.4, PCB_T + 0.5, "#FF6B6B", "#D94848", "#B83A3A")
    x, y = LED_RGB
    s.box(x - 1.0, y - 1.0, PCB_T, x + 1.0, y + 1.0, PCB_T + 0.9, "#F7F7F5", "#DADAD6", "#C4C4BF", stroke="rgba(0,0,0,0.3)")
    s.flat([(x - 0.5, y - 0.5, PCB_T + 0.9), (x + 0.5, y - 0.5, PCB_T + 0.9), (x + 0.5, y + 0.5, PCB_T + 0.9), (x - 0.5, y + 0.5, PCB_T + 0.9)],
           "#8FB0F0", key=(x + y + 0.1, PCB_T + 1))
    # USB-C receptacle, sticking out 1 mm over the edge, with its opening
    ux0, ux1 = USB_X - USB_W / 2, USB_X + USB_W / 2
    uy0, uy1 = PCB_L - 6.4, PCB_L + 1.0
    s.box(ux0, uy0, PCB_T, ux1, uy1, PCB_T + USB_H, *METAL, stroke="rgba(0,0,0,0.3)", key=(100, 0))
    s.flat([(ux0 + 0.9, uy1, PCB_T + 0.8), (ux1 - 0.9, uy1, PCB_T + 0.8), (ux1 - 0.9, uy1, PCB_T + USB_H - 0.8), (ux0 + 0.9, uy1, PCB_T + USB_H - 0.8)],
           "#30343A", key=(101, 0))
    s.flat([(ux0 + 2.2, uy1, PCB_T + 1.45), (ux1 - 2.2, uy1, PCB_T + 1.45), (ux1 - 2.2, uy1, PCB_T + 1.75), (ux0 + 2.2, uy1, PCB_T + 1.75)],
           "#9AA2AD", key=(102, 0))
    return s.render("ESP32-S3 SuperMini board")


def case():
    s = Scene()
    W, L, H = OW, OL, BASE_H
    usb_c = P((USB_X, 0))[0]
    ux0, ux1 = usb_c - (USB_W + 0.6) / 2, usb_c + (USB_W + 0.6) / 2
    wx0, wx1 = OW / 2 - WIRE_W / 2, OW / 2 + WIRE_W / 2
    top, fy, fx = CASE
    # base: floor, side walls, end walls split around the USB-C and cable slots
    s.box(0, 0, 0, W, L, FLOOR, CASE_IN, fy, fx, key=(0, 0))
    s.box(0, 0, FLOOR, wx0, WALL, H, top, fy, fx)
    s.box(wx1, 0, FLOOR, W, WALL, H, top, fy, fx)
    s.box(wx0, 0, FLOOR, wx1, WALL, TOP_Z, top, fy, fx)
    s.box(0, WALL, FLOOR, WALL, L - WALL, H, top, fy, fx)
    s.box(W - WALL, WALL, FLOOR, W, L - WALL, H, top, fy, fx)
    s.box(0, L - WALL, FLOOR, ux0, L, H, top, fy, fx)
    s.box(ux1, L - WALL, FLOOR, W, L, H, top, fy, fx)
    s.box(ux0, L - WALL, FLOOR, ux1, L, TOP_Z - 0.3, top, fy, fx)
    # board support ledges at both ends
    for y in (WALL, L - WALL - 1.0):
        s.box(WALL, y, FLOOR, W - WALL, y + 1.0, PCB_Z, CASE_IN, fy, fx, key=(y + W / 2 - 0.1, 0.5))

    # lid, exploded upwards, with its lip below
    z = H + 20.0
    lip = (WALL + LIP_CLR, WALL + LIP_CLR, W - WALL - LIP_CLR, L - WALL - LIP_CLR)
    s.box(lip[0], lip[1], z - LIP_H, lip[2], lip[3], z, top, fy, fx, key=(200, 0))
    s.box(0, 0, z, W, L, z + LID_T, top, fy, fx, key=(201, 0))
    zt = z + LID_T

    def rect(x0, y0, x1, y1, fill, k):
        s.flat([(x0, y0, zt), (x1, y0, zt), (x1, y1, zt), (x0, y1, zt)], fill, key=(202, k))

    # flexible button tongues: a U-shaped slot around each tongue
    tw, gap, back, front = 3.8, 0.6, 5.5, 1.9
    for i, b in enumerate((BTN_BOOT, BTN_RESET)):
        cx, cy = P(b)
        rect(cx - tw / 2 - gap, cy - back, cx + tw / 2 + gap, cy + front + gap, "#5C5C58", i * 2)
        rect(cx - tw / 2, cy - back, cx + tw / 2, cy + front, top, i * 2 + 1)
        dx, dy = proj(cx, cy, zt)
        s.raw(f'<ellipse cx="{dx:.1f}" cy="{dy:.1f}" rx="7" ry="4" fill="none" stroke="{fx}" stroke-width="1"/>', key=(202, i * 2 + 1.5))
    # LED windows, lit from below
    cx, cy = P(LED_PWR)
    rect(cx - 1.3, cy - 1.3, cx + 1.3, cy + 1.3, "#E5484D", 10)
    cx, cy = P(LED_RGB)
    rect(cx - 1.7, cy - 1.7, cx + 1.7, cy + 1.7, "#6F9BEA", 11)

    # assembly guides from the lid corners down to the base
    for (gx, gy) in ((W, 0), (W, L), (0, L)):
        a, b = proj(gx, gy, H + 0.6), proj(gx, gy, z - 0.6)
        s.raw(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="#8F8F8A" stroke-width="1" stroke-dasharray="3 4"/>',
              key=(150, 0))
    return s.render("Printed EdgeHop case, base and lid")


def shade(hex_color, f):
    r, g, b = (int(hex_color[i:i + 2], 16) for i in (1, 3, 5))
    return "#%02X%02X%02X" % tuple(max(0, min(255, round(v * f))) for v in (r, g, b))


def rounded_section(w, h, r, n=6):
    """Points of a rounded rectangle centred on 0 in the (y, z) plane, counter clockwise."""
    pts = []
    for cy, cz, a0 in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180), (w / 2 - r, -h / 2 + r, 270)):
        for i in range(n + 1):
            a = math.radians(a0 + 90 * i / n)
            pts.append((cy + r * math.cos(a), cz + r * math.sin(a)))
    return pts


def extrude_x(s, x0, x1, yc, zc, w, h, r, color, key, cap=None):
    """A rounded bar along x: visible side strips, then the +x end cap on top."""
    sec = rounded_section(w, h, r)
    for i in range(len(sec)):
        (ya, za), (yb, zb) = sec[i], sec[(i + 1) % len(sec)]
        ny, nz = (zb - za), -(yb - ya)            # outward normal of this strip (counter clockwise order)
        ln = math.hypot(ny, nz) or 1
        ny, nz = ny / ln, nz / ln
        if ny + nz <= 0.02:                        # faces away from the viewer
            continue
        wy, wz = max(ny, 0), max(nz, 0)
        f = (wz * 1.0 + wy * 0.78) / (wz + wy)
        s.flat([(x0, yc + ya, zc + za), (x1, yc + ya, zc + za), (x1, yc + yb, zc + zb), (x0, yc + yb, zc + zb)],
               shade(color, f), key=(key, 0, nz))
    s.flat([(x1, yc + y, zc + z) for y, z in sec], cap or shade(color, 0.66), key=(key, 1, 0))


def adapter():
    s = Scene()
    BODY, METAL_C = "#5B606B", "#D9DEE4"
    pl_w, pl_h, pl_l = 8.25, 2.4, 6.65             # USB-C plug shell
    bw, bh, bl = 11.0, 5.2, 12.0                   # adapter body
    extrude_x(s, -pl_l, 0.5, 0, 0, pl_w, pl_h, 1.15, METAL_C, key=0)
    extrude_x(s, 0, bl, 0, 0, bw, bh, 2.2, BODY, key=1)
    extrude_x(s, bl - 0.5, bl + pl_l, 0, 0, pl_w, pl_h, 1.15, METAL_C, key=2)
    # opening of the near plug with its contact row
    xe = bl + pl_l
    s.flat([(xe, y, z) for y, z in rounded_section(pl_w - 1.0, pl_h - 0.9, 0.7)], "#2B2E34", key=(3, 0, 0))
    for i in range(12):
        y = -2.9 + i * 0.53
        s.flat([(xe, y - 0.12, -0.12), (xe, y + 0.12, -0.12), (xe, y + 0.12, 0.12), (xe, y - 0.12, 0.12)], "#D9B15A", key=(3, 1, i))
    return s.render("USB-C male to male adapter", pad=24)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "supermini.svg").write_text(board(), encoding="utf-8", newline="\n")
    (OUT / "case.svg").write_text(case(), encoding="utf-8", newline="\n")
    (OUT / "usbc-adapter.svg").write_text(adapter(), encoding="utf-8", newline="\n")
    print(f"wrote {OUT / 'supermini.svg'} and {OUT / 'case.svg'}  (case {OW:.1f} x {OL:.1f} x {BASE_H + LID_T:.1f} mm)")


if __name__ == "__main__":
    main()
