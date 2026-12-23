"""TikTok no. 2: the 9:16 edit of a real-screen take, the island on the user's own live wallpaper.

    DynamicIsland.exe --cover --lang ru --tiktok2-screen <folder>       (Debug build: screen.mp4 and film.json)
    python tools/edit-tiktok2.py <folder> <voice.mp3> <words.json> <music.mp3> <out.mp4>

film.json logs every frame of the take: where the island, its note, its card, the Atelier and the typing box are on
the monitor, where the cursor is, and the marks (keys, clicks, cards, scenes), all on the film's clock, which is the
voiceover's. The camera is the shot list below: each shot frames those boxes and is eased, whipped or punched in from
the one before (fast moves get motion blur); clicks and downbeats bump it, each click leaves a ripple. The music is
Nightcall without its vocals: on beat 46 it goes on from the same spot four bars earlier and ends on a bar, for the
loop, ducked under the voice. Key clicks, whooshes, pops and the chime are made here. The subtitles are the
voiceover's words, the one being said lit, under what is on screen, or over it when that reaches low.
"""
import bisect
import ctypes
import itertools
import json
import math
import os
import re
import subprocess
import sys

import numpy as np
from PIL import Image, ImageFont

folder, voice_path, words_path, music_path, out_path = sys.argv[1:6]
OUT_W, OUT_H, FPS, SR = 1080, 1920, 60, 48000
LAG = 2   # frames: the screen shows what the film logs ~40 ms later (measured on the first typed letter)
QUIET = getattr(subprocess, "BELOW_NORMAL_PRIORITY_CLASS", 0)   # the PC stalls under heavy work at normal priority
if os.name == "nt":
    ctypes.windll.kernel32.SetPriorityClass(ctypes.windll.kernel32.GetCurrentProcess(), 0x4000)
work = os.path.join(os.path.abspath(folder), "edit")
os.makedirs(work, exist_ok=True)


def beat(k):
    """The music's beat k, in seconds (k = 16: the drums come in)."""
    return 10.751 + (k - 16) * 0.65669


LENGTH = beat(48)   # a bar's end: the loop starts again on a downbeat
N = int(round(LENGTH * FPS))

film = json.load(open(os.path.join(folder, "film.json"), encoding="utf-8"))
frames, marks = film["frames"], film["marks"]
WX, WY, WW, WH = film["work"]   # the taskbar stays out of the frame
MAX_W = WH * 9 / 16
ftimes = [f["t"] for f in frames]


def at(key, t):
    """A logged box (i island, n its note, c card, p Atelier, b typing box) at film time t: [x, y, w, h] or None."""
    return frames[min(bisect.bisect_left(ftimes, t), len(frames) - 1)][key]


def union(*rs):
    rs = [r for r in rs if r]
    x0, y0 = min(r[0] for r in rs), min(r[1] for r in rs)
    return [x0, y0, max(r[0] + r[2] for r in rs) - x0, max(r[1] + r[3] for r in rs) - y0]


def place(cx, cy, w):
    """A 9:16 view (centre, width) moved inside the work area."""
    w = min(w, MAX_W)
    h = w * 16 / 9
    return min(max(cx, WX + w / 2), WX + WW - w / 2), min(max(cy, WY + h / 2), WY + WH - h / 2), w


def fit(r, pad=24, min_w=420, top=False):
    """The tightest view around a box and its margin (placed later); top: as high as the screen goes."""
    w = min(MAX_W, max(r[2] + 2 * pad, (r[3] + 2 * pad) * 9 / 16, min_w))
    return r[0] + r[2] / 2, -1e9 if top else r[1] + r[3] / 2, w


def mark(kind, name=None):
    return next(m for m in marks if m["kind"] == kind and (name is None or m["name"] == name))


def I(t):
    return at("i", t)


