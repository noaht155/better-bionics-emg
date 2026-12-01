"""Motor noise test (Haptics tab): do the haptic motors show up in the EMG, and only when the arm squeezes? Runs the
motors in timed blocks while the band records, the same idea as diagnostics/motor_pickup.py but from the running
app, with a hard squeeze task: the noise was only seen at high grip effort (Noah, 2026-11-30).

relaxed: motors off, all outputs at 25 to 100 %, then each output alone at 100 %, arm still and relaxed.
light, hard: per duty a relaxed break, then a squeeze held through off, on, off, so each on block is compared with
the same squeeze with the motors off.

Recordings go to data/motor-noise/<time>_<task>/ (board.npy, blocks.json), no session.json so the sync skips them.
"""
import json
import time
from pathlib import Path

import numpy as np
from scipy.signal import welch

from haptics import OUTPUTS
from processing import filter_block

DATA_DIR = Path(__file__).parent / "data"
OUT_DIR = DATA_DIR / "motor-noise"
TASKS = {"relaxed": "arm still and relaxed", "light": "light squeeze", "hard": "hard squeeze"}
DUTIES = (25, 50, 75, 100)
# Motor spin-up and spin-down, and the arm settling into the squeeze
SKIP_S = 1.0
# Share of the added power this close to its peak: high means a narrow line a notch could take out
LINE_HZ = 5.0


def schedule(task):
    """[(kind, duties, seconds, what the arm does)]; kind is off, the duty or "out k"."""
    n = len(OUTPUTS)
    off = [0] * n
    if task == "relaxed":
        blocks = [("off", off, 6, "relax")]
        for d in DUTIES:
            blocks += [(f"all {d}", [d] * n, 5, "relax"), ("off", off, 4, "relax")]
        for k in range(n):
            blocks += [(f"out {k}", [100 if j == k else 0 for j in range(n)], 4, "relax"), ("off", off, 3, "relax")]
        return blocks
    blocks = []
    for d in DUTIES:
        blocks += [("break", off, 6, "relax"), ("off", off, 4, "squeeze"), (f"all {d}", [d] * n, 4, "squeeze"),
                   ("off", off, 4, "squeeze")]
    return blocks + [("break", off, 3, "relax")]


def save(task, board, blocks, rows, rate, channels):
    folder = OUT_DIR / f"{time.strftime('%Y-%m-%d_%H%M%S')}_{task}"
    folder.mkdir(parents=True)
    np.save(folder / "board.npy", board)
    meta = {"task": task, "rate": rate, "channels": list(channels), "emg_rows": list(rows["emg"]),
            "accel_rows": list(rows["accel"]), "blocks": blocks}
    (folder / "blocks.json").write_text(json.dumps(meta, indent=1))
    return folder


def analyse(folder):
    """Lines for the page: per on block the added noise per channel (uV, RMS of on minus off in power), the on / off
    ratio, the frequency where power rose most and how much of the rise sits within LINE_HZ of it. Last, the motors that
    alone add more than the motors-off noise on some channel, to switch off."""
    folder = Path(folder)
    meta = json.loads((folder / "blocks.json").read_text())
    board = np.load(folder / "board.npy")
    rate = meta["rate"]
    y = filter_block(board[meta["emg_rows"]][meta["channels"]], rate)
    skip = int(SKIP_S * rate)
    part = lambda b: y[:, b["sample0"] + skip:b["sample1"]]
    power = lambda b: np.mean(part(b) ** 2, axis=1)
    blocks = meta["blocks"]
    lines = [f"{folder.name}: {TASKS[meta['task']]}. Per channel {' '.join(str(c) for c in meta['channels'])}"]
    noisy = []
    for i, b in enumerate(blocks):
        if b["name"] in ("off", "break"):
            continue
        offs = [blocks[j] for j in (i - 1, i + 1) if 0 <= j < len(blocks) and blocks[j]["name"] == "off"]
        p_off = np.mean([power(o) for o in offs], axis=0)
        p_on = power(b)
        added = np.sqrt(np.maximum(p_on - p_off, 0))
        f, s_on = welch(part(b), rate, nperseg=rate // 2, axis=1)
        s_off = np.mean([welch(part(o), rate, nperseg=rate // 2, axis=1)[1] for o in offs], axis=0)
        keep = (f >= 40) & (f <= 200)
        rise = np.maximum(s_on - s_off, 0)[:, keep].sum(axis=0)
        peak = f[keep][np.argmax(rise)]
        line = rise[np.abs(f[keep] - peak) <= LINE_HZ].sum() / max(rise.sum(), 1e-12)
        lines.append(f"{b['name']:7s} added uV " + " ".join(f"{v:5.1f}" for v in added)
                     + f" | off {np.sqrt(p_off).mean():5.1f} uV, x{np.median(np.sqrt(p_on / p_off)):.2f}"
                     + f" | peak {peak:.0f} Hz, {100 * line:.0f} % within {LINE_HZ:g} Hz")
        if b["name"].startswith("out ") and added.max() > np.sqrt(p_off).mean():
            noisy.append(int(b["name"][4:]))
    if noisy:
        lines.append(f"Motors {', '.join(map(str, noisy))} alone add more than the band's own noise on a channel: "
                     "switch them off above until the wiring is fixed")
    return lines
