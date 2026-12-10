"""Control layer state machine (emg-reading/control.py): when a grip starts, stays locked and lets go."""
import numpy as np
import pytest

import ml  # noqa: F401
from control import Controller, check_rules, movement, still_limit
from haptics import FADE, SWEEP, buzz
from gestures import GESTURE_SET, GESTURES
from hand_angles import JOINTS

POSES = {g: GESTURES[g][1] for g in GESTURE_SET}


def probs(grip, p=0.9):
    out = {g: (1 - p) / (len(GESTURE_SET) - 1) for g in GESTURE_SET}
    out[grip] = p
    return out


# Fixed here so the tests don't move when the tuned defaults change
BASE = {"threshold": 0.8, "vote_n": 3, "start_level": 0.15, "onset_s": 0.6, "release_mode": "either",
        "release_level": 0.08, "release_s": 0.5, "spring_w": 0, "rules_smooth_s": 0.0,
        "rules_gap_s": 0.6}


def make(**params):
    return Controller({**BASE, **params}, GESTURE_SET, POSES)


def test_start_needs_vote_n_steps_during_onset():
    c = make(vote_n=3)
    events = [c.step(probs("fist"), 0.5)["event"] for _ in range(3)]
    assert events == [None, None, "start"]
    assert c.state == "active" and c.grip == "fist"
    # A different winner in between starts the count again
    c = make(vote_n=3)
    for grip in ("fist", "fist", "pinch", "fist", "fist"):
        assert c.step(probs(grip), 0.5)["event"] is None
    assert c.step(probs("fist"), 0.5)["event"] == "start"
    # Below the threshold or below the start level nothing counts
    c = make(vote_n=1)
    assert c.step(probs("fist", 0.5), 0.5)["state"] == "idle"
    c = make(vote_n=1)
    assert c.step(probs("fist"), 0.05)["state"] == "idle"


def test_no_start_after_onset_until_effort_drops():
    c = make(vote_n=3, onset_s=0.2)
    for _ in range(5):
        c.step(probs("rest"), 0.5)
    # Effort has been up longer than onset_s, a grip now is too late
    for _ in range(5):
        assert c.step(probs("fist"), 0.5)["state"] == "idle"
    c.step(probs("rest"), 0.0)
    out = [c.step(probs("fist"), 0.5)["event"] for _ in range(3)]
    assert out[-1] == "start"


def test_open_class_start_stays_idle():
    c = make(vote_n=2)
    assert [c.step(probs("open"), 0.5)["event"] for _ in range(4)] == [None, "open", None, None]
    assert c.state == "idle" and c.closure == 0
    # Blocked until effort drops, then a grip can start
    c.step(probs("rest"), 0.0)
    assert [c.step(probs("pinch"), 0.5)["event"] for _ in range(2)] == [None, "start"]


def test_lock_ignores_other_classes():
    c = make(vote_n=1, release_mode="rest")
    c.step(probs("fist"), 0.5)
    for grip in ("pinch", "point", "open", "key"):
        out = c.step(probs(grip), 0.6)
        assert out["grip"] == "fist" and out["state"] == "active"


def test_position_closure_holds_on_relax():
    c = make(vote_n=1, start_level=0.1, gain=2, release_mode="open_class")
    assert c.step(probs("fist"), 0.3)["closure"] == pytest.approx(0.4)
    assert c.step(probs("fist"), 0.5)["closure"] == pytest.approx(0.8)
    assert c.step(probs("rest"), 0.2)["closure"] == pytest.approx(0.8)
    c.params["hold_on_relax"] = False
    assert c.step(probs("rest"), 0.2)["closure"] == pytest.approx(0.2)


def test_grip_effort_holds_the_squeeze_until_release():
    """The hand squeezes with the highest effort since the grip started, relaxing the arm doesn't loosen it, a harder
    squeeze raises it, and it is 0 again once the grip is released."""
    c = make(vote_n=1, start_level=0.1, gain=2, release_mode="open_class", release_n=1)
    assert c.step(probs("rest"), 0.0)["grip_effort"] == 0.0
    assert c.step(probs("fist"), 0.4)["grip_effort"] == pytest.approx(0.4)
    assert c.step(probs("rest"), 0.05)["grip_effort"] == pytest.approx(0.4)
    assert c.step(probs("fist"), 0.7)["grip_effort"] == pytest.approx(0.7)
    assert c.step(probs("rest"), 0.0)["grip_effort"] == pytest.approx(0.7)
    out = c.step(probs("open"), 0.0)
    assert out["state"] != "active" and out["grip_effort"] == 0.0


def test_speed_closure():
    c = make(vote_n=1, closure_mode="speed", hold_level=0.1, gain=2, release_mode="open_class")
    assert c.step(probs("fist"), 0.5)["closure"] == 0
    assert c.step(probs("fist"), 0.6)["closure"] == pytest.approx(0.05)
    assert c.step(probs("fist"), 0.0)["closure"] == pytest.approx(0.05)


def test_release_modes():
    def started(**params):
        c = make(vote_n=1, release_n=2, release_s=0.2, **params)
        c.step(probs("fist"), 0.5)
        return c

    c = started(release_mode="open_class")
    for _ in range(10):
        assert c.step(probs("rest"), 0.0)["state"] == "active"
    assert [c.step(probs("open"), 0.5)["event"] for _ in range(2)] == [None, "release"]
    assert c.state == "idle" and c.grip is None and c.closure == 0

    c = started(release_mode="rest")
    for _ in range(5):
        assert c.step(probs("open"), 0.5)["state"] == "active"
    events = [c.step(probs("rest"), 0.0)["event"] for _ in range(4)]
    assert events == [None, None, None, "release"]

    c = started(release_mode="either")
    assert [c.step(probs("open"), 0.5)["event"] for _ in range(2)] == [None, "release"]
    c = started(release_mode="either")
    assert [c.step(probs("rest"), 0.0)["event"] for _ in range(4)][-1] == "release"