word, circle, cover = mark("word")["r"], mark("spot", "circle")["r"], mark("alt")["r"]
# (time, view, how, seconds, drift). How the camera gets there: "cut"; "ease" starts on the time; "whip" and "punch"
# are centred on it, so the beat falls mid-move. Drift: the width's change per second once there (< 0 pushes in).
SHOTS = [
    (0.0, fit(union(I(0.5), at("b", 0.5)), min_w=560), "cut", 0, -0.010),                   # «Пишешь «привет»…»
    (beat(5), (word[0] + word[2] / 2 + 70, word[1], 340), "ease", 0.22, -0.012),             # «вот это»
    (4.3, fit(union(I(4), at("b", 4)), min_w=500), "ease", 0.5, -0.008),
    (beat(8), fit(union(I(6.2), at("n", 6.2), at("b", 6.2)), pad=10), "ease", 0.3, -0.006),  # put right, the note
    (beat(12), (975, 0, MAX_W), "ease", 0.4, 0),                                              # the island opens
    (9.3, (circle[0] + circle[2] / 2 - 40, circle[1], 440), "ease", 0.9, -0.008),            # «Колонки или наушники?»
    (beat(17), (960, 0, MAX_W), "whip", 0.3, 0),                                              # «Засыпаешь под музыку?»
    (beat(21), fit(I(14.8)), "ease", 0.45, -0.010),                                           # the pill counts down
    (beat(23), fit(union(I(16.2), at("c", 16.2)), pad=20), "ease", 0.3, -0.006),             # a minute left
    (beat(25), fit(union(I(17.2), at("c", 17.2)), min_w=520), "punch", 0.36, -0.008),        # «Утром —»
    (beat(29), fit(union(I(20.5), at("c", 20.5)), min_w=500), "ease", 0.4, -0.008),          # «а вечером —»
    (beat(32), fit(I(21.8)), "ease", 0.3, -0.010),                                            # the alarm is set
    (beat(34), fit(I(23.3), min_w=440), "punch", 0.36, -0.010),                               # «А чтобы сделать…»
    (beat(36), (cover[0] + 70, cover[1], 360), "ease", 0.28, -0.010),                         # «зажми Alt»
    (beat(38), fit(union(I(28.8), at("p", 28.8)), pad=20, min_w=520, top=True), "ease", 0.45, -0.004),  # the Atelier
    (beat(44) + 0.35, fit(I(30.0), min_w=430), "punch", 0.4, -0.012),                        # the new look
]
starts = [t - d / 2 if how in ("whip", "punch") else t for t, _, how, d, _ in SHOTS]


def ease3(u):
    return 4 * u ** 3 if u < 0.5 else 1 - (2 - 2 * u) ** 3 / 2


def ease5(u):
    return 16 * u ** 5 if u < 0.5 else 1 - (2 - 2 * u) ** 5 / 2


def held(i, t):
    _, (cx, cy, w), _, d, drift = SHOTS[i]
    return place(cx, cy, w * (1 + drift * max(0.0, t - starts[i] - d)))


def camera(t):
    """The view (centre x, centre y, width) in monitor pixels at film time t."""
    i = max(0, bisect.bisect_right(starts, t) - 1)
    _, target, how, d, _ = SHOTS[i]
    if i == 0 or how == "cut" or t >= starts[i] + d:
        return held(i, t)
    a, b = held(i - 1, t), place(*target)
    u = (t - starts[i]) / d
    e = ease5(u) if how == "whip" else ease3(u)
    w = math.exp(math.log(a[2]) + (math.log(b[2]) - math.log(a[2])) * e)
    if how == "punch":
        w /= 1 + 0.16 * math.sin(math.pi * u) ** 2
    return place(a[0] + (b[0] - a[0]) * e, a[1] + (b[1] - a[1]) * e, w)


clicks = [m for m in marks if m["kind"] == "click"]
drop = min(clicks, key=lambda m: abs(m["t"] - beat(16)))   # the click on the drums' first beat
BUMPS = [(m["t"], 0.09 if m is drop else 0.06, m["m"]) for m in clicks]
BUMPS += [(beat(12), 0.04, None), (beat(23), 0.035, None), (mark("toast")["t"], 0.05, None),
          (mark("alt")["t"], 0.045, (cover[0] + cover[2] / 2, cover[1] + cover[3] / 2)), (mark("fix")["t"], 0.03, None)]
