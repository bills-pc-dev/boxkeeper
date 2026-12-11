#!/usr/bin/env python3
"""Loads a GBA save into the real game (mGBA's libretro core, no window), saves in the game, and writes the save
the game wrote. Used by the transfer round trip in DEVELOPING.md: Boxkeeper changes a save, the game itself then loads
and re-saves it, and `vault roundtrip compare` checks nothing was lost.

    python3 tools/emu_save.py ROM IN.sav OUT.sav [--shots DIR] [--keys down,down]

Needs the libretro mGBA core (Debian/Ubuntu: apt install libretro-mgba). Bring your own ROM: none is included.
It finds the in-game Save by trying each Start-menu row until the save counter goes up, so it works for FireRed,
Emerald and hacks with different menus; --keys gives the presses from the menu's first item to Save instead (Odyssey's
grid menu: down,down). Exit code 0 when the game saved, 1 when it never did.
"""
import ctypes as C
import struct
import sys
import zlib
from pathlib import Path

CORE = "/usr/lib/x86_64-linux-gnu/libretro/mgba_libretro.so"
B, Y, SELECT, START, UP, DOWN, LEFT, RIGHT, A = 0, 1, 2, 3, 4, 5, 6, 7, 8

ENV = C.CFUNCTYPE(C.c_bool, C.c_uint, C.c_void_p)
VIDEO = C.CFUNCTYPE(None, C.c_void_p, C.c_uint, C.c_uint, C.c_size_t)
AUDIO = C.CFUNCTYPE(None, C.c_int16, C.c_int16)
AUDIOB = C.CFUNCTYPE(C.c_size_t, C.c_void_p, C.c_size_t)
POLL = C.CFUNCTYPE(None)
STATE = C.CFUNCTYPE(C.c_int16, C.c_uint, C.c_uint, C.c_uint, C.c_uint)


class GameInfo(C.Structure):
    _fields_ = [("path", C.c_char_p), ("data", C.c_void_p), ("size", C.c_size_t), ("meta", C.c_char_p)]


class Emu:
    def __init__(self, rom):
        self.core = C.CDLL(CORE)
        self.held = set()
        self.frame = None
        self.fmt = 0
        self._cbs = [ENV(self._env), VIDEO(self._video), AUDIO(lambda l, r: None), AUDIOB(lambda d, n: n),
                     POLL(lambda: None), STATE(self._state)]
        c = self.core
        c.retro_set_environment(self._cbs[0])
        c.retro_set_video_refresh(self._cbs[1])
        c.retro_set_audio_sample(self._cbs[2])
        c.retro_set_audio_sample_batch(self._cbs[3])
        c.retro_set_input_poll(self._cbs[4])
        c.retro_set_input_state(self._cbs[5])
        c.retro_init()
        self.rom = Path(rom).read_bytes()
        self._buf = C.create_string_buffer(self.rom, len(self.rom))
        info = GameInfo(str(rom).encode(), C.cast(self._buf, C.c_void_p), len(self.rom), None)
        c.retro_load_game.restype = C.c_bool
        if not c.retro_load_game(C.byref(info)):
            raise SystemExit("the core couldn't load " + str(rom))
        c.retro_get_memory_data.restype = C.c_void_p
        c.retro_get_memory_size.restype = C.c_size_t

    def _env(self, cmd, data):
        if cmd == 10:  # SET_PIXEL_FORMAT
            self.fmt = C.cast(data, C.POINTER(C.c_int)).contents.value
            return True
        if cmd in (9, 31):  # system / save directory
            C.cast(data, C.POINTER(C.c_char_p))[0] = b"/tmp"
            return True
        return False

    def _video(self, data, w, h, pitch):
        if data:
            self.frame = (C.string_at(data, pitch * h), w, h, pitch)

    def _state(self, port, device, index, id_):
        return 1 if port == 0 and device == 1 and id_ in self.held else 0

    def sram(self):
        size = self.core.retro_get_memory_size(0)
        ptr = self.core.retro_get_memory_data(0)
        return (C.c_ubyte * size).from_address(ptr)

    def run(self, frames, *keys):
        self.held = set(keys)
        for _ in range(frames):
            self.core.retro_run()
        self.held = set()

    def press(self, key, wait=20):
        self.run(6, key)
        self.run(wait)

    def shot(self, path):
        if not self.frame:
            return
        raw, w, h, pitch = self.frame
        rows = []
        for y in range(h):
            row = bytearray([0])
            line = raw[y * pitch:(y + 1) * pitch]
            for x in range(w):
                if self.fmt == 1:  # XRGB8888
                    b_, g, r, _ = line[x * 4:x * 4 + 4]
                else:  # RGB565
                    v = line[x * 2] | line[x * 2 + 1] << 8
                    r, g, b_ = (v >> 11) << 3, ((v >> 5) & 63) << 2, (v & 31) << 3
                row += bytes((r, g, b_))
            rows.append(bytes(row))
        def chunk(t, d):
            return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
        Path(path).write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
                               + chunk(b"IDAT", zlib.compress(b"".join(rows))) + chunk(b"IEND", b""))


