FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Socket Key
// Adds conformal anti-rotation ribs (and an optional snap bead) to the inside of a
// rigid socket shell, and cuts matching clearance grooves into a TPU insert.
//
// Inputs
//   Shell inner face(s)  - the cavity face of the PLA shell
//   Insert outer face(s) - the mating face of the TPU liner (picks the insert body)
//   Top face             - the shell's rim (or any plane / mate connector there)
//   Start below top      - ribs start this far down (a few mm gives a lead-in)
//   Rib length           - how far down the ribs run from there
// "Down" is worked out automatically: from the top face toward the shell.
// Rib angles are measured around an axis normal to the top face, through the centre
// of the shell face (or a vertex you pick). 0 deg = the top face's X, or a reference edge/axis.

const RIB_WIDTH_BOUNDS = { (meter) : [0.0005, 0.003, 0.02], (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
const RIB_HEIGHT_BOUNDS = { (meter) : [0.0002, 0.0012, 0.005], (millimeter) : 1.2, (inch) : 0.05 } as LengthBoundSpec;
const CLEARANCE_BOUNDS = { (meter) : [0, 0.0002, 0.002], (millimeter) : 0.2, (inch) : 0.008 } as LengthBoundSpec;
const INSET_BOUNDS = { (meter) : [0, 0.004, 0.1], (millimeter) : 4, (inch) : 0.16 } as LengthBoundSpec;
const RIB_LENGTH_BOUNDS = { (meter) : [0.002, 0.08, 0.5], (millimeter) : 80, (inch) : 3.2 } as LengthBoundSpec;
const BEAD_DISTANCE_BOUNDS = { (meter) : [0, 0.008, 0.3], (millimeter) : 8, (inch) : 0.3 } as LengthBoundSpec;
const BEAD_HEIGHT_BOUNDS = { (meter) : [0.0001, 0.0006, 0.003], (millimeter) : 0.6, (inch) : 0.025 } as LengthBoundSpec;
const BEAD_WIDTH_BOUNDS = { (meter) : [0.0005, 0.0025, 0.01], (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;

// Keys are sunk this far into the shell wall so the union is clean (no coincident faces).
const OVERLAP = 0.05 * millimeter;

annotation { "Feature Type Name" : "Socket key",
        "Feature Type Description" : "Conformal anti-rotation ribs and snap bead on a socket shell, with matching clearance grooves cut into the insert." }
export const socketKey = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Shell inner face", "Filter" : EntityType.FACE && BodyType.SOLID && ConstructionObject.NO }
        definition.shellFaces is Query;

        annotation { "Name" : "Insert outer face", "Filter" : EntityType.FACE && BodyType.SOLID && ConstructionObject.NO }
        definition.insertFaces is Query;

        annotation { "Name" : "Top face (shell rim, or a plane there)", "Filter" : QueryFilterCompound.ALLOWS_PLANE, "MaxNumberOfPicks" : 1 }
        definition.topFace is Query;

        annotation { "Name" : "Start below top face (lead-in)" }
        isLength(definition.insetFromTop, INSET_BOUNDS);

        annotation { "Name" : "Rib length (down from the start)" }
        isLength(definition.ribLength, RIB_LENGTH_BOUNDS);

        annotation { "Name" : "Zero-angle reference (optional)", "Filter" : QueryFilterCompound.ALLOWS_AXIS, "MaxNumberOfPicks" : 1 }
        definition.angleRef is Query;

        annotation { "Name" : "Axis point (optional)", "Filter" : EntityType.VERTEX, "MaxNumberOfPicks" : 1 }
        definition.axisPoint is Query;

        annotation { "Name" : "Ribs", "Item name" : "Rib", "Item label template" : "Rib #angle" }
        definition.ribs is array;
        for (var rib in definition.ribs)
        {
            annotation { "Name" : "Angle" }
            isAngle(rib.angle, ANGLE_360_ZERO_DEFAULT_BOUNDS);

            annotation { "Name" : "Width" }
            isLength(rib.width, RIB_WIDTH_BOUNDS);
        }

        annotation { "Name" : "Rib height" }
        isLength(definition.ribHeight, RIB_HEIGHT_BOUNDS);

        annotation { "Name" : "Clearance per side" }
        isLength(definition.clearance, CLEARANCE_BOUNDS);

        annotation { "Name" : "Lead-in chamfer at brim end", "Default" : true }
        definition.leadIn is boolean;

        annotation { "Name" : "Snap bead", "Default" : true }
        definition.addBead is boolean;

        if (definition.addBead)
        {
            annotation { "Name" : "Bead distance below the rib start" }
            isLength(definition.beadDistance, BEAD_DISTANCE_BOUNDS);

            annotation { "Name" : "Bead height" }
            isLength(definition.beadHeight, BEAD_HEIGHT_BOUNDS);

            annotation { "Name" : "Bead width" }
            isLength(definition.beadWidth, BEAD_WIDTH_BOUNDS);
        }

        annotation { "Name" : "Flip side" }
        definition.flipSide is boolean;

        annotation { "Name" : "Preview only (leave keys and groove tools as separate bodies)" }
        definition.previewOnly is boolean;
    }
    {
        // ---------- validate ----------
        if (isQueryEmpty(context, definition.shellFaces))
        {
            throw regenError("Select the shell's inner face(s).", ["shellFaces"]);
        }
        if (isQueryEmpty(context, definition.insertFaces))
        {
            throw regenError("Select the insert's outer face(s).", ["insertFaces"]);
        }
        if (isQueryEmpty(context, definition.topFace))
        {
            throw regenError("Select the shell's top face (its rim), or a plane there.", ["topFace"]);
        }
        if (size(definition.ribs) == 0 && !definition.addBead)
        {
            throw regenError("Add at least one rib or turn on the snap bead.", ["ribs"]);
        }

        const shellBody = qOwnerBody(definition.shellFaces);
        const insertBody = qOwnerBody(definition.insertFaces);
        if (size(evaluateQuery(context, shellBody)) != 1 || size(evaluateQuery(context, insertBody)) != 1)
        {
            throw regenError("Shell faces and insert faces must each come from a single body.", ["shellFaces", "insertFaces"]);
        }
        if (!isQueryEmpty(context, qIntersection([shellBody, insertBody])))
        {
            throw regenError("Shell and insert faces are on the same body.", ["shellFaces", "insertFaces"]);
        }

        // ---------- axis frame ----------
        const top = evPlane(context, { "face" : definition.topFace });
        // "Down" = from the top face toward the shell face.
        const faceBox = evBox3d(context, { "topology" : definition.shellFaces });
        const faceMid = (faceBox.minCorner + faceBox.maxCorner) / 2;
        var axisDir = top.normal;
        if (dot(faceMid - top.origin, axisDir) < 0 * meter)
        {
            axisDir = -axisDir;
        }
        const ribLen = definition.ribLength;
        // The ribs' start: inset below the top face.
        const brim = plane(top.origin + axisDir * definition.insetFromTop, axisDir, top.x);

        var xDir = brim.x;
        if (!isQueryEmpty(context, definition.angleRef))
        {
            xDir = evAxis(context, { "axis" : definition.angleRef }).direction;
        }
        xDir = xDir - dot(xDir, axisDir) * axisDir;
        if (norm(xDir) < 1e-6)
        {
            throw regenError("Zero-angle reference can't be parallel to the arm axis.", ["angleRef"]);
        }
        xDir = normalize(xDir);
        const yDir = cross(axisDir, xDir);

        const brimFrame = coordSystem(brim.origin, xDir, axisDir);
        var origin;
        if (!isQueryEmpty(context, definition.axisPoint))
        {
            const p = evVertexPoint(context, { "vertex" : definition.axisPoint });
            origin = p - dot(p - brim.origin, axisDir) * axisDir;
        }
        else
        {
            const bbox = evBox3d(context, { "topology" : definition.shellFaces, "cSys" : brimFrame, "tight" : true });
            const mid = (bbox.minCorner + bbox.maxCorner) / 2;
            origin = toWorld(brimFrame, vector(mid[0], mid[1], 0 * meter));
        }
        const axisFrame = coordSystem(origin, xDir, axisDir);
        const brimAtAxis = plane(origin, axisDir, xDir);

        const bounds = evBox3d(context, { "topology" : qUnion([shellBody, insertBody]) });
        const reach = 2 * norm(bounds.maxCorner - bounds.minCorner);

        // ---------- which side of the face is the cavity ----------
        const firstFace = evaluateQuery(context, definition.shellFaces)[0];
        const tangent = evFaceTangentPlane(context, { "face" : firstFace, "parameter" : vector(0.5, 0.5) });
        const onAxis = origin + dot(tangent.origin - origin, axisDir) * axisDir;
        var flip = dot(tangent.normal, onAxis - tangent.origin) < 0 * meter; // normal points away from axis
        if (definition.flipSide)
        {
            flip = !flip;
        }

        // ---------- cutting boxes (in local frames) ----------
        const h = definition.ribHeight;
        const c = definition.clearance;

        var ribBoxes = [];
        var ribGrooveBoxes = [];
        for (var rib in definition.ribs)
        {
            const radial = cos(rib.angle) * xDir + sin(rib.angle) * yDir;
            const frame = coordSystem(origin, radial, axisDir);
            const hw = rib.width / 2;
            ribBoxes = append(ribBoxes, { "cSys" : frame,
                        "c1" : vector(0 * meter, -hw, 0 * meter),
                        "c2" : vector(reach, hw, ribLen) });
            // Groove is wider by the clearance, runs out through the brim, and overshoots the distal end.
            ribGrooveBoxes = append(ribGrooveBoxes, { "cSys" : frame,
                        "c1" : vector(0 * meter, -hw - c, -reach),
                        "c2" : vector(reach, hw + c, ribLen + c) });
        }

        // ---------- build keys and groove tools (before touching the shell) ----------
        var keyBodies = [];
        var grooveBodies = [];

        if (size(ribBoxes) > 0)
        {
            const ribs = buildConformalKeys(context, id + "ribs", definition.shellFaces, ribBoxes, h, flip);
            if (definition.leadIn)
            {
                leadInChamfer(context, id, id + "leadIn", ribs, definition.shellFaces, brimAtAxis, h);
            }
            keyBodies = append(keyBodies, ribs);
            grooveBodies = append(grooveBodies,
                buildConformalKeys(context, id + "ribGrooves", definition.shellFaces, ribGrooveBoxes, h + c, flip));
        }

        if (definition.addBead)
        {
            const z = definition.beadDistance;
            const bw = definition.beadWidth / 2;
            if (z + bw > ribLen)
            {
                throw regenError("Snap bead sits past the end of the ribs (start + rib length).", ["beadDistance"]);
            }
            keyBodies = append(keyBodies,
                buildConformalKeys(context, id + "bead", definition.shellFaces,
                    [{ "cSys" : axisFrame, "c1" : vector(-reach, -reach, z - bw), "c2" : vector(reach, reach, z + bw) }],
                    definition.beadHeight, flip));
            grooveBodies = append(grooveBodies,
                buildConformalKeys(context, id + "beadGroove", definition.shellFaces,
                    [{ "cSys" : axisFrame, "c1" : vector(-reach, -reach, z - bw - c), "c2" : vector(reach, reach, z + bw + c) }],
                    definition.beadHeight + c, flip));
        }

        if (isQueryEmpty(context, qUnion(keyBodies)))
        {
            throw regenError("No key geometry was produced. Check the rib length reaches the shell face, or toggle Flip side.");
        }

        warnIfSymmetric(context, id, definition.ribs);

        if (definition.previewOnly)
        {
            reportFeatureInfo(context, id, "Preview only: keys and groove tools are left as separate bodies.");
            return;
        }

        // ---------- apply ----------
        opBoolean(context, id + "addKeys", {
                    "tools" : qUnion([shellBody, qUnion(keyBodies)]),
                    "operationType" : BooleanOperationType.UNION
                });
        opBoolean(context, id + "cutGrooves", {
                    "tools" : qUnion(grooveBodies),
                    "targets" : insertBody,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
    });

// Thickens the shell face into the cavity and keeps only the parts inside the given boxes,
// so every key follows the organic surface exactly.
function buildConformalKeys(context is Context, id is Id, faces is Query, boxes is array,
    height is ValueWithUnits, flip is boolean) returns Query
{
    var slabs = [];
    for (var i = 0; i < size(boxes); i += 1)
    {
        slabs = append(slabs, makeLocalBox(context, id + ("slab" ~ i), boxes[i].cSys, boxes[i].c1, boxes[i].c2));
    }
    if (size(slabs) > 1)
    {
        opBoolean(context, id + "star", {
                    "tools" : qUnion(slabs),
                    "operationType" : BooleanOperationType.UNION
                });
    }

    opThicken(context, id + "layer", {
                "entities" : faces,
                "thickness1" : flip ? OVERLAP : height,
                "thickness2" : flip ? height : OVERLAP
            });

    // Keep layer ∩ boxes (works per layer body, even if the faces aren't all connected).
    opBoolean(context, id + "trim", {
                "targets" : qCreatedBy(id + "layer", EntityType.BODY),
                "tools" : qUnion(slabs),
                "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT
            });

    return qCreatedBy(id + "layer", EntityType.BODY);
}

function makeLocalBox(context is Context, id is Id, cSys is CoordSystem, c1 is Vector, c2 is Vector) returns Query
{
    fCuboid(context, id + "box", { "corner1" : c1, "corner2" : c2 });
    const body = qCreatedBy(id + "box", EntityType.BODY);
    opTransform(context, id + "move", { "bodies" : body, "transform" : toWorld(cSys) });
    return body;
}

// Chamfers the top (cavity-side) edge of each rib where it meets the brim plane,
// giving the insert's grooves a ramp to find the ribs on.
function leadInChamfer(context is Context, featureId is Id, id is Id, ribBodies is Query, faces is Query,
    brimPlane is Plane, height is ValueWithUnits)
{
    var topEdges = [];
    for (var edge in evaluateQuery(context, qCoincidesWithPlane(qOwnedByBody(ribBodies, EntityType.EDGE), brimPlane)))
    {
        if (evDistance(context, { "side0" : edge, "side1" : faces }).distance > 0.7 * height)
        {
            topEdges = append(topEdges, edge);
        }
    }
    if (size(topEdges) == 0)
    {
        reportFeatureWarning(context, featureId,
            "No rib ends at the start line, so no lead-in was added. Set 'Start below top face' to a few mm.");
        return;
    }
    var ok = false;
    try silent
    {
        opChamfer(context, id, {
                    "entities" : qUnion(topEdges),
                    "chamferType" : ChamferType.EQUAL_OFFSETS,
                    "width" : 0.8 * height
                });
        ok = true;
    }
    if (!ok)
    {
        reportFeatureWarning(context, featureId, "Lead-in chamfer failed, ribs were built without it.");
    }
}

// Flags rib layouts that let the insert seat in more than one orientation.
function warnIfSymmetric(context is Context, id is Id, ribs is array)
{
    const n = size(ribs);
    if (n < 2)
    {
        return;
    }
    for (var rib in ribs)
    {
        if (abs(rib.width - ribs[0].width) > 0.05 * millimeter)
        {
            return;
        }
    }
    var angles = [];
    for (var rib in ribs)
    {
        angles = append(angles, rib.angle);
    }
    angles = sort(angles, function(a, b) { return (a - b) / radian; });

    const gap0 = angles[1] - angles[0];
    for (var i = 0; i < n; i += 1)
    {
        const gap = (i == n - 1) ? (2 * PI * radian - angles[i] + angles[0]) : (angles[i + 1] - angles[i]);
        if (abs(gap - gap0) > 0.5 * degree)
        {
            return;
        }
    }
    reportFeatureInfo(context, id, "Ribs are evenly spaced and equal width, so the insert fits " ~ n ~
            " ways. Make one rib wider to clock it.");
}