BUMPS += [(t, 0.02, None) for t in (beat(k) for k in range(16, 48, 4)) if all(abs(t - b[0]) > 0.1 for b in BUMPS)]
BUMPS.sort(key=lambda b: b[0])


def bumped(v, t):
    """A bump zooms in quickly toward its point and lets go slowly."""
    cx, cy, w = v
    for t0, amp, f in BUMPS:
        d = t - t0
        if 0 <= d < 1.2:
            s = 1 + amp * (1 - math.exp(-d / 0.025)) * math.exp(-d / 0.2) / 0.675
            h = w * 16 / 9
            fx = min(max(f[0], cx - w / 2), cx + w / 2) if f else cx
            fy = min(max(f[1], cy - h / 2), cy + h / 2) if f else cy
            cx, cy, w = fx + (cx - fx) / s, fy + (cy - fy) / s, w / s
    return cx, cy, w


def view(t):
    return bumped(camera(t), t)


def edges(v):
    cx, cy, w = v
    h = w * 16 / 9
    return cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2


def samples(t):
    """The views one output frame averages: one when still, more the faster the picture moves. Whips and punches
    get a full-frame shutter; slower moves a short one, or the text they travel over smears out."""
    i = max(0, bisect.bisect_right(starts, t) - 1)
    shutter = 1.0 if SHOTS[i][2] in ("whip", "punch") and t < starts[i] + SHOTS[i][3] else 0.3
    a, b = view(t - shutter / 2 / FPS), view(t + shutter / 2 / FPS)
    moved = max(abs(p - q) for p, q in zip(edges(a), edges(b))) * OUT_W / view(t)[2]
    n = 1 if moved < 3 else min(12, math.ceil(moved / 3))
    return [view(t)] if n == 1 else [view(t + (k / (n - 1) - 0.5) * shutter / FPS) for k in range(n)]


def to_out(v, x, y):
    x0, y0, x1, y1 = edges(v)
    return (x - x0) / (x1 - x0) * OUT_W, (y - y0) / (y1 - y0) * OUT_H