def counter(sav):
    """The highest Gen 3 sector save counter in either slot (0 when there's no valid sector)."""
    best = 0
    for s in range(32):
        sec = sav[s * 0x1000:(s + 1) * 0x1000]
        if len(sec) == 0x1000 and struct.unpack_from("<I", sec, 0xFF8)[0] in (0x08012025, 0x01121999):  # retail, Unbound
            best = max(best, struct.unpack_from("<I", sec, 0xFFC)[0])
    return best


def main():
    args = sys.argv[1:]
    shots = None
    if "--shots" in args:
        i = args.index("--shots")
        shots = Path(args[i + 1])
        shots.mkdir(parents=True, exist_ok=True)
        del args[i:i + 2]
    keys = None
    if "--keys" in args:
        i = args.index("--keys")
        names = {"down": DOWN, "up": UP, "left": LEFT, "right": RIGHT}
        keys = [names[k] for k in args[i + 1].split(",") if k]
        del args[i:i + 2]
    rom, src, dst = args
    data = Path(src).read_bytes()
    emu = Emu(rom)
    ram = emu.sram()
    if len(ram) < len(data):
        raise SystemExit(f"the core's save memory is {len(ram)} bytes, the save {len(data)}")
    C.memmove(C.addressof(ram), data, len(data))
    before = counter(data)

    # Through the intro and title to CONTINUE, then into the game.
    emu.run(60 * 8)
    for _ in range(6):
        emu.press(START, 40)
    emu.press(A, 120)          # Continue
    for _ in range(6):
        emu.press(B, 40)       # FireRed's "previously on your quest", any message boxes
    emu.run(60 * 3)
    if shots:
        emu.shot(shots / "1-in-game.png")

    if keys is not None:
        emu.press(START, 40)
        for k in keys:
            emu.press(k, 15)
        if shots:
            emu.shot(shots / "2-menu-keys.png")
        emu.press(A, 60)
        for _ in range(4):
            emu.press(A, 90)
        emu.run(60 * 4)
        if counter(bytes(emu.sram())) > before:
            Path(dst).write_bytes(bytes(emu.sram())[:len(data)])
            print(f"saved: counter {before} -> {counter(bytes(emu.sram()))}")
            return 0
        print("the game never saved")
        return 1

    # FireRed-style menus are a column (Down); Unbound's is a row of icons (Right).
    for way, name in ((DOWN, "down"), (LEFT, "left"), (RIGHT, "right")):
        for row in range(10):
            emu.press(START, 40)
            if row > 0:        # the game remembers where the cursor was, so one more step each time round
                emu.press(way, 15)
            if shots:
                emu.shot(shots / f"2-menu-{name}{row}.png")
            emu.press(A, 60)
            for _ in range(4):  # "Would you like to save?" Yes; "overwrite?" Yes; done
                emu.press(A, 90)
            emu.run(60 * 4)
            if counter(bytes(emu.sram())) > before:
                if shots:
                    emu.shot(shots / "3-saved.png")
                Path(dst).write_bytes(bytes(emu.sram())[:len(data)])
                print(f"saved from the Start menu ({name} {row}): counter {before} -> {counter(bytes(emu.sram()))}")
                return 0
            for _ in range(6):
                emu.press(B, 30)
    print("the game never saved")
    return 1


if __name__ == "__main__":
    sys.exit(main())