def test_angles_follow_closure():
    c = make(vote_n=1, gain=1, start_level=0.0, release_mode="open_class")
    out = c.step(probs("fist"), 1.0)
    assert out["angles"] == POSES["fist"]
    c = Controller({"vote_n": 1, "gain": 1, "start_level": 0.0}, GESTURE_SET, POSES)
    out = c.step(probs("fist"), 1.0)
    # The spring only moves part of the way in one step
    j = JOINTS.index("index_pip")
    assert POSES["rest"][j] < out["angles"][j] < POSES["fist"][j]


def test_far_windows_count_as_rest():
    """A window farther than max_distance from every trained grip can't vote for one, whatever its probability."""
    c = make(vote_n=2, max_distance=6.0)
    assert [c.step(probs("fist"), 0.5, distance=9.0)["event"] for _ in range(4)] == [None] * 4
    assert [c.step(probs("fist"), 0.5, distance=3.0)["event"] for _ in range(2)] == [None, "start"]
    off = make(vote_n=2, max_distance=0.0)
    assert [off.step(probs("fist"), 0.5, distance=9.0)["event"] for _ in range(2)] == [None, "start"]


def test_rest_or_class_release():
    """rest_or_class lets go when rest wins release_n steps even while effort stays up, or on low effort."""
    c = make(vote_n=1, release_mode="rest_or_class", release_n=3)
    c.step(probs("fist"), 0.5)
    assert [c.step(probs("rest"), 0.5)["event"] for _ in range(3)] == [None, None, "release"]
    c = make(vote_n=1, release_mode="rest_or_class", release_n=3, release_s=0.5)
    c.step(probs("fist"), 0.5)
    events = [c.step(probs("fist"), 0.0)["event"] for _ in range(10)]
    assert "release" in events
    # A far window counts as rest for the release too
    c = make(vote_n=1, release_mode="rest_or_class", release_n=2, max_distance=6.0)
    c.step(probs("fist"), 0.5, distance=2.0)
    assert [c.step(probs("fist"), 0.5, distance=9.0)["event"] for _ in range(2)] == [None, "release"]


def test_distance_space_inside_and_outside_a_class():
    """gesture_model.distance_space: training windows sit a few spreads from their class centre, a window far from
    every class is many spreads away."""
    import numpy as np
    from ml.gesture_model import distance_space
    rng = np.random.default_rng(0)
    centres = {"rest": np.zeros(6), "fist": np.r_[5.0, np.zeros(5)], "pinch": np.r_[0, 5.0, np.zeros(4)]}
    feats = np.vstack([rng.normal(c, 1.0, (200, 6)) for c in centres.values()])
    labels = np.repeat(list(centres), 200).astype(object)
    space = distance_space(feats, labels)

    def dist(x, cls):
        z = space["lda"].transform(x[None])[0] - space["centres"][cls]
        return float(np.sqrt(z @ space["cov_inv"] @ z))
    inside = np.median([dist(x, "fist") for x in feats[labels == "fist"]])
    outside = dist(np.r_[5.0, 0, 0, 0, 0, 0] + np.r_[0, -12.0, 0, 0, 0, 0], "fist")
    assert inside < 2.5 and outside > 3 * inside


def blend(**params):
    return make(**{"mode": "blend", "smooth_s": 0.25, "lock_s": 0.5, "start_level": 0.02, "gain": 1.5, **params})


def test_blend_closes_with_effort_straight_away():
    """No votes to wait for: the hand closes as soon as rest fades from the smoothed probabilities (smooth_s)."""
    c = blend()
    out = c.step(probs("fist"), 0.5)
    assert out["state"] == "blend" and 0 < out["closure"] and out["event"] is None
    for _ in range(7):
        out = c.step(probs("fist"), 0.5)
    assert out["closure"] > 0.5 and out["event"] is None


def test_blend_shape_follows_the_probabilities():
    """Half fist and half pinch closes halfway between their poses; a single flicker only nudges the shape."""
    c = blend(lock_s=0)
    mix = {g: 0.0 for g in GESTURE_SET}
    mix.update(fist=0.5, pinch=0.5)
    for _ in range(40):
        out = c.step(mix, 1.0)
    expected = POSES["rest"] + (0.5 * (np.asarray(POSES["fist"]) + np.asarray(POSES["pinch"])) - POSES["rest"])
    assert np.allclose(out["angles"], expected, atol=0.1)
    for _ in range(40):
        c.step(probs("fist"), 1.0)
    before = np.asarray(c.step(probs("fist"), 1.0)["angles"])
    flicker = np.asarray(c.step(probs("point"), 1.0)["angles"])
    assert np.abs(flicker - before).max() < 0.3 * np.abs(np.asarray(POSES["point"]) - POSES["fist"]).max()


def test_blend_locks_and_lets_go():
    c = blend()
    events = [c.step(probs("fist"), 0.5)["event"] for _ in range(30)]
    assert "start" in events and c.state == "active" and c.grip == "fist"
    # Locked: another grip winning doesn't change the shape
    assert c.step(probs("pinch"), 0.5)["grip"] == "fist"
    events = [c.step(probs("rest"), 0.0)["event"] for _ in range(40)]
    assert "release" in events and c.state == "blend"


def test_blend_lock_releases_when_the_open_hand_wins():
    """Opening the hand takes effort too, so a locked shape has to let go on the class, not only on low effort."""
    c = blend(release_mode="rest_or_class", release_n=3)
    for _ in range(30):
        c.step(probs("fist"), 0.5)
    assert c.state == "active"
    events = [c.step(probs("open"), 0.5)["event"] for _ in range(3)]
    assert events == [None, None, "release"] and c.state == "blend"


