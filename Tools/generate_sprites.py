#!/usr/bin/env python3
"""Generates the 16x16 pixel-art sprites used by the game (pure stdlib, no PIL).

Usage: python3 Tools/generate_sprites.py
Output: Assets/Resources/Sprites/*.png
"""
import os
import random
import struct
import zlib

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Resources", "Sprites")
os.makedirs(OUT, exist_ok=True)

PAL = {
    ".": (0, 0, 0, 0),
    "k": (32, 30, 44, 255),      # outline
    "c": (48, 96, 204, 255),     # cap
    "C": (104, 160, 244, 255),   # cap highlight
    "s": (250, 206, 160, 255),   # skin
    "h": (110, 64, 34, 255),     # hair
    "e": (20, 20, 30, 255),      # eye
    "r": (222, 54, 54, 255),     # shirt
    "R": (164, 34, 44, 255),     # shirt shadow
    "p": (60, 64, 168, 255),     # pants
    "b": (130, 78, 42, 255),     # brown (boots / mushroom cap)
    "B": (96, 54, 30, 255),      # dark brown
    "w": (250, 250, 250, 255),   # white
    "y": (252, 220, 90, 255),    # yellow
}


def write_png(path, w, h, pixels):
    raw = b"".join(b"\x00" + bytes(c for px in pixels[y * w:(y + 1) * w] for c in px) for y in range(h))

    def chunk(tag, data):
        body = tag + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def from_grid(rows, w=16, h=16):
    rows = [r.ljust(w, ".")[:w] for r in rows] + ["." * w] * (h - len(rows))
    return w, h, [PAL[ch] for r in rows[:h] for ch in r]


def save_grid(name, rows):
    w, h, px = from_grid(rows)
    write_png(os.path.join(OUT, name + ".png"), w, h, px)


HEAD = [
    "....kkkkkk......",
    "...kcCCCCck.....",
    "..kccccccckk....",
    "..khhsssshk.....",
    "..khssesssk.....",
    "...ksssssskk....",
    "....kssssk......",
]
BODY = [
    "...kkrrrrkk.....",
    "..ksrrRRrrsk....",
    "..ksrrrrrrsk....",
    "...kkrrrrkk.....",
    "....kpppppk.....",
]
LEGS_STAND = ["....kpp..ppk...", "....kpp..ppk...", "...kbbk..kbbk..", "...kkkk..kkkk.."]
LEGS_RUN1 = ["...kppk...kpk...", "..kppk.....kpk..", "..kbbk.....kbbk.", "..kkkk.....kkkk."]
LEGS_RUN2 = ["....kpk..kppk...", "....kpk...kppk..", "...kbbk...kbbk..", "...kkkk...kkkk.."]
LEGS_JUMP = ["...kppk..kppk...", "..kbbk....kbbk..", "..kkkk....kkkk..", ""]

save_grid("player_idle", HEAD + BODY + LEGS_STAND)
save_grid("player_run1", HEAD + BODY + LEGS_RUN1)
save_grid("player_run2", HEAD + BODY + LEGS_RUN2)
save_grid("player_jump", HEAD + BODY + LEGS_JUMP)

CROUCH = [
    "", "", "", "", "", "", "", "",
    "....kcCCck......",
    "...kccccccck....",
    "...khssesssk....",
    "..kkrrrrrrrkk...",
    "..ksrrRRrrrsk...",
    "...kpppppppk....",
    "..kbbk...kbbk...",
    "..kkkk...kkkk...",
]
save_grid("player_crouch", CROUCH)

ENEMY_TOP = [
    "................",
    "......kkkk......",
    "....kkbbbbkk....",
    "...kbbBbbBbbk...",
    "..kbbbbbbbbbbk..",
    "..kbbwwbbwwbbk..",
    ".kbbbwkbbkwbbbk.",
    ".kbbbbbbbbbbbbk.",
    ".kkkkkkkkkkkkkk.",
    "...kyyyyyyyyk...",
    "...kyyekkeyyk...",
    "....kyyyyyyk....",
]
save_grid("enemy_walk1", ENEMY_TOP + ["...kkbbkkbbkk...", "..kbbbbkkbbbbk.", "..kkkkk..kkkkk.."])
save_grid("enemy_walk2", ENEMY_TOP + ["..kkbbkkkkbbkk..", "...kbbbk.kbbbk..", "...kkkk...kkkk.."])
save_grid("enemy_squished", ["."] * 11 + [
    "...kkkkkkkkkk...",
    "..kbbbbbbbbbbk..",
    ".kbwkbbbbbkwbbk.",
    ".kkkkkkkkkkkkkk.",
    "................",
])

