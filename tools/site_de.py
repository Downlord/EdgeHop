"""Build the German site page docs/de/index.html from the English docs/index.html.

Run after every change to docs/index.html:   python tools/site_de.py

Each English string below must still exist in the English page; if one is missing (because the
English text was edited), the script stops and names it, so the German page never silently keeps
stale or untranslated text. Longer strings are replaced first, so a short string never clobbers
part of a longer one.
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent / "docs"
BASE = "https://downlord.github.io/edgehop-site/"
GH = "https://github.com/Downlord/EdgeHop"

# Paths, URLs and the language switch: exact replacements that must each match once or more.
STRUCTURE = [
    ('<html lang="en">', '<html lang="de">'),
    ('href="fonts/', 'href="../fonts/'),
    ('url("fonts/', 'url("../fonts/'),
    ('href="favicon.', 'href="../favicon.'),
    ('src="img/', 'src="../img/'),
    ('https://www.aliexpress.com/', 'https://de.aliexpress.com/'),
    (f'<link rel="canonical" href="{BASE}">', f'<link rel="canonical" href="{BASE}de/">'),
    (f'<meta property="og:url" content="{BASE}">', f'<meta property="og:url" content="{BASE}de/">'),
    (f'{BASE}og.png', f'{BASE}og-de.png'),
    ('var page = document.documentElement.lang, alt = "de/"', 'var page = document.documentElement.lang, alt = "../"'),
    ('<a href="./" hreflang="en" lang="en" data-lang="en" aria-current="true">EN</a><a href="de/" hreflang="de" lang="de" data-lang="de">DE</a>',
     '<a href="../" hreflang="en" lang="en" data-lang="en">EN</a><a href="./" hreflang="de" lang="de" data-lang="de" aria-current="true">DE</a>'),
]

TEXT = [
    # Head
    ("EdgeHop: one keyboard and mouse for several PCs", "EdgeHop: eine Tastatur und Maus für mehrere PCs"),
    ("EdgeHop shares one keyboard and mouse between PCs using small ESP32 USB dongles. The other PCs need no software, no drivers and no admin rights: they only see a USB keyboard and mouse.",
     "EdgeHop teilt eine Tastatur und Maus zwischen mehreren PCs, über kleine ESP32-USB-Dongles. Die anderen PCs brauchen keine Software, keine Treiber und keine Adminrechte: Sie sehen nur eine USB-Tastatur und -Maus."),
    ("Push the pointer past the edge of your screen and it carries on at the PC next to it. Nothing to install on the other PCs.",
     "Schieb den Mauszeiger über den Bildschirmrand hinaus, und er läuft auf dem PC daneben weiter. Auf den anderen PCs musst du nichts installieren."),

    # Navigation
    (">Skip to content<", ">Zum Inhalt springen<"),
    ('<nav class="nav" aria-label="Main">', '<nav class="nav" aria-label="Hauptnavigation">'),
    ('aria-label="Language"', 'aria-label="Sprache"'),
    (">How it works<", ">So funktioniert’s<"),
    (">Features<", ">Funktionen<"),
    (">Hotkeys<", ">Tastenkürzel<"),
    (">What you need<", ">Das brauchst du<"),
    ("Source code on GitHub", "Quellcode auf GitHub"),
    ('"Open menu"', '"Menü öffnen"'),
    ('"Close menu"', '"Menü schließen"'),

    # Hero
    ("Early prototype, hardware tests under way", "Früher Prototyp, Hardwaretests laufen"),
    ('One keyboard and mouse<br class="br-lg"> for several PCs', 'Eine Tastatur und Maus<br class="br-lg"> für mehrere PCs'),
    ("Push the pointer past the edge of your screen and it carries on at the PC next to it. That PC only sees a USB keyboard and mouse, so there is nothing to install on it.",
     "Schieb den Mauszeiger über den Rand deines Bildschirms hinaus, und er läuft auf dem PC daneben weiter. Dieser PC sieht nur eine USB‑Tastatur und ‑Maus, deshalb musst du dort nichts installieren."),
    ("See what you need", "Teile und Einrichtung ansehen"),
    ('aria-label="Key facts"', 'aria-label="Eckdaten"'),
    (">0.5 s<", ">0,5 s<"),
    ("drivers on the other PCs", "Treiber auf den anderen PCs"),
    ("other PCs per main PC", "weitere PCs pro Haupt‑PC"),
    ("to release every key if the link drops", "bis alle Tasten losgelassen sind, wenn die Verbindung abreißt"),
    ("The pointer moves right across the main PC's screen, leaves it at the edge and appears on the other PC's screen. A dongle on each PC links them by radio.",
     "Der Mauszeiger wandert über den Bildschirm des Haupt-PCs nach rechts, verlässt ihn am Rand und erscheint auf dem Bildschirm des anderen PCs. Je ein Dongle pro PC verbindet sie per Funk."),
    (">Main PC<", ">Haupt‑PC<"),
    (">EdgeHop app<", ">EdgeHop‑App<"),
    (">Other PC<", ">Anderer PC<"),
    (">sees a keyboard and mouse<", ">sieht Tastatur und Maus<"),
    (">sees keyboard and mouse<", ">sieht Tastatur und Maus<"),
    (">encrypted radio<", ">verschlüsselter Funk<"),

    # How it works
    ("Your input, carried by radio to a dongle that acts as a keyboard", "Deine Eingaben, per Funk zu einem Dongle, der sich als Tastatur ausgibt"),
    ("The app watches the edge", "Die App beobachtet den Rand"),
    ("A small app on your main PC follows the keyboard and mouse. When the pointer leaves the screen towards another PC, it takes over your input.",
     "Eine kleine App auf deinem Haupt‑PC verfolgt Tastatur und Maus. Verlässt der Mauszeiger den Bildschirm in Richtung eines anderen PCs, übernimmt sie deine Eingaben."),
    ("Dongles pass it on", "Dongles reichen sie weiter"),
    ("It sends the input to the dongle on your main PC, which passes it by radio to the dongle in the other PC. They talk directly and never join your WiFi.",
     "Sie schickt die Eingaben an den Dongle an deinem Haupt‑PC, der sie per Funk an den Dongle im anderen PC weitergibt. Die Dongles sprechen direkt miteinander und gehen nie in dein WLAN."),
    ("The other PC sees a keyboard", "Der andere PC sieht eine Tastatur"),
    ("That dongle shows up as a standard USB keyboard and mouse. Windows uses its own built in driver, so there is nothing to install.",
     "Dieser Dongle meldet sich als ganz normale USB‑Tastatur und ‑Maus. Windows nutzt dafür seinen eingebauten Treiber, du musst also nichts installieren."),
    ("Keyboard and mouse go into the main PC. The EdgeHop app sends input over USB to a dongle, which sends it over an encrypted radio link to a dongle in each other PC. Each of those acts as a USB keyboard and mouse.",
     "Tastatur und Maus hängen am Haupt-PC. Die EdgeHop-App schickt die Eingaben per USB an einen Dongle, der sie über eine verschlüsselte Funkverbindung an einen Dongle in jedem anderen PC sendet. Jeder davon arbeitet als USB-Tastatur und -Maus."),
    (">Your main PC<", ">Dein Haupt‑PC<"),
    (">EdgeHop app (Windows)<", ">EdgeHop‑App (Windows)<"),

    # Benefits
    ("Why it is different", "Was anders ist"),
    ("Built for the PCs you are not allowed to touch", "Gemacht für die PCs, an denen du nichts ändern darfst"),
    ("Software KVM tools need an app on every machine. EdgeHop needs one only on yours.",
     "Software‑KVM‑Tools brauchen auf jedem Rechner eine App. EdgeHop braucht nur eine, auf deinem."),
    ("Works on locked down PCs", "Läuft auf abgeschotteten PCs"),
    ("Each other PC gets a dongle that acts as a standard USB keyboard and mouse. No drivers, no admin rights and no IT ticket, so it works on a work laptop or a lab machine just the same.",
     "Jeder andere PC bekommt einen Dongle, der sich als ganz normale USB‑Tastatur und ‑Maus ausgibt. Keine Treiber, keine Adminrechte, kein IT‑Ticket: Das klappt mit dem Firmenlaptop genauso wie mit dem Laborrechner."),
    ("software installed on the other PCs", "Software auf den anderen PCs installiert"),
    ("Lands where you crossed", "Landet genau dort, wo du rübergehst"),
    ("The pointer is sent as an absolute position, so it arrives at the right height whatever the other PC's mouse settings are. Place the screens by dragging them in the layout editor.",
     "Der Mauszeiger wird als absolute Position übertragen und kommt deshalb auf der richtigen Höhe an, egal wie die Maus am anderen PC eingestellt ist. Die Bildschirme ordnest du per Drag and Drop im Layout‑Editor an."),
    ("Stays off your network", "Bleibt aus deinem Netzwerk raus"),
    ("Dongles are paired over USB and only talk to their partner. The link is encrypted and every packet is authenticated.",
     "Die Dongles werden per USB gekoppelt und sprechen nur mit ihrem Partner. Die Verbindung ist verschlüsselt, jedes Paket wird authentifiziert."),
    ("No stuck keys when the link drops", "Keine hängenden Tasten, wenn die Verbindung abreißt"),
    ("Walk out of range or unplug the main PC's dongle mid keystroke: the other PC's dongle notices the silence and lets go of every key and button by itself.",
     "Geh außer Reichweite oder zieh mitten im Tippen den Dongle am Haupt‑PC ab: Der Dongle am anderen PC bemerkt die Funkstille und lässt von selbst alle Tasten und Maustasten los."),
    ("until every key and button is released", "bis alle Tasten und Maustasten losgelassen sind"),

    # Tagline
    ('aria-label="In short"', 'aria-label="Kurz gesagt"'),
    ("Your other PCs never know EdgeHop is there. To them it is just a keyboard and a mouse.",
     "Deine anderen PCs merken nie, dass EdgeHop da ist. Für sie ist es einfach eine Tastatur und eine Maus."),

    # More features and hotkeys
    (">And also<", ">Außerdem<"),
    ("The small things a desk full of PCs needs", "Die Kleinigkeiten, die ein Schreibtisch voller PCs braucht"),
    ("Type your clipboard", "Zwischenablage abtippen lassen"),
    ("Send clipboard text to the other PC as keystrokes. German and US keyboard layouts are supported.",
     "Schick Text aus der Zwischenablage als Tastenanschläge an den anderen PC. Deutsches und US‑Tastaturlayout werden unterstützt."),
    ("Media keys and extra mouse buttons", "Medientasten und Zusatztasten der Maus"),
    ("Volume, play and pause, back and forward buttons and horizontal scrolling are passed along.",
     "Lautstärke, Play und Pause, die Vor‑ und Zurück‑Tasten der Maus und horizontales Scrollen werden weitergegeben."),
    ("Keep the others awake", "Die anderen PCs wach halten"),
    ("The other PCs stay awake and unlocked as long as you are working on your main PC, or only while Home Assistant presence detection says you are in the room. Their dongles give the pointer a tiny nudge after 30 seconds without input, and stop once your main PC sleeps or you leave the room.",
     "Die anderen PCs bleiben wach und entsperrt, solange du an deinem Haupt‑PC arbeitest, oder nur, solange die Anwesenheitserkennung von Home Assistant dich im Raum sieht. Ihre Dongles schubsen den Mauszeiger nach 30 Sekunden ohne Eingabe ein winziges Stück an und hören auf, sobald dein Haupt‑PC schläft oder du den Raum verlässt."),
    ("Lock the pointer in place", "Mauszeiger festhalten"),
    ("Press Scroll Lock to keep the pointer on the current screen while you work near an edge.",
     "Mit der Rollen‑Taste bleibt der Mauszeiger auf dem aktuellen Bildschirm, wenn du nah am Rand arbeitest."),
    ('aria-label="Default hotkeys"', 'aria-label="Standard‑Tastenkürzel"'),
    ("Jump to screen n (1 is the main PC)", "Zu Bildschirm n springen (1 ist der Haupt‑PC)"),
    ("Back to the main PC", "Zurück zum Haupt‑PC"),
    ("Keep the pointer on this screen", "Mauszeiger auf diesem Bildschirm halten"),
    ("Type clipboard text on the other PC", "Zwischenablage auf dem anderen PC abtippen"),
    ("Send Ctrl+Alt+Del to the other PC", "Strg+Alt+Entf an den anderen PC senden"),
    ("<kbd>Ctrl</kbd>", "<kbd>Strg</kbd>"),
    ("<kbd>Home</kbd>", "<kbd>Pos1</kbd>"),
    ("<kbd>End</kbd>", "<kbd>Ende</kbd>"),
    ("<kbd>Scroll Lock</kbd>", "<kbd>Rollen</kbd>"),

    # Hardware
    ("A thumb sized dongle in a printed case", "Ein daumengroßer Dongle im gedruckten Gehäuse"),
    ("Each dongle is an ESP32‑S3 SuperMini with a native USB‑C port. The case prints in two parts, and with the lid on you can still press both buttons and see both LEDs.",
     "Jeder Dongle ist ein ESP32‑S3 SuperMini mit nativem USB‑C‑Anschluss. Das Gehäuse wird in zwei Teilen gedruckt, und auch mit Deckel kannst du beide Taster drücken und beide LEDs sehen."),
    ("Stylized drawing of the ESP32‑S3 SuperMini: a small blue circuit board with a USB‑C port at one end, the ESP32‑S3 chip, BOOT and RESET buttons, a power LED and an RGB LED.",
     "Stilisierte Zeichnung des ESP32‑S3 SuperMini: eine kleine blaue Platine mit USB‑C‑Anschluss an einem Ende, dem ESP32‑S3‑Chip, BOOT‑ und RESET‑Taster, einer Power‑LED und einer RGB‑LED."),
    ("18 × 22.5 mm board with native USB, BOOT and RESET buttons and an RGB status LED.",
     "18 × 22,5 mm große Platine mit nativem USB, BOOT‑ und RESET‑Taster und einer RGB‑Status‑LED."),
    (">Buy on AliExpress</a></span>", ">Bei AliExpress kaufen</a></span>"),
    ("Exploded drawing of the printed case: the lid floats above the base. The lid has two flexible tabs for the buttons and windows for both LEDs, and the base has a cutout for the USB‑C port.",
     "Explosionszeichnung des gedruckten Gehäuses: Der Deckel schwebt über der Unterschale. Im Deckel sitzen zwei flexible Zungen für die Taster und Fenster für beide LEDs, die Unterschale hat einen Ausschnitt für den USB‑C‑Anschluss."),
    (">Printed case<", ">Gedrucktes Gehäuse<"),
    ("20.9 × 25.4 × 7.7 mm, base and lid. Flexible tabs press BOOT and RESET, and windows show both LEDs.",
     "20,9 × 25,4 × 7,7 mm, Unterschale und Deckel. Flexible Zungen drücken BOOT und RESET, Fenster zeigen beide LEDs."),
    ("STL and OpenSCAD files on GitHub", "STL‑ und OpenSCAD‑Dateien auf GitHub"),
    ("Stylized drawing of a short USB‑C male to male adapter: a small grey body with a USB‑C plug at each end.",
     "Stilisierte Zeichnung eines kurzen USB‑C‑Adapters, Stecker auf Stecker: ein kleiner grauer Körper mit je einem USB‑C‑Stecker an beiden Enden."),
    ("USB‑C adapter for laptops", "USB‑C‑Adapter für Laptops"),
    ("A short USB‑C male to male adapter lets you plug a dongle straight into a laptop's USB‑C port, without a cable.",
     "Mit einem kurzen USB‑C‑Adapter (Stecker auf Stecker) steckst du einen Dongle direkt in den USB‑C‑Anschluss eines Laptops, ganz ohne Kabel."),
    ("Optional: a short ", "Optional: ein kurzer "),
    (">USB‑C male to male adapter</a> for each dongle you want to plug straight into a laptop.",
     ">USB‑C‑Adapter (Stecker auf Stecker)</a> für jeden Dongle, den du direkt in einen Laptop stecken willst."),
    (">Buy on AliExpress</a> (pick the USB‑C male to USB‑C male variant).",
     ">Bei AliExpress kaufen</a> (Variante USB‑C‑Stecker auf USB‑C‑Stecker wählen)."),

    # What you need
    ("A few ESP32 boards and a Windows PC", "Ein paar ESP32‑Boards und ein Windows‑PC"),
    ("Setup takes five steps. Pairing happens over USB, so nothing is typed into a radio menu.",
     "Die Einrichtung dauert fünf Schritte. Gekoppelt wird per USB, du tippst also nichts in ein Funkmenü."),
    (">Parts<", ">Teile<"),
    (">Setup<", ">Einrichtung<"),
    ("One ESP32‑S3 board with a native USB port for each PC you want to control, such as the ",
     "Ein ESP32‑S3‑Board mit nativem USB‑Anschluss für jeden PC, den du steuern willst, zum Beispiel der oben gezeigte "),
    (">SuperMini</a> shown above.", ">SuperMini</a>."),
    ("One more board for your main PC. This one can be an ESP32‑S3 or an ESP32‑C6.",
     "Ein weiteres Board für deinen Haupt‑PC. Das darf ein ESP32‑S3 oder ein ESP32‑C6 sein."),
    ("A main PC running Windows 10 or 11. The other PCs run Windows too, for now.",
     "Ein Haupt‑PC mit Windows 10 oder 11. Auf den anderen PCs läuft vorerst ebenfalls Windows."),
    ("Build the firmware with PlatformIO and flash it to every board.", "Firmware mit PlatformIO bauen und auf jedes Board flashen."),
    ("Build and start the EdgeHop app on your main PC (.NET 8).", "EdgeHop‑App auf dem Haupt‑PC bauen und starten (.NET 8)."),
    ("Plug in the board for the main PC and choose “Set up master dongle”.", "Board für den Haupt‑PC einstecken und „Set up master dongle“ wählen."),
    ("Plug in each other board in turn, pair it, then move it to its PC.", "Die anderen Boards nacheinander einstecken, koppeln und dann an ihren PC umstecken."),
    ("Drag the screens into place in the layout editor.", "Die Bildschirme im Layout‑Editor an ihren Platz ziehen."),
    ("<strong>Early prototype.</strong> The firmware and the Windows app build, and the switching logic is covered by unit tests. Testing on real hardware has only just begun. There are no ready made downloads yet, so you build it yourself from the ",
     "<strong>Früher Prototyp.</strong> Firmware und Windows‑App lassen sich bauen, die Umschaltlogik ist mit Unit‑Tests abgedeckt. Die Tests auf echter Hardware haben gerade erst begonnen. Fertige Downloads gibt es noch nicht, du baust es also selbst aus dem "),
    ("source code on GitHub</a>.", "Quellcode auf GitHub</a>."),

    # AI install prompt (the prompt text itself is in AI_PROMPT_DE below)
    ("Or let an AI assistant do it", "Oder lass einen KI‑Assistenten das erledigen"),
    ("Paste this prompt into an AI coding agent that can run commands on your Windows PC, such as Claude Code, GitHub Copilot agent mode or Cursor. It downloads EdgeHop, installs what is missing, flashes your boards and sets up the app, and it asks you before it installs or flashes anything.",
     "Füge diesen Prompt in einen KI‑Coding‑Agenten ein, der auf deinem Windows‑PC Befehle ausführen darf, zum Beispiel Claude Code, GitHub Copilot im Agent‑Modus oder Cursor. Er lädt EdgeHop herunter, installiert, was fehlt, flasht deine Boards und richtet die App ein. Bevor er etwas installiert oder flasht, fragt er dich."),
    ('data-done="Copied" data-fail="Copy failed. Select the text and copy it by hand."',
     'data-done="Kopiert" data-fail="Kopieren hat nicht geklappt. Markiere den Text und kopiere ihn von Hand."'),
    ("<span>Copy prompt</span>", "<span>Prompt kopieren</span>"),

    # FAQ
    ("Questions and limits", "Fragen und Grenzen"),
    ("Do I really need nothing on the other PCs?", "Brauche ich auf den anderen PCs wirklich nichts?"),
    ("Nothing. The dongle presents itself as a standard USB keyboard and mouse, which every PC already has a driver for. No software, no drivers and no admin rights.",
     "Nichts. Der Dongle meldet sich als ganz normale USB‑Tastatur und ‑Maus, und dafür hat jeder PC schon einen Treiber. Keine Software, keine Treiber, keine Adminrechte."),
    ("Does it use my WiFi network?", "Nutzt es mein WLAN?"),
    ("No. The dongles talk to each other directly by radio and never join your network. They are paired over USB, only talk to their partner, and every packet is encrypted and authenticated.",
     "Nein. Die Dongles funken direkt miteinander und gehen nie in dein Netzwerk. Sie werden per USB gekoppelt, sprechen nur mit ihrem Partner, und jedes Paket ist verschlüsselt und authentifiziert."),
    ("How many PCs can I control?", "Wie viele PCs kann ich steuern?"),
    ("Up to six other PCs per main PC, within about one room of range.", "Bis zu sechs weitere PCs pro Haupt‑PC, bei einer Reichweite von etwa einem Raum."),
    ("Do the other PCs have to be Windows?", "Müssen die anderen PCs unter Windows laufen?"),
    ("The main PC runs Windows 10 or 11. For now the other PCs are assumed to run Windows too.",
     "Der Haupt‑PC läuft unter Windows 10 oder 11. Für die anderen PCs wird vorerst ebenfalls Windows angenommen."),
    ("Can the other PCs have several monitors?", "Dürfen die anderen PCs mehrere Monitore haben?"),
    ("Not yet. Each other PC is assumed to have one monitor.", "Noch nicht. Für jeden anderen PC wird ein Monitor angenommen."),
    ("Can I copy files or images across?", "Kann ich Dateien oder Bilder rüberkopieren?"),
    ("No. The clipboard goes in one direction only, from your main PC, and it arrives as typed text. German and US keyboard layouts are supported.",
     "Nein. Die Zwischenablage geht nur in eine Richtung, vom Haupt‑PC aus, und kommt als getippter Text an. Deutsches und US‑Tastaturlayout werden unterstützt."),
    ("What happens if the radio link drops?", "Was passiert, wenn die Funkverbindung abreißt?"),
    ("The dongle on the other PC releases every key and button within half a second, so nothing stays pressed down.",
     "Der Dongle am anderen PC lässt innerhalb einer halben Sekunde alle Tasten und Maustasten los, damit nichts gedrückt hängen bleibt."),
    ("Will the other PCs lock while I work on the main one?", "Sperren sich die anderen PCs, während ich am Haupt‑PC arbeite?"),
    ("Not if you turn on keep awake. Set it to On and the other PCs stay awake for as long as your main PC is awake. Set it to Follow Home Assistant and they stay awake only while an occupancy or presence sensor in Home Assistant reports that you are in the room. The nudge only happens after 30 seconds without input on that PC, so it never gets in the way while you use it, and it stops within 30 seconds once your main PC sleeps, you sign out or the sensor reports the room empty.",
     "Nicht, wenn du das Wachhalten einschaltest. Steht es auf „On“, bleiben die anderen PCs wach, solange dein Haupt‑PC wach ist. Steht es auf „Follow Home Assistant“, bleiben sie nur wach, solange ein Präsenz‑ oder Belegungssensor in Home Assistant meldet, dass du im Raum bist. Der Schubser kommt erst nach 30 Sekunden ohne Eingabe an diesem PC und stört also nie, während du daran arbeitest. Spätestens 30 Sekunden nachdem dein Haupt‑PC schlafen geht, du dich abmeldest oder der Sensor den Raum als leer meldet, hört er auf."),
    ("Can it wake a sleeping PC?", "Kann es einen schlafenden PC aufwecken?"),
    ("Only if USB wake is enabled for the dongle on that PC.", "Nur wenn auf diesem PC das Aufwecken per USB für den Dongle erlaubt ist."),
    ("Where can I get it?", "Wo bekomme ich es?"),
    ("There are no ready made downloads yet. The firmware, the Windows app and the specification are on GitHub at ",
     "Fertige Downloads gibt es noch nicht. Firmware, Windows‑App und Spezifikation liegen auf GitHub unter "),
    (". Build the firmware with PlatformIO and the app with .NET 8.", ". Die Firmware baust du mit PlatformIO, die App mit .NET 8."),
    ("Is this related to Synergy?", "Hat das etwas mit Synergy zu tun?"),
    ("No. EdgeHop is an independent hobby project and is not affiliated with Symless or Synergy.",
     "Nein. EdgeHop ist ein unabhängiges Hobbyprojekt und hat nichts mit Symless oder Synergy zu tun."),

    # Final CTA and footer
    ("A handful of ESP32 boards, one app on your main PC, and nothing on the rest.",
     "Eine Handvoll ESP32‑Boards, eine App auf deinem Haupt‑PC und nichts auf den übrigen."),
    ("Browse the source code on GitHub", "Quellcode auf GitHub ansehen"),
    ("EdgeHop is an independent hobby project and is not affiliated with Symless or Synergy.",
     "EdgeHop ist ein unabhängiges Hobbyprojekt und hat nichts mit Symless oder Synergy zu tun."),
    (">Privacy<", ">Datenschutz<"),
    ("Privacy: this page sets no cookies, runs no analytics and loads its fonts from this site, not from a third party. Links to AliExpress lead to a third party shop with its own cookies. It is hosted on GitHub Pages; GitHub may log visits as described in the ",
     "Datenschutz: Diese Seite setzt keine Cookies, nutzt keine Analysetools und lädt ihre Schriften von dieser Website, nicht von Dritten. Links zu AliExpress führen zu einem fremden Shop mit eigenen Cookies. Sie wird auf GitHub Pages gehostet; GitHub protokolliert Aufrufe möglicherweise, wie in der "),
    (">GitHub privacy statement</a>.", ">Datenschutzerklärung von GitHub</a> beschrieben."),
]


AI_PROMPT_DE = 'Installiere EdgeHop (https://github.com/Downlord/EdgeHop) auf diesem Windows-PC und flashe meine ESP32-Dongles.\nFrag mich, bevor du Software installierst oder ein Board flashst. Erkläre jeden Schritt kurz.\n\n1. Prüfe, ob Git, das .NET 8 SDK, Python 3 und PlatformIO Core vorhanden sind. Installiere Fehlendes mit winget\n   (Git.Git, Microsoft.DotNet.SDK.8, Python.Python.3.12) und PlatformIO mit\n   "python -m pip install --user platformio". Öffne danach eine neue Shell, damit PATH aktuell ist.\n2. Klone das Repository nach %USERPROFILE%\\EdgeHop und lies README.md und firmware/README.md.\n3. Führe "dotnet test app/EdgeHop.sln" aus und brich ab, wenn Tests fehlschlagen.\n4. Baue die Firmware in firmware/ mit "pio run". Nutze PowerShell oder cmd, nie Git Bash (ESP-IDF\n   verweigert MSYS). Setze vorher PYTHONUTF8=1. Der erste Build lädt ESP-IDF und kann 15 Minuten dauern.\n5. Flashe die Boards einzeln. Liste vor jedem Board die COM-Ports auf, bitte mich, das Board einzustecken,\n   und nimm den Port, der neu dazugekommen ist. Fass nie einen Port an, der vorher schon da war.\n   - ESP32-S3 (Master oder jeder andere PC): pio run -t upload --upload-port COMx\n   - ESP32-C6 (nur Master-Dongle):           pio run -e c6 -t upload --upload-port COMx\n   Wenn der Upload keine Verbindung bekommt, lass mich beim Einstecken BOOT gedrückt halten und versuch es erneut.\n   Nach dem Flashen ändert sich der COM-Port; das ist normal.\n6. Veröffentliche die App: dotnet publish app/EdgeHop.App -c Release -o "%LOCALAPPDATA%\\EdgeHop".\n   Lege eine Startmenü-Verknüpfung zu EdgeHop.exe an und frag mich, ob sie mit Windows starten soll.\n7. Starte EdgeHop.exe (sie erscheint im Infobereich der Taskleiste) und führe mich durch die Schritte 3 bis 5\n   unter "Getting started" in README.md: Master-Dongle einrichten, die anderen Dongles koppeln,\n   dann die Bildschirme anordnen.'
TEXT.append(('Install EdgeHop (https://github.com/Downlord/EdgeHop) on this Windows PC and flash my ESP32 dongles.\nAsk me before installing any software and before flashing any board. Explain each step briefly.\n\n1. Check for Git, the .NET 8 SDK, Python 3 and PlatformIO Core. Install missing ones with winget\n   (Git.Git, Microsoft.DotNet.SDK.8, Python.Python.3.12) and PlatformIO with\n   "python -m pip install --user platformio". Open a new shell afterwards so PATH is updated.\n2. Clone the repository into %USERPROFILE%\\EdgeHop and read README.md and firmware/README.md.\n3. Run "dotnet test app/EdgeHop.sln" and stop if tests fail.\n4. Build the firmware in firmware/ with "pio run". Use PowerShell or cmd, never Git Bash (ESP-IDF\n   refuses MSYS). Set PYTHONUTF8=1 first. The first build downloads ESP-IDF and can take 15 minutes.\n5. Flash the boards one at a time. Before each, list the COM ports, ask me to plug in the board,\n   and use the port that appeared. Never touch a port that was there before.\n   - ESP32-S3 (master or any other PC):  pio run -t upload --upload-port COMx\n   - ESP32-C6 (master dongle only):      pio run -e c6 -t upload --upload-port COMx\n   If upload cannot connect, have me hold BOOT while plugging the board in, then retry.\n   The COM port changes after flashing; that is expected.\n6. Publish the app: dotnet publish app/EdgeHop.App -c Release -o "%LOCALAPPDATA%\\EdgeHop".\n   Create a Start menu shortcut to EdgeHop.exe, and ask me whether it should start with Windows.\n7. Start EdgeHop.exe (it appears in the notification area) and walk me through\n   "Getting started" steps 3 to 5 in README.md: set up the master dongle, pair each other\n   dongle, then arrange the screens.', AI_PROMPT_DE))


def main() -> int:
    s = (ROOT / "index.html").read_text(encoding="utf-8")
    missing = [en for en, _ in STRUCTURE + TEXT if en not in s]
    if missing:
        print("These strings are no longer in docs/index.html; update tools/site_de.py:", file=sys.stderr)
        for m in missing:
            print("  " + m[:100], file=sys.stderr)
        return 1
    for en, de in STRUCTURE:
        s = s.replace(en, de)
    for en, de in sorted(TEXT, key=lambda p: len(p[0]), reverse=True):
        s = s.replace(en, de)
    out = ROOT / "de" / "index.html"
    out.parent.mkdir(exist_ok=True)
    out.write_text(s, encoding="utf-8", newline="\n")

    # Report text nodes that still look English, to catch strings added to the page but not to this table.
    body = re.sub(r"<(script|style|svg)[\s\S]*?</\1>", "", s.split("<body>", 1)[1])
    body = re.sub(r"<symbol[\s\S]*?</symbol>", "", body)
    suspects = [t.strip() for t in re.findall(r">([^<>]+)<", body)
                if re.search(r"\b(the|and|you|your|with|is|are|of|to)\b", t)]
    for t in suspects:
        print("possibly untranslated: " + t[:100])
    print(f"wrote {out.relative_to(ROOT.parent)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
