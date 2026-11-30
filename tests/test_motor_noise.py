import threading
import time

import numpy as np

import ml  # noqa: F401
import motor_noise
import tools

RATE = 500
ROWS = {"emg": list(range(8)), "accel": [8, 9, 10], "num_rows": 11}


def board_for(blocks, line_uv):
    """Noise on every channel, a 170 Hz line of line_uv while any motor is on."""
    rng = np.random.default_rng(0)
    parts, marks, n = [], [], 0
    for name, duties, seconds, arm in blocks:
        k = int(seconds * RATE)
        x = rng.normal(0, 5 if arm == "relax" else 30, (11, k))
        if any(duties):
            x[:8] += line_uv * np.sin(2 * np.pi * 170 * np.arange(n, n + k) / RATE)
        parts.append(x)
        marks.append({"name": name, "duties": duties, "arm": arm, "sample0": n, "sample1": n + k})
        n += k
    return np.hstack(parts), marks


def test_schedule_compares_each_on_block_with_the_same_arm():
    for task in motor_noise.TASKS:
        blocks = motor_noise.schedule(task)
        assert 60 < sum(b[2] for b in blocks) < 120
        for i, (name, duties, _, arm) in enumerate(blocks):
            if any(duties):
                assert blocks[i - 1][0] == "off" and blocks[i - 1][3] == arm


def test_analyse_finds_the_motor_line(tmp_path, monkeypatch):
    monkeypatch.setattr(motor_noise, "OUT_DIR", tmp_path)
    blocks = motor_noise.schedule("hard")
    board, marks = board_for(blocks, 20.0)
    folder = motor_noise.save("hard", board, marks, ROWS, RATE, range(8))
    lines = motor_noise.analyse(folder)
    assert len(lines) == 1 + len(motor_noise.DUTIES)
    assert all("peak 170 Hz" in line for line in lines[1:])
    quiet = motor_noise.analyse(motor_noise.save("relaxed", *board_for(motor_noise.schedule("relaxed"), 0.0), ROWS,
                                                 RATE, range(8)))
    assert all(0.9 < float(line.split(" x")[1].split(" ")[0]) < 1.1 for line in quiet[1:])


class FakeEsp:
    sent = []

    def __init__(self, port, wifi):
        pass

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        pass

    def set_outputs(self, duties):
        self.sent.append(list(duties))

    def off(self):
        self.sent.append("off")


class FakeRecorder:
    session = None
    band = type("Band", (), {"connected": True, "rate": RATE, "rows": ROWS, "channels": list(range(8))})()

    def capture(self, seconds, cancel=None):
        time.sleep(seconds)
        return np.random.default_rng(1).normal(0, 5, (11, int(seconds * RATE)))


def test_tool_runs_the_schedule_and_saves(tmp_path, monkeypatch):
    monkeypatch.setattr(motor_noise, "OUT_DIR", tmp_path)
    monkeypatch.setattr(tools, "Esp32", FakeEsp)
    monkeypatch.setattr(tools, "COUNTDOWN_S", 0)
    monkeypatch.setattr(motor_noise, "schedule", lambda task: [("off", [0] * 7, 2.5, "relax"),
                                                                ("all 50", [50] * 7, 2.5, "relax"),
                                                                ("off", [0] * 7, 2.5, "relax")])
    lock = threading.Lock()
    t = tools.MotorNoise(FakeRecorder(), lock)
    t.start("relaxed", None, None)
    t.join(10)
    assert t.state["error"] is None and not t.state["running"]
    assert len(t.state["lines"]) == 2 and [50] * 7 in FakeEsp.sent and FakeEsp.sent[-1] == "off"
    assert not lock.locked()
    assert len(list(tmp_path.iterdir())) == 1