# Procedural tiles ------------------------------------------------------------
rnd = random.Random(1337)
DIRT = (150, 98, 56, 255)
DIRT_D = (122, 76, 44, 255)
DIRT_L = (170, 116, 70, 255)
GRASS = (88, 170, 70, 255)
GRASS_D = (62, 130, 54, 255)
GRASS_L = (132, 210, 96, 255)


def dirt_pixels():
    px = []
    for _ in range(256):
        r = rnd.random()
        px.append(DIRT_D if r < 0.12 else DIRT_L if r > 0.9 else DIRT)
    return px


px = dirt_pixels()
write_png(os.path.join(OUT, "ground_dirt.png"), 16, 16, px)

top = dirt_pixels()
for y in range(16):
    for x in range(16):
        i = y * 16 + x
        if y < 4:
            top[i] = GRASS_L if y == 0 else GRASS
        elif y == 4:
            top[i] = GRASS_D if (x + (y * 3)) % 3 else GRASS
        elif y == 5 and x % 4 == 1:
            top[i] = GRASS_D
write_png(os.path.join(OUT, "ground_top.png"), 16, 16, top)

# Brick-style box
BRICK = (206, 120, 64, 255)
BRICK_L = (232, 156, 92, 255)
BRICK_D = (140, 74, 44, 255)
MORT = (60, 34, 26, 255)
box = []
for y in range(16):
    for x in range(16):
        row = y // 4
        off = 0 if row % 2 == 0 else 4
        edge = x in (0, 15) or y in (0, 15)
        mortar = (y % 4 == 3) or ((x + off) % 8 == 7)
        if edge:
            c = MORT
        elif mortar:
            c = BRICK_D
        elif y % 4 == 0:
            c = BRICK_L
        else:
            c = BRICK
        box.append(c)
write_png(os.path.join(OUT, "box.png"), 16, 16, box)

# Items: round gems with a white "+" (red) or "-" (blue)
def item_sprite(body, light, dark, plus):
    w = h = 16
    px = []
    for y in range(h):
        for x in range(w):
            dx, dy = x - 7.5, y - 7.5
            d = (dx * dx + dy * dy) ** 0.5
            if d > 7.6:
                c = (0, 0, 0, 0)
            elif d > 6.4:
                c = (32, 30, 44, 255)
            elif dx + dy < -4.5:
                c = light
            elif dx + dy > 5.5:
                c = dark
            else:
                c = body
            horiz = 5 <= x <= 10 and 7 <= y <= 8
            vert = plus and 7 <= x <= 8 and 5 <= y <= 10
            if d <= 6.4 and (horiz or vert):
                c = (255, 255, 255, 255)
            px.append(c)
    return w, h, px


w, h, px = item_sprite((226, 62, 62, 255), (255, 130, 110, 255), (160, 30, 40, 255), True)
write_png(os.path.join(OUT, "item_plus.png"), w, h, px)
w, h, px = item_sprite((54, 120, 230, 255), (130, 180, 255, 255), (30, 70, 160, 255), False)
write_png(os.path.join(OUT, "item_minus.png"), w, h, px)

# Cloud (24x10)
CL = (255, 255, 255, 235)
CS = (214, 232, 250, 235)
cloud_rows = [
    ".......wwww.............",
    "....wwwwwwwwww..........",
    "...wwwwwwwwwwwww..wwww..",
    "..wwwwwwwwwwwwwwwwwwwww.",
    "..wwwwwwwwwwwwwwwwwwwww.",
    "...ssssssssssssssssssss.",
    "........................",
]
cw, ch = 24, 7
cpx = []
for r in cloud_rows:
    r = r.ljust(cw, ".")[:cw]
    for c in r:
        cpx.append(CL if c == "w" else CS if c == "s" else (0, 0, 0, 0))
write_png(os.path.join(OUT, "cloud.png"), cw, ch, cpx)

print("Sprites written to", os.path.abspath(OUT))