def test_blend_rest_keeps_the_hand_open():
    """Effort with rest winning (or windows too far from every grip) doesn't close the hand."""
    c = blend(lock_s=0, max_distance=6.0)
    for _ in range(40):
        out = c.step(probs("fist"), 1.0, distance=9.0)
    assert out["closure"] < 0.05
    for _ in range(40):
        out = c.step(probs("fist"), 1.0, distance=3.0)
    assert out["closure"] > 0.9


def run(c, *parts):
    """parts: (grip winning, effort, steps). Returns the events in order."""
    events = []
    for grip, effort, steps in parts:
        for _ in range(steps):
            event = c.step(probs(grip), effort)["event"]
            if event:
                events.append(event)
    return events


SHORT = ("fist", 0.5, 4)
PAUSE = ("rest", 0.0, 4)
GAP = ("rest", 0.0, 14)


def test_trigger_clench_patterns_pick_the_grip():
    c = make(mode="trigger")
    assert run(c, ("fist", 0.5, 13)) == [] and c.state == "idle"
    assert run(c, ("fist", 0.5, 1)) == ["start"] and c.grip == "fist"
    for count, grip in ((1, "pinch"), (2, "tripod"), (3, "key")):
        c = make(mode="trigger")
        assert run(c, *[SHORT, PAUSE] * count) == [] and c.pulses == count
        assert run(c, GAP) == ["start"] and c.grip == grip and c.closure == 0
    # Four clenches pick nothing
    c = make(mode="trigger")
    assert run(c, *[SHORT, PAUSE] * 4, GAP) == [] and c.state == "idle" and c.pulses == 0


def test_trigger_point_comes_from_the_classifier():
    c = make(mode="trigger", vote_n=3)
    assert run(c, ("point", 0.5, 3)) == ["start"] and c.grip == "point"


def test_trigger_squeeze_closes_relax_holds_open_opens():
    c = make(mode="trigger")
    run(c, ("fist", 0.5, 14))
    closed = c.closure
    run(c, ("fist", 0.5, 4))
    assert c.closure > closed
    closed = c.closure
    run(c, ("rest", 0.05, 10))
    assert c.closure == closed
    run(c, ("open", 0.5, 2))
    assert c.closure < closed and c.state == "active"


def test_trigger_double_open_flick_goes_back():
    c = make(mode="trigger", release_with="open")
    run(c, ("fist", 0.5, 14))
    # One flick only opens a little, a one window drop inside a flick isn't a second one
    assert run(c, ("open", 0.5, 3), ("rest", 0.5, 1), ("open", 0.5, 2), ("rest", 0.0, 30)) == []
    assert c.state == "active"
    assert run(c, ("open", 0.5, 3), ("rest", 0.0, 4), ("open", 0.5, 3)) == ["release"]
    assert c.state == "idle" and c.closure == 0
    # The flicks didn't count as clenches
    run(c, ("rest", 0.0, 20))
    assert c.state == "idle" and c.pulses == 0


def test_trigger_flicks_too_far_apart_do_nothing():
    c = make(mode="trigger", double_s=0.5, release_with="open")
    run(c, ("fist", 0.5, 14))
    assert run(c, ("open", 0.5, 2), ("rest", 0.0, 12), ("open", 0.5, 2)) == []
    assert c.state == "active"


def test_trigger_double_point_goes_back_and_open_only_opens():
    c = make(mode="trigger")
    run(c, ("fist", 0.5, 14))
    # With point as the release, opening twice only opens the hand
    assert run(c, ("open", 0.5, 3), ("rest", 0.0, 4), ("open", 0.5, 3)) == [] and c.state == "active"
    closed = c.closure
    # A point flick neither closes nor opens
    run(c, ("point", 0.5, 3), ("rest", 0.0, 30))
    assert c.closure == closed and c.state == "active"
    assert run(c, ("point", 0.5, 3), ("rest", 0.0, 4), ("point", 0.5, 3)) == ["release"]
    # The point still held after the release doesn't pick point, it has to drop out first
    assert run(c, ("point", 0.5, 10)) == [] and c.state == "idle" and c.pulses == 0
    assert run(c, ("rest", 0.0, 2), ("point", 0.5, 3)) == ["start"] and c.grip == "point"


def test_trigger_still_gate_ignores_clenches_while_moving():
    for gate, expected in ((True, []), (False, ["start"])):
        c = make(mode="trigger", still_gate=gate)
        events = []
        for grip, effort, steps in (SHORT, PAUSE, GAP):
            for _ in range(steps):
                event = c.step(probs(grip), effort, moving=True)["event"]
                if event:
                    events.append(event)
        assert events == expected
    c = make(mode="trigger", still_gate=True, vote_n=3)
    for _ in range(5):
        assert c.step(probs("point"), 0.5, moving=True)["event"] is None
    # Still again, the same clench counts
    assert run(c, ("rest", 0.0, 2), SHORT, PAUSE, GAP) == ["start"] and c.grip == "pinch"


def run_moving(c, *parts):
    events = []
    for grip, effort, steps in parts:
        for _ in range(steps):
            event = c.step(probs(grip), effort, moving=True)["event"]
            if event:
                events.append(event)
    return events


@pytest.mark.parametrize("mode", ["lock", "blend", "trigger", "rules"])
def test_still_gate_freezes_grip_changes_in_every_mode(mode):
    pick = [("fist", 0.5, 30)]
    letting_go = [("rest", 0.0, 40), ("point", 0.0, 3), ("rest", 0.0, 4), ("point", 0.0, 3), ("rest", 0.0, 40)]
    c = make(mode=mode)
    assert run_moving(c, *pick) == [] and c.grip is None
    assert run(c, ("rest", 0.0, 20), *pick) == ["start"] and c.grip == "fist"
    closure = c.closure
    run_moving(c, ("fist", 0.9, 10))
    assert c.closure > closure
    assert run_moving(c, *letting_go) == [] and c.grip == "fist"
    # A held rule's trigger staying on while moving and holding
    run_moving(c, ("open", 0.0, 20))
    run(c, ("fist", 0.5, 20))
    assert "release" in run(c, *letting_go)
    c = make(mode=mode, still_gate=False)
    assert run_moving(c, *pick) == ["start"]


