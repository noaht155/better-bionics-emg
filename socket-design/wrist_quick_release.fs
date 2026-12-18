FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Wrist Quick Release Generation
//
// Builds the quick-release wrist from one set of shared inputs. Each output
// has its own toggle so you can generate and troubleshoot them one at a time:
//
// 1. Plunger cup (socket side)                        -> part "Plunger cup"
//    - Round outside, regular polygon pocket inside, solid floor.
//    - One radial blind index plunger hole per inner flat (inside -> outward),
//      with optional countersink and push-out pin hole.
//    - Optional hole pattern through the floor matching the mount's centre
//      hole and screw holes.
//    - Bayonet band add-on (same part, built on top of the plunger section):
//      polygon pocket carried straight up, L-slots for the collar lugs, and outward lock plunger holes
//      between the slots (same plunger and hole settings as the index holes).
//
// 2. Locking collar                                    -> part "Locking collar"
//    - Lip around the hand side mount's raised centre, top flush with it.
//    - Skirt with inward lugs, modelled in the LOCKED position.
//    - Conical dimple per lock plunger, and a 45 deg entry chamfer on the
//      skirt's bottom inside edge so it rides over the balls.
//
// 3. Hand side mount                                   -> part "Hand side mount"
//    - Hollow boss (thin fluted tube) with a shallow scalloped detent flute per
//      index plunger running its full length. Screws go in from inside, so the
//      screw and centre holes only go through the top plate.
//    - Flange that sits on the cup top, raised centre with the hand screw
//      holes, and a centre through hole.
//
// "Shared cup dimensions" are always shown because every part is sized from
// them. Everything else only appears when the part that needs it is on.
// Everything is built with Z as the cup axis, then moved onto the mate
// connector if one is picked. An inner flat faces +X.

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

