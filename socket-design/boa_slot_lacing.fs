FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");
// ProfileControlMode (sweep orientation) isn't exported through common.fs.
import(path : "onshape/std/profilecontrolmode.gen.fs", version : "3070.0");

// BOA slot + lacing
//
// Works on an existing solid shell (e.g. the shell built from the
// superellipse loft). Everything is driven by picked points, so it updates
// when the loft / CSV changes.
//
//   1. Guide spline: fitted through the picked guide points, sorted by
//      world Z (lowest first). Pick one set of axis-end points to put the
//      slot on that "rail".
//   2. Slot: a rectangular-section cut that follows the guide spline and
//      stays normal to the shell surface the whole way, so it follows the
//      arm's twist instead of being a straight extrude.
//   3. Lacing tabs: pairs of closed tubes directly across the slot from
//      each other, running along the arm. Each is swept along an on-surface
//      rail (so it follows the shell's curve and twist). By default the bore
//      centre sits on the surface, so the tube is half inset into the shell
//      for strength; tube and bore are both cut flat at "Max depth into
//      shell" so the hole can't break through the wall. Spacing is equal or cascading (lowest gap
//      biggest by default).
//   4. Relief cut: a flat band through the wall, between two planes
//      parallel to the top plane, running around the arm from the slot and
//      ending in a full round. Two picked points (e.g. both ends of one axis
//      at the top station) set where it is and how far it runs; a picked
//      direction sets which way around it goes. The slot is trimmed flat at
//      the band's top plane, so it ends flush with the relief and the wall
//      between the relief and the end stays solid.
//   5. Dial pad: solid cylinder on the shell surface at a picked point,
//      with its underside matching the surface.
//   6. Fillets: the slot's corners only (where it meets the relief and
//      at its mouth), plus tab / pad junctions. Each tries full radius,
//      then half, then is skipped with a warning.
//
// All surface measurements are taken BEFORE any boolean, so the slot cut
// can't change the faces that tab placement depends on.
//
// Picking the outer wall face(s) is optional but recommended: surface
// points can then only land on that face, never the rim or inner wall.
//
// Turn on "Debug" to see the guide spline, cutters and tab bodies without
// any booleans applied.
//
// When a sweep fails, the error names the step and where its path bends the
// tightest, and highlights the path and profile. With Debug on it only warns
// and shows the rest. The FeatureScript console lists each step as it starts,
// so after any other error the last line is the step that failed.
//
// Lengths along the guide spline are measured from its lowest-Z end.

export enum TabSpacing
{
    annotation { "Name" : "Equal" }
    EQUAL,
    annotation { "Name" : "Cascading" }
    CASCADE
}

// ---- Bounds (min, default, max in meters; per-unit display defaults) ----

