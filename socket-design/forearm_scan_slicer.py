"""
Forearm scan slicer

Two modes, selectable in the GUI:

1. Dense raw points (original behavior)
   Slices a 3D scan mesh (STL) into cross-section curves at regular
   intervals along one axis, resamples each curve to a fixed point count,
   smooths along the length to remove per-slice mesh noise, and exports a
   CSV of (station, x, y, z) points -- one row per resampled point, many
   points per station.

2. Superellipse fit (new)
   Fits an actual superellipse -- center (cx, cy), major/minor axis
   lengths (a, b), tilt angle, and exponent n -- to the cross-section at
   a small, user-chosen set of stations (e.g. 20/40/60/80/100% of the
   scan's length, matching how forearm anthropometry studies report
   ellipse parameters). Exports one row per station: the six fitted
   parameters plus a fit-quality (RMSE) column. This is the format meant
   to drive the companion Onshape superellipse FeatureScript feature
   directly -- one row per loft control section.

   Optional clearance offsets (superellipse mode): with "Also write
   clearance offsets" on, a SECOND CSV (<name>_clearance.csv) is written
   next to the main one. For each station it holds how much the fitted
   profile has to grow so no scan point sits outside it, with at least the
   set clearance (0 = touching the scan, never clipping). Each station is
   checked against every slice of the scan over its stretch (halfway to the
   next station each side; the end stations reach the end of the scan), so
   the loft can't clip the scan between stations and a slanted end cut can't
   shrink an end station. Slices are centred exactly like the fitter's. The main
   CSV is unchanged; the Onshape feature reads the clearance CSV through its
   optional "Add clearance offsets from a second CSV" setting.

3. Adapt general stations to another scan (new)
   Two inputs: a general stations CSV (your standard shell, e.g. made in
   superellipse mode from one forearm) and another person's scan. Writes an
   offsets CSV in the same format as the clearance CSV, for the Onshape
   feature's "Add clearance offsets from a second CSV" option: the station
   table stays the general shell, and the offsets grow or shrink each station
   so it fits the new scan with the set clearance. Stations are matched by
   % of length (station_pct), so a longer or shorter arm still lines up.
   Like the clearance offsets, each station is sized against every slice of
   the new scan over its stretch, not just the one at its height.
   The new scan's roll (rotation about its long axis) is searched so the
   general shapes line up with it before sizing. Growth can be equal,
   scale, or independent (major and minor sized separately, smallest
   profile that still clears the scan).

   Patient fit (superellipse mode) can take the general stations CSV too: it
   uses the same percentages and roll search, then optimises every station's
   centre, axes, tilt and exponent together for the smallest gap around the
   scan, at the scan's own length (fit_patient_tight). Its CSV goes into the
   Onshape feature's automated sculpting mode, the general CSV stays in the
   table.

Optional auto-align (all modes): with "Auto-align scan" on, the scan is
rotated before slicing so that
   - its long axis (area-weighted PCA) lies along Z,
   - the narrower end (wrist / distal) points to +Z, the wider (elbow) end
     sits at z = 0,
   - the cross-section's width (major axis of the middle of the forearm) lies
     along X, with a repeatable sign (can still come out 180 deg about Z on
     scans that are nearly symmetric front-to-back),
and centred on the Z axis. Stray bits (any body other than the largest) are
dropped first. If the scan includes a hand (it narrows at the wrist, then
widens again), the axes are worked out from the forearm alone and the scan is
cut at the wrist, so station percentages cover the forearm only. The aligned scan is saved as <name>_aligned.stl next to the
CSV: import THAT into Onshape so the scan, the stations and the clearance
offsets share one frame. Slicing then always runs along Z.

Both modes share the same mesh-loading and cross-section-extraction code.

Dependencies (install with pip):
    pip install trimesh numpy scipy mapbox-earcut

tkinter ships with most Python installs on Windows/Mac. On Linux, if it's
missing, install it via your package manager (e.g. sudo apt install python3-tk).

IMPORTANT LIMITATION: without auto-align, this assumes the limb's long axis
is already aligned to one of the world axes (x, y, or z) in your scan file.
Auto-align handles tilted scans, but it still slices straight along one axis
(no curved centreline).
"""

import os
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
import threading

import numpy as np
from scipy.signal import savgol_filter
from scipy.optimize import least_squares
import trimesh


# ---------------------------------------------------------------------------
# Shared mesh / cross-section extraction
# ---------------------------------------------------------------------------

def load_mesh(mesh_path, progress_callback=None):
    mesh = trimesh.load(mesh_path, force="mesh")
    if not mesh.is_watertight and progress_callback:
        progress_callback(
            "Warning: mesh is not watertight; some sections may be incomplete "
            "or noisy. Consider repairing the mesh first if this causes issues."
        )
    return mesh


def get_axis_bounds(mesh, axis):
    axis_map = {"x": 0, "y": 1, "z": 2}
    axis_idx = axis_map[axis]
    bounds_min = mesh.bounds[0][axis_idx]
    bounds_max = mesh.bounds[1][axis_idx]
    return axis_idx, bounds_min, bounds_max


def section_at_position(mesh, axis_idx, pos):
    """Cuts mesh at the given position along axis_idx and returns the
    largest closed loop of 2D points found there (as an (N, 2) array), or
    None if no usable section exists at that position.
    """
    plane_origin = [0, 0, 0]
    plane_origin[axis_idx] = pos
    plane_normal = [0, 0, 0]
    plane_normal[axis_idx] = 1

    section = mesh.section(plane_origin=plane_origin, plane_normal=plane_normal)
    if section is None:
        return None

    section_2d, _transform = section.to_planar()

    best_loop = None
    best_area = -1
    for entity_points in section_2d.discrete:
        pts = np.array(entity_points)
        area = 0.5 * abs(
            np.dot(pts[:, 0], np.roll(pts[:, 1], 1))
            - np.dot(pts[:, 1], np.roll(pts[:, 0], 1))
        )
        if area > best_area:
            best_area = area
            best_loop = pts

    return best_loop


# ---------------------------------------------------------------------------
# Auto-align (optional)
# ---------------------------------------------------------------------------

def _keep_largest_body(mesh, progress_callback=None):
    bodies = mesh.split(only_watertight=False)
    if len(bodies) <= 1:
        return mesh
    main = max(bodies, key=lambda b: b.area)
    if progress_callback:
        progress_callback(f"Auto-align: dropped {len(bodies) - 1} stray body/bodies, kept the largest.")
    return main


def _area_weighted(mesh):
    """Triangle centres and area weights (so dense scan patches don't skew the axes)."""
    w = mesh.area_faces
    return mesh.triangles_center, w / w.sum()


def _principal_axis(pts, w):
    c = (pts * w[:, None]).sum(axis=0) / w.sum()
    d = pts - c
    cov = (d * w[:, None]).T @ d
    vals, vecs = np.linalg.eigh(cov)
    return c, vecs[:, 2]


def _radius_profile(pts, w, c, ez, n_bins=30):
    """Mean distance from the axis in n_bins slabs along it. Returns
    (bin edges along t, mean radius per bin, t of every point)."""
    d = pts - c
    t = d @ ez
    radial = d - np.outer(t, ez)
    edges = np.linspace(t.min(), t.max(), n_bins + 1)
    idx = np.clip(np.digitize(t, edges) - 1, 0, n_bins - 1)
    prof = np.zeros(n_bins)
    for i in range(n_bins):
        m = idx == i
        if m.sum() < 3:
            prof[i] = np.nan
            continue
        r = radial[m]
        r = r - np.average(r, axis=0, weights=w[m])
        prof[i] = np.average(np.linalg.norm(r, axis=1), weights=w[m])
    return edges, prof, t


