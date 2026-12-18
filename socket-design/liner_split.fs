FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Liner split + locks
//
// Splits a soft liner into a bottom ring and a top cup and locks both into the
// hard shell with push-through plugs. Put it after every feature that cuts the
// shell or the liner (BOA slot, hub, mount rows).
//
//   1. Split: everything between the two planes is removed. Scraps that the
//      mount windows leave behind are deleted.
//   2. Edge fillets: the new edges on the arm side. Full radius, then half,
//      then skipped with a warning.
//   3. Plugs: one mushroom per picked point, on whichever piece is there. The
//      stem starts inside the liner, goes through a hole in the shell, and the
//      wider head sits outside it. The head tapers so it can be pulled through.
//
// Points only have to be near the shell. Each is moved to the nearest wall and
// the plug is set square to it, so picks on the loft's stations or on sketches
// that follow the shell keep working when the shell changes.
//
// The wall and the liner are measured at every point before anything is cut.
//
// The FeatureScript console lists each step as it starts, so after an error the
// last line is the step that failed. "Debug" shows the cutters and plugs
// without any booleans.

const STEM_BOUNDS = { (meter) : [0.001, 0.005, 0.03], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.2 } as LengthBoundSpec;
const HEAD_EXTRA_BOUNDS = { (meter) : [0.0002, 0.00175, 0.01], (centimeter) : 0.175, (millimeter) : 1.75, (inch) : 0.07 } as LengthBoundSpec;
const HEAD_HEIGHT_BOUNDS = { (meter) : [0.0005, 0.0025, 0.01], (centimeter) : 0.25, (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;
const HOLE_CLEARANCE_BOUNDS = { (meter) : [0, 0.00015, 0.003], (centimeter) : 0.015, (millimeter) : 0.15, (inch) : 0.006 } as LengthBoundSpec;
const HEAD_GAP_BOUNDS = { (meter) : [0, 0.0002, 0.003], (centimeter) : 0.02, (millimeter) : 0.2, (inch) : 0.008 } as LengthBoundSpec;
const EDGE_FILLET_BOUNDS = { (meter) : [0, 0.001, 0.01], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;

// Rays start this far inside the wall, in the arm's space. Less than the
// narrowest part of the arm, so they never start past the opposite wall.
const RAY_BACK = 12 * millimeter;
// Two crossings further apart than this aren't the two sides of one wall.
const MAX_WALL = 8 * millimeter;
// The plug goes at most this deep into the liner.
const MAX_EMBED = 1.5 * millimeter;
// Pieces smaller than this share of the biggest one on their side are scraps.
const SCRAP_SHARE = 0.1;

// =====================================================================
// Measuring
// =====================================================================

// Where a line through p along out crosses a body, as distances from p
// (negative = towards the arm), sorted.
function crossings(context is Context, body is Query, p is Vector, out is Vector) returns array
{
    var found = [];
    const hits = evRaycast(context, {
                "entities" : qOwnedByBody(body, EntityType.FACE),
                "ray" : line(p - out * RAY_BACK, out),
                "closest" : false
            });
    for (var hit in hits)
    {
        const t = hit.distance - RAY_BACK;
        // A ray along a seam hits both faces at the same spot.
        if (t < RAY_BACK && (size(found) == 0 || t - found[size(found) - 1] > 0.01 * millimeter))
        {
            found = append(found, t);
        }
    }
    return found;
}

// The shell wall at p: distances to its inner and outer side, or undefined
// where there is no wall (a window, the slot, past an end).
function wallAt(context is Context, shell is Query, p is Vector, out is Vector)
{
    const t = crossings(context, shell, p, out);
    for (var i = 0; i + 1 < size(t); i += 2)
    {
        if (t[i + 1] > -1 * millimeter && t[i] < 3 * millimeter && t[i + 1] - t[i] < MAX_WALL)
        {
            return { "inner" : t[i], "outer" : t[i + 1] };
        }
    }
    return undefined;
}

function pointOf(context is Context, q is Query) returns Vector
{
    if (size(evaluateQuery(context, qBodyType(q, BodyType.MATE_CONNECTOR))) > 0)
    {
        return evMateConnector(context, { "mateConnector" : q }).origin;
    }
    return evVertexPoint(context, { "vertex" : q });
}

// =====================================================================
// Geometry helpers
// =====================================================================

// Everything on one side of a plane, as a big block.
function halfSpace(context is Context, blockId is Id, sketchId is Id, centre is Vector, direction is Vector)
{
    const sk = newSketchOnPlane(context, sketchId, { "sketchPlane" : plane(centre, direction) });
    skRectangle(sk, "rect", { "firstCorner" : vector(-0.15, -0.15) * meter, "secondCorner" : vector(0.15, 0.15) * meter });
    skSolve(sk);
    opExtrude(context, blockId, {
                "entities" : qSketchRegion(sketchId),
                "direction" : direction,
                "endBound" : BoundingType.BLIND,
                "endDepth" : 0.5 * meter
            });
}

function solidsFrom(opId is Id) returns Query
{
    return qBodyType(qCreatedBy(opId, EntityType.BODY), BodyType.SOLID);
}

// Edges of the cut faces that don't touch the shell, so the ones on the arm side.
function armSideEdges(context is Context, cutFaces is Query, shell is Query) returns Query
{
    var keep = [];
    for (var e in evaluateQuery(context, qAdjacent(cutFaces, AdjacencyType.EDGE, EntityType.EDGE)))
    {
        if (evDistance(context, { "side0" : e, "side1" : shell }).distance > 0.3 * millimeter)
        {
            keep = append(keep, e);
        }
    }
    return qUnion(keep);
}

// Full radius, then half, then skipped. Returns a warning, or "".
function filletWithFallback(context is Context, filletId is Id, edges is Query, radius is ValueWithUnits, label is string) returns string
{
    if (size(evaluateQuery(context, edges)) == 0)
    {
        // A liner with no arm hole has nothing to round, which is fine.
        return "";
    }
    var ok = false;
    try silent
    {
        opFillet(context, filletId + "full", { "entities" : edges, "radius" : radius });
        ok = true;
    }
    if (ok)
    {
        return "";
    }
    try silent
    {
        opFillet(context, filletId + "half", { "entities" : edges, "radius" : radius / 2 });
        ok = true;
    }
    if (ok)
    {
        return "The " ~ label ~ "'s edges only round at half the set radius.";
    }
    return "Couldn't round the " ~ label ~ "'s edges, they were left sharp.";
}

function inMm(x is ValueWithUnits) returns string
{
    return toString(round(x / millimeter * 10) / 10) ~ " mm";
}

// =====================================================================
// Feature
// =====================================================================

annotation { "Feature Type Name" : "Liner split + locks" }
export const linerSplitLocks = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Liner", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.liner is Query;

        annotation { "Name" : "Shell", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.shell is Query;

        annotation { "Name" : "Arm to cut out of the liner first (empty: the loft's arm, if it made one)", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.arm is Query;

        annotation { "Name" : "Bottom cut plane (top of the ring)", "Filter" : GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
        definition.bottomPlane is Query;

        annotation { "Name" : "Top cut plane (start of the cup)", "Filter" : GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
        definition.topPlane is Query;

        annotation { "Name" : "Arm-side edge fillet (0 = none)" }
        isLength(definition.edgeFillet, EDGE_FILLET_BOUNDS);

        annotation { "Name" : "Lock points (any number, a plug at each, e.g. 4 on the ring and 4 on the cup)", "Filter" : EntityType.VERTEX || BodyType.MATE_CONNECTOR }
        definition.lockPoints is Query;

        annotation { "Group Name" : "Plugs", "Collapsed By Default" : false }
        {
            annotation { "Name" : "Stem diameter" }
            isLength(definition.stemDiameter, STEM_BOUNDS);

            annotation { "Name" : "Head overhang (past the stem, all round)" }
            isLength(definition.headExtra, HEAD_EXTRA_BOUNDS);

            annotation { "Name" : "Head height" }
            isLength(definition.headHeight, HEAD_HEIGHT_BOUNDS);

            annotation { "Name" : "Hole clearance (added to the radius)" }
            isLength(definition.holeClearance, HOLE_CLEARANCE_BOUNDS);

            annotation { "Name" : "Gap under the head" }
            isLength(definition.headGap, HEAD_GAP_BOUNDS);
        }

        annotation { "Name" : "Debug: show cutters and plugs (no booleans)" }
        definition.debug is boolean;
    }
    {
        // Name the step an unexpected failure happened at, Onshape only says REGEN_ERROR.
        var step = "start";
        try
        {
            // The loft marks its arm with the socketArm attribute, so a patient run needs no pick here.
            var arm = definition.arm;
            if (isQueryEmpty(context, arm))
            {
                arm = qBodyType(qHasAttribute("socketArm"), BodyType.SOLID);
            }
            const armCount = size(evaluateQuery(context, arm));
            for (var pick in [["liner", "the liner"], ["shell", "the shell"], ["bottomPlane", "the bottom cut plane"], ["topPlane", "the top cut plane"]])
            {
                if (isQueryEmpty(context, definition[pick[0]]))
                {
                    throw regenError("Select " ~ pick[1] ~ ".", [pick[0]]);
                }
            }
            const shell = definition.shell;
            if (!isQueryEmpty(context, qIntersection([shell, definition.liner])))
            {
                throw regenError("The liner and the shell are the same part.", ["liner", "shell"]);
            }
            var warnings = [];

            // =============================================================
            // 1. The two planes, both pointing from the ring to the cup
            // =============================================================
            step = "cut planes";
            println("Step: " ~ step);
            const bottom = evPlane(context, { "face" : definition.bottomPlane });
            const top = evPlane(context, { "face" : definition.topPlane });
            const middle = evApproximateCentroid(context, { "entities" : shell });
            // The spots on the planes beside the shell's middle: the planes' own
            // origins can be anywhere.
            const bottomAt = middle - bottom.normal * dot(middle - bottom.origin, bottom.normal);
            const topAt = middle - top.normal * dot(middle - top.origin, top.normal);
            const span = dot(topAt - bottomAt, bottom.normal);
            if (abs(dot(bottom.normal, top.normal)) < 0.7 || abs(span) < 1 * millimeter)
            {
                throw regenError("The two cut planes have to be roughly parallel and at least 1 mm apart.", ["bottomPlane", "topPlane"]);
            }
            const upBottom = (span > 0 * meter) ? bottom.normal : -bottom.normal;
            const upTop = (dot(top.normal, upBottom) > 0) ? top.normal : -top.normal;

            // =============================================================
            // 2. Split
            // =============================================================
            step = "removing the middle";
            println("Step: " ~ step);
            halfSpace(context, id + "aboveBottom", id + "aboveBottomSk", bottomAt, upBottom);
            halfSpace(context, id + "belowTop", id + "belowTopSk", topAt, -upTop);

            var sides = [];
            if (!definition.debug)
            {
                if (armCount == 0)
                {
                    warnings = append(warnings, "No arm picked and no arm from the loft, so the liner is left solid inside.");
                }
                else
                {
                    step = "cutting the arm out of the liner";
                    println("Step: " ~ step);
                    const before = evVolume(context, { "entities" : definition.liner });
                    opBoolean(context, id + "armOut", {
                                "tools" : arm,
                                "targets" : definition.liner,
                                "operationType" : BooleanOperationType.SUBTRACTION,
                                "keepTools" : true
                            });
                    if (evVolume(context, { "entities" : definition.liner }) > 0.99 * before)
                    {
                        warnings = append(warnings, "Cutting the arm out of the liner removed nothing: check the arm sits inside it.");
                    }
                }
                opBoolean(context, id + "slab", {
                            "tools" : qUnion([solidsFrom(id + "aboveBottom"), solidsFrom(id + "belowTop")]),
                            "operationType" : BooleanOperationType.INTERSECTION
                        });
                const slab = qUnion([solidsFrom(id + "aboveBottom"), solidsFrom(id + "belowTop"), solidsFrom(id + "slab")]);
                opBoolean(context, id + "split", {
                            "tools" : slab,
                            "targets" : definition.liner,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });

                step = "sorting the pieces";
                println("Step: " ~ step);
                const pieces = evaluateQuery(context, qUnion([qBodyType(definition.liner, BodyType.SOLID), solidsFrom(id + "split")]));
                var found = [[], []];
                for (var piece in pieces)
                {
                    const c = evApproximateCentroid(context, { "entities" : piece });
                    const side = (dot(c - bottomAt, upBottom) < 0 * meter) ? 0 : 1;
                    found[side] = append(found[side], { "body" : piece, "volume" : evVolume(context, { "entities" : piece }) / (millimeter ^ 3) });
                }
                var scraps = [];
                for (var side = 0; side < 2; side += 1)
                {
                    const label = (side == 0) ? "bottom ring" : "top cup";
                    if (size(found[side]) == 0)
                    {
                        throw regenError("Nothing of the liner is left for the " ~ label ~ ". Check that plane.",
                            [(side == 0) ? "bottomPlane" : "topPlane"]);
                    }
                    var biggest = 0;
                    for (var f in found[side])
                    {
                        biggest = max(biggest, f.volume);
                    }
                    var keep = [];
                    for (var f in found[side])
                    {
                        if (f.volume < SCRAP_SHARE * biggest)
                        {
                            scraps = append(scraps, f.body);
                        }
                        else
                        {
                            keep = append(keep, f.body);
                        }
                    }
                    if (size(keep) > 1)
                    {
                        warnings = append(warnings, "The " ~ label ~ " is in " ~ size(keep) ~ " pieces. Move its plane so it stays whole.");
                    }
                    sides = append(sides, { "label" : label, "bodies" : keep });
                    // Fixed names so the parts can be found by name for export.
                    for (var k = 0; k < size(keep); k += 1)
                    {
                        setProperty(context, {
                                    "entities" : keep[k],
                                    "propertyType" : PropertyType.NAME,
                                    "value" : "liner " ~ label ~ (k > 0 ? " " ~ (k + 1) : "")
                                });
                    }
                }
                if (size(scraps) > 0)
                {
                    println("Removed " ~ size(scraps) ~ " scrap(s).");
                    opDeleteBodies(context, id + "scraps", { "entities" : qUnion(scraps) });
                }
            }
            else
            {
                sides = [{ "label" : "liner", "bodies" : [definition.liner] }];
            }

            // =============================================================
            // 3. Measure at every lock point (nothing is cut for them yet)
            // =============================================================
            step = "measuring the lock points";
            println("Step: " ~ step);
            const stemR = definition.stemDiameter / 2;
            const headR = stemR + definition.headExtra;
            var plugs = [];
            const picks = evaluateQuery(context, definition.lockPoints);
            for (var i = 0; i < size(picks); i += 1)
            {
                const name = "Lock point " ~ (i + 1);
                const picked = pointOf(context, picks[i]);
                var crowded = false;
                for (var other in plugs)
                {
                    if (norm(other.picked - picked) < 2 * headR)
                    {
                        crowded = true;
                    }
                }
                if (crowded)
                {
                    addDebugPoint(context, picked, DebugColor.RED);
                    warnings = append(warnings, name ~ " is closer than a plug head (" ~ inMm(2 * headR) ~ ") to another lock point. Skipped.");
                    continue;
                }
                const near = evDistance(context, { "side0" : qOwnedByBody(shell, EntityType.FACE), "side1" : picked });
                const onFace = near.sides[0];
                const p = onFace.point;
                var out = evFaceTangentPlane(context, {
                            "face" : qNthElement(qOwnedByBody(shell, EntityType.FACE), onFace.index),
                            "parameter" : onFace.parameter
                        }).normal;
                var away = p - middle;
                away = away - upBottom * dot(away, upBottom);
                if (dot(out, away) < 0 * meter)
                {
                    out = -out;
                }
                if (abs(dot(out, upBottom)) > 0.7)
                {
                    addDebugPoint(context, picked, DebugColor.RED);
                    warnings = append(warnings, name ~ " is nearest an end face of the shell, not its wall. Move it along the arm." ~ " Skipped.");
                    continue;
                }

                const aboveBottom = dot(p - bottomAt, upBottom);
                const aboveTop = dot(p - topAt, upTop);
                if (aboveBottom > -(stemR + 1 * millimeter) && aboveTop < stemR + 1 * millimeter)
                {
                    addDebugPoint(context, picked, DebugColor.RED);
                    warnings = append(warnings, name ~ " is in the part that's removed, or within " ~ inMm(stemR + 1 * millimeter) ~
                            " of its edge. Move it, or move the plane." ~ " Skipped.");
                    continue;
                }

                const wall = wallAt(context, shell, p, out);
                if (wall == undefined)
                {
                    addDebugPoint(context, picked, DebugColor.RED);
                    warnings = append(warnings, name ~ " has no shell wall under it (a window, the slot or an edge)." ~ " Skipped.");
                    continue;
                }

                // The piece whose outside is closest to the wall's inside here.
                var host = undefined;
                for (var side in sides)
                {
                    for (var body in side.bodies)
                    {
                        const t = crossings(context, body, p, out);
                        for (var k = 0; k < size(t); k += 1)
                        {
                            const apart = abs(t[k] - wall.inner);
                            if (apart < 2 * millimeter && (host == undefined || apart < host.apart))
                            {
                                // No crossing before it: the liner is solid further in than the ray starts.
                                const thick = (k > 0) ? t[k] - t[k - 1] : RAY_BACK;
                                host = { "body" : body, "apart" : apart, "surface" : t[k], "thick" : thick, "label" : side.label };
                            }
                        }
                    }
                }
                if (host == undefined)
                {
                    addDebugPoint(context, picked, DebugColor.RED);
                    warnings = append(warnings, name ~ " has no liner behind the wall." ~ " Skipped.");
                    continue;
                }
                if (host.thick < 1 * millimeter)
                {
                    warnings = append(warnings, name ~ ": the liner is only " ~ inMm(host.thick) ~ " thick there, the plug may tear out.");
                }

                // Wall under the whole head, and not curving up into it.
                const e1 = perpendicularVector(out);
                const e2 = cross(out, e1);
                var clear = true;
                for (var a = 0; a < 8; a += 1)
                {
                    const w = wallAt(context, shell, p + (e1 * cos(a * 45 * degree) + e2 * sin(a * 45 * degree)) * headR, out);
                    if (w == undefined || w.outer > wall.outer + definition.headGap + 0.5 * millimeter)
                    {
                        clear = false;
                    }
                }
                if (!clear)
                {
                    addDebugPoint(context, picked, DebugColor.YELLOW);
                    warnings = append(warnings, name ~ ": the head overlaps an edge, a window or something on the shell.");
                }

                println(name ~ ": " ~ host.label ~ ", wall " ~ inMm(wall.outer - wall.inner) ~ ", liner " ~
                        (host.thick < RAY_BACK ? inMm(host.thick) : "solid") ~ ".");
                plugs = append(plugs, {
                            "picked" : picked,
                            "out" : out,
                            "base" : p + out * wall.inner,
                            "start" : host.surface - wall.inner - min(MAX_EMBED, 0.6 * host.thick),
                            "wall" : wall.outer - wall.inner,
                            "body" : host.body
                        });
            }
            if (size(plugs) == 0)
            {
                warnings = append(warnings, size(picks) == 0 ? "No lock points picked, so nothing holds the pieces in." :
                        "None of the lock points could take a plug, so nothing holds the pieces in.");
            }

            // =============================================================
            // 4. Round the new edges on the arm side
            // =============================================================
            if (!definition.debug && definition.edgeFillet > 0 * meter)
            {
                for (var side = 0; side < 2; side += 1)
                {
                    step = "rounding the " ~ sides[side].label;
                    println("Step: " ~ step);
                    const cutFaces = qIntersection([qCreatedBy(id, EntityType.FACE), qOwnedByBody(qUnion(sides[side].bodies), EntityType.FACE)]);
                    const note = filletWithFallback(context, id + ("edges" ~ side), armSideEdges(context, cutFaces, shell),
                        definition.edgeFillet, sides[side].label);
                    if (note != "")
                    {
                        warnings = append(warnings, note);
                    }
                }
            }

            // =============================================================
            // 5. Plugs and holes
            // =============================================================
            var holes = [];
            for (var i = 0; i < size(plugs); i += 1)
            {
                step = "plug " ~ (i + 1);
                println("Step: " ~ step);
                try
                {
                    const plug = plugs[i];
                    const under = plug.wall + definition.headGap;
                    const tip = under + definition.headHeight;
                    const none = 0 * meter;

                    // Half the outline, along the stem (x) and out from its axis (y).
                    const outline = [
                            vector(plug.start, none),
                            vector(plug.start, stemR),
                            vector(under, stemR),
                            vector(under, headR),
                            vector(under + definition.headHeight * 0.35, headR),
                            vector(tip, stemR * 0.8),
                            vector(tip, none)
                        ];
                    const sk = newSketchOnPlane(context, id + ("plugSk" ~ i), { "sketchPlane" : plane(plug.base, perpendicularVector(plug.out), plug.out) });
                    for (var k = 0; k < size(outline); k += 1)
                    {
                        skLineSegment(sk, "line" ~ k, { "start" : outline[k], "end" : outline[(k + 1 == size(outline)) ? 0 : k + 1] });
                    }
                    skSolve(sk);
                    opRevolve(context, id + ("plug" ~ i), {
                                "entities" : qSketchRegion(id + ("plugSk" ~ i)),
                                "axis" : line(plug.base, plug.out),
                                "angleForward" : 360 * degree
                            });

                    const holeSk = newSketchOnPlane(context, id + ("holeSk" ~ i), { "sketchPlane" : plane(plug.base - plug.out * 1 * millimeter, plug.out) });
                    skCircle(holeSk, "hole", { "center" : vector(0, 0) * meter, "radius" : stemR + definition.holeClearance });
                    skSolve(holeSk);
                    opExtrude(context, id + ("hole" ~ i), {
                                "entities" : qSketchRegion(id + ("holeSk" ~ i)),
                                "direction" : plug.out,
                                "endBound" : BoundingType.BLIND,
                                "endDepth" : plug.wall + 3 * millimeter
                            });
                    holes = append(holes, solidsFrom(id + ("hole" ~ i)));
                    plugs[i].built = true;
                }
                catch
                {
                    const leftover = qUnion([qCreatedBy(id + ("plug" ~ i), EntityType.BODY), qCreatedBy(id + ("hole" ~ i), EntityType.BODY)]);
                    if (!isQueryEmpty(context, leftover))
                    {
                        opDeleteBodies(context, id + ("dropPlug" ~ i), { "entities" : leftover });
                    }
                    addDebugPoint(context, plugs[i].picked, DebugColor.RED);
                    warnings = append(warnings, "The plug at a lock point couldn't be built there. Skipped.");
                }
            }

            if (!definition.debug && size(holes) > 0)
            {
                step = "cutting the holes in the shell";
                println("Step: " ~ step);
                opBoolean(context, id + "cutHoles", {
                            "tools" : qUnion(holes),
                            "targets" : shell,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });
                var joined = 0;
                for (var side in sides)
                {
                    for (var body in side.bodies)
                    {
                        // Liner piece first so it keeps its identity.
                        var tools = [body];
                        for (var i = 0; i < size(plugs); i += 1)
                        {
                            if (plugs[i].body == body && plugs[i].built == true)
                            {
                                tools = append(tools, solidsFrom(id + ("plug" ~ i)));
                            }
                        }
                        if (size(tools) > 1)
                        {
                            step = "joining " ~ (size(tools) - 1) ~ " plug(s) to the " ~ side.label;
                            println("Step: " ~ step);
                            opBoolean(context, id + ("join" ~ joined), {
                                        "tools" : qUnion(tools),
                                        "operationType" : BooleanOperationType.UNION
                                    });
                            joined += 1;
                        }
                    }
                }
            }

            // =============================================================
            // 6. Cleanup
            // =============================================================
            const sketches = qBodyType(qCreatedBy(id, EntityType.BODY), [BodyType.SHEET, BodyType.WIRE, BodyType.POINT]);
            if (!isQueryEmpty(context, sketches))
            {
                opDeleteBodies(context, id + "cleanup", { "entities" : sketches });
            }

            var text = "";
            for (var w in warnings)
            {
                println("Warning: " ~ w);
                text = text ~ (text == "" ? "" : " ") ~ w;
            }
            if (text != "")
            {
                reportFeatureWarning(context, id, text);
            }
        }
        catch (e)
        {
            if (e is map && e.faultyParameters != undefined)
            {
                throw e;
            }
            throw regenError("Stopped at step '" ~ step ~ "': " ~ toString(e));
        }
    });