def test_trigger_pinch_clenches_moves_the_count():
    for count, grip in ((1, None), (2, "pinch"), (3, "tripod"), (4, "key"), (5, None)):
        c = make(mode="trigger", pinch_clenches=2)
        run(c, *[SHORT, PAUSE] * count, GAP)
        assert c.grip == grip


def test_still_limit_and_movement():
    rng = np.random.default_rng(0)
    rate = 500
    still = rng.normal(0, 0.01, (3, 20 * rate))
    limit = still_limit(still, [(0, 10 * rate), (12 * rate, 20 * rate)], rate)
    assert movement(still[:, :250]) < limit
    assert movement(rng.normal(0, 0.1, (3, 250))) > limit
    assert still_limit(still, [], rate) == float("inf")


def rules(**params):
    return make(mode="rules", **params)


def test_rules_default_mapping_picks_like_trigger_mode():
    c = rules()
    assert run(c, ("fist", 0.5, 13)) == [] and c.state == "idle"
    assert run(c, ("fist", 0.5, 1)) == ["start"] and c.grip == "fist"
    for count, grip in ((1, "pinch"), (2, "tripod")):
        c = rules()
        assert run(c, *[SHORT, PAUSE] * count) == [] and c.state == "idle"
        assert run(c, GAP) == ["start"] and c.grip == grip and c.closure == 0
    # 3 is the highest count any clench rule asks for, so it fires without waiting for the pause
    c = rules()
    assert run(c, *[SHORT, PAUSE] * 3) == ["start"] and c.grip == "key"
    c = rules()
    assert run(c, ("point", 0.5, 8)) == ["start"] and c.grip == "point"


def test_rules_hold_squeeze_open_and_release():
    c = rules()
    run(c, ("fist", 0.5, 14))
    closed = c.closure
    run(c, ("rest", 0.5, 4))
    assert c.closure > closed
    closed = c.closure
    run(c, ("rest", 0.05, 10))
    assert c.closure == closed
    run(c, ("open", 0.5, 2))
    assert c.closure < closed and c.state == "active"
    # One point flick does nothing, a one window drop inside a flick isn't a second one, two flicks release
    assert run(c, ("point", 0.5, 3), ("rest", 0.0, 1), ("point", 0.5, 2), ("rest", 0.0, 20)) == []
    assert run(c, ("point", 0.5, 3), ("rest", 0.0, 4), ("point", 0.5, 3)) == ["release"]
    assert c.state == "idle" and c.closure == 0


def test_rules_never_switch_grips_while_holding():
    c = rules()
    run(c, ("fist", 0.5, 14), ("rest", 0.0, 4))
    assert run(c, SHORT, PAUSE, GAP, ("point", 0.5, 10), ("rest", 0.0, 4)) == []
    assert c.grip == "fist"


def test_rules_on_sign_classes_and_library_poses():
    from gestures import LIBRARY
    poses = dict(POSES, cylinder=LIBRARY["cylinder"]["angles"])
    c = Controller({**BASE, "mode": "rules"}, GESTURE_SET, poses)
    c.set_rules({"relaxed": [{"trigger": "little_out", "how": "held", "value": 0.2, "action": "cylinder"}],
                 "holding": [{"trigger": "two_point", "how": "repeated", "value": 2, "action": "release"}]})
    sign = lambda name: {name: 0.9, "rest": 0.1}
    events = [c.step(sign("little_out"), 0.3)["event"] for _ in range(4)]
    assert events.count("start") == 1 and c.grip == "cylinder"
    for name, steps in (("rest", 4), ("two_point", 3), ("rest", 4), ("two_point", 3)):
        events = [c.step(sign(name), 0.0)["event"] for _ in range(steps)]
    assert "release" in events and c.state == "idle"


def test_rules_open_from_0_s_still_counts_flicks():
    def holding():
        c = rules()
        c.set_rules({"relaxed": [{"trigger": "clench", "how": "held", "value": 0.7, "action": "fist"}],
                     "holding": [{"trigger": "point", "how": "repeated", "value": 2, "action": "release"},
                                 {"trigger": "point", "how": "held", "value": 0.0, "action": "open"}]})
        run(c, ("fist", 0.5, 14), ("rest", 0.0, 4))
        c.closure = 0.8
        return c
    # Opens on the first step, and the flick that did it counts towards the release
    c = holding()
    run(c, ("point", 0.1, 1))
    assert c.closure < 0.8
    run(c, ("point", 0.1, 3), ("rest", 0.0, 4))
    assert c.state == "active"
    assert run(c, ("point", 0.1, 1)) == ["release"] and c.state == "idle"
    # A long hold only opens, it isn't the first of two
    c = holding()
    run(c, ("point", 0.1, 10), ("rest", 0.0, 4))
    opened = c.closure
    assert opened < 0.8
    assert run(c, ("point", 0.1, 4), ("rest", 0.0, 20)) == [] and c.state == "active"


def test_rules_close_action_closes_while_its_trigger_stays_on():
    c = rules()
    c.set_rules({"relaxed": [{"trigger": "clench", "how": "held", "value": 0.7, "action": "fist"}],
                 "holding": [{"trigger": "point", "how": "held", "value": 0.0, "action": "close"}]})
    run(c, ("fist", 0.5, 14), ("rest", 0.0, 4))
    closed = c.closure
    # Held 0 s acts on the first step: the hand closes while point stays on, even with no effort above the hold level
    run(c, ("point", 0.05, 1))
    assert c.closure > closed
    closed = c.closure
    run(c, ("point", 0.05, 5))
    assert c.closure > closed
    closed = c.closure
    run(c, ("rest", 0.05, 5))
    assert c.closure == closed