// Bayonet band
const LUG_COUNT_BOUNDS = { (unitless) : [2, 4, 12] } as IntegerBoundSpec;
const LOCK_COUNT_BOUNDS = { (unitless) : [1, 2, 12] } as IntegerBoundSpec;
const START_ANGLE_BOUNDS = { (degree) : [-360, 0, 360] } as AngleBoundSpec;
const TWIST_BOUNDS = { (degree) : [5, 30, 120] } as AngleBoundSpec;
const LUG_SIZE_BOUNDS = { (meter) : [5e-4, 0.004, 0.05], (centimeter) : 0.4, (millimeter) : 4, (inch) : 0.16 } as LengthBoundSpec;
const SLOT_CLR_BOUNDS = { (meter) : [0, 0.00025, 0.005], (centimeter) : 0.025, (millimeter) : 0.25, (inch) : 0.01 } as LengthBoundSpec;
const ROOF_BOUNDS = { (meter) : [5e-4, 0.0025, 0.05], (centimeter) : 0.25, (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;
const SLOT_FLOOR_BOUNDS = { (meter) : [0, 0.001, 0.05], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const BALL_PROT_BOUNDS = { (meter) : [1e-4, 0.0012, 0.01], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.047 } as LengthBoundSpec;
const BALL_DIA_BOUNDS = { (meter) : [2e-4, 0.0025, 0.02], (centimeter) : 0.25, (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;

// Shared small gaps
const GAP_01_BOUNDS = { (meter) : [0, 0.0001, 0.005], (centimeter) : 0.01, (millimeter) : 0.1, (inch) : 0.004 } as LengthBoundSpec;
const GAP_02_BOUNDS = { (meter) : [0, 0.0002, 0.005], (centimeter) : 0.02, (millimeter) : 0.2, (inch) : 0.008 } as LengthBoundSpec;
const GAP_03_BOUNDS = { (meter) : [0, 0.0003, 0.005], (centimeter) : 0.03, (millimeter) : 0.3, (inch) : 0.012 } as LengthBoundSpec;

// Collar
const COLLAR_WALL_BOUNDS = { (meter) : [5e-4, 0.0025, 0.02], (centimeter) : 0.25, (millimeter) : 2.5, (inch) : 0.1 } as LengthBoundSpec;
const CHAMFER_BOUNDS = { (meter) : [0, 0.0008, 0.005], (centimeter) : 0.08, (millimeter) : 0.8, (inch) : 0.03 } as LengthBoundSpec;
const DIMPLE_ANGLE_BOUNDS = { (degree) : [30, 90, 160] } as AngleBoundSpec;

// Hand side mount
const FLANGE_CLR_BOUNDS = { (meter) : [0, 0.0005, 0.01], (centimeter) : 0.05, (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const FLANGE_T_BOUNDS = { (meter) : [5e-4, 0.0035, 0.05], (centimeter) : 0.35, (millimeter) : 3.5, (inch) : 0.14 } as LengthBoundSpec;
const RAISED_H_BOUNDS = { (meter) : [5e-4, 0.004, 0.05], (centimeter) : 0.4, (millimeter) : 4, (inch) : 0.16 } as LengthBoundSpec;
const SCREW_DIA_BOUNDS = { (meter) : [5e-4, 0.0033, 0.02], (centimeter) : 0.33, (millimeter) : 3.3, (inch) : 0.13 } as LengthBoundSpec;
const PCD_BOUNDS = { (meter) : [0.001, 0.0205, 0.5], (centimeter) : 2.05, (millimeter) : 20.5, (inch) : 0.8 } as LengthBoundSpec;
const SCREW_COUNT_BOUNDS = { (unitless) : [1, 4, 12] } as IntegerBoundSpec;
const SCREW_ANGLE_BOUNDS = { (degree) : [-360, 0, 360] } as AngleBoundSpec;
const MARGIN_1_BOUNDS = { (meter) : [0, 0.001, 0.02], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const CENTRE_HOLE_BOUNDS = { (meter) : [0, 0.012, 0.5], (centimeter) : 1.2, (millimeter) : 12, (inch) : 0.47 } as LengthBoundSpec;
const LUBE_BOUNDS = { (meter) : [0, 0.0001, 0.002], (centimeter) : 0.01, (millimeter) : 0.1, (inch) : 0.004 } as LengthBoundSpec;
const BOSS_WALL_BOUNDS = { (meter) : [5e-4, 0.0013, 0.05], (centimeter) : 0.13, (millimeter) : 1.3, (inch) : 0.05 } as LengthBoundSpec;
const HEAD_DIA_BOUNDS = { (meter) : [0, 0.0055, 0.05], (centimeter) : 0.55, (millimeter) : 5.5, (inch) : 0.22 } as LengthBoundSpec;
const RAISED_D_BOUNDS = { (meter) : [0, 0, 0.5], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const EDGE_CH_BOUNDS = { (meter) : [0, 0.0005, 0.005], (centimeter) : 0.05, (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const WIN_DEPTH_BOUNDS = { (meter) : [1e-5, 0.0004, 0.01], (centimeter) : 0.04, (millimeter) : 0.4, (inch) : 0.016 } as LengthBoundSpec;
const WIN_R_BOUNDS = { (meter) : [1e-4, 0.003, 0.05], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;

// Cutting tools run this far past the faces they cut (meters).
const TOOL_MARGIN = 0.001;


// Extra room the angle allocator reserves around every slot and lock hole (meters).
const ALLOC_MARGIN = 0.5e-3;

annotation { "Feature Type Name" : "Wrist Quick Release Generation" }
export const wristQuickReleaseGeneration = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Placement (optional mate connector)", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.location is Query;

        // ---------- Shared: every part is sized from these ----------
        annotation { "Group Name" : "Shared cup dimensions", "Collapsed By Default" : false }
        {
            annotation { "Name" : "Outer diameter (round)" }
            isLength(definition.od, OD_BOUNDS);

            annotation { "Name" : "Number of inner sides" }
            isInteger(definition.sides, SIDES_BOUNDS);

            annotation { "Name" : "Inner polygon size" }
            isLength(definition.innerSize, INNER_SIZE_BOUNDS);

            annotation { "Name" : "Inner size measured to corners (off = across flats)", "Default" : false }
            definition.innerToCorners is boolean;

            annotation { "Name" : "Plunger section height (bayonet band adds on top)" }
            isLength(definition.height, HEIGHT_BOUNDS);

            annotation { "Name" : "Floor thickness" }
            isLength(definition.floorThickness, FLOOR_BOUNDS);

            annotation { "Name" : "Plunger hole diameter" }
            isLength(definition.holeDiameter, HOLE_DIA_BOUNDS);

            annotation { "Name" : "Plunger hole depth" }
            isLength(definition.holeDepth, HOLE_DEPTH_BOUNDS);

            annotation { "Name" : "Index plunger centre below top of plunger section" }
            isLength(definition.holeFromTop, HOLE_TOP_BOUNDS);

            annotation { "Name" : "Plunger ball diameter (ignored if a ball face is picked)" }
            isLength(definition.ballDiameter, BALL_DIA_BOUNDS);

            annotation { "Name" : "Ball protrusion past plunger body (ignored if a ball face is picked)" }
            isLength(definition.ballProtrusion, BALL_PROT_BOUNDS);
        }

        // ---------- Plunger cup ----------
        annotation { "Name" : "Generate plunger cup", "Default" : true }
        definition.genCup is boolean;
        annotation { "Group Name" : "Plunger cup", "Collapsed By Default" : false, "Driving Parameter" : "genCup" }
        {
            if (definition.genCup)
            {
                annotation { "Name" : "Cut index plunger holes", "Default" : true }
                definition.cutHoles is boolean;

                annotation { "Name" : "Show ball plungers in the cup (fit check)", "Default" : false }
                definition.showPlungers is boolean;

                if (definition.showPlungers)
                {
                    annotation { "Name" : "Plunger part (your derived plunger)", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
                    definition.plungerPart is Query;

                    annotation { "Name" : "Plunger mate connector (centre of the body's bottom face, Z toward the ball)",
                                 "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
                    definition.plungerMate is Query;

                    annotation { "Name" : "Plunger ball face (optional: sizes the lock dimples from the real ball)",
                                 "Filter" : EntityType.FACE && GeometryType.SPHERE, "MaxNumberOfPicks" : 1 }
                    definition.plungerBall is Query;
                }

                annotation { "Name" : "Countersink hole entry", "Default" : false }
                definition.addCountersink is boolean;

                if (definition.addCountersink)
                {
                    annotation { "Name" : "Countersink diameter (on entry face)" }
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

                annotation { "Name" : "Inner corner fillet radius (0 = none)" }
                isLength(definition.innerFillet, INNER_FILLET_BOUNDS);

                annotation { "Name" : "Top inside edge chamfer, mount entry (0 = none)" }
                isLength(definition.topInnerChamfer, EDGE_CH_BOUNDS);

                annotation { "Name" : "Top outside edge chamfer, collar entry (0 = none)" }
                isLength(definition.topOuterChamfer, EDGE_CH_BOUNDS);
            }
        }

        // ---------- Bayonet band (add-on to the cup; also sizes the collar) ----------
        annotation { "Name" : "Bayonet band", "Default" : true }
        definition.addLock is boolean;
        annotation { "Group Name" : "Bayonet band", "Collapsed By Default" : false, "Driving Parameter" : "addLock" }
        {
            if (definition.addLock)
            {
                annotation { "Name" : "Number of lugs / L-slots" }
                isInteger(definition.lugCount, LUG_COUNT_BOUNDS);

                annotation { "Name" : "First slot angle (from +X)" }
                isAngle(definition.slotStartAngle, START_ANGLE_BOUNDS);

                annotation { "Name" : "Twist to lock (counterclockwise from top)" }
                isAngle(definition.twistAngle, TWIST_BOUNDS);

                annotation { "Name" : "Lug width" }
                isLength(definition.lugWidth, LUG_SIZE_BOUNDS);

                annotation { "Name" : "Lug height" }
                isLength(definition.lugHeight, LUG_SIZE_BOUNDS);

                annotation { "Name" : "Lug protrusion (inward)" }
                isLength(definition.lugProtrusion, LUG_SIZE_BOUNDS);

                annotation { "Name" : "Slot clearance (per side)" }
                isLength(definition.slotClearance, SLOT_CLR_BOUNDS);

                annotation { "Name" : "Lug-to-roof gap when locked" }
                isLength(definition.lugRoofGap, GAP_01_BOUNDS);

                annotation { "Name" : "Lug top root fillet (0 = none; slot roof gets matching relief)" }
                isLength(definition.lugFillet, MARGIN_1_BOUNDS);

                annotation { "Name" : "Wall above slot (roof)" }
                isLength(definition.slotRoof, ROOF_BOUNDS);

                annotation { "Name" : "Wall below slot" }
                isLength(definition.slotFloor, SLOT_FLOOR_BOUNDS);

                annotation { "Name" : "Number of lock plungers (outward)" }
                isInteger(definition.lockCount, LOCK_COUNT_BOUNDS);
            }
        }

        // ---------- Locking collar ----------
        annotation { "Name" : "Generate locking collar", "Default" : true }
        definition.addCollar is boolean;
        annotation { "Group Name" : "Locking collar", "Collapsed By Default" : false, "Driving Parameter" : "addCollar" }
        {
            if (definition.addCollar)
            {
                annotation { "Name" : "Collar skirt wall" }
                isLength(definition.collarWall, COLLAR_WALL_BOUNDS);

                annotation { "Name" : "Collar radial clearance (to cup OD)" }
                isLength(definition.collarRadialClr, GAP_02_BOUNDS);

                annotation { "Name" : "Lip axial clearance (above flange)" }
                isLength(definition.collarAxialClr, GAP_02_BOUNDS);

                annotation { "Name" : "Lip clearance (to raised centre)" }
                isLength(definition.lipClr, GAP_03_BOUNDS);

                annotation { "Name" : "Skirt entry chamfer (45 deg)" }
                isLength(definition.collarChamfer, CHAMFER_BOUNDS);

                annotation { "Name" : "Lock dimple included angle" }
                isAngle(definition.dimpleAngle, DIMPLE_ANGLE_BOUNDS);

                annotation { "Name" : "Lock ball preload when locked (ball stays pushed in by)" }
                isLength(definition.dimplePreload, GAP_02_BOUNDS);
            }
        }

        // ---------- Hand side mount ----------
        annotation { "Name" : "Generate hand side mount", "Default" : true }
        definition.addMount is boolean;
        annotation { "Group Name" : "Hand side mount", "Collapsed By Default" : false, "Driving Parameter" : "addMount" }
        {
            if (definition.addMount)
            {
                annotation { "Name" : "Boss radial clearance (to cup pocket flats)" }
                isLength(definition.bossClr, GAP_02_BOUNDS);

                annotation { "Name" : "Boss clearance above cup floor" }
                isLength(definition.bossBottomClr, GAP_03_BOUNDS);

                annotation { "Name" : "Boss wall thickness (hollow; screws go in from inside)" }
                isLength(definition.bossWall, BOSS_WALL_BOUNDS);

                annotation { "Name" : "Screw head diameter (must fit inside the boss)" }
                isLength(definition.screwHeadDiameter, HEAD_DIA_BOUNDS);

                annotation { "Name" : "Boss bottom lead-in chamfer, outside edge (0 = none)" }
                isLength(definition.bossLeadIn, CHAMFER_BOUNDS);

                annotation { "Name" : "Detent flute depth" }
                isLength(definition.windowDepth, WIN_DEPTH_BOUNDS);

                annotation { "Name" : "Detent flute scallop radius" }
                isLength(definition.windowRadius, WIN_R_BOUNDS);
            }
        }

        // ---------- Hand side mount interface: only when the collar or hand side mount is on ----------
        if (definition.addCollar || definition.addMount)
        {
            annotation { "Group Name" : "Hand side mount top plate (shared with collar)", "Collapsed By Default" : false }
            {
                annotation { "Name" : "Flange edge clearance (to collar lugs, or cup OD without band)" }
                isLength(definition.flangeClr, FLANGE_CLR_BOUNDS);

                annotation { "Name" : "Flange (top plate) thickness" }
                isLength(definition.flangeThickness, FLANGE_T_BOUNDS);

                annotation { "Name" : "Raised top height (= collar lip, flush)" }
                isLength(definition.raisedHeight, RAISED_H_BOUNDS);

                annotation { "Name" : "Raised top diameter (0 = auto from screw circle)" }
                isLength(definition.raisedDiameter, RAISED_D_BOUNDS);

                annotation { "Name" : "Auto raised top margin past screw holes" }
                isLength(definition.raisedMargin, MARGIN_1_BOUNDS);

                annotation { "Name" : "Allow for low-friction film on bearing faces", "Default" : false }
                definition.addLube is boolean;

                if (definition.addLube)
                {
                    annotation { "Name" : "Film thickness (per face)" }
                    isLength(definition.lubeThickness, LUBE_BOUNDS);
                }
            }
        }

        // ---------- Final toggle: matching hole pattern through the cup floor ----------
        if (definition.genCup)
        {
            annotation { "Name" : "Cut matching hole pattern in cup floor", "Default" : true }
            definition.floorHoles is boolean;
        }

        // ---------- Hole pattern: hand screws + centre hole. Shared by the mount,
        // the collar (raised centre size) and the cup floor. ----------
        if (definition.addCollar || definition.addMount || (definition.genCup && definition.floorHoles))
        {
            annotation { "Group Name" : "Hole pattern (mount screws, matched in cup floor)", "Collapsed By Default" : false }
            {
                annotation { "Name" : "Screw hole diameter" }
                isLength(definition.screwDiameter, SCREW_DIA_BOUNDS);

                annotation { "Name" : "Screw hole circle diameter" }
                isLength(definition.screwPCD, PCD_BOUNDS);

                annotation { "Name" : "Number of screw holes" }
                isInteger(definition.screwCount, SCREW_COUNT_BOUNDS);

                annotation { "Name" : "First screw hole angle (from +X)" }
                isAngle(definition.screwAngle, SCREW_ANGLE_BOUNDS);

                annotation { "Name" : "Centre hole diameter (0 = none)" }
                isLength(definition.centreHole, CENTRE_HOLE_BOUNDS);
            }
        }
    }
    {
        // ---------- Toggles ----------
        const genCup = definition.genCup;
        const addLock = definition.addLock;
        const addCollar = definition.addCollar;
        const addMount = definition.addMount;

        if (!genCup && !addCollar && !addMount)
        {
            throw regenError("Nothing to generate. Turn on the plunger cup, the collar or the hand side mount.", ["genCup"]);
        }
        if (addCollar && !addLock)
        {
            throw regenError("The collar is sized from the bayonet band settings. Turn on \"Bayonet band\".", ["addCollar", "addLock"]);
        }
        // The band only gets cut when the cup itself is generated.
        const bandOnCup = genCup && addLock;
        const cutHoles = genCup && definition.cutHoles;
        const floorHoles = genCup && definition.floorHoles;

        // ---------- Shared setup (all internal math unitless, meters) ----------
        const n = definition.sides;
        const halfAng = PI / n;

        // Build in a fixed frame with Z as the cup axis; move onto the mate
        // connector at the very end.
        const cs = coordSystem(vector(0, 0, 0) * meter, vector(1, 0, 0), vector(0, 0, 1));
        const yAxis = cross(cs.zAxis, cs.xAxis);
        var placement = undefined;
        if (size(evaluateQuery(context, definition.location)) > 0)
        {
            placement = evMateConnector(context, { "mateConnector" : definition.location });
        }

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

        const H0 = definition.height / meter;
        const floorT = definition.floorThickness / meter;
        if (floorT >= H0)
        {
            throw regenError("Floor thickness must be less than the plunger section height.", ["floorThickness"]);
        }

        const flatIn = 2 * cornerRIn * sin(halfAng * radian);
        const holeR = definition.holeDiameter / meter / 2;
        const holeDepth = definition.holeDepth / meter;
        const zHole = H0 - definition.holeFromTop / meter;
        if (zHole - holeR < floorT || zHole + holeR > H0)
        {
            throw regenError("The index plungers don't fit between the floor and the top of the plunger section.", ["holeFromTop"]);
        }
        var ballR = definition.ballDiameter / meter / 2;
        var ballProt = definition.ballProtrusion / meter;

        // If the real ball face is picked, measure it instead: radius from the sphere,
        // and the tip's distance from the mate connector (body bottom) along its Z.
        // The body is assumed to be one hole depth long, so it ends flush with the
        // hole entry and the protrusion is what's left of the tip distance.
        if (genCup && definition.showPlungers && size(evaluateQuery(context, definition.plungerBall)) > 0)
        {
            if (size(evaluateQuery(context, definition.plungerMate)) == 0)
            {
                throw regenError("Pick the plunger mate connector too, so the ball can be measured from the body bottom.", ["plungerMate"]);
            }
            const sphere = evSurfaceDefinition(context, { "face" : definition.plungerBall });
            const mc = evMateConnector(context, { "mateConnector" : definition.plungerMate });
            ballR = sphere.radius / meter;
            const centreDist = dot(sphere.coordSystem.origin - mc.origin, mc.zAxis) / meter;
            ballProt = centreDist + ballR - holeDepth;
            if (ballProt <= 0)
            {
                throw regenError("The picked ball doesn't reach past the hole entry. Check the plunger hole depth matches the plunger body length.",
                    ["plungerBall", "holeDepth"]);
            }
            reportFeatureInfo(context, id, "Measured plunger ball: " ~ roundToPrecision(2 * ballR * 1000, 3) ~ " mm diameter, sticks out " ~
                    roundToPrecision(ballProt * 1000, 3) ~ " mm past the hole entry.");
        }
        if (ballR >= holeR)
        {
            throw regenError("The ball diameter must be smaller than the plunger hole diameter.", ["ballDiameter"]);
        }
        if (2 * holeR >= flatIn)
        {
            throw regenError("The plunger hole diameter is wider than the inner flats.", ["holeDiameter"]);
        }


        // ---------- Cup-only setup ----------
        var filletR = 0;
        var csR = 0;
        var csDepth = 0;
        var csTanHalf = 0;
        var pinR = 0;
        var innerCh = 0;
        var outerCh = 0;
        if (genCup)
        {
            innerCh = definition.topInnerChamfer / meter;
            outerCh = definition.topOuterChamfer / meter;
            filletR = definition.innerFillet / meter;
            const usableFlat = flatIn - 2 * filletR * tan(halfAng * radian);

            if (definition.addCountersink)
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
                if (cutHoles && 2 * csR > usableFlat)
                {
                    throw regenError("The countersink is wider than the flat (after corner fillets).", ["csDiameter"]);
                }
                if (cutHoles && (zHole - csR < floorT || zHole + csR > H0))
                {
                    throw regenError("The countersink doesn't fit between the floor and the top of the plunger section.",
                        ["csDiameter", "holeFromTop"]);
                }
            }

            if (definition.addPinHoles)
            {
                pinR = definition.pinDiameter / meter / 2;
                if (pinR >= holeR)
                {
                    throw regenError("The pin hole must be smaller than the plunger hole.", ["pinDiameter"]);
                }
            }
        }

        // ---------- Bayonet band setup (cup add-on and collar) ----------
        var bandH = 0;
        var lugCount = 0;
        var twistDeg = 0;
        var lugW = 0;
        var lugH = 0;
        var lugP = 0;
        var slotW = 0;
        var legH = 0;
        var slotDepth = 0;
        var zLegBot = 0;
        var zLegTop = 0;
        var zLock = 0;
        var lockCount = 0;
        var lugRoofGap = 0;
        var lugFilletR = 0;
        var reliefD = 0;
        var slotAngles = [];
        var lockAngles = [];

        if (addLock)
        {
            lugCount = definition.lugCount;
            const startDeg = definition.slotStartAngle / degree;
            twistDeg = definition.twistAngle / degree;
            lugW = definition.lugWidth / meter;
            lugH = definition.lugHeight / meter;
            lugP = definition.lugProtrusion / meter;
            const slotClr = definition.slotClearance / meter;
            lugRoofGap = definition.lugRoofGap / meter;
            lugFilletR = definition.lugFillet / meter;
            slotW = lugW + 2 * slotClr;
            legH = lugH + 2 * slotClr;
            slotDepth = lugP + slotClr;

            const slotFloor = definition.slotFloor / meter;
            const slotRoof = definition.slotRoof / meter;

            // The lug root fillet sweeps along the twist leg just under the roof, so
            // the roof's outside edge gets rounded one slot clearance bigger.
            if (lugFilletR > 0)
            {
                reliefD = lugFilletR + slotClr;
                if (lugFilletR >= lugP || lugFilletR >= lugH)
                {
                    throw regenError("The lug root fillet must be smaller than the lug protrusion and height.", ["lugFillet"]);
                }
                if (reliefD > slotRoof - 0.5e-3)
                {
                    throw regenError("The slot roof relief for the lug fillet would leave less than 0.5 mm of roof. Use a smaller fillet or a thicker roof.",
                        ["lugFillet", "slotRoof"]);
                }
                if (reliefD >= slotDepth)
                {
                    throw regenError("The slot roof relief is deeper than the slot. Use a smaller lug fillet.", ["lugFillet"]);
                }
            }
            bandH = slotFloor + legH + slotRoof;
            zLegBot = H0 + slotFloor;
            zLegTop = zLegBot + legH;
            zLock = (zLegBot + zLegTop) / 2;

            lockCount = definition.lockCount;

            if (lugRoofGap >= 2 * slotClr)
            {
                throw regenError("The lug-to-roof gap must be smaller than twice the slot clearance, or the lug won't fit in the slot height.",
                    ["lugRoofGap", "slotClearance"]);
            }

            const ext = max(holeR, csR);

            if (bandOnCup)
            {
                // Worst case is a slot over a polygon corner, where the wall is thinnest.
                if (outerR - slotDepth - cornerRIn < 1e-3)
                {
                    throw regenError("The L-slots leave less than 1 mm of wall behind them at the pocket corners. Use a smaller lug protrusion or a larger OD.",
                        ["lugProtrusion", "od"]);
                }
                if (cutHoles && zLock - ext < zHole + ext + 0.5e-3)
                {
                    throw regenError("The lock plunger holes come within 0.5 mm of the index plunger holes. Increase \"Wall below slot\".",
                        ["slotFloor"]);
                }
                if (zLock + ext > H0 + bandH - 0.5e-3)
                {
                    throw regenError("The lock plunger holes don't fit inside the band. Increase \"Wall above slot\".", ["slotRoof"]);
                }
            }

            // Angle allocator: each slot reserves its entry + twist sweep, each lock
            // plunger reserves its hole width. Angles are worked out at the innermost
            // radius each feature reaches, so the reservation is conservative.
            const pitch = 360 / lugCount;
            const slotInnerR = outerR - slotDepth;
            const slotHalfDeg = ((slotW / 2 + ALLOC_MARGIN) / slotInnerR) * 180 / PI;
            for (var i = 0; i < lugCount; i += 1)
            {
                slotAngles = append(slotAngles, startDeg + i * pitch);
            }
            // Lock plungers start in the middle of the gap after the first slot's sweep.
            const gapCentre = startDeg + (twistDeg + pitch) / 2;
            for (var j = 0; j < lockCount; j += 1)
            {
                lockAngles = append(lockAngles, gapCentre + j * 360 / lockCount);
            }
            const lockHalfDeg = ((ext + ALLOC_MARGIN) / (outerR - holeDepth)) * 180 / PI;

            var arcs = [];
            for (var i = 0; i < lugCount; i += 1)
            {
                arcs = append(arcs, { "name" : "slot " ~ (i + 1), "a0" : slotAngles[i] - slotHalfDeg, "a1" : slotAngles[i] + twistDeg + slotHalfDeg });
            }
            for (var j = 0; j < lockCount; j += 1)
            {
                arcs = append(arcs, { "name" : "lock plunger " ~ (j + 1), "a0" : lockAngles[j] - lockHalfDeg, "a1" : lockAngles[j] + lockHalfDeg });
            }
            for (var p = 0; p < size(arcs); p += 1)
            {
                for (var q = p + 1; q < size(arcs); q += 1)
                {
                    if (arcsOverlap(arcs[p].a0, arcs[p].a1, arcs[q].a0, arcs[q].a1))
                    {
                        throw regenError("Bayonet " ~ arcs[p].name ~ " overlaps " ~ arcs[q].name ~
                                ". Change the lug count, lock plunger count, twist angle or lug width.",
                            ["lugCount", "lockCount", "twistAngle", "lugWidth"]);
                    }
                }
            }

            // The band keeps the polygon pocket, so the wall behind each lock plunger
            // depends on where it lands relative to the flats and corners.
            if (bandOnCup)
            {
                for (var j = 0; j < lockCount; j += 1)
                {
                    const rWall = polygonRadiusAt(apothemIn, n, lockAngles[j] * PI / 180);
                    if (outerR - holeDepth < rWall + 0.3e-3)
                    {
                        throw regenError("Lock plunger " ~ (j + 1) ~ " would break into the pocket (it lands near a polygon corner). " ~
                                "Change the first slot angle, use a larger OD or a shorter hole depth.",
                            ["slotStartAngle", "od", "holeDepth"]);
                    }
                }
            }
        }

        const Htot = H0 + bandH;

        // ---------- Hole pattern (mount, collar, cup floor) ----------
        var screwR = 0;
        var pcdR = 0;
        var screwCount = 0;
        var screwAng0 = 0;
        var centreR = 0;
        if (addCollar || addMount || floorHoles)
        {
            screwR = definition.screwDiameter / meter / 2;
            pcdR = definition.screwPCD / meter / 2;
            screwCount = definition.screwCount;
            screwAng0 = definition.screwAngle / degree * PI / 180;
            centreR = definition.centreHole / meter / 2;
            if (centreR > 0 && centreR >= pcdR - screwR - 0.5e-3)
            {
                throw regenError("The centre hole runs into the screw holes.", ["centreHole", "screwPCD"]);
            }
            if (floorHoles && pcdR + screwR > apothemIn - 0.5e-3)
            {
                throw regenError("The screw holes run outside the cup pocket.", ["screwPCD"]);
            }
        }

        // ---------- Hand side mount interface (collar and hand side mount) ----------
        var flangeR = 0;
        var flangeT = 0;
        var raisedH = 0;
        var raisedR = 0;
        var lubeT = 0;
        if (addCollar || addMount)
        {
            // Low-friction film (PTFE / UHMW tape) on the three axial bearing faces:
            // cup top / flange underside, flange top / lip underside, collar top / hand plate.
            if (definition.addLube)
            {
                lubeT = definition.lubeThickness / meter;
            }
            // Outer ring: flange edge sits this far inside whatever has to pass it
            // (the collar lug tips with the band on, otherwise the cup OD).
            const flangeClr = definition.flangeClr / meter;
            const collarRadClr = addCollar ? definition.collarRadialClr / meter : 0;
            const passR = addLock ? (outerR + collarRadClr - lugP) : outerR;
            flangeR = passR - flangeClr;
            if (flangeR <= 0)
            {
                throw regenError("The flange edge clearance is larger than the flange.", ["flangeClr"]);
            }
            flangeT = definition.flangeThickness / meter;
            raisedH = definition.raisedHeight / meter;
            raisedR = pcdR + screwR + definition.raisedMargin / meter;
            if (definition.raisedDiameter > 0 * meter)
            {
                raisedR = definition.raisedDiameter / meter / 2;
                if (raisedR < pcdR + screwR + 0.3e-3)
                {
                    throw regenError("The raised top is too small to hold the screw holes. Make it at least " ~
                            roundToPrecision(2 * (pcdR + screwR + 0.3e-3) * 1000, 2) ~ " mm, or set 0 for auto.", ["raisedDiameter"]);
                }
            }

            if (raisedR >= flangeR)
            {
                throw regenError("The raised top is wider than the flange.", ["raisedDiameter", "flangeClr", "screwPCD"]);
            }
            if (flangeR > outerR)
            {
                throw regenError("The flange is wider than the cup.", ["flangeClr"]);
            }
        }
        // The mount rides on a film layer on the cup top.
        const zFlangeBot = Htot + lubeT;
        const zFlangeTop = zFlangeBot + flangeT;
        const zTop = zFlangeTop + raisedH;
        // Collar top drops by one film layer so the film on it ends up flush
        // with the raised centre under the hand plate.
        const zCollarTop = zTop - lubeT;

        // ---------- Collar setup ----------
        var skirtInR = 0;
        var skirtOutR = 0;
        var lugTipR = 0;
        var lipInR = 0;
        var zLipBot = 0;
        var apexR = 0;
        var dimpleHalf = 45 * degree;
        var zLugTop = 0;
        var zLugBot = 0;
        var chamfer = 0;
        if (addCollar)
        {
            const wall = definition.collarWall / meter;
            const radClr = definition.collarRadialClr / meter;
            const axClr = definition.collarAxialClr / meter;
            chamfer = definition.collarChamfer / meter;
            dimpleHalf = definition.dimpleAngle / 2;
            const preload = definition.dimplePreload / meter;

            skirtInR = outerR + radClr;
            skirtOutR = skirtInR + wall;
            lugTipR = skirtInR - lugP;
            lipInR = raisedR + definition.lipClr / meter;
            zLipBot = zFlangeTop + axClr + lubeT;

            if (flangeR > lugTipR - 0.1e-3)
            {
                throw regenError("The collar lugs can't pass the flange. Use at least 0.1 mm flange edge clearance.", ["flangeClr"]);
            }
            if (zCollarTop - zLipBot < 0.8e-3)
            {
                throw regenError("The collar lip would be thinner than 0.8 mm. Increase the raised centre height.", ["raisedHeight"]);
            }

            // Ball tip at full extension (plunger body flush with the cup OD).
            const tipR = outerR + ballProt;
            if (tipR <= skirtInR)
            {
                throw regenError("The collar would never touch the lock balls. Reduce the collar radial clearance.", ["collarRadialClr"]);
            }
            // Riding on the skirt, the ball is pushed in by (tipR - skirtInR). In the
            // dimple it springs back out but stops on the cone walls while still pushed
            // in by `preload`, so the spring keeps it seated: no rattle, positive click.
            const ridingPress = tipR - skirtInR;
            if (preload >= ridingPress)
            {
                throw regenError("The lock ball preload is as big as the ball's travel against the skirt (" ~
                        roundToPrecision(ridingPress * 1000, 2) ~ " mm), so the dimple would do nothing. Use a smaller preload.",
                    ["dimplePreload"]);
            }
            // Cone apex placed so the ball touches the cone walls with its tip at tipR - preload.
            apexR = (tipR - preload - ballR) + ballR / sin(dimpleHalf);
            if (apexR <= skirtInR)
            {
                throw regenError("The lock dimple would be too shallow to cut. Use a smaller preload or a narrower dimple angle.",
                    ["dimplePreload", "dimpleAngle"]);
            }
            if (apexR - skirtInR > wall - 0.5e-3)
            {
                throw regenError("The lock dimples go nearly through the collar wall. Use a thicker wall or a wider dimple angle.",
                    ["collarWall", "dimpleAngle"]);
            }

            zLugTop = zLegTop - lugRoofGap;
            zLugBot = zLugTop - lugH;
            if (zLugBot < H0 + chamfer + 0.2e-3)
            {
                throw regenError("The skirt entry chamfer runs into the lugs. Use a smaller chamfer or a taller \"Wall below slot\".",
                    ["collarChamfer", "slotFloor"]);
            }
        }

        // ---------- Hand side mount setup ----------
        var bossR = 0;
        var zBossBot = 0;
        var winDepth = 0;
        var winR = 0;
        var bossInR = 0;
        if (addMount)
        {
            // Middle ring: boss sits this far inside the pocket flats.
            const bossClr = definition.bossClr / meter;
            bossR = apothemIn - bossClr;
            zBossBot = floorT + definition.bossBottomClr / meter;
            winDepth = definition.windowDepth / meter;
            winR = definition.windowRadius / meter;

            if (bossR <= 0)
            {
                throw regenError("The boss clearance is larger than the pocket.", ["bossClr"]);
            }
            if (zBossBot >= zFlangeBot)
            {
                throw regenError("The boss clearance is taller than the cup.", ["bossBottomClr"]);
            }
            if (winDepth >= winR)
            {
                throw regenError("The detent flute depth must be smaller than its scallop radius.", ["windowDepth", "windowRadius"]);
            }
            // Hollow boss: a thin fluted tube, so the screws go in from inside and only
            // pass through the top plate.
            const bossWall = definition.bossWall / meter;
            bossInR = bossR - bossWall;
            if (bossWall < winDepth + 0.8e-3)
            {
                throw regenError("The boss wall leaves less than 0.8 mm behind the detent flutes. Make it thicker.", ["bossWall"]);
            }
            if (definition.bossLeadIn / meter > bossWall - 0.3e-3)
            {
                throw regenError("The boss lead-in chamfer is too big for the boss wall. Keep it at least 0.3 mm under the wall thickness.",
                    ["bossLeadIn", "bossWall"]);
            }
            const headR = definition.screwHeadDiameter / meter / 2;
            if (bossInR < pcdR + headR + 0.3e-3)
            {
                throw regenError("The screw heads don't fit inside the boss. Make the boss wall thinner (max " ~
                        roundToPrecision((bossR - pcdR - headR - 0.3e-3) * 1000, 2) ~ " mm) or the screw circle smaller.",
                    ["bossWall", "screwHeadDiameter", "screwPCD"]);
            }
        }

        var parts = [];

        // =====================================================================
        // 1. Plunger cup (with the bayonet band add-on)
        // =====================================================================
        if (genCup)
        {
            fCylinder(context, id + "outerCylinder", {
                        "bottomCenter" : cs.origin,
                        "topCenter" : cs.origin + cs.zAxis * Htot * meter,
                        "radius" : outerR * meter
                    });
            const part = qCreatedBy(id + "outerCylinder", EntityType.BODY);

            // Polygon pocket (leaves the floor), running up through the bayonet band too.
            polygonSketch(context, id + "pocketSketch",
                plane(cs.origin + cs.zAxis * floorT * meter, cs.zAxis, cs.xAxis), cornerRIn, n);
            opExtrude(context, id + "pocketExtrude", {
                        "entities" : qSketchRegion(id + "pocketSketch"),
                        "direction" : cs.zAxis,
                        "endBound" : BoundingType.BLIND,
                        "endDepth" : (Htot - floorT + TOOL_MARGIN) * meter
                    });
            opBoolean(context, id + "pocketCut", {
                        "tools" : qCreatedBy(id + "pocketExtrude", EntityType.BODY),
                        "targets" : part,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });

            // Inner corner fillets (before any slot cuts add other vertical edges).
            if (filletR > 0)
            {
                filletWithFallback(context, id + "filletInner", innerCornerEdges(context, part, cs, (outerR + cornerRIn) / 2),
                    definition.innerFillet, "inner corner", id);
            }

            // Index plunger holes (one per flat, blind, inside -> outward).
            if (cutHoles)
            {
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
                    fCylinder(context, id + ("hole" ~ k), {
                                "bottomCenter" : cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter,
                                "topCenter" : cs.origin + (dir * holeEnd + cs.zAxis * zHole) * meter,
                                "radius" : holeR * meter
                            });
                    tools = append(tools, qCreatedBy(id + ("hole" ~ k), EntityType.BODY));

                    if (csR > 0)
                    {
                        fCone(context, id + ("countersink" ~ k), {
                                    "bottomCenter" : cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter,
                                    "topCenter" : cs.origin + (dir * (apothemIn + csDepth) + cs.zAxis * zHole) * meter,
                                    "bottomRadius" : (csR + TOOL_MARGIN * csTanHalf) * meter,
                                    "topRadius" : holeR * meter
                                });
                        tools = append(tools, qCreatedBy(id + ("countersink" ~ k), EntityType.BODY));
                    }

                    if (pinR > 0)
                    {
                        fCylinder(context, id + ("pin" ~ k), {
                                    "bottomCenter" : cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zHole) * meter,
                                    "topCenter" : cs.origin + (dir * (outerR + TOOL_MARGIN) + cs.zAxis * zHole) * meter,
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

            // Bayonet band: L-slots and outward lock plunger holes.
            if (bandOnCup)
            {
                var bandTools = [];
                const rIn = outerR - slotDepth;
                const rOut = outerR + TOOL_MARGIN;
                const slotHalfRad = (slotW / 2) / rIn;
                const twistRad = twistDeg * PI / 180;

                for (var i = 0; i < lugCount; i += 1)
                {
                    const a = slotAngles[i] * PI / 180;
                    // Vertical entry from the top of the band down to the twist leg.
                    bandTools = append(bandTools, sectorBody(context, id + ("slotEntry" ~ i),
                                zLegBot, Htot + TOOL_MARGIN - zLegBot, rIn, rOut, a - slotHalfRad, a + slotHalfRad));
                    // Twist leg.
                    bandTools = append(bandTools, sectorBody(context, id + ("slotLeg" ~ i),
                                zLegBot, legH, rIn, rOut, a - slotHalfRad, a + twistRad + slotHalfRad));
                }

                for (var j = 0; j < lockCount; j += 1)
                {
                    const a = lockAngles[j] * PI / 180;
                    const dir = cs.xAxis * cos(a * radian) + yAxis * sin(a * radian);

                    // Plunger hole, drilled from the OD inward; body sits flush with the OD.
                    fCylinder(context, id + ("lockHole" ~ j), {
                                "bottomCenter" : cs.origin + (dir * (outerR + TOOL_MARGIN) + cs.zAxis * zLock) * meter,
                                "topCenter" : cs.origin + (dir * (outerR - holeDepth) + cs.zAxis * zLock) * meter,
                                "radius" : holeR * meter
                            });
                    bandTools = append(bandTools, qCreatedBy(id + ("lockHole" ~ j), EntityType.BODY));

                    if (csR > 0)
                    {
                        fCone(context, id + ("lockCountersink" ~ j), {
                                    "bottomCenter" : cs.origin + (dir * (outerR + TOOL_MARGIN) + cs.zAxis * zLock) * meter,
                                    "topCenter" : cs.origin + (dir * (outerR - csDepth) + cs.zAxis * zLock) * meter,
                                    "bottomRadius" : (csR + TOOL_MARGIN * csTanHalf) * meter,
                                    "topRadius" : holeR * meter
                                });
                        bandTools = append(bandTools, qCreatedBy(id + ("lockCountersink" ~ j), EntityType.BODY));
                    }

                    // Push-out pin hole from the back of the plunger hole into the bore.
                    if (pinR > 0)
                    {
                        fCylinder(context, id + ("lockPin" ~ j), {
                                    "bottomCenter" : cs.origin + (dir * (outerR - holeDepth + TOOL_MARGIN) + cs.zAxis * zLock) * meter,
                                    "topCenter" : cs.origin + (dir * (apothemIn - TOOL_MARGIN) + cs.zAxis * zLock) * meter,
                                    "radius" : pinR * meter
                                });
                        bandTools = append(bandTools, qCreatedBy(id + ("lockPin" ~ j), EntityType.BODY));
                    }
                }

                opBoolean(context, id + "bandCut", {
                            "tools" : qUnion(bandTools),
                            "targets" : part,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });

                // Relief for the lug root fillet: round only the edge where each slot
                // roof's underside meets the cup OD, so it follows the slots exactly.
                if (reliefD > 0)
                {
                    const roofPlaneEdges = qCoincidesWithPlane(qOwnedByBody(part, EntityType.EDGE),
                        plane(cs.origin + cs.zAxis * zLegTop * meter, cs.zAxis));
                    var roofEdges = [];
                    for (var e in evaluateQuery(context, roofPlaneEdges))
                    {
                        const pt = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin;
                        const x = pt[0] / meter;
                        const y = pt[1] / meter;
                        if (abs(sqrt(x * x + y * y) - outerR) < 1e-5)
                        {
                            roofEdges = append(roofEdges, e);
                        }
                    }
                    // Rounded with a fillet one slot clearance bigger than the lug fillet, so the
                    // lug's concave root fillet nests around it. No half-size fallback here: a
                    // smaller relief would make the lugs bind.
                    var reliefOk = false;
                    if (size(roofEdges) > 0)
                    {
                        try silent
                        {
                            opFillet(context, id + "slotRelief", { "entities" : qUnion(roofEdges), "radius" : reliefD * meter });
                            reliefOk = true;
                        }
                    }
                    if (!reliefOk)
                    {
                        reportFeatureWarning(context, id, "Could not round the slot roofs to clear the lug fillet, so the lugs may bind. Use a smaller lug fillet or a thicker roof.");
                    }
                }
            }

            // Top edge chamfers for easier mating: inside for the mount, outside for the
            // collar. These follow the real edges (polygon flats, corner fillets, bore
            // circle, OD), so they're done with opChamfer rather than a revolved cutter.
            if (innerCh > 0 || outerCh > 0)
            {
                const rInnerMax = cornerRIn;
                if (innerCh + outerCh > outerR - rInnerMax - 0.5e-3)
                {
                    throw regenError("The top edge chamfers meet across the wall. Make them smaller.", ["topInnerChamfer", "topOuterChamfer"]);
                }
                const topEdges = qCoincidesWithPlane(qOwnedByBody(part, EntityType.EDGE),
                    plane(cs.origin + cs.zAxis * Htot * meter, cs.zAxis));
                var innerEdges = [];
                var outerEdges = [];
                for (var e in evaluateQuery(context, topEdges))
                {
                    const pt = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin;
                    const x = pt[0] / meter;
                    const y = pt[1] / meter;
                    const rr = sqrt(x * x + y * y);
                    if (rr <= rInnerMax + 1e-5)
                    {
                        innerEdges = append(innerEdges, e);
                    }
                    else if (rr >= outerR - 1e-5)
                    {
                        outerEdges = append(outerEdges, e);
                    }
                }
                if (innerCh > 0)
                {
                    chamferWithWarning(context, id + "topInnerChamfer", qUnion(innerEdges), innerCh * meter, "top inside edge", id);
                }
                if (outerCh > 0)
                {
                    chamferWithWarning(context, id + "topOuterChamfer", qUnion(outerEdges), outerCh * meter, "top outside edge", id);
                }
            }

            // Matching hole pattern through the floor, aligned with the mount's holes.
            if (floorHoles)
            {
                var floorTools = [];
                if (centreR > 0)
                {
                    fCylinder(context, id + "floorCentreHole", {
                                "bottomCenter" : cs.origin - cs.zAxis * TOOL_MARGIN * meter,
                                "topCenter" : cs.origin + cs.zAxis * (floorT + TOOL_MARGIN) * meter,
                                "radius" : centreR * meter
                            });
                    floorTools = append(floorTools, qCreatedBy(id + "floorCentreHole", EntityType.BODY));
                }
                for (var s = 0; s < screwCount; s += 1)
                {
                    const a = screwAng0 + s * 2 * PI / screwCount;
                    const dir = cs.xAxis * cos(a * radian) + yAxis * sin(a * radian);
                    fCylinder(context, id + ("floorScrew" ~ s), {
                                "bottomCenter" : cs.origin + (dir * pcdR - cs.zAxis * TOOL_MARGIN) * meter,
                                "topCenter" : cs.origin + (dir * pcdR + cs.zAxis * (floorT + TOOL_MARGIN)) * meter,
                                "radius" : screwR * meter
                            });
                    floorTools = append(floorTools, qCreatedBy(id + ("floorScrew" ~ s), EntityType.BODY));
                }
                if (size(floorTools) > 0)
                {
                    opBoolean(context, id + "floorCut", {
                                "tools" : qUnion(floorTools),
                                "targets" : part,
                                "operationType" : BooleanOperationType.SUBTRACTION
                            });
                }
            }

            setProperty(context, { "entities" : part, "propertyType" : PropertyType.NAME, "value" : "Plunger cup" });
            setProperty(context, { "entities" : part, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.53, 0.75, 0.90) });
            parts = append(parts, part);

            // Ball plungers for checking fit. With a derived plunger part and its seat
            // mate connector picked, a copy is mated into every index and lock hole.
            // Otherwise simple stand-in models are drawn. Either way they're separate
            // parts, so Onshape's interference check shows how far each ball is pushed in.
            if (definition.showPlungers)
            {
                // One entry per hole: hole entry point and the direction the ball points.
                var seats = [];
                if (cutHoles)
                {
                    for (var k = 0; k < n; k += 1)
                    {
                        const ang = k * 2 * PI / n;
                        const dir = cs.xAxis * cos(ang * radian) + yAxis * sin(ang * radian);
                        // Index plungers: entry on the inner flat, ball points inward.
                        seats = append(seats, { "entry" : dir * apothemIn + cs.zAxis * zHole, "ballDir" : -dir });
                    }
                }
                if (bandOnCup)
                {
                    for (var j = 0; j < lockCount; j += 1)
                    {
                        const ang = lockAngles[j] * PI / 180;
                        const dir = cs.xAxis * cos(ang * radian) + yAxis * sin(ang * radian);
                        // Lock plungers: entry on the OD, ball points outward.
                        seats = append(seats, { "entry" : dir * outerR + cs.zAxis * zLock, "ballDir" : dir });
                    }
                }

                const havePart = size(evaluateQuery(context, definition.plungerPart)) > 0;
                const haveMate = size(evaluateQuery(context, definition.plungerMate)) > 0;
                if (havePart != haveMate)
                {
                    throw regenError("Pick both the plunger part and its seat mate connector, or neither (for stand-in models).",
                        ["plungerPart", "plungerMate"]);
                }

                if (havePart && size(seats) > 0)
                {
                    // The connector sits at the centre of the plunger body's bottom (back) face,
                    // Z pointing toward the ball. Map it onto the bottom of each hole: one hole
                    // depth back from the entry, Z along the ball direction, so the body ends
                    // flush with the hole entry and the ball sticks out past it.
                    const seatCs = evMateConnector(context, { "mateConnector" : definition.plungerMate });
                    var transforms = [];
                    var names = [];
                    for (var q = 0; q < size(seats); q += 1)
                    {
                        const holeBottom = seats[q].entry - seats[q].ballDir * holeDepth;
                        const target = coordSystem(cs.origin + holeBottom * meter, cs.zAxis, seats[q].ballDir);
                        transforms = append(transforms, toWorld(target) * fromWorld(seatCs));
                        names = append(names, "" ~ (q + 1));
                    }
                    opPattern(context, id + "plungerPattern", {
                                "entities" : definition.plungerPart,
                                "transforms" : transforms,
                                "instanceNames" : names
                            });
                    parts = append(parts, qCreatedBy(id + "plungerPattern", EntityType.BODY));
                }
                else
                {
                    for (var q = 0; q < size(seats); q += 1)
                    {
                        const entry = seats[q].entry;
                        const bd = seats[q].ballDir;
                        // Body runs back from the entry, away from the ball.
                        fCylinder(context, id + ("plungerBody" ~ q), {
                                    "bottomCenter" : cs.origin + entry * meter,
                                    "topCenter" : cs.origin + (entry - bd * holeDepth) * meter,
                                    "radius" : holeR * meter
                                });
                        fSphere(context, id + ("plungerBall" ~ q), {
                                    "center" : cs.origin + (entry + bd * (ballProt - ballR)) * meter,
                                    "radius" : ballR * meter
                                });
                        const plunger = qUnion([qCreatedBy(id + ("plungerBody" ~ q), EntityType.BODY),
                                    qCreatedBy(id + ("plungerBall" ~ q), EntityType.BODY)]);
                        opBoolean(context, id + ("plungerUnion" ~ q), {
                                    "tools" : plunger,
                                    "operationType" : BooleanOperationType.UNION
                                });
                        setProperty(context, { "entities" : plunger, "propertyType" : PropertyType.NAME, "value" : "Ball plunger stand-in " ~ (q + 1) });
                        setProperty(context, { "entities" : plunger, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.85, 0.72, 0.25) });
                        parts = append(parts, plunger);
                    }
                }
            }
        }

        // =====================================================================
        // 2. Locking collar (separate part, modelled in the locked position)
        // =====================================================================
        if (addCollar)
        {
            fCylinder(context, id + "collarOuter", {
                        "bottomCenter" : cs.origin + cs.zAxis * H0 * meter,
                        "topCenter" : cs.origin + cs.zAxis * zCollarTop * meter,
                        "radius" : skirtOutR * meter
                    });
            const collarShell = qCreatedBy(id + "collarOuter", EntityType.BODY);

            fCylinder(context, id + "skirtBore", {
                        "bottomCenter" : cs.origin + cs.zAxis * (H0 - TOOL_MARGIN) * meter,
                        "topCenter" : cs.origin + cs.zAxis * zLipBot * meter,
                        "radius" : skirtInR * meter
                    });
            fCylinder(context, id + "lipBore", {
                        "bottomCenter" : cs.origin + cs.zAxis * (H0 - TOOL_MARGIN) * meter,
                        "topCenter" : cs.origin + cs.zAxis * (zTop + TOOL_MARGIN) * meter,
                        "radius" : lipInR * meter
                    });
            opBoolean(context, id + "collarBore", {
                        "tools" : qUnion([qCreatedBy(id + "skirtBore", EntityType.BODY), qCreatedBy(id + "lipBore", EntityType.BODY)]),
                        "targets" : collarShell,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });

            // Lugs, already twisted into the locked position. They reach a little
            // into the skirt wall so the union fuses cleanly.
            var lugBodies = [];
            const lugHalfRad = (lugW / 2) / lugTipR;
            for (var i = 0; i < lugCount; i += 1)
            {
                const a = (slotAngles[i] + twistDeg) * PI / 180;
                lugBodies = append(lugBodies, sectorBody(context, id + ("lug" ~ i),
                            zLugBot, lugH, lugTipR, skirtInR + 0.3e-3, a - lugHalfRad, a + lugHalfRad));
            }
            const collar = qUnion(concatenateArrays([[collarShell], lugBodies]));
            opBoolean(context, id + "collarUnion", {
                        "tools" : collar,
                        "operationType" : BooleanOperationType.UNION
                    });

            // Fillet the root of each lug's top face (the face that bears on the slot
            // roof when the hand pulls out).
            if (lugFilletR > 0)
            {
                var rootEdges = [];
                const lugTopEdges = qCoincidesWithPlane(qOwnedByBody(collar, EntityType.EDGE),
                    plane(cs.origin + cs.zAxis * zLugTop * meter, cs.zAxis));
                for (var e in evaluateQuery(context, lugTopEdges))
                {
                    const pt = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin;
                    const x = pt[0] / meter;
                    const y = pt[1] / meter;
                    if (abs(sqrt(x * x + y * y) - skirtInR) < 1e-5)
                    {
                        rootEdges = append(rootEdges, e);
                    }
                }
                filletWithFallback(context, id + "lugFillet", qUnion(rootEdges), lugFilletR * meter, "lug root", id);
            }

            var collarTools = [];
            // 45 degree entry chamfer on the skirt's bottom inside edge.
            if (chamfer > 0)
            {
                fCone(context, id + "skirtChamfer", {
                            "bottomCenter" : cs.origin + cs.zAxis * (H0 - TOOL_MARGIN) * meter,
                            "topCenter" : cs.origin + cs.zAxis * (H0 + chamfer + 0.1e-3) * meter,
                            "bottomRadius" : (skirtInR + chamfer + TOOL_MARGIN) * meter,
                            "topRadius" : (skirtInR - 0.1e-3) * meter
                        });
                collarTools = append(collarTools, qCreatedBy(id + "skirtChamfer", EntityType.BODY));
            }

            // Conical lock dimples, opening inward, at the lock plunger angles.
            const tanHalf = tan(dimpleHalf);
            const tipCut = 0.05e-3 / tanHalf;
            for (var j = 0; j < lockCount; j += 1)
            {
                const a = lockAngles[j] * PI / 180;
                const dir = cs.xAxis * cos(a * radian) + yAxis * sin(a * radian);
                fCone(context, id + ("dimple" ~ j), {
                            "bottomCenter" : cs.origin + (dir * (skirtInR - TOOL_MARGIN) + cs.zAxis * zLock) * meter,
                            "topCenter" : cs.origin + (dir * (apexR - tipCut) + cs.zAxis * zLock) * meter,
                            "bottomRadius" : ((apexR - skirtInR + TOOL_MARGIN) * tanHalf) * meter,
                            "topRadius" : 0.05e-3 * meter
                        });
                collarTools = append(collarTools, qCreatedBy(id + ("dimple" ~ j), EntityType.BODY));
            }
            if (size(collarTools) > 0)
            {
                opBoolean(context, id + "collarCut", {
                            "tools" : qUnion(collarTools),
                            "targets" : collar,
                            "operationType" : BooleanOperationType.SUBTRACTION
                        });
            }

            setProperty(context, { "entities" : collar, "propertyType" : PropertyType.NAME, "value" : "Locking collar" });
            setProperty(context, { "entities" : collar, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.95, 0.60, 0.15) });
            parts = append(parts, collar);
        }

        // =====================================================================
        // 3. Hand side mount (separate part)
        // =====================================================================
        if (addMount)
        {
            fCylinder(context, id + "mountBoss", {
                        "bottomCenter" : cs.origin + cs.zAxis * zBossBot * meter,
                        "topCenter" : cs.origin + cs.zAxis * (zFlangeBot + flangeT / 2) * meter,
                        "radius" : bossR * meter
                    });
            fCylinder(context, id + "mountFlange", {
                        "bottomCenter" : cs.origin + cs.zAxis * zFlangeBot * meter,
                        "topCenter" : cs.origin + cs.zAxis * zFlangeTop * meter,
                        "radius" : flangeR * meter
                    });
            fCylinder(context, id + "mountRaised", {
                        "bottomCenter" : cs.origin + cs.zAxis * (zFlangeTop - flangeT / 2) * meter,
                        "topCenter" : cs.origin + cs.zAxis * zTop * meter,
                        "radius" : raisedR * meter
                    });
            const mount = qUnion([
                        qCreatedBy(id + "mountBoss", EntityType.BODY),
                        qCreatedBy(id + "mountFlange", EntityType.BODY),
                        qCreatedBy(id + "mountRaised", EntityType.BODY)
                    ]);
            opBoolean(context, id + "mountUnion", {
                        "tools" : mount,
                        "operationType" : BooleanOperationType.UNION
                    });

            var mountTools = [];

            // Hollow out the boss up to the underside of the top plate.
            fCylinder(context, id + "mountBore", {
                        "bottomCenter" : cs.origin + cs.zAxis * (zBossBot - TOOL_MARGIN) * meter,
                        "topCenter" : cs.origin + cs.zAxis * zFlangeBot * meter,
                        "radius" : bossInR * meter
                    });
            mountTools = append(mountTools, qCreatedBy(id + "mountBore", EntityType.BODY));

            // Shallow scalloped detent flutes, one per index plunger, running the full
            // length of the boss (the plungers no longer carry axial load, so the
            // balls can slide straight in along a flute).
            const centreDist = bossR - winDepth + winR;
            for (var k = 0; k < n; k += 1)
            {
                const ang = k * 2 * PI / n;
                const dir = cs.xAxis * cos(ang * radian) + yAxis * sin(ang * radian);
                fCylinder(context, id + ("flute" ~ k), {
                            "bottomCenter" : cs.origin + (dir * centreDist + cs.zAxis * (zBossBot - TOOL_MARGIN)) * meter,
                            "topCenter" : cs.origin + (dir * centreDist + cs.zAxis * zFlangeBot) * meter,
                            "radius" : winR * meter
                        });
                mountTools = append(mountTools, qCreatedBy(id + ("flute" ~ k), EntityType.BODY));
            }

            if (centreR > 0)
            {
                fCylinder(context, id + "mountCentreHole", {
                            "bottomCenter" : cs.origin + cs.zAxis * (zFlangeBot - TOOL_MARGIN) * meter,
                            "topCenter" : cs.origin + cs.zAxis * (zTop + TOOL_MARGIN) * meter,
                            "radius" : centreR * meter
                        });
                mountTools = append(mountTools, qCreatedBy(id + "mountCentreHole", EntityType.BODY));
            }

            for (var s = 0; s < screwCount; s += 1)
            {
                const a = screwAng0 + s * 2 * PI / screwCount;
                const dir = cs.xAxis * cos(a * radian) + yAxis * sin(a * radian);
                fCylinder(context, id + ("screw" ~ s), {
                            "bottomCenter" : cs.origin + (dir * pcdR + cs.zAxis * (zFlangeBot - TOOL_MARGIN)) * meter,
                            "topCenter" : cs.origin + (dir * pcdR + cs.zAxis * (zTop + TOOL_MARGIN)) * meter,
                            "radius" : screwR * meter
                        });
                mountTools = append(mountTools, qCreatedBy(id + ("screw" ~ s), EntityType.BODY));
            }

            opBoolean(context, id + "mountCut", {
                        "tools" : qUnion(mountTools),
                        "targets" : mount,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });

            // Lead-in chamfer on the boss's bottom outside edge (round edge and flute
            // ends), so the plunger balls ride up onto the boss when it slides in.
            if (definition.bossLeadIn > 0 * meter)
            {
                const bottomEdges = qCoincidesWithPlane(qOwnedByBody(mount, EntityType.EDGE),
                    plane(cs.origin + cs.zAxis * zBossBot * meter, cs.zAxis));
                var leadEdges = [];
                for (var e in evaluateQuery(context, bottomEdges))
                {
                    const pt = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 }).origin;
                    const x = pt[0] / meter;
                    const y = pt[1] / meter;
                    if (sqrt(x * x + y * y) > bossInR + 1e-5)
                    {
                        leadEdges = append(leadEdges, e);
                    }
                }
                chamferWithWarning(context, id + "bossLeadIn", qUnion(leadEdges), definition.bossLeadIn, "boss bottom lead-in", id);
            }

            setProperty(context, { "entities" : mount, "propertyType" : PropertyType.NAME, "value" : "Hand side mount" });
            setProperty(context, { "entities" : mount, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.72, 0.72, 0.72) });
            parts = append(parts, mount);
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

        // ---------- Move onto the mate connector ----------
        if (placement != undefined)
        {
            opTransform(context, id + "place", {
                        "bodies" : qUnion(parts),
                        "transform" : toWorld(placement)
                    });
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

// Point at radius r and angle a (radians) in a sketch's 2D coordinates.
function polar(r is number, a is number) returns Vector
{
    return vector(r * cos(a * radian), r * sin(a * radian)) * meter;
}

// Annular sector solid around the Z axis: radii r0..r1, angles a0..a1
// (radians, counterclockwise), from height z0 up by h. Used for the slot
// cutters and the collar lugs.
function sectorBody(context is Context, sid is Id, z0 is number, h is number, r0 is number, r1 is number, a0 is number, a1 is number) returns Query
{
    const am = (a0 + a1) / 2;
    const sk = newSketchOnPlane(context, sid + "sk", {
                "sketchPlane" : plane(vector(0, 0, z0) * meter, vector(0, 0, 1), vector(1, 0, 0))
            });
    skLineSegment(sk, "l0", { "start" : polar(r0, a0), "end" : polar(r1, a0) });
    skArc(sk, "outer", { "start" : polar(r1, a0), "mid" : polar(r1, am), "end" : polar(r1, a1) });
    skLineSegment(sk, "l1", { "start" : polar(r1, a1), "end" : polar(r0, a1) });
    skArc(sk, "inner", { "start" : polar(r0, a1), "mid" : polar(r0, am), "end" : polar(r0, a0) });
    skSolve(sk);
    opExtrude(context, sid + "ext", {
                "entities" : qSketchRegion(sid + "sk"),
                "direction" : vector(0, 0, 1),
                "endBound" : BoundingType.BLIND,
                "endDepth" : h * meter
            });
    return qCreatedBy(sid + "ext", EntityType.BODY);
}

// Equal-distance chamfer; warns instead of failing the whole feature.
function chamferWithWarning(context is Context, cid is Id, edges is Query, width is ValueWithUnits, label is string, featureId is Id)
{
    if (size(evaluateQuery(context, edges)) == 0)
    {
        reportFeatureWarning(context, featureId, "No " ~ label ~ " edges found to chamfer.");
        return;
    }
    var ok = false;
    try silent
    {
        opChamfer(context, cid, {
                    "entities" : edges,
                    "chamferType" : ChamferType.EQUAL_OFFSETS,
                    "width" : width
                });
        ok = true;
    }
    if (!ok)
    {
        reportFeatureWarning(context, featureId, "Could not chamfer the " ~ label ~ " at this size. Try a smaller chamfer.");
    }
}

// Distance from the axis to the polygon pocket wall at angle a (radians).
// Flats face k * 2PI/n (a flat faces +X).
function polygonRadiusAt(apothem is number, n is number, a is number) returns number
{
    const step = 2 * PI / n;
    const rel = a - step * round(a / step);
    return apothem / cos(rel * radian);
}

// Angle wrapped into [0, 360).
function angNorm(x is number) returns number
{
    return x - 360 * floor(x / 360);
}

// True if two counterclockwise arcs (degrees) share any angle.
function arcsOverlap(a0 is number, a1 is number, b0 is number, b1 is number) returns boolean
{
    return angNorm(b0 - a0) <= (a1 - a0) || angNorm(a0 - b0) <= (b1 - b0);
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