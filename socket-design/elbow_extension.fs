FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Elbow side extensions
//
// Takes the shell's full bottom outline (one or more connected edges) and
// builds two side pieces that extend past the bottom to hold the elbow.
//
// The pieces are placed with a reference axis across the bottom face: the
// world X axis projected onto the bottom plane, through the outline's center
// (optionally rotated). Each piece spans +/- "Side half-angle" around one end
// of that axis, trimmed by rays from the center, so the trim is symmetric
// even though the arcs differ on an ellipse.
//
// Each piece is built from matched point pairs (top point -> its own bottom
// point), so it can't twist or bow. Each piece is a solid wall section whose
// top face lies exactly in the bottom face plane, inward by the wall thickness
// (#shell_thickness by default), merged into the shell (shell keeps
// its identity), and filleted at the joint. One slot is cut straight across
// along the reference axis, through both pieces, so the holes line up.
//
// Turn on "Debug" to see the pieces before merging and cutting.

const LENGTH_BOUNDS_ELBOW = { (meter) : [1e-4, 0.02, 1], (centimeter) : 2, (millimeter) : 20, (inch) : 0.8 } as LengthBoundSpec;
const FLARE_BOUNDS = { (meter) : [-0.1, 0.002, 0.1], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const THICKNESS_BOUNDS = { (meter) : [1e-5, 0.002, 0.1], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const JOINT_FILLET_BOUNDS = { (meter) : [1e-5, 0.001, 0.05], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const SLOT_WIDTH_BOUNDS = { (meter) : [1e-4, 0.005, 0.1], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.2 } as LengthBoundSpec;
const SLOT_LENGTH_BOUNDS = { (meter) : [1e-4, 0.012, 0.5], (centimeter) : 1.2, (millimeter) : 12, (inch) : 0.5 } as LengthBoundSpec;
const SLOT_POS_BOUNDS = { (meter) : [0, 0.01, 1], (centimeter) : 1, (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const SLOT_SIDE_BOUNDS = { (meter) : [-1, 0, 1], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const HALF_ANGLE_BOUNDS = { (degree) : [0.5, 30, 89], (radian) : 0.5236 } as AngleBoundSpec;
const ROTATION_BOUNDS = { (degree) : [-180, 0, 180], (radian) : 0 } as AngleBoundSpec;
const SAMPLE_BOUNDS_ELBOW = { (unitless) : [50, 400, 4000] } as IntegerBoundSpec;

const CURVE_POINTS = 40;      // matched points per piece edge curve

annotation { "Feature Type Name" : "Elbow side extensions" }
export const elbowSideExtensions = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Bottom outline (full outer edge, one or more edges)", "Filter" : EntityType.EDGE }
        definition.outline is Query;

        annotation { "Name" : "Shell part", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.shell is Query;

        annotation { "Name" : "Side half-angle (from X axis toward Y)" }
        isAngle(definition.halfAngle, HALF_ANGLE_BOUNDS);

        annotation { "Name" : "Reference axis rotation (0 = world X)" }
        isAngle(definition.axisRotation, ROTATION_BOUNDS);

        annotation { "Name" : "Length" }
        isLength(definition.length, LENGTH_BOUNDS_ELBOW);

        annotation { "Name" : "Flare offset (outward at the end, negative tapers in)" }
        isLength(definition.flare, FLARE_BOUNDS);

        annotation { "Name" : "Use #shell_thickness for wall thickness", "Default" : true }
        definition.useShellVar is boolean;

        if (!definition.useShellVar)
        {
            annotation { "Name" : "Wall thickness" }
            isLength(definition.thickness, THICKNESS_BOUNDS);
        }

        annotation { "Name" : "Fillet outside joint", "Default" : true }
        definition.addOuterFillet is boolean;

        if (definition.addOuterFillet)
        {
            annotation { "Name" : "Outside joint fillet radius" }
            isLength(definition.outerFilletRadius, JOINT_FILLET_BOUNDS);
        }

        annotation { "Name" : "Fillet inside joint", "Default" : true }
        definition.addInnerFillet is boolean;

        if (definition.addInnerFillet)
        {
            annotation { "Name" : "Inside joint fillet radius" }
            isLength(definition.innerFilletRadius, JOINT_FILLET_BOUNDS);
        }

        annotation { "Name" : "Add slot (through both pieces)", "Default" : true }
        definition.addSlot is boolean;

        if (definition.addSlot)
        {
            annotation { "Name" : "Slot width" }
            isLength(definition.slotWidth, SLOT_WIDTH_BOUNDS);

            annotation { "Name" : "Slot length (along the extension)" }
            isLength(definition.slotLength, SLOT_LENGTH_BOUNDS);

            annotation { "Name" : "Center slot along the length", "Default" : true }
            definition.centerSlot is boolean;

            if (!definition.centerSlot)
            {
                annotation { "Name" : "Slot center distance from joint" }
                isLength(definition.slotFromJoint, SLOT_POS_BOUNDS);
            }

            annotation { "Name" : "Slot sideways offset (along Y)" }
            isLength(definition.slotSideOffset, SLOT_SIDE_BOUNDS);
        }

        annotation { "Name" : "Flip extend direction (use if it grows into the shell)" }
        definition.flipExtend is boolean;

        annotation { "Name" : "Flip thickness side (use if the wall grows outward)" }
        definition.flipThickness is boolean;

        annotation { "Name" : "Outline samples (accuracy)" }
        isInteger(definition.sampleCount, SAMPLE_BOUNDS_ELBOW);

        annotation { "Name" : "Debug: keep construction, no merge or cuts" }
        definition.debug is boolean;
    }
    {
        const debug = definition.debug;

        if (size(evaluateQuery(context, definition.outline)) == 0)
        {
            throw regenError("Select the bottom outline.", ["outline"]);
        }
        if (size(evaluateQuery(context, definition.shell)) == 0)
        {
            throw regenError("Select the shell part.", ["shell"]);
        }
        const shell = definition.shell;

        var thicknessValue = undefined;
        if (definition.useShellVar)
        {
            thicknessValue = try silent(getVariable(context, "shell_thickness"));
            if (thicknessValue == undefined)
            {
                throw regenError("Variable #shell_thickness wasn't found. Define it above this feature, or untick the option and type a thickness.", ["useShellVar"]);
            }
        }
        else
        {
            thicknessValue = definition.thickness;
        }
        const thick = thicknessValue / meter;
        const L = definition.length / meter;
        const flare = definition.flare / meter;

        // ---------- Outline, its plane, center and reference axes ----------
        const loop = sampleChain(context, definition.outline, definition.sampleCount).pts;
        const nL = size(loop);
        const pl = loopPlane(loop);
        const nP = pl.normal;
        const c = pl.center;

        const shellCentroid = evApproximateCentroid(context, { "entities" : shell }) / meter;
        var ext = nP;
        if (dot(ext, c - shellCentroid) < 0)
        {
            ext = -ext;
        }
        if (definition.flipExtend)
        {
            ext = -ext;
        }

        // World X projected onto the bottom plane, then rotated about its normal.
        var x0 = vector(1, 0, 0) - nP * dot(vector(1, 0, 0), nP);
        if (norm(x0) < 1e-6)
        {
            x0 = vector(0, 1, 0) - nP * dot(vector(0, 1, 0), nP);
        }
        x0 = normalize(x0);
        const y0 = cross(nP, x0);
        const rot = definition.axisRotation;
        const X = normalize(x0 * cos(rot) + y0 * sin(rot));
        const Y = cross(nP, X);

        // Outline in 2D (center at origin).
        var loop2 = [];
        for (var p in loop)
        {
            loop2 = append(loop2, vector(dot(p - c, X), dot(p - c, Y)));
        }

        // ---------- Build the two side pieces ----------
        const halfA = definition.halfAngle / radian;
        var pieces = [];
        var pieceFaces = [];
        for (var side = 0; side < 2; side += 1)
        {
            const center = (side == 0) ? 0 : PI;
            const pid = id + ("piece" ~ side);

            // Points on the outline along rays from the center, evenly spaced in angle.
            var arcPts = [];
            for (var j = 0; j < CURVE_POINTS; j += 1)
            {
                const phi = center - halfA + 2 * halfA * j / (CURVE_POINTS - 1);
                const hit = rayHit(loop2, vector(cos(phi * radian), sin(phi * radian)));
                if (hit == undefined)
                {
                    throw regenError("A trim ray missed the outline. Make sure the outline is a closed loop around its center.", ["outline"]);
                }
                arcPts = append(arcPts, c + X * hit[0] + Y * hit[1]);
            }

            // Inward direction (toward the center, in the bottom plane) at each point.
            var nIns = [];
            for (var j = 0; j < CURVE_POINTS; j += 1)
            {
                const prev = arcPts[max(0, j - 1)];
                const next = arcPts[min(CURVE_POINTS - 1, j + 1)];
                const tan = normalize(next - prev);
                var nIn = normalize(cross(nP, tan));
                if (dot(nIn, c - arcPts[j]) < 0)
                {
                    nIn = -nIn;
                }
                if (definition.flipThickness)
                {
                    nIn = -nIn;
                }
                nIns = append(nIns, nIn);
            }

            // Matched outer/inner points at the joint and at the far end.
            var topOuter = [];
            var topInner = [];
            var botOuter = [];
            var botInner = [];
            for (var j = 0; j < CURVE_POINTS; j += 1)
            {
                const po = arcPts[j];
                const pb = po + ext * L - nIns[j] * flare;
                topOuter = append(topOuter, po);
                topInner = append(topInner, po + nIns[j] * thick);
                botOuter = append(botOuter, pb);
                botInner = append(botInner, pb + nIns[j] * thick);
            }

            // Closed wall profiles: one exactly in the bottom face's plane (so the
            // piece sits flat against the shell), one at the far end.
            const secTop = { "origin" : c, "normal" : nP };
            const secBot = { "origin" : c + ext * L, "normal" : nP };
            wallProfileSketch(context, pid + "skTop", secTop, X, Y, topOuter, topInner);
            wallProfileSketch(context, pid + "skBot", secBot, X, Y, botOuter, botInner);

            opLoft(context, pid + "loft", {
                        "profileSubqueries" : [qSketchRegion(pid + "skTop"), qSketchRegion(pid + "skBot")]
                    });
            pieces = append(pieces, qBodyType(qCreatedBy(pid + "loft", EntityType.BODY), BodyType.SOLID));
            pieceFaces = append(pieceFaces, qCreatedBy(pid + "loft", EntityType.FACE));
        }

        if (debug)
        {
            return;
        }

        // ---------- Merge (shell first keeps its identity) ----------
        opBoolean(context, id + "merge", {
                    "tools" : qUnion(concatenateArrays([[shell], pieces])),
                    "operationType" : BooleanOperationType.UNION
                });

        // ---------- Joint fillets ----------
        if (definition.addOuterFillet || definition.addInnerFillet)
        {
            // Edges are re-found before each fillet, because a fillet replaces the
            // edges around it. Joint seams lie exactly in the bottom face's plane,
            // so fillet edges (which sit a radius away from it) are never picked up.
            const jointPlane = { "origin" : c, "normal" : nP };
            if (definition.addInnerFillet)
            {
                const sorted = classifyJointEdges(context, qUnion(pieceFaces), jointPlane, c, X, Y, loop2, thick);
                println("Joint edges: " ~ size(sorted.outer) ~ " outside, " ~ size(sorted.inner) ~ " inside");
                filletWithFallback(context, id + "innerFillet", qUnion(sorted.inner), definition.innerFilletRadius, "inside joint", id);
            }
            if (definition.addOuterFillet)
            {
                const sorted = classifyJointEdges(context, qUnion(pieceFaces), jointPlane, c, X, Y, loop2, thick);
                filletWithFallback(context, id + "outerFillet", qUnion(sorted.outer), definition.outerFilletRadius, "outside joint", id);
            }
        }

        // ---------- Slot straight across both pieces, along the reference axis ----------
        if (definition.addSlot)
        {
            var reach = 0;
            for (var p in loop)
            {
                reach = max(reach, norm(p - c));
            }
            reach = reach + abs(flare) + thick;

            const d = definition.centerSlot ? L / 2 : definition.slotFromJoint / meter;
            const mid = c + ext * d + Y * (definition.slotSideOffset / meter);

            const margins = [0.005, 0.0063, 0.0071, 0.0089];
            var done = false;
            for (var a = 0; a < size(margins); a += 1)
            {
                if (done)
                {
                    break;
                }
                const sid = id + ("slot" ~ a);
                const origin = mid - X * (reach + margins[a]);
                const sk = newSketchOnPlane(context, sid + "sketch", {
                            "sketchPlane" : plane(origin * meter, X, Y)
                        });
                // Sketch x = Y (slot width), sketch y = along the extension (slot length).
                drawStadium(sk, definition.slotWidth / meter, definition.slotLength / meter);
                skSolve(sk);
                opExtrude(context, sid + "extrude", {
                            "entities" : qSketchRegion(sid + "sketch"),
                            "direction" : X,
                            "endBound" : BoundingType.BLIND,
                            "endDepth" : (2 * (reach + margins[a])) * meter
                        });
                const tool = qBodyType(qCreatedBy(sid + "extrude", EntityType.BODY), BodyType.SOLID);
                try silent
                {
                    opBoolean(context, sid + "cut", {
                                "tools" : tool,
                                "targets" : shell,
                                "operationType" : BooleanOperationType.SUBTRACTION
                            });
                    done = true;
                }
                if (!done && size(evaluateQuery(context, tool)) > 0)
                {
                    opDeleteBodies(context, sid + "del", { "entities" : tool });
                }
            }
            if (!done)
            {
                reportFeatureWarning(context, id, "Could not cut the slot. Check that it fits within the side pieces.");
            }
        }

        // ---------- Clean up construction curves, surfaces and sketches ----------
        const created = qCreatedBy(id, EntityType.BODY);
        const leftovers = qUnion([
                    qBodyType(created, BodyType.SHEET),
                    qBodyType(created, BodyType.WIRE),
                    qBodyType(created, BodyType.POINT)
                ]);
        if (size(evaluateQuery(context, leftovers)) > 0)
        {
            opDeleteBodies(context, id + "cleanup", { "entities" : leftovers });
        }
    });

// Closed wall cross-section in a plane: outer curve, end line, inner curve
// (reversed), start line. All points must lie in the plane.
function wallProfileSketch(context is Context, sketchId is Id, sec is map, X is Vector, Y is Vector, outer is array, inner is array)
{
    const sk = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : plane(sec.origin * meter, sec.normal, X)
            });
    var o2 = [];
    for (var p in outer)
    {
        o2 = append(o2, vector(dot(p - sec.origin, X), dot(p - sec.origin, Y)) * meter);
    }
    var i2 = [];
    for (var k = size(inner) - 1; k >= 0; k -= 1)
    {
        const p = inner[k];
        i2 = append(i2, vector(dot(p - sec.origin, X), dot(p - sec.origin, Y)) * meter);
    }
    skFitSpline(sk, "outer", { "points" : o2 });
    skLineSegment(sk, "endLine", { "start" : o2[size(o2) - 1], "end" : i2[0] });
    skFitSpline(sk, "inner", { "points" : i2 });
    skLineSegment(sk, "startLine", { "start" : i2[size(i2) - 1], "end" : o2[0] });
    skSolve(sk);
}

// Plane and center of a closed sampled outline.
function loopPlane(loop is array) returns map
{
    const n = size(loop);
    const a = loop[0];
    const b = loop[floor(n / 3)];
    const d = loop[floor(2 * n / 3)];
    const nrm = cross(b - a, d - a);
    if (norm(nrm) < 1e-12)
    {
        throw regenError("The outline is straight, so its plane can't be determined.", ["outline"]);
    }
    var sum = vector(0, 0, 0);
    for (var p in loop)
    {
        sum = sum + p;
    }
    return { "normal" : normalize(nrm), "center" : sum / n };
}

// First hit of a ray from the 2D origin with the closed 2D polyline, as a 2D point.
function rayHit(loop2 is array, dir is Vector)
{
    var best = undefined;
    var bestT = 1e9;
    for (var i = 0; i < size(loop2) - 1; i += 1)
    {
        const a = loop2[i];
        const e = loop2[i + 1] - a;
        const den = dir[0] * e[1] - dir[1] * e[0];
        if (abs(den) < 1e-15)
        {
            continue;
        }
        // Solve t*dir = a + s*e
        const t = (a[0] * e[1] - a[1] * e[0]) / den;
        const s = (a[0] * dir[1] - a[1] * dir[0]) / den;
        if (t > 0 && s >= 0 && s <= 1 && t < bestT)
        {
            bestT = t;
            best = dir * t;
        }
    }
    return best;
}

// =====================================================================
// Helpers
// =====================================================================

// Samples each selected edge, chains them end to end into one ordered curve
// (flipping edges as needed), then resamples the whole chain evenly by length.
function sampleChain(context is Context, edgesQuery is Query, count is number) returns map
{
    const edges = evaluateQuery(context, edgesQuery);
    const perEdge = max(20, floor(count / max(1, size(edges))) + 1);

    var params = [];
    for (var i = 0; i <= perEdge; i += 1)
    {
        params = append(params, i / perEdge);
    }

    // Sample every edge.
    var pieces = [];
    for (var e in edges)
    {
        const lines = evEdgeTangentLines(context, { "edge" : e, "parameters" : params });
        var p = [];
        var t = [];
        for (var line in lines)
        {
            p = append(p, line.origin / meter);
            t = append(t, line.direction);
        }
        pieces = append(pieces, { "pts" : p, "tans" : t });
    }

    // Chain: start with the first edge, keep attaching whichever remaining edge
    // touches either end of the chain.
    const tol = 1e-5;
    var chainPts = pieces[0].pts;
    var chainTans = pieces[0].tans;
    var used = [true];
    for (var i = 1; i < size(pieces); i += 1)
    {
        used = append(used, false);
    }

    for (var round = 1; round < size(pieces); round += 1)
    {
        var attached = false;
        for (var j = 0; j < size(pieces); j += 1)
        {
            if (used[j] || attached)
            {
                continue;
            }
            const pp = pieces[j].pts;
            const pt = pieces[j].tans;
            const last = size(pp) - 1;
            const chainStart = chainPts[0];
            const chainEnd = chainPts[size(chainPts) - 1];

            if (norm(pp[0] - chainEnd) < tol)
            {
                for (var k = 1; k <= last; k += 1)
                {
                    chainPts = append(chainPts, pp[k]);
                    chainTans = append(chainTans, pt[k]);
                }
                attached = true;
            }
            else if (norm(pp[last] - chainEnd) < tol)
            {
                for (var k = last - 1; k >= 0; k -= 1)
                {
                    chainPts = append(chainPts, pp[k]);
                    chainTans = append(chainTans, -pt[k]);
                }
                attached = true;
            }
            else if (norm(pp[last] - chainStart) < tol)
            {
                var newPts = [];
                var newTans = [];
                for (var k = 0; k < last; k += 1)
                {
                    newPts = append(newPts, pp[k]);
                    newTans = append(newTans, pt[k]);
                }
                chainPts = concatenateArrays([newPts, chainPts]);
                chainTans = concatenateArrays([newTans, chainTans]);
                attached = true;
            }
            else if (norm(pp[0] - chainStart) < tol)
            {
                var newPts = [];
                var newTans = [];
                for (var k = last; k > 0; k -= 1)
                {
                    newPts = append(newPts, pp[k]);
                    newTans = append(newTans, -pt[k]);
                }
                chainPts = concatenateArrays([newPts, chainPts]);
                chainTans = concatenateArrays([newTans, chainTans]);
                attached = true;
            }

            if (attached)
            {
                used[j] = true;
            }
        }
        if (!attached)
        {
            throw regenError("The selected arc edges don't connect end to end.", ["arc"]);
        }
    }

    // Resample evenly by length so every part of the chain gets the same density.
    var cum = [0];
    for (var i = 1; i < size(chainPts); i += 1)
    {
        cum = append(cum, cum[i - 1] + norm(chainPts[i] - chainPts[i - 1]));
    }
    const total = cum[size(cum) - 1];

    var outPts = [];
    var outTans = [];
    var seg = 0;
    for (var i = 0; i <= count; i += 1)
    {
        const target = total * i / count;
        while (seg < size(cum) - 2 && cum[seg + 1] < target)
        {
            seg += 1;
        }
        const span = cum[seg + 1] - cum[seg];
        const f = (span > 0) ? (target - cum[seg]) / span : 0;
        outPts = append(outPts, chainPts[seg] + (chainPts[seg + 1] - chainPts[seg]) * f);
        outTans = append(outTans, normalize(chainTans[seg] + (chainTans[seg + 1] - chainTans[seg]) * f));
    }
    return { "pts" : outPts, "tans" : outTans };
}

// Rounded slot centered at the sketch origin: width along x, length along y.
function drawStadium(sk is Sketch, w is number, l is number)
{
    const r = min(w, l) / 2;
    if (abs(w - l) < 1e-9)
    {
        skCircle(sk, "c", { "center" : vector(0, 0) * meter, "radius" : r * meter });
    }
    else if (l > w)
    {
        const h = l / 2 - r;
        skLineSegment(sk, "l1", { "start" : vector(-r, -h) * meter, "end" : vector(-r, h) * meter });
        skArc(sk, "a1", { "start" : vector(-r, h) * meter, "mid" : vector(0, h + r) * meter, "end" : vector(r, h) * meter });
        skLineSegment(sk, "l2", { "start" : vector(r, h) * meter, "end" : vector(r, -h) * meter });
        skArc(sk, "a2", { "start" : vector(r, -h) * meter, "mid" : vector(0, -h - r) * meter, "end" : vector(-r, -h) * meter });
    }
    else
    {
        const h = w / 2 - r;
        skLineSegment(sk, "l1", { "start" : vector(-h, r) * meter, "end" : vector(h, r) * meter });
        skArc(sk, "a1", { "start" : vector(h, r) * meter, "mid" : vector(h + r, 0) * meter, "end" : vector(h, -r) * meter });
        skLineSegment(sk, "l2", { "start" : vector(h, -r) * meter, "end" : vector(-h, -r) * meter });
        skArc(sk, "a2", { "start" : vector(-h, -r) * meter, "mid" : vector(-h - r, 0) * meter, "end" : vector(-h, r) * meter });
    }
}

// Edges where the piece meets the shell: they border a piece face and a
// non-piece face, and sit at the joint plane.
function findJointEdges(context is Context, pieceFaces is Query, plane0 is map) returns array
{
    var keep = [];
    for (var e in evaluateQuery(context, qAdjacent(pieceFaces, AdjacencyType.EDGE, EntityType.EDGE)))
    {
        const others = qSubtraction(qAdjacent(e, AdjacencyType.EDGE, EntityType.FACE), pieceFaces);
        if (size(evaluateQuery(context, others)) == 0)
        {
            continue;
        }
        const p = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin / meter;
        if (abs(dot(p - plane0.origin, plane0.normal)) < 1e-4 && !isSmoothEdge(context, e, p))
        {
            keep = append(keep, e);
        }
    }
    return keep;
}

// True when the two faces at this edge meet (nearly) flat, e.g. the outer seam
// when the piece carries straight on from the shell with no flare. There's no
// corner to round there, and trying to fillet it would fail the whole group.
function isSmoothEdge(context is Context, e is Query, p is Vector) returns boolean
{
    const faces = evaluateQuery(context, qAdjacent(e, AdjacencyType.EDGE, EntityType.FACE));
    if (size(faces) != 2)
    {
        return false;
    }
    var normals = [];
    for (var f in faces)
    {
        const side = evDistance(context, { "side0" : f, "side1" : p * meter }).sides[0];
        normals = append(normals, evFaceTangentPlane(context, { "face" : f, "parameter" : side.parameter }).normal);
    }
    return dot(normals[0], normals[1]) > cos(5 * degree);
}

// Splits joint edges by where they sit across the wall: on the outer outline =
// outside seam, about a wall thickness in = inside seam. The short edges at the
// piece ends run across the wall and are grouped with the outside.
function classifyJointEdges(context is Context, pieceFaces is Query, jointPlane is map, c is Vector, X is Vector, Y is Vector,
    loop2 is array, thick is number) returns map
{
    var outerEdges = [];
    var innerEdges = [];
    for (var e in findJointEdges(context, pieceFaces, jointPlane))
    {
        const p = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin / meter;
        const v = vector(dot(p - c, X), dot(p - c, Y));
        const r = norm(v);
        var depthIn = 0;
        if (r > 1e-9)
        {
            const hit = rayHit(loop2, v / r);
            depthIn = (hit == undefined) ? 0 : (norm(hit) - r) / thick;
        }
        if (depthIn > 0.75)
        {
            innerEdges = append(innerEdges, e);
        }
        else
        {
            outerEdges = append(outerEdges, e);
        }
    }
    return { "outer" : outerEdges, "inner" : innerEdges };
}

// Fillet at full radius; if that fails, try half radius; if that fails, warn.
function filletWithFallback(context is Context, fid is Id, edges is Query, radius is ValueWithUnits, label is string, featureId is Id)
{
    if (size(evaluateQuery(context, edges)) == 0)
    {
        reportFeatureWarning(context, featureId, "No " ~ label ~ " edges found to fillet.");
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
            reportFeatureWarning(context, featureId, "The " ~ label ~ " fillet only fit at half the set radius.");
        }
    }
    if (!ok)
    {
        reportFeatureWarning(context, featureId, "Could not fillet the " ~ label ~ " edges at this radius. Try a smaller radius.");
    }
}