# ------------------------------------------------------------------------------------------------ subtitles
FONT_PX = 80
FONT = ImageFont.truetype(os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts", "seguibl.ttf"), FONT_PX)
LOW_Y, HIGH_Y, HALF = 1330, 300, 55   # the two places a line goes: under the picture, or high above it
words = json.load(open(words_path, encoding="utf-8"))["words"]

phrases, cur = [], []
for w in words:
    if cur and (w["s"] - cur[-1]["e"] > 0.22 or cur[-1]["w"][-1] in ".!?,—…"):
        phrases.append(cur)
        cur = []
    cur.append(w)
phrases.append(cur)


def text(ws):
    return " ".join(w["w"] for w in ws)


def split(ws, cap=19):
    """A phrase in as few lines of at most 3 words and `cap` letters as it takes, the longest line as short as can be."""
    for k in range(1, len(ws) + 1):
        best = None
        for cuts in itertools.combinations(range(1, len(ws)), k - 1):
            parts = [ws[a:b] for a, b in zip((0,) + cuts, cuts + (len(ws),))]
            if all(len(p) <= 3 and len(text(p)) <= cap for p in parts):
                longest = max(len(text(p)) for p in parts)
                if best is None or longest < best[0]:
                    best = (longest, parts)
        if best:
            return best[1]
    return [ws]


lines = [(pi, part) for pi, p in enumerate(phrases) for part in split(p)]


def content(t):
    """Where the island and its windows are in the output at film time t: (top, bottom) or None."""
    f = frames[min(bisect.bisect_left(ftimes, t), len(frames) - 1)]
    rs = [f[k] for k in ("i", "n", "c", "p", "b") if f[k]]
    if not rs:
        return None
    r = union(*rs)
    v = view(t)
    return to_out(v, r[0], r[1])[1], to_out(v, r[0], r[1] + r[3])[1]


def ts(sec):
    h, rem = divmod(max(sec, 0), 3600)
    m, s = divmod(rem, 60)
    return f"{int(h)}:{int(m):02d}:{s:05.2f}"


ACCENT = "&H007AA2F0&"   # #F0A27A, the brand's warm orange (ASS is BGR)
ass = [
    "[Script Info]", "ScriptType: v4.00+", f"PlayResX: {OUT_W}", f"PlayResY: {OUT_H}", "WrapStyle: 2",
    "ScaledBorderAndShadow: yes", "",
    "[V4+ Styles]",
    "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, "
    "ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding",
    f"Style: Sub,Segoe UI Black,{FONT_PX},&H00FFFFFF,&H00FFFFFF,&H00101010,&H90000000,0,0,0,0,100,100,0,0,1,6,3,5,60,60,0,1",
    "",
    "[Events]", "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text",
]

def shown(li):
    """When line li is on screen: from its first word to the next line, or a little after its last word."""
    line = lines[li][1]
    return line[0]["s"], min(lines[li + 1][1][0]["s"] if li + 1 < len(lines) else LENGTH, line[-1]["e"] + 0.7)


def slot(pi):
    """One place for all the lines of a phrase: under the picture unless it is mostly covered there."""
    spans = [shown(li) for li in range(len(lines)) if lines[li][0] == pi]
    seen = [c for a, b in spans for c in (content(a + k * 0.05) for k in range(int((b - a) / 0.05) + 1)) if c]
    low_free = sum(c[1] < LOW_Y - HALF - 20 for c in seen) / max(1, len(seen))
    high_free = sum(c[0] > HIGH_Y + HALF + 20 for c in seen) / max(1, len(seen))
    return LOW_Y if low_free >= 0.7 or high_free < 0.7 else HIGH_Y


slots = [slot(pi) for pi in range(len(phrases))]
placed = []
for li, (pi, line) in enumerate(lines):
    start, end = shown(li)
    up = [w["w"].upper() for w in line]
    width = sum(FONT.getlength(u) for u in up) + FONT.getlength(" ") * (len(up) - 1) + max(FONT.getlength(u) for u in up) * 0.1
    scale = min(100, int(860 / width * 100))   # clear of TikTok's buttons on the right
    y = slots[pi]

    def covered(t):
        c = content(t)
        return c is not None and (c[1] > LOW_Y - HALF - 20 if y == LOW_Y else c[0] < HIGH_Y + HALF + 20)

    # a line leaves when the picture comes over it, once its words are said
    hit = next((start + k * 0.05 for k in range(int((end - start) / 0.05) + 1) if covered(start + k * 0.05)), None)
    if hit is not None:
        end = min(end, max(line[-1]["e"], hit))
    placed.append((text(line), "low" if y == LOW_Y else "high", scale))
    for wi, w in enumerate(line):
        w_end = line[wi + 1]["s"] if wi + 1 < len(line) else end
        body = " ".join(
            "{\\c" + ACCENT + f"\\fscx{scale * 1.1:.0f}\\fscy{scale * 1.1:.0f}}}" + u + f"{{\\c&H00FFFFFF&\\fscx{scale}\\fscy{scale}}}"
            if j == wi else u for j, u in enumerate(up))
        pop = (f"\\fad(60,0)\\t(0,90,\\fscx{scale * 1.04:.0f}\\fscy{scale * 1.04:.0f})\\t(90,180,\\fscx{scale}\\fscy{scale})"
               if wi == 0 else "")
        ass.append(f"Dialogue: 0,{ts(w['s'] if wi else start)},{ts(w_end)},Sub,,0,0,0,,"
                   f"{{\\an5\\pos(540,{y})\\fscx{scale}\\fscy{scale}{pop}}}{body}")
open(os.path.join(work, "subs.ass"), "w", encoding="utf-8-sig").write("\n".join(ass) + "\n")
for p in placed:
    print(f"  {p[1]:4} {p[2]:3}%  {p[0]}")

# ------------------------------------------------------------------------------------------------ sound
NA = int(round(LENGTH * SR))
rng = np.random.default_rng(2)


def decode(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.float32).reshape(-1, 2)


voice = np.zeros((NA, 2), np.float32)
v = decode(voice_path)[:NA]
voice[:len(v)] = v

song = decode(music_path)
S, S2 = int(round(beat(46) * SR)), int(round(beat(30) * SR))   # bar 11 beat 3 -> bar 7 beat 3: the same chord


def low(c, half=4800):
    return np.convolve(song[c - half:c + half].mean(axis=1), np.ones(48) / 48, mode="same")


ref = low(S)
best = max(range(-720, 721, 4), key=lambda d: float(np.dot(ref, low(S2 + d))) / (np.linalg.norm(low(S2 + d)) + 1e-9))
S2 += best
music = np.zeros((NA, 2), np.float32)
music[:S] = song[:S]
music[S:] = song[S2:S2 + NA - S]
X = int(0.03 * SR)   # crossfaded just before the beat, so both kicks are the new bar's
k = np.linspace(0, 1, X, dtype=np.float32)[:, None]
music[S - X:S] = song[S - X:S] * np.cos(k * np.pi / 2) + song[S2 - X:S2] * np.sin(k * np.pi / 2)
tail = int(0.12 * SR)
music[-tail:] *= np.linspace(1, 0, tail, dtype=np.float32)[:, None]

hop = SR // 100
nh = NA // hop
rms = np.sqrt((voice[:nh * hop].mean(axis=1).reshape(nh, hop) ** 2).mean(axis=1) + 1e-12)
loud = rms > 10 ** (-40 / 20)
talk = np.array([loud[max(0, i - 15):i + 3].any() for i in range(nh)])   # a little before the words, held after
cur, duck = 0.0, np.zeros(nh)
for i in range(nh):
    target = -7.0 if talk[i] else 0.0
    cur += (target - cur) * (0.25 if target < cur else 0.03)
    duck[i] = cur
gain = np.interp(np.arange(NA) / hop, np.arange(nh), 10 ** ((duck - 8.0) / 20)).astype(np.float32)   # -8 dB: under the voice

sfx = np.zeros((NA, 2), np.float32)


def put(sig, t, db):
    """A sound at t seconds, its peak at db."""
    if sig.ndim == 1:
        sig = np.stack([sig, sig], axis=1)
    sig = sig / (np.abs(sig).max() + 1e-9) * 10 ** (db / 20)
    s = int(round(t * SR))
    if 0 <= s < NA:
        e = min(NA, s + len(sig))
        sfx[s:e] += sig[:e - s]


def decay(n, tau):
    return np.exp(-np.arange(n) / SR / tau)


def sine(f, n, to=None):
    tt = np.arange(n) / SR
    fr = f * (to / f) ** (tt / tt[-1]) if to else np.full(n, float(f))
    return np.sin(2 * np.pi * np.cumsum(fr) / SR)


def key_click():
    n = int(0.035 * SR)
    return np.diff(rng.standard_normal(n + 1)) * decay(n, 0.0035) * 0.6 + sine(rng.uniform(140, 200), n) * decay(n, 0.011)


def ui_click():
    n = int(0.07 * SR)
    return sine(1900, n) * decay(n, 0.010) + 0.5 * sine(3800, n) * decay(n, 0.004) + 0.6 * sine(520, n) * decay(n, 0.012)


def pop():
    n = int(0.14 * SR)
    return sine(900, n, to=380) * decay(n, 0.035) * (1 - decay(n, 0.002))


def chime():
    n = int(1.0 * SR)
    out = np.zeros(n)
    for j, f in enumerate((1975.5, 2349.3, 2960.0)):   # B, D, F#: Nightcall is in B minor
        o = int(j * 0.05 * SR)
        out[o:] += sine(f, n - o) * decay(n - o, 0.28) + 0.15 * sine(f * 2, n - o) * decay(n - o, 0.09)
    return out


def whoosh(dur, direction):
    """Noise through a band that sweeps up and back down, panned the way the picture moves."""
    n, frame, step = int(dur * SR), 1024, 128
    noise = rng.standard_normal(n + frame)
    win, freqs = np.hanning(frame), np.fft.rfftfreq(frame, 1 / SR)
    out = np.zeros(n + frame)
    for s in range(0, n, step):
        fc = 350 * (4200 / 350) ** math.sin(math.pi * s / n)
        band = np.exp(-0.5 * (np.log2((freqs + 1) / fc) / 0.9) ** 2)
        out[s:s + frame] += np.fft.irfft(np.fft.rfft(noise[s:s + frame] * win) * band) * win
    sig = out[:n] * np.sin(np.pi * np.linspace(0, 1, n)) ** 2
    pan = np.linspace(-0.7, 0.7, n) * direction
    return np.stack([sig * np.cos((pan + 1) * np.pi / 4), sig * np.sin((pan + 1) * np.pi / 4)], axis=1)


for m in marks:
    if m["kind"] == "key":
        put(key_click(), m["t"], -26)
    elif m["kind"] == "click":
        put(ui_click(), m["t"], -17)
    elif m["kind"] in ("card", "toast"):
        put(pop(), m["t"], -19)
put(chime(), mark("fix")["t"], -21)
put(key_click(), mark("alt")["t"], -22)   # the Alt key held
for i, (t, target, how, d, _) in enumerate(SHOTS):
    if how in ("whip", "punch"):
        dx = place(*target)[0] - held(i - 1, t)[0]
        put(whoosh(d + 0.2, 1 if dx >= 0 else -1), starts[i] - 0.1, -18 if how == "whip" else -21)
put(whoosh(0.45, 1), beat(12) - 0.05, -23)    # the island opens
put(whoosh(0.5, -1), beat(21) - 0.05, -23)    # and folds into the pill

raw_mix = os.path.join(work, "mix-raw.wav")
mix = voice + music * gain[:, None] + sfx
with open(raw_mix, "wb") as fh:   # 32-bit float WAV
    data = mix.astype("<f4").tobytes()
    fh.write(b"RIFF" + (36 + len(data)).to_bytes(4, "little") + b"WAVEfmt " + (16).to_bytes(4, "little")
             + (3).to_bytes(2, "little") + (2).to_bytes(2, "little") + SR.to_bytes(4, "little")
             + (SR * 8).to_bytes(4, "little") + (8).to_bytes(2, "little") + (32).to_bytes(2, "little")
             + b"data" + len(data).to_bytes(4, "little") + data)
meter = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-i", raw_mix, "-af", "ebur128", "-f", "null", "-"],
                       capture_output=True, text=True).stderr