def test_rules_clench_with_a_rule_class_on_is_that_class():
    c = rules()
    # Opening is a rule's class, so the effort that comes with it is not a clench
    assert run(c, ("open", 0.5, 4), PAUSE, GAP) == [] and c.state == "idle"


def test_rules_wider_and_narrower_tweak_the_held_grip():
    c = rules()
    c.set_rules({"relaxed": [{"trigger": "pinch", "how": "held", "value": 0.0, "action": "pinch"}],
                 "holding": [{"trigger": "tripod", "how": "held", "value": 0.5, "action": "wider"},
                             {"trigger": "key", "how": "held", "value": 0.5, "action": "narrower"}]})
    assert run(c, ("pinch", 0.0, 1)) == ["start"] and c.grip == "pinch"
    run(c, ("rest", 0.0, 4), ("tripod", 0.0, 10))
    assert 0 < c.shape < 1
    run(c, ("tripod", 0.0, 60))
    assert c.shape == 1.0
    # Stays when the trigger goes off, the pose sits SHAPE_SPAN of the way to open
    run(c, ("rest", 0.0, 10))
    assert c.shape == 1.0
    from control import SHAPE_SPAN
    pinch, open_ = np.array(POSES["pinch"]), np.array(POSES["open"])
    assert np.allclose(c._shaped(pinch), pinch + SHAPE_SPAN * (open_ - pinch))
    run(c, ("key", 0.0, 100))
    assert c.shape == -1.0
    # Not while the arm moves
    run_moving(c, ("tripod", 0.0, 30))
    assert c.shape == -1.0


def test_rules_still_gate():
    c = rules(still_gate=True)
    for _ in range(20):
        assert c.step(probs("fist"), 0.5, moving=True)["event"] is None
    assert c.state == "idle"


def test_rules_are_checked():
    from control import check_rules, rules_for
    good = [{"trigger": "clench", "how": "repeated", "value": 2, "action": "pinch"}]
    check_rules(good, POSES)
    for bad in ([dict(good[0], action="nothing")], [dict(good[0], how="twice")], [dict(good[0], value=0)],
                [dict(good[0], value=1.5)], [dict(good[0], how="held", value=9)], good + good,
                [dict(good[0], how="held", value=0.5), dict(good[0], how="held", value=1.0)],
                [dict(good[0], trigger="")]):
        with pytest.raises(ValueError):
            check_rules(bad, POSES)
    # Either list takes any rule
    check_rules({"relaxed": [dict(good[0], action="release")], "holding": good}, POSES)
    triggers = lambda rules: {s: {r["trigger"] for r in rules[s]} for s in rules}
    assert triggers(rules_for(list(GESTURE_SET))) == {"relaxed": {"clench", "point"}, "holding": {"open", "point"}}
    # Sign models get the sign default, no clench; a model without open gets no open rule
    assert triggers(rules_for(["open", "two_point", "little_out", "move_thumb_abd", "notsign", "rest"])) == {
        "relaxed": {"two_point", "little_out", "move_thumb_abd"},
        "holding": {"two_point", "little_out", "move_thumb_abd"}}
    assert triggers(rules_for(["two_point", "little_out", "rest"])) == {"relaxed": {"two_point", "little_out"},
                                                                        "holding": {"two_point", "little_out"}}


def test_rules_saved_as_one_list_split_by_action():
    from control import split_rules
    old = [{"trigger": "point", "how": "held", "value": 0.4, "action": "point"},
           {"trigger": "point", "how": "repeated", "value": 2, "action": "release"},
           {"trigger": "open", "how": "held", "value": 0.0, "action": "open"}]
    rules = split_rules(old)
    assert [r["action"] for r in rules["relaxed"]] == ["point"]
    assert [r["action"] for r in rules["holding"]] == ["release", "open"]


def test_rules_one_trigger_held_in_both_lists():
    c = rules()
    # Open held 0 s while holding must not stop a longer open hold from picking a pose while relaxed
    c.set_rules({"relaxed": [{"trigger": "open", "how": "held", "value": 0.7, "action": "fist"}],
                 "holding": [{"trigger": "open", "how": "held", "value": 0.0, "action": "open"}]})
    assert run(c, ("open", 0.05, 10)) == [] and c.state == "idle"
    assert run(c, ("open", 0.05, 5)) == ["start"] and c.grip == "fist"
    run(c, ("rest", 0.5, 10))
    closed = c.closure
    run(c, ("open", 0.05, 1))
    assert c.closure < closed and c.state == "active"


def test_rules_pose_while_holding_switches_at_the_same_closure():
    c = rules()
    c.set_rules({"relaxed": [{"trigger": "point", "how": "held", "value": 0.4, "action": "point"}],
                 "holding": [{"trigger": "pinch", "how": "held", "value": 0.2, "action": "tripod"}]})
    run(c, ("point", 0.5, 8), ("rest", 0.5, 10))
    closed = c.closure
    assert c.grip == "point" and closed > 0
    assert run(c, ("pinch", 0.0, 4)) == ["start"] and c.grip == "tripod" and c.closure == closed


def test_rules_higher_in_the_list_wins():
    for first, second in (("pinch", "key"), ("key", "pinch")):
        c = rules()
        c.set_rules({"relaxed": [{"trigger": "point", "how": "held", "value": 0.0, "action": first},
                                 {"trigger": "open", "how": "held", "value": 0.0, "action": second}],
                     "holding": []})
        c.step({"open": 0.9, "point": 0.9}, 0.0)
        assert c.grip == first


