FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Polygon plunger cup (round outside, polygon pocket)
//
// Builds the socket-side receiver cup for the quick-release wrist:
//
// - The outside is a plain cylinder set by its outer diameter.
// - The inside is a regular polygon pocket, sized on its own (across flats
//   or across corners), so ball plungers can sit flush on the flats.
// - A solid floor closes the bottom of the cup.
// - One radial blind hole per inner flat, drilled from the inside outward
//   to a set depth, centred on the flat at a set distance below the top edge.
//   If the depth reaches the outer surface the hole breaks through, and the
//   feature warns about it.
// - Optional countersink on the inner (entry) edge of each plunger hole, set
//   by its diameter on the flat and its included angle, to help start and
//   seat the ball plungers.
// - Optional smaller push-out pin hole on the same axis as each plunger hole,
//   running all the way through the wall, for pressing plungers back out.
// - Optional fillet on the vertical inner pocket corners.
//
// The cup is built on the XY plane at the origin with Z as the cup axis,
// unless a mate connector is picked, in which case it is built on that.
// An inner flat always faces the placement's +X direction.

const SIDES_BOUNDS = { (unitless) : [3, 10, 64] } as IntegerBoundSpec;
const OD_BOUNDS = { (meter) : [0.001, 0.05, 1], (centimeter) : 5, (millimeter) : 50, (inch) : 2 } as LengthBoundSpec;
const INNER_SIZE_BOUNDS = { (meter) : [1e-4, 0.03, 1], (centimeter) : 3, (millimeter) : 30, (inch) : 1.2 } as LengthBoundSpec;
const HEIGHT_BOUNDS = { (meter) : [1e-3, 0.023, 1], (centimeter) : 2.3, (millimeter) : 23, (inch) : 0.9 } as LengthBoundSpec;
const FLOOR_BOUNDS = { (meter) : [1e-4, 0.005, 0.5], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.2 } as LengthBoundSpec;
const HOLE_DIA_BOUNDS = { (meter) : [1e-4, 0.0035, 0.05], (centimeter) : 0.35, (millimeter) : 3.5, (inch) : 0.14 } as LengthBoundSpec;
const HOLE_TOP_BOUNDS = { (meter) : [0, 0.009, 1], (centimeter) : 0.9, (millimeter) : 9, (inch) : 0.35 } as LengthBoundSpec;
const HOLE_DEPTH_BOUNDS = { (meter) : [1e-4, 0.006, 0.5], (centimeter) : 0.6, (millimeter) : 6, (inch) : 0.25 } as LengthBoundSpec;
const CS_DIA_BOUNDS = { (meter) : [1e-4, 0.0045, 0.05], (centimeter) : 0.45, (millimeter) : 4.5, (inch) : 0.18 } as LengthBoundSpec;
const CS_ANGLE_BOUNDS = { (degree) : [10, 90, 170] } as AngleBoundSpec;
const PIN_DIA_BOUNDS = { (meter) : [1e-4, 0.0015, 0.05], (centimeter) : 0.15, (millimeter) : 1.5, (inch) : 0.06 } as LengthBoundSpec;
const INNER_FILLET_BOUNDS = { (meter) : [0, 0.001, 0.05], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;

// Cutting tools run this far past the faces they cut (meters).
const TOOL_MARGIN = 0.001;

annotation { "Feature Type Name" : "Polygon plunger cup" }
export const polygonPlungerCup = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Placement (optional mate connector)", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.location is Query;

        annotation { "Name" : "Outer diameter (round)" }
        isLength(definition.od, OD_BOUNDS);

        annotation { "Name" : "Number of inner sides" }
        isInteger(definition.sides, SIDES_BOUNDS);

        annotation { "Name" : "Inner polygon size" }
        isLength(definition.innerSize, INNER_SIZE_BOUNDS);

        annotation { "Name" : "Inner size measured to corners (off = across flats)", "Default" : false }
        definition.innerToCorners is boolean;

        annotation { "Name" : "Overall height" }
        isLength(definition.height, HEIGHT_BOUNDS);

        annotation { "Name" : "Floor thickness" }
        isLength(definition.floorThickness, FLOOR_BOUNDS);

        annotation { "Name" : "Add plunger holes", "Default" : true }
        definition.addHoles is boolean;

        if (definition.addHoles)
        {
            annotation { "Name" : "Hole diameter" }
            isLength(definition.holeDiameter, HOLE_DIA_BOUNDS);

            annotation { "Name" : "Hole depth (from inner flat, outward)" }
            isLength(definition.holeDepth, HOLE_DEPTH_BOUNDS);

            annotation { "Name" : "Hole centre distance below top edge" }
            isLength(definition.holeFromTop, HOLE_TOP_BOUNDS);

            annotation { "Name" : "Countersink hole entry", "Default" : false }
            definition.addCountersink is boolean;

            if (definition.addCountersink)
            {
                annotation { "Name" : "Countersink diameter (on inner flat)" }
                isLength(definition.csDiameter, CS_DIA_BOUNDS);

                annotation { "Name" : "Countersink included angle" }
                isAngle(definition.csAngle, CS_ANGLE_BOUNDS);
            }

            annotation { "Name" : "Add push-out pin holes", "Default" : true }
            definition.addPinHoles is boolean;

            if (definition.addPinHoles)
            {
                annotation { "Name" : "Pin hole diameter" }
                isLength(definition.pinDiameter, PIN_DIA_BOUNDS);
            }
        }

        annotation { "Name" : "Inner corner fillet radius (0 = none)" }
        isLength(definition.innerFillet, INNER_FILLET_BOUNDS);
    }
    {
        // ---------- Setup (all internal math unitless, meters) ----------
        const n = definition.sides;
        const halfAng = PI / n;

        var cs = coordSystem(vector(0, 0, 0) * meter, vector(1, 0, 0), vector(0, 0, 1));
        if (size(evaluateQuery(context, definition.location)) > 0)
        {
            cs = evMateConnector(context, { "mateConnector" : definition.location });
        }
        const yAxis = cross(cs.zAxis, cs.xAxis);

        const outerR = definition.od / meter / 2;

        // Inner polygon: corner radius (centre to vertex) and apothem (centre to flat).
        const halfIn = definition.innerSize / meter / 2;
        var cornerRIn;
        var apothemIn;
        if (definition.innerToCorners)
        {
            cornerRIn = halfIn;
            apothemIn = halfIn * cos(halfAng * radian);
        }
        else
        {
            apothemIn = halfIn;
            cornerRIn = halfIn / cos(halfAng * radian);
        }

        if (cornerRIn >= outerR)
        {
            throw regenError("The inner polygon corners reach the outer diameter. Make the inner size smaller or the OD larger.",
                ["innerSize", "od"]);
        }

        const H = definition.height / meter;
        const floorT = definition.floorThickness / meter;
        if (floorT >= H)
        {
            throw regenError("Floor thickness must be less than the overall height.", ["floorThickness"]);
        }

        // Width of each inner flat, and the straight part left after corner fillets
        // (each fillet eats r * tan(PI / n) off both ends of a flat).
        const flatIn = 2 * cornerRIn * sin(halfAng * radian);
        const filletR = definition.innerFillet / meter;
        const usableFlat = flatIn - 2 * filletR * tan(halfAng * radian);

        var holeR = 0;
        var zHole = 0;
        var holeDepth = 0;
        if (definition.addHoles)
        {
            holeR = definition.holeDiameter / meter / 2;
            holeDepth = definition.holeDepth / meter;
            zHole = H - definition.holeFromTop / meter;
            if (zHole - holeR < floorT || zHole + holeR > H)
            {
                throw regenError("The holes don't fit between the floor and the top edge.", ["holeFromTop"]);
            }
            if (2 * holeR >= flatIn)
            {
                throw regenError("The hole diameter is wider than the inner flats.", ["holeDiameter"]);
            }
        }

        // Countersink: a cone from csR on the flat down to holeR at csDepth.
        var csR = 0;
        var csDepth = 0;
        var csTanHalf = 0;
        if (definition.addHoles && definition.addCountersink)
        {
            csR = definition.csDiameter / meter / 2;
            csTanHalf = tan(definition.csAngle / 2);
            if (csR <= holeR)
            {
                throw regenError("The countersink diameter must be larger than the hole diameter.", ["csDiameter"]);
            }
            csDepth = (csR - holeR) / csTanHalf;
            if (csDepth >= holeDepth)
            {
                throw regenError("The countersink is as deep as the hole. Use a smaller countersink diameter or a wider angle.",
                    ["csDiameter", "csAngle"]);
            }
            if (2 * csR > usableFlat)
            {
                throw regenError("The countersink is wider than the flat (after corner fillets).", ["csDiameter"]);
            }
            if (zHole - csR < floorT || zHole + csR > H)
            {
                throw regenError("The countersink doesn't fit between the floor and the top edge.", ["csDiameter", "holeFromTop"]);
            }
        }

        var pinR = 0;
        if (definition.addHoles && definition.addPinHoles)
        {
            pinR = definition.pinDiameter / meter / 2;
            if (pinR >= holeR)
            {
                throw regenError("The pin hole must be smaller than the plunger hole.", ["pinDiameter"]);
            }
        }

        // ---------- Outer cylinder ----------
        fCylinder(context, id + "outerCylinder", {
                    "bottomCenter" : cs.origin,
                    "topCenter" : cs.origin + cs.zAxis * H * meter,
                    "radius" : outerR * meter
                });
        const part = qCreatedBy(id + "outerCylinder", EntityType.BODY);

        // ---------- Polygon pocket (leaves the floor) ----------
        polygonSketch(context, id + "pocketSketch",
            plane(cs.origin + cs.zAxis * floorT * meter, cs.zAxis, cs.xAxis), cornerRIn, n);
        opExtrude(context, id + "pocketExtrude", {
                    "entities" : qSketchRegion(id + "pocketSketch"),
                    "direction" : cs.zAxis,
                    "endBound" : BoundingType.BLIND,
                    "endDepth" : (H - floorT + TOOL_MARGIN) * meter
                });
        opBoolean(context, id + "pocketCut", {
                    "tools" : qCreatedBy(id + "pocketExtrude", EntityType.BODY),
                    "targets" : part,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });

        // ---------- Inner corner fillets ----------
        // The only straight vertical edges on the part are the pocket corners,
        // since the outside is a single cylindrical face.
        if (definition.innerFillet > 0 * meter)
        {
            filletWithFallback(context, id + "filletInner", innerCornerEdges(context, part, cs, (outerR + cornerRIn) / 2),
                definition.innerFillet, "inner corner", id);
        }

        // ---------- Plunger holes (one per flat, blind, inside -> outward) ----------
        if (definition.addHoles)
        {
            // Distance from the axis to the outer surface along the hole's edge
            // line; past this the hole starts to break through.
            const breakR = sqrt(outerR * outerR - holeR * holeR);
            var holeEnd = apothemIn + holeDepth;
            if (holeEnd >= breakR)
            {
                reportFeatureWarning(context, id, "Hole depth reaches the outer surface, so the holes break through.");
                holeEnd = max(holeEnd, outerR + TOOL_MARGIN);
            }

            var tools = [];
            for (var k = 0; k < n; k += 1)
            {
                const ang = k * 2 * PI / n;
                const dir = cs.xAxis * cos(ang * radian) + yAxis * sin(ang * radian);
                const p0 = cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter;
                const p1 = cs.origin + (dir * holeEnd + cs.zAxis * zHole) * meter;
                fCylinder(context, id + ("hole" ~ k), {
                            "bottomCenter" : p0,
                            "topCenter" : p1,
                            "radius" : holeR * meter
                        });
                tools = append(tools, qCreatedBy(id + ("hole" ~ k), EntityType.BODY));

                // Countersink cone at the hole entry. It starts TOOL_MARGIN inside
                // the pocket (radius grown to match the slope) so it cuts cleanly
                // through the flat, and narrows to the hole radius at csDepth.
                if (csR > 0)
                {
                    const c0 = cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter;
                    const c1 = cs.origin + (dir * (apothemIn + csDepth) + cs.zAxis * zHole) * meter;
                    fCone(context, id + ("countersink" ~ k), {
                                "bottomCenter" : c0,
                                "topCenter" : c1,
                                "bottomRadius" : (csR + TOOL_MARGIN * csTanHalf) * meter,
                                "topRadius" : holeR * meter
                            });
                    tools = append(tools, qCreatedBy(id + ("countersink" ~ k), EntityType.BODY));
                }

                // Coaxial push-out pin hole, from inside the plunger hole out
                // past the outer surface.
                if (pinR > 0)
                {
                    const q0 = cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter;
                    const q1 = cs.origin + (dir * (outerR + TOOL_MARGIN) + cs.zAxis * zHole) * meter;
                    fCylinder(context, id + ("pin" ~ k), {
                                "bottomCenter" : q0,
                                "topCenter" : q1,
                                "radius" : pinR * meter
                            });
                    tools = append(tools, qCreatedBy(id + ("pin" ~ k), EntityType.BODY));
                }
            }
            opBoolean(context, id + "holeCut", {
                        "tools" : qUnion(tools),
                        "targets" : part,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }

        // ---------- Clean up construction sketches ----------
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

// =====================================================================
// Helpers
// =====================================================================

// Closed regular polygon on a plane. Vertices sit on cornerR and are rotated
// half a step so that a flat (not a corner) faces the plane's +X direction.
function polygonSketch(context is Context, sketchId is Id, pl is Plane, cornerR is number, n is number)
{
    var pts = [];
    for (var i = 0; i < n; i += 1)
    {
        const a = (i + 0.5) * 2 * PI / n;
        pts = append(pts, vector(cornerR * cos(a * radian), cornerR * sin(a * radian)) * meter);
    }

    const sk = newSketchOnPlane(context, sketchId, { "sketchPlane" : pl });
    for (var i = 0; i < n; i += 1)
    {
        skLineSegment(sk, "e" ~ i, {
                    "start" : pts[i],
                    "end" : pts[(i + 1 == n) ? 0 : i + 1]
                });
    }
    skSolve(sk);
}

// Straight edges parallel to the cup axis that sit inside the split radius
// (the polygon pocket corners).
function innerCornerEdges(context is Context, part is Query, cs is CoordSystem, split is number) returns Query
{
    var inner = [];
    for (var e in evaluateQuery(context, qGeometry(qOwnedByBody(part, EntityType.EDGE), GeometryType.LINE)))
    {
        const line = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 });
        if (abs(dot(line.direction, cs.zAxis)) < 0.999)
        {
            continue;
        }
        const local = fromWorld(cs, line.origin);
        const x = local[0] / meter;
        const y = local[1] / meter;
        if (sqrt(x * x + y * y) < split)
        {
            inner = append(inner, e);
        }
    }
    return qUnion(inner);
}

// Fillet at full radius; if that fails, try half radius; if that fails, warn and leave edges sharp.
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
            reportFeatureWarning(context, featureId, "The " ~ label ~ " fillets only fit at half the set radius.");
        }
    }
    if (!ok)
    {
        reportFeatureWarning(context, featureId, "Could not fillet the " ~ label ~ " edges at this radius. Try a smaller radius.");
    }
}