lufs = float(re.findall(r"I:\s+(-?\d+(?:\.\d+)?) LUFS", meter)[-1])
print(f"music spliced {best / SR * 1000:+.1f} ms off the grid; mix {lufs:.1f} LUFS -> -14")

# ------------------------------------------------------------------------------------------------ picture
times = [n / FPS for n in range(N)]
plan = [samples(t) for t in times]
allv = [e for vs in plan for v in vs for e in [edges(v)]]
vid_w, vid_h = (int(x) for x in subprocess.run(
    ["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0",
     os.path.join(folder, "screen.mp4")], capture_output=True, text=True, check=True).stdout.strip().split(","))
x0 = max(0, int(min(e[0] for e in allv)) - 2) & ~1
y0 = max(0, int(min(e[1] for e in allv)) - 2) & ~1
cw = (min(vid_w, int(max(e[2] for e in allv)) + 3) - x0) & ~1
ch = (min(vid_h, int(max(e[3] for e in allv)) + 3) - y0) & ~1
blurred = sum(len(vs) > 1 for vs in plan)
print(f"decoding {cw}x{ch} at {x0},{y0}; {N} frames, {blurred} with motion blur")

yy, xx = np.mgrid[0:OUT_H, 0:OUT_W].astype(np.float32)
r2 = ((xx - OUT_W / 2) / (OUT_W / 2)) ** 2 * 0.8 + ((yy - OUT_H / 2) / (OUT_H / 2)) ** 2
VIGNETTE = (1 - 0.22 * np.clip(r2 - 0.25, 0, None) / 1.55)[:, :, None].astype(np.float32)
del yy, xx, r2