const SLOT_WIDTH_BOUNDS = { (meter) : [0.0005, 0.006, 0.2], (centimeter) : 0.6, (millimeter) : 6, (inch) : 0.25 } as LengthBoundSpec;
const SIGNED_OFFSET_BOUNDS = { (meter) : [-0.5, 0, 0.5], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const CABLE_ID_BOUNDS = { (meter) : [0.0002, 0.0025, 0.05], (centimeter) : 0.25, (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;
const TAB_WALL_BOUNDS = { (meter) : [0.0002, 0.0015, 0.05], (centimeter) : 0.15, (millimeter) : 1.5, (inch) : 0.06 } as LengthBoundSpec;
const TAB_HEIGHT_BOUNDS = { (meter) : [0.0005, 0.008, 0.1], (centimeter) : 0.8, (millimeter) : 8, (inch) : 0.3 } as LengthBoundSpec;
const TAB_OFFSET_BOUNDS = { (meter) : [0, 0.003, 0.1], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
const TAB_MARGIN_BOUNDS = { (meter) : [0, 0.01, 0.5], (centimeter) : 1, (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const DIAL_DIAMETER_BOUNDS = { (meter) : [0.001, 0.032, 0.2], (centimeter) : 3.2, (millimeter) : 32, (inch) : 1.25 } as LengthBoundSpec;
const PAD_HEIGHT_BOUNDS = { (meter) : [0.0002, 0.002, 0.05], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const RELIEF_HEIGHT_BOUNDS = { (meter) : [0.0002, 0.003, 0.1], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
const RELIEF_EXTRA_BOUNDS = { (meter) : [-0.1, 0, 0.1], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const TAB_FILLET_BOUNDS = { (meter) : [0, 0.001, 0.02], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const RELIEF_INSET_BOUNDS = { (meter) : [-0.1, 0.005, 0.5], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.2 } as LengthBoundSpec;
const CORNER_FILLET_BOUNDS = { (meter) : [0, 0.001, 0.02], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const CHANNEL_CENTRE_BOUNDS = { (meter) : [-0.02, 0, 0.02], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const MAX_INSET_BOUNDS = { (meter) : [0, 0.0012, 0.02], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.05 } as LengthBoundSpec;

const TAB_COUNT_BOUNDS = { (unitless) : [1, 6, 50] } as IntegerBoundSpec;
const SLOT_SAMPLE_BOUNDS = { (unitless) : [2, 20, 200] } as IntegerBoundSpec;
const SMOOTH_DEGREE_BOUNDS = { (unitless) : [0, 3, 6] } as IntegerBoundSpec;
// Points the smoothed guide spline is rebuilt through.
const SMOOTH_SAMPLES = 40;
const CASCADE_RATIO_BOUNDS = { (unitless) : [0.1, 0.85, 10] } as RealBoundSpec;

// How far the relief cutters reach outside / inside the surface. Only needs
// to clear the wall; kept moderate so it never reaches the opposite wall.
// SLOT_CUT_IN is also the slot's depth when the wall can't be measured.
const SLOT_CUT_OUT = 10 * millimeter;
const SLOT_CUT_IN = 10 * millimeter;
// The slot cutter follows the arm, and folds over itself where the shell bends
// tighter than the cutter's reach. So it only goes this far outside the surface,
// and this far past the inside of the wall.
const SLOT_SWEEP_OUT = 2.5 * millimeter;
const SLOT_SWEEP_PAST_WALL = 2 * millimeter;
// Without picked outer faces: step this far outward from the nearest
// surface point, then project back, so the point lands on the outer face.
// Must be more than the wall thickness, small next to the arm radius.
const PROBE_STEP = 8 * millimeter;
// Frames are never evaluated closer than this to the spline ends (those
// points sit on the rim); closer frames are extrapolated along the arm.
const END_INSET = 5 * millimeter;
// Points per tab rail (the on-surface curve each side's tabs are swept along).
const TAB_RAIL_SAMPLES = 30;

// =====================================================================
// Surface frames
// =====================================================================

// Closest point on the given faces to p, with the face normal oriented to
// agree with signHint.
function nearestSurface(context is Context, faces is Query, p is Vector, signHint is Vector) returns map
{
    const dist = evDistance(context, { "side0" : faces, "side1" : p });
    const s = dist.sides[0];
    const face = qNthElement(faces, s.index);
    var n = evFaceTangentPlane(context, { "face" : face, "parameter" : s.parameter }).normal;
    if (dot(n, signHint) < 0)
    {
        n = -n;
    }
    return { "point" : s.point, "normal" : n, "face" : face };
}

// How a face sits on the shell, from its normal at the point nearest the shell's
// middle: over 0 faces away from the socket axis (outer wall), under 0 towards it
// (inner wall), 0 for an end face. A rebuilt shell can move a face pick, this can't.
function wallSide(context is Context, face is Query, centre is Vector, axis is Vector) returns number
{
    const d = evDistance(context, { "side0" : face, "side1" : centre });
    const tp = evFaceTangentPlane(context, { "face" : face, "parameter" : d.sides[0].parameter });
    var out = tp.origin - centre;
    out = out - axis * dot(out, axis);
    if (norm(out) < 1e-6 * meter || abs(dot(tp.normal, axis)) > 0.7)
    {
        return 0;
    }
    return dot(tp.normal, normalize(out));
}

// Whether every picked face is the shell's inner (or outer) side wall.
function pickedWall(context is Context, faces is Query, shell is Query, axis is Vector, inner is boolean) returns boolean
{
    const centre = evApproximateCentroid(context, { "entities" : shell });
    for (var f in evaluateQuery(context, faces))
    {
        const side = wallSide(context, f, centre, axis);
        if (inner ? side > -0.5 : side < 0.5)
        {
            return false;
        }
    }
    return true;
}

// The shell's inner (or outer) side wall: its biggest face on that side, and the
// faces that carry on from it smoothly.
function sideWall(context is Context, shell is Query, axis is Vector, inner is boolean) returns Query
{
    const centre = evApproximateCentroid(context, { "entities" : shell });
    var sized = [];
    for (var f in evaluateQuery(context, qOwnedByBody(shell, EntityType.FACE)))
    {
        sized = append(sized, { "face" : f, "area" : evArea(context, { "entities" : f }) });
    }
    sized = sort(sized, function(a, b) { return (b.area - a.area) / meter ^ 2; });
    for (var k = 0; k < min(size(sized), 20); k += 1)
    {
        const side = wallSide(context, sized[k].face, centre, axis);
        if (inner ? side < -0.5 : side > 0.5)
        {
            return qUnion([sized[k].face, qTangentConnectedFaces(sized[k].face)]);
        }
    }
    throw regenError("Couldn't find the shell's " ~ (inner ? "inner" : "outer") ~ " wall.");
}

// Whether the picked faces run along the guide. After the shell is rebuilt a
// pick can end up on an end face, which pulls every surface point onto it.
function facesFollowGuide(context is Context, faces is Query, guideEdge is Query) returns boolean
{
    var good = 0;
    for (var s in [0.2, 0.35, 0.5, 0.65, 0.8])
    {
        const at = evEdgeTangentLine(context, { "edge" : guideEdge, "parameter" : s, "arcLengthParameterization" : true });
        const normal = nearestSurface(context, faces, at.origin, at.direction).normal;
        if (abs(dot(normal, at.direction)) < 0.8)
        {
            good += 1;
        }
    }
    return good >= 3;
}

// Frame on the shell's OUTER surface nearest to approxPoint.
//   Q : point on the surface
//   n : outward surface normal
//   t : arm direction (given t, made tangent to the surface)
//   l : lateral direction across the slot = n x t
// surf = { faces, picked, centroid }. With picked outer faces the point is
// projected straight onto them; otherwise it's projected onto the nearest
// face, stepped outward past the wall, and projected back.
function surfaceFrame(context is Context, surf is map, approxPoint is Vector, t is Vector) returns map
{
    // Rough outward direction -- only used for the sign of the normal.
    var rough = approxPoint - surf.centroid;
    rough = rough - t * dot(rough, t);
    rough = normalize(rough);

    var outer = nearestSurface(context, surf.faces, approxPoint, rough);
    if (!surf.picked)
    {
        const probe = outer.point + outer.normal * PROBE_STEP;
        outer = nearestSurface(context, surf.faces, probe, outer.normal);
    }
    const n = outer.normal;

    if (abs(dot(n, t)) > 0.8)
    {
        println("Warning: surface point near " ~ toString(approxPoint) ~
                " landed on a face facing along the arm (rim?). Pick the outer wall face(s) to prevent this.");
    }
    const tt = normalize(t - n * dot(t, n));
    const l = cross(n, tt);

    return { "Q" : outer.point, "n" : n, "t" : tt, "l" : l, "face" : outer.face };
}

// Frame at arc-length fraction s along the guide spline. Values near or
// past the ends are extrapolated straight along the end tangent.
function guideFrame(context is Context, guide is map, s is number, surf is map) returns map
{
    const inset = min(END_INSET / guide.length, 0.25);
    const sc = min(max(s, inset), 1 - inset);
    const tangentLine = evEdgeTangentLine(context, { "edge" : guide.edge, "parameter" : sc, "arcLengthParameterization" : true });
    var frame = surfaceFrame(context, surf, tangentLine.origin, tangentLine.direction);
    if (s != sc)
    {
        frame.Q = frame.Q + frame.t * ((s - sc) * guide.length);
    }
    return frame;
}

// Frames at each fraction in sArray, each oriented like the one before it.
// A normal that flips sign between neighbours would make a loft twist
// 180 degrees (pinching the slot shut) or put tabs on the wrong side.
function consistentFrames(context is Context, guide is map, sArray is array, surf is map) returns array
{
    var frames = [];
    for (var sv in sArray)
    {
        var f = guideFrame(context, guide, sv, surf);
        if (size(frames) > 0)
        {
            const prev = frames[size(frames) - 1];
            if (dot(f.n, prev.n) < 0)
            {
                f.n = -f.n;
                f.l = -f.l;
            }
            if (dot(f.t, prev.t) < 0)
            {
                f.t = -f.t;
                f.l = -f.l;
            }
        }
        frames = append(frames, f);
    }
    return frames;
}

// =====================================================================
// Guide smoothing (least-squares polynomial fit of x(z), y(z))
// =====================================================================

// Solves A x = b (small dense system) by Gaussian elimination with
// partial pivoting. Returns undefined if the system is singular.
function solveLinear(A is array, b is array)
{
    const n = size(b);
    var M = [];
    for (var i = 0; i < n; i += 1)
    {
        M = append(M, append(A[i], b[i]));
    }
    for (var c = 0; c < n; c += 1)
    {
        var pivot = c;
        for (var r = c + 1; r < n; r += 1)
        {
            if (abs(M[r][c]) > abs(M[pivot][c]))
            {
                pivot = r;
            }
        }
        if (abs(M[pivot][c]) < 1e-14)
        {
            return undefined;
        }
        const tmp = M[c];
        M[c] = M[pivot];
        M[pivot] = tmp;

        for (var r = 0; r < n; r += 1)
        {
            if (r == c)
            {
                continue;
            }
            const factor = M[r][c] / M[c][c];
            var row = M[r];
            for (var k = c; k <= n; k += 1)
            {
                row[k] = row[k] - factor * M[c][k];
            }
            M[r] = row;
        }
    }
    var x = [];
    for (var i = 0; i < n; i += 1)
    {
        x = append(x, M[i][n] / M[i][i]);
    }
    return x;
}

function evalPoly(coeffs is array, u is number) returns number
{
    var result = 0;
    var power = 1;
    for (var c in coeffs)
    {
        result += c * power;
        power *= u;
    }
    return result;
}

// Replaces the raw guide points (sorted by z, with units) with points on a
// smooth curve: x(z) and y(z) are each a least-squares polynomial of the
// given degree. z is normalised to [0, 1] for conditioning. Returns the raw
// points unchanged if the fit isn't possible.
function smoothGuide(pts is array, degree is number) returns array
{
    const n = size(pts);
    const d = min(degree, n - 1);
    if (d < 1)
    {
        return pts;
    }
    const z0 = pts[0][2] / meter;
    const z1 = pts[n - 1][2] / meter;
    if (z1 - z0 < 1e-9)
    {
        return pts;
    }

    var A = [];
    var bx = [];
    var by = [];
    for (var a = 0; a <= d; a += 1)
    {
        var row = [];
        for (var c = 0; c <= d; c += 1)
        {
            var sum = 0;
            for (var p in pts)
            {
                const u = (p[2] / meter - z0) / (z1 - z0);
                sum += u ^ (a + c);
            }
            row = append(row, sum);
        }
        A = append(A, row);

        var sx = 0;
        var sy = 0;
        for (var p in pts)
        {
            const u = (p[2] / meter - z0) / (z1 - z0);
            sx += (p[0] / meter) * u ^ a;
            sy += (p[1] / meter) * u ^ a;
        }
        bx = append(bx, sx);
        by = append(by, sy);
    }

    const cx = solveLinear(A, bx);
    const cy = solveLinear(A, by);
    if (cx == undefined || cy == undefined)
    {
        return pts;
    }

    var out = [];
    for (var i = 0; i < SMOOTH_SAMPLES; i += 1)
    {
        const u = i / (SMOOTH_SAMPLES - 1);
        out = append(out, vector(evalPoly(cx, u), evalPoly(cy, u), z0 + u * (z1 - z0)) * meter);
    }
    return out;
}

// =====================================================================
// Layout helpers
// =====================================================================

// Tab centre positions (arc-length fractions) between a and b.
// Cascade: gap k (counted from the low end) is weighted ratio^k, so with
// ratio < 1 the lowest gap is the biggest.
function tabStations(count is number, a is number, b is number, cascade is boolean, ratio is number, reverseCascade is boolean) returns array
{
    if (count <= 1)
    {
        return [(a + b) / 2];
    }

    var weights = [];
    for (var k = 0; k < count - 1; k += 1)
    {
        weights = append(weights, cascade ? ratio ^ k : 1);
    }
    if (reverseCascade)
    {
        var flipped = [];
        for (var k = size(weights) - 1; k >= 0; k -= 1)
        {
            flipped = append(flipped, weights[k]);
        }
        weights = flipped;
    }

    var total = 0;
    for (var w in weights)
    {
        total += w;
    }

    var stations = [a];
    var acc = a;
    for (var w in weights)
    {
        acc += (b - a) * w / total;
        stations = append(stations, acc);
    }
    return stations;
}

// =====================================================================
// Fillet helpers
// =====================================================================

// Edges of a face set that border at least one face outside the set.
function boundaryEdges(context is Context, faceSet is Query) returns Query
{
    var keep = [];
    for (var e in evaluateQuery(context, qAdjacent(faceSet, AdjacencyType.EDGE, EntityType.EDGE)))
    {
        const others = qSubtraction(qAdjacent(e, AdjacencyType.EDGE, EntityType.FACE), faceSet);
        if (size(evaluateQuery(context, others)) > 0)
        {
            keep = append(keep, e);
        }
    }
    return qUnion(keep);
}

// Edges of the given faces that run through the wall (roughly along the
// surface normal) and form a real corner (adjacent faces not tangent).
// For the slot these are its corners at the relief and at the mouth.
function throughWallCorners(context is Context, faces is Query, outerFaces is Query) returns Query
{
    var keep = [];
    for (var e in evaluateQuery(context, qAdjacent(faces, AdjacencyType.EDGE, EntityType.EDGE)))
    {
        const mid = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 });
        const n = nearestSurface(context, outerFaces, mid.origin, vector(0, 0, 1)).normal;
        if (abs(dot(mid.direction, n)) < 0.6)
        {
            continue; // runs along the surface, not through the wall
        }
        const adjacent = evaluateQuery(context, qAdjacent(e, AdjacencyType.EDGE, EntityType.FACE));
        if (size(adjacent) != 2)
        {
            continue;
        }
        var normals = [];
        for (var f in adjacent)
        {
            const d = evDistance(context, { "side0" : f, "side1" : mid.origin });
            normals = append(normals, evFaceTangentPlane(context, { "face" : f, "parameter" : d.sides[0].parameter }).normal);
        }
        if (abs(dot(normals[0], normals[1])) > 0.98)
        {
            continue; // smooth join (e.g. the relief's round end), nothing to fillet
        }
        keep = append(keep, e);
    }
    return qUnion(keep);
}

// Full radius; if that fails, half radius; if that fails, warn and skip.
function filletWithFallback(context is Context, fid is Id, edges is Query, radius is ValueWithUnits, label is string, featureId is Id)
{
    if (radius <= 0 * millimeter)
    {
        return;
    }
    if (size(evaluateQuery(context, edges)) == 0)
    {
        println("No " ~ label ~ " edges found to fillet.");
        return;
    }

    var ok = false;
    try silent
    {
        opFillet(context, fid + "full", { "entities" : edges, "radius" : radius });
        ok = true;
    }
    if (!ok)
    {
        try silent
        {
            opFillet(context, fid + "half", { "entities" : edges, "radius" : radius / 2 });
            ok = true;
        }
        if (ok)
        {
            reportFeatureWarning(context, featureId, "The " ~ label ~ " fillets only fit at half the set radius.");
        }
    }
    if (!ok)
    {
        reportFeatureWarning(context, featureId, "Could not fillet the " ~ label ~ " edges at this radius. Try a smaller radius.");
    }
}

// Circle of radius r centred at (0, yc), cut flat along y = chordY (the
// part below the chord is dropped). Draws the full circle if the chord
// misses it, and nothing usable if the circle is entirely below it.
function skClippedCircle(sketch is Sketch, prefix is string, yc is ValueWithUnits, r is ValueWithUnits, chordY is ValueWithUnits)
{
    const dy = chordY - yc;
    if (dy <= -r)
    {
        skCircle(sketch, prefix ~ "c", { "center" : vector(0 * meter, yc), "radius" : r });
        return;
    }
    if (dy >= r)
    {
        throw regenError("A tab circle is entirely below the max depth -- raise the channel centre or increase the max depth.", ["channelCentre", "maxInset"]);
    }
    const dx = sqrt(r * r - dy * dy);
    skArc(sketch, prefix ~ "a", { "start" : vector(-dx, chordY), "mid" : vector(0 * meter, yc + r), "end" : vector(dx, chordY) });
    skLineSegment(sketch, prefix ~ "l", { "start" : vector(dx, chordY), "end" : vector(-dx, chordY) });
}

// Angle (radians, unitless) of vec around the arm in the plane spanned by
// unit vectors u and v.
function angleAround(vec is Vector, u is Vector, v is Vector) returns number
{
    return atan2(dot(vec, v), dot(vec, u)) / radian;
}

function wrapPositive(a is number) returns number
{
    return a - 2 * PI * floor(a / (2 * PI));
}

function wrapSigned(a is number) returns number
{
    const w = wrapPositive(a);
    return (w > PI) ? w - 2 * PI : w;
}

// =====================================================================
// Sweep helper
// =====================================================================

// Tightest bend along an edge: its radius and where it is.
function tightestBend(context is Context, edge is Query) returns map
{
    var params = [];
    for (var i = 0; i <= 100; i += 1)
    {
        params = append(params, i / 100);
    }
    var sharpest = 0;
    var at = undefined;
    for (var r in evEdgeCurvatures(context, { "edge" : edge, "parameters" : params }))
    {
        const k = abs(r.curvature * millimeter);
        if (at == undefined || k > sharpest)
        {
            sharpest = k;
            at = r.frame.origin;
        }
    }
    return { "radius" : 1 / max(sharpest, 1e-6), "point" : at };
}

// How deep the slot cutter has to go: the thickest wall along the slot plus
// some clearance.
function slotDepth(context is Context, shell is Query, frames is array) returns ValueWithUnits
{
    const back = 0.5 * millimeter; // start the ray just outside the surface
    var wall = 0 * millimeter;
    for (var f in frames)
    {
        var hits = [];
        try silent
        {
            hits = evRaycast(context, {
                        "entities" : qOwnedByBody(shell, EntityType.FACE),
                        "ray" : line(f.Q + f.n * back, -f.n),
                        "closest" : false
                    });
        }
        for (var hit in hits)
        {
            const depth = hit.distance - back;
            if (depth < 0.3 * millimeter)
            {
                continue; // the outer surface itself
            }
            // Further than the old fixed depth is the opposite wall.
            if (depth < SLOT_CUT_IN)
            {
                wall = max(wall, depth);
            }
            break;
        }
    }
    if (wall == 0 * millimeter)
    {
        println("Couldn't measure the wall along the slot, cutting " ~ toString(SLOT_CUT_IN) ~ " deep.");
        return SLOT_CUT_IN;
    }
    return min(wall + SLOT_SWEEP_PAST_WALL, SLOT_CUT_IN);
}

// Sweeps profiles along a rail with the profile orientation locked to the
// shell surface; falls back to a plain sweep. Returns the ID that worked.
// label names the step in errors. In debug mode a failure only warns.
function sweepOnRail(context is Context, sweepId is Id, plainId is Id, profiles is Query, rail is Query, lockFaces is Query, label is string, featureId is Id, debugMode is boolean) returns Id
{
    println("Step: " ~ label);
    var ok = false;
    try silent
    {
        opSweep(context, sweepId, {
                    "profiles" : profiles,
                    "path" : rail,
                    "profileControl" : ProfileControlMode.LOCK_FACES,
                    "lockFaces" : lockFaces
                });
        ok = true;
    }
    if (ok)
    {
        return sweepId;
    }
    println(label ~ ": surface-locked sweep failed, trying a plain sweep.");
    try silent
    {
        opSweep(context, plainId, { "profiles" : profiles, "path" : rail });
        ok = true;
    }
    if (ok)
    {
        return plainId;
    }

    const bend = tightestBend(context, rail);
    const message = "The " ~ label ~ " couldn't be swept. Its path bends tightest at Z = " ~
        round(bend.point[2] / millimeter) ~ " mm, to a radius of " ~ round(bend.radius * 10) / 10 ~
        " mm. If the profile reaches further than that it folds over itself.";
    println(message);
    if (!debugMode)
    {
        throw regenError(message, qUnion([rail, profiles]));
    }
    addDebugEntities(context, qUnion([rail, profiles]), DebugColor.RED);
    reportFeatureWarning(context, featureId, message);
    return plainId;
}

// =====================================================================
// Feature
// =====================================================================

annotation { "Feature Type Name" : "BOA slot + lacing" }
export const boaSlotLacing = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Shell body", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.shell is Query;

        annotation { "Name" : "Outer wall face(s) (optional, found automatically when empty)", "Filter" : EntityType.FACE && BodyType.SOLID }
        definition.outerFaces is Query;

        annotation { "Name" : "Guide points (spline through these, sorted by Z)", "Filter" : EntityType.VERTEX }
        definition.guidePoints is Query;

        annotation { "Name" : "Guide smoothing (fit degree, 0 = through every point)" }
        isInteger(definition.smoothDegree, SMOOTH_DEGREE_BOUNDS);

        annotation { "Name" : "Keep guide spline", "Default" : true }
        definition.keepGuide is boolean;

        annotation { "Group Name" : "Slot", "Collapsed By Default" : false }
        {
            annotation { "Name" : "Slot width" }
            isLength(definition.slotWidth, SLOT_WIDTH_BOUNDS);

            annotation { "Name" : "Start offset from low end (negative extends past it)" }
            isLength(definition.slotStartOffset, SIGNED_OFFSET_BOUNDS);

            annotation { "Name" : "End offset from high end (negative extends past it)" }
            isLength(definition.slotEndOffset, SIGNED_OFFSET_BOUNDS);

            annotation { "Name" : "Path points along slot (smoothness)" }
            isInteger(definition.slotSamples, SLOT_SAMPLE_BOUNDS);
        }

        annotation { "Name" : "Lacing tabs", "Default" : true }
        definition.makeTabs is boolean;

        if (definition.makeTabs)
        {
            annotation { "Name" : "BOA cable channel ID" }
            isLength(definition.cableId, CABLE_ID_BOUNDS);

            annotation { "Name" : "Channel centre height above surface (0 = half inset)" }
            isLength(definition.channelCentre, CHANNEL_CENTRE_BOUNDS);

            annotation { "Name" : "Max depth into shell (keep under wall thickness)" }
            isLength(definition.maxInset, MAX_INSET_BOUNDS);

            annotation { "Name" : "Tab wall thickness" }
            isLength(definition.tabWall, TAB_WALL_BOUNDS);

            annotation { "Name" : "Tab height (along arm)" }
            isLength(definition.tabHeight, TAB_HEIGHT_BOUNDS);

            annotation { "Name" : "Tab pairs" }
            isInteger(definition.tabCount, TAB_COUNT_BOUNDS);

            annotation { "Name" : "Gap from slot edge to tab" }
            isLength(definition.tabOffset, TAB_OFFSET_BOUNDS);

            annotation { "Name" : "Tab margin from slot's low end (lowest Z)" }
            isLength(definition.tabMarginLow, TAB_MARGIN_BOUNDS);

            annotation { "Name" : "Tab margin from slot's high end" }
            isLength(definition.tabMarginHigh, TAB_MARGIN_BOUNDS);

            annotation { "Name" : "Spacing" }
            definition.spacing is TabSpacing;

            if (definition.spacing == TabSpacing.CASCADE)
            {
                annotation { "Name" : "Cascade ratio (each gap vs the one below)" }
                isReal(definition.cascadeRatio, CASCADE_RATIO_BOUNDS);

                annotation { "Name" : "Reverse cascade (biggest gap at high end)", "Default" : false }
                definition.reverseCascade is boolean;
            }
        }

        annotation { "Name" : "Relief cut", "Default" : true }
        definition.makeRelief is boolean;

        if (definition.makeRelief)
        {
            annotation { "Name" : "Two points around the arm (e.g. both ends of one axis at the top station)", "Filter" : EntityType.VERTEX, "MaxNumberOfPicks" : 2 }
            definition.reliefPoints is Query;

            annotation { "Name" : "Direction to run around the arm", "Filter" : QueryFilterCompound.ALLOWS_DIRECTION, "MaxNumberOfPicks" : 1 }
            definition.reliefDirection is Query;

            annotation { "Name" : "Flip direction", "UIHint" : UIHint.OPPOSITE_DIRECTION }
            definition.reliefFlip is boolean;

            annotation { "Name" : "Top plane (optional, default world Z)", "Filter" : QueryFilterCompound.ALLOWS_DIRECTION, "MaxNumberOfPicks" : 1 }
            definition.topPlane is Query;

            annotation { "Name" : "Relief height" }
            isLength(definition.reliefHeight, RELIEF_HEIGHT_BOUNDS);

            annotation { "Name" : "Distance in from the picked points (toward the slot)" }
            isLength(definition.reliefInset, RELIEF_INSET_BOUNDS);

            annotation { "Name" : "Extra length past the far point" }
            isLength(definition.reliefExtra, RELIEF_EXTRA_BOUNDS);
        }

        annotation { "Name" : "Dial pad", "Default" : true }
        definition.makeDial is boolean;

        if (definition.makeDial)
        {
            annotation { "Name" : "Dial location", "Filter" : EntityType.VERTEX, "MaxNumberOfPicks" : 1 }
            definition.dialPoint is Query;

            annotation { "Name" : "Dial diameter" }
            isLength(definition.dialDiameter, DIAL_DIAMETER_BOUNDS);

            annotation { "Name" : "Pad height" }
            isLength(definition.padHeight, PAD_HEIGHT_BOUNDS);
        }

        annotation { "Group Name" : "Fillets", "Collapsed By Default" : false }
        {
            annotation { "Name" : "Tab / pad junction fillet (0 = none)" }
            isLength(definition.tabFillet, TAB_FILLET_BOUNDS);

            annotation { "Name" : "Slot corner fillet, top and mouth (0 = none)" }
            isLength(definition.cornerFillet, CORNER_FILLET_BOUNDS);
        }

        annotation { "Name" : "Debug: keep construction bodies (no booleans)" }
        definition.debug is boolean;
    }
    {
        const debug = definition.debug;
        const shell = definition.shell;
        const picked = !isQueryEmpty(context, definition.outerFaces);
        var surf = {
                "faces" : picked ? definition.outerFaces : qOwnedByBody(shell, EntityType.FACE),
                "picked" : picked,
                "centroid" : evApproximateCentroid(context, { "entities" : shell })
            };

        println("Step: guide spline");
        // =============================================================
        // 1. Guide spline through the picked points, low Z first
        // =============================================================
        var guidePts = [];
        for (var v in evaluateQuery(context, definition.guidePoints))
        {
            guidePts = append(guidePts, evVertexPoint(context, { "vertex" : v }));
        }
        if (size(guidePts) < 2)
        {
            throw regenError("Pick at least 2 guide points.", ["guidePoints"]);
        }
        guidePts = sort(guidePts, function(a, b) { return (a[2] - b[2]) / meter; });
        if (definition.smoothDegree > 0)
        {
            guidePts = smoothGuide(guidePts, definition.smoothDegree);
        }

        opFitSpline(context, id + "guide", { "points" : guidePts });
        const guideEdge = qCreatedBy(id + "guide", EntityType.EDGE);
        const guide = { "edge" : guideEdge, "length" : evLength(context, { "entities" : guideEdge }) };

        const along = normalize(guidePts[size(guidePts) - 1] - guidePts[0]);
        if (!surf.picked || !facesFollowGuide(context, surf.faces, guideEdge) || !pickedWall(context, surf.faces, shell, along, false))
        {
            if (surf.picked)
            {
                const pickMessage = "The picked outer wall face isn't the outer wall (a rebuild can move it), so the wall was found automatically. Clear or re-pick it to remove this.";
                println(pickMessage);
                reportFeatureWarning(context, id, pickMessage);
            }
            surf.faces = sideWall(context, shell, along, false);
            surf.picked = true;
        }

        const halfW = definition.slotWidth / 2;
        var sStart = definition.slotStartOffset / guide.length;
        var sEnd = 1 - definition.slotEndOffset / guide.length;

        // Relief placement comes first: the slot stops at the relief's
        // centre line (overriding the slot offset at that end), so the band
        // between the relief and the shell end stays solid.
        var relief = undefined;
        if (definition.makeRelief)
        {
            const reliefVerts = evaluateQuery(context, definition.reliefPoints);
            if (size(reliefVerts) != 2)
            {
                throw regenError("Pick exactly 2 points for the relief cut.", ["reliefPoints"]);
            }
            if (isQueryEmpty(context, definition.reliefDirection))
            {
                throw regenError("Pick a direction for the relief to run around the arm.", ["reliefDirection"]);
            }
            const p1 = evVertexPoint(context, { "vertex" : reliefVerts[0] });
            const p2 = evVertexPoint(context, { "vertex" : reliefVerts[1] });

            const nSamples = 200;
            var params = [];
            for (var i = 0; i <= nSamples; i += 1)
            {
                params = append(params, i / nSamples);
            }
            const gLines = evEdgeTangentLines(context, { "edge" : guideEdge, "parameters" : params, "arcLengthParameterization" : true });

            // Top plane normal, pointing out of the shell at the picked end.
            const c0 = (p1 + p2) / 2;
            var outward = isQueryEmpty(context, definition.topPlane) ? vector(0, 0, 1) : extractDirection(context, definition.topPlane);
            if (dot(c0 - gLines[nSamples / 2].origin, outward) < 0 * meter)
            {
                outward = -outward;
            }
            const nearHigh = norm(gLines[nSamples].origin - c0) < norm(gLines[0].origin - c0);

            // Relief centre plane: the inset distance in from the picked points.
            const centre = c0 - outward * definition.reliefInset;
            const h0 = dot(centre, outward);

            // Guide fraction where the guide crosses the centre plane.
            var bestI = 0;
            var bestD = 1e9;
            for (var i = 0; i <= nSamples; i += 1)
            {
                const d = abs(dot(gLines[i].origin, outward) - h0) / meter;
                if (d < bestD)
                {
                    bestD = d;
                    bestI = i;
                }
            }
            const sCentre = bestI / nSamples;
            relief = { "p1" : p1, "p2" : p2, "centre" : centre, "outward" : outward, "nearHigh" : nearHigh, "s" : sCentre,
                       "slotEnd" : gLines[bestI].origin };

            // Run the slot past the band; the slot cutter is then trimmed
            // flat at the band's top plane (see the slot trim below).
            const overshoot = (halfW + definition.reliefHeight / 2 + 3 * millimeter) / guide.length;
            if (nearHigh)
            {
                sEnd = sCentre + overshoot;
            }
            else
            {
                sStart = sCentre - overshoot;
            }
        }

        if (sEnd <= sStart)
        {
            throw regenError("Slot start and end offsets overlap.", ["slotStartOffset", "slotEndOffset"]);
        }

        println("Step: measuring the shell");
        // =============================================================
        // 2. Measure everything on the untouched shell
        // =============================================================
        // Tab stations (arc-length fractions along the guide).
        var stations = [];
        if (definition.makeTabs)
        {
            // Margins are measured from where the slot actually ends: at a
            // relief end that's the relief centre line, not the extra
            // length the slot cutter is built with before it's trimmed.
            const lowEnd = (relief != undefined && !relief.nearHigh) ? relief.s : sStart;
            const highEnd = (relief != undefined && relief.nearHigh) ? relief.s : sEnd;
            const a = lowEnd + definition.tabMarginLow / guide.length;
            const b = highEnd - definition.tabMarginHigh / guide.length;
            if (b < a)
            {
                throw regenError("Tab margins overlap -- they add up to more than the slot length.", ["tabMarginLow", "tabMarginHigh"]);
            }
            const isCascade = definition.spacing == TabSpacing.CASCADE;
            const ratio = isCascade ? definition.cascadeRatio : 1;
            const reverseCascade = isCascade && definition.reverseCascade == true;
            stations = tabStations(definition.tabCount, a, b, isCascade, ratio, reverseCascade);
        }

        // Slot cross-sections: evenly spaced, plus one exactly at every tab
        // station, so the slot and the tabs are built from the same frames.
        var sList = [];
        const samples = definition.slotSamples;
        for (var i = 0; i < samples; i += 1)
        {
            sList = append(sList, sStart + (sEnd - sStart) * i / (samples - 1));
        }
        sList = concatenateArrays([sList, stations]);
        sList = sort(sList, function(x, y) { return x - y; });
        const minGap = 0.5 * millimeter / guide.length;
        var sClean = [];
        for (var sv in sList)
        {
            if (size(sClean) == 0 || sv - sClean[size(sClean) - 1] > minGap)
            {
                sClean = append(sClean, sv);
            }
        }

        const slotFrames = consistentFrames(context, guide, sClean, surf);

        // Faces the sweeps lock their orientation to: only OUTER faces.
        // Locking to every shell face lets a sweep grab the inner wall
        // somewhere, flip 180 degrees and pinch shut. Without picked faces,
        // use the outer faces actually found along the slot.
        var lockFaceList = [];
        for (var f in slotFrames)
        {
            lockFaceList = append(lockFaceList, f.face);
        }
        const lockFaces = surf.picked ? surf.faces : qUnion(lockFaceList);

        // Tab rails: one curve per side of the slot, lying on the outer
        // surface at the tab offset (the same job as an intersection curve).
        // The tab profile is swept along these, so the tabs follow the
        // shell's curvature and twist and sit flush on it.
        var railPts = [[], []]; // [0] = side +1, [1] = side -1
        const tabRo = definition.makeTabs ? definition.cableId / 2 + definition.tabWall : 0 * meter;
        var stationFrames = [];
        if (size(stations) > 0)
        {
            const pad = (definition.tabHeight / 2 + 2 * millimeter) / guide.length;
            const r0 = stations[0] - pad;
            const r1 = stations[size(stations) - 1] + pad;
            var rList = [];
            for (var i = 0; i < TAB_RAIL_SAMPLES; i += 1)
            {
                rList = append(rList, r0 + (r1 - r0) * i / (TAB_RAIL_SAMPLES - 1));
            }
            for (var f in consistentFrames(context, guide, rList, surf))
            {
                for (var si = 0; si < 2; si += 1)
                {
                    const side = (si == 0) ? 1 : -1;
                    const approx = f.Q + f.l * side * (definition.slotWidth / 2 + definition.tabOffset + tabRo);
                    railPts[si] = append(railPts[si], surfaceFrame(context, surf, approx, f.t).Q);
                }
            }
            stationFrames = consistentFrames(context, guide, stations, surf);
        }

        var dialFrame = undefined;
        if (definition.makeDial)
        {
            if (isQueryEmpty(context, definition.dialPoint))
            {
                throw regenError("Pick a point for the dial pad.", ["dialPoint"]);
            }
            const dp = evVertexPoint(context, { "vertex" : definition.dialPoint });
            dialFrame = surfaceFrame(context, surf, dp, vector(0, 0, 1));
        }

        // =============================================================
        // 3. Build cutters and added bodies (shell untouched so far)
        // =============================================================

        // Slot cutter: one rectangle swept along a path on the surface, with
        // its orientation locked to the shell surface. (A loft between flat
        // sections warps its side walls wherever the arm twists, leaving
        // slivers; a locked sweep keeps the walls square to the surface at a
        // constant width.) The path runs through the slot frames' surface
        // points, which already include any extension past the guide ends.
        var slotPathPts = [];
        for (var f in slotFrames)
        {
            slotPathPts = append(slotPathPts, f.Q);
        }
        opFitSpline(context, id + "slotPath", { "points" : slotPathPts });
        const slotPath = qCreatedBy(id + "slotPath", EntityType.EDGE);

        // Profile at the path start. Sketch plane: normal = t, x = l, so
        // sketch y = t x l = n (outward).
        const slotIn = slotDepth(context, shell, slotFrames);
        const f0 = slotFrames[0];
        const slotSk = newSketchOnPlane(context, id + "slotSk", { "sketchPlane" : plane(f0.Q, f0.t, f0.l) });
        skRectangle(slotSk, "rect", {
                    "firstCorner" : vector(-halfW, -slotIn),
                    "secondCorner" : vector(halfW, SLOT_SWEEP_OUT)
                });
        skSolve(slotSk);

        const slotCutId = sweepOnRail(context, id + "slotSweep", id + "slotSweepPlain",
            qSketchRegion(id + "slotSk"), slotPath, lockFaces, "slot cutter", id, debug);
        var cutIds = [slotCutId];

        // Relief cut: a flat band between two planes parallel to the top
        // plane, running around the arm from the slot, plus a round end.
        var reliefIds = [];
        if (relief != undefined)
        {
            println("Step: relief cut");
            const up = relief.outward;
            const c = relief.centre;
            var u = relief.p1 - c;
            u = normalize(u - up * dot(u, up));
            const v = cross(up, u);

            const thS = angleAround(relief.slotEnd - c, u, v);
            var runDir = extractDirection(context, definition.reliefDirection);
            if (definition.reliefFlip)
            {
                runDir = -runDir;
            }
            const sigma = (wrapSigned(angleAround(runDir, u, v) - thS) >= 0) ? 1 : -1;

            // Run from the slot to whichever picked point is farther along
            // that direction, plus any extra length.
            // A picked point sitting right beside the slot measures as almost a
            // full turn away; treat it as zero so the relief doesn't wrap all
            // the way round.
            var d1 = wrapPositive(sigma * (angleAround(relief.p1 - c, u, v) - thS));
            var d2 = wrapPositive(sigma * (angleAround(relief.p2 - c, u, v) - thS));
            const nearSlot = 0.5; // radians (~30 degrees)
            if (d1 > 2 * PI - nearSlot)
            {
                d1 = 0;
            }
            if (d2 > 2 * PI - nearSlot)
            {
                d2 = 0;
            }
            const farPt = (d1 >= d2) ? relief.p1 : relief.p2;
            var farR = farPt - c;
            farR = norm(farR - up * dot(farR, up));
            const total = min(max(d1, d2) + definition.reliefExtra / farR, 2 * PI - 0.2);
            if (total < 0.05)
            {
                throw regenError("The relief has no length -- check the picked points and direction.", ["reliefPoints", "reliefDirection"]);
            }

            // Outer-surface points around the arm in the centre plane.
            const nPath = 48;
            var pathPts = [];
            var missed = 0;
            for (var k = 0; k < nPath; k += 1)
            {
                const th = (thS + sigma * total * k / (nPath - 1)) * radian;
                const dir = u * cos(th) + v * sin(th);
                var hits = [];
                try silent
                {
                    hits = evRaycast(context, { "entities" : surf.faces, "ray" : line(c, dir) });
                }
                var best = undefined;
                for (var hit in hits)
                {
                    if (best == undefined || norm(hit.intersection - c) > norm(best - c))
                    {
                        best = hit.intersection;
                    }
                }
                if (best == undefined)
                {
                    best = surfaceFrame(context, surf, c + dir * farR, up).Q;
                    missed += 1;
                }
                // Keep the point exactly in the centre plane.
                best = best - up * dot(best - c, up);
                pathPts = append(pathPts, best);
            }
            if (missed > 0)
            {
                println("Relief path: " ~ missed ~ " of " ~ nPath ~ " rays missed and used the nearest surface point instead.");
            }

            // Band outline in the plane: outer edge outside the surface,
            // inner edge inside the cavity, joined at both ends.
            const halfH = definition.reliefHeight / 2;
            const base = c - up * halfH;
            const toSk = function(p)
                {
                    return vector(dot(p - base, u), dot(p - base, v));
                };
            var outer2d = [];
            var inner2d = [];
            for (var p in pathPts)
            {
                const r = normalize(p - c);
                outer2d = append(outer2d, toSk(p + r * SLOT_CUT_OUT));
                inner2d = append(inner2d, toSk(p - r * SLOT_CUT_IN));
            }
            var innerRev = [];
            for (var i = size(inner2d) - 1; i >= 0; i -= 1)
            {
                innerRev = append(innerRev, inner2d[i]);
            }
            const bsk = newSketchOnPlane(context, id + "reliefSk", { "sketchPlane" : plane(base, up, u) });
            skFitSpline(bsk, "outer", { "points" : outer2d });
            skLineSegment(bsk, "endLine", { "start" : outer2d[size(outer2d) - 1], "end" : innerRev[0] });
            skFitSpline(bsk, "inner", { "points" : innerRev });
            skLineSegment(bsk, "startLine", { "start" : innerRev[size(innerRev) - 1], "end" : outer2d[0] });
            skSolve(bsk);
            opExtrude(context, id + "reliefBand", {
                        "entities" : qSketchRegion(id + "reliefSk"),
                        "direction" : up,
                        "endBound" : BoundingType.BLIND,
                        "endDepth" : definition.reliefHeight
                    });

            // Full-round end: a cylinder through the wall, axis radial, at
            // the far end of the band.
            const pEnd = pathPts[size(pathPts) - 1];
            const rEnd = normalize(pEnd - c);
            const esk = newSketchOnPlane(context, id + "reliefEndSk", {
                        "sketchPlane" : plane(pEnd - rEnd * SLOT_CUT_IN, rEnd, up)
                    });
            skCircle(esk, "c", { "center" : vector(0, 0) * millimeter, "radius" : halfH });
            skSolve(esk);
            opExtrude(context, id + "reliefEnd", {
                        "entities" : qSketchRegion(id + "reliefEndSk"),
                        "direction" : rEnd,
                        "endBound" : BoundingType.BLIND,
                        "endDepth" : SLOT_CUT_IN + SLOT_CUT_OUT
                    });

            // Slot trim tool: everything past the band's top plane, so the
            // slot top is flush with the relief top and the slot wall on the
            // far side runs straight up into the band (the corner fillet
            // then rounds it).
            const tsk = newSketchOnPlane(context, id + "slotTrimSk", { "sketchPlane" : plane(c + up * halfH, up, u) });
            skRectangle(tsk, "rect", { "firstCorner" : vector(-0.5, -0.5) * meter, "secondCorner" : vector(0.5, 0.5) * meter });
            skSolve(tsk);
            opExtrude(context, id + "slotTrim", {
                        "entities" : qSketchRegion(id + "slotTrimSk"),
                        "direction" : up,
                        "endBound" : BoundingType.BLIND,
                        "endDepth" : 0.5 * meter
                    });

            reliefIds = [id + "reliefBand", id + "reliefEnd"];
            cutIds = concatenateArrays([cutIds, reliefIds]);
        }

        // Lacing tabs: closed tubes. Per side, a solid round (flat underside
        // cut flat at the max depth) and a bore are swept along the rail
        // with their orientation locked to the shell surface. One box per
        // station then trims both into individual tabs.
        var addIds = [];
        var rodIds = [];
        var boreIds = [];
        var tabBoxIds = [];
        if (size(stations) > 0)
        {
            const ri = definition.cableId / 2;
            const ro = tabRo;
            const hc = definition.channelCentre; // bore centre above the surface (0 = half inset)
            const chordY = -definition.maxInset; // nothing goes deeper than this into the shell

            for (var si = 0; si < 2; si += 1)
            {
                const side = (si == 0) ? 1 : -1;
                const sideName = (si == 0) ? "A" : "B";

                const railId = id + ("rail" ~ sideName);
                opFitSpline(context, railId, { "points" : railPts[si] });
                const railEdge = qCreatedBy(railId, EntityType.EDGE);

                const start = evEdgeTangentLine(context, { "edge" : railEdge, "parameter" : 0, "arcLengthParameterization" : true });
                var fr = surfaceFrame(context, surf, start.origin, start.direction);
                if (dot(fr.n, stationFrames[0].n) < 0)
                {
                    fr.n = -fr.n;
                    fr.l = -fr.l;
                }
                // Sketch y = outward normal (plane normal flips with the side).
                const sp = plane(start.origin, fr.t * side, fr.l * side);

                // Tab body and bore: circles around the bore centre, both cut
                // flat at the max depth so neither breaks through the wall.
                const rodSk = newSketchOnPlane(context, id + ("rodSk" ~ sideName), { "sketchPlane" : sp });
                skClippedCircle(rodSk, "rod", hc, ro, chordY);
                skSolve(rodSk);

                const boreSk = newSketchOnPlane(context, id + ("boreSk" ~ sideName), { "sketchPlane" : sp });
                // Bore floor sits 0.1 mm above the tube's flat underside so the two
                // faces never coincide (coincident faces make booleans fail).
                skClippedCircle(boreSk, "bore", hc, ri, chordY + 0.1 * millimeter);
                skSolve(boreSk);

                const rodId = sweepOnRail(context, id + ("tabRod" ~ sideName), id + ("tabRodPlain" ~ sideName),
                    qSketchRegion(id + ("rodSk" ~ sideName)), railEdge, lockFaces, "lacing tab, side " ~ sideName, id, debug);
                const boreId = sweepOnRail(context, id + ("tabBore" ~ sideName), id + ("tabBorePlain" ~ sideName),
                    qSketchRegion(id + ("boreSk" ~ sideName)), railEdge, lockFaces, "cable bore, side " ~ sideName, id, debug);
                rodIds = append(rodIds, rodId);
                boreIds = append(boreIds, boreId);
                addIds = append(addIds, rodId);
            }

            // One box per station; everything outside the boxes is trimmed
            // away. Sketches first, then extrudes: Onshape needs all
            // operations under one parent ID (tabBox) to run back to back.
            const reach = halfW + definition.tabOffset + 2 * ro + 5 * millimeter;
            for (var k = 0; k < size(stationFrames); k += 1)
            {
                const f = stationFrames[k];
                const sk = newSketchOnPlane(context, id + ("tabBoxSk" ~ k), {
                            "sketchPlane" : plane(f.Q - f.t * (definition.tabHeight / 2), f.t, f.l)
                        });
                skRectangle(sk, "rect", {
                            "firstCorner" : vector(-reach, -(abs(hc) + 2 * ro + 10 * millimeter)),
                            "secondCorner" : vector(reach, abs(hc) + 2 * ro + 10 * millimeter)
                        });
                skSolve(sk);
            }
            for (var k = 0; k < size(stationFrames); k += 1)
            {
                const boxId = id + "tabBox" + ("b" ~ k);
                opExtrude(context, boxId, {
                            "entities" : qSketchRegion(id + ("tabBoxSk" ~ k)),
                            "direction" : stationFrames[k].t,
                            "endBound" : BoundingType.BLIND,
                            "endDepth" : definition.tabHeight
                        });
                tabBoxIds = append(tabBoxIds, boxId);
            }
        }

        // Dial pad: extruded inward until it meets the shell surface, so its
        // underside follows the surface curvature exactly.
        if (dialFrame != undefined)
        {
            println("Step: dial pad");
            const fd = dialFrame;
            const sk = newSketchOnPlane(context, id + "dialSk", {
                        "sketchPlane" : plane(fd.Q + fd.n * definition.padHeight, fd.n, perpendicularVector(fd.n))
                    });
            skCircle(sk, "pad", { "center" : vector(0, 0) * millimeter, "radius" : definition.dialDiameter / 2 });
            skSolve(sk);

            opExtrude(context, id + "dialPad", {
                        "entities" : qSketchRegion(id + "dialSk"),
                        "direction" : -fd.n,
                        "endBound" : BoundingType.UP_TO_SURFACE,
                        "endBoundEntity" : fd.face
                    });
            addIds = append(addIds, id + "dialPad");
        }

        // =============================================================
        // 4. Booleans and fillets
        // =============================================================
        if (!debug && size(rodIds) > 0)
        {
            println("Step: trimming the tabs");
            var boxes = [];
            for (var bid in tabBoxIds)
            {
                boxes = append(boxes, qBodyType(qCreatedBy(bid, EntityType.BODY), BodyType.SOLID));
            }
            var rods = [];
            for (var rid in rodIds)
            {
                rods = append(rods, qBodyType(qCreatedBy(rid, EntityType.BODY), BodyType.SOLID));
            }
            var bores = [];
            for (var bid in boreIds)
            {
                bores = append(bores, qBodyType(qCreatedBy(bid, EntityType.BODY), BodyType.SOLID));
            }
            if (size(boxes) > 1)
            {
                opBoolean(context, id + "joinTabBoxes", {
                            "tools" : qUnion(boxes),
                            "operationType" : BooleanOperationType.UNION
                        });
            }
            const boxTools = qBodyType(qCreatedBy(id + "tabBox", EntityType.BODY), BodyType.SOLID);
            opBoolean(context, id + "trimRods", {
                        "tools" : boxTools,
                        "targets" : qUnion(rods),
                        "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                        "keepTools" : true
                    });
            opBoolean(context, id + "trimBores", {
                        "tools" : boxTools,
                        "targets" : qUnion(bores),
                        "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT
                    });
        }

        if (!debug && relief != undefined)
        {
            println("Step: trimming the slot at the relief");
            opBoolean(context, id + "slotTrimCut", {
                        "tools" : qBodyType(qCreatedBy(id + "slotTrim", EntityType.BODY), BodyType.SOLID),
                        "targets" : qBodyType(qCreatedBy(slotCutId, EntityType.BODY), BodyType.SOLID),
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }

        if (!debug)
        {
            var cutBodies = [];
            for (var cid in cutIds)
            {
                cutBodies = append(cutBodies, qBodyType(qCreatedBy(cid, EntityType.BODY), BodyType.SOLID));
            }
            println("Step: cutting the slot and relief");
            opBoolean(context, id + "cut", {
                        "tools" : qUnion(cutBodies),
                        "targets" : shell,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });

            // Slot corners: only the edges that run through the wall where
            // the slot meets the relief (top) and the shell's end (mouth).
            // The slot's long edges along the surface are left sharp.
            println("Step: slot corner fillets");
            var cutFaceSources = [qCreatedBy(id + "cut", EntityType.FACE)];
            for (var cid in cutIds)
            {
                cutFaceSources = append(cutFaceSources, qCreatedBy(cid, EntityType.FACE));
            }
            const cutFaces = qIntersection([qUnion(cutFaceSources), qOwnedByBody(shell, EntityType.FACE)]);
            const cornerEdges = throughWallCorners(context, cutFaces, lockFaces);
            println("Slot corner edges found: " ~ size(evaluateQuery(context, cornerEdges)));
            filletWithFallback(context, id + "cornerFillet", cornerEdges, definition.cornerFillet, "slot corner", id);

            if (size(addIds) > 0)
            {
                var addBodies = [];
                var addFaces = [];
                for (var aid in addIds)
                {
                    addBodies = append(addBodies, qBodyType(qCreatedBy(aid, EntityType.BODY), BodyType.SOLID));
                    addFaces = append(addFaces, qCreatedBy(aid, EntityType.FACE));
                }
                addFaces = append(addFaces, qCreatedBy(id + "trimRods", EntityType.FACE));
                // Shell listed first so the merged body keeps the shell's identity.
                println("Step: joining tabs and dial pad");
                opBoolean(context, id + "join", {
                            "tools" : qUnion(concatenateArrays([[shell], addBodies])),
                            "operationType" : BooleanOperationType.UNION
                        });

                // Bores go through the tabs and, if sunk, into the shell.
                const boreBodies = qBodyType(qCreatedBy(id + "trimBores", EntityType.BODY), BodyType.SOLID);
                var boreQ = [boreBodies];
                for (var bid in boreIds)
                {
                    boreQ = append(boreQ, qBodyType(qCreatedBy(bid, EntityType.BODY), BodyType.SOLID));
                }
                if (size(boreIds) > 0)
                {
                    println("Step: cutting the cable bores");
                    opBoolean(context, id + "boreCut", {
                                "tools" : qUnion(boreQ),
                                "targets" : shell,
                                "operationType" : BooleanOperationType.SUBTRACTION
                            });
                }

                // Tab / pad faces that survived the union, plus any faces the
                // union itself created along the junctions.
                println("Step: tab and pad fillets");
                const tabFaces = qIntersection([
                            qUnion(concatenateArrays([addFaces, [qCreatedBy(id + "join", EntityType.FACE)]])),
                            qOwnedByBody(shell, EntityType.FACE)
                        ]);
                println("Tab / pad faces found for filleting: " ~ size(evaluateQuery(context, tabFaces)));
                filletWithFallback(context, id + "tabFillet", boundaryEdges(context, tabFaces), definition.tabFillet, "tab / pad junction", id);
            }
        }

        // =============================================================
        // 5. Cleanup: construction sketches (and the guide, if not kept)
        // =============================================================
        if (!debug)
        {
            const created = qCreatedBy(id, EntityType.BODY);
            var junk = qUnion([
                    qBodyType(created, BodyType.SHEET),
                    qBodyType(created, BodyType.WIRE),
                    qBodyType(created, BodyType.POINT)
                ]);
            if (definition.keepGuide)
            {
                junk = qSubtraction(junk, qCreatedBy(id + "guide", EntityType.BODY));
            }
            if (!isQueryEmpty(context, junk))
            {
                opDeleteBodies(context, id + "cleanup", { "entities" : junk });
            }
        }
    });
