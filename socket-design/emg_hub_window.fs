FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// EMG hub window and mounts
//
// Cuts a window in the shell for the MindRove hub and builds two slot pods,
// either one on each side of it (+Y and -Y, across the hub) or one past each
// end of it (+X and -X, above and below), picked with "Pod layout". Both
// layouts use the same pod shape and orientation, and both pods open the same
// way. The pods are placed automatically so their nearest point touches the
// window edge, or, with "Gap between pods and window" on, sits that gap away
// from it. Each pod is a backing channel
// against the wall, lips overhanging it from both sides, and a floor with its
// own lip at the closed end, so the bracket foot locks in on three sides and
// slides in through the open end. The hub's TPU rails and L legs are modelled
// separately; this feature only builds the socket side.
//
// Placement comes from one mate connector at the hub centre:
// - origin: window centre on the shell surface
// - Z: inward normal, toward the forearm
// - X: up the socket. This is the SLIDE direction. "Slot open ends" sets which
//      end of each slot is open: both up (+X), both down (-X), or, for the
//      above/below layout, both toward or both away from the window.
// - Y: across the hub (Z cross X). The two pods sit at +Y and -Y.
// The connector only sets where things go and which way they slide. All the
// shape comes from the real shell surface.
//
// Window
// - A rounded or chamfered rectangle on the connector's XY plane, cut straight
//   along Z from -reach to +reach. The size you enter is the final cut size.
//   Chamfers are set separately along X and Y, so the corners can hug a hub
//   whose ends taper and give that wall back to the mounts around it.
//
// Ray probes retry with micron-sized sideways nudges when a ray slips through
// at an edge, seam or tangent spot, and the window check falls back to a
// distance test before deciding the shell isn't there.
//
// Pods
// - Each pod gets its own frame at its centre on the wall:
//     nP:     wall normal there, pointing away from the material (the side the
//             pod is built on)
//     up:     tangent to the wall, spun about nP so it runs parallel to the
//             window's side edge next to the pod (that edge's direction,
//             projected onto the pod's tangent plane)
//     across: perpendicular to up and nP
// - Every cutting plane of a pod shares that pod's "across" normal and is only
//   offset sideways, so its two rails stay parallel and the slot keeps the same
//   width end to end.
// - Pod depth comes from THICKENING the wall face, so the backing and lips
//   follow the real wall contour at every point (no thinning).
//
// Section across a pod (looking along "up"):
//
//      rail    lip                  lip    rail
//     ______ _______          _______ ______   <- lip layer
//    |      |_______|        |_______|      |
//    |      |                        |      |   <- backing space
//    |______|________________________|______|   <- wall
//            <---- mount width ----->
//
// Along "up", the floor closes one end and a bottom lip overhangs the floor.
// The other end is open for the foot to slide in.
//
// Optional extras:
// - Mount fillets round every edge around the pods' top faces (rail tops, lip
//   tops, floor top).
// - Wiring notches: a rectangular notch off the window's +Y side wall, -Y side
//   wall, or both, open into the window, cut straight along Z like the window.
// - Liner (insert) cut: the hub window is cut through the TPU liner part,
//   grown by the clearance all round (straight edges pushed out, round corners
//   and chamfers kept parallel to the shell's). Optionally the wiring
//   notch(es) too. Made with the same tool type as the shell window, so a
//   square-to-the-wall shell cut gives a square-to-the-wall liner cut.
//
// The shell is always the boolean TARGET (listed first), so it keeps its
// identity.
//
// If something fails, turn on "Debug: keep construction bodies" to see the
// window tool, the thickened layers and the cutting boxes with no booleans.