def test_rules_lock_freezes_the_hand_until_unlocked():
    holding = [{"trigger": "open", "how": "held", "value": 0.0, "action": "open"},
               {"trigger": "point", "how": "repeated", "value": 2, "action": "release"},
               {"trigger": "pinch", "how": "held", "value": 0.2, "action": "tripod"},
               {"trigger": "key", "how": "held", "value": 0.2, "action": "lock"}]
    c = rules()
    c.set_rules({"relaxed": [{"trigger": "clench", "how": "held", "value": 0.7, "action": "fist"}], "holding": holding})
    run(c, ("fist", 0.5, 14), ("rest", 0.0, 4))
    assert run(c, ("key", 0.0, 4)) == ["lock"] and c.locked
    closed = c.closure
    # Squeezing, opening, a pose and the release pattern all do nothing while locked
    assert run(c, ("rest", 0.0, 4), ("rest", 0.6, 10), ("open", 0.5, 6), ("pinch", 0.0, 6), ("rest", 0.0, 4),
               ("point", 0.5, 3), ("rest", 0.0, 4), ("point", 0.5, 3), ("rest", 0.0, 4)) == []
    assert c.grip == "fist" and c.closure == closed and c.state == "active"
    # The same trigger unlocks, then squeezing closes again
    assert run(c, ("key", 0.0, 4)) == ["unlock"] and not c.locked
    run(c, ("rest", 0.0, 4), ("rest", 0.6, 4))
    assert c.closure > closed
    # A separate unlock rule
    c.set_rules({"relaxed": [{"trigger": "clench", "how": "held", "value": 0.7, "action": "fist"}],
                 "holding": [{"trigger": "key", "how": "held", "value": 0.2, "action": "lock"},
                             {"trigger": "point", "how": "held", "value": 0.2, "action": "unlock"}]})
    assert run(c, ("point", 0.0, 4), ("rest", 0.0, 4), ("key", 0.0, 4), ("rest", 0.0, 4)) == ["lock"]
    assert run(c, ("point", 0.0, 4)) == ["unlock"] and not c.locked


def test_rules_lock_while_relaxed_stops_picks_until_unlocked():
    c = rules()
    c.set_rules({"relaxed": [{"trigger": "point", "how": "held", "value": 0.2, "action": "point"},
                             {"trigger": "key", "how": "repeated", "value": 2, "action": "lock"}],
                 "holding": []})
    assert run(c, ("key", 0.0, 3), ("rest", 0.0, 4), ("key", 0.0, 3), ("rest", 0.0, 16)) == ["lock"] and c.locked
    # The pose's sign picks nothing while locked
    assert run(c, ("point", 0.0, 8), ("rest", 0.0, 4)) == [] and c.state == "idle"
    assert run(c, ("key", 0.0, 3), ("rest", 0.0, 4), ("key", 0.0, 3), ("rest", 0.0, 16)) == ["unlock"]
    assert run(c, ("point", 0.0, 8)) == ["start"] and c.grip == "point"


def test_simulated_model_drives_the_control_layer():
    import time
    import tools
    control = tools.Control(None)
    control.set_params({"mode": "blend"})
    control.prepare_sim()
    predictor = tools.Predictor(None)
    predictor.simulate(GESTURE_SET, control)
    try:
        with pytest.raises(ValueError):
            predictor.set_sim({"label": "not_a_class"})
        predictor.set_sim({"label": "fist", "sure": 0.95, "effort": 0.8})
        time.sleep(0.6)
        assert predictor.state["probs"]["fist"] == 0.95 and predictor.state["simulated"]
        assert control.state["grip"] == "fist" and control.state["closure"] > 0
        assert control.state["effort"] == 0.8 and control.state["step"] > 5
    finally:
        predictor.stop()
        predictor.join(2)
    assert not predictor.state["running"]


def test_control_run_is_logged(tmp_path):
    """A run's log has the settings, every step's inputs, the events and the user's marks, and ends when it stops."""
    import json
    import time
    import tools
    control = tools.Control(None, log_dir=tmp_path)
    control.set_params({"mode": "lock"})
    control.prepare_sim()
    predictor = tools.Predictor(None)
    predictor.simulate(GESTURE_SET, control)
    try:
        predictor.set_sim({"label": "fist", "sure": 0.95, "effort": 0.8})
        time.sleep(1.0)
        control.mark("wrong")
        control.set_params({"gain": 2.0})
    finally:
        predictor.stop()
        predictor.join(2)
    rows = [json.loads(line) for line in (tmp_path / control.state["log"]).open()]
    assert rows[0]["model"] == "simulated model" and rows[0]["params"]["mode"] == "lock"
    assert rows[1]["classes"] == GESTURE_SET
    steps = [r for r in rows if "p" in r]
    assert len(steps) > 5 and steps[-1]["e"] == 0.8 and len(steps[-1]["p"]) == len(GESTURE_SET)
    assert any(r.get("event") == "start" and r["grip"] == "fist" for r in rows)
    assert any(r.get("mark") == "wrong" and r["after"]["event"] == "start" for r in rows)
    assert any(r.get("params") == {"gain": 2.0} for r in rows)
    assert rows[-1].get("end") and control.state["marks"] == 1
    # Without a log folder nothing is written and marks still count
    quiet = tools.Control(None)
    quiet.prepare_sim()
    quiet.begin_log("x")
    quiet.mark("missed")
    assert quiet.state["log"] is None and quiet.state["marks"] == 1


def test_counted_clenches_for_haptic_ticks():
    """Each short clench counted towards a pattern is flagged once, so the selection haptics can tick for it."""
    for mode in ("trigger", "rules"):
        c = make(mode=mode)
        flags = [c.step(probs("rest"), e)["counted"] for grip, e, n in [SHORT, PAUSE] * 2 for _ in range(n)]
        assert sum(flags) == 2


