// Minimales Gehäuse für ESP32-S3 SuperMini (18 x 22.52 mm)
// Unterschale + Deckel mit zwei Flex-Tastern (BOOT/RESET) und LED-Fenstern.
// Koordinaten: Platinen-Ursprung = linke untere Ecke (Draufsicht), USB-C zeigt nach +Y.
// part = "base" | "lid" | "both"
part = "both";

$fn = 40;

// ---------- Platine ----------
pcb_w   = 18.0;
pcb_l   = 22.52;
pcb_t   = 1.0;     // Platinendicke (bei 1.2 mm Platine anpassen)
usb_h   = 3.2;     // Höhe USB-C-Buchse über Platine
usb_w   = 9.0;     // Breite USB-C-Buchse
usb_x   = 8.9;     // Mitte USB-C (von links)

btn_h   = 1.6;     // Höhe Taster über Platine
btn_boot  = [3.9, 14.1];   // BOOT  (x, y)
btn_reset = [13.0, 14.1];  // RESET (x, y)
led_pwr   = [8.4, 14.1];   // Power-/Status-LED zwischen den Tastern
led_rgb   = [14.4, 4.8];   // WS2812 RGB-LED (GPIO48)

// ---------- Gehäuse ----------
clr     = 0.25;    // Spiel Platine <-> Wand
wall    = 1.2;
floor_t = 1.0;
under   = 1.0;     // Luft unter Platine (Lötstellen)
above   = 3.5;     // Luft über Platine (USB-C + Reserve)
lid_t   = 1.2;
lip_h   = 1.2;
lip_t   = 0.8;
lip_clr = 0.12;    // Spiel Deckel-Lippe

wire_slot   = true;   // Kabelschlitz an der Stirnseite gegenüber USB
wire_slot_w = 12;
wire_slot_h = 2.0;

// abgeleitet
iw = pcb_w + 2*clr;
il = pcb_l + 2*clr;
ow = iw + 2*wall;
ol = il + 2*wall;
pcb_z  = floor_t + under;          // Unterkante Platine
top_z  = pcb_z + pcb_t;            // Oberseite Platine
base_h = top_z + above;            // Höhe Unterschale

// Platinenkoordinate -> Gehäusekoordinate (Ursprung Außenecke)
function P(p) = [p[0] + wall + clr, p[1] + wall + clr];

module base() {
  difference() {
    cube([ow, ol, base_h]);
    // Innenraum
    translate([wall, wall, floor_t]) cube([iw, il, base_h]);
    // USB-C-Schlitz (oben offen, Platine wird eingelegt)
    translate([P([usb_x,0])[0] - (usb_w+0.6)/2, ol - wall - 1, top_z - 0.3])
      cube([usb_w + 0.6, wall + 2, base_h]);
    // Kabelschlitz
    if (wire_slot)
      translate([ow/2 - wire_slot_w/2, -1, top_z])
        cube([wire_slot_w, wall + 2, base_h]);
  }
  // Auflageleisten an den Stirnseiten
  for (y = [wall, ol - wall - 1.0])
    translate([wall, y, 0]) cube([iw, 1.0, pcb_z]);
}

module flex_button(p) {
  tw = 3.8;          // Zungenbreite
  gap = 0.6;         // Schlitzbreite
  back = 5.5;        // Zungenlänge hinter dem Taster (Richtung Anker)
  front = 1.9;       // Überstand vor dem Taster (freies Ende)
  c = P(p);
  // U-Schlitz
  difference() {
    translate([c[0]-tw/2-gap, c[1]-back, -1]) cube([tw+2*gap, back+front+gap, lid_t+2]);
    translate([c[0]-tw/2, c[1]-back-1, -2]) cube([tw, back+front+1, lid_t+4]);
  }
}

// Deckel wird mit der Außenseite nach unten gedruckt (z=0 = Außenseite).
// Gespiegelt, damit er nach dem Umdrehen um die Längsachse passt.
module lid() { translate([ow,0,0]) mirror([1,0,0]) lid_body(); }

module lid_body() {
  tw = 3.8; back = 5.5; front = 1.9;
  nub_len = (above - btn_h - 0.3) + 0.4;   // 0.4 = Ausdünnung der Zunge
  difference() {
    union() {
      cube([ow, ol, lid_t]);
      // Lippe
      difference() {
        translate([wall+lip_clr, wall+lip_clr, 0])
          cube([iw-2*lip_clr, il-2*lip_clr, lid_t+lip_h]);
        translate([wall+lip_clr+lip_t, wall+lip_clr+lip_t, 0])
          cube([iw-2*lip_clr-2*lip_t, il-2*lip_clr-2*lip_t, lid_t+lip_h+1]);
        // Aussparung über USB-Buchse
        translate([P([usb_x,0])[0]-(usb_w+1.5)/2, ol-wall-3, lid_t-0.01])
          cube([usb_w+1.5, 4, lip_h+1]);
        // Aussparung am Kabelschlitz
        if (wire_slot)
          translate([ow/2-wire_slot_w/2, 0, lid_t-0.01]) cube([wire_slot_w, wall+2, lip_h+1]);
      }
      // Niederhalter (drücken die Platine am kabelseitigen Ende)
      for (x = [4.0, 14.0])
        translate([P([x, 0.9])[0], P([x, 0.9])[1], 0])
          cylinder(d = 1.6, h = lid_t + above - 0.1);
    }
    // Flex-Taster ausschneiden
    flex_button(btn_boot);
    flex_button(btn_reset);
    // Zungen von innen auf 0.8 mm ausdünnen
    for (b = [btn_boot, btn_reset])
      translate([P(b)[0]-tw/2-0.01, P(b)[1]-back-0.6, lid_t-0.4])
        cube([tw+0.02, back+front+0.6, 1]);
    // LED-Fenster
    translate([P(led_pwr)[0]-1.3, P(led_pwr)[1]-1.3, -1]) cube([2.6, 2.6, lid_t+2]);
    translate([P(led_rgb)[0]-1.7, P(led_rgb)[1]-1.7, -1]) cube([3.4, 3.4, lid_t+2]);
  }
  // Druckstößel unter den Zungen
  for (b = [btn_boot, btn_reset])
    translate([P(b)[0], P(b)[1], lid_t-0.4]) cylinder(d = 2.4, h = nub_len);
}

if (part == "base") base();
else if (part == "lid") lid();
else { base(); translate([ow + 5, 0, 0]) lid(); }