def ripple(a, v, t):
    for m in clicks:
        u = (t - m["t"]) / 0.5
        if not 0 <= u < 1:
            continue
        px, py = to_out(v, *m["m"])
        r = 14 + 80 * (1 - (1 - u) ** 3)
        x_a, x_b = int(max(0, px - r - 8)), int(min(OUT_W, px + r + 8))
        y_a, y_b = int(max(0, py - r - 8)), int(min(OUT_H, py + r + 8))
        if x_a >= x_b or y_a >= y_b:
            continue
        gy, gx = np.mgrid[y_a:y_b, x_a:x_b].astype(np.float32)
        d = np.hypot(gx - px, gy - py)
        alpha = np.clip(1 - np.abs(d - r) / 3.5, 0, 1) * 0.9 * (1 - u) ** 1.6
        alpha = np.maximum(alpha, (d < r * 0.85) * 0.22 * (1 - u) ** 2)[:, :, None]
        patch = a[y_a:y_b, x_a:x_b]
        patch += (255 - patch) * alpha


dec = subprocess.Popen(["ffmpeg", "-v", "error", "-i", os.path.join(folder, "screen.mp4"),
                        "-vf", f"fps={FPS},crop={cw}:{ch}:{x0}:{y0}", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
                       stdout=subprocess.PIPE, creationflags=QUIET)
enc = subprocess.Popen(["ffmpeg", "-y", "-v", "error",
                        "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{OUT_W}x{OUT_H}", "-r", str(FPS), "-i", "-",
                        "-i", "mix-raw.wav", "-map", "0:v", "-map", "1:a",
                        "-vf", "ass=subs.ass",
                        "-af", f"volume={-14 - lufs:.2f}dB,alimiter=limit=0.84:attack=3:release=60:level=false:latency=true",
                        "-c:v", "libx264", "-preset", "medium", "-crf", "16", "-pix_fmt", "yuv420p", "-profile:v", "high",
                        "-threads", "6", "-c:a", "aac", "-b:a", "256k", "-ar", str(SR), "-t", f"{LENGTH:.3f}",
                        "-movflags", "+faststart", os.path.abspath(out_path)],
                       stdin=subprocess.PIPE, cwd=work, creationflags=QUIET)
size = cw * ch * 3
for _ in range(LAG):
    dec.stdout.read(size)
flash_t = drop["t"]
for n, (t, vs) in enumerate(zip(times, plan)):
    buf = dec.stdout.read(size)
    if len(buf) < size:
        print("the take ran out at frame", n)
        break
    src = Image.frombuffer("RGB", (cw, ch), buf, "raw", "RGB", 0, 1)
    acc = None
    for v in vs:
        e = edges(v)
        img = src.resize((OUT_W, OUT_H), Image.LANCZOS if len(vs) == 1 else Image.BILINEAR,
                         box=(e[0] - x0, e[1] - y0, e[2] - x0, e[3] - y0))
        acc = np.asarray(img, np.float32) if acc is None else acc + np.asarray(img, np.float32)
    a = acc / len(vs) * VIGNETTE if len(vs) > 1 else acc * VIGNETTE
    ripple(a, vs[len(vs) // 2], t)
    if 0 <= t - flash_t < 0.25:   # the drums come in
        a += (255 - a) * (0.25 * math.exp(-(t - flash_t) / 0.06))
    enc.stdin.write(np.clip(a, 0, 255).astype(np.uint8).tobytes())
    if n % 300 == 0:
        print(f"  {n}/{N}", flush=True)
enc.stdin.close()
enc.wait()
dec.kill()
print("ok", out_path, f"{LENGTH:.3f} s" if enc.returncode == 0 else f"ffmpeg failed ({enc.returncode})")