// ---------- Bounds ----------
const WIN_LENGTH_BOUNDS = { (meter) : [0.005, 0.06, 0.3], (centimeter) : 6, (millimeter) : 60, (inch) : 2.4 } as LengthBoundSpec;
const WIN_WIDTH_BOUNDS = { (meter) : [0.005, 0.045, 0.3], (centimeter) : 4.5, (millimeter) : 45, (inch) : 1.8 } as LengthBoundSpec;
const CHAMFER_BOUNDS = { (meter) : [1e-4, 0.008, 0.15], (centimeter) : 0.8, (millimeter) : 8, (inch) : 0.3 } as LengthBoundSpec;
const WIN_RADIUS_BOUNDS ={ (meter) : [0, 0.003, 0.05], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
const REACH_BOUNDS = { (meter) : [0.002, 0.02, 0.2], (centimeter) : 2, (millimeter) : 20, (inch) : 0.8 } as LengthBoundSpec;
const FILLET_BOUNDS = { (meter) : [1e-5, 0.0005, 0.01], (centimeter) : 0.05, (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;

const POD_GAP_BOUNDS = { (meter) : [0, 0.002, 0.2], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const SLOT_OFFSET_BOUNDS = { (meter) : [-0.2, 0, 0.2], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const SLOT_LENGTH_BOUNDS = { (meter) : [0.002, 0.02, 0.2], (centimeter) : 2, (millimeter) : 20, (inch) : 0.8 } as LengthBoundSpec;

const MOUNT_WIDTH_BOUNDS = { (meter) : [1e-4, 0.01, 0.1], (centimeter) : 1, (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const BACKING_BOUNDS = { (meter) : [1e-5, 0.0024, 0.05], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.1 } as LengthBoundSpec;
const LIP_THICKNESS_BOUNDS = { (meter) : [1e-5, 0.0012, 0.02], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.05 } as LengthBoundSpec;
const LIP_OVERHANG_BOUNDS = { (meter) : [0, 0.002, 0.02], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const FLOOR_BOUNDS = { (meter) : [0, 0.0012, 0.02], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.05 } as LengthBoundSpec;
const RAIL_WIDTH_BOUNDS = { (meter) : [1e-4, 0.0024, 0.05], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.1 } as LengthBoundSpec;

const NOTCH_DEPTH_BOUNDS = { (meter) : [1e-4, 0.0024, 0.05], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.1 } as LengthBoundSpec;
const NOTCH_HEIGHT_BOUNDS = { (meter) : [1e-4, 0.01, 0.1], (centimeter) : 1, (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;

const LINER_CLEARANCE_BOUNDS = { (meter) : [0, 0.003, 0.02], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;

// How far the notch tool reaches back into the window (meters), so its inner
// face never lands on the window's side wall.
const NOTCH_OVERLAP = 0.001;

// Construction margins (meters). Cutting tools extend this far past the pod
// on the wall side and the open side so they always fully cut it.
const MARGIN_OUT = 0.004;
const MARGIN_IN = 0.004;
// Overshoot past the open end, so the slot is cleanly open.
const MARGIN = 0.001;

// Walking along the wall (meters): step length, and how far each step looks
// from off the build side so it stays on this side of the wall.
const WALK_STEP = 0.0005;
const WALK_LIFT = 0.0003;
// Lift used when finding the wall under each pod corner. Corners sit on the
// pod's tangent plane, which on an inside (concave) wall dips into the
// material, so look from further off the wall.
const CORNER_LIFT = 0.003;

// Two ray hits closer than this (meters) are the same surface (a ray landing
// on an edge between two faces reports both).
const HIT_TOL = 1e-7;

// How far (meters, each side) a failed window probe looks again, only to
// report how far away the shell actually is.
const LONG_REACH = 0.2;

export enum WindowCorner
{
    annotation { "Name" : "Round" }
    ROUND,
    annotation { "Name" : "Chamfer" }
    CHAMFER
}

export enum HubMountSide
{
    annotation { "Name" : "Outside surface" }
    OUTSIDE,
    annotation { "Name" : "Inside surface" }
    INSIDE
}

export enum PodLayout
{
    annotation { "Name" : "Beside window (+/-Y)" }
    BESIDE,
    annotation { "Name" : "Above and below window (+/-X)" }
    ABOVE_BELOW
}

// Which end of each slot is open (where the foot slides in).
export enum SlotOpening
{
    annotation { "Name" : "Both up (+X)" }
    BOTH_UP,
    annotation { "Name" : "Both down (-X)" }
    BOTH_DOWN,
    annotation { "Name" : "Both toward window (above/below only)" }
    TOWARD_WINDOW,
    annotation { "Name" : "Both away from window (above/below only)" }
    AWAY_FROM_WINDOW
}

export enum HubSide
{
    annotation { "Name" : "+Y side" }
    PLUS_Y,
    annotation { "Name" : "-Y side" }
    MINUS_Y,
    annotation { "Name" : "Both sides" }
    BOTH
}

annotation { "Feature Type Name" : "EMG hub window and mounts" }
export const emgHubWindowMounts = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Group Name" : "Placement" }
        {
            annotation { "Name" : "Shell part", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
            definition.shell is Query;

            annotation { "Name" : "Hub centre mate connector (Z toward forearm, X up the socket)", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
            definition.hubConnector is Query;

            annotation { "Name" : "Search / cut reach (each side of connector, along Z)" }
            isLength(definition.reach, REACH_BOUNDS);
        }

        annotation { "Group Name" : "Window" }
        {
            annotation { "Name" : "Window length (along X)" }
            isLength(definition.windowLength, WIN_LENGTH_BOUNDS);

            annotation { "Name" : "Window width (along Y)" }
            isLength(definition.windowWidth, WIN_WIDTH_BOUNDS);

            annotation { "Name" : "Corner style", "Default" : WindowCorner.ROUND }
            definition.cornerStyle is WindowCorner;

            if (definition.cornerStyle == WindowCorner.ROUND)
            {
                annotation { "Name" : "Window corner radius" }
                isLength(definition.windowCornerRadius, WIN_RADIUS_BOUNDS);
            }

            if (definition.cornerStyle == WindowCorner.CHAMFER)
            {
                annotation { "Name" : "Chamfer length along X (up the socket)" }
                isLength(definition.chamferX, CHAMFER_BOUNDS);

                annotation { "Name" : "Chamfer length along Y (across the hub)" }
                isLength(definition.chamferY, CHAMFER_BOUNDS);
            }

            annotation { "Name" : "Cut window square to the wall (sides aim at the socket axis)", "Default" : true }
            definition.radialCut is boolean;

            annotation { "Name" : "Fillet window edges", "Default" : false }
            definition.filletWindow is boolean;

            if (definition.filletWindow)
            {
                annotation { "Name" : "Window edge fillet radius" }
                isLength(definition.windowFilletRadius, FILLET_BOUNDS);
            }
        }

        annotation { "Group Name" : "Mount placement" }
        {
            annotation { "Name" : "Mount surface" }
            definition.mountSide is HubMountSide;

            annotation { "Name" : "Pod layout" }
            definition.podLayout is PodLayout;

            // One declaration each (Onshape doesn't allow a parameter in both
            // branches of an if/else). Their meaning depends on the layout.
            annotation { "Name" : "Gap between pods and window (off = pods touch the window edge)", "Default" : false }
            definition.useGap is boolean;

            if (definition.useGap)
            {
                annotation { "Name" : "Gap (pod's inner extreme to window edge)" }
                isLength(definition.podGap, POD_GAP_BOUNDS);
            }

            annotation { "Name" : "Slot offset (along X beside / along Y above-below)" }
            isLength(definition.slotOffset, SLOT_OFFSET_BOUNDS);

            annotation { "Name" : "Slot length (along the wall, slide direction)" }
            isLength(definition.slotLength, SLOT_LENGTH_BOUNDS);

            annotation { "Name" : "Slot open ends" }
            definition.openEnd is SlotOpening;
        }

        annotation { "Group Name" : "Slot profile" }
        {
            annotation { "Name" : "Mount width (straight across at wall)" }
            isLength(definition.mountWidth, MOUNT_WIDTH_BOUNDS);

            annotation { "Name" : "Backing space (wall to lip underside)" }
            isLength(definition.backing, BACKING_BOUNDS);

            annotation { "Name" : "Lip thickness" }
            isLength(definition.lipThickness, LIP_THICKNESS_BOUNDS);

            annotation { "Name" : "Lip overhang (each side)" }
            isLength(definition.lipOverhang, LIP_OVERHANG_BOUNDS);

            annotation { "Name" : "Floor thickness (closed end)" }
            isLength(definition.floorThickness, FLOOR_BOUNDS);

            annotation { "Name" : "Bottom lip overhang (above floor)" }
            isLength(definition.bottomLipOverhang, LIP_OVERHANG_BOUNDS);

            annotation { "Name" : "Pod rail width (each side of the slot)" }
            isLength(definition.railWidth, RAIL_WIDTH_BOUNDS);

            annotation { "Name" : "Fillet mounts (top edges)", "Default" : false }
            definition.filletMounts is boolean;

            if (definition.filletMounts)
            {
                annotation { "Name" : "Mount edge fillet radius" }
                isLength(definition.mountFilletRadius, FILLET_BOUNDS);
            }

            annotation { "Name" : "Merge mounts into shell", "Default" : true }
            definition.mergeIntoShell is boolean;
        }

        annotation { "Group Name" : "Wiring notch" }
        {
            annotation { "Name" : "Add wiring notch on window side", "Default" : true }
            definition.addNotch is boolean;

            if (definition.addNotch)
            {
                annotation { "Name" : "Notch side" }
                definition.notchSide is HubSide;

                annotation { "Name" : "Notch depth (out from window side, across Y)" }
                isLength(definition.notchDepth, NOTCH_DEPTH_BOUNDS);

                annotation { "Name" : "Notch height (along X)" }
                isLength(definition.notchHeight, NOTCH_HEIGHT_BOUNDS);

                annotation { "Name" : "Notch offset along X" }
                isLength(definition.notchOffset, SLOT_OFFSET_BOUNDS);
            }
        }

        annotation { "Group Name" : "Liner (insert)" }
        {
            annotation { "Name" : "Cut the window through the liner", "Default" : false }
            definition.cutLiner is boolean;

            if (definition.cutLiner)
            {
                annotation { "Name" : "Liner part", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
                definition.liner is Query;

                annotation { "Name" : "Liner clearance (all round the window)" }
                isLength(definition.linerClearance, LINER_CLEARANCE_BOUNDS);

                if (definition.addNotch)
                {
                    annotation { "Name" : "Also cut the wiring notch through the liner", "Default" : false }
                    definition.linerNotch is boolean;
                }
            }
        }

        annotation { "Group Name" : "Debug", "Collapsed By Default" : true }
        {
            annotation { "Name" : "Flip build side (use if pods grow into the shell)" }
            definition.flipBuildSide is boolean;

            annotation { "Name" : "Debug: keep construction bodies (no booleans)" }
            definition.debug is boolean;

            annotation { "Name" : "Debug: show window cut aim (probes, fitted circle, axis, cut edges)" }
            definition.debugAim is boolean;
        }
    }
    {
        printInputs(context, id, "HUB", definition);

        // ---------- Setup (all internal math unitless, meters) ----------
        const shell = definition.shell;
        if (size(evaluateQuery(context, shell)) == 0)
        {
            throw regenError("Select the shell part.", ["shell"]);
        }
        if (size(evaluateQuery(context, definition.hubConnector)) == 0)
        {
            throw regenError("Select the hub centre mate connector.", ["hubConnector"]);
        }
        const shellFaces = qOwnedByBody(shell, EntityType.FACE);
        if (definition.cutLiner)
        {
            if (size(evaluateQuery(context, definition.liner)) == 0)
            {
                throw regenError("Select the liner part.", ["liner"]);
            }
            if (size(evaluateQuery(context, qIntersection([definition.liner, shell]))) > 0)
            {
                throw regenError("The liner part is the shell. Pick the TPU insert.", ["liner"]);
            }
        }

        // Connector frame. Y = Z x X keeps it right-handed.
        const cs = evMateConnector(context, { "mateConnector" : definition.hubConnector });
        const F = {
                "o" : cs.origin / meter,
                "x" : cs.xAxis,
                "y" : cross(cs.zAxis, cs.xAxis),
                "z" : cs.zAxis
            };

        const reach = definition.reach / meter;

        const winL = definition.windowLength / meter;
        const winW = definition.windowWidth / meter;
        const chamfer = definition.cornerStyle == WindowCorner.CHAMFER;
        const winR = chamfer ? 0 : definition.windowCornerRadius / meter;
        const chX = chamfer ? definition.chamferX / meter : 0;
        const chY = chamfer ? definition.chamferY / meter : 0;
        // How far each corner eats into the window's side walls along X.
        const cornerX = chamfer ? chX : winR;

        const mountW = definition.mountWidth / meter;
        const halfW = mountW / 2;
        const backing = definition.backing / meter;
        const depth = (definition.backing + definition.lipThickness) / meter;
        const overhang = definition.lipOverhang / meter;
        const floorT = definition.floorThickness / meter;
        const bottomLip = definition.bottomLipOverhang / meter;
        const railW = definition.railWidth / meter;
        const podHalf = halfW + railW;

        const aboveBelow = definition.podLayout == PodLayout.ABOVE_BELOW;
        // Gap from each pod's nearest point to the window edge (0 = touching).
        const gap = definition.useGap ? definition.podGap / meter : 0;
        // Slot offset: along X (beside) or sideways along Y (above/below).
        const xOff = aboveBelow ? 0 : definition.slotOffset / meter;
        const yOff = aboveBelow ? definition.slotOffset / meter : 0;
        const slotL = definition.slotLength / meter;
        // Toward / away from the window only make sense when the pods sit past
        // the window's ends (above/below), since the slots run along X.
        if (!aboveBelow && (definition.openEnd == SlotOpening.TOWARD_WINDOW || definition.openEnd == SlotOpening.AWAY_FROM_WINDOW))
        {
            throw regenError("\"Toward window\" and \"Away from window\" only work with the above/below pod layout. " ~
                    "Use \"Both up\" or \"Both down\" for pods beside the window.", ["openEnd"]);
        }

        const sgn = definition.flipBuildSide ? -1 : 1;
        const debug = definition.debug;

        // ---------- Input checks ----------
        if (winR > 0 && 2 * winR >= min(winL, winW))
        {
            throw regenError("Window corner radius must be less than half the window's shorter side.", ["windowCornerRadius"]);
        }
        if (chamfer && (2 * chX >= winL || 2 * chY >= winW))
        {
            throw regenError("Each chamfer must be less than half the window length (X) and half the window width (Y).", ["chamferX", "chamferY"]);
        }
        if (2 * overhang >= mountW)
        {
            throw regenError("Lip overhang must be less than half the mount width, or the lips close the slot.", ["lipOverhang"]);
        }
        if (floorT + bottomLip >= slotL)
        {
            throw regenError("Floor plus bottom lip must be shorter than the slot.", ["floorThickness", "bottomLipOverhang"]);
        }
        // ---------- Window: is there shell under every part of it? ----------
        // A ray along +Z through each point must hit the shell within the reach.
        // Corner points sit on the corner arcs; mid points sit on the side edges.
        const hx = winL / 2;
        const hy = winW / 2;
        // Corner probe: on the corner arc (round) or the middle of the chamfer edge.
        const kx = chamfer ? chX / 2 : winR * (1 - sqrt(0.5));
        const ky = chamfer ? chY / 2 : winR * (1 - sqrt(0.5));
        const checks = [
                { "p" : [hx - kx, hy - ky], "name" : "+X/+Y corner" },
                { "p" : [hx - kx, -hy + ky], "name" : "+X/-Y corner" },
                { "p" : [-hx + kx, hy - ky], "name" : "-X/+Y corner" },
                { "p" : [-hx + kx, -hy + ky], "name" : "-X/-Y corner" },
                { "p" : [hx, 0], "name" : "+X edge" },
                { "p" : [-hx, 0], "name" : "-X edge" },
                { "p" : [0, hy], "name" : "+Y edge" },
                { "p" : [0, -hy], "name" : "-Y edge" }
            ];
        // Check every point before failing, draw each failed probe in red, and
        // look much further along Z to tell "reach too short" apart from
        // "no shell under this point at all".
        var missing = "";
        var rayMissed = [];
        for (var c in checks)
        {
            if (size(wallHits(context, shellFaces, F, c.p[0], c.p[1], reach)) == 0)
            {
                // Rays can slip through at edges, seams or tangent spots even with
                // the nudged retries. If the probe line itself still crosses the
                // shell within the reach, the shell IS there: carry on.
                if (lineCrossesShell(context, shellFaces, F, c.p[0], c.p[1], reach))
                {
                    rayMissed = append(rayMissed, c.name);
                    continue;
                }
                addDebugLine(context, framePoint(F, c.p[0], c.p[1], -reach) * meter,
                    framePoint(F, c.p[0], c.p[1], reach) * meter, DebugColor.RED);
                const far = wallHits(context, shellFaces, F, c.p[0], c.p[1], LONG_REACH);
                var why = "no shell anywhere along Z (hangs off the shell edge or over an existing hole)";
                if (size(far) > 0)
                {
                    var nearest = far[0].z;
                    for (var h in far)
                    {
                        if (abs(h.z) < abs(nearest))
                        {
                            nearest = h.z;
                        }
                    }
                    why = "nearest shell is " ~ mm(nearest) ~ " along Z, reach is only " ~ mm(reach);
                }
                // Second opinion: how close does the full (infinite) probe line come
                // to the shell? 0 here means the line DOES cross the shell and the
                // raycast is what's missing it.
                const probeLine = line(framePoint(F, c.p[0], c.p[1], 0) * meter, F.z);
                addDebugLine(context, framePoint(F, c.p[0], c.p[1], -LONG_REACH) * meter,
                    framePoint(F, c.p[0], c.p[1], LONG_REACH) * meter, DebugColor.YELLOW);
                try silent
                {
                    const dl = evDistance(context, { "side0" : shellFaces, "side1" : probeLine });
                    const cp = dl.sides[0].point / meter;
                    addDebugPoint(context, cp * meter, DebugColor.GREEN);
                    println("  closest shell to the probe line: " ~ mm(dl.distance / meter) ~
                            " away, at Z = " ~ mm(dot(cp - F.o, F.z)) ~ ", X = " ~ mm(dot(cp - F.o, F.x)) ~
                            ", Y = " ~ mm(dot(cp - F.o, F.y)) ~ " (probe is at X = " ~ mm(c.p[0]) ~ ", Y = " ~ mm(c.p[1]) ~ ")");
                }
                println("  connector Z axis in world: " ~ toString(F.z));
                println("Window probe failed at " ~ c.name ~ ": " ~ why);
                missing = missing ~ (missing == "" ? "" : "; ") ~ c.name ~ " (" ~ why ~ ")";
            }
        }
        if (size(rayMissed) > 0)
        {
            println("Window probe rays slipped through at " ~ toString(rayMissed) ~
                    ", but the shell is there (checked by distance), so the window was cut anyway.");
        }
        if (missing != "")
        {
            throw regenError("The window runs off the shell at: " ~ missing ~
                    ". Failed probes are drawn in red.", ["windowLength", "windowWidth", "reach", "hubConnector"]);
        }
        // More than one wall (2 surfaces) inside the reach means the cut would
        // also go into something else: the far side of the socket, a rib, etc.
        if (size(wallHits(context, shellFaces, F, 0, 0, reach)) > 2)
        {
            reportFeatureWarning(context, id, "The window cut passes through more than one wall at its centre " ~
                    "(far side of the socket or another feature). Reduce the reach if that isn't intended.");
        }

        // ---------- Pod centres ----------
        // Beside layout: each pod centre is on the chosen surface at "slot offset"
        // along X, a set distance straight across Y from the window centre (the
        // connector origin). The walk starts where a ray along +Z through (slot
        // offset, 0) meets the chosen surface (entering the wall is the outer
        // surface, hit 0; leaving it is the inner surface, hit 1), then steps
        // along the surface toward +Y / -Y until it reaches that distance.
        // Walking instead of casting a ray at the pod keeps it on the right
        // surface even where the wall is steep relative to Z.
        //
        // Above/below layout: each pod centre is on the chosen surface a set
        // distance straight along X from the window centre, shifted sideways by
        // the slot offset along Y. A ray along +Z finds it.
        //
        // That distance is solved below so each pod touches the window edge, or
        // sits the set gap away from it.
        const hitIndex = definition.mountSide == HubMountSide.OUTSIDE ? 0 : 1;
        const sideLabel = definition.mountSide == HubMountSide.OUTSIDE ? "outer" : "inner";
        var start = undefined;
        if (!aboveBelow)
        {
            const startHits = wallHits(context, shellFaces, F, xOff, 0, reach);
            if (size(startHits) <= hitIndex)
            {
                throw regenError("No " ~ sideLabel ~ " surface found under the connector at this slot offset. " ~
                        "Check the connector sits on the shell, or increase the reach.", ["hubConnector", "slotOffset"]);
            }
            start = framePoint(F, xOff, 0, startHits[hitIndex].z);
        }

        // ---------- One frame per pod ----------
        // Pods are pushed out from the window until their nearest point is exactly
        // "gap" from the window edge (0 = touching): across Y for beside pods,
        // along X for above/below pods. The pod's centre distance is solved by a
        // few correction steps, since the pod tilts with the wall and its nearest
        // corner isn't exactly half a pod width from its centre.
        //
        // A wiring notch on a beside pod's side that overlaps it along X moves
        // that side's edge out to the notch's outer edge, so the pod touches (or
        // sits the gap away from) the notch instead of running into it.
        const winHalf = aboveBelow ? winL / 2 : winW / 2;
        const halfExt = aboveBelow ? slotL / 2 : podHalf;
        var pods = [];
        var faceList = [];
        for (var s in [-1, 1])
        {
            const name = aboveBelow ? (s < 0 ? "-X" : "+X") : (s < 0 ? "-Y" : "+Y");

            var sideEdge = winHalf;
            if (!aboveBelow && definition.addNotch)
            {
                const notchHere = definition.notchSide == HubSide.BOTH ||
                    (s > 0 ? definition.notchSide == HubSide.PLUS_Y : definition.notchSide == HubSide.MINUS_Y);
                const nX = definition.notchOffset / meter;
                const nH = definition.notchHeight / meter;
                if (notchHere && abs(nX - xOff) < nH / 2 + slotL / 2)
                {
                    sideEdge = winW / 2 + definition.notchDepth / meter;
                }
            }
            const target = sideEdge + gap;

            // Beside pods line up with the window's side edge next to them: the
            // wall normal where the plane Y = +/- half window width meets the
            // surface sets the slot direction (see placePod).
            var edgeNormal = undefined;
            if (!aboveBelow)
            {
                const edgeWalk = walkToY(context, shellFaces, F, s, start, winW / 2, sgn);
                if (edgeWalk != undefined)
                {
                    edgeNormal = edgeWalk.nP;
                }
            }

            const P = {
                    "aboveBelow" : aboveBelow, "start" : start, "yOff" : yOff, "hitIndex" : hitIndex,
                    "sgn" : sgn, "reach" : reach, "edgeNormal" : edgeNormal, "podHalf" : podHalf, "slotL" : slotL, "depth" : depth
                };
            var dist = target + halfExt;
            var pl = undefined;
            for (var it = 0; it < 8; it += 1)
            {
                pl = placePod(context, shellFaces, F, s, dist, P);
                if (!pl.ok)
                {
                    break;
                }
                const err = target - (aboveBelow ? pl.nearX : pl.nearY);
                if (abs(err) < 1e-6)
                {
                    break;
                }
                dist += err;
            }
            if (!pl.ok)
            {
                if (pl.upFail == true)
                {
                    throw regenError("At the " ~ name ~ " pod the window edge direction is perpendicular to the wall, " ~
                            "so the slide direction can't be set.", ["podGap"]);
                }
                throw regenError("The " ~ name ~ " pod runs off the shell's " ~ sideLabel ~
                        " surface. Reduce the gap, check the slot offset, or increase the reach.", ["podGap", "slotOffset"]);
            }
            const c = pl.c;
            const nP = pl.nP; // build side: away from the material
            const M = pl.M;
            const nearY = pl.nearY;
            faceList = addFaces(context, faceList, [pl.face]);
            // Frame axes for boxTool: x = across, y = up, z = nP.
            const buildDir = nP;
            const depthAlong = depth;

            // Sanity check: outer pods build away from the forearm (-Z), inner toward it (+Z).
            const expected = definition.mountSide == HubMountSide.OUTSIDE ? -1 : 1;
            if (dot(nP, F.z) * expected < 0)
            {
                reportFeatureWarning(context, id, "The " ~ name ~ " pod looks like it will build into the shell. " ~
                        "Toggle \"Flip build side\" in the Debug group.");
            }

            const near = aboveBelow ? pl.nearX : pl.nearY;
            if (abs(near - target) > 1e-5)
            {
                reportFeatureWarning(context, id, "The " ~ name ~ " pod could only be placed " ~ mm(near - sideEdge) ~
                        " from the window " ~ (sideEdge > winHalf ? "notch" : "edge") ~ " instead of " ~ mm(gap) ~ ".");
            }

            // Footprint corners on the wall: how far the wall curves away from the
            // centre (so the cutting boxes fully contain the pod), and which faces
            // the pod sits on (these get thickened).
            var nMin = 0;
            var nMax = 0;
            for (var a in [-podHalf, podHalf])
            {
                for (var u in [-slotL / 2, slotL / 2])
                {
                    const q = snapToWall(context, shellFaces, framePoint(M, a, u, 0), nP, CORNER_LIFT);
                    faceList = addFaces(context, faceList, [q.face]);
                    const d = dot(q.point - c, buildDir);
                    nMin = min(nMin, d);
                    nMax = max(nMax, d);
                }
            }
            pods = append(pods, { "M" : M, "n0" : nMin - MARGIN_OUT, "n1" : nMax + depthAlong + MARGIN_IN, "nearY" : nearY });
        }

        // ---------- Wiring notch placement checks ----------
        // Each notch opens off one side wall of the window: it runs from that wall
        // outward across Y by "notch depth", and is "notch height" tall along X,
        // centred at "notch offset". It can go on +Y, -Y or both sides.
        const notchX = definition.addNotch ? definition.notchOffset / meter : 0;
        const notchD = definition.addNotch ? definition.notchDepth / meter : 0;
        const notchH = definition.addNotch ? definition.notchHeight / meter : 0;
        var notchSides = [];
        if (definition.addNotch)
        {
            if (definition.notchSide != HubSide.PLUS_Y)
            {
                notchSides = append(notchSides, -1);
            }
            if (definition.notchSide != HubSide.MINUS_Y)
            {
                notchSides = append(notchSides, 1);
            }
            // The notch has to start on the window's straight side wall, not on a
            // rounded corner or past the end of the window.
            if (abs(notchX) + notchH / 2 > winL / 2 - cornerX)
            {
                throw regenError("The wiring notch runs past the straight part of the window's side wall. " ~
                        "Move it toward the window centre or make it shorter.", ["notchOffset", "notchHeight"]);
            }
        }
        for (var ns in notchSides)
        {
            const sideName = ns < 0 ? "-Y" : "+Y";
            if (size(wallHits(context, shellFaces, F, notchX, ns * (winW / 2 + notchD), reach)) == 0)
            {
                throw regenError("The " ~ sideName ~ " wiring notch runs off the shell.", ["notchDepth"]);
            }
            if (aboveBelow)
            {
                continue; // pods sit off the window's ends, clear of the side-wall notches
            }
            // Pods were built in order -Y, +Y.
            const pod = pods[ns < 0 ? 0 : 1];
            const xOverlap = abs(notchX - xOff) < notchH / 2 + slotL / 2;
            if (xOverlap && winW / 2 + notchD > pod.nearY + 1e-5) // pods normally clear notches automatically
            {
                reportFeatureWarning(context, id, "The " ~ sideName ~ " wiring notch runs into the " ~ sideName ~
                        " pod. Move it along X, make it shallower, or add a gap between the pods and the window.");
            }
        }
        // Face queries are taken before any booleans run, so they still resolve.
        const wall = qUnion(faceList);

        // ---------- Layers from the wall ----------
        // Layer A: wall -> backing (where the bracket foot goes).
        // Layer B: backing -> backing + lip (rail tops and lips).
        var thickened = false;
        try silent
        {
            thickenWall(context, id + "layerA", wall, backing, sgn);
            thickenWall(context, id + "layerB", wall, depth, sgn);
            thickenWall(context, id + "layerBTool", wall, backing, sgn);
            thickened = true;
        }
        if (!thickened)
        {
            throw regenError("Could not thicken the wall under the pods. The face may have concave areas tighter than " ~
                    "the pod depth somewhere. Try a smaller backing / lip, or split the face so only the region " ~
                    "near the hub is used.", ["backing"]);
        }
        const layerA = qBodyType(qCreatedBy(id + "layerA", EntityType.BODY), BodyType.SOLID);
        const layerB = qBodyType(qCreatedBy(id + "layerB", EntityType.BODY), BodyType.SOLID);
        const layerBTool = qBodyType(qCreatedBy(id + "layerBTool", EntityType.BODY), BodyType.SOLID);

        // ---------- Cutting boxes, all in each pod's own frame ----------
        // Along "up": closed end has the floor, then the bottom lip; the other end
        // is open. Each pod has its own open end (pods[0] is the -X / -Y pod,
        // pods[1] the +X / +Y pod; "up" points toward +X on both).
        var ends = [];
        for (var i = 0; i < 2; i += 1)
        {
            const side = i == 0 ? -1 : 1;
            var entry = 1;
            if (definition.openEnd == SlotOpening.BOTH_DOWN)
            {
                entry = -1;
            }
            else if (definition.openEnd == SlotOpening.TOWARD_WINDOW)
            {
                entry = -side;
            }
            else if (definition.openEnd == SlotOpening.AWAY_FROM_WINDOW)
            {
                entry = side;
            }
            const closedEnd = -entry * slotL / 2;
            const openEnd = entry * slotL / 2 + entry * MARGIN;
            const chanStart = floorT > 0 ? closedEnd + entry * floorT : closedEnd - entry * MARGIN;
            const openStart = closedEnd + entry * (floorT + bottomLip);
            ends = append(ends, {
                        "c0" : min(chanStart, openEnd), "c1" : max(chanStart, openEnd),
                        "o0" : min(openStart, openEnd), "o1" : max(openStart, openEnd)
                    });
        }

        // Separate loops: operations under one parent ID must run back to back.
        var podBoxes = [];
        for (var i = 0; i < 2; i += 1)
        {
            const p = pods[i];
            podBoxes = append(podBoxes, boxTool(context, id + "podBox" + ("p" ~ i), p.M,
                        -podHalf, podHalf, -slotL / 2, slotL / 2, p.n0, p.n1));
        }
        var channelTools = [];
        for (var i = 0; i < 2; i += 1)
        {
            const p = pods[i];
            channelTools = append(channelTools, boxTool(context, id + "channelTool" + ("p" ~ i), p.M,
                        -halfW, halfW, ends[i].c0, ends[i].c1, p.n0, p.n1));
        }
        var openTools = [];
        for (var i = 0; i < 2; i += 1)
        {
            const p = pods[i];
            openTools = append(openTools, boxTool(context, id + "openTool" + ("p" ~ i), p.M,
                        -(halfW - overhang), halfW - overhang, ends[i].o0, ends[i].o1, p.n0, p.n1));
        }

        // Window tool. The cut itself runs after the pods are merged, so the wall
        // faces picked above aren't changed before they're thickened.
        // Radial cut: the window's side walls (across Y) aim at the socket's axis,
        // so they meet the curved wall square instead of slicing it at a slant and
        // leaving thin wedges. The axis is found from the wall's own curve beside
        // the window (a circle through three points on it), so a seam or slot
        // through the middle of the window doesn't matter.
        var axis = undefined;
        if (definition.radialCut)
        {
            const fit = wallCurveCentre(context, shellFaces, F, winW, reach, definition.debugAim);
            if (fit.ok)
            {
                axis = fit;
                println("Window cut: SQUARE TO THE WALL. Sides aimed at the socket axis " ~ mm(fit.zc) ~ " in along Z, " ~
                        mm(fit.yc) ~ " across Y (fitted radius " ~ mm(fit.r) ~ ").");
            }
            else
            {
                println("Window cut: STRAIGHT along Z (fallback). Reason: " ~ fit.why);
                reportFeatureWarning(context, id, "Window cut straight along Z, not square to the wall: " ~ fit.why ~
                        " Turn on \"Debug: show window cut aim\" to see the probes.");
            }
        }
        else
        {
            println("Window cut: STRAIGHT along Z (square-to-wall option is off).");
        }
        const winTool = axis != undefined ?
            radialWindowTool(context, shellFaces, id + "window" + "tool", F, windowOutline(winL, winW, winR, chX, chY, chamfer),
                -reach, min(reach, 0.8 * axis.zc), axis.zc, axis.yc, axis.r, definition.debugAim) :
            (chamfer ?
                chamferRectTool(context, id + "window" + "tool", F, winL, winW, chX, chY, -reach, reach) :
                roundedRectTool(context, id + "window" + "tool", F, winL, winW, winR, -reach, reach));

        // Wiring notch tool: a box in the connector frame, from just inside the
        // window's side wall out to the notch depth, cut straight along Z like
        // the window. It's cut after the window.
        var notchTools = [];
        for (var ns in notchSides)
        {
            const yIn = ns * (winW / 2 - NOTCH_OVERLAP);
            const yOut = ns * (winW / 2 + notchD);
            notchTools = append(notchTools, boxTool(context, id + "notch" + (ns < 0 ? "minusY" : "plusY"), F,
                        notchX - notchH / 2, notchX + notchH / 2, min(yIn, yOut), max(yIn, yOut), -reach, reach));
        }

        // ---------- Liner (insert) tool ----------
        // The window outline grown by the clearance, built while the shell is
        // untouched; it's cut at the end.
        var linerWinTool = undefined;
        var linerNotchTools = [];
        if (definition.cutLiner)
        {
            const lc = definition.linerClearance / meter;
            const lr = winR > 0 ? winR + lc : 0;
            // Chamfers: push each chamfer edge out by the clearance too, so it stays
            // parallel to the shell's chamfer (its legs along X and Y change).
            var lchX = chX;
            var lchY = chY;
            if (chamfer)
            {
                const L = sqrt(chX * chX + chY * chY);
                lchX = chX + lc * (chX + chY - L) / chY;
                lchY = chY + lc * (chX + chY - L) / chX;
            }
            const lL = winL + 2 * lc;
            const lW = winW + 2 * lc;
            // Square-to-the-wall only works while the whole liner outline stays
            // inside the fitted shell curve; past it the aim lines blow up. Then
            // cut the liner window straight along Z instead.
            const linerOutline = windowOutline(lL, lW, lr, lchX, lchY, chamfer);
            var linerRadialOk = axis != undefined;
            if (linerRadialOk)
            {
                for (var pt in linerOutline)
                {
                    if (abs(pt[1] - axis.yc) > 0.95 * axis.r)
                    {
                        linerRadialOk = false;
                    }
                }
                if (!linerRadialOk)
                {
                    println("Liner window: " ~ mm(lW) ~ " wide is too wide to cut square to the wall (shell curve radius " ~
                            mm(axis.r) ~ "), cut straight along Z instead.");
                    reportFeatureInfo(context, id, "The liner window (window + clearance) is wider than the shell's curve, " ~
                            "so it was cut straight along Z rather than square to the wall.");
                }
            }
            linerWinTool = linerRadialOk ?
                radialWindowTool(context, shellFaces, id + "linerWindow" + "tool", F, linerOutline,
                    -reach, min(reach, 0.8 * axis.zc), axis.zc, axis.yc, axis.r, false) :
                (chamfer ?
                    chamferRectTool(context, id + "linerWindow" + "tool", F, lL, lW, lchX, lchY, -reach, reach) :
                    roundedRectTool(context, id + "linerWindow" + "tool", F, lL, lW, lr, -reach, reach));

            if (definition.addNotch && definition.linerNotch == true)
            {
                for (var ns in notchSides)
                {
                    const yIn = ns * (winW / 2 - NOTCH_OVERLAP);
                    const yOut = ns * (winW / 2 + notchD + lc);
                    linerNotchTools = append(linerNotchTools, boxTool(context, id + "linerNotch" + (ns < 0 ? "minusY" : "plusY"), F,
                                notchX - notchH / 2 - lc, notchX + notchH / 2 + lc, min(yIn, yOut), max(yIn, yOut), -reach, reach));
                }
            }
        }

        if (debug)
        {
            return; // leave all construction bodies visible
        }

        // ---------- Trim layers to the two pod footprints ----------
        opBoolean(context, id + "trimA", {
                    "tools" : qUnion(podBoxes),
                    "targets" : layerA,
                    "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                    "keepTools" : true
                });
        // Trim the full-depth layer B while it's still a clean thicken body...
        opBoolean(context, id + "trimB", {
                    "tools" : qUnion(podBoxes),
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT
                });
        // ...then remove the backing zone. layerBTool is untrimmed, so its side
        // faces sit far outside the pods and don't coincide with anything.
        opBoolean(context, id + "splitLayers", {
                    "tools" : layerBTool,
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });

        // ---------- Channel (backing space) and lip opening ----------
        opBoolean(context, id + "cutChannels", {
                    "tools" : qUnion(channelTools),
                    "targets" : layerA,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
        opBoolean(context, id + "cutOpenings", {
                    "tools" : qUnion(openTools),
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });

        // ---------- Join each pod's layers into one body ----------
        opBoolean(context, id + "joinPods", {
                    "tools" : qUnion([layerA, layerB]),
                    "operationType" : BooleanOperationType.UNION
                });
        const podBodies = qUnion([layerA, layerB]); // whichever identity the join kept

        // ---------- Mount fillets (optional, off by default) ----------
        // Done before merging, while the wall faces picked above still resolve.
        // The pods' top faces (rail tops, lip tops, floor top) sit exactly one pod
        // depth off the wall, and every edge around them gets rounded.
        if (definition.filletMounts)
        {
            const topEdges = findTopEdges(context, qOwnedByBody(podBodies, EntityType.FACE), wall, depth);
            filletWithFallback(context, id + "mountFillet", topEdges, definition.mountFilletRadius, "mount", id);
        }

        // ---------- Merge ----------
        if (definition.mergeIntoShell)
        {
            // Shell listed first so the merged body keeps the shell's identity.
            opBoolean(context, id + "merge", {
                        "tools" : qUnion([shell, podBodies]),
                        "operationType" : BooleanOperationType.UNION
                    });
        }

        // ---------- Window cut ----------
        opBoolean(context, id + "windowCut", {
                    "tools" : winTool,
                    "targets" : shell,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
        // A subtraction that splits the target creates new bodies under its own id.
        if (size(evaluateQuery(context, qBodyType(qCreatedBy(id + "windowCut", EntityType.BODY), BodyType.SOLID))) > 0)
        {
            throw regenError("The window cut splits the shell into separate pieces. Shrink the window or reduce the reach.",
                ["windowLength", "windowWidth", "reach"]);
        }

        if (definition.filletWindow)
        {
            // Window side faces now in the shell, wherever the boolean attributed them.
            const winFaces = qIntersection([
                        qBodyType(qUnion([qCreatedBy(id + "window", EntityType.FACE), qCreatedBy(id + "windowCut", EntityType.FACE)]),
                            BodyType.SOLID),
                        qOwnedByBody(shell, EntityType.FACE)
                    ]);
            filletWithFallback(context, id + "windowFillet", boundaryEdges(context, winFaces),
                definition.windowFilletRadius, "window", id);
        }

        // ---------- Wiring notch ----------
        if (size(notchTools) > 0)
        {
            var notchOk = false;
            try silent
            {
                opBoolean(context, id + "notchCut", {
                            "tools" : qUnion(notchTools),
                            "targets" : shell,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });
                notchOk = true;
            }
            if (!notchOk)
            {
                reportFeatureWarning(context, id, "Could not cut the wiring notch. Turn on Debug to see where its tool sits.");
            }
        }

        // ---------- Liner (insert) cut ----------
        if (definition.cutLiner)
        {
            var linerFailed = [];
            var ok = false;
            try silent
            {
                opBoolean(context, id + "linerWindowCut", {
                            "tools" : linerWinTool,
                            "targets" : definition.liner,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });
                ok = true;
            }
            if (!ok)
            {
                linerFailed = append(linerFailed, "window");
            }
            if (size(linerNotchTools) > 0)
            {
                ok = false;
                try silent
                {
                    opBoolean(context, id + "linerNotchCut", {
                                "tools" : qUnion(linerNotchTools),
                                "targets" : definition.liner,
                                "operationType" : BooleanOperationType.SUBTRACTION
                            });
                    ok = true;
                }
                if (!ok)
                {
                    linerFailed = append(linerFailed, "wiring notch");
                }
            }
            // Anything a failed cut left behind.
            const linerLeft = qSubtraction(qBodyType(qUnion([
                                qCreatedBy(id + "linerWindow", EntityType.BODY),
                                qCreatedBy(id + "linerNotch", EntityType.BODY)
                            ]), BodyType.SOLID), definition.liner);
            if (size(evaluateQuery(context, linerLeft)) > 0)
            {
                opDeleteBodies(context, id + "linerCleanup", { "entities" : linerLeft });
            }
            if (size(linerFailed) > 0)
            {
                reportFeatureWarning(context, id, "Could not cut the liner " ~ toString(linerFailed) ~
                        ". Check the reach covers the liner, or turn on Debug to see where the tool sits.");
            }
        }

        // Clean up construction sketches (wire / sheet / point bodies).
        const created = qCreatedBy(id, EntityType.BODY);
        opDeleteBodies(context, id + "cleanup", {
                    "entities" : qUnion([
                            qBodyType(created, BodyType.SHEET),
                            qBodyType(created, BodyType.WIRE),
                            qBodyType(created, BodyType.POINT)
                        ])
                });
    });

// =====================================================================
// Frame and surface helpers
// =====================================================================

// Point at (x, y, z) in a frame { o, x, y, z } (unitless, meters).
function framePoint(F is map, x is number, y is number, z is number) returns Vector
{
    return F.o + F.x * x + F.y * y + F.z * z;
}

// Closest point on the shell to p, looking from p lifted off the wall by
// `lift` along nP (the build side). Lifting first makes the closest surface
// this side's surface, not the far side of the wall.
function snapToWall(context is Context, shellFaces is Query, p is Vector, nP is Vector, lift is number) returns map
{
    const res = evDistance(context, {
                "side0" : shellFaces,
                "side1" : (p + nP * lift) * meter
            });
    const side = res.sides[0];
    const face = qNthElement(shellFaces, side.index);
    const tp = evFaceTangentPlane(context, {
                "face" : face,
                "parameter" : side.parameter
            });
    return { "point" : side.point / meter, "normal" : tp.normal, "face" : face };
}

// One pod's placement for a given centre distance `dist` from the window
// centre (across Y beside, along X above/below). Returns { ok, c (centre on the
// wall), nP (build-side normal), face, M (pod frame), nearY, nearX (closest
// footprint point to the window centre, straight across Y / along X) }, or
// { ok: false } if the pod runs off the surface ({ ok: false, upFail: true } if
// the slide direction can't be set).
//
// Pod frame: square to the wall (z = wall normal), so the channel is a clean
// rectangle in section, then spun about the wall normal so the slot runs
// parallel to the window's side edge: that edge's direction (Y cross the wall
// normal at the edge, P.edgeNormal) projected onto the pod's tangent plane.
// Without an edge normal (above/below pods), the same rule is used at the pod.
function placePod(context is Context, shellFaces is Query, F is map, s is number, dist is number, P is map) returns map
{
    var c = undefined;
    var nP = undefined;
    var face = undefined;
    if (P.aboveBelow)
    {
        const hits = wallHits(context, shellFaces, F, s * dist, P.yOff, P.reach);
        if (size(hits) <= P.hitIndex)
        {
            return { "ok" : false };
        }
        const w = snapToWall(context, shellFaces, framePoint(F, s * dist, P.yOff, hits[P.hitIndex].z), vector(0, 0, 0), 0);
        c = w.point;
        nP = w.normal * P.sgn;
        face = w.face;
    }
    else
    {
        const walk = walkToY(context, shellFaces, F, s, P.start, dist, P.sgn);
        if (walk == undefined)
        {
            return { "ok" : false };
        }
        c = walk.point;
        nP = walk.nP;
        face = walk.face;
    }

    var edgeDir = undefined;
    if (P.edgeNormal != undefined)
    {
        edgeDir = cross(F.y, P.edgeNormal);
    }
    if (edgeDir == undefined || norm(edgeDir) < 1e-9)
    {
        edgeDir = cross(F.y, nP);
    }
    if (dot(edgeDir, F.x) < 0)
    {
        edgeDir = -edgeDir; // point toward +X
    }
    var up = edgeDir - nP * dot(edgeDir, nP);
    if (norm(up) < 1e-9)
    {
        return { "ok" : false, "upFail" : true };
    }
    up = normalize(up);
    const across = normalize(cross(up, nP));
    const M = { "o" : c, "x" : across, "y" : up, "z" : nP };

    // Closest point of the pod to the window centre, checked at the wall and at
    // the pod top, so a pod that leans toward the window only just touches it.
    var nearY = inf;
    var nearX = inf;
    for (var a in [-P.podHalf, P.podHalf])
    {
        for (var u in [-P.slotL / 2, 0, P.slotL / 2])
        {
            for (var z in [0, P.depth])
            {
                const p = framePoint(M, a, u, z) - F.o;
                nearY = min(nearY, abs(dot(p, F.y)));
                nearX = min(nearX, abs(dot(p, F.x)));
            }
        }
    }
    return { "ok" : true, "c" : c, "nP" : nP, "face" : face, "M" : M, "nearY" : nearY, "nearX" : nearX };
}

// Walks along the shell surface from `start` (a point on it) toward side `s`
// (+1 = +Y, -1 = -Y) until the point is exactly `targetY` across from the
// connector origin, measured straight along the connector's Y axis. Each step
// heads along Y projected onto the surface there, and the last step is cut
// short so it lands on the target. Returns { point, nP (build-side normal),
// face }, or undefined if the walk stops making progress across Y (it ran off
// the surface, or the wall turned away so it can't get that far across).
function walkToY(context is Context, shellFaces is Query, F is map, s is number, start is Vector, targetY is number, sgn is number)
{
    const dir = F.y * s;
    var w = snapToWall(context, shellFaces, start, vector(0, 0, 0), 0);
    var p = w.point;
    var nP = w.normal * sgn;
    var y = dot(p - F.o, dir);
    const maxSteps = ceil(4 * targetY / WALK_STEP) + 100;
    for (var i = 0; i < maxSteps; i += 1)
    {
        if (y >= targetY - 1e-6) // within a micron counts as there
        {
            return { "point" : p, "nP" : nP, "face" : w.face };
        }
        var d = dir - nP * dot(dir, nP);
        if (norm(d) < 1e-9)
        {
            return undefined;
        }
        d = normalize(d);
        // Shorten the step when close, so we don't overshoot by much.
        const gain = dot(d, dir); // Y gained per unit step
        if (gain < 1e-3)
        {
            return undefined;
        }
        const h = min(WALK_STEP, max((targetY - y) / gain, 2e-6));
        w = snapToWall(context, shellFaces, p + d * h, nP, WALK_LIFT);
        const yNew = dot(w.point - F.o, dir);
        // Stuck at a rim or edge, or the wall turned away: no progress across Y.
        if (yNew <= y + 0.1 * h * gain)
        {
            return undefined;
        }
        p = w.point;
        nP = w.normal * sgn;
        y = yNew;
    }
    return undefined;
}

// Adds faces to a list of evaluated faces, skipping ones already in it.
function addFaces(context is Context, list is array, faces is array) returns array
{
    var out = list;
    for (var q in faces)
    {
        for (var f in evaluateQuery(context, q))
        {
            if (!isIn(f, out))
            {
                out = append(out, f);
            }
        }
    }
    return out;
}

// Ray nudges (meters, in the connector's X/Y) tried when a ray comes back with
// too few hits. A ray that lands exactly on an edge, a seam between faces or a
// tangent spot can slip through without reporting a hit; moving it a few
// microns sideways fixes that without changing anything measurable.
const RAY_NUDGES = [[0, 0], [2e-5, 0], [-2e-5, 0], [0, 2e-5], [0, -2e-5], [1.4e-5, 1.4e-5],
        [-1.4e-5, -1.4e-5], [1e-4, 0], [0, 1e-4], [-1e-4, 0], [0, -1e-4]];

// Shell surfaces crossed by a ray along the connector's +Z through (x, y),
// starting at z = -reach and stopping at z = +reach. Sorted near to far; each
// entry is { z (frame height, meters), face (Query) }.
// Retries with tiny sideways nudges until a ray reports both surfaces of the
// wall (entry and exit); otherwise returns the best result it got.
function wallHits(context is Context, faces is Query, F is map, x is number, y is number, reach is number) returns array
{
    var best = [];
    for (var n in RAY_NUDGES)
    {
        const hits = wallHitsOnce(context, faces, F, x + n[0], y + n[1], reach);
        if (size(hits) >= 2)
        {
            return hits;
        }
        if (size(hits) > size(best))
        {
            best = hits;
        }
    }
    return best;
}

// True if the infinite probe line along Z through (x, y) touches the shell
// within the reach. Used as a second opinion when every ray slips through.
function lineCrossesShell(context is Context, faces is Query, F is map, x is number, y is number, reach is number) returns boolean
{
    var ok = false;
    try silent
    {
        const dl = evDistance(context, { "side0" : faces, "side1" : line(framePoint(F, x, y, 0) * meter, F.z) });
        const cp = dl.sides[0].point / meter;
        ok = dl.distance / meter < 1e-6 && abs(dot(cp - F.o, F.z)) <= reach;
    }
    return ok;
}

function wallHitsOnce(context is Context, faces is Query, F is map, x is number, y is number, reach is number) returns array
{
    const hits = evRaycast(context, {
                "entities" : faces,
                "ray" : line(framePoint(F, x, y, -reach) * meter, F.z),
                "closest" : false
            });
    var raw = [];
    for (var h in hits)
    {
        const d = h.distance / meter;
        if (d >= 0 && d <= 2 * reach)
        {
            raw = append(raw, { "z" : d - reach, "face" : h.entity });
        }
    }
    raw = sort(raw, function(a, b)
        {
            return a.z - b.z;
        });
    // Drop duplicates from rays that land on an edge between two faces.
    var out = [];
    for (var h in raw)
    {
        if (size(out) == 0 || abs(h.z - out[size(out) - 1].z) > HIT_TOL)
        {
            out = append(out, h);
        }
    }
    return out;
}

function thickenWall(context is Context, opId is Id, wall is Query, thickness is number, sgn is number)
{
    opThicken(context, opId, {
                "entities" : wall,
                "thickness1" : (sgn > 0 ? thickness : 0) * meter,
                "thickness2" : (sgn > 0 ? 0 : thickness) * meter
            });
}

function mm(x is number) returns string
{
    return toString(roundToPrecision(x * 1000, 2)) ~ " mm";
}

// =====================================================================
// Tool bodies
// =====================================================================

// Box from x0..x1, y0..y1, z0..z1 in a frame { o, x, y, z } where y = z cross x.
// For a pod frame that is across / up / wall normal, so the side faces are the
// pod's shared "across" planes and the end faces are square to "up".
function boxTool(context is Context, toolId is Id, F is map, x0 is number, x1 is number,
    y0 is number, y1 is number, z0 is number, z1 is number) returns Query
{
    // Sketch plane: normal z, x-direction x, so sketch y = z cross x = frame y.
    const sk = newSketchOnPlane(context, toolId + "sk", {
                "sketchPlane" : plane(framePoint(F, 0, 0, z0) * meter, F.z, F.x)
            });
    skRectangle(sk, "r", {
                "firstCorner" : vector(x0, y0) * meter,
                "secondCorner" : vector(x1, y1) * meter
            });
    skSolve(sk);
    opExtrude(context, toolId + "ext", {
                "entities" : qSketchRegion(toolId + "sk"),
                "direction" : F.z,
                "endBound" : BoundingType.BLIND,
                "endDepth" : (z1 - z0) * meter
            });
    return qBodyType(qCreatedBy(toolId + "ext", EntityType.BODY), BodyType.SOLID);
}

// Centre of the wall's curve in the connector's YZ plane (where the socket axis
// crosses it). The wall is probed along Z just beside each side of the window;
// at each hit the wall's normal is taken, and since a round wall's normals all
// pass through its axis, the two normal lines cross at the axis.
// Returns { ok, yc, zc, r } or { ok: false, why }. With `show`, draws the probes
// (yellow, red if missed), the hits (green), the normals (green lines), the
// fitted circle (blue) and the axis (cyan).
function wallCurveCentre(context is Context, shellFaces is Query, F is map, winW is number, reach is number, show is boolean) returns map
{
    const look = max(reach, 0.05);
    var pts = [];
    var missed = [];
    for (var side in [-1, 1])
    {
        var found = false;
        for (var off in [0.004, 0.002, 0.001])
        {
            const y = side * (winW / 2 + off);
            const hits = wallHits(context, shellFaces, F, 0, y, look);
            if (show)
            {
                addDebugLine(context, framePoint(F, 0, y, -look) * meter, framePoint(F, 0, y, look) * meter,
                    size(hits) > 0 ? DebugColor.YELLOW : DebugColor.RED);
            }
            if (size(hits) == 0)
            {
                println("  aim probe at Y = " ~ mm(y) ~ ": no wall found within " ~ mm(look) ~ " along Z");
                missed = append(missed, mm(y));
                continue;
            }
            const P = framePoint(F, 0, y, hits[0].z);
            const n = snapToWall(context, shellFaces, P, vector(0, 0, 0), 0).normal;
            const ny = dot(n, F.y);
            const nz = dot(n, F.z);
            println("  aim probe at Y = " ~ mm(y) ~ ": wall at Z = " ~ mm(hits[0].z) ~ ", wall normal (Y, Z) = (" ~
                    roundToPrecision(ny, 3) ~ ", " ~ roundToPrecision(nz, 3) ~ ")");
            if (show)
            {
                addDebugPoint(context, P * meter, DebugColor.GREEN);
                addDebugLine(context, P * meter, (P + n * 0.06) * meter, DebugColor.GREEN);
                addDebugLine(context, P * meter, (P - n * 0.06) * meter, DebugColor.GREEN);
            }
            pts = append(pts, { "y" : y, "z" : hits[0].z, "ny" : ny, "nz" : nz });
            found = true;
            break;
        }
        if (!found)
        {
            return { "ok" : false, "why" : "no wall found just beside the " ~ (side < 0 ? "-Y" : "+Y") ~ " side of the window (tried Y = " ~
                    toString(missed) ~ "). Check the reach, or that there's wall right beside the window." };
        }
    }
    // Where the two normal lines cross: p1 + t1 n1 = p2 + t2 n2 (in Y, Z).
    const a = pts[0];
    const b = pts[1];
    const det = -a.ny * b.nz + b.ny * a.nz;
    if (abs(det) < 1e-6)
    {
        return { "ok" : false, "why" : "the wall's normals on the two sides of the window are parallel (flat wall), so there's no axis to aim at." };
    }
    const t1 = (b.ny * (b.z - a.z) - (b.y - a.y) * b.nz) / det;
    const yc = a.y + t1 * a.ny;
    const zc = a.z + t1 * a.nz;
    const r = sqrt((a.y - yc) * (a.y - yc) + (a.z - zc) * (a.z - zc));
    if (show)
    {
        for (var k = 0; k < 72; k += 1)
        {
            const t0 = k * 5 * degree;
            const t2 = (k + 1) * 5 * degree;
            addDebugLine(context, framePoint(F, 0, yc + r * cos(t0), zc + r * sin(t0)) * meter,
                framePoint(F, 0, yc + r * cos(t2), zc + r * sin(t2)) * meter, DebugColor.BLUE);
        }
        addDebugLine(context, framePoint(F, -0.05, yc, zc) * meter, framePoint(F, 0.05, yc, zc) * meter, DebugColor.CYAN);
    }
    if (zc < 0.01 || zc > 0.3)
    {
        return { "ok" : false, "why" : "the wall's normals cross " ~ mm(zc) ~ " along Z (radius " ~ mm(r) ~
                "), which doesn't look like the socket axis (expected about 10 to 300 mm in, toward the forearm)." };
    }
    return { "ok" : true, "yc" : yc, "zc" : zc, "r" : r };
}

// The window outline in the connector's XY plane, as points going round
// (rounded corners as short straight segments, chamfers exact).
function windowOutline(len is number, wid is number, r is number, cx is number, cy is number, chamfer is boolean) returns array
{
    const hx = len / 2;
    const hy = wid / 2;
    if (chamfer)
    {
        return [[-hx + cx, -hy], [hx - cx, -hy], [hx, -hy + cy], [hx, hy - cy],
                [hx - cx, hy], [-hx + cx, hy], [-hx, hy - cy], [-hx, -hy + cy]];
    }
    if (r < 1e-9)
    {
        return [[-hx, -hy], [hx, -hy], [hx, hy], [-hx, hy]];
    }
    var pts = [];
    // corner centres, going round: (+,-) (+,+) (-,+) (-,-), each sweeping 90 degrees
    const centres = [[hx - r, -hy + r, -90], [hx - r, hy - r, 0], [-hx + r, hy - r, 90], [-hx + r, -hy + r, 180]];
    for (var c in centres)
    {
        for (var k = 0; k <= 8; k += 1)
        {
            const a = (c[2] + 90 * k / 8) * degree;
            pts = append(pts, [c[0] + r * cos(a), c[1] + r * sin(a)]);
        }
    }
    return pts;
}

// Window tool whose side walls aim at the socket axis (a line along X at
// (axisY, axisDepth) in the connector's YZ plane). The outline is drawn on the
// connector's flat XY plane and each point is projected straight along Z onto
// the real outer wall, so seen face-on the window is exactly the entered size. From there each edge runs along the line from the axis through that wall
// point, so the cut meets the wall square. The tool goes from z0 to z1.
function radialWindowTool(context is Context, shellFaces is Query, toolId is Id, F is map, outline is array, z0 is number,
    z1 is number, axisDepth is number, axisY is number, r is number, show is boolean) returns Query
{
    // Where each outline point, projected straight along Z, lands on the real
    // outer wall (the fitted circle if the ray finds no wall there, e.g. over a seam).
    var wallZ = [];
    for (var p in outline)
    {
        const hits = wallHits(context, shellFaces, F, p[0], p[1], max(abs(z0), abs(z1)));
        if (size(hits) > 0)
        {
            wallZ = append(wallZ, hits[0].z);
        }
        else
        {
            const dy = p[1] - axisY;
            wallZ = append(wallZ, axisDepth - sqrt(max(r * r - dy * dy, 1e-12)));
        }
    }
    var lines = [];
    for (var i = 0; i < size(outline); i += 1)
    {
        const p = outline[i];
        const dy = p[1] - axisY;
        const k0 = (axisDepth - z0) / (axisDepth - wallZ[i]);
        const k1 = (axisDepth - z1) / (axisDepth - wallZ[i]);
        lines = append(lines, [[p[0], axisY + dy * k0], [p[0], axisY + dy * k1]]);
        if (show)
        {
            addDebugLine(context, framePoint(F, p[0], axisY + dy * k0, z0) * meter,
                framePoint(F, p[0], axisY + dy * k1, z1) * meter, DebugColor.MAGENTA);
            addDebugPoint(context, framePoint(F, p[0], p[1], wallZ[i]) * meter, DebugColor.MAGENTA);
        }
    }
    var regions = [];
    for (var k = 0; k < 2; k += 1)
    {
        const z = k == 0 ? z0 : z1;
        const skId = toolId + ("sk" ~ k);
        const sk = newSketchOnPlane(context, skId, {
                    "sketchPlane" : plane(framePoint(F, 0, 0, z) * meter, F.z, F.x)
                });
        const n = size(lines);
        for (var i = 0; i < n; i += 1)
        {
            const p = lines[i][k];
            const q = lines[i == n - 1 ? 0 : i + 1][k];
            skLineSegment(sk, "e" ~ i, {
                        "start" : vector(p[0], p[1]) * meter,
                        "end" : vector(q[0], q[1]) * meter
                    });
        }
        skSolve(sk);
        regions = append(regions, qSketchRegion(skId));
    }
    opLoft(context, toolId + "loft", { "profileSubqueries" : regions });
    return qBodyType(qCreatedBy(toolId + "loft", EntityType.BODY), BodyType.SOLID);
}

// Chamfered rectangle (octagon) centred on the connector origin, extruded along
// Z from z0 to z1. Each corner is cut back cx along X and cy along Y.
function chamferRectTool(context is Context, toolId is Id, F is map, len is number, wid is number,
    cx is number, cy is number, z0 is number, z1 is number) returns Query
{
    const sk = newSketchOnPlane(context, toolId + "sk", {
                "sketchPlane" : plane(framePoint(F, 0, 0, z0) * meter, F.z, F.x)
            });
    const hx = len / 2;
    const hy = wid / 2;
    const pts = [
            vector(-hx + cx, -hy), vector(hx - cx, -hy),
            vector(hx, -hy + cy), vector(hx, hy - cy),
            vector(hx - cx, hy), vector(-hx + cx, hy),
            vector(-hx, hy - cy), vector(-hx, -hy + cy)
        ];
    for (var i = 0; i < 8; i += 1)
    {
        skLineSegment(sk, "e" ~ i, {
                    "start" : pts[i] * meter,
                    "end" : pts[i == 7 ? 0 : i + 1] * meter
                });
    }
    skSolve(sk);
    opExtrude(context, toolId + "ext", {
                "entities" : qSketchRegion(toolId + "sk"),
                "direction" : F.z,
                "endBound" : BoundingType.BLIND,
                "endDepth" : (z1 - z0) * meter
            });
    return qBodyType(qCreatedBy(toolId + "ext", EntityType.BODY), BodyType.SOLID);
}

// Rounded rectangle centred on the connector origin, extruded along Z from z0 to z1.
function roundedRectTool(context is Context, toolId is Id, F is map, len is number, wid is number,
    r is number, z0 is number, z1 is number) returns Query
{
    const sk = newSketchOnPlane(context, toolId + "sk", {
                "sketchPlane" : plane(framePoint(F, 0, 0, z0) * meter, F.z, F.x)
            });
    const hx = len / 2;
    const hy = wid / 2;
    if (r < 1e-9)
    {
        skRectangle(sk, "r", {
                    "firstCorner" : vector(-hx, -hy) * meter,
                    "secondCorner" : vector(hx, hy) * meter
                });
    }
    else
    {
        const q = r * sqrt(0.5); // arc midpoint offset from the corner arc centre
        skLineSegment(sk, "bottom", { "start" : vector(-hx + r, -hy) * meter, "end" : vector(hx - r, -hy) * meter });
        skArc(sk, "cBR", { "start" : vector(hx - r, -hy) * meter, "mid" : vector(hx - r + q, -hy + r - q) * meter, "end" : vector(hx, -hy + r) * meter });
        skLineSegment(sk, "right", { "start" : vector(hx, -hy + r) * meter, "end" : vector(hx, hy - r) * meter });
        skArc(sk, "cTR", { "start" : vector(hx, hy - r) * meter, "mid" : vector(hx - r + q, hy - r + q) * meter, "end" : vector(hx - r, hy) * meter });
        skLineSegment(sk, "top", { "start" : vector(hx - r, hy) * meter, "end" : vector(-hx + r, hy) * meter });
        skArc(sk, "cTL", { "start" : vector(-hx + r, hy) * meter, "mid" : vector(-hx + r - q, hy - r + q) * meter, "end" : vector(-hx, hy - r) * meter });
        skLineSegment(sk, "left", { "start" : vector(-hx, hy - r) * meter, "end" : vector(-hx, -hy + r) * meter });
        skArc(sk, "cBL", { "start" : vector(-hx, -hy + r) * meter, "mid" : vector(-hx + r - q, -hy + r - q) * meter, "end" : vector(-hx + r, -hy) * meter });
    }
    skSolve(sk);
    opExtrude(context, toolId + "ext", {
                "entities" : qSketchRegion(toolId + "sk"),
                "direction" : F.z,
                "endBound" : BoundingType.BLIND,
                "endDepth" : (z1 - z0) * meter
            });
    return qBodyType(qCreatedBy(toolId + "ext", EntityType.BODY), BodyType.SOLID);
}

// =====================================================================
// Fillet helpers
// =====================================================================

// The pods' top faces sit exactly one pod depth (backing + lip) off the wall.
// Their edges are the ones to round.
function findTopEdges(context is Context, podFaces is Query, wall is Query, depth is number) returns Query
{
    var top = [];
    for (var f in evaluateQuery(context, podFaces))
    {
        const d = evDistance(context, { "side0" : f, "side1" : wall }).distance / meter;
        if (abs(d - depth) < 5e-5)
        {
            top = append(top, f);
        }
    }
    if (size(top) == 0)
    {
        return qNothing();
    }
    return boundaryEdges(context, qUnion(top));
}

// Edges of a face set that border at least one face outside the set
// (skips seams between two faces of the same set, which can't be filleted).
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

// =====================================================================
// Input printout (for sharing settings)
// =====================================================================

// Prints every input this feature instance received, one per line, in the
// FeatureScript console. Onshape only hands a feature the evaluated value, not
// the expression typed in, so each value is matched against the variable
// table: "mountWidth = #emgWidth (15 mm)". If several variables share the
// value, all are listed; if none match, the value was typed in directly.
// Delete the printInputs(...) call at the top of the feature body to silence it.
function printInputs(context is Context, id is Id, label is string, definition is map)
{
    const vars = getAllVariables(context);
    println("===== " ~ label ~ " " ~ toString(id) ~ " =====");
    for (var key, value in definition)
    {
        println("  " ~ key ~ " = " ~ describeInput(context, vars, value));
    }
}

// Names of the variables whose value equals this input.
function variableMatches(vars is map, value) returns array
{
    var out = [];
    if (!(value is ValueWithUnits) && !(value is number))
    {
        return out;
    }
    for (var name, v in vars)
    {
        if ((v is ValueWithUnits) != (value is ValueWithUnits) || (v is number) != (value is number))
        {
            continue;
        }
        var same = false;
        try silent
        {
            same = tolerantEquals(v, value);
        }
        if (same)
        {
            out = append(out, "#" ~ name);
        }
    }
    return out;
}

function describeInput(context is Context, vars is map, value) returns string
{
    if (value is Query)
    {
        return size(evaluateQuery(context, value)) ~ " selected";
    }
    if (value is ValueWithUnits || value is number)
    {
        var s = toString(value);
        try silent
        {
            s = toString(roundToPrecision(value / millimeter, 3)) ~ " mm";
        }
        const names = variableMatches(vars, value);
        if (size(names) == 0)
        {
            return s;
        }
        var list = "";
        for (var n in names)
        {
            list = list == "" ? n : list ~ " or " ~ n;
        }
        return list ~ " (" ~ s ~ ")";
    }
    if (value is map)
    {
        var s = "{";
        for (var k, v in value)
        {
            s = s ~ (s == "{" ? "" : ", ") ~ k ~ ": " ~ describeInput(context, vars, v);
        }
        return s ~ "}";
    }
    if (value is array)
    {
        var s = "[";
        for (var i = 0; i < size(value); i += 1)
        {
            s = s ~ (i == 0 ? "" : "; ") ~ describeInput(context, vars, value[i]);
        }
        return s ~ "]";
    }
    return toString(value);
}