def test_selection_haptics_follow_control_events():
    import tools

    class FakeHaptics:
        state = {"running": True, "mode": "combined"}
        cues = []

        def cue(self, kind, grip=None, haptic="auto"):
            self.cues.append((kind, grip))

    haptics = FakeHaptics()
    control = tools.Control(None, haptics)
    control.set_params({"mode": "rules"})
    control.prepare_sim()
    for grip, e, n in [SHORT, PAUSE, SHORT, PAUSE, GAP]:
        for _ in range(n):
            control.advance(probs("rest"), e, 0.05)
    # Counted clenches play nothing, only the confirmed pick does
    assert haptics.cues == [("start", "tripod")]
    # The System tab's effort mode leaves the outputs to the channels, no patterns
    haptics.cues.clear()
    haptics.state = {"running": True, "mode": "effort"}
    control.prepare_sim()
    for grip, e, n in [SHORT, PAUSE, GAP]:
        for _ in range(n):
            control.advance(probs("rest"), e, 0.05)
    assert haptics.cues == []


def test_rules_report_the_fired_rules_haptic():
    from gestures import LIBRARY
    poses = dict(POSES, cylinder=LIBRARY["cylinder"]["angles"])
    c = Controller({**BASE, "mode": "rules"}, GESTURE_SET, poses)
    c.set_rules({"relaxed": [{"trigger": "little_out", "how": "held", "value": 0.2, "action": "cylinder",
                              "haptic": "LL"}],
                 "holding": [{"trigger": "two_point", "how": "repeated", "value": 2, "action": "release"}]})
    sign = lambda name: {name: 0.9, "rest": 0.1}
    outs = [c.step(sign("little_out"), 0.3) for _ in range(4)]
    assert [o["haptic"] for o in outs if o["event"] == "start"] == [buzz("LL")]
    for name, steps in (("rest", 4), ("two_point", 3), ("rest", 4), ("two_point", 3)):
        outs = [c.step(sign(name), 0.0) for _ in range(steps)]
    # A rule saved without a haptic plays what its action played before, the fade for release
    assert [o["haptic"] for o in outs if o["event"] == "release"] == [FADE]


def test_check_rules_refuses_an_unknown_haptic():
    from control import check_rules
    rule = {"trigger": "clench", "how": "held", "value": 0.5, "action": "fist"}
    check_rules({"relaxed": [dict(rule, haptic="SS")], "holding": []}, POSES)
    with pytest.raises(ValueError):
        check_rules({"relaxed": [dict(rule, haptic="buzz")], "holding": []}, POSES)
    check_rules({"relaxed": [dict(rule, haptic={"pattern": "buzz", "pulses": [[300, 100], [100, 0]], "strength": 60})],
                 "holding": []}, POSES)
    for bad in ({"pattern": "buzz", "pulses": [], "strength": 100}, {"pattern": "buzz", "pulses": [[20, 0]], "strength": 100},
                dict(FADE, ms=50), dict(SWEEP, direction="sideways"), dict(SWEEP, strength=0), {"pattern": "wobble"}):
        with pytest.raises(ValueError):
            check_rules({"relaxed": [dict(rule, haptic=bad)], "holding": []}, POSES)



def test_rules_without_a_haptic_get_their_old_pattern():
    from control import rules_for, split_rules
    rules = split_rules({"relaxed": [{"trigger": "clench", "how": "held", "value": 0.7, "action": "fist"},
                                     {"trigger": "point", "how": "held", "value": 0.4, "action": "cylinder"}],
                         "holding": [{"trigger": "point", "how": "repeated", "value": 2, "action": "release"},
                                     {"trigger": "open", "how": "held", "value": 0, "action": "open"},
                                     {"trigger": "clench", "how": "repeated", "value": 3, "action": "lock"},
                                     {"trigger": "clench", "how": "repeated", "value": 2, "action": "release",
                                      "haptic": "SS"}]})
    assert [r["haptic"] for r in rules["relaxed"]] == [buzz("L"), buzz("LS")]
    assert [r["haptic"] for r in rules["holding"]] == [FADE, {"pattern": "none"}, {"pattern": "default"}, buzz("SS")]
    assert all(r["haptic"]["pattern"] != "default" or r["action"] in ("lock", "unlock")
               for s in ("relaxed", "holding") for r in rules_for(GESTURE_SET)[s])


SIGNS = ["rest", "open", "two_point", "little_out", "move_thumb_abd", "notsign"]


def sign_run(c, *parts, moving=False):
    """parts: (sign on, effort, steps). Returns the events in order."""
    events = []
    for sign, effort, steps in parts:
        p = {s: 0.02 for s in SIGNS}
        p[sign] = 0.9
        for _ in range(steps):
            event = c.step(p, effort, moving=moving)["event"]
            if event:
                events.append(event)
    return events


def signs_mapping(**params):
    from control import SIGN_RULES
    c = rules(**params)
    c.set_rules(SIGN_RULES)
    return c


def two_flicks(sign):
    return [(sign, 0.0, 4), ("rest", 0.0, 4), (sign, 0.0, 4), ("rest", 0.0, 20)]


def test_sign_rules_long_hold_with_a_dip_is_not_two_flicks():
    # A long thumb out hold with a one window drop isn't a double flick, two real flicks still lock
    c = signs_mapping()
    assert sign_run(c, ("move_thumb_abd", 0.0, 20), ("rest", 0.0, 4), ("move_thumb_abd", 0.0, 20),
                    ("rest", 0.0, 20)) == [] and not c.locked
    assert sign_run(c, *two_flicks("move_thumb_abd")) == ["lock"]


def test_rules_smoothing_fills_a_short_partial_drop():
    c = signs_mapping(rules_smooth_s=0.05, threshold=0.7)
    on, dip, off = ({s: 0.02 for s in SIGNS} for _ in range(3))
    on["move_thumb_abd"], dip["move_thumb_abd"] = 0.95, 0.6
    flick = [on] * 4 + [dip] * 3 + [on] * 4 + [off] * 20
    assert [e for p in flick if (e := c.step(p, 0.0)["event"])] == []
    c = signs_mapping(rules_smooth_s=0.0, threshold=0.7)
    assert [e for p in flick if (e := c.step(p, 0.0)["event"])] == ["lock"]
    # Two real flicks of 0.2 s still lock with it
    c = signs_mapping(rules_smooth_s=0.05, threshold=0.7)
    assert [e for p in [on] * 4 + [off] * 4 + [on] * 4 + [off] * 20 if (e := c.step(p, 0.0)["event"])] == ["lock"]