def align_mesh(mesh, progress_callback=None, trim_hand=True):
    """Rotates and moves a scan so its long axis is Z (narrow / distal end up,
    wide end at z = 0), its cross-section width is along X, and it's centred
    on Z.

    trim_hand: if the scan widens again past a narrow wrist (a hand on the
    scan), the axes are worked out from the forearm only and the scan is cut
    at the wrist, so the hand neither tilts the axis nor ends up in stations.

    Returns (aligned_mesh, transform) where transform is the 4x4 applied to the
    original mesh.
    """
    log = progress_callback or (lambda m: None)
    mesh = _keep_largest_body(mesh.copy(), progress_callback)
    pts, w = _area_weighted(mesh)

    # 1. Long axis: largest principal direction.
    c, ez = _principal_axis(pts, w)

    # 2. Direction: wider end at the bottom, narrower (distal) end up.
    edges, prof, t = _radius_profile(pts, w, c, ez)
    k = max(2, len(prof) // 7)
    if np.nanmean(prof[-k:]) > np.nanmean(prof[:k]):
        ez = -ez
        edges, prof, t = _radius_profile(pts, w, c, ez)

    # Hand check: a narrowest point (wrist) in the distal half with the scan
    # widening again past it by 35 % or more (a hand). A residual limb's
    # rounded distal end only bulges a little, so it doesn't trip this.
    wrist_t = None
    if trim_hand:
        for _ in range(3):  # refine: the axis from the forearm alone moves the wrist a little
            n = len(prof)
            lo_i, hi_i = int(0.35 * n), int(0.9 * n)
            seg = prof[lo_i:hi_i]
            if np.all(np.isnan(seg)):
                break
            wi = lo_i + int(np.nanargmin(seg))
            after = prof[wi + 1:]
            if after.size == 0 or np.all(np.isnan(after)) or np.nanmax(after) < 1.35 * prof[wi]:
                break
            wrist_t = 0.5 * (edges[wi] + edges[wi + 1])
            fore = t < wrist_t
            c_new, ez_new = _principal_axis(pts[fore], w[fore])
            if ez_new @ ez < 0:
                ez_new = -ez_new
            c, ez = c_new, ez_new
            edges, prof, t = _radius_profile(pts, w, c, ez)
        if wrist_t is not None:
            # wrist position on the final axis
            n = len(prof)
            lo_i, hi_i = int(0.35 * n), int(0.9 * n)
            wi = lo_i + int(np.nanargmin(prof[lo_i:hi_i]))
            wrist_t = 0.5 * (edges[wi] + edges[wi + 1])

    lo, hi = t.min(), (wrist_t if wrist_t is not None else t.max())
    length = hi - lo
    d = pts - c
    radial = d - np.outer(t, ez)

    # 3. Roll: width of the middle of the forearm along X.
    mid = (t > lo + 0.2 * length) & (t < hi - 0.2 * length)
    rm = radial[mid]
    wm = w[mid] / w[mid].sum()
    rm = rm - (rm * wm[:, None]).sum(axis=0)
    cov2 = (rm * wm[:, None]).T @ rm
    vals2, vecs2 = np.linalg.eigh(cov2)
    ex = vecs2[:, 2]
    ex = ex - ez * (ex @ ez)
    ex /= np.linalg.norm(ex)
    # Repeatable sign: the heavier side of the width (third moment) goes to +X.
    if float(((rm @ ex) ** 3 * wm).sum()) < 0:
        ex = -ex
    ey = np.cross(ez, ex)

    R = np.vstack([ex, ey, ez])  # rows = new axes, right-handed
    T = np.eye(4)
    T[:3, :3] = R
    T[:3, 3] = -R @ c
    aligned = mesh.copy()
    aligned.apply_transform(T)

    if wrist_t is not None:
        # Cut the hand off at the wrist (capped, so the mesh stays closed).
        try:
            aligned = aligned.slice_plane([0, 0, wrist_t], [0, 0, -1], cap=True)
        except ValueError:
            # No triangulation engine installed (pip install mapbox-earcut):
            # cut open, then close the hole.
            aligned = aligned.slice_plane([0, 0, wrist_t], [0, 0, -1], cap=False)
            aligned.fill_holes()
            log("Auto-align: closed the wrist cut with fill_holes; "
                "'pip install mapbox-earcut' gives a cleaner flat cap.")
        aligned = _keep_largest_body(aligned)

    # Wide end at z = 0, centred on Z.
    shift = np.eye(4)
    shift[2, 3] = -aligned.bounds[0][2]
    aligned.apply_transform(shift)
    T = shift @ T

    tilt = np.degrees(np.arccos(np.clip(abs(ez[2]), -1, 1)))
    world = ["x", "y", "z"][int(np.argmax(np.abs(ez)))]
    log(f"Auto-align: long axis was {tilt:.1f}deg off Z (closest to world {world}).")
    if wrist_t is not None:
        log(f"Auto-align: hand found past a wrist {wrist_t - t.min():.1f}mm from the wide end; "
            f"aligned on the forearm only and cut the scan at the wrist.")
    log(f"Auto-align: aligned scan is {aligned.extents[2]:.1f}mm long.")
    if abs(vals2[2] - vals2[1]) < 0.1 * vals2[2]:
        log("Auto-align: the cross-section is nearly round, so the X direction (roll) "
            "is weakly defined for this scan.")
    return aligned, T


def align_scan_file(mesh_path, out_path, progress_callback=None):
    """Loads a scan, aligns it and writes the aligned STL. Returns the transform."""
    mesh = load_mesh(mesh_path, progress_callback)
    aligned, T = align_mesh(mesh, progress_callback)
    aligned.export(out_path)
    if progress_callback:
        progress_callback(f"Auto-align: wrote {out_path} (the straightened scan that was sliced; in adapt mode, "
                          f"use the _in_loft_frame.stl instead to line up with the shell).")
    return T


# ---------------------------------------------------------------------------
# Mode 1: dense raw points (original behavior)
# ---------------------------------------------------------------------------

def resample_polyline(points, n_points, reference_angle=0.0):
    """Resample a closed polyline to n_points evenly spaced by arc length,
    starting from the point closest to reference_angle relative to centroid.

    reference_angle should be the actual starting angle chosen for the
    PREVIOUS station (not a fixed global value) so that consecutive
    stations stay rotationally continuous with each other rather than
    each independently re-anchoring to a fixed direction -- the latter
    is what causes an artificial spiral to appear in the stacked result
    on near-circular cross-sections, where scan noise can shift which
    point is "closest to angle 0" by a few indices at every station.

    Returns (resampled_points, chosen_start_angle) -- pass chosen_start_angle
    back in as reference_angle for the next station up the stack.
    """
    points = np.array(points)
    centroid = points.mean(axis=0)

    angles = np.arctan2(points[:, 1] - centroid[1], points[:, 0] - centroid[0])

    angle_diff = np.angle(np.exp(1j * (angles - reference_angle)))
    start_idx = np.argmin(np.abs(angle_diff))
    chosen_start_angle = angles[start_idx]

    points = np.roll(points, -start_idx, axis=0)

    closed = np.vstack([points, points[0]])

    deltas = np.diff(closed, axis=0)
    seg_lengths = np.linalg.norm(deltas, axis=1)
    cum_lengths = np.concatenate([[0], np.cumsum(seg_lengths)])
    total_length = cum_lengths[-1]

    if total_length == 0:
        raise ValueError("Degenerate cross-section with zero perimeter")

    sample_distances = np.linspace(0, total_length, n_points, endpoint=False)

    resampled = []
    for d in sample_distances:
        idx = np.searchsorted(cum_lengths, d, side="right") - 1
        idx = min(idx, len(seg_lengths) - 1)
        seg_start = closed[idx]
        seg_end = closed[idx + 1]
        seg_len = seg_lengths[idx]
        t = 0 if seg_len == 0 else (d - cum_lengths[idx]) / seg_len
        point = seg_start + t * (seg_end - seg_start)
        resampled.append(point)

    return np.array(resampled), chosen_start_angle


def smooth_along_length(rows, window_length=7, polyorder=2, progress_callback=None):
    """Smooth each point index across stations to remove per-slice mesh
    noise (which causes ribbing in the downstream loft), while preserving
    genuine shape changes along the limb's length.
    """
    header, data = rows[0], rows[1:]

    station_ids = []
    for r in data:
        if r[0] not in station_ids:
            station_ids.append(r[0])

    n_points = sum(1 for r in data if r[0] == station_ids[0])

    xs = np.zeros((len(station_ids), n_points))
    ys = np.zeros((len(station_ids), n_points))
    zs = np.zeros(len(station_ids))

    for i, sid in enumerate(station_ids):
        station_rows = [r for r in data if r[0] == sid]
        for j, r in enumerate(station_rows):
            xs[i, j] = r[1]
            ys[i, j] = r[2]
        zs[i] = station_rows[0][3]

    actual_window = window_length
    if actual_window > len(station_ids):
        actual_window = len(station_ids)
    if actual_window % 2 == 0:
        actual_window -= 1

    if actual_window >= polyorder + 2 and actual_window >= 3:
        xs_smooth = savgol_filter(xs, actual_window, polyorder, axis=0)
        ys_smooth = savgol_filter(ys, actual_window, polyorder, axis=0)
    else:
        if progress_callback:
            progress_callback(
                f"Too few stations ({len(station_ids)}) to smooth with window "
                f"{window_length}; skipping length-wise smoothing."
            )
        xs_smooth, ys_smooth = xs, ys

    smoothed_rows = [header]
    for i, sid in enumerate(station_ids):
        for j in range(n_points):
            smoothed_rows.append((
                sid,
                round(float(xs_smooth[i, j]), 4),
                round(float(ys_smooth[i, j]), 4),
                round(float(zs[i]), 4),
            ))

    return smoothed_rows


def slice_mesh_dense(mesh_path, spacing_mm, n_points, axis="z", smoothing_window=7, progress_callback=None):
    """Slice mesh_path at regular intervals along the given axis.

    Returns a list of rows: [("station", "x", "y", "z"), (0, x, y, z), ...]
    matching the CSV format the Onshape feature expects, with length-wise
    smoothing applied to reduce ribbing in the downstream loft.
    """
    mesh = load_mesh(mesh_path, progress_callback)
    axis_idx, bounds_min, bounds_max = get_axis_bounds(mesh, axis)

    n_stations = int((bounds_max - bounds_min) // spacing_mm) + 1
    station_positions = [bounds_min + i * spacing_mm for i in range(n_stations)]

    rows = [("station", "x", "y", "z")]
    station_id = 0
    reference_angle = 0.0  # only the very first station anchors to a fixed direction

    for pos in station_positions:
        best_loop = section_at_position(mesh, axis_idx, pos)

        if best_loop is None:
            if progress_callback:
                progress_callback(f"Station at {pos:.2f}mm: no intersection, skipping.")
            continue

        try:
            resampled, reference_angle = resample_polyline(best_loop, n_points, reference_angle)
        except ValueError:
            if progress_callback:
                progress_callback(f"Station at {pos:.2f}mm: degenerate section, skipping.")
            continue

        for x, y in resampled:
            rows.append((station_id, round(float(x), 4), round(float(y), 4), round(float(pos), 4)))

        if progress_callback:
            progress_callback(f"Station {station_id} at {pos:.2f}mm: {len(resampled)} points")

        station_id += 1

    if progress_callback:
        progress_callback(f"Smoothing along length (window={smoothing_window})...")
    rows = smooth_along_length(rows, window_length=smoothing_window, progress_callback=progress_callback)

    return rows


# ---------------------------------------------------------------------------
# Mode 2: superellipse fit at a small set of stations
# ---------------------------------------------------------------------------

def _initial_guess_from_pca(points):
    """PCA-based starting guess for (cx, cy, a, b, theta). This gives the
    nonlinear fit a sane, anatomically-reasonable starting point instead
    of an arbitrary one, which matters a lot for convergence quality on
    a shape as non-quadratic as a superellipse.
    """
    centroid = points.mean(axis=0)
    centered = points - centroid

    cov = np.cov(centered.T)
    eigvals, eigvecs = np.linalg.eigh(cov)

    # eigh returns ascending order; want largest (major axis) first
    order = np.argsort(eigvals)[::-1]
    eigvals = eigvals[order]
    eigvecs = eigvecs[:, order]

    theta0 = np.arctan2(eigvecs[1, 0], eigvecs[0, 0])

    # Project points onto the principal axes to get a reasonable initial
    # half-length guess (max radial extent, not just std-dev-based, since
    # a superellipse's corners extend further than an ellipse's would).
    major_dir = eigvecs[:, 0]
    minor_dir = eigvecs[:, 1]
    proj_major = centered @ major_dir
    proj_minor = centered @ minor_dir

    a0 = float(np.max(np.abs(proj_major)))
    b0 = float(np.max(np.abs(proj_minor)))

    return centroid[0], centroid[1], a0, b0, theta0


def _superellipse_residuals(params, points):
    cx, cy, a, b, theta, n = params
    dx = points[:, 0] - cx
    dy = points[:, 1] - cy

    xr = dx * np.cos(theta) + dy * np.sin(theta)
    yr = -dx * np.sin(theta) + dy * np.cos(theta)

    # Residual is how far each point's implicit superellipse value is from
    # 1 (the boundary), taken to the 1/n power to make error units roughly
    # comparable to actual radial distance rather than a raw power-sum,
    # which would otherwise be badly scaled for uncommon n.
    eps = 1e-9  # guards |0|^n for n < 1, avoids a zero-derivative flat spot
    implicit = (np.abs(xr) / a) ** n + (np.abs(yr) / b) ** n
    return np.power(np.maximum(implicit, eps), 1.0 / n) - 1.0


def fit_superellipse(points, previous_theta=None, previous_ab=None):
    """Fits center, axis lengths, tilt, and exponent n to a 2D point cloud.

    previous_theta / previous_ab (a, b from the prior station) are used
    only to resolve the fit's inherent ambiguity -- a superellipse looks
    identical under a 90-degree rotation with a and b swapped, and under
    a 180-degree rotation with no swap -- by picking whichever equivalent
    representation stays closest to the previous station's orientation.
    This is the same continuity problem the raw-points mode's
    resample_polyline() solves for its start-angle choice, just applied
    to a fitted angle instead of a sampled point index.

    Returns a dict with cx, cy, a, b, theta_deg, n, rmse_mm.
    """
    points = np.array(points, dtype=float)
    cx0, cy0, a0, b0, theta0 = _initial_guess_from_pca(points)

    x0 = np.array([cx0, cy0, a0, b0, theta0, 2.0])

    # Bounds: axis lengths must stay positive and reasonably bounded to
    # the actual scan extent; exponent bounded to a sane structural range
    # (n=1 is a diamond, n>8 is nearly a rectangle -- outside that range
    # almost certainly indicates a bad fit, not a real cross-section).
    extent = float(np.max(np.linalg.norm(points - points.mean(axis=0), axis=1)))
    lower = [cx0 - extent, cy0 - extent, extent * 0.05, extent * 0.05, -np.pi, 1.0]
    upper = [cx0 + extent, cy0 + extent, extent * 2.0, extent * 2.0, np.pi, 8.0]

    result = least_squares(
        _superellipse_residuals,
        x0,
        bounds=(lower, upper),
        args=(points,),
        method="trf",
    )

    cx, cy, a, b, theta, n = result.x
    rmse = float(np.sqrt(np.mean(result.fun ** 2)))

    # Resolve orientation ambiguity against the previous station, if any.
    if previous_theta is not None:
        candidates = [
            (theta, a, b),
            (theta + np.pi / 2, b, a),
            (theta - np.pi / 2, b, a),
            (theta + np.pi, a, b),
        ]

        def angle_dist(t):
            return abs(np.angle(np.exp(1j * (t - previous_theta))))

        theta, a, b = min(candidates, key=lambda c: angle_dist(c[0]))

    # Normalize theta into (-90, 90] degrees for a stable, readable output
    # once continuity has already been resolved against the previous station.
    theta_deg = np.degrees(theta)
    while theta_deg > 90:
        theta_deg -= 180
    while theta_deg <= -90:
        theta_deg += 180

    return {
        "cx": round(float(cx), 4),
        "cy": round(float(cy), 4),
        "a": round(float(abs(a)), 4),
        "b": round(float(abs(b)), 4),
        "theta_deg": round(float(theta_deg), 3),
        "n": round(float(n), 3),
        "rmse_mm": round(rmse, 4),
        "_theta_rad": theta,  # kept internally for the next station's continuity check
    }


# ---------------------------------------------------------------------------
# Clearance offsets (optional, superellipse mode)
# ---------------------------------------------------------------------------

def _densify_loop(points, step=0.5):
    """Closed loop with no gap between points longer than `step` mm, so the
    clearance check doesn't miss the scan between two section vertices."""
    pts = np.asarray(points, dtype=float)
    closed = np.vstack([pts, pts[:1]])
    out = []
    for a, b in zip(closed[:-1], closed[1:]):
        n = max(1, int(np.ceil(np.linalg.norm(b - a) / step)))
        t = np.linspace(0.0, 1.0, n, endpoint=False)[:, None]
        out.append(a + (b - a) * t)
    return np.vstack(out)


def _superellipse_level(x, y, a, b, n):
    """<= 1 inside or on the profile."""
    return np.abs(x / a) ** n + np.abs(y / b) ** n


def clearance_offsets(loop, fit, clearance_mm=0.0, mode="equal", allow_shrink=True, densified=False):
    """How much one fitted station has to grow so every point of its loop is
    inside, with at least clearance_mm of gap measured straight out from the
    centre. Uses the fit exactly as written to the CSV (rounded values).

    mode "equal": both semi-axes grow by the same amount (keeps the fit's shape).
    mode "scale": both semi-axes scale by the same factor (keeps the aspect ratio).
    allow_shrink: a fit that already clears by more than clearance_mm is
    tightened down to it (negative offset); off = only ever grow.

    Returns (major_offset_mm, minor_offset_mm, worst_gap_before_mm), where a
    negative worst gap means the fit clips the scan.
    """
    a, b, n = fit["a"], fit["b"], fit["n"]
    theta = np.radians(fit["theta_deg"])
    pts = loop if densified else _densify_loop(loop)
    dx = pts[:, 0] - fit["cx"]
    dy = pts[:, 1] - fit["cy"]
    x = dx * np.cos(theta) + dy * np.sin(theta)
    y = -dx * np.sin(theta) + dy * np.cos(theta)

    # Worst gap before any offset (along each point's ray from the centre).
    r = np.maximum(np.hypot(x, y), 1e-9)
    gap_before = float(np.min(r / _superellipse_level(x, y, a, b, n) ** (1.0 / n) - r))

    # Push every point out by the clearance; then it just has to be inside.
    k = 1.0 + clearance_mm / r
    x, y = x * k, y * k
    da, db = _required_offsets(x, y, a, b, n, mode, allow_shrink)
    return da, db, gap_before


def _required_offsets(x, y, a, b, n, mode, allow_shrink):
    """Smallest growth of a superellipse (a, b, n) so every point (x, y) in its
    frame is inside or on it. Returns (major offset, minor offset)."""
    if mode == "scale":
        sc = float(np.max(_superellipse_level(x, y, a, b, n))) ** (1.0 / n)
        if not allow_shrink:
            sc = max(sc, 1.0)
        return a * (sc - 1.0), b * (sc - 1.0)

    if mode == "independent":
        ax_, ay_ = np.abs(x), np.abs(y)
        xmax = float(ax_.max())

        def b_needed(A):
            frac = 1.0 - (ax_ / A) ** n
            frac = np.maximum(frac, 1e-12)
            return float(np.max(ay_ / frac ** (1.0 / n)))

        A_lo = max(xmax * 1.0005, a if not allow_shrink else 0.0, 1e-6)
        best = None
        for A in np.linspace(A_lo, max(A_lo * 2.5, a * 2.5), 400):
            B = b_needed(A)
            if not allow_shrink:
                B = max(B, b)
            if best is None or A + B < best[0] + best[1]:
                best = (A, B)
        # refine around the best
        A0 = best[0]
        for A in np.linspace(max(A_lo, A0 * 0.98), A0 * 1.02, 200):
            B = b_needed(A)
            if not allow_shrink:
                B = max(B, b)
            if A + B < best[0] + best[1]:
                best = (A, B)
        return best[0] - a, best[1] - b

    # equal
    def inside(d):
        return float(np.max(_superellipse_level(x, y, a + d, b + d, n))) <= 1.0

    lo = -0.95 * min(a, b) if allow_shrink else 0.0
    if inside(lo):
        return lo, lo
    hi = 1.0
    while not inside(hi):
        hi *= 2.0
        if hi > 1e4:
            raise RuntimeError("offset search ran away (station centre outside its slice?)")
    for _ in range(60):
        mid = 0.5 * (lo + hi)
        if inside(mid):
            hi = mid
        else:
            lo = mid
    return hi, hi


def _loop_area(pts):
    pts = np.asarray(pts)
    return 0.5 * abs(np.dot(pts[:, 0], np.roll(pts[:, 1], 1)) - np.dot(pts[:, 1], np.roll(pts[:, 0], 1)))


def _plane_axes(axis_idx):
    return [i for i in range(3) if i != axis_idx]


def section_world_loop(mesh, axis_idx, pos):
    """Largest loop of the section at pos, as 2D points in world coordinates
    (the two axes other than axis_idx), not re-centred."""
    origin = [0.0, 0.0, 0.0]
    origin[axis_idx] = pos
    normal = [0.0, 0.0, 0.0]
    normal[axis_idx] = 1.0
    sec = mesh.section(plane_origin=origin, plane_normal=normal)
    if sec is None:
        return None
    keep = _plane_axes(axis_idx)
    loops = [np.asarray(d)[:, keep] for d in sec.discrete if len(d) >= 3]
    if not loops:
        return None
    return max(loops, key=_loop_area)


def _area_centroid(pts):
    x, y = pts[:, 0], pts[:, 1]
    xn, yn = np.roll(x, -1), np.roll(y, -1)
    cr = x * yn - xn * y
    a = cr.sum() / 2.0
    if abs(a) < 1e-12:
        return pts.mean(axis=0)
    return np.array([((x + xn) * cr).sum() / (6 * a), ((y + yn) * cr).sum() / (6 * a)])


def scan_centreline(mesh, axis_idx, step=0.5, window=10.0):
    """A smooth centreline: each slice's area centre, averaged over +/- window
    mm. Partial end-cut scraps (under half the biggest slice within 20 mm) are
    left out and bridged. Returns a function pos -> centre (2,)."""
    lo, hi = mesh.bounds[0][axis_idx], mesh.bounds[1][axis_idx]
    recs = []
    for pos in np.arange(lo + step / 2, hi, step):
        loop = section_world_loop(mesh, axis_idx, pos)
        if loop is not None:
            c = _area_centroid(loop)
            recs.append((pos, c[0], c[1], _loop_area(loop)))
    recs = np.array(recs)
    good = np.array([r[3] >= 0.5 * recs[np.abs(recs[:, 0] - r[0]) <= 20, 3].max() for r in recs])
    g = recs[good]
    sm = np.array([g[np.abs(g[:, 0] - z) <= window, 1:3].mean(axis=0) for z in g[:, 0]])
    zs = g[:, 0]

    def centre(pos):
        pos = np.asarray(pos, dtype=float)
        return np.stack([np.interp(pos, zs, sm[:, 0]), np.interp(pos, zs, sm[:, 1])], axis=-1)
    return centre


def envelope_points(mesh, axis_idx, lo, hi, step=0.5, min_area_frac=0.5, centre=None):
    """Every slice from lo to hi (at most `step` mm apart, at least 3), each
    densified on its own and centred like the fitter's slices, stacked into one
    point set. A station sized against this clears the scan over that whole
    stretch, not just at its own height. With `centre` (from scan_centreline),
    slices are shifted by the smooth centreline instead of each one's own
    centre, so they stack without jitter.

    Slices smaller than min_area_frac of the biggest one in the stretch are
    left out: those are scraps where a slanted end cut only clips part of the
    arm, and centring a scrap on its own middle throws it sideways. (A rounded
    tip is smaller too, but always lies inside the bigger slices next to it.)
    Returns (points, number of slices used)."""
    n = max(3, int(np.ceil((hi - lo) / step)) + 1)
    loops = []
    for pos in np.linspace(lo, hi, n):
        if centre is None:
            loop = section_at_position(mesh, axis_idx, pos)
        else:
            # world loop shifted by the smooth centreline (no slice-to-slice jitter)
            loop = section_world_loop(mesh, axis_idx, pos)
            if loop is not None:
                loop = loop - centre(pos)
        if loop is not None and len(loop) >= 3:
            loops.append((_loop_area(loop), loop))
    if not loops:
        return None, 0
    biggest = max(a for a, _ in loops)
    kept = [_densify_loop(lp) for a, lp in loops if a >= min_area_frac * biggest]
    return np.vstack(kept), len(kept)


def envelope_windows(positions, lo_limit, hi_limit):
    """Each station's stretch: halfway to the previous station to halfway to the
    next; the end stations reach the end of the scan."""
    out = []
    for i, pos in enumerate(positions):
        lo = lo_limit if i == 0 else 0.5 * (positions[i - 1] + pos)
        hi = hi_limit if i == len(positions) - 1 else 0.5 * (pos + positions[i + 1])
        out.append((lo, hi))
    return out


def _station_frame_points(loop, cx, cy, tilt_deg, roll_rad=0.0, densified=False):
    """Loop points (rotated by roll about the slice origin) in a station's frame."""
    pts = loop if densified else _densify_loop(loop)
    if roll_rad:
        c, s_ = np.cos(roll_rad), np.sin(roll_rad)
        pts = pts @ np.array([[c, s_], [-s_, c]])
    th = np.radians(tilt_deg)
    dx = pts[:, 0] - cx
    dy = pts[:, 1] - cy
    return dx * np.cos(th) + dy * np.sin(th), -dx * np.sin(th) + dy * np.cos(th)


def read_station_csv(path):
    """Rows of the fitter's superellipse CSV as dicts of floats."""
    import csv as _csv
    out = []
    with open(path, newline="") as f:
        for row in _csv.DictReader(f):
            row = {k.strip(): v for k, v in row.items() if k is not None}
            if not row.get("z_mm", "").strip():
                continue
            out.append({k: float(v) for k, v in row.items() if v is not None and v.strip() != ""})
    for c in ["z_mm", "center_x_mm", "center_y_mm", "major_axis_mm", "minor_axis_mm", "tilt_deg", "exponent_n"]:
        if out and c not in out[0]:
            raise ValueError(f"Stations CSV is missing column '{c}'.")
    if not out:
        raise ValueError("Stations CSV has no stations.")
    return out


def find_roll(stations, point_sets, clearance_mm=0.0, log=lambda m: None, keep_side=False):
    """One roll (radians) for the whole arm that lines a scan up with the
    general stations: the one that needs the least growth overall. point_sets:
    each station's centred scan points, None where the scan has no section.
    keep_side: when half a turn round fits about as well, stay on the scan's own side."""
    valid = [(st, pts) for st, pts in zip(stations, point_sets) if pts is not None]
    if not valid:
        return 0.0

    def total(roll):
        cost = 0.0
        for st, pts in valid:
            x, y = _station_frame_points(pts, st["center_x_mm"], st["center_y_mm"], st["tilt_deg"], roll, densified=True)
            k = 1 + clearance_mm / np.maximum(np.hypot(x, y), 1e-9)
            cost += _required_offsets(x * k, y * k, st["major_axis_mm"], st["minor_axis_mm"], st["exponent_n"],
                                      "equal", True)[0]
        return cost

    cands = np.radians(np.arange(0, 360, 3.0))
    roll = float(cands[int(np.argmin([total(rl) for rl in cands]))])
    for step in (1.0, 0.25):
        fine = roll + np.radians(np.arange(-3 * step, 3 * step + 1e-9, step))
        roll = float(fine[int(np.argmin([total(rl) for rl in fine]))])
    # Superellipses look the same half a turn round, only the centres tell them
    # apart.
    margin = abs(total(roll + np.pi) - total(roll)) / len(valid)
    if keep_side and margin < 1.0 and np.cos(roll) < 0:
        roll = (roll + np.pi) % (2 * np.pi)
    log(f"New scan rolled {np.degrees(roll) % 360:.1f}deg to line up with the general stations.")
    if margin < 1.0:
        log(f"CHECK: half a turn round fits about as well ({margin:.2f}mm per station on average). "
            "Make sure the palm side faces the right way in the loft-frame STL.")
    return roll


def _align_axes(a, b, tilt_deg, to_deg):
    """The same superellipse written with its tilt within 45 deg of to_deg
    (axes swapped when that takes an odd number of quarter turns)."""
    quarters = int(np.floor((to_deg - tilt_deg) / 90.0 + 0.5))
    if quarters % 2:
        a, b = b, a
    return a, b, tilt_deg + 90.0 * quarters


def adapt_stations_to_scan(stations_csv, mesh_path, axis="z", clearance_mm=0.0, mode="independent",
                           allow_shrink=True, match_by="pct", search_roll=True, progress_callback=None):
    """Offsets that fit a general set of stations (stations_csv) to another
    scan (mesh_path). Each station keeps its centre, tilt and exponent; only
    its semi-axes change. Returns rows for an offsets CSV that the Onshape
    feature reads like a clearance CSV (z_mm is the general station's height,
    so the feature's height check matches the table).
    """
    log = progress_callback or (lambda m: None)
    stations = read_station_csv(stations_csv)
    mesh = load_mesh(mesh_path, progress_callback)
    axis_idx, bmin, bmax = get_axis_bounds(mesh, axis)
    length = bmax - bmin

    use_pct = match_by == "pct" and all("station_pct" in st for st in stations)
    if match_by == "pct" and not use_pct:
        log("Stations CSV has no station_pct column; matching by absolute height instead.")

    positions = []
    for st in stations:
        pos = bmin + st["station_pct"] / 100.0 * length if use_pct else st["z_mm"]
        # a slice exactly at the end of the scan finds nothing; nudge inside
        positions.append(min(max(pos, bmin + 0.5), bmax - 0.5))
    # Each station clears the scan over its whole stretch (halfway to its
    # neighbours, the end stations to the end of the scan).
    windows = envelope_windows(positions, bmin + 0.5, bmax - 0.5)
    centre = scan_centreline(mesh, axis_idx)
    loops = []
    for pos, (lo, hi) in zip(positions, windows):
        pts, _n = envelope_points(mesh, axis_idx, lo, hi, centre=centre)
        loops.append((pos, pts))

    roll = 0.0
    if search_roll:
        roll = find_roll(stations, [pts for _, pts in loops], clearance_mm, log)

    header = ("station_index", "z_mm", "major_offset_mm", "minor_offset_mm", "worst_gap_before_mm",
              "scan_position_mm", "roll_deg", "envelope_from_mm", "envelope_to_mm")
    rows = [header]
    for i, st in enumerate(stations):
        pos, loop = loops[i]
        if loop is None:
            log(f"Station {i + 1}: the new scan has no section at {pos:.1f}mm; offset left at 0.")
            rows.append((i, st["z_mm"], 0.0, 0.0, "", round(pos, 3), round(np.degrees(roll), 2),
                         round(windows[i][0], 3), round(windows[i][1], 3)))
            continue
        a, b, n = st["major_axis_mm"], st["minor_axis_mm"], st["exponent_n"]
        x, y = _station_frame_points(loop, st["center_x_mm"], st["center_y_mm"], st["tilt_deg"], roll, densified=True)
        r = np.maximum(np.hypot(x, y), 1e-9)
        gap_before = float(np.min(r / _superellipse_level(x, y, a, b, n) ** (1.0 / n) - r))
        xp, yp = x * (1 + clearance_mm / r), y * (1 + clearance_mm / r)
        da, db = _required_offsets(xp, yp, a, b, n, mode, allow_shrink)
        state = "clips the new scan by" if gap_before < 0 else "clears the new scan by"
        log(f"Station {i + 1} ({st.get('station_pct', float('nan')):g}%, {windows[i][0]:.1f}-{windows[i][1]:.1f}mm): general shape {state} "
            f"{abs(gap_before):.2f}mm -> offset major {da:+.2f}mm, minor {db:+.2f}mm")
        rows.append((i, st["z_mm"], round(float(da), 4), round(float(db), 4), round(gap_before, 4),
                     round(pos, 3), round(np.degrees(roll), 2), round(windows[i][0], 3), round(windows[i][1], 3)))
    return rows


def scan_to_loft_frame(mesh_path, stations_csv, offset_rows, added_height_mm=0.0, axis="z", out_path=None):
    """The adapted scan moved into the loft's frame, so it sits inside the
    shell exactly as it was sized: every slice centred like the fitter's, the
    roll the adapt step found, and the length mapped station by station onto
    the loft's heights (including the loft feature's "Added height", spread
    evenly over the gaps like the feature does). Use it for the liner (e.g. in
    nTop: shell inside minus this) or to check the fit visually.
    """
    import trimesh as _tm
    mesh = load_mesh(mesh_path)
    axis_idx, _lo, _hi = get_axis_bounds(mesh, axis)
    if axis_idx != 2:
        # work along Z
        perm = {0: [1, 2, 0], 1: [2, 0, 1]}[axis_idx]
        mesh = _tm.Trimesh(mesh.vertices[:, perm], mesh.faces, process=False)
    if isinstance(stations_csv, (list, tuple)):
        stations = [{"z_mm": float(r[1])} for r in stations_csv[1:]]
    else:
        stations = read_station_csv(stations_csv)
    roll = np.radians(float(offset_rows[1][6]))
    scan_pos = np.array([float(r[5]) for r in offset_rows[1:]])
    gap = added_height_mm / (len(stations) - 1) if len(stations) > 1 else 0.0
    loft_z = np.array([st["z_mm"] + i * gap for i, st in enumerate(stations)])

    # Same smooth centreline the adapt step sized against.
    centre = scan_centreline(mesh, 2)
    v = mesh.vertices
    c = centre(v[:, 2])
    cr, sr = np.cos(roll), np.sin(roll)
    xy = (v[:, :2] - c) @ np.array([[cr, sr], [-sr, cr]])

    z = v[:, 2]
    zp = np.interp(z, scan_pos, loft_z)
    if len(scan_pos) > 1:
        lo, hi = z < scan_pos[0], z > scan_pos[-1]
        zp[lo] = loft_z[0] + (z[lo] - scan_pos[0]) * (loft_z[1] - loft_z[0]) / (scan_pos[1] - scan_pos[0])
        zp[hi] = loft_z[-1] + (z[hi] - scan_pos[-1]) * (loft_z[-1] - loft_z[-2]) / (scan_pos[-1] - scan_pos[-2])
    out = _tm.Trimesh(np.column_stack([xy, zp]), mesh.faces, process=False)
    if out_path:
        out.export(out_path)
    return out


def section_world_loops(mesh, axis_idx, pos):
    """Every loop of the section at pos, as 2D world points (largest first)."""
    origin = [0.0, 0.0, 0.0]
    origin[axis_idx] = pos
    normal = [0.0, 0.0, 0.0]
    normal[axis_idx] = 1.0
    sec = mesh.section(plane_origin=origin, plane_normal=normal)
    if sec is None:
        return []
    keep = _plane_axes(axis_idx)
    loops = [np.asarray(d)[:, keep] for d in sec.discrete if len(d) >= 3]
    return sorted(loops, key=_loop_area, reverse=True)


def _is_whole_slice(loops):
    """One significant loop, close to convex: a full cross-section of the limb
    (a slanted end cut gives two lobes or a notched outline instead)."""
    if not loops:
        return False
    big = loops[0]
    if len(loops) > 1 and _loop_area(loops[1]) > 0.1 * _loop_area(big):
        return False
    try:
        from scipy.spatial import ConvexHull
        hull = ConvexHull(big).volume
        return _loop_area(big) >= 0.95 * hull
    except Exception:
        return True


def _interp_station(params, positions, z):
    """Station parameters at height z, blended along a smooth curve through the
    stations (closer to how a loft runs between profiles than a straight
    blend). Tilt is unwrapped; the exponent is kept >= 1."""
    if len(positions) < 3:
        q = {k: float(np.interp(z, positions, v)) for k, v in params.items()}
    else:
        from scipy.interpolate import PchipInterpolator
        q = {k: float(PchipInterpolator(positions, v)(z)) for k, v in params.items()}
    q["n"] = max(q["n"], 1.0)
    return q


def _gaps(pts, q):
    th = np.radians(q["t"])
    d = pts - [q["cx"], q["cy"]]
    x = d[:, 0] * np.cos(th) + d[:, 1] * np.sin(th)
    y = -d[:, 0] * np.sin(th) + d[:, 1] * np.cos(th)
    r = np.maximum(np.hypot(x, y), 1e-9)
    return r / _superellipse_level(x, y, q["a"], q["b"], q["n"]) ** (1.0 / q["n"]) - r


def _min_gap(pts, q):
    return float(np.min(_gaps(pts, q)))


def _growth_needed(pts, q, clearance):
    """Smallest equal growth of both semi-axes so every point clears q by clearance."""
    def ok(d):
        qq = dict(q, a=q["a"] + d, b=q["b"] + d)
        return _min_gap(pts, qq) >= clearance
    if ok(0.0):
        return 0.0
    lo, hi = 0.0, 1.0
    while not ok(hi):
        hi *= 2.0
        if hi > 1e3:
            raise RuntimeError("growth search ran away")
    for _ in range(40):
        mid = 0.5 * (lo + hi)
        if ok(mid):
            hi = mid
        else:
            lo = mid
    return hi


def fit_patient_scan(mesh_path, station_percentages, axis="z", clearance_mm=0.0, mode="equal",
                     allow_shrink=True, progress_callback=None, loft_margin_mm=0.5, general_csv=None,
                     extra_sections=1, roll_deg=None):
    """Superellipse fit for one patient's scan, built to follow the limb:
      - slices are placed on one smooth centreline (no slice-to-slice jitter),
      - a station that lands on a slanted end cut (two lobes / notched outline)
        is fitted on the nearest whole slice further in,
      - each station starts sized to the scan right at its height, then the gap
        is checked every 1 mm between stations against the shape the loft
        interpolates there; wherever it's under the clearance (+ loft_margin_mm
        for the spline loft bulging differently from a straight blend), the two
        stations either side grow until the whole length clears.
    With general_csv (the general shell's stations) the station percentages come
    from it, the scan is rolled to line up with it, and the tilts are written
    the way nearest the general ones, like the Onshape feature reads them.
    extra_sections more stations go in each gap between the general ones, which
    lets the fit follow the arm much closer than the general stations alone. A
    list puts them at those percentages instead. roll_deg skips the roll search.
    Returns (stations_rows, offset_rows) in the adapt layout.
    """
    log = progress_callback or (lambda m: None)
    mesh = load_mesh(mesh_path, progress_callback)
    axis_idx, bmin, bmax = get_axis_bounds(mesh, axis)
    length = bmax - bmin
    if length < mesh.extents.max() - 1e-6:
        log(f"CHECK: the scan is longer across than along {axis.upper()}, so it isn't lined up. Tick Auto-align.")
    centre = scan_centreline(mesh, axis_idx)
    target = clearance_mm + loft_margin_mm

    general, roll = None, 0.0
    if general_csv:
        general = read_station_csv(general_csv)
        if not all("station_pct" in st for st in general):
            raise ValueError("The general stations CSV has no station_pct column.")
        general_pct = [st["station_pct"] for st in general]
        if isinstance(extra_sections, int):
            every = extra_sections + 1
            extra_sections = [round(p0 + (p1 - p0) * j / every, 4) for p0, p1 in zip(general_pct, general_pct[1:])
                              for j in range(1, every)]
        station_percentages = sorted(general_pct + list(extra_sections))
        log("Station positions from the general CSV: " + ", ".join(f"{p:g}" for p in station_percentages) + "%")
        at = [min(max(bmin + p / 100.0 * length, bmin + 0.5), bmax - 0.5) for p in general_pct]
        if roll_deg is None:
            roll = find_roll(general, [envelope_points(mesh, axis_idx, lo, hi, centre=centre)[0]
                                       for lo, hi in envelope_windows(at, bmin + 0.5, bmax - 0.5)], clearance_mm, log,
                             keep_side=True)
        else:
            roll = np.radians(roll_deg)
        roll = np.radians(round(np.degrees(roll), 2))  # as written to the offsets CSV
    # The loft takes its heights from this file, so they start at the scan's end
    # wherever the scan sits in its own file.
    z0 = bmin if general else 0.0
    turn = np.array([[np.cos(roll), np.sin(roll)], [-np.sin(roll), np.cos(roll)]])

    header = ("station_pct", "z_mm", "center_x_mm", "center_y_mm",
              "major_axis_mm", "minor_axis_mm", "tilt_deg", "exponent_n", "rmse_mm")
    rows = [header]
    fits, positions = [], []
    previous_theta = None
    mid = 0.5 * (bmin + bmax)
    for pct in station_percentages:
        pos = min(max(bmin + pct / 100.0 * length, bmin + 0.5), bmax - 0.5)
        fit_pos = pos
        step = 0.5 if pos < mid else -0.5
        while not _is_whole_slice(section_world_loops(mesh, axis_idx, fit_pos)) and abs(fit_pos - pos) < 0.45 * length:
            fit_pos += step
        if abs(fit_pos - pos) > 1e-9:
            log(f"Station {pct:g}%: the slice at {pos:.1f}mm isn't a whole cross-section (end cut); "
                f"fitted on the first whole slice at {fit_pos:.1f}mm.")
        loops = section_world_loops(mesh, axis_idx, fit_pos)
        if not loops:
            if general:
                raise ValueError(f"The scan has no section at station {pct:g}% ({pos:.1f}mm).")
            log(f"Station {pct:g}% ({pos:.1f}mm): no section, skipping.")
            continue
        fit = fit_superellipse((loops[0] - centre(fit_pos)) @ turn, previous_theta=previous_theta)
        previous_theta = fit["_theta_rad"]
        rows.append((pct, round(float(pos - z0), 4), fit["cx"], fit["cy"], fit["a"], fit["b"],
                     fit["theta_deg"], fit["n"], fit["rmse_mm"]))
        fits.append(fit)
        positions.append(pos)
        log(f"Station {pct:g}% ({pos:.1f}mm): a={fit['a']:.2f}mm b={fit['b']:.2f}mm "
            f"tilt={fit['theta_deg']:.1f}deg n={fit['n']:.2f}")

    positions = np.array(positions)

    def slice_pts(z):
        loops = section_world_loops(mesh, axis_idx, z)
        if not loops:
            return None
        return (np.vstack([_densify_loop(lp) for lp in loops]) - centre(z)) @ turn

    # Tilt unwrapped (a superellipse repeats every 180 deg) so blends go the short way.
    tilts = [f_["theta_deg"] for f_ in fits]
    if general:
        # Each station nearest the one before it, then all of them together to the
        # general tilts. One by one to the general tilts can twist the loft.
        for i in range(1, len(fits)):
            fits[i]["a"], fits[i]["b"], tilts[i] = _align_axes(fits[i]["a"], fits[i]["b"], tilts[i], tilts[i - 1])
        off = float(np.mean([st["tilt_deg"] - tilts[station_percentages.index(st["station_pct"])] for st in general]))
        for i, f_ in enumerate(fits):
            f_["a"], f_["b"], tilts[i] = _align_axes(f_["a"], f_["b"], tilts[i], tilts[i] + off)
            rows[i + 1] = rows[i + 1][:4] + (f_["a"], f_["b"]) + rows[i + 1][6:]
    for i in range(1, len(tilts)):
        while tilts[i] - tilts[i - 1] > 90:
            tilts[i] -= 180
        while tilts[i] - tilts[i - 1] < -90:
            tilts[i] += 180

    # Write the unwrapped tilts too, so the loft's curves don't flip half a turn
    # between stations (that twists the loft in Onshape).
    for i in range(len(tilts)):
        r_ = list(rows[i + 1])
        r_[6] = round(float(tilts[i]), 3)
        rows[i + 1] = tuple(r_)

    # 1. Start: each station sized to the scan within +/-2 mm of its height.
    da = np.zeros(len(fits))
    db = np.zeros(len(fits))
    gaps_before = []
    for k, (pos, fit) in enumerate(zip(positions, fits)):
        local = [slice_pts(z) for z in np.arange(pos - 2.0, pos + 2.01, 0.5)
                 if positions[0] <= z <= positions[-1]]
        local = [p for p in local if p is not None]
        pts = np.vstack(local)
        q = {"cx": fit["cx"], "cy": fit["cy"], "a": fit["a"], "b": fit["b"], "t": tilts[k], "n": fit["n"]}
        gaps_before.append(_min_gap(pts, q))
        r = np.maximum(np.hypot(*(pts - [fit["cx"], fit["cy"]]).T), 1e-9)
        th = np.radians(tilts[k])
        dd = pts - [fit["cx"], fit["cy"]]
        x = dd[:, 0] * np.cos(th) + dd[:, 1] * np.sin(th)
        y = -dd[:, 0] * np.sin(th) + dd[:, 1] * np.cos(th)
        k_push = 1.0 + target / np.maximum(np.hypot(x, y), 1e-9)
        da[k], db[k] = _required_offsets(x * k_push, y * k_push, fit["a"], fit["b"], fit["n"], mode, allow_shrink)

    # 2. Check every 1 mm between stations against the blended shape; grow the
    #    two stations either side wherever it's too tight, until it all clears.
    base = {"cx": np.array([f_["cx"] for f_ in fits]), "cy": np.array([f_["cy"] for f_ in fits]),
            "a": np.array([f_["a"] for f_ in fits]), "b": np.array([f_["b"] for f_ in fits]),
            "t": np.array(tilts), "n": np.array([f_["n"] for f_ in fits])}
    zs = np.arange(positions[0], positions[-1] + 1e-9, 1.0)
    cache = {z: slice_pts(z) for z in zs}
    for _pass in range(12):
        params = dict(base, a=base["a"] + da, b=base["b"] + db)
        bump = np.zeros(len(fits))
        worst = np.inf
        for z in zs:
            pts = cache[z]
            if pts is None:
                continue
            q = _interp_station(params, positions, z)
            g = _min_gap(pts, q)
            worst = min(worst, g)
            if g < target - 1e-3:
                need = _growth_needed(pts, q, target)
                i = int(np.clip(np.searchsorted(positions, z) - 1, 0, len(positions) - 2))
                w = (z - positions[i]) / max(positions[i + 1] - positions[i], 1e-9)
                # smallest pair of bumps that raises the blend by `need` here:
                # mostly on the nearer station
                den = (1 - w) ** 2 + w ** 2
                bump[i] = max(bump[i], 1.05 * need * (1 - w) / den)
                bump[i + 1] = max(bump[i + 1], 1.05 * need * w / den)
        if not bump.any():
            break
        da += bump
        db += bump
    log(f"Patient fit: smallest gap anywhere between the end stations {worst:.2f}mm "
        f"(target {clearance_mm:g}mm + {loft_margin_mm:g}mm loft margin).")

    offs = [("station_index", "z_mm", "major_offset_mm", "minor_offset_mm", "worst_gap_before_mm",
             "scan_position_mm", "roll_deg", "envelope_from_mm", "envelope_to_mm")]
    for k, pos in enumerate(positions):
        offs.append((k, round(float(pos - z0), 4), round(float(da[k]), 4), round(float(db[k]), 4),
                     round(gaps_before[k], 4), round(float(pos), 3), round(float(np.degrees(roll)), 2),
                     round(float(max(pos - 2, positions[0])), 3), round(float(min(pos + 2, positions[-1])), 3)))
        state = "clips the scan by" if gaps_before[k] < 0 else "clears the scan by"
        log(f"    station {k + 1}: fit {state} {abs(gaps_before[k]):.2f}mm -> "
            f"offset major {da[k]:+.2f}mm, minor {db[k]:+.2f}mm")
    return rows, offs


# Each station parameter's step size in the optimiser: centre, semi-axes (mm), tilt (deg), exponent
STEP = np.array([1.0, 1.0, 1.0, 1.0, 5.0, 0.2])
EXPONENT_RANGE = (1.8, 3.0)
# Share of a slice's points that can count as skin: 36 evenly round, next to 72 edge points
RING_SHARE = 36 / 108


def patient_in_loft_frame(mesh, axis_idx, roll_deg):
    """The scan moved as one piece into the loft's frame: long axis up from
    z = 0, centred on average, rolled. Unlike scan_to_loft_frame it doesn't
    straighten the arm's own curve, so gaps are the ones on the real arm."""
    keep = list(_plane_axes(axis_idx))
    v = mesh.vertices
    z = v[:, axis_idx] - v[:, axis_idx].min()
    length = z.max()
    centre = scan_centreline(mesh, axis_idx)
    middle = centre(v[:, axis_idx].min() + np.linspace(0.1, 0.9, 81) * length).mean(axis=0)
    c, s = np.cos(np.radians(roll_deg)), np.sin(np.radians(roll_deg))
    xy = (v[:, keep] - middle) @ np.array([[c, s], [-s, c]])
    flipped = np.linalg.det(np.eye(3)[keep + [axis_idx]]) < 0
    return trimesh.Trimesh(np.column_stack([xy, z]), mesh.faces[:, ::-1] if flipped else mesh.faces, process=False)


def _blend_weights(z, heights):
    """How much each station counts at each height (heights x stations), for two
    guesses at how the loft runs between stations: a spline through all of them
    and one that only follows its neighbours. Onshape's own blend isn't known
    exactly, so the fit has to clear with both."""
    from scipy.interpolate import CubicHermiteSpline, CubicSpline
    one = np.eye(len(z))
    if len(z) < 3:
        return [CubicHermiteSpline(z, one, np.gradient(one, z, axis=0))(heights)]
    return [CubicHermiteSpline(z, one, np.gradient(one, z, axis=0))(heights), CubicSpline(z, one)(heights)]


class _ScanSlices:
    """Points round the scan per height, and which of them sit on the limb's
    side (not on a rounded-off end)."""

    def __init__(self, mesh, step):
        from scipy.spatial import cKDTree
        near = cKDTree(mesh.triangles_center)
        upright = np.abs(mesh.face_normals[:, 2]) < 0.5
        out, along = np.radians(np.arange(0, 360, 5)), np.arange(-180, 180, 10)
        heights, pts, skin = [], [], []
        for h in np.arange(0.5, mesh.bounds[1][2], step):
            loops = section_world_loops(mesh, 2, h)
            if not loops:
                continue
            p = np.vstack([_densify_loop(lp) for lp in loops])
            d = p - _area_centroid(loops[0])
            edge = p[np.argmax(d[:, :1] * np.cos(out) + d[:, 1:] * np.sin(out), axis=0)]
            ang = np.degrees(np.arctan2(d[:, 1], d[:, 0]))
            ring = p[[np.argmin(np.abs((ang - a + 180) % 360 - 180)) for a in along]]
            ok = upright[near.query(np.column_stack([ring, np.full(len(ring), h)]))[1]]
            heights.append(h)
            pts.append(np.vstack([edge, ring]))
            skin.append(np.r_[np.zeros(len(edge), bool), ok])
        self.heights, self.pts, self.skin = np.array(heights), np.array(pts), np.array(skin)


def _smoothstep(x):
    x = np.clip(x, 0.0, 1.0)
    return x * x * (3 - 2 * x)


def _angle_round(points, centre):
    d = points - centre
    return np.degrees(np.arctan2(d[..., 1], d[..., 0])) % 360


def pressure_spots(scan, min_mm=0.9, skip_mm=20.0, reach_mm=15.0, half_deg=15.0):
    """Bony spots on a scan in the loft's frame, to relieve. Each 1 mm slice gets
    its own superellipse; bone shows where the limb stands out of it by more than
    min_mm, smoothed over a few mm. Bumps in the bottom skip_mm are the scan's cut edge.
    Returns (zones, (heights, angles, bumps)). A zone is (z from, z to, angle,
    half width), angles in degrees from +x towards +y round the scan's centreline."""
    from scipy.ndimage import gaussian_filter, maximum_filter
    tip = scan.bounds[1][2]
    line = scan_centreline(scan, 2)
    heights, angles = np.arange(2.0, tip - 1.0, 1.0), np.arange(0.0, 360.0, 2.0)
    bumps = np.full((len(heights), len(angles)), np.nan)
    prev = (None, None)
    for i, z in enumerate(heights):
        loops = section_world_loops(scan, 2, z)
        if not loops:
            continue
        p = _densify_loop(loops[0])
        f = fit_superellipse(p, *prev)
        prev = (f["theta_deg"], (f["a"], f["b"]))
        th = np.radians(f["theta_deg"])
        d = p - (f["cx"], f["cy"])
        x = np.abs(d[:, 0] * np.cos(th) + d[:, 1] * np.sin(th)) + 1e-9
        y = np.abs(-d[:, 0] * np.sin(th) + d[:, 1] * np.cos(th)) + 1e-9
        r = np.hypot(x, y)
        out = r - r / ((x / f["a"]) ** f["n"] + (y / f["b"]) ** f["n"]) ** (1 / f["n"])
        a = _angle_round(p, line(z))
        order = np.argsort(a)
        bumps[i] = np.interp(angles, a[order], out[order], period=360)
    whole = ~np.isnan(bumps).any(axis=1)
    heights, bumps = heights[whole], bumps[whole]
    bumps = gaussian_filter(bumps, (3, 3), mode=("nearest", "wrap"))
    peak = (bumps == maximum_filter(bumps, size=(15, 9), mode=("nearest", "wrap"))) & (bumps > min_mm)
    peak &= (heights > skip_mm)[:, None]
    zones = []
    for i, j in sorted(zip(*np.nonzero(peak)), key=lambda ij: -bumps[ij]):
        z, a = heights[i], angles[j]
        lo, hi = max(z - reach_mm, skip_mm), min(z + reach_mm, tip)
        for k, (zl, zh, za, w) in enumerate(zones):
            if abs((a - za + 180) % 360 - 180) < 25 and lo <= zh and hi >= zl:
                zones[k] = (min(zl, lo), max(zh, hi), za, w)
                break
        else:
            zones.append((lo, hi, a, half_deg))
    zones = [tuple(round(float(v), 1) for v in zn) for zn in sorted(zones)]
    return zones, (heights, angles, bumps)


def zones_text(zones):
    return "; ".join(f"{lo:g}-{hi:g}@{a:g}±{w:g}" for lo, hi, a, w in zones) or "none"


def parse_zones(text):
    """'auto', 'none', or zones like '146-176@78±15; 35-65@346' (z from-to @ angle
    ± half width in degrees, 15 if left out; +- works for ±). Returns "auto" or a list."""
    import re
    text = text.strip().lower()
    if text in ("", "auto"):
        return "auto"
    if text == "none":
        return []
    zones = []
    for part in filter(None, (p.strip() for p in text.split(";"))):
        m = re.fullmatch(r"(-?[\d.]+)\s*-\s*(-?[\d.]+)\s*@\s*(-?[\d.]+)\s*(?:(?:±|\+-|\+/-)\s*([\d.]+))?", part)
        if not m:
            raise ValueError(f"Can't read relief zone '{part}': write it as from-to@angle±width, e.g. 146-176@78±15.")
        lo, hi, a = float(m[1]), float(m[2]), float(m[3]) % 360
        if hi <= lo:
            raise ValueError(f"Relief zone '{part}' ends below where it starts.")
        zones.append((lo, hi, a, float(m[4]) if m[4] else 15.0))
    return zones


def ease_scan(scan, zones, liner_mm, pocket_mm=1.0, cushion_mm=1.5, end_mm=8.0, end_pocket_mm=1.0,
              end_cushion_mm=2.0, squeeze_mm=0.5, opening_mm=25.0):
    """The liner's inside: the scan moved out by pocket_mm over the zones and the last
    end_mm of the limb (bone and the residual end shouldn't bear load) and in by
    squeeze_mm over soft tissue, which carries the load instead. The squeeze fades out
    towards the opening at the elbow.
    Also returns the liner thickness each vertex should get: liner_mm, plus
    cushion_mm over the zones and end_cushion_mm over the end."""
    v = scan.vertices
    tip = scan.bounds[1][2]
    angle = _angle_round(v[:, :2], scan_centreline(scan, 2)(v[:, 2]))
    bone = np.zeros(len(v))
    for lo, hi, a, w in zones:
        along = np.minimum(v[:, 2] - lo, hi - v[:, 2])
        round_ = w - np.abs((angle - a + 180) % 360 - 180)
        bone = np.maximum(bone, _smoothstep(along / 8.0 + 0.5) * _smoothstep(round_ / 12.0 + 0.5))
    end = _smoothstep((v[:, 2] - (tip - end_mm)) / end_mm)
    soft = (1 - np.maximum(bone, end)) * _smoothstep((v[:, 2] - opening_mm) / 10.0)
    eased = scan.copy()
    eased.vertices = v + scan.vertex_normals * (pocket_mm * bone + end_pocket_mm * end - squeeze_mm * soft)[:, None]
    return eased, liner_mm + np.maximum(cushion_mm * bone, end_cushion_mm * end)


LOFT_POINTS = 120


def _section_points(st, m=LOFT_POINTS):
    """Points round one section where the loft feature puts them (sectionPoints):
    even steps of the superellipse's own angle, so point k of one section lofts
    to point k of the next."""
    cx, cy, a, b, tilt, n = st
    t = 2 * np.pi * np.arange(m) / m
    x = np.sign(np.cos(t)) * np.abs(np.cos(t)) ** (2 / n) * a
    y = np.sign(np.sin(t)) * np.abs(np.sin(t)) ** (2 / n) * b
    c, s = np.cos(np.radians(tilt)), np.sin(np.radians(tilt))
    return np.column_stack([cx + x * c - y * s, cy + x * s + y * c])


def _ring_points(rows, heights, m=96):
    """The arm loft from arm_outlines rows, sampled at heights (heights x m x 2)."""
    from scipy.interpolate import CubicSpline
    a = np.array(rows[1:], dtype=float)
    p = a[:, 1:].reshape(len(a), -1, 2)
    k = p.shape[1]
    ring = CubicSpline(np.arange(k + 1), np.concatenate([p, p[:, :1]], axis=1), axis=1,
                       bc_type="periodic")(np.arange(m) * k / m)
    return CubicSpline(a[:, 0], ring, axis=0)(heights)


def _loft_gaps(shell, pts, heights):
    """Gap from each of pts (heights x points x 2) out to the lofted shell (heights x
    LOFT_POINTS x 2), square to the wall. Also returns, per point, the shell point
    it meets, the wall's outward normal there and the lean factor along the arm,
    for the optimiser's slopes."""
    c = shell.mean(axis=1, keepdims=True)
    q, p = shell - c, pts - c
    wall_a, wall_r = np.arctan2(q[..., 1], q[..., 0]), np.hypot(q[..., 0], q[..., 1])
    pa, pr = np.arctan2(p[..., 1], p[..., 0]), np.hypot(p[..., 0], p[..., 1])
    m = shell.shape[1]
    reach = np.empty(pa.shape)
    hit = np.empty(pa.shape, int)
    normal = np.empty(pa.shape + (2,))
    for i in range(len(heights)):
        order = np.argsort(wall_a[i])
        reach[i] = np.interp(pa[i], wall_a[i][order], wall_r[i][order], period=2 * np.pi)
        hit[i] = order[np.searchsorted(wall_a[i][order], pa[i]) % m]
        along = shell[i][(hit[i] + 1) % m] - shell[i][(hit[i] - 1) % m]
        normal[i] = np.column_stack([along[:, 1], -along[:, 0]]) / np.hypot(along[:, 0], along[:, 1])[:, None]
    out = p / pr[..., None]
    facing = (normal * out).sum(axis=-1)
    normal *= np.sign(facing)[..., None]
    lean = 1 / np.sqrt(1 + np.gradient(reach, heights, axis=0) ** 2)
    return (reach - pr) * np.abs(facing) * lean, hit, normal, lean


def _fit_shell(z, start, fixed, pts, heights, target, margin_mm, bend_mm, smooth=0.005, iterations=80, log=None):
    """Moves, turns, sizes and rounds every free station together for the thinnest
    liner on average, with the liner at least target + margin_mm thick at every
    point of pts with both loft blends, and the shell bending no tighter than
    bend_mm between sections. Linear programs around the current stations; the
    thickness and bend limits are soft (heavily weighted) so a start that's too tight
    still moves. fixed: station indices to leave as they are."""
    from scipy.optimize import linprog
    from scipy.sparse import csr_matrix, hstack, identity, vstack
    k = len(z)
    free = [i for i in range(k) if i not in fixed]
    nf, m = len(free), LOFT_POINTS
    weights = _blend_weights(z, heights)
    need = target + margin_mm
    # second difference along the arm, for uneven spacing
    bend = np.zeros((k - 2, k))
    for i in range(1, k - 1):
        lo, hi = z[i] - z[i - 1], z[i + 1] - z[i]
        bend[i - 1, i - 1:i + 2] = 2 / (lo * (lo + hi)), -2 / (lo * hi), 2 / (hi * (lo + hi))
    curl = 1.0 / bend_mm

    def evaluate(st):
        sec = np.array([_section_points(s) for s in st])
        found = [_loft_gaps(np.einsum("hk,kmd->hmd", w, sec), pts, heights) for w in weights]
        tight = np.min([f[0] for f in found], axis=0)
        over = np.maximum(np.abs(np.einsum("jk,kmd->jmd", bend, sec)).max(axis=(1, 2)) - curl, 0)
        wiggle = np.abs(np.diff(st, 2, axis=0) / STEP).sum()
        return found, sec, found[0][0].mean() + smooth * wiggle + 50 * over.sum(), max(0.0, (need - tight).max())

    def slopes(st, sec):
        out = np.empty((k, 6, m, 2))
        for i in free:
            for c in range(6):
                s = st[i].copy()
                s[c] += 1e-4 * STEP[c]
                out[i, c] = (_section_points(s) - sec[i]) / 1e-4
        return out[free]

    # Grow the start to within 1 mm: the steps are linear, and over a domed end they
    # can't climb out of a deeper shortfall (a wider section also steepens the roof).
    st = start.copy()
    for _ in range(30):
        found, sec, score, short = evaluate(st)
        if short <= 1.0:
            break
        worst = (need - np.min([f[0] for f in found], axis=0)).max(axis=1)
        for i in free:
            band = (heights >= z[max(i - 1, 0)]) & (heights <= z[min(i + 1, k - 1)])
            if band.any() and worst[band].max() > 1.0:
                st[i, 2:4] += worst[band].max() - 0.75
    reach = 1.0
    for step in range(iterations):
        d = slopes(st, sec)
        rows, gap_now = [], []
        for w, (g, hit, normal, lean) in zip(weights, found):
            pick = g < need + 3 * reach + 1
            h_i, p_i = np.nonzero(pick)
            along = np.einsum("fcpd,pd->pfc", d[:, :, hit[h_i, p_i]], normal[h_i, p_i])
            rows.append(along * (w[h_i][:, free] * lean[h_i, p_i][:, None])[:, :, None])
            gap_now.append(g[pick] - need[pick])
        g0, hit0, normal0, lean0 = found[0]
        mean_slope = (np.einsum("fchpd,hpd->hpfc", d[:, :, hit0], normal0)
                      * (weights[0][:, free][:, None, :] * lean0[..., None])[..., None]).mean(axis=(0, 1))
        jac = np.concatenate(rows).reshape(-1, 6 * nf)
        gap_now = np.concatenate(gap_now)
        nt = len(jac)
        # bends: the change of every section point's second difference, per parameter
        b_now = np.einsum("jk,kmd->jmd", bend, sec).reshape(k - 2, -1)
        b_jac = np.einsum("jf,fcq->jqfc", bend[:, free], d.reshape(nf, 6, -1)).reshape(k - 2, 2 * m, 6 * nf)
        nb = k - 2
        # unknowns: step (6 per free station), wiggle (6 per inner station), bend slack, thickness slack
        nw = 6 * (k - 2)
        wig = np.zeros((nw, 6 * nf))
        for j in range(k - 2):
            for i, c in ((j, 1.0), (j + 1, -2.0), (j + 2, 1.0)):
                if i in free:
                    f = free.index(i)
                    wig[6 * j:6 * j + 6, 6 * f:6 * f + 6] += np.eye(6) * c
        wig_now = (np.diff(st, 2, axis=0) / STEP).ravel()
        cost = np.r_[mean_slope.ravel(), smooth * np.ones(nw), 50 * np.ones(nb), (50 / nt + 2) * np.ones(nt)]
        empty = lambda r, c: csr_matrix((r, c))
        nr = nb * 2 * m
        blocks = [hstack([csr_matrix(-jac), empty(nt, nw + nb), -identity(nt)])]
        bounds_ub = [gap_now]
        for sign in (1, -1):
            blocks.append(hstack([csr_matrix(sign * wig), -identity(nw), empty(nw, nb + nt)]))
            bounds_ub.append(-sign * wig_now)
            blocks.append(hstack([csr_matrix(sign * b_jac.reshape(nr, -1)), empty(nr, nw),
                                  -csr_matrix(np.repeat(np.eye(nb), 2 * m, axis=0)), empty(nr, nt)]))
            bounds_ub.append(curl - sign * b_now.ravel())
        lo, hi = np.full((nf, 6), -reach), np.full((nf, 6), reach)
        lo[:, 5] = np.maximum(lo[:, 5], (EXPONENT_RANGE[0] - st[free, 5]) / STEP[5])
        hi[:, 5] = np.minimum(hi[:, 5], (EXPONENT_RANGE[1] - st[free, 5]) / STEP[5])
        lo[:, 2:4] = np.maximum(lo[:, 2:4], 5.0 - st[free, 2:4])
        sol = linprog(cost, A_ub=vstack(blocks).tocsr(), b_ub=np.concatenate(bounds_ub),
                      bounds=list(zip(lo.ravel(), hi.ravel())) + [(0, None)] * (nw + nb + nt), method="highs")
        if sol.status == 0:
            new = st.copy()
            new[free] += sol.x[:6 * nf].reshape(nf, 6) * STEP
            found_n, sec_n, score_n, short_n = evaluate(new)
            if short_n < short - 1e-3 or (short_n <= max(short, 0.02) + 1e-6 and score_n < score - 1e-4):
                gain = score - score_n
                st, found, sec, score, short = new, found_n, sec_n, score_n, short_n
                reach = min(1.5 * reach, 3.0)
                if log:
                    log(f"  step {step + 1}: liner {found[0][0].mean():.2f}mm on average, {short:.2f}mm short at worst.")
                if 0 <= gain < 2e-3 and short < 0.02:
                    break
                continue
        reach /= 2
        if reach < 0.01:
            break
    return st


def fit_patient_tight(mesh_path, general_csv, axis="z", liner_mm=3.0, zones="auto", lock_top=True, end_mm=2.0,
                      progress_callback=None, section_mm=7.0, margin_mm=0.3, bend_mm=10.0):
    """Superellipse stations for one patient's shell, with a soft liner between
    shell and limb, at the general shell's station percentages plus sections about
    every section_mm between them.
      - The limb stays as scanned, moved and rolled as one piece into the loft's frame.
      - The liner's inside (ease_scan) stands off bony spots and the residual end and
        presses a little into soft tissue. zones: "auto" finds the bony spots
        (pressure_spots), or a list as parse_zones gives.
      - The liner is liner_mm thick over soft tissue, thicker over the zones and the
        end; the shell's top sits liner_mm + end_mm past the end of the liner's inside.
      - lock_top: the table's top station is locked in Onshape (the quick-disconnect
        ring) and keeps the general CSV's shape, so the fit works round it.
      - Onshape lofts point k of each section to point k of the next. The fit does the
        same and keeps the thickness with two guesses at the blend between sections,
        plus margin_mm, and the shell bending no tighter than bend_mm where it can.
    Returns (stations rows, scan, liner inside, arm rows, zones, bump map)."""
    from scipy.spatial import cKDTree
    log = progress_callback or (lambda m: None)
    mesh = load_mesh(mesh_path, progress_callback)
    axis_idx, _lo, _hi = get_axis_bounds(mesh, axis)
    rough, offs = fit_patient_scan(mesh_path, [], axis=axis, general_csv=general_csv, extra_sections=[],
                                   progress_callback=lambda m: log(m) if "rolled" in m or "CHECK" in m else None)
    scan = patient_in_loft_frame(mesh, axis_idx, float(offs[1][6]))
    log("Looking for bony spots...")
    found, bumps = pressure_spots(scan)
    if zones == "auto":
        zones = found
    log(f"Relief zones: {zones_text(zones)}" + ("" if zones is found else f" (found: {zones_text(found)})"))
    inside, thickness = ease_scan(scan, zones, liner_mm, end_cushion_mm=end_mm)

    general = read_station_csv(general_csv)
    gz = np.array([s["z_mm"] for s in general])
    bottom, top = float(rough[1][1]), inside.bounds[1][2] + liner_mm + end_mm
    table = bottom + (gz - gz[0]) / (gz[-1] - gz[0]) * (top - bottom)
    z = list(table)
    for lo, hi in zip(table, table[1:]):
        parts = int(round((hi - lo) / section_mm))
        z += [lo + (hi - lo) * i / parts for i in range(1, parts)]
    # the loft reads a row within 2 % of the length of a table station as that station
    z = np.array(sorted(h for h in z if h in table or np.abs(h - table).min() >= 0.02 * (top - bottom) + 0.01))

    arm = arm_outlines(inside, top)
    heights = np.arange(bottom, float(arm[-1][0]), 1.0)
    pts = _ring_points(arm, heights)
    near = cKDTree(scan.vertices).query(np.concatenate([pts, np.broadcast_to(heights[:, None, None],
                                                                             pts.shape[:2] + (1,))], axis=-1))[1]
    target = thickness[near]

    start = []
    for h in z:
        f = fit_superellipse(pts[np.argmin(np.abs(heights - min(h, heights[-1])))],
                             *((start[-1][4], start[-1][2:4]) if start else (None, None)))
        start.append([f["cx"], f["cy"], f["a"] + 6, f["b"] + 6, f["theta_deg"], np.clip(f["n"], *EXPONENT_RANGE)])
    start = np.array(start)
    fixed = {}
    if lock_top:
        g = general[-1]
        start[-1] = [g["center_x_mm"], g["center_y_mm"], g["major_axis_mm"], g["minor_axis_mm"], g["tilt_deg"],
                     g["exponent_n"]]
        fixed = {len(z) - 1}
    # Neighbours a quarter turn apart swap axes, and the loft would twist between them;
    # line the tilts up from the top, which may be locked.
    for i in range(len(z) - 2, -1, -1):
        turn = np.round((start[i + 1, 4] - start[i, 4]) / 90)
        start[i, 4] += 90 * turn
        if int(turn) % 2:
            start[i, 2:4] = start[i, 3:1:-1]
    log(f"Fitting {len(z)} sections to a {liner_mm:g}mm liner (a few minutes)...")
    st = _fit_shell(z, start, fixed, pts, heights, target, margin_mm, bend_mm, log=log)

    sec = np.array([_section_points(s) for s in st])
    gaps = [_loft_gaps(np.einsum("hk,kmd->hmd", w, sec), pts, heights)[0] for w in _blend_weights(z, heights)]
    thinnest = np.min(gaps, axis=0)
    extra = gaps[0] - target
    loft = np.einsum("hk,kmd->hmd", _blend_weights(z, np.arange(z[0], z[-1], 0.25))[0], sec)
    d1 = np.gradient(loft, 0.25, axis=0)
    d2 = np.gradient(d1, 0.25, axis=0)
    curl = np.sqrt(d2[..., 0] ** 2 + d2[..., 1] ** 2 + (d1[..., 0] * d2[..., 1] - d1[..., 1] * d2[..., 0]) ** 2)
    bent = 1 / (curl / (1 + d1[..., 0] ** 2 + d1[..., 1] ** 2) ** 1.5).max()
    log(f"Kept {len(z)} sections. Liner over its target: {(thinnest - target).min():.2f}mm at the thinnest, "
        f"{extra.mean():.1f}mm on average; tightest bend along the shell about {bent:.0f}mm.")
    if (thinnest - target).min() < 0:
        log("CHECK: the liner is under its thickness somewhere.")
    if np.abs(np.diff(st[:, 4])).max() >= 45:
        log("CHECK: neighbouring sections are a quarter turn apart, the loft may twist there.")
    # The loft turns all fit rows by whole quarter turns to the table's tilts (and a
    # locked top keeps the table's), so the rows have to sit within 45 degrees of them.
    turned = np.mean(np.array([g["tilt_deg"] for g in general]) - st[np.isin(z, table), 4])
    if not lock_top and abs(turned) >= 45:
        turn = np.round(turned / 90)
        st[:, 4] += 90 * turn
        if int(turn) % 2:
            st[:, 2:4] = st[:, 3:1:-1]
    elif abs(turned) >= 40:
        log("CHECK: the fit sits near a quarter turn from the table's tilts, the loft may turn it off the locked top.")
    out = [("station_pct", "z_mm", "center_x_mm", "center_y_mm", "major_axis_mm", "minor_axis_mm", "tilt_deg",
            "exponent_n", "mean_gap_mm")]
    for h, s in zip(z, st):
        band = np.abs(heights - h) <= 5
        out.append((round(float(100 * (h - bottom) / (top - bottom)), 4), round(float(h), 4),
                    *(round(float(v), 4) for v in s), round(float(gaps[0][band].mean()), 3) if band.any() else ""))
    return out, scan, inside, arm, zones, bumps


def pressure_picture(scan, zones, bumps, path):
    """A picture of the bump map and the scan with the relief zones drawn on, to check them."""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    heights, angles, bump = bumps
    v = scan.vertices
    ang = _angle_round(v[:, :2], scan_centreline(scan, 2)(v[:, 2]))
    col = bump[np.clip(np.searchsorted(heights, v[:, 2]), 0, len(heights) - 1), (ang / 2).astype(int) % len(angles)]
    fig = plt.figure(figsize=(15, 7))
    for i, view in enumerate((30, 150, 270)):
        ax = fig.add_subplot(1, 4, i + 1, projection="3d")
        ax.scatter(v[:, 0], v[:, 1], v[:, 2], c=col, cmap="RdBu_r", vmin=-1.5, vmax=1.5, s=1)
        ax.view_init(10, view)
        ax.set_box_aspect(tuple(np.ptp(v, axis=0)))
        ax.set_title(f"seen from {view} deg")
    ax = fig.add_subplot(1, 4, 4)
    im = ax.pcolormesh(angles, heights, bump, cmap="RdBu_r", vmin=-1.5, vmax=1.5, shading="auto")
    for lo, hi, a, w in zones:
        for shift in (-360, 0, 360):
            ax.add_patch(plt.Rectangle((a - w + shift, lo), 2 * w, hi - lo, fill=False, ec="k", lw=1.5))
    ax.axhspan(scan.bounds[1][2] - 8, scan.bounds[1][2], color="orange", alpha=0.3)
    ax.set_xlim(0, 360)
    ax.set_xlabel("angle round the limb (deg, from +x towards +y)")
    ax.set_ylabel("height (mm, 0 = elbow end)")
    ax.set_title("boxes: relief zones, orange: residual end")
    fig.colorbar(im, ax=ax, label="out of a smooth superellipse (mm)")
    fig.tight_layout()
    fig.savefig(path, dpi=100)
    plt.close(fig)


def arm_outlines(scan, top, points=72, waves=24, reach_mm=20.0):
    """The arm as rings for the Onshape loft's arm option: rows of z, x1, y1, x2, y2...
    in the loft's frame, so it lands inside the shell. Each ring is the scan's
    outline, lightly smoothed (waves: how many bumps round the ring it keeps,
    points has to divide 720).
    Below the elbow's rounded-off end the widest outline runs straight down to
    reach_mm under the shell, or a liner made from it would close up at the
    opening. top: the shell's last station."""
    slices = _ScanSlices(scan, 0.5)
    share = slices.skin.mean(axis=1) / RING_SHARE
    whole = slices.heights[share > 0.95]
    low, high = whole.min(), whole.max()
    end = min(top, scan.bounds[1][2]) - 0.3
    angle = np.arange(points) * 2 * np.pi / points
    middle = scan_centreline(scan, 2)(np.linspace(low, high, 50)).mean(axis=0)

    def radii(z):
        p = np.vstack([_densify_loop(lp) for lp in section_world_loops(scan, 2, z)[:1]]) - middle
        order = np.argsort(np.arctan2(p[:, 1], p[:, 0]))
        a, r = np.arctan2(p[:, 1], p[:, 0])[order], np.hypot(*p.T)[order]
        fine = np.interp(np.arange(720) * np.pi / 360, np.r_[a, a + 2 * np.pi], np.r_[r, r])
        wave = np.fft.rfft(fine)
        wave[waves + 1:] = 0
        return np.fft.irfft(wave, 720)[::720 // points]

    opening = np.max([radii(z) for z in np.arange(low * 0.6, low + 0.1, 1.0)], axis=0)
    # close together where the straight part starts, so the loft doesn't swing out there
    body = np.r_[low, low + 4, np.linspace(low + 8, high, int(np.ceil((high - low - 8) / 5.0)) + 1)]
    tip = np.linspace(high, end, max(2, int(np.ceil((end - high) / 1.5))) + 1)[1:]
    rings = [(z, opening) for z in (-reach_mm, 0.5 * (low - 8 - reach_mm), low - 8, low - 4)]
    rings += [(z, radii(z)) for z in body]
    for z in tip:
        r = radii(z)
        # Onshape's loft fails on a last ring much smaller than the one before (the very tip),
        # so the arm ends flat there, under 1.5 mm short of the tip.
        if r.mean() < 0.6 * rings[-1][1].mean():
            break
        rings.append((z, r))
    # Soften the step from the straight part into the arm, never inwards of the arm
    for i in range(4, 6):
        z, r = rings[i]
        rings[i] = (z, np.maximum(r, (rings[i - 1][1] + 2 * r + rings[i + 1][1]) / 4))
    rows = [("z_mm", *(f"{c}{i + 1}_mm" for i in range(points) for c in "xy"))]
    for z, r in rings:
        xy = middle + r[:, None] * np.column_stack([np.cos(angle), np.sin(angle)])
        rows.append((round(float(z), 4), *(round(float(v), 4) for v in xy.ravel())))
    return rows


def bake_offsets(stations_csv, offset_rows):
    """The general stations with the offsets added into their semi-axes, in the
    normal stations format: loads straight into the loft feature's station
    data field (re-import), no clearance CSV needed."""
    import csv as _csv
    if isinstance(stations_csv, (list, tuple)):
        header = [str(h) for h in stations_csv[0]]
        rows = [list(r) for r in stations_csv[1:]]
    else:
        with open(stations_csv, newline="") as f:
            reader = _csv.reader(f)
            header = [h.strip() for h in next(reader)]
            rows = [r for r in reader if any(c.strip() for c in r)]
    ia, ib = header.index("major_axis_mm"), header.index("minor_axis_mm")
    out = [tuple(header)]
    for r, o in zip(rows, offset_rows[1:]):
        r = list(r)
        r[ia] = round(float(r[ia]) + float(o[2]), 4)
        r[ib] = round(float(r[ib]) + float(o[3]), 4)
        out.append(tuple(r))
    return out


def slice_mesh_superellipse(mesh_path, station_percentages, axis="z", progress_callback=None,
                            clearance=None):
    """Fits a superellipse at each requested percentage of the mesh's
    extent along `axis`.

    station_percentages: list of floats in [0, 100], e.g. [20, 40, 60, 80, 100],
    matching how forearm anthropometry studies (e.g. Perry et al. 2021)
    report cross-section parameters as percentages of limb length.

    Returns a list of rows:
    [("station_pct", "z_mm", "center_x_mm", "center_y_mm",
      "major_axis_mm", "minor_axis_mm", "tilt_deg", "exponent_n", "rmse_mm"), ...]

    clearance: None (default, behaves exactly as before), or a dict
    {"clearance_mm": float, "mode": "equal" | "scale", "allow_shrink": bool}.
    When given, returns (rows, clearance_rows) instead, where clearance_rows
    is one row per station row, in the same order:
    [("station_index", "z_mm", "major_offset_mm", "minor_offset_mm",
      "worst_gap_before_mm"), ...]
    """
    mesh = load_mesh(mesh_path, progress_callback)
    axis_idx, bounds_min, bounds_max = get_axis_bounds(mesh, axis)
    total_extent = bounds_max - bounds_min

    header = (
        "station_pct", "z_mm", "center_x_mm", "center_y_mm",
        "major_axis_mm", "minor_axis_mm", "tilt_deg", "exponent_n", "rmse_mm",
    )
    rows = [header]
    clearance_rows = [("station_index", "z_mm", "major_offset_mm", "minor_offset_mm", "worst_gap_before_mm",
                       "envelope_from_mm", "envelope_to_mm")]
    fitted = []  # (position, fit) per station row, for the clearance pass

    previous_theta = None

    for pct in station_percentages:
        pos = bounds_min + (pct / 100.0) * total_extent
        loop = section_at_position(mesh, axis_idx, pos)

        if loop is None:
            if progress_callback:
                progress_callback(f"Station {pct}% ({pos:.2f}mm): no intersection, skipping.")
            continue

        fit = fit_superellipse(loop, previous_theta=previous_theta)
        previous_theta = fit["_theta_rad"]

        rows.append((
            pct, round(float(pos), 4), fit["cx"], fit["cy"],
            fit["a"], fit["b"], fit["theta_deg"], fit["n"], fit["rmse_mm"],
        ))

        if progress_callback:
            progress_callback(
                f"Station {pct}% ({pos:.2f}mm): a={fit['a']:.2f}mm b={fit['b']:.2f}mm "
                f"tilt={fit['theta_deg']:.1f}deg n={fit['n']:.2f} rmse={fit['rmse_mm']:.3f}mm"
            )

        fitted.append((pos, fit))

    if clearance is not None:
        # Each station clears the scan over its whole stretch (halfway to its
        # neighbours, the end stations to the end of the scan), so the loft can't
        # clip the scan between stations, and a slanted end cut can't shrink the
        # end station.
        windows = envelope_windows([p for p, _ in fitted], bounds_min + 0.5, bounds_max - 0.5)
        for k, ((pos, fit), (lo, hi)) in enumerate(zip(fitted, windows)):
            pts, n_slices = envelope_points(mesh, axis_idx, lo, hi)
            if pts is None:
                clearance_rows.append((k, round(float(pos), 4), 0.0, 0.0, "", round(lo, 3), round(hi, 3)))
                continue
            d_major, d_minor, gap_before = clearance_offsets(
                pts, fit,
                clearance_mm=clearance["clearance_mm"],
                mode=clearance["mode"],
                allow_shrink=clearance["allow_shrink"],
                densified=True,
            )
            clearance_rows.append((
                k, round(float(pos), 4),
                round(float(d_major), 4), round(float(d_minor), 4), round(gap_before, 4),
                round(lo, 3), round(hi, 3),
            ))
            if progress_callback:
                state = "clips the scan by" if gap_before < 0 else "clears the scan by"
                progress_callback(
                    f"    station {k + 1} clearance over {lo:.1f}-{hi:.1f}mm ({n_slices} slices): fit {state} "
                    f"{abs(gap_before):.2f}mm -> offset major {d_major:+.2f}mm, minor {d_minor:+.2f}mm"
                )
        return rows, clearance_rows
    return rows


# ---------------------------------------------------------------------------
# CSV writer (shared)
# ---------------------------------------------------------------------------

def write_csv(rows, out_path):
    with open(out_path, "w") as f:
        for row in rows:
            f.write(",".join(str(v) for v in row) + "\n")


# ---------------------------------------------------------------------------
# GUI
# ---------------------------------------------------------------------------

# Better Bionics colours, the same tokens as web/style.css
THEME = {"bg": "#000000", "panel": "#0a0a0b", "raised": "#151517", "line": "#27272a", "line_strong": "#3f3f46",
         "text": "#f5f5f5", "muted": "#a1a1aa", "accent": "#ff3d8b", "orange": "#ff7a3d", "magenta": "#c93ee6",
         "bad": "#ff3b3b"}
SETTINGS_PATH = os.path.join(os.path.expanduser("~"), ".socket_slicer.json")


def _apply_theme(root):
    """Dark Better Bionics look for ttk. Inter and JetBrains Mono when installed."""
    from tkinter import font as tkfont
    have = set(tkfont.families(root))
    sans = next((f for f in ("Inter", "Segoe UI", "Helvetica Neue", "Helvetica") if f in have), "TkDefaultFont")
    mono = next((f for f in ("JetBrains Mono", "Consolas", "Menlo", "Courier New") if f in have), "TkFixedFont")
    fonts = {"text": (sans, 10), "small": (sans, 9), "bold": (sans, 10, "bold"), "mono": (mono, 9),
             "label": (mono, 9, "bold"), "title": (sans, 22, "bold")}
    c = THEME
    root.configure(bg=c["bg"])
    st = ttk.Style(root)
    st.theme_use("clam")
    st.configure(".", background=c["bg"], foreground=c["text"], font=fonts["text"], bordercolor=c["line"],
                 lightcolor=c["bg"], darkcolor=c["bg"], troughcolor=c["raised"], focuscolor=c["bg"],
                 fieldbackground=c["raised"], selectbackground=c["accent"], selectforeground=c["bg"],
                 insertcolor=c["text"])
    st.configure("Muted.TLabel", foreground=c["muted"], font=fonts["small"])
    st.configure("Mono.TLabel", foreground=c["muted"], font=fonts["mono"])
    st.configure("Bad.TLabel", foreground=c["bad"], font=fonts["bold"])
    st.configure("TEntry", bordercolor=c["line_strong"], lightcolor=c["raised"], darkcolor=c["raised"], padding=4)
    st.map("TEntry", bordercolor=[("focus", c["accent"])], lightcolor=[("focus", c["raised"])])
    st.configure("TButton", background=c["bg"], bordercolor=c["line_strong"], padding=(10, 4))
    st.map("TButton", background=[("active", c["raised"])], bordercolor=[("active", c["text"])],
           foreground=[("disabled", c["line_strong"])])
    st.configure("Primary.TButton", background=c["text"], foreground=c["bg"], bordercolor=c["text"],
                 font=fonts["bold"], padding=(14, 9))
    st.map("Primary.TButton", background=[("disabled", c["line_strong"]), ("active", c["text"])],
           bordercolor=[("active", c["accent"])], foreground=[("disabled", c["muted"])])
    for kind in ("TCheckbutton", "TRadiobutton"):
        st.configure(kind, indicatorbackground=c["raised"], indicatorforeground=c["accent"],
                     upperbordercolor=c["line_strong"], lowerbordercolor=c["line_strong"])
        st.map(kind, background=[("active", c["bg"])], indicatorbackground=[("active", c["raised"])])
    st.configure("TCombobox", background=c["raised"], arrowcolor=c["muted"], bordercolor=c["line_strong"])
    st.map("TCombobox", fieldbackground=[("readonly", c["raised"])], selectbackground=[("readonly", c["raised"])],
           selectforeground=[("readonly", c["text"])])
    root.option_add("*TCombobox*Listbox.background", c["raised"])
    root.option_add("*TCombobox*Listbox.foreground", c["text"])
    root.option_add("*TCombobox*Listbox.selectBackground", c["accent"])
    st.configure("TNotebook", bordercolor=c["line"], tabmargins=(0, 0, 0, 0))
    st.configure("TNotebook.Tab", foreground=c["muted"], font=fonts["label"], padding=(16, 7),
                 bordercolor=c["line"])
    st.map("TNotebook.Tab", background=[("selected", c["bg"])], foreground=[("selected", c["accent"])])
    st.configure("TLabelframe", bordercolor=c["line"])
    st.configure("TLabelframe.Label", foreground=c["muted"], font=fonts["label"])
    st.configure("Vertical.TScrollbar", background=c["raised"], troughcolor=c["bg"], bordercolor=c["bg"],
                 arrowcolor=c["muted"], lightcolor=c["raised"], darkcolor=c["raised"])
    st.configure("Horizontal.TProgressbar", background=c["accent"], lightcolor=c["accent"], darkcolor=c["accent"],
                 bordercolor=c["line"])
    return fonts


def _gradient(t):
    """Orange to pink to magenta, t from 0 to 1."""
    stops = [THEME["orange"], THEME["accent"], THEME["magenta"]]
    t = min(max(t, 0.0), 1.0) * 2
    i = min(int(t), 1)
    a, b = stops[i], stops[i + 1]
    mix = [round(int(a[k:k + 2], 16) * (i + 1 - t) + int(b[k:k + 2], 16) * (t - i)) for k in (1, 3, 5)]
    return "#" + "".join(f"{v:02x}" for v in mix)


def _open_file(path):
    import subprocess
    import sys
    if sys.platform == "win32":
        os.startfile(path)
    else:
        subprocess.run(["open" if sys.platform == "darwin" else "xdg-open", path])


class SlicerGUI:
    def __init__(self, root):
        self.root = root
        root.title("Better Bionics socket slicer")
        root.geometry("760x860")
        self.fonts = _apply_theme(root)
        settings = self.load_settings()

        self.stl_path = tk.StringVar()
        self.mode = tk.StringVar(value="dense")

        # Patient socket
        self.p_scan = tk.StringVar()
        self.p_align = tk.BooleanVar(value=True)
        self.p_template = tk.StringVar(value=settings.get("template_url", ""))
        self.p_general = tk.StringVar(value=settings.get("general_csv", ""))
        self.p_lock_top = tk.BooleanVar(value=settings.get("lock_top", True))
        self.p_liner = tk.StringVar(value=settings.get("liner_mm", "3"))
        self.p_zones = tk.StringVar(value="auto")
        self.p_out = tk.StringVar()

        # Dense mode options
        self.spacing = tk.StringVar(value="5")
        self.n_points = tk.StringVar(value="40")
        self.smoothing_window = tk.StringVar(value="7")

        # Superellipse mode options
        self.station_percentages = tk.StringVar(value="20,40,60,80,100")
        self.write_clearance = tk.BooleanVar(value=False)
        self.clearance_mm = tk.StringVar(value="0")
        self.clearance_mode = tk.StringVar(value="equal")
        self.allow_shrink = tk.BooleanVar(value=True)
        self.patient_fit = tk.BooleanVar(value=False)
        self.loft_added_height = tk.StringVar(value="0")

        # Adapt mode options
        self.base_csv = tk.StringVar()
        self.adapt_clearance = tk.StringVar(value="0")
        self.adapt_mode = tk.StringVar(value="independent")
        self.adapt_shrink = tk.BooleanVar(value=True)
        self.adapt_roll = tk.BooleanVar(value=True)

        # Shared
        self.axis = tk.StringVar(value="z")
        self.auto_align = tk.BooleanVar(value=False)

        outer = ttk.Frame(root)
        outer.pack(fill="both", expand=True, padx=18, pady=(14, 12))
        self.wordmark(outer).pack(fill="x")
        ttk.Label(outer, text="SOCKET FROM A LIMB SCAN", style="Mono.TLabel").pack(anchor="w", pady=(0, 10))

        self.log_box = tk.Text(outer, height=6, state="disabled", bg=THEME["panel"], fg=THEME["muted"],
                               font=self.fonts["mono"], relief="flat", highlightthickness=1,
                               highlightbackground=THEME["line"], highlightcolor=THEME["line"], wrap="word",
                               padx=8, pady=6)
        self.log_box.pack(side="bottom", fill="x")
        ttk.Label(outer, text="LOG", style="Mono.TLabel").pack(side="bottom", anchor="w", pady=(8, 4))

        tabs = ttk.Notebook(outer)
        tabs.pack(fill="both", expand=True)
        holder = ttk.Frame(tabs)
        frm = ttk.Frame(tabs, padding=(4, 8, 4, 4))
        tabs.add(holder, text="PATIENT SOCKET")
        patient = self.scrolling(holder)
        tabs.add(frm, text="OTHER EXPORTS")
        self.build_patient_tab(patient)

        ttk.Label(frm, text="Scan file (STL). In adapt mode, the new person's scan:").grid(
            row=0, column=0, columnspan=3, sticky="w")
        ttk.Entry(frm, textvariable=self.stl_path, width=44).grid(
            row=1, column=0, columnspan=2, sticky="we"
        )
        ttk.Button(frm, text="Browse...", command=self.browse_file).grid(row=1, column=2, padx=(6, 0))

        # --- Mode selector ---
        mode_frame = ttk.LabelFrame(frm, text="Export mode")
        mode_frame.grid(row=2, column=0, columnspan=3, sticky="we", pady=(14, 6))

        ttk.Radiobutton(
            mode_frame, text="Dense raw points (many points per station)",
            variable=self.mode, value="dense", command=self.on_mode_change,
        ).grid(row=0, column=0, sticky="w", padx=6, pady=4)

        ttk.Radiobutton(
            mode_frame, text="Superellipse fit (few stations, fitted parameters)",
            variable=self.mode, value="superellipse", command=self.on_mode_change,
        ).grid(row=1, column=0, sticky="w", padx=6, pady=4)

        ttk.Radiobutton(
            mode_frame, text="Adapt general stations to another scan (writes an offsets CSV)",
            variable=self.mode, value="adapt", command=self.on_mode_change,
        ).grid(row=2, column=0, sticky="w", padx=6, pady=4)

        # --- Dense mode fields ---
        self.dense_frame = ttk.LabelFrame(frm, text="Dense mode settings")
        self.dense_frame.grid(row=3, column=0, columnspan=3, sticky="we", pady=6)

        ttk.Label(self.dense_frame, text="Station spacing (mm):").grid(row=0, column=0, sticky="w")
        ttk.Entry(self.dense_frame, textvariable=self.spacing, width=10).grid(row=0, column=1, sticky="w")
        ttk.Label(
            self.dense_frame,
            text="Must match the 'Expected spacing' value in the Onshape feature.",
            style="Muted.TLabel",
        ).grid(row=0, column=2, sticky="w", padx=(6, 0))

        ttk.Label(self.dense_frame, text="Points per station:").grid(row=1, column=0, sticky="w")
        ttk.Entry(self.dense_frame, textvariable=self.n_points, width=10).grid(row=1, column=1, sticky="w")

        ttk.Label(self.dense_frame, text="Smoothing window (stations):").grid(row=2, column=0, sticky="w")
        ttk.Entry(self.dense_frame, textvariable=self.smoothing_window, width=10).grid(row=2, column=1, sticky="w")
        ttk.Label(
            self.dense_frame,
            text="Higher = smoother but less detail. Must be odd; try 5-9 at 5mm spacing.",
            style="Muted.TLabel",
        ).grid(row=2, column=2, sticky="w", padx=(6, 0))

        # --- Superellipse mode fields ---
        self.superellipse_frame = ttk.LabelFrame(frm, text="Superellipse mode settings")
        self.superellipse_frame.grid(row=4, column=0, columnspan=3, sticky="we", pady=6)

        ttk.Label(self.superellipse_frame, text="Station positions (% of length):").grid(
            row=0, column=0, sticky="w"
        )
        ttk.Entry(self.superellipse_frame, textvariable=self.station_percentages, width=30).grid(
            row=0, column=1, columnspan=2, sticky="we"
        )
        ttk.Label(
            self.superellipse_frame,
            text="Comma-separated, e.g. 20,40,60,80,100 (matches how forearm\n"
                 "anthropometry studies report cross-sections). One fitted row per station.",
            style="Muted.TLabel",
        ).grid(row=1, column=0, columnspan=3, sticky="w")

        ttk.Checkbutton(
            self.superellipse_frame,
            text="Also write clearance offsets (<name>_clearance.csv, main CSV unchanged)",
            variable=self.write_clearance,
        ).grid(row=2, column=0, columnspan=3, sticky="w", pady=(8, 0))
        ttk.Label(self.superellipse_frame, text="Minimum clearance (mm):").grid(row=3, column=0, sticky="w")
        ttk.Entry(self.superellipse_frame, textvariable=self.clearance_mm, width=10).grid(
            row=3, column=1, sticky="w"
        )
        ttk.Label(
            self.superellipse_frame, text="0 = touching the scan, never clipping.", style="Muted.TLabel",
        ).grid(row=3, column=2, sticky="w", padx=(6, 0))
        ttk.Label(self.superellipse_frame, text="Growth:").grid(row=4, column=0, sticky="w")
        ttk.Combobox(
            self.superellipse_frame, textvariable=self.clearance_mode, values=["equal", "scale"],
            width=8, state="readonly",
        ).grid(row=4, column=1, sticky="w")
        ttk.Label(
            self.superellipse_frame,
            text="equal = both semi-axes grow the same amount;\nscale = keep the aspect ratio.",
            style="Muted.TLabel",
        ).grid(row=4, column=2, sticky="w", padx=(6, 0))
        ttk.Checkbutton(
            self.superellipse_frame,
            text="Allow tightening fits that already clear by more than the minimum",
            variable=self.allow_shrink,
        ).grid(row=5, column=0, columnspan=3, sticky="w")
        ttk.Checkbutton(
            self.superellipse_frame,
            text="Patient fit (smooth centreline, end-cut scraps skipped; also writes\n"
                 "<name>_stations.csv with clearance added and <name>_in_loft_frame.stl)",
            variable=self.patient_fit,
        ).grid(row=6, column=0, columnspan=3, sticky="w", pady=(6, 0))
        ttk.Label(self.superellipse_frame, text="Loft 'Added height' (mm):").grid(row=7, column=0, sticky="w")
        ttk.Entry(self.superellipse_frame, textvariable=self.loft_added_height, width=10).grid(
            row=7, column=1, sticky="w")

        # --- Adapt mode fields ---
        self.adapt_frame = ttk.LabelFrame(frm, text="Adapt mode settings")
        self.adapt_frame.grid(row=5, column=0, columnspan=3, sticky="we", pady=6)
        ttk.Label(self.adapt_frame, text="General stations CSV:").grid(row=0, column=0, sticky="w")
        ttk.Entry(self.adapt_frame, textvariable=self.base_csv, width=34).grid(row=0, column=1, sticky="we")
        ttk.Button(self.adapt_frame, text="Browse...", command=lambda: self.browse_base_csv(self.base_csv)).grid(row=0, column=2)
        ttk.Label(self.adapt_frame, text="Minimum clearance (mm):").grid(row=1, column=0, sticky="w")
        ttk.Entry(self.adapt_frame, textvariable=self.adapt_clearance, width=10).grid(row=1, column=1, sticky="w")
        ttk.Label(self.adapt_frame, text="Growth:").grid(row=2, column=0, sticky="w")
        ttk.Combobox(
            self.adapt_frame, textvariable=self.adapt_mode, values=["independent", "equal", "scale"],
            width=12, state="readonly",
        ).grid(row=2, column=1, sticky="w")
        ttk.Label(
            self.adapt_frame,
            text="independent = major and minor sized separately (closest fit);\n"
                 "equal = same amount on both; scale = keep aspect ratio.",
            style="Muted.TLabel",
        ).grid(row=3, column=0, columnspan=3, sticky="w")
        ttk.Checkbutton(self.adapt_frame, text="Allow shrinking (a smaller arm gets a smaller shell)",
                        variable=self.adapt_shrink).grid(row=4, column=0, columnspan=3, sticky="w")
        ttk.Checkbutton(self.adapt_frame, text="Search the new scan's roll to line it up with the general stations",
                        variable=self.adapt_roll).grid(row=5, column=0, columnspan=3, sticky="w")
        ttk.Label(
            self.adapt_frame,
            text="Stations are matched by % of length. Tick Auto-align below for a scan in any orientation.",
            style="Muted.TLabel",
        ).grid(row=6, column=0, columnspan=3, sticky="w")
        ttk.Label(self.adapt_frame, text="Loft 'Added height' (mm):").grid(row=7, column=0, sticky="w")
        ttk.Entry(self.adapt_frame, textvariable=self.loft_added_height, width=10).grid(row=7, column=1, sticky="w")
        ttk.Label(
            self.adapt_frame,
            text="Same value as in the Onshape loft feature (e.g. -50).\nUsed for <name>_in_loft_frame.stl.",
            style="Muted.TLabel",
        ).grid(row=7, column=2, sticky="w", padx=(6, 0))

        # --- Shared: axis ---
        ttk.Label(frm, text="Slicing axis:").grid(row=6, column=0, sticky="w", pady=(10, 0))
        ttk.Combobox(
            frm, textvariable=self.axis, values=["x", "y", "z"], width=7, state="readonly"
        ).grid(row=6, column=1, sticky="w", pady=(10, 0))
        ttk.Label(
            frm,
            text="The limb's long axis must already be aligned to this axis in the scan.",
            style="Muted.TLabel",
        ).grid(row=6, column=2, sticky="w", padx=(6, 0), pady=(10, 0))

        ttk.Checkbutton(
            frm,
            text="Auto-align scan (long axis to Z, narrow end up, width to X; saves <name>_aligned.stl)",
            variable=self.auto_align,
        ).grid(row=9, column=0, columnspan=3, sticky="w", pady=(6, 0))

        self.run_button = ttk.Button(
            frm, text="Slice and export CSV", command=self.run_slicing
        )
        self.run_button.grid(row=10, column=0, columnspan=3, pady=16, sticky="we")

        frm.columnconfigure(0, weight=1)

        self.on_mode_change()

    def wordmark(self, parent):
        from tkinter import font as tkfont
        text = "Better Bionics"
        f = tkfont.Font(root=self.root, font=self.fonts["title"])
        cv = tk.Canvas(parent, height=f.metrics("linespace") + 4, bg=THEME["bg"], highlightthickness=0)
        x, width = 0, f.measure(text)
        for ch in text:
            cv.create_text(x, 2, anchor="nw", text=ch, font=f, fill=_gradient(x / width))
            x += f.measure(ch)
        return cv

    def scrolling(self, holder):
        """A frame inside holder that scrolls up and down when it doesn't fit."""
        self.scroll_view = cv = tk.Canvas(holder, bg=THEME["bg"], highlightthickness=0)
        bar = ttk.Scrollbar(holder, orient="vertical", command=cv.yview)
        inner = ttk.Frame(cv, padding=(4, 0, 12, 8))
        window = cv.create_window(0, 0, anchor="nw", window=inner)
        cv.configure(yscrollcommand=bar.set)
        cv.pack(side="left", fill="both", expand=True)
        bar.pack(side="right", fill="y")
        inner.bind("<Configure>", lambda e: cv.configure(scrollregion=cv.bbox("all")))
        cv.bind("<Configure>", lambda e: cv.itemconfigure(window, width=e.width))

        def wheel(e):
            if cv.winfo_height() < inner.winfo_height():
                cv.yview_scroll(-1 if (e.delta > 0 or e.num == 4) else 1, "units")
        for seq in ("<MouseWheel>", "<Button-4>", "<Button-5>"):
            holder.bind_all(seq, lambda e: wheel(e) if str(e.widget).startswith(str(holder)) else None, add="+")
        return inner

    def section(self, parent, row, number, title):
        """Numbered section label: '01 / TITLE' and a dashed line ending in a pink dot."""
        cv = tk.Canvas(parent, height=22, bg=THEME["bg"], highlightthickness=0)
        cv.grid(row=row, column=0, columnspan=3, sticky="we", pady=(10, 4))

        def draw(_event=None):
            cv.delete("all")
            w = cv.winfo_width()
            n = cv.create_text(0, 11, anchor="w", text=f"{number} /", fill=THEME["accent"], font=self.fonts["label"])
            t = cv.create_text(cv.bbox(n)[2] + 6, 11, anchor="w", text=title.upper(), fill=THEME["text"],
                               font=self.fonts["label"])
            cv.create_line(cv.bbox(t)[2] + 10, 11, w - 9, 11, fill=THEME["line_strong"], dash=(3, 3))
            cv.create_oval(w - 7, 8, w - 1, 14, fill=THEME["accent"], outline="")
        cv.bind("<Configure>", draw)

    def build_patient_tab(self, tab):
        tab.columnconfigure(1, weight=1)
        muted = {"style": "Muted.TLabel"}

        self.section(tab, 0, "01", "Scan")
        ttk.Entry(tab, textvariable=self.p_scan).grid(row=1, column=0, columnspan=2, sticky="we")
        ttk.Button(tab, text="Browse...", command=self.browse_patient_scan).grid(row=1, column=2, padx=(6, 0))
        ttk.Checkbutton(tab, text="Line the scan up first", variable=self.p_align).grid(
            row=2, column=0, columnspan=3, sticky="w", pady=(6, 0))
        ttk.Label(tab, text="Long axis up, narrow end up. Untick only for a scan this tool already lined up "
                            "(<name>_aligned.stl).", **muted).grid(row=3, column=0, columnspan=3, sticky="w")

        self.section(tab, 4, "02", "General shell")
        shell = ttk.Frame(tab)
        shell.grid(row=5, column=0, columnspan=3, sticky="we")
        shell.columnconfigure(1, weight=1)
        ttk.Label(shell, text="Onshape template").grid(row=0, column=0, sticky="w")
        ttk.Entry(shell, textvariable=self.p_template).grid(row=0, column=1, columnspan=2, sticky="we", padx=(10, 0))
        ttk.Label(shell, text="Or general CSV").grid(row=1, column=0, sticky="w", pady=(6, 0))
        ttk.Entry(shell, textvariable=self.p_general).grid(row=1, column=1, sticky="we", padx=(10, 0), pady=(6, 0))
        ttk.Button(shell, text="Browse...", command=lambda: self.browse_base_csv(self.p_general)).grid(
            row=1, column=2, padx=(6, 0), pady=(6, 0))
        ttk.Label(tab, text="Template: the general shell part studio's URL. The fit is loaded into it, the shell and\n"
                            "liner pieces come back as STL, then it's put back. Without one, only the CSVs are made.", **muted).grid(row=6, column=0, columnspan=3, sticky="w")
        ttk.Checkbutton(tab, text="Top station is locked in Onshape (quick-disconnect ring)",
                        variable=self.p_lock_top).grid(row=7, column=0, columnspan=3, sticky="w", pady=(6, 0))

        self.section(tab, 8, "03", "Liner and relief")
        ttk.Label(tab, text="Liner thickness (mm)").grid(row=9, column=0, sticky="w")
        ttk.Entry(tab, textvariable=self.p_liner, width=8).grid(row=9, column=1, sticky="w", padx=(10, 0))
        ttk.Label(tab, text="Over soft tissue. Bony spots get 1.5 mm more, the residual end 2 mm more.",
                  **muted).grid(row=10, column=0, columnspan=3, sticky="w")
        ttk.Label(tab, text="Relief zones").grid(row=11, column=0, sticky="w", pady=(8, 0))
        ttk.Entry(tab, textvariable=self.p_zones).grid(row=11, column=1, columnspan=2, sticky="we", padx=(10, 0),
                                                         pady=(8, 0))
        ttk.Label(tab, text="auto finds the bony spots. Or none, or zones as height from-to@angle±half width:\n"
                            "146-176@78±15; 35-65@346. Heights in mm from the elbow end, angles from +X towards +Y.",
                  **muted).grid(row=12, column=0, columnspan=3, sticky="w")

        self.section(tab, 13, "04", "Save as")
        ttk.Entry(tab, textvariable=self.p_out).grid(row=14, column=0, columnspan=2, sticky="we")
        ttk.Button(tab, text="Browse...", command=self.browse_patient_out).grid(row=14, column=2, padx=(6, 0))
        ttk.Label(tab, text="The stations CSV. The other files are named after it.", **muted).grid(
            row=15, column=0, columnspan=3, sticky="w")

        run = ttk.Frame(tab)
        run.grid(row=16, column=0, columnspan=3, sticky="we", pady=(12, 0))
        run.columnconfigure(1, weight=1)
        self.p_run = ttk.Button(run, text="Make socket files", style="Primary.TButton", command=self.run_patient)
        self.p_run.grid(row=0, column=0, sticky="w")
        self.p_status = ttk.Label(run, text="", style="Muted.TLabel")
        self.p_status.grid(row=0, column=1, sticky="w", padx=(12, 0))
        self.p_progress = ttk.Progressbar(run, mode="indeterminate")

        self.result = ttk.Frame(tab)
        self.result.grid(row=17, column=0, columnspan=3, sticky="we")
        self.result.columnconfigure(0, weight=1)

    def browse_patient_scan(self):
        path = filedialog.askopenfilename(filetypes=[("STL files", "*.stl"), ("All files", "*.*")])
        if path:
            self.p_scan.set(path)
            if not self.p_out.get().strip():
                self.p_out.set(os.path.splitext(path)[0] + "_socket.csv")

    def browse_patient_out(self):
        start = self.p_out.get().strip()
        path = filedialog.asksaveasfilename(defaultextension=".csv", filetypes=[("CSV files", "*.csv")],
                                            initialdir=os.path.dirname(start) or None,
                                            initialfile=os.path.basename(start) or "socket.csv")
        if path:
            self.p_out.set(path)

    def load_settings(self):
        import json
        try:
            with open(SETTINGS_PATH) as f:
                return json.load(f)
        except (OSError, ValueError):
            return {}

    def save_settings(self):
        import json
        try:
            with open(SETTINGS_PATH, "w") as f:
                json.dump({"template_url": self.p_template.get().strip(),
                           "general_csv": self.p_general.get().strip(), "lock_top": self.p_lock_top.get(),
                           "liner_mm": self.p_liner.get().strip()}, f)
        except OSError:
            pass

    def later(self, fn, *args):
        """Runs fn on the GUI thread; tk isn't safe to touch from the worker."""
        self.root.after(0, lambda: fn(*args))

    def run_patient(self):
        scan, general, out = self.p_scan.get().strip(), self.p_general.get().strip(), self.p_out.get().strip()
        if not os.path.isfile(scan):
            messagebox.showerror("Scan", "Pick the scan (STL) first.")
            return
        template = self.p_template.get().strip()
        if template and "/documents/" not in template:
            messagebox.showerror("General shell", "The template has to be the part studio's URL from Onshape.")
            return
        if not template and not os.path.isfile(general):
            messagebox.showerror("General shell", "Paste the Onshape template URL, or pick the general shell's CSV.")
            return
        if not out:
            messagebox.showerror("Save as", "Pick where to save the stations CSV.")
            return
        try:
            liner = float(self.p_liner.get())
            if liner <= 0:
                raise ValueError
        except ValueError:
            messagebox.showerror("Liner", "Liner thickness has to be a number above 0, e.g. 3.")
            return
        try:
            zones = parse_zones(self.p_zones.get())
        except ValueError as e:
            messagebox.showerror("Relief zones", str(e))
            return
        self.save_settings()
        stem = out[:-4] if out.lower().endswith(".csv") else out
        lock_top, align = self.p_lock_top.get(), self.p_align.get()
        for child in self.result.winfo_children():
            child.destroy()
        self.p_run.configure(state="disabled")
        self.p_status.configure(text="Working, this takes a few minutes...")
        self.p_progress.grid(row=1, column=0, columnspan=2, sticky="we", pady=(10, 0))
        self.p_progress.start(12)
        self.log(f"Patient socket from {scan}")

        def worker():
            try:
                if template:
                    import onshape_api
                    general_path, template_features = onshape_api.general_csv(template, stem + "_general.csv")
                    self.log(f"General shell CSV from the template: {general_path}")
                else:
                    general_path = general
                path = scan
                if align:
                    path = stem + "_aligned.stl"
                    align_scan_file(scan, path, progress_callback=self.log)
                rows, fitted, _inside, arm, used, bumps = fit_patient_tight(
                    path, general_path, liner_mm=liner, zones=zones, lock_top=lock_top, progress_callback=self.log)
                write_csv(rows, stem + ".csv")
                write_csv(arm, stem + "_arm.csv")
                fitted.export(stem + "_in_loft_frame.stl")
                pressure_picture(fitted, used, bumps, stem + "_pressure.png")
                self.log(f"Done: {stem}.csv")
                parts = None
                if template:
                    import onshape_api
                    parts = onshape_api.patient_socket(template, stem + ".csv", os.path.dirname(stem) or ".",
                                                            os.path.basename(stem), log=self.log,
                                                            features=template_features)
                self.later(self.show_result, stem, used, parts)
            except (Exception, SystemExit) as e:
                self.log(f"Error: {e}")
                self.later(messagebox.showerror, "Error", str(e))
            finally:
                self.later(self.finish_patient)

        threading.Thread(target=worker, daemon=True).start()

    def finish_patient(self):
        self.p_progress.stop()
        self.p_progress.grid_remove()
        self.p_run.configure(state="normal")
        self.p_status.configure(text="")

    def show_result(self, stem, zones, parts=None):
        name = os.path.basename(stem)
        box = self.result
        self.section(box, 0, "05", "Result" if parts is not None else "In Onshape")
        if parts is not None:
            made = "\n".join(os.path.basename(p) for p in parts.values()) or "no parts, see the log"
            steps = (f"Made {len(parts)} of 3 STL files:\n{made}\n"
                     f"Check the bony spots in {name}_pressure.png, and the STLs against {name}_in_loft_frame.stl.")
        else:
            steps = (f"1. Check the bony spots in {name}_pressure.png (boxes are the relief zones).\n"
                     f"2. Loft feature: Sculpting Automated, fit CSV {name}.csv. The general CSV stays in the table.\n"
                     f"3. Tick 'Also make the arm' and pick {name}_arm.csv, the liner's inside.\n"
                     f"{name}_in_loft_frame.stl is the scan lined up with the shell, to check by eye.")
        ttk.Label(box, text=steps, justify="left").grid(row=1, column=0, columnspan=3, sticky="w")
        ttk.Label(box, text=f"Zones used: {zones_text(zones)}", style="Mono.TLabel", wraplength=680).grid(
            row=2, column=0, columnspan=3, sticky="w", pady=(8, 0))
        buttons = ttk.Frame(box)
        buttons.grid(row=3, column=0, columnspan=3, sticky="w", pady=(8, 0))
        ttk.Button(buttons, text="Open pressure picture",
                   command=lambda: _open_file(stem + "_pressure.png")).pack(side="left")
        ttk.Button(buttons, text="Open folder",
                   command=lambda: _open_file(os.path.dirname(stem) or ".")).pack(side="left", padx=(6, 0))
        ttk.Button(buttons, text="Edit these zones",
                   command=lambda: self.p_zones.set(zones_text(zones))).pack(side="left", padx=(6, 0))
        self.root.after(100, lambda: self.scroll_view.yview_moveto(1.0))

    def on_mode_change(self):
        mode = self.mode.get()
        for frame, m in ((self.dense_frame, "dense"), (self.superellipse_frame, "superellipse"),
                         (self.adapt_frame, "adapt")):
            if mode == m:
                frame.grid()
            else:
                frame.grid_remove()

    def browse_base_csv(self, var):
        path = filedialog.askopenfilename(filetypes=[("CSV files", "*.csv"), ("All files", "*.*")])
        if path:
            var.set(path)

    def browse_file(self):
        path = filedialog.askopenfilename(
            filetypes=[("STL files", "*.stl"), ("All files", "*.*")]
        )
        if path:
            self.stl_path.set(path)

    def log(self, message):
        if threading.current_thread() is not threading.main_thread():
            self.later(self.log, message)
            return
        self.log_box.configure(state="normal")
        self.log_box.insert("end", message + "\n")
        self.log_box.see("end")
        self.log_box.configure(state="disabled")

    def run_slicing(self):
        stl_path = self.stl_path.get()
        if not stl_path:
            messagebox.showerror("Error", "Please select an STL file first.")
            return

        mode = self.mode.get()

        if mode == "dense":
            try:
                spacing = float(self.spacing.get())
                n_points = int(self.n_points.get())
                smoothing_window = int(self.smoothing_window.get())
            except ValueError:
                messagebox.showerror(
                    "Error", "Spacing, points per station, and smoothing window must be numbers."
                )
                return

            if spacing <= 0 or n_points < 3:
                messagebox.showerror(
                    "Error", "Spacing must be positive and points per station must be at least 3."
                )
                return

            if smoothing_window < 3:
                messagebox.showerror("Error", "Smoothing window must be at least 3.")
                return

        elif mode == "adapt":
            base_csv = self.base_csv.get()
            if not base_csv:
                messagebox.showerror("Error", "Pick the general stations CSV.")
                return
            try:
                adapt_clearance = float(self.adapt_clearance.get())
            except ValueError:
                messagebox.showerror("Error", "Minimum clearance must be a number.")
                return
            if adapt_clearance < 0:
                messagebox.showerror("Error", "Minimum clearance can't be negative.")
                return
            try:
                loft_added_height = float(self.loft_added_height.get())
            except ValueError:
                messagebox.showerror("Error", "Loft added height must be a number (0 if none).")
                return

        else:  # superellipse
            try:
                pct_strs = [s.strip() for s in self.station_percentages.get().split(",") if s.strip()]
                station_percentages = [float(s) for s in pct_strs]
            except ValueError:
                messagebox.showerror("Error", "Station positions must be comma-separated numbers.")
                return

            if len(station_percentages) < 1:
                messagebox.showerror("Error", "Enter at least one station position.")
                return

            if any(p < 0 or p > 100 for p in station_percentages):
                messagebox.showerror("Error", "Station positions must be between 0 and 100.")
                return

            patient = self.patient_fit.get()
            if patient:
                try:
                    loft_added_height = float(self.loft_added_height.get())
                except ValueError:
                    messagebox.showerror("Error", "Loft added height must be a number (0 if none).")
                    return
            clearance = None
            if self.write_clearance.get() or patient:
                try:
                    clearance_mm = float(self.clearance_mm.get())
                except ValueError:
                    messagebox.showerror("Error", "Minimum clearance must be a number.")
                    return
                if clearance_mm < 0:
                    messagebox.showerror("Error", "Minimum clearance can't be negative.")
                    return
                clearance = {
                    "clearance_mm": clearance_mm,
                    "mode": self.clearance_mode.get(),
                    "allow_shrink": self.allow_shrink.get(),
                }

        out_path = filedialog.asksaveasfilename(
            defaultextension=".csv",
            filetypes=[("CSV files", "*.csv")],
            initialfile={"dense": "stations.csv", "superellipse": "superellipse_stations.csv",
                         "adapt": "adapted_offsets.csv"}[mode],
        )
        if not out_path:
            return

        self.run_button.configure(state="disabled")
        self.log(f"Starting slicing: {stl_path}")
        self.log(f"Mode: {mode}, axis: {self.axis.get()}")

        def worker():
            nonlocal stl_path
            try:
                axis = self.axis.get()
                if self.auto_align.get():
                    stem = out_path[:-4] if out_path.lower().endswith(".csv") else out_path
                    aligned_path = stem + "_aligned.stl"
                    align_scan_file(stl_path, aligned_path, progress_callback=self.log)
                    stl_path = aligned_path
                    axis = "z"
                    self.log("Slicing the aligned scan along Z (the axis setting is ignored).")

                if mode == "adapt":
                    rows = adapt_stations_to_scan(
                        base_csv, stl_path, axis=axis,
                        clearance_mm=adapt_clearance, mode=self.adapt_mode.get(),
                        allow_shrink=self.adapt_shrink.get(), search_roll=self.adapt_roll.get(),
                        progress_callback=self.log,
                    )
                    write_csv(rows, out_path)
                    stem = out_path[:-4] if out_path.lower().endswith(".csv") else out_path
                    baked_path = stem + "_stations.csv"
                    write_csv(bake_offsets(base_csv, rows), baked_path)
                    frame_path = stem + "_in_loft_frame.stl"
                    scan_to_loft_frame(stl_path, base_csv, rows, added_height_mm=loft_added_height,
                                       axis=axis, out_path=frame_path)
                    self.log(f"Wrote the scan in the loft's frame to {frame_path} (liner / visual check; "
                             f"assumes the loft's added height is {loft_added_height:g}mm).")
                    self.log(f"Done. Wrote offsets for {len(rows) - 1} station(s) to {out_path}, and the "
                             f"adapted stations (offsets already added) to {baked_path}.")
                    self.log("In Onshape, either: load the _stations.csv into the station data field and "
                             "re-import; or keep the general table and pick the offsets file under "
                             "'Add clearance offsets from a second CSV'. Not both.")
                    messagebox.showinfo("Done", f"Offsets CSV exported to:\n{out_path}")
                    return
                if mode == "dense":
                    self.log(
                        f"Spacing: {spacing}mm, points per station: {n_points}, "
                        f"smoothing window: {smoothing_window}"
                    )
                    rows = slice_mesh_dense(
                        stl_path,
                        spacing,
                        n_points,
                        axis=axis,
                        smoothing_window=smoothing_window,
                        progress_callback=self.log,
                    )
                elif patient:
                    self.log(f"Patient fit, station positions: {station_percentages}%")
                    rows, offs = fit_patient_scan(
                        stl_path, station_percentages, axis=axis,
                        clearance_mm=clearance["clearance_mm"], mode=clearance["mode"],
                        allow_shrink=clearance["allow_shrink"], progress_callback=self.log,
                    )
                    stem = out_path[:-4] if out_path.lower().endswith(".csv") else out_path
                    write_csv(offs, stem + "_clearance.csv")
                    write_csv(bake_offsets(rows, offs), stem + "_stations.csv")
                    scan_to_loft_frame(stl_path, rows, offs, added_height_mm=loft_added_height,
                                       axis=axis, out_path=stem + "_in_loft_frame.stl")
                    self.log(f"Wrote {stem}_stations.csv (clearance already added: load this into the loft "
                             f"and re-import), {stem}_clearance.csv (offsets only, for the toggle with {out_path}) "
                             f"and {stem}_in_loft_frame.stl (scan lined up with the shell, for the liner).")
                else:
                    self.log(f"Station positions: {station_percentages}%")
                    result = slice_mesh_superellipse(
                        stl_path,
                        station_percentages,
                        axis=axis,
                        progress_callback=self.log,
                        clearance=clearance,
                    )
                    if clearance is not None:
                        rows, clearance_rows = result
                        stem = out_path[:-4] if out_path.lower().endswith(".csv") else out_path
                        clearance_path = stem + "_clearance.csv"
                        write_csv(clearance_rows, clearance_path)
                        self.log(f"Wrote clearance offsets ({clearance['clearance_mm']}mm, "
                                 f"{clearance['mode']}) to {clearance_path}")
                    else:
                        rows = result

                write_csv(rows, out_path)
                self.log(f"Done. Wrote {len(rows) - 1} row(s) to {out_path}")
                messagebox.showinfo("Done", f"CSV exported to:\n{out_path}")
            except Exception as e:
                self.log(f"Error: {e}")
                messagebox.showerror("Error", str(e))
            finally:
                self.run_button.configure(state="normal")

        threading.Thread(target=worker, daemon=True).start()


if __name__ == "__main__":
    root = tk.Tk()
    app = SlicerGUI(root)
    root.mainloop()