def test_held_0_s_event_with_a_repeat_on_the_same_trigger_is_refused():
    repeat = {"trigger": "two_point", "how": "repeated", "value": 2, "action": "release"}
    for action in ("fist", "lock", "release"):
        held = {"trigger": "two_point", "how": "held", "value": 0.0, "action": action}
        with pytest.raises(ValueError):
            check_rules({"holding": [held, dict(repeat, action="lock" if action == "release" else "release")]}, POSES)
        check_rules({"holding": [dict(held, value=0.4), repeat if action != "release" else dict(repeat, action="lock")]}, POSES)
    # Open and close share a trigger with a repeat, as in protocol-f-default
    check_rules({"holding": [dict(repeat), {"trigger": "two_point", "how": "held", "value": 0.0, "action": "open"}]}, POSES)


def test_sign_rules_are_protocol_f_default():
    c = signs_mapping()
    assert sign_run(c, ("two_point", 0.0, 12), ("rest", 0.0, 6)) == ["start"] and c.grip == "point"
    c = signs_mapping()
    assert sign_run(c, *two_flicks("two_point")) == ["start"] and c.grip == "tripod"
    c = signs_mapping()
    assert sign_run(c, *two_flicks("little_out")) == ["start"] and c.grip == "key"
    c = signs_mapping()
    assert sign_run(c, *two_flicks("move_thumb_abd")) == ["lock"] and c.locked
    with pytest.raises(ValueError):
        check_rules({"relaxed": [{"trigger": "notsign", "how": "held", "value": 0.5, "action": "fist"}]}, POSES)


def test_sign_rules_pick_and_close_are_one_hold():
    # Noah, 2026-11-30: little out held picks fist and, held on, goes straight on closing it
    c = signs_mapping()
    assert sign_run(c, ("little_out", 0.0, 30)) == ["start"] and c.grip == "fist"
    assert c.closure > 0 and c.shape == 0.0


def test_sign_rules_wider_and_lock_share_thumb_out():
    c = signs_mapping()
    sign_run(c, ("little_out", 0.0, 12), ("rest", 0.0, 6))
    # A long thumb hold widens, one flick after it isn't a double, nothing locks
    assert sign_run(c, ("move_thumb_abd", 0.0, 30), ("rest", 0.0, 4), ("move_thumb_abd", 0.0, 4),
                    ("rest", 0.0, 20)) == [] and c.shape > 0 and not c.locked
    # Two flicks lock and don't widen (each under the 0.5 s held time)
    shape = c.shape
    assert sign_run(c, *two_flicks("move_thumb_abd")) == ["lock"] and c.locked and c.shape == shape
    # Locked, holding thumb out doesn't widen
    sign_run(c, ("move_thumb_abd", 0.0, 30), ("rest", 0.0, 20))
    assert c.shape == shape
    assert sign_run(c, *two_flicks("move_thumb_abd")) == ["unlock"]


def test_sign_rules_tweak_does_not_close_and_release_still_works():
    c = signs_mapping()
    sign_run(c, ("little_out", 0.0, 12), ("rest", 0.0, 6))
    sign_run(c, ("rest", 0.5, 10))
    closure = c.closure
    # Effort while thumb out is on belongs to the sign, the closure stays
    sign_run(c, ("move_thumb_abd", 0.9, 30))
    assert c.closure == closure and c.shape > 0
    assert sign_run(c, ("rest", 0.0, 6), *two_flicks("two_point")) == ["release"]
    assert sign_run(c, ("little_out", 0.0, 12)) == ["start"] and c.shape == 0.0


def test_sign_rules_open_close_after_a_tweak_keep_the_shape():
    c = signs_mapping()
    sign_run(c, ("little_out", 0.0, 12), ("rest", 0.0, 6), ("little_out", 0.0, 20), ("rest", 0.0, 6),
             ("move_thumb_abd", 0.0, 30), ("rest", 0.0, 6))
    shape, closure = c.shape, c.closure
    assert shape > 0 and closure > 0
    sign_run(c, ("two_point", 0.3, 10))
    assert c.closure < closure and c.shape == shape and c.grip == "fist"


def test_sign_rules_moving_drops_picks_flicks_and_tweaks_and_nothing_fires_late():
    c = signs_mapping()
    # A hold that reached its time while moving doesn't fire when the arm stops with it still on
    assert sign_run(c, ("little_out", 0.0, 20), moving=True) == []
    assert sign_run(c, ("little_out", 0.0, 20)) == [] and c.state == "idle"
    sign_run(c, ("rest", 0.0, 6), ("little_out", 0.0, 12), ("rest", 0.0, 6))
    assert c.grip == "fist"
    # One two point flick while moving and one after it isn't a double
    sign_run(c, ("two_point", 0.0, 4), ("rest", 0.0, 4), moving=True)
    assert sign_run(c, ("two_point", 0.0, 4), ("rest", 0.0, 20)) == [] and c.grip == "fist"
    # No lock and no widening while moving
    assert sign_run(c, *two_flicks("move_thumb_abd"), moving=True) == [] and not c.locked
    sign_run(c, ("move_thumb_abd", 0.0, 30), moving=True)
    assert c.shape == 0.0
    # Close and open still work while moving
    sign_run(c, ("rest", 0.0, 6), ("little_out", 0.0, 20), moving=True)
    closure = c.closure
    assert closure > 0
    sign_run(c, ("rest", 0.0, 6), ("two_point", 0.3, 10), moving=True)
    assert c.closure < closure and c.grip == "fist"
