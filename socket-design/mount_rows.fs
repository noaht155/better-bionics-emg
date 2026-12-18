FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Mount rows around hub
//
// Builds every slide-in TPU-insert pod in the window in one feature.
//
// Bounds: pick a bottom and a top PLANE (default). The feature finds where each
// plane meets the selected wall faces around the hub, out to "band reach" along
// the wall on each side, and fills the hub window gap following the wall's
// curvature. Or pick bound CURVES instead (one curve, or several pieces, each).
// Every row's curves are interpolated between the two bounds, so rows follow
// the wall's taper without drawing more curves.
//
// Row height, per row (measured up the wall at the hub):
// - Distance above bottom bound: bottom curve this far above it (0 = on it).
// - Centred on hub point: the pocket's middle sits at the hub point's height,
//   plus an optional offset.
// - Stacked on the row before: right above it, clearing its cap and this row's
//   floor, plus an optional gap.
// The pocket height (bottom curve to top curve) sets the top. Floor and cap are
// built outside the pocket. Nothing may go past the top bound. Each row's
// resulting heights are printed in the FeatureScript console.
//
// Rows: one haptic row, and one EMG section that builds two staggered rows
// with the same mount. The EMG pair straddles the hub point: the gap between
// the lower row's cap and the upper row's floor is centred on it.
//
// Spacing, on each side of the hub, between an inner end (just clear of the
// hub window) and an outer end, both measured along the curve from the hub.
// If the wall ends sooner on a side, that side's band stops where it ends:
//
//   inner end | gap, pod, gap, pod, ..., pod, gap | outer end
//
// with all gaps equal, measured between the pods' outer walls (slot plus both
// rails) and the obstacle edges. Each side finds its own edges: the nearest
// point of the window / hub pods / holes (rounded corners included) over the
// pod's full floor-to-cap height, so the two sides don't share one reference
// point. For the EMG rows the
// mounts per side are laid out as one such sequence and then alternate between
// the lower and upper row (L3 L2 L1 | hub | R1 R2 R3: one row takes L3 L1 R2,
// the other L2 R1 R3), so at the same height they'd overlap; stacked, they don't.
//
// Positions are measured along each row's own mid curve (the point-for-point
// average of its bottom and top curves), so the stagger holds on a taper. Across
// the cutout the mid curve is bridged with a straight line.
//
// Each mount is a pod: rail + slot + rail, with a floor below the bottom curve
// and a lip along the floor (locking bottom). Per row, the mount style is:
// - Slide in: slot open at the top, insert slides down into it.
// - Bend in: closed at both ends (cap above the top curve, top lip below it),
//   with a side cutout on each side so the insert can be bowed in from the bottom.
// Liner windows (optional) are the slot width from the bottom curve to the top
// margin, grown on all sides by the liner window offset.
// - Press fit: a closed frame (rails, floor and cap run unbroken round the
//   corners), but the lips are notched away at the four corners, so only a lip
//   in the middle of each side is left: two side lips and a top and bottom lip.
//   The pad's corners are free, so it flexes in; the pad is pressed straight in
//   from the cavity and pushed back out through the wiring hole.
//   "Full rim" skips the corner notches: the lip runs all the way round. The
//   top lip is then held at both ends by the side lips, so printed upright
//   its first layers bridge between them instead of hanging in the air (no
//   support under it), and it's much stronger; pressing in takes more force.
//   Press fit type "Top hook": the top lip has its own overhang and runs the full
//   width; the side lips are cut away for a short length just below it.
//   Every lip edge facing the cavity gets a lead-in chamfer so the pad's
//   edges ride over it, and the flat lip undersides hold it. No sliding, so no
//   pad redesign and no sliding fit. Keep the lip overhang small for this
//   (about 0.8 to 1 mm).
// The pods are clipped at the ends of their curve piece, so nothing is built
// over the cutout. A mount whose slot doesn't fully fit on a piece is an error.
//
// Avoid existing features (on by default): before building, every pod's
// footprint is probed straight down onto the wall. Where there's no wall (the
// hub window and its rounded corners, holes) or something already sits on it
// (hub pods, window side faces), that spot is taken. A slot that lands on a
// taken spot is an error; rails are trimmed back to keep the set clearance.
// Put this feature AFTER the hub feature so the window and hub pods exist.
// With this on, the bound curves don't need trimming at the cutout: whole
// curves work too.
//
// Slide-in check: if a pod in a higher row sits over the slot opening of a
// mount in the row just below, the feature warns, because that insert can't
// slide straight in. Pitch >= mount width + rail width keeps staggered rows clear.
//
// Every cutting plane of a mount shares that mount's "across" normal, so its
// rails stay parallel and the slot keeps the same width top to bottom.
//
// If something fails, turn on "Debug: keep construction bodies" to see the
// layers and cutting tools without any booleans applied.

const FILLET_BOUNDS = { (meter) : [1e-5, 0.0005, 0.01], (centimeter) : 0.05, (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const LINER_MERGE_BOUNDS = { (meter) : [0, 0.003, 0.03], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
// Liner pieces smaller than this share of the biggest piece count as fragments.
const LINER_FRAGMENT_FRACTION = 0.05;
const LINER_OFFSET_BOUNDS = { (meter) : [0, 0.001, 0.02], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.04 } as LengthBoundSpec;
const LINER_DEPTH_BOUNDS = { (meter) : [0.001, 0.02, 0.5], (centimeter) : 2, (millimeter) : 20, (inch) : 0.8 } as LengthBoundSpec;
const HAPTIC_DISTANCE_B = { (meter) : [0, 0.0, 1], (centimeter) : 0.0, (millimeter) : 0, (inch) : 0.0 } as LengthBoundSpec;
const HAPTIC_HUBHEIGHTOFFSET_B = { (meter) : [-0.5, 0.0, 0.5], (centimeter) : 0.0, (millimeter) : 0, (inch) : 0.0 } as LengthBoundSpec;
const HAPTIC_STACKGAP_B = { (meter) : [0, 0.0002, 0.1], (centimeter) : 0.02, (millimeter) : 0.2, (inch) : 0.0079 } as LengthBoundSpec;
const HAPTIC_POCKETHEIGHT_B = { (meter) : [0.001, 0.015, 1], (centimeter) : 1.5, (millimeter) : 15, (inch) : 0.5906 } as LengthBoundSpec;
const HAPTIC_SLOTS_B = { (unitless) : [1, 2, 20] } as IntegerBoundSpec;
const HAPTIC_INNEREND_B = { (meter) : [0, 0, 0.5], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const HAPTIC_OUTEREND_B = { (meter) : [0.001, 0.5, 1], (centimeter) : 50, (millimeter) : 500, (inch) : 20 } as LengthBoundSpec;
const HAPTIC_MOUNTWIDTH_B = { (meter) : [0.0001, 0.015, 1], (centimeter) : 1.5, (millimeter) : 15, (inch) : 0.5906 } as LengthBoundSpec;
const HAPTIC_BACKING_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const HAPTIC_LIPTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const HAPTIC_LIPOVERHANG_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const HAPTIC_BOTTOMLIPOVERHANG_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const HAPTIC_FLOORTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const HAPTIC_PODRAILWIDTH_B = { (meter) : [0.0001, 0.0012, 0.1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const HAPTIC_CAPTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const HAPTIC_SIDECUTLENGTH_B = { (meter) : [0.0001, 0.004, 0.1], (centimeter) : 0.4, (millimeter) : 4, (inch) : 0.1575 } as LengthBoundSpec;
const HAPTIC_SIDECUTOFFSET_B = { (meter) : [0, 0.0008, 0.1], (centimeter) : 0.08, (millimeter) : 0.8, (inch) : 0.0315 } as LengthBoundSpec;
const HAPTIC_SIDECUTWIDTH_B = { (meter) : [0.0001, 0.0024, 0.1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const HAPTIC_LINERTOPMARGIN_B = { (meter) : [0, 0.005, 0.1], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.1969 } as LengthBoundSpec;
const HAPTIC_HOLEWIDTH_B = { (meter) : [0.0001, 0.005, 1], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.1969 } as LengthBoundSpec;
const HAPTIC_HOLELENGTH_B = { (meter) : [0.0001, 0.011, 1], (centimeter) : 1.1, (millimeter) : 11, (inch) : 0.4331 } as LengthBoundSpec;
const HAPTIC_HOLEFLOORDISTANCE_B = { (meter) : [0, 0.001, 1], (centimeter) : 0.1, (millimeter) : 1, (inch) : 0.0394 } as LengthBoundSpec;
const HAPTIC_HOLEDEPTH_B = { (meter) : [0.0001, 0.01, 1], (centimeter) : 1.0, (millimeter) : 10, (inch) : 0.3937 } as LengthBoundSpec;
const EMG_HUBHEIGHTOFFSET_B = { (meter) : [-0.5, 0.0, 0.5], (centimeter) : 0.0, (millimeter) : 0, (inch) : 0.0 } as LengthBoundSpec;
const EMG_ROWGAP_B = { (meter) : [0, 0.0002, 0.1], (centimeter) : 0.02, (millimeter) : 0.2, (inch) : 0.0079 } as LengthBoundSpec;
const EMG_POCKETHEIGHT_B = { (meter) : [0.001, 0.025, 1], (centimeter) : 2.5, (millimeter) : 25, (inch) : 0.9843 } as LengthBoundSpec;
const EMG_SLOTS_B = { (unitless) : [1, 3, 20] } as IntegerBoundSpec;
const EMG_INNEREND_B = { (meter) : [0, 0, 0.5], (centimeter) : 0, (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;
const EMG_OUTEREND_B = { (meter) : [0.001, 0.5, 1], (centimeter) : 50, (millimeter) : 500, (inch) : 20 } as LengthBoundSpec;
const EMG_MOUNTWIDTH_B = { (meter) : [0.0001, 0.015, 1], (centimeter) : 1.5, (millimeter) : 15, (inch) : 0.5906 } as LengthBoundSpec;
const EMG_BACKING_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const EMG_LIPTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const EMG_LIPOVERHANG_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const EMG_BOTTOMLIPOVERHANG_B = { (meter) : [1e-05, 0.0024, 1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const EMG_FLOORTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const EMG_PODRAILWIDTH_B = { (meter) : [0.0001, 0.0012, 0.1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const EMG_CAPTHICKNESS_B = { (meter) : [1e-05, 0.0012, 1], (centimeter) : 0.12, (millimeter) : 1.2, (inch) : 0.0472 } as LengthBoundSpec;
const EMG_SIDECUTLENGTH_B = { (meter) : [0.0001, 0.005, 0.1], (centimeter) : 0.5, (millimeter) : 5, (inch) : 0.1969 } as LengthBoundSpec;
const EMG_SIDECUTOFFSET_B = { (meter) : [0, 0.0008, 0.1], (centimeter) : 0.08, (millimeter) : 0.8, (inch) : 0.0315 } as LengthBoundSpec;
const EMG_SIDECUTWIDTH_B = { (meter) : [0.0001, 0.0024, 0.1], (centimeter) : 0.24, (millimeter) : 2.4, (inch) : 0.0945 } as LengthBoundSpec;
const EMG_LINERTOPMARGIN_B = { (meter) : [0, 0.01, 0.1], (centimeter) : 1.0, (millimeter) : 10, (inch) : 0.3937 } as LengthBoundSpec;
const EMG_HOLEWIDTH_B = { (meter) : [0.0001, 0.008, 1], (centimeter) : 0.8, (millimeter) : 8, (inch) : 0.315 } as LengthBoundSpec;
const EMG_HOLELENGTH_B = { (meter) : [0.0001, 0.012, 1], (centimeter) : 1.2, (millimeter) : 12, (inch) : 0.4724 } as LengthBoundSpec;
const EMG_HOLEFLOORDISTANCE_B = { (meter) : [0, 0.002, 1], (centimeter) : 0.2, (millimeter) : 2, (inch) : 0.0787 } as LengthBoundSpec;
const EMG_HOLEDEPTH_B = { (meter) : [0.0001, 0.01, 1], (centimeter) : 1.0, (millimeter) : 10, (inch) : 0.3937 } as LengthBoundSpec;
const PRESS_SIDEBAR_B = { (meter) : [0.0005, 0.006, 0.1], (centimeter) : 0.6, (millimeter) : 6, (inch) : 0.24 } as LengthBoundSpec;
const PRESS_ENDBAR_B = { (meter) : [0.0005, 0.006, 0.1], (centimeter) : 0.6, (millimeter) : 6, (inch) : 0.24 } as LengthBoundSpec;
const PRESS_TOPHOOK_B = { (meter) : [0.0001, 0.0015, 0.005], (centimeter) : 0.15, (millimeter) : 1.5, (inch) : 0.06 } as LengthBoundSpec;
const PRESS_TOPCORNER_B = { (meter) : [0.0002, 0.003, 0.02], (centimeter) : 0.3, (millimeter) : 3, (inch) : 0.12 } as LengthBoundSpec;
const PRESS_LEADIN_B = { (meter) : [0, 0.0006, 0.005], (centimeter) : 0.06, (millimeter) : 0.6, (inch) : 0.024 } as LengthBoundSpec;
const CLEARANCE_BOUNDS = { (meter) : [0, 0.0005, 0.02], (centimeter) : 0.05, (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;

const SAMPLE_COUNT_BOUNDS = { (unitless) : [50, 500, 5000] } as IntegerBoundSpec;

// Construction margins (meters). Cutting tools extend this far past the pods
// on the wall side and the cavity side so they always fully cut them.
const MARGIN_OUT = 0.004;
const MARGIN_IN = 0.004;
const TOP_MARGIN = 0.005;

export enum BoundSource
{
    annotation { "Name" : "Planes" }
    PLANES,
    annotation { "Name" : "Curves" }
    CURVES
}

export enum StaggerPattern
{
    annotation { "Name" : "Alternate across the hub" }
    ACROSS_HUB,
    annotation { "Name" : "Mirrored (both sides start in the same row)" }
    MIRRORED
}

export enum RowPlacement
{
    annotation { "Name" : "Distance above bottom bound" }
    BOTTOM_BOUND,
    annotation { "Name" : "Centred on hub point" }
    HUB_CENTRE,
    annotation { "Name" : "Stacked on the row before" }
    STACK
}

export enum MountStyle
{
    annotation { "Name" : "Slide in (open top)" }
    SLIDE_IN,
    annotation { "Name" : "Bend in (capped, side cutouts)" }
    BEND_IN,
    annotation { "Name" : "Press fit (closed frame, corner-notched lips, lead-in)" }
    PRESS_FIT
}

export enum PressFitType
{
    annotation { "Name" : "Top hook (tuck top edge in, press bottom in)" }
    TOP_HOOK,
    annotation { "Name" : "Plain (press straight in)" }
    PLAIN
}

export enum SlotPattern
{
    annotation { "Name" : "All slots" }
    ALL,
    annotation { "Name" : "Staggered set A (every other slot)" }
    SET_A,
    annotation { "Name" : "Staggered set B (the slots set A skips)" }
    SET_B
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

annotation { "Feature Type Name" : "Mount rows around hub" }
export const mountRowsAroundHub = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Inner wall face(s) (a pick moved by a rebuild is corrected)", "Filter" : EntityType.FACE && BodyType.SOLID }
        definition.wallFaces is Query;

        annotation { "Name" : "Include faces that continue the wall smoothly (tangent)", "Default" : true }
        definition.extendWall is boolean;

        annotation { "Name" : "Flip build side (use if the pods end up inside the shell)" }
        definition.flipSide is boolean;

        annotation { "Name" : "Hub centre point", "Filter" : EntityType.VERTEX || BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.hubPoint is Query;

        annotation { "Name" : "Bounds from", "Default" : BoundSource.PLANES }
        definition.boundSource is BoundSource;

        if (definition.boundSource == BoundSource.PLANES)
        {
            annotation { "Name" : "Bottom bound plane", "Filter" : GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
            definition.bottomPlane is Query;

            annotation { "Name" : "Top bound plane", "Filter" : GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
            definition.topPlane is Query;
        }

        if (definition.boundSource == BoundSource.CURVES)
        {
            annotation { "Name" : "Bottom bound curve piece(s)", "Filter" : EntityType.EDGE }
            definition.bottomBound is Query;

            annotation { "Name" : "Top bound curve piece(s)", "Filter" : EntityType.EDGE }
            definition.topBound is Query;
        }

        annotation { "Group Name" : "Haptic row" }
        {
            annotation { "Name" : "Vertical placement", "Default" : RowPlacement.BOTTOM_BOUND }
            definition.hapticPlacement is RowPlacement;

            if (definition.hapticPlacement == RowPlacement.BOTTOM_BOUND)
            {
                annotation { "Name" : "Distance above bottom bound (bottom to bottom)" }
                isLength(definition.hapticDistance, HAPTIC_DISTANCE_B);

            }
            if (definition.hapticPlacement == RowPlacement.HUB_CENTRE)
            {
                annotation { "Name" : "Offset up from hub point (negative = down)" }
                isLength(definition.hapticHubHeightOffset, HAPTIC_HUBHEIGHTOFFSET_B);

            }
            if (definition.hapticPlacement == RowPlacement.STACK)
            {
                annotation { "Name" : "Gap above the row before (its cap to this floor)" }
                isLength(definition.hapticStackGap, HAPTIC_STACKGAP_B);

            }
            annotation { "Name" : "Pocket height (row bottom curve to row top curve)" }
            isLength(definition.hapticPocketHeight, HAPTIC_POCKETHEIGHT_B);

            annotation { "Name" : "Mounts per side of hub" }
            isInteger(definition.hapticSlotsPerSide, HAPTIC_SLOTS_B);

            annotation { "Name" : "Inner end of band, minimum (from hub; the window edge is found automatically)" }
            isLength(definition.hapticInnerEnd, HAPTIC_INNEREND_B);

            annotation { "Name" : "Outer end of band, maximum (from hub; it also stops where the wall ends)" }
            isLength(definition.hapticOuterEnd, HAPTIC_OUTEREND_B);

            annotation { "Name" : "Mount style", "Default" : MountStyle.BEND_IN }
            definition.hapticMountStyle is MountStyle;

            annotation { "Name" : "Mount width (straight across at wall)" }
            isLength(definition.hapticMountWidth, HAPTIC_MOUNTWIDTH_B);

            annotation { "Name" : "Backing space (wall to lip underside)" }
            isLength(definition.hapticBacking, HAPTIC_BACKING_B);

            annotation { "Name" : "Pod rail width (each side of the slot)" }
            isLength(definition.hapticPodRailWidth, HAPTIC_PODRAILWIDTH_B);

            annotation { "Name" : "Floor thickness (below bottom curve)" }
            isLength(definition.hapticFloorThickness, HAPTIC_FLOORTHICKNESS_B);

            if (definition.hapticMountStyle != MountStyle.SLIDE_IN)
            {
                annotation { "Name" : "Cap thickness (above top curve)" }
                isLength(definition.hapticCapThickness, HAPTIC_CAPTHICKNESS_B);
            }

            annotation { "Name" : "Lip thickness" }
            isLength(definition.hapticLipThickness, HAPTIC_LIPTHICKNESS_B);

            annotation { "Name" : "Lip overhang (all sides)" }
            isLength(definition.hapticLipOverhang, HAPTIC_LIPOVERHANG_B);

            if (definition.hapticMountStyle == MountStyle.SLIDE_IN)
            {
                annotation { "Name" : "Bottom lip overhang" }
                isLength(definition.hapticBottomLipOverhang, HAPTIC_BOTTOMLIPOVERHANG_B);
            }

            if (definition.hapticMountStyle == MountStyle.PRESS_FIT)
            {
                annotation { "Name" : "Press fit type", "Default" : PressFitType.TOP_HOOK }
                definition.hapticPressFitType is PressFitType;

                if (definition.hapticPressFitType == PressFitType.TOP_HOOK)
                {
                    annotation { "Name" : "Top lip overhang" }
                    isLength(definition.hapticTopHook, PRESS_TOPHOOK_B);

                    annotation { "Name" : "Side lip cutout length (just below the top lip)" }
                    isLength(definition.hapticTopCornerCut, PRESS_TOPCORNER_B);
                }
                else
                {
                    annotation { "Name" : "Full rim (no corner notches)", "Default" : false }
                    definition.hapticFullRim is boolean;

                    if (!definition.hapticFullRim)
                    {
                        annotation { "Name" : "Side lip length (centred)" }
                        isLength(definition.hapticSideBar, PRESS_SIDEBAR_B);

                        annotation { "Name" : "End lip width (centred)" }
                        isLength(definition.hapticEndBar, PRESS_ENDBAR_B);
                    }
                }

                annotation { "Name" : "Lead-in chamfer (shrinks to fit)" }
                isLength(definition.hapticLeadIn, PRESS_LEADIN_B);
            }

            if (definition.hapticMountStyle == MountStyle.BEND_IN)
            {

                annotation { "Name" : "Side cutout length" }
                isLength(definition.hapticSideCutLength, HAPTIC_SIDECUTLENGTH_B);

                annotation { "Name" : "Side cutout offset (above bottom curve)" }
                isLength(definition.hapticSideCutOffset, HAPTIC_SIDECUTOFFSET_B);

                annotation { "Name" : "Side cutout width (past slot edge)" }
                isLength(definition.hapticSideCutWidth, HAPTIC_SIDECUTWIDTH_B);
            }
            annotation { "Name" : "Liner window margin above top curve (if cutting liner windows)" }
            isLength(definition.hapticLinerTopMargin, HAPTIC_LINERTOPMARGIN_B);

            annotation { "Name" : "Add wiring holes", "Default" : true }
            definition.hapticAddHoles is boolean;

            if (definition.hapticAddHoles)
            {
                annotation { "Name" : "Hole width (across slot)" }
                isLength(definition.hapticHoleWidth, HAPTIC_HOLEWIDTH_B);

                annotation { "Name" : "Hole length (along slot height)" }
                isLength(definition.hapticHoleLength, HAPTIC_HOLELENGTH_B);

                annotation { "Name" : "Center hole between bottom and top curves", "Default" : false }
                definition.hapticCenterHole is boolean;

                if (!definition.hapticCenterHole)
                {
                    annotation { "Name" : "Hole bottom edge distance above floor" }
                    isLength(definition.hapticHoleFloorDistance, HAPTIC_HOLEFLOORDISTANCE_B);

                }
                annotation { "Name" : "Hole cut depth (outward)" }
                isLength(definition.hapticHoleDepth, HAPTIC_HOLEDEPTH_B);

            }

            annotation { "Name" : "Add fillets", "Default" : true }
            definition.hapticAddFillets is boolean;

            if (definition.hapticAddFillets)
            {
                annotation { "Name" : "Arm-contact edge fillet radius" }
                isLength(definition.hapticArmFilletRadius, FILLET_BOUNDS);

                annotation { "Name" : "Wiring hole edge fillet radius" }
                isLength(definition.hapticHoleFilletRadius, FILLET_BOUNDS);
            }
        }
        annotation { "Group Name" : "EMG rows (two staggered rows, one mount size)" }
        {
            annotation { "Name" : "Pair: shift up from the hub point (0 = gap between the rows centred on it)" }
            isLength(definition.emgHubHeightOffset, EMG_HUBHEIGHTOFFSET_B);

            annotation { "Name" : "Gap between the two rows (split evenly above and below the hub point)" }
            isLength(definition.emgRowGap, EMG_ROWGAP_B);

            annotation { "Name" : "Swap which row gets the mount nearest the hub (mirrored: start in the top row)", "Default" : false }
            definition.emgSwapRows is boolean;

            annotation { "Name" : "Stagger pattern", "Default" : StaggerPattern.ACROSS_HUB }
            definition.emgStagger is StaggerPattern;

            annotation { "Name" : "Pocket height (row bottom curve to row top curve)" }
            isLength(definition.emgPocketHeight, EMG_POCKETHEIGHT_B);

            annotation { "Name" : "Mounts per side of hub (both rows together)" }
            isInteger(definition.emgSlotsPerSide, EMG_SLOTS_B);

            annotation { "Name" : "Inner end of band, minimum (from hub; the window edge is found automatically)" }
            isLength(definition.emgInnerEnd, EMG_INNEREND_B);

            annotation { "Name" : "Outer end of band, maximum (from hub; it also stops where the wall ends)" }
            isLength(definition.emgOuterEnd, EMG_OUTEREND_B);

            annotation { "Name" : "Mount style", "Default" : MountStyle.BEND_IN }
            definition.emgMountStyle is MountStyle;

            annotation { "Name" : "Mount width (straight across at wall)" }
            isLength(definition.emgMountWidth, EMG_MOUNTWIDTH_B);

            annotation { "Name" : "Backing space (wall to lip underside)" }
            isLength(definition.emgBacking, EMG_BACKING_B);

            annotation { "Name" : "Pod rail width (each side of the slot)" }
            isLength(definition.emgPodRailWidth, EMG_PODRAILWIDTH_B);

            annotation { "Name" : "Floor thickness (below bottom curve)" }
            isLength(definition.emgFloorThickness, EMG_FLOORTHICKNESS_B);

            if (definition.emgMountStyle != MountStyle.SLIDE_IN)
            {
                annotation { "Name" : "Cap thickness (above top curve)" }
                isLength(definition.emgCapThickness, EMG_CAPTHICKNESS_B);
            }

            annotation { "Name" : "Lip thickness" }
            isLength(definition.emgLipThickness, EMG_LIPTHICKNESS_B);

            annotation { "Name" : "Lip overhang (all sides)" }
            isLength(definition.emgLipOverhang, EMG_LIPOVERHANG_B);

            if (definition.emgMountStyle == MountStyle.SLIDE_IN)
            {
                annotation { "Name" : "Bottom lip overhang" }
                isLength(definition.emgBottomLipOverhang, EMG_BOTTOMLIPOVERHANG_B);
            }

            if (definition.emgMountStyle == MountStyle.PRESS_FIT)
            {
                annotation { "Name" : "Press fit type", "Default" : PressFitType.TOP_HOOK }
                definition.emgPressFitType is PressFitType;

                if (definition.emgPressFitType == PressFitType.TOP_HOOK)
                {
                    annotation { "Name" : "Top lip overhang" }
                    isLength(definition.emgTopHook, PRESS_TOPHOOK_B);

                    annotation { "Name" : "Side lip cutout length (just below the top lip)" }
                    isLength(definition.emgTopCornerCut, PRESS_TOPCORNER_B);
                }
                else
                {
                    annotation { "Name" : "Full rim (no corner notches)", "Default" : false }
                    definition.emgFullRim is boolean;

                    if (!definition.emgFullRim)
                    {
                        annotation { "Name" : "Side lip length (centred)" }
                        isLength(definition.emgSideBar, PRESS_SIDEBAR_B);

                        annotation { "Name" : "End lip width (centred)" }
                        isLength(definition.emgEndBar, PRESS_ENDBAR_B);
                    }
                }

                annotation { "Name" : "Lead-in chamfer (shrinks to fit)" }
                isLength(definition.emgLeadIn, PRESS_LEADIN_B);
            }

            if (definition.emgMountStyle == MountStyle.BEND_IN)
            {

                annotation { "Name" : "Side cutout length" }
                isLength(definition.emgSideCutLength, EMG_SIDECUTLENGTH_B);

                annotation { "Name" : "Side cutout offset (above bottom curve)" }
                isLength(definition.emgSideCutOffset, EMG_SIDECUTOFFSET_B);

                annotation { "Name" : "Side cutout width (past slot edge)" }
                isLength(definition.emgSideCutWidth, EMG_SIDECUTWIDTH_B);
            }
            annotation { "Name" : "Liner window margin above top curve (if cutting liner windows)" }
            isLength(definition.emgLinerTopMargin, EMG_LINERTOPMARGIN_B);

            annotation { "Name" : "Add wiring holes", "Default" : true }
            definition.emgAddHoles is boolean;

            if (definition.emgAddHoles)
            {
                annotation { "Name" : "Hole width (across slot)" }
                isLength(definition.emgHoleWidth, EMG_HOLEWIDTH_B);

                annotation { "Name" : "Hole length (along slot height)" }
                isLength(definition.emgHoleLength, EMG_HOLELENGTH_B);

                annotation { "Name" : "Center hole between bottom and top curves", "Default" : true }
                definition.emgCenterHole is boolean;

                if (!definition.emgCenterHole)
                {
                    annotation { "Name" : "Hole bottom edge distance above floor" }
                    isLength(definition.emgHoleFloorDistance, EMG_HOLEFLOORDISTANCE_B);

                }
                annotation { "Name" : "Hole cut depth (outward)" }
                isLength(definition.emgHoleDepth, EMG_HOLEDEPTH_B);

            }

            annotation { "Name" : "Add fillets", "Default" : true }
            definition.emgAddFillets is boolean;

            if (definition.emgAddFillets)
            {
                annotation { "Name" : "Arm-contact edge fillet radius" }
                isLength(definition.emgArmFilletRadius, FILLET_BOUNDS);

                annotation { "Name" : "Wiring hole edge fillet radius" }
                isLength(definition.emgHoleFilletRadius, FILLET_BOUNDS);
            }
        }
        annotation { "Name" : "Measure heights square to the bound planes (like the measure tool), not along the wall", "Default" : true }
        definition.squareHeights is boolean;

        annotation { "Name" : "Centre on the gap under the hub (the seam), not the hub point itself", "Default" : true }
        definition.centreOnGap is boolean;

        annotation { "Name" : "Mirror both sides about the hub (both use the shorter side's span)", "Default" : true }
        definition.mirrorSides is boolean;

        annotation { "Name" : "Avoid existing features (hub window, hub pods, holes)", "Default" : true }
        definition.avoidExisting is boolean;

        if (definition.avoidExisting)
        {
            annotation { "Name" : "Clearance to existing features" }
            isLength(definition.avoidClearance, CLEARANCE_BOUNDS);
        }

        annotation { "Name" : "Cut windows through liner", "Default" : false }
        definition.addLinerCut is boolean;

        annotation { "Name" : "Subtract pods from liner", "Default" : false }
        definition.subtractBandFromLiner is boolean;

        if (definition.addLinerCut || definition.subtractBandFromLiner)
        {
            annotation { "Name" : "Liner part", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
            definition.liner is Query;
        }

        if (definition.addLinerCut)
        {
            annotation { "Name" : "Liner window depth (inward from wall)" }
            isLength(definition.linerDepth, LINER_DEPTH_BOUNDS);

            annotation { "Name" : "Liner window offset (grows each window on all sides)" }
            isLength(definition.linerOffset, LINER_OFFSET_BOUNDS);

            annotation { "Name" : "Merge liner windows closer than (0 = off; no thinner webs are left)" }
            isLength(definition.linerMergeGap, LINER_MERGE_BOUNDS);

            annotation { "Name" : "Remove small liner fragments after cutting", "Default" : true }
            definition.removeLinerFragments is boolean;

            annotation { "Name" : "Extra liner cutouts (e.g. the hub feature's liner window body)",
                        "Filter" : EntityType.BODY && BodyType.SOLID }
            definition.linerExtraCuts is Query;
        }

        annotation { "Name" : "Merge pods into shell", "Default" : true }
        definition.mergeIntoShell is boolean;

        annotation { "Name" : "Curve samples (accuracy)" }
        isInteger(definition.sampleCount, SAMPLE_COUNT_BOUNDS);

        annotation { "Name" : "Preview layout only (draws rows and slots, builds nothing)" }
        definition.preview is boolean;

        annotation { "Name" : "Debug: keep construction bodies (no booleans)" }
        definition.debug is boolean;
    }
    {
        // The whole smooth inner wall: the picked face(s) plus every face that meets
        // them tangentially (a seam or split doesn't matter). Window sides, hub pods
        // and holes meet the wall at a sharp edge, so they stay out.
        var wall = definition.extendWall ?
            qUnion([definition.wallFaces, qTangentConnectedFaces(definition.wallFaces)]) : definition.wallFaces;
        if (size(evaluateQuery(context, wall)) == 0)
        {
            throw regenError("Select the inner wall face.", ["wallFaces"]);
        }
        const shell = qOwnerBody(wall);
        var wallList = evaluateQuery(context, wall);
        const sgn = definition.flipSide ? -1 : 1;
        const debug = definition.debug;
        // The three rows, bottom to top: haptic, EMG A, EMG B (stacked on A).
        var hapticRow = rowFrom(definition, "haptic");
        hapticRow.label = "Haptic row";
        hapticRow.pattern = SlotPattern.ALL;
        // Both EMG rows use the same settings; they only differ in which
        // alternate slots they take and where they sit vertically.
        var emgLower = rowFrom(definition, "emg");
        emgLower.label = "EMG lower row";
        emgLower.placement = RowPlacement.HUB_CENTRE;
        // The pair straddles the hub point: the gap between the two rows is centred on it.
        emgLower.junctionGap = definition.emgRowGap / meter;
        emgLower.pattern = definition.emgSwapRows ? SlotPattern.SET_B : SlotPattern.SET_A;
        var emgUpper = rowFrom(definition, "emg");
        emgUpper.label = "EMG upper row";
        emgUpper.placement = RowPlacement.STACK;
        emgUpper.stackGap = definition.emgRowGap;
        emgUpper.pattern = definition.emgSwapRows ? SlotPattern.SET_A : SlotPattern.SET_B;
        emgLower.mirrorStagger = definition.emgStagger == StaggerPattern.MIRRORED;
        emgUpper.mirrorStagger = emgLower.mirrorStagger;
        const rows = [hapticRow, emgLower, emgUpper];
        if ((definition.addLinerCut || definition.subtractBandFromLiner) && size(evaluateQuery(context, definition.liner)) == 0)
        {
            throw regenError("Select the liner part.", ["liner"]);
        }

        // ---------- Profiles (resolve "copy from previous row") ----------
        var profs = [];
        var profNotes = [];
        for (var r = 0; r < size(rows); r += 1)
        {
            if (rows[r].copyPrevious)
            {
                if (r == 0)
                {
                    throw regenError("Row 1 has no previous row to copy from.");
                }
                profs = append(profs, profs[r - 1]);
            }
            else
            {
                var p = readProfile(rows[r]);
                if (2 * p.overhang >= p.mountW)
                {
                    throw regenError(rows[r].label ~ ": lip overhang must be less than half the mount width, or the lips close the slot.");
                }
                if (p.pressFit)
                {
                    const lipZone = p.pocketH - p.bottomLip - p.topLip;
                    if (lipZone < 1e-3)
                    {
                        throw regenError(rows[r].label ~ ": the bottom and top lips (" ~ mm(p.bottomLip) ~ " + " ~ mm(p.topLip) ~
                                " mm) leave no slot in the " ~ mm(p.pocketH) ~ " mm pocket. Use a smaller lip overhang.");
                    }
                    if (!p.fullRim && p.sideBar > 0.8 * lipZone + 1e-9)
                    {
                        profNotes = append(profNotes, rows[r].label ~ ": side lip length cut from " ~ mm(p.sideBar) ~ " to " ~
                                mm(0.8 * lipZone) ~ " mm to leave corners to notch.");
                        p.sideBar = 0.8 * lipZone;
                    }
                    const endRoom = 2 * (p.mountW / 2 - p.overhang);
                    if (!p.fullRim && p.endBar > 0.8 * endRoom + 1e-9)
                    {
                        profNotes = append(profNotes, rows[r].label ~ ": end lip width cut from " ~ mm(p.endBar) ~ " to " ~
                                mm(0.8 * endRoom) ~ " mm to leave corners to notch.");
                        p.endBar = 0.8 * endRoom;
                    }
                    if (p.tuck && p.snapLip >= p.overhang)
                    {
                        throw regenError(rows[r].label ~ ": the snap side lip should be smaller than the hook side lip (the lip overhang).");
                    }
                    // Lead-in bigger than a chamfered lip: shrink it to 75 % of the smallest one.
                    var limit = min(min(p.lipT, p.tuck ? p.snapLip : p.overhang), p.bottomLip);
                    if (!p.topHook)
                    {
                        limit = min(limit, p.topLip);
                    }
                    if (p.leadIn > 0.75 * limit + 1e-9)
                    {
                        profNotes = append(profNotes, rows[r].label ~ ": lead-in shrunk from " ~ mm(p.leadIn) ~ " to " ~
                                mm(0.75 * limit) ~ " mm to fit the smallest lip.");
                        p.leadIn = 0.75 * limit;
                    }
                }
                profs = append(profs, p);
            }
        }

        // ---------- Bound curves and the shared frame at the hub ----------
        // "across" at the hub sets one consistent direction around the socket
        // for every row, so slot numbering and staggering line up between rows.
        const H = hubPointOf(context, definition.hubPoint);
        const usePlanes = definition.boundSource == BoundSource.PLANES;
        var rawB = [];
        var rawT = [];
        var nB = undefined;
        var nT = undefined;
        var plB = undefined;
        var plT = undefined;
        if (usePlanes)
        {
            if (size(evaluateQuery(context, definition.bottomPlane)) == 0 || size(evaluateQuery(context, definition.topPlane)) == 0)
            {
                throw regenError("Select the bottom and top bound planes.", ["bottomPlane", "topPlane"]);
            }
            plB = evPlane(context, { "face" : definition.bottomPlane });
            plT = evPlane(context, { "face" : definition.topPlane });
            nB = plB.normal;
            if (dot(plT.origin - plB.origin, nB) < 0)
            {
                nB = -nB; // point from the bottom plane toward the top plane
            }
            nT = dot(plT.normal, nB) < 0 ? -plT.normal : plT.normal;
            if (!definition.avoidExisting)
            {
                reportFeatureWarning(context, id, "With planes as bounds, keep \"Avoid existing features\" on, or pods can be built over the hub window.");
            }
        }
        else
        {
            rawB = sampleBound(context, definition.bottomBound, definition.sampleCount, "bottom", "bottomBound");
            rawT = sampleBound(context, definition.topBound, definition.sampleCount, "top", "topBound");
            if (size(rawB) != size(rawT))
            {
                throw regenError("Pick the same number of bottom and top bound pieces (one bottom and one top per side of the cutout).", ["topBound"]);
            }
            var allRawB = [];
            for (var s in rawB)
            {
                allRawB = concatenateArrays([allRawB, s.pts]);
            }
            var allRawT = [];
            for (var s in rawT)
            {
                allRawT = concatenateArrays([allRawT, s.pts]);
            }
            const upBounds = centroidOf(allRawT) - centroidOf(allRawB);
            nB = curvePlane(allRawB).normal;
            if (dot(nB, upBounds) < 0)
            {
                nB = -nB;
            }
            nT = curvePlane(allRawT).normal;
            if (dot(nT, upBounds) < 0)
            {
                nT = -nT;
            }
        }
        if (dot(nB, nT) < 0.2)
        {
            throw regenError("The bottom and top bounds are too far from parallel.", usePlanes ? ["topPlane"] : ["topBound"]);
        }
        const axisG = nB;
        if (!pickedWall(context, definition.wallFaces, shell, axisG, true))
        {
            wall = sideWall(context, shell, axisG, true);
            wallList = evaluateQuery(context, wall);
            const pickMessage = "The picked face isn't the inner wall (a rebuild can move it), so the inner wall was found automatically. Re-pick it to remove this.";
            println(pickMessage);
            reportFeatureWarning(context, id, pickMessage);
        }
        const nInH = wallPoint(context, wall, H).normal * sgn;
        const upH = axisG - nInH * dot(axisG, nInH);
        if (norm(upH) < 1e-9)
        {
            throw regenError("The wall at the hub point is perpendicular to the socket axis, so the direction around the socket can't be set.", ["hubPoint"]);
        }
        const acrossG = normalize(cross(normalize(upH), nInH));

        // The pods go into the cavity, so the build side has to face the wall's
        // middle. After the shell is rebuilt the pick can end up on its outside.
        const wallMid = evApproximateCentroid(context, { "entities" : wall }) / meter;
        const toMid = wallMid - wallPoint(context, wall, H).point;
        var wallNote = "";
        if (dot(toMid - axisG * dot(toMid, axisG), nInH) < 0)
        {
            wallNote = " The picked wall looks like the OUTSIDE of the shell: pick the inner wall face again.";
            println("Check the inner wall pick." ~ wallNote);
        }

        var sh = {
                "id" : id,
                "nInH" : nInH,
                "wall" : wall,
                "shell" : shell,
                "sgn" : sgn,
                "debug" : debug,
                "H" : H,
                "axisG" : axisG,
                "acrossG" : acrossG,
                "sampleCount" : definition.sampleCount,
                "preview" : definition.preview,
                "mirror" : definition.mirrorSides,
                "centreOnGap" : definition.centreOnGap,
                "wallNote" : wallNote,
                // Probing runs thousands of rays, all before any geometry is built, so
                // the face sets are evaluated once here instead of on every ray
                // (re-walking the tangent-connected faces each time was the slow part).
                "probe" : {
                    "on" : definition.avoidExisting,
                    "shellFaces" : qUnion(evaluateQuery(context, qOwnedByBody(shell, EntityType.FACE))),
                    "wall" : qUnion(wallList),
                    "wallList" : wallList,
                    "clr" : definition.avoidExisting ? definition.avoidClearance / meter : 0
                },
                "cloud" : []
            };

        // How far around the socket to keep each section: every row's outer end.
        var reachR = 0;
        for (var p in profs)
        {
            reachR = max(reachR, p.outerEnd + 0.005);
        }
        if (usePlanes)
        {
            // The bound planes' intersection curves with the wall (only used to
            // set the hub line the row heights are measured along).
            rawB = [joinPieces(sectionPieces(context, sh, id + "boundBottom", plB, reachR, "Bottom bound plane").pieces)];
            rawT = [joinPieces(sectionPieces(context, sh, id + "boundTop", plT, reachR, "Top bound plane").pieces)];
        }
        var bounds = buildBounds(rawB, rawT, nB, nT, sh);
        if (definition.squareHeights)
        {
            // Heights, distances and pocket heights measured square to the bound
            // planes instead of along the tapered wall.
            bounds.L = bounds.Lsq;
            bounds.hubH = bounds.hubHsq;
        }
        bounds.planes = usePlanes;
        bounds.reach = reachR;

        // ---------- Plan every row first (no geometry yet) ----------
        // ---------- Row heights (bottom curve distance above the bottom bound) ----------
        var dists = [];
        for (var r = 0; r < size(rows); r += 1)
        {
            const p = profs[r];
            var d = 0;
            if (rows[r].placement == RowPlacement.HUB_CENTRE && rows[r].junctionGap != undefined)
            {
                // EMG pair: this (lower) row's cap ends half the row gap below the hub
                // point; the upper row stacks above it with the full gap, so its floor
                // starts half the gap above the hub point.
                d = bounds.hubH + rows[r].hubHeightOffset / meter - rows[r].junctionGap / 2 - p.capT - p.pocketH;
            }
            else if (rows[r].placement == RowPlacement.HUB_CENTRE)
            {
                // Pocket centred on the hub point (floor and cap are outside the pocket).
                d = bounds.hubH + rows[r].hubHeightOffset / meter - p.pocketH / 2;
            }
            else if (rows[r].placement == RowPlacement.STACK)
            {
                if (r == 0)
                {
                    throw regenError("Row 1 has no row before it to stack on.");
                }
                const q = profs[r - 1];
                d = dists[r - 1] + q.pocketH + q.capT + p.floorT + rows[r].stackGap / meter;
            }
            else
            {
                d = rows[r].distance / meter;
            }
            if (d < -1e-6)
            {
                throw regenError(rows[r].label ~ " would start " ~ mm(-d) ~ " mm below the bottom bound.");
            }
            dists = append(dists, d);
            println(rows[r].label ~ ": bottom curve " ~ mm(d) ~ " mm above the bottom bound, top curve at " ~ mm(d + p.pocketH) ~ " mm.");
        }

        // Outline of everything that interrupts the wall, sampled once, kept only
        // over the rows' height range (plus 8 mm).
        if (sh.probe.on)
        {
            var hMin = inf;
            var hMax = -inf;
            for (var r = 0; r < size(rows); r += 1)
            {
                const lo = rowPlane(bounds, dists[r] - profs[r].floorT);
                const hi = rowPlane(bounds, dists[r] + profs[r].pocketH);
                hMin = min(hMin, dot(lo.origin - H, axisG));
                hMax = max(hMax, dot(hi.origin - H, axisG) + profs[r].capT);
            }
            sh.cloud = obstacleCloud(context, sh.probe.wall, H, axisG, hMin - 0.008, hMax + 0.008);
            println("Obstacle outline: " ~ size(sh.cloud) ~ " points.");
        }

        // EMG pair: one reference curve at the hub point's height (the line between
        // the two rows) is the single source for the centre (the seam), the span and
        // every mount's position. Each mount is then carried up / down the wall onto
        // its own row, whose planes still set its height and shape.
        const refDist = bounds.hubH + rows[1].hubHeightOffset / meter;
        const secRef = rowPlane(bounds, refDist);
        var refPieces = [];
        var refGap = false;
        if (bounds.planes)
        {
            const rs = sectionPieces(context, sh, id + "emgReference", plane(secRef.origin * meter, secRef.normal), bounds.reach,
                "EMG reference curve");
            refPieces = rs.pieces;
            refGap = rs.gap;
        }
        else
        {
            refPieces = piecesOnPlane(bounds, secRef);
        }
        var emgRef = curveFromPieces(sh, refPieces, refGap, secRef.normal);
        var cols = [];
        for (var r in [1, 2])
        {
            const sb = rowPlane(bounds, dists[r]);
            cols = append(cols, {
                        "lo" : { "origin" : sb.origin - sb.normal * profs[r].floorT, "normal" : sb.normal },
                        "hi" : rowPlane(bounds, dists[r] + profs[r].pocketH),
                        "capT" : profs[r].capT,
                        "axis" : sb.normal
                    });
        }
        // Band ends from the mounts' own footprints: each EMG mount is checked
        // only over its own row's height, so an obstacle in one row no longer
        // shortens the band for the other.
        const emgHalfW = profs[1].mountW / 2;
        const emgMountAt = function(rel is number, g is number) returns map
            {
                const r = keepSlot(rows[1].pattern, g) ? 1 : 2;
                const pr = profs[r];
                const rB = rowPlane(bounds, dists[r]);
                const rMid = rowPlane(bounds, dists[r] + pr.pocketH / 2);
                const rT = rowPlane(bounds, dists[r] + pr.pocketH);
                const fr = mountFrame(context, sh.wall, sh.sgn,
                    liftToPlane(context, sh, pointAt(emgRef.poly, emgRef.cum, emgRef.hubS + rel - emgHalfW), rMid, rB.normal),
                    liftToPlane(context, sh, pointAt(emgRef.poly, emgRef.cum, emgRef.hubS + rel + emgHalfW), rMid, rB.normal),
                    rB.normal);
                const rLo = { "origin" : rB.origin - rB.normal * pr.floorT, "normal" : rB.normal };
                return { "f" : fr,
                        "uLo" : dot(linePlane(fr.c, fr.c + fr.up, rLo) - fr.c, fr.up),
                        "uHi" : dot(linePlane(fr.c, fr.c + fr.up, rT) - fr.c, fr.up) + pr.capT };
            };
        // Obstacle probe for the band edges: the wall column at arc length s on the
        // reference curve, over the height of the row mount g sits in (or over both
        // rows when `combined`). k = sample density up the column.
        const emgPoly = emgRef.poly;
        const emgCum = emgRef.cum;
        const emgColAt = function(s is number, g is number, combined is boolean, k is number) returns map
            {
                const c0 = combined ? cols[0] : cols[keepSlot(rows[1].pattern, g) ? 0 : 1];
                const c1 = combined ? cols[1] : c0;
                return rowColumnTrip(context, sh, emgPoly, emgCum, s, c0.lo, c1.hi, c1.capT, c0.axis, k);
            };
        const emgBandAt = function(g is number, combined is boolean) returns map
            {
                const c0 = combined ? cols[0] : cols[keepSlot(rows[1].pattern, g) ? 0 : 1];
                const c1 = combined ? cols[1] : c0;
                return { "lo" : c0.lo, "hi" : c1.hi, "capT" : c1.capT };
            };
        emgRef.ends = fitBandEnds(context, sh, "EMG rows", profs[1], { "poly" : emgPoly, "cum" : emgCum, "axis" : secRef.normal },
            emgRef.hubS, emgRef.segRanges, true, rows[1].mirrorStagger == true, emgMountAt, emgBandAt, emgColAt);
        if (definition.preview)
        {
            drawPolyline(context, emgRef.poly, DebugColor.CYAN);
        }

        var plans = [];
        for (var r = 0; r < size(rows); r += 1)
        {
            plans = append(plans, planRow(context, r, dists[r], rows[r], profs[r], sh, bounds, r >= 1 ? emgRef : undefined));
        }
        var warnings = concatenateArrays([profNotes, insertionWarnings(plans)]);
        // Information only (shown blue, not as a warning).
        var notes = [];
        if (definition.preview)
        {
            var issues = [];
            var nMounts = 0;
            for (var pl in plans)
            {
                issues = concatenateArrays([issues, pl.issues]);
                nMounts += size(pl.mounts);
            }
            for (var w in concatenateArrays([issues, warnings]))
            {
                println("PREVIEW: " ~ w);
            }
            reportFeatureInfo(context, id, "Preview: " ~ nMounts ~ " mounts, " ~ size(issues) ~ " blocked or off the wall (red). " ~
                    "Green = slot, blue = pod with rails, yellow = row curves. Details in the FeatureScript console. " ~
                    "Turn preview off to build.");
            return;
        }
        for (var pl in plans)
        {
            warnings = concatenateArrays([warnings, pl.warnings]);
        }

        // ---------- Build each row ----------
        var podQueries = [];
        var rowHoleIds = [];
        var linerToolQs = [];
        for (var r = 0; r < size(rows); r += 1)
        {
            const res = buildRow(context, id + ("row" ~ r), plans[r], definition, sh);
            podQueries = append(podQueries, res.pods);
            rowHoleIds = append(rowHoleIds, res.holeIds);
            linerToolQs = concatenateArrays([linerToolQs, res.linerTools]);
            warnings = concatenateArrays([warnings, res.warnings]);
        }

        // ---------- Liner windows: merge close ones, then one cut ----------
        if (!debug && definition.addLinerCut && size(linerToolQs) > 0)
        {
            const lw = cutLinerWindows(context, id, definition, plans, linerToolQs);
            warnings = concatenateArrays([warnings, lw.warnings]);
            notes = concatenateArrays([notes, lw.notes]);
        }

        // ---------- Merge ----------
        if (!debug)
        {
            const allPods = qUnion(podQueries);

            if (definition.subtractBandFromLiner)
            {
                var ok = false;
                try silent
                {
                    opBoolean(context, id + "linerSubtractPods", {
                                "tools" : allPods,
                                "targets" : definition.liner,
                                "operationType" : BooleanOperationType.SUBTRACTION,
                                "keepTools" : true
                            });
                    ok = true;
                }
                if (!ok)
                {
                    warnings = append(warnings, "Could not subtract the pods from the liner.");
                }
            }

            if (definition.mergeIntoShell)
            {
                // Shell listed first so the merged body keeps the shell's identity.
                opBoolean(context, id + "merge", {
                            "tools" : qUnion([shell, allPods]),
                            "operationType" : BooleanOperationType.UNION
                        });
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

            // Fillets, per section (each row uses its section's settings).
            for (var r = 0; r < size(rows); r += 1)
            {
                if (rows[r].addFillets != true)
                {
                    continue;
                }
                const armEdges = findArmContactEdges(context, id + ("row" ~ r), wall, [plans[r].depth]);
                warnings = concatenateArrays([warnings,
                            filletWithFallback(context, id + ("filletArm" ~ r), armEdges, rows[r].armFilletRadius, rows[r].label ~ " arm-contact")]);
                if (size(rowHoleIds[r]) > 0)
                {
                    const holeEdges = findHoleEdges(context, rowHoleIds[r]);
                    warnings = concatenateArrays([warnings,
                                filletWithFallback(context, id + ("filletHoles" ~ r), holeEdges, rows[r].holeFilletRadius, rows[r].label ~ " wiring hole")]);
                }
            }
        }

        // Notes are just information (blue). If there are real warnings too,
        // everything goes in the one warning.
        var warnText = "";
        for (var w in warnings)
        {
            warnText = warnText == "" ? w : warnText ~ " " ~ w;
        }
        var noteText = "";
        for (var w in notes)
        {
            noteText = noteText == "" ? w : noteText ~ " " ~ w;
        }
        if (warnText != "")
        {
            reportFeatureWarning(context, id, noteText == "" ? warnText : warnText ~ " " ~ noteText);
        }
        else if (noteText != "")
        {
            reportFeatureInfo(context, id, noteText);
        }
    });

// =====================================================================
// Row setup
// =====================================================================

// Collects one section's settings ("haptic", "emg") into a row map with
// plain keys (pocketHeight, innerEnd, ...). Hidden settings simply aren't there.
function rowFrom(definition is map, prefix is string) returns map
{
    const keys = [
            ["Placement", "placement"],
            ["Distance", "distance"],
            ["HubHeightOffset", "hubHeightOffset"],
            ["StackGap", "stackGap"],
            ["Pattern", "pattern"],
            ["CopyPrevious", "copyPrevious"],
            ["PocketHeight", "pocketHeight"],
            ["SlotsPerSide", "slotsPerSide"],
            ["InnerEnd", "innerEnd"],
            ["OuterEnd", "outerEnd"],
            ["MountWidth", "mountWidth"],
            ["Backing", "backing"],
            ["LipThickness", "lipThickness"],
            ["LipOverhang", "lipOverhang"],
            ["BottomLipOverhang", "bottomLipOverhang"],
            ["FloorThickness", "floorThickness"],
            ["PodRailWidth", "podRailWidth"],
            ["MountStyle", "mountStyle"],
            ["CapThickness", "capThickness"],
            ["SideCutLength", "sideCutLength"],
            ["FullRim", "fullRim"],
            ["PressFitType", "pressFitType"],
            ["TopCornerCut", "topCornerCut"],
            ["TopHook", "topHook"],
            ["SideBar", "sideBar"],
            ["EndBar", "endBar"],
            ["LeadIn", "leadIn"],
            ["SideCutOffset", "sideCutOffset"],
            ["SideCutWidth", "sideCutWidth"],
            ["LinerTopMargin", "linerTopMargin"],
            ["AddHoles", "addHoles"],
            ["HoleWidth", "holeWidth"],
            ["HoleLength", "holeLength"],
            ["CenterHole", "centerHole"],
            ["HoleFloorDistance", "holeFloorDistance"],
            ["HoleDepth", "holeDepth"],
            ["AddFillets", "addFillets"],
            ["ArmFilletRadius", "armFilletRadius"],
            ["HoleFilletRadius", "holeFilletRadius"]
        ];
    var row = { "copyPrevious" : false };
    for (var k in keys)
    {
        const v = definition[prefix ~ k[0]];
        if (v != undefined)
        {
            row[k[1]] = v;
        }
    }
    return row;
}

function readProfile(row is map) returns map
{
    // One lip overhang (o) on every side, except: slide in has its own bottom lip,
    // and the top hook has its own top lip plus cutouts at the two top corners.
    const pf = row.mountStyle == MountStyle.PRESS_FIT;
    const o = row.lipOverhang / meter;
    const topHook = pf && row.pressFitType == PressFitType.TOP_HOOK;
    var p = {
        "pocketH" : row.pocketHeight / meter,
        "topHook" : topHook,
        "slotsPerSide" : row.slotsPerSide,
        "innerEnd" : row.innerEnd / meter,
        "outerEnd" : row.outerEnd / meter,
        "mountW" : row.mountWidth / meter,
        "backing" : row.backing / meter,
        "lipT" : row.lipThickness / meter,
        "overhang" : row.lipOverhang / meter,
        "bottomLip" : row.mountStyle == MountStyle.SLIDE_IN ? row.bottomLipOverhang / meter : o,
        "floorT" : row.floorThickness / meter,
        // bendIn = capped at both ends (bend in and press fit); sideCuts = bend in only.
        "bendIn" : row.mountStyle == MountStyle.BEND_IN || row.mountStyle == MountStyle.PRESS_FIT,
        "sideCuts" : row.mountStyle == MountStyle.BEND_IN,
        "pressFit" : row.mountStyle == MountStyle.PRESS_FIT,
        "fullRim" : topHook || (pf && row.fullRim == true),
        "topCornerCut" : topHook ? row.topCornerCut / meter : 0,
        "tuck" : false,
        "hookAway" : true,
        "snapLip" : 0,
        "sideBar" : (pf && !topHook && row.fullRim != true) ? row.sideBar / meter : 0,
        "endBar" : (pf && !topHook && row.fullRim != true) ? row.endBar / meter : 0,
        "leadIn" : row.mountStyle == MountStyle.PRESS_FIT ? row.leadIn / meter : 0,
        "capT" : row.mountStyle != MountStyle.SLIDE_IN ? row.capThickness / meter : 0,
        "topLip" : topHook ? row.topHook / meter : (row.mountStyle == MountStyle.SLIDE_IN ? 0 : o),
        "cutLen" : row.mountStyle == MountStyle.BEND_IN ? row.sideCutLength / meter : 0,
        "cutOff" : row.mountStyle == MountStyle.BEND_IN ? row.sideCutOffset / meter : 0,
        "cutW" : row.mountStyle == MountStyle.BEND_IN ? row.sideCutWidth / meter : 0,
        "linerTopMargin" : row.linerTopMargin / meter,
        "railW" : row.podRailWidth / meter,
        "addHoles" : row.addHoles
    };
    if (row.addHoles)
    {
        p.holeW = row.holeWidth / meter;
        p.holeL = row.holeLength / meter;
        p.centerHole = row.centerHole;
        p.holeFloorDist = row.centerHole ? 0 : row.holeFloorDistance / meter;
        p.holeDepth = row.holeDepth;
    }
    return p;
}

function hubPointOf(context is Context, q is Query) returns Vector
{
    if (size(evaluateQuery(context, q)) == 0)
    {
        throw regenError("Select the hub centre point (mate connector or vertex).", ["hubPoint"]);
    }
    if (size(evaluateQuery(context, qBodyType(q, BodyType.MATE_CONNECTOR))) > 0)
    {
        return evMateConnector(context, { "mateConnector" : q }).origin / meter;
    }
    return evVertexPoint(context, { "vertex" : q }) / meter;
}

// =====================================================================
// Bounds from planes
// =====================================================================

// The wall's section by a plane, around the hub, from a real intersection curve
// (opIntersectFaces with a temporary plane; both are deleted again). The
// intersection edges are joined end to end into chains, and the band follows
// those chains out from the hub:
// - If the hub sits on the wall at this height, one piece runs through it.
// - If the hub sits in a gap (the hub window), each side starts at the chain end
//   nearest the hub on that side; the gap between them is bridged.
// Each side runs until its chain ends (e.g. at the BOA slot) or it has gone
// `reach` along the curve. Returns the pieces, - side first.
function sectionPieces(context is Context, sh is map, opId is Id, pl is Plane, reach is number, label is string) returns map
{
    opPlane(context, opId + "plane", { "plane" : pl, "width" : 1 * meter, "height" : 1 * meter });
    var edges = [];
    try silent
    {
        opIntersectFaces(context, opId + "cut", {
                    "tools" : qCreatedBy(opId + "plane", EntityType.FACE),
                    "targets" : sh.wall
                });
        edges = evaluateQuery(context, qCreatedBy(opId + "cut", EntityType.EDGE));
    }
    var lines = [];
    for (var e in edges)
    {
        const len = evLength(context, { "entities" : e }) / meter;
        lines = append(lines, sampleCurve(context, e, min(600, max(12, ceil(len / 0.0015)))).pts);
    }
    opDeleteBodies(context, opId + "del", {
                "entities" : qUnion([qCreatedBy(opId + "plane", EntityType.BODY), qCreatedBy(opId + "cut", EntityType.BODY)])
            });
    if (size(lines) == 0)
    {
        throw regenError(label ~ ": its plane doesn't cross the selected wall faces.");
    }

    const chains = chainPolylines(lines);
    const nrm = pl.normal;

    // The gap nearest the hub (the seam, or the hub window): a pair of chain ends
    // close together whose midpoint is nearest the hub's line along the socket axis.
    var ends = [];
    for (var ci = 0; ci < size(chains); ci += 1)
    {
        const ch = chains[ci];
        if (norm(ch[0] - ch[size(ch) - 1]) >= 2e-5)
        {
            ends = append(ends, { "ci" : ci, "which" : 0, "p" : ch[0] });
            ends = append(ends, { "ci" : ci, "which" : 1, "p" : ch[size(ch) - 1] });
        }
    }
    var gapBest = undefined;
    for (var i = 0; i < size(ends); i += 1)
    {
        for (var j = i + 1; j < size(ends); j += 1)
        {
            if (norm(ends[i].p - ends[j].p) > 0.12)
            {
                continue;
            }
            const m = (ends[i].p + ends[j].p) / 2;
            const v = m - sh.H;
            const d = norm(v - nrm * dot(v, nrm));
            if (gapBest == undefined || d < gapBest.d)
            {
                gapBest = { "a" : ends[i], "b" : ends[j], "m" : m, "d" : d };
            }
        }
    }

    // The wall point nearest the hub. When it's at the end of a chain the hub is
    // over a gap too, however far off the wall the hub point itself is.
    var best = undefined;
    var lengths = "";
    for (var ci = 0; ci < size(chains); ci += 1)
    {
        const cumc = cumulative(chains[ci]);
        const len = cumc[size(cumc) - 1];
        lengths = lengths ~ (ci == 0 ? "" : ", ") ~ mm(len);
        const c = closestToAxisLineD(chains[ci], cumc, sh.H, nrm);
        if (best == undefined || c.dist < best.dist)
        {
            const closed = norm(chains[ci][0] - chains[ci][size(chains[ci]) - 1]) < 2e-5;
            best = { "ci" : ci, "s" : c.s, "dist" : c.dist, "toEnd" : closed ? inf : min(c.s, len - c.s) };
        }
    }
    const overGap = gapBest != undefined && (gapBest.d < 0.04 || best.toEnd < 0.005);
    println(label ~ ": wall pieces " ~ lengths ~ " mm long, hub point " ~ mm(best.dist) ~ " mm from the wall" ~
            (overGap ? ", over a " ~ mm(norm(gapBest.a.p - gapBest.b.p)) ~ " mm gap." : ", not over a gap."));

    var pieces = [];
    var gap = false;
    if (overGap)
    {
        // Hub over a gap: one piece each side, walking away from the gap's two ends.
        gap = true;
        const sameChain = gapBest.a.ci == gapBest.b.ci;
        var byside = [undefined, undefined];
        for (var e in [gapBest.a, gapBest.b])
        {
            byside[dot(e.p - gapBest.m, sh.acrossG) < 0 ? 0 : 1] = e;
        }
        if (byside[0] == undefined || byside[1] == undefined)
        {
            byside = [gapBest.a, gapBest.b];
        }
        for (var si = 0; si < 2; si += 1)
        {
            const e = byside[si];
            var ch = chains[e.ci];
            if (e.which == 1)
            {
                ch = reversed(ch); // now starts at the gap
            }
            const cum = cumulative(ch);
            const total = cum[size(cum) - 1];
            // If both gap ends are on one chain (a ring cut once), each side gets half of it.
            var pts = subPolyline(ch, cum, 0, min(sameChain ? total / 2 : total, reach));
            if (si == 0)
            {
                pts = reversed(pts);
            }
            pieces = append(pieces, withTangents(pts));
        }
    }
    else
    {
        // No gap at the hub: one piece through the point nearest the hub.
        var ch = chains[best.ci];
        var cum = cumulative(ch);
        var total = cum[size(cum) - 1];
        var s0 = best.s;
        var half = reach;
        if (norm(ch[0] - ch[size(ch) - 1]) < 2e-5)
        {
            // Closed loop: go round twice so both sides have room, at most half the loop each.
            ch = concatenateArrays([ch, subArray(ch, 1, size(ch))]);
            s0 = best.s + total;
            half = min(reach, total / 2);
            cum = cumulative(ch);
            total = cum[size(cum) - 1];
        }
        var pts = subPolyline(ch, cum, max(0, s0 - half), min(total, s0 + half));
        if (dot(pointAt(ch, cum, min(total, s0 + 0.001)) - pointAt(ch, cum, max(0, s0 - 0.001)), sh.acrossG) < 0)
        {
            pts = reversed(pts);
        }
        pieces = [withTangents(pts)];
    }
    return { "pieces" : pieces, "gap" : gap };
}

// Joins polylines whose ends meet into longer chains (edge order and direction
// from the intersection don't matter).
function chainPolylines(lines is array) returns array
{
    const tol = 2e-5;
    var left = lines;
    var chains = [];
    while (size(left) > 0)
    {
        var ch = left[0];
        left = subArray(left, 1, size(left));
        var grew = true;
        while (grew)
        {
            grew = false;
            for (var i = 0; i < size(left); i += 1)
            {
                const L = left[i];
                const n = size(L);
                const a = L[0];
                const b = L[n - 1];
                const s0 = ch[0];
                const e0 = ch[size(ch) - 1];
                var joined = undefined;
                if (norm(a - e0) < tol)
                {
                    joined = concatenateArrays([ch, subArray(L, 1, n)]);
                }
                else if (norm(b - e0) < tol)
                {
                    joined = concatenateArrays([ch, subArray(reversed(L), 1, n)]);
                }
                else if (norm(b - s0) < tol)
                {
                    joined = concatenateArrays([subArray(L, 0, n - 1), ch]);
                }
                else if (norm(a - s0) < tol)
                {
                    joined = concatenateArrays([subArray(reversed(L), 0, n - 1), ch]);
                }
                if (joined != undefined)
                {
                    ch = joined;
                    left = concatenateArrays([subArray(left, 0, i), subArray(left, i + 1, size(left))]);
                    grew = true;
                    break;
                }
            }
        }
        chains = append(chains, ch);
    }
    return chains;
}

function reversed(arr is array) returns array
{
    var out = [];
    for (var i = size(arr) - 1; i >= 0; i -= 1)
    {
        out = append(out, arr[i]);
    }
    return out;
}

// The part of a polyline between arc lengths s0 and s1 (s0 <= s1).
function subPolyline(pts is array, cum is array, s0 is number, s1 is number) returns array
{
    var out = [pointAt(pts, cum, s0)];
    for (var i = 0; i < size(pts); i += 1)
    {
        if (cum[i] > s0 + 1e-9 && cum[i] < s1 - 1e-9)
        {
            out = append(out, pts[i]);
        }
    }
    return append(out, pointAt(pts, cum, s1));
}

// Like closestToAxisLine, but also returns how far off the line that point is.
function closestToAxisLineD(poly is array, cum is array, H is Vector, axis is Vector) returns map
{
    var best = inf;
    var bestS = 0;
    for (var i = 0; i < size(poly) - 1; i += 1)
    {
        const A = poly[i] - H;
        const B = poly[i + 1] - H;
        const a = A - axis * dot(A, axis);
        const b = B - axis * dot(B, axis);
        const d = b - a;
        const dd = dot(d, d);
        var u = dd > 1e-20 ? -dot(a, d) / dd : 0;
        u = min(1, max(0, u));
        const dist = norm(a + d * u);
        if (dist < best)
        {
            best = dist;
            bestS = cum[i] + (cum[i + 1] - cum[i]) * u;
        }
    }
    return { "s" : bestS, "dist" : best };
}

function withTangents(pts is array) returns map
{
    var tans = [];
    for (var i = 0; i < size(pts); i += 1)
    {
        const a = pts[i == 0 ? 0 : i - 1];
        const b = pts[i == size(pts) - 1 ? i : i + 1];
        tans = append(tans, norm(b - a) > 1e-12 ? normalize(b - a) : vector(1, 0, 0));
    }
    return { "pts" : pts, "tans" : tans };
}

// Pieces joined into one polyline (gaps become straight jumps).
function joinPieces(pieces is array) returns map
{
    var pts = [];
    for (var pc in pieces)
    {
        pts = concatenateArrays([pts, pc.pts]);
    }
    return withTangents(pts);
}

function sampleBound(context is Context, q is Query, n is number, label is string, param is string) returns array
{
    const edges = evaluateQuery(context, q);
    if (size(edges) == 0)
    {
        throw regenError("Select the " ~ label ~ " bound curve piece(s).", [param]);
    }
    var out = [];
    for (var e in edges)
    {
        out = append(out, sampleCurve(context, e, n));
    }
    return out;
}

// Points every sampled piece the same way around the socket and sorts them in that order.
function orderPieces(samples is array, sh is map) returns array
{
    var list = [];
    for (var s in samples)
    {
        const last = size(s.pts) - 1;
        if (dot(s.pts[last] - s.pts[0], sh.acrossG) < 0)
        {
            s = reverseSamples(s);
        }
        s.key = dot(centroidOf(s.pts) - sh.H, sh.acrossG);
        list = append(list, s);
    }
    return sort(list, function(a, b)
        {
            return a.key - b.key;
        });
}

// Pairs the bound pieces, matches their points by arc length, and finds the
// bottom-to-top wall line at the hub that row distances are measured along.
function buildBounds(rawB is array, rawT is array, nB is Vector, nT is Vector, sh is map) returns map
{
    const bots = orderPieces(rawB, sh);
    const tops = orderPieces(rawT, sh);
    var pairs = [];
    var polyB = [];
    var polyT = [];
    for (var k = 0; k < size(bots); k += 1)
    {
        const b = resampleByArcLength(bots[k].pts, sh.sampleCount);
        const t = resampleByArcLength(tops[k].pts, sh.sampleCount);
        pairs = append(pairs, { "b" : b, "t" : t });
        polyB = concatenateArrays([polyB, b]);
        polyT = concatenateArrays([polyT, t]);
    }
    const cumB = cumulative(polyB);
    const cumT = cumulative(polyT);
    const Pb = pointAt(polyB, cumB, closestToAxisLine(polyB, cumB, sh.H, nB));
    const Pt = pointAt(polyT, cumT, closestToAxisLine(polyT, cumT, sh.H, nB));
    const L = norm(Pt - Pb);
    // Hub point's height on the same bottom-to-top line the row distances use.
    const hubH = dot(sh.H - Pb, (Pt - Pb) / L);
    // The same, measured square to the bottom bound plane (how Onshape's measure
    // tool reads the distance between two flat faces).
    const Lsq = dot(Pt - Pb, nB);
    const hubHsq = dot(sh.H - Pb, nB);
    return { "pairs" : pairs, "Pb" : Pb, "Pt" : Pt, "nB" : nB, "nT" : nT, "L" : L, "hubH" : hubH, "Lsq" : Lsq, "hubHsq" : hubHsq };
}

// Slides points along `dir` onto a section plane (used to draw / place a row's
// bottom and top curves from its mid section).
function projectToPlane(pts is array, sec is map, dir is Vector) returns array
{
    var out = [];
    for (var p in pts)
    {
        out = append(out, linePlane(p, p + dir, sec));
    }
    return out;
}

function cumulative(poly is array) returns array
{
    var cum = [0];
    for (var i = 0; i < size(poly) - 1; i += 1)
    {
        cum = append(cum, cum[i] + norm(poly[i + 1] - poly[i]));
    }
    return cum;
}

// Section plane `dist` up the wall from the bottom bound (measured at the hub).
// Its tilt blends from the bottom bound plane to the top bound plane.
function rowPlane(bounds is map, dist is number) returns map
{
    const f = dist / bounds.L;
    return {
            "origin" : bounds.Pb + (bounds.Pt - bounds.Pb) * f,
            "normal" : normalize(bounds.nB * (1 - f) + bounds.nT * f)
        };
}

// The row curve on a section plane: each matched bottom/top bound point pair
// is joined by a line up the wall, and that line is cut by the plane.
function piecesOnPlane(bounds is map, sec is map) returns array
{
    var out = [];
    for (var pr in bounds.pairs)
    {
        var pts = [];
        for (var i = 0; i < size(pr.b); i += 1)
        {
            pts = append(pts, linePlane(pr.b[i], pr.t[i], sec));
        }
        out = append(out, { "pts" : pts });
    }
    return out;
}

function mm(x is number) returns string
{
    return toString(roundToPrecision(x * 1000, 1));
}

// Works out every mount of one row: positions, frames, pod extents. No geometry is made here.
// ref: for the EMG rows, the shared reference curve (at the hub point's height)
// that sets the centre, the span and every mount's position; undefined otherwise.
function planRow(context is Context, r is number, dist is number, row is map, prof is map, sh is map, bounds is map, ref) returns map
{
    const label = row.label;
    if (dist + prof.pocketH > bounds.L + 1e-6)
    {
        throw regenError(label ~ ": its top (" ~ mm(dist + prof.pocketH) ~ " mm above the bottom bound) is past the top bound (" ~
                mm(bounds.L) ~ " mm at the hub).");
    }

    // ---------- Row curves interpolated between the bounds ----------
    const secB = rowPlane(bounds, dist);
    const secT = rowPlane(bounds, dist + prof.pocketH);
    var bots = [];
    var tops = [];
    var centreOnGap = false;
    if (bounds.planes)
    {
        // Planes: cut the wall at this row's own height, so the row ends where
        // the wall actually ends at that height (not where the bound planes do).
        // A plane at the row's mid height (tilt blended between the bound planes),
        // cut through the wall with a real intersection curve.
        const secM = rowPlane(bounds, dist + prof.pocketH / 2);
        const sec = sectionPieces(context, sh, sh.id + ("section" ~ r), plane(secM.origin * meter, secM.normal), bounds.reach, label);
        centreOnGap = sec.gap && size(sec.pieces) == 2 && sh.centreOnGap;
        for (var pc in sec.pieces)
        {
            bots = append(bots, { "pts" : projectToPlane(pc.pts, secB, secM.normal) });
            tops = append(tops, { "pts" : projectToPlane(pc.pts, secT, secM.normal) });
        }
    }
    else
    {
        bots = piecesOnPlane(bounds, secB);
        tops = piecesOnPlane(bounds, secT);
    }

    var allB = [];
    for (var s in bots)
    {
        allB = concatenateArrays([allB, s.pts]);
    }
    var allT = [];
    for (var s in tops)
    {
        allT = concatenateArrays([allT, s.pts]);
    }

    // ---------- Mid curve over all pieces, bridged straight over gaps ----------
    var poly = [];
    var segIdx = [];
    for (var k = 0; k < size(bots); k += 1)
    {
        const m = midCurve(bots[k].pts, tops[k].pts, sh.sampleCount);
        const first = size(poly);
        poly = concatenateArrays([poly, m]);
        segIdx = append(segIdx, [first, size(poly) - 1]);
    }
    var cum = [0];
    for (var i = 0; i < size(poly) - 1; i += 1)
    {
        cum = append(cum, cum[i] + norm(poly[i + 1] - poly[i]));
    }
    var segRanges = [];
    for (var se in segIdx)
    {
        segRanges = append(segRanges, [cum[se[0]], cum[se[1]]]);
    }

    // Layout centre: the middle of the gap the hub sits over (the seam), or the
    // hub point itself.
    const hubS = centreOnGap ? (segRanges[0][1] + segRanges[1][0]) / 2 : closestToAxisLine(poly, cum, sh.H, secB.normal);

    // ---------- Slot positions ----------
    const halfW = prof.mountW / 2;
    const reach = halfW + prof.railW;
    // Each side of the hub: gap, mount, gap, ..., mount, gap from the inner end to
    // the outer end, all gaps equal (measured along the row's mid curve). Staggered
    // rows share this sequence and take alternate slots.
    const N = prof.slotsPerSide;
    const secBandBottomEarly = { "origin" : secB.origin - secB.normal * prof.floorT, "normal" : secB.normal };
    // ---------- Each side's clear band: inner end (window edge) to outer end ----------
    var ends = [];
    if (ref != undefined)
    {
        // EMG rows: the span comes from the shared reference curve.
        ends = ref.ends;
    }
    else
    {
        const rowMountAt = function(rel is number, g is number) returns map
            {
                const sm = hubS + rel;
                const fr = mountFrame(context, sh.wall, sh.sgn, pointAt(poly, cum, sm - halfW), pointAt(poly, cum, sm + halfW),
                    secB.normal);
                return { "f" : fr,
                        "uLo" : dot(linePlane(fr.c, fr.c + fr.up, secBandBottomEarly) - fr.c, fr.up),
                        "uHi" : dot(linePlane(fr.c, fr.c + fr.up, secT) - fr.c, fr.up) + prof.capT };
            };
        const rowColAt = function(s is number, g is number, combined is boolean, k is number) returns map
            {
                return rowColumnTrip(context, sh, poly, cum, s, secBandBottomEarly, secT, prof.capT, secB.normal, k);
            };
        const rowBandAt = function(g is number, combined is boolean) returns map
            {
                return { "lo" : secBandBottomEarly, "hi" : secT, "capT" : prof.capT };
            };
        ends = fitBandEnds(context, sh, label, prof, { "poly" : poly, "cum" : cum, "axis" : secB.normal }, hubS, segRanges,
            row.pattern != SlotPattern.ALL, row.mirrorStagger == true, rowMountAt, rowBandAt, rowColAt);
    }

    // ---------- Slots ----------
    var slots = [];
    for (var si = 0; si < 2; si += 1)
    {
        const side = si == 0 ? -1 : 1;
        const sideName = ends[si].name;
        // Pods (slot + both rails) with equal gaps between pod walls and to each
        // side's own obstacle edges.
        const lay = layoutOffsets(prof, ends[si].inner, ends[si].outer, sh.probe.clr, row.pattern != SlotPattern.ALL);
        if (lay == undefined)
        {
            throw regenError(label ~ ", " ~ sideName ~ " of the hub: " ~ N ~ " pods (" ~ mm(prof.mountW + 2 * prof.railW) ~
                    " mm each with rails) don't fit with at least " ~ mm(sh.probe.clr) ~ " mm gaps in " ~
                    mm(max(0, ends[si].outer - ends[si].inner)) ~ " mm of clear wall (" ~ mm(ends[si].inner) ~ " to " ~
                    mm(ends[si].outer) ~ " mm from the hub). Use fewer or narrower mounts.");
        }
        const offs = lay.offs;
        for (var i = 0; i < N; i += 1)
        {
            // g numbers the slots in order across the hub: L_N ... L1 R1 ... R_N = 0 .. 2N-1
            // Mirrored: both sides count out from the hub the same way, so they start in the same row.
            const g = row.mirrorStagger == true ? i : (side < 0 ? N - 1 - i : N + i);
            if (keepSlot(row.pattern, g))
            {
                slots = append(slots, { "rel" : side * offs[i] });
            }
        }
    }
    slots = sort(slots, function(a, b)
        {
            return a.rel - b.rel;
        });
    if (size(slots) == 0)
    {
        throw regenError(label ~ ": the mount pattern leaves no mounts.");
    }

    const secBandBottom = { "origin" : secB.origin - secB.normal * prof.floorT, "normal" : secB.normal };
    var rowWarnings = [];
    var issues = [];
    if (sh.preview)
    {
        for (var pc in concatenateArrays([bots, tops]))
        {
            drawPolyline(context, pc.pts, DebugColor.YELLOW);
        }
    }
    var mounts = [];
    for (var k = 0; k < size(slots); k += 1)
    {
        const rel = slots[k].rel;
        const s = hubS + rel;
        if (k > 0 && rel - slots[k - 1].rel < prof.mountW - 1e-9)
        {
            throw regenError(label ~ ": the mounts at " ~ mm(slots[k - 1].rel) ~ " and " ~ mm(rel) ~
                    " mm from the hub overlap. Move the inner / outer ends apart or use fewer mounts.");
        }
        var f = undefined;
        var before = -reach;
        var after = reach;
        if (ref != undefined)
        {
            // Position on the reference curve, carried straight up / down the wall to
            // this row's mid height. The pod's own shape still uses this row's planes.
            const secMid = rowPlane(bounds, dist + prof.pocketH / 2);
            f = mountFrame(context, sh.wall, sh.sgn,
                liftToPlane(context, sh, pointAt(ref.poly, ref.cum, ref.hubS + rel - halfW), secMid, secB.normal),
                liftToPlane(context, sh, pointAt(ref.poly, ref.cum, ref.hubS + rel + halfW), secMid, secB.normal), secB.normal);
        }
        else
        {
        var seg = -1;
        for (var j = 0; j < size(segRanges); j += 1)
        {
            if (s - halfW >= segRanges[j][0] - 1e-9 && s + halfW <= segRanges[j][1] + 1e-9)
            {
                seg = j;
            }
        }
        if (seg < 0 && sh.preview)
        {
            issues = append(issues, label ~ ": the mount at " ~ mm(rel) ~ " mm runs off the end of the band (past the reach or a curve end).");
            continue;
        }
        if (seg < 0)
        {
            throw regenError(label ~ ": the mount at " ~ mm(rel) ~
                    " mm from the hub runs off its curve piece (into the cutout or past an end). Adjust the inner / outer ends or the mounts per side.");
        }
        f = mountFrame(context, sh.wall, sh.sgn, pointAt(poly, cum, s - halfW), pointAt(poly, cum, s + halfW), secB.normal);
        // Pod sides: rail width past each slot side, clipped at the end of the curve piece.
        before = max(-reach, segRanges[seg][0] - s);
        after = min(reach, segRanges[seg][1] - s);
        }
        // The pocket's ends for this mount: square to its slot (straight up the wall
        // here) and exactly the pocket height apart, so a straight insert fits.
        const secs = mountSections(f, linePlane(f.c, f.c + f.up, secB), prof);
        const pocketH = prof.pocketH;
        if (prof.sideCuts && prof.cutOff + prof.cutLen > pocketH)
        {
            rowWarnings = append(rowWarnings, label ~ ": the side cutout at the mount at " ~ mm(rel) ~
                    " mm runs past the top curve, so it also cuts the top lip / cap there.");
        }
        if (prof.bottomLip + prof.topLip >= pocketH)
        {
            throw regenError(label ~ ": the bottom lip overhang (plus top lip) closes the slot at the mount at " ~ mm(rel) ~ " mm.");
        }

        // Clip against what's already on the shell (window, its corners, hub pods, holes).
        const pr = sh.probe;
        // EMG rows check along the shared reference curve, the same way their band
        // ends were found, so the two checks can't disagree.
        const refInfo = ref == undefined ? undefined :
            { "ref" : ref, "rel" : rel, "secLo" : secBandBottom, "secT" : secT, "capT" : prof.capT, "axis" : secB.normal };
        // Mounts and their rails are laid out inside the band that was already
        // probed clear (window edge to first obstacle), so they're only probed
        // again in preview, where the drawing shows anything that slipped between
        // the band's samples.
        if (pr.on && sh.preview)
        {
            const uLo = dot(linePlane(f.c, f.c + f.up, secBandBottom) - f.c, f.up) - pr.clr;
            const uHi = dot(linePlane(f.c, f.c + f.up, secT) - f.c, f.up) + prof.capT + pr.clr;
            var slotBlocked = false;
            for (var a in [-halfW, -halfW / 2, 0, halfW / 2, halfW])
            {
                const cb = slotColumn(context, sh, f, a, uLo, uHi, refInfo);
                if (cb.blocked && sh.preview)
                {
                    drawBox(context, f, -halfW, halfW, uLo, uHi, DebugColor.RED);
                    addDebugPoint(context, cb.p * meter, DebugColor.RED);
                    issues = append(issues, label ~ ": the slot at " ~ mm(rel) ~ " mm is blocked " ~ mm(a) ~ " mm across, " ~
                            mm(cb.u) ~ " mm up from its centre: " ~ cb.why ~ ".");
                    slotBlocked = true;
                    break;
                }
                if (cb.blocked)
                {
                    // Show where it tripped: the slot outline in red, the bad probe point in red.
                    for (var e in [[-halfW, uLo, halfW, uLo], [halfW, uLo, halfW, uHi], [halfW, uHi, -halfW, uHi], [-halfW, uHi, -halfW, uLo]])
                    {
                        addDebugLine(context, (f.c + f.across * e[0] + f.up * e[1]) * meter,
                            (f.c + f.across * e[2] + f.up * e[3]) * meter, DebugColor.RED);
                    }
                    addDebugPoint(context, cb.p * meter, DebugColor.RED);
                    throw regenError(label ~ ": the slot at " ~ mm(rel) ~ " mm from the hub is blocked " ~ mm(a) ~
                            " mm across and " ~ mm(cb.u) ~ " mm up from its centre: " ~ cb.why ~
                            ". Slot outline and the blocked point are shown in red.");
                }
            }
            if (slotBlocked)
            {
                continue;
            }
            before = -clearExtent(context, sh, f, -1, halfW, -before, uLo, uHi, refInfo);
            after = clearExtent(context, sh, f, 1, halfW, after, uLo, uHi, refInfo);
            const thin = min(-before, after) - halfW;
            if (thin < prof.railW - 1e-6)
            {
                rowWarnings = append(rowWarnings, label ~ ": the mount at " ~ mm(rel) ~ " mm has a rail cut down to " ~
                        mm(thin) ~ " mm to clear an existing feature.");
            }
        }

        if (sh.preview)
        {
            const lo = dot(linePlane(f.c, f.c + f.up, secBandBottom) - f.c, f.up);
            const hi = dot(linePlane(f.c, f.c + f.up, secT) - f.c, f.up) + prof.capT;
            drawBox(context, f, before, after, lo, hi, DebugColor.BLUE);
            drawBox(context, f, -halfW, halfW, dot(linePlane(f.c, f.c + f.up, secB) - f.c, f.up),
                dot(linePlane(f.c, f.c + f.up, secT) - f.c, f.up), DebugColor.GREEN);
        }
        mounts = append(mounts, { "rel" : rel, "frame" : f, "before" : before, "after" : after, "secs" : secs });
    }

    const botAx = dot(centroidOf(allB), sh.axisG);
    const topAx = dot(centroidOf(allT), sh.axisG);
    return {
            "label" : label,
            "prof" : prof,
            "halfW" : halfW,
            "depth" : prof.backing + prof.lipT,
            "secB" : secB,
            "secT" : secT,
            "secBandBottom" : secBandBottom,
            "warnings" : rowWarnings,
            "issues" : issues,
            "secOpenBottom" : { "origin" : secB.origin + secB.normal * prof.bottomLip, "normal" : secB.normal },
            "secAbove" : { "origin" : secT.origin + secT.normal * TOP_MARGIN, "normal" : secT.normal },
            // Pod top: top curve (slide in) or top of the cap (bend in).
            "secPodTop" : { "origin" : secT.origin + secT.normal * prof.capT, "normal" : secT.normal },
            // Slide in: channel and opening run out past the top. Bend in: channel stops at
            // the top curve under the cap, and the opening stops a top lip below it.
            "secChannelTop" : prof.bendIn ? secT : { "origin" : secT.origin + secT.normal * TOP_MARGIN, "normal" : secT.normal },
            "secOpenTop" : prof.bendIn ? { "origin" : secT.origin - secT.normal * prof.topLip, "normal" : secT.normal } :
                { "origin" : secT.origin + secT.normal * TOP_MARGIN, "normal" : secT.normal },
            "secCutLo" : { "origin" : secB.origin + secB.normal * prof.cutOff, "normal" : secB.normal },
            "secCutHi" : { "origin" : secB.origin + secB.normal * (prof.cutOff + prof.cutLen), "normal" : secB.normal },
            "mounts" : mounts,
            "botAx" : botAx,
            "topAx" : topAx,
            "floorAx" : botAx - prof.floorT
        };
}

// A mount's own section planes, all square to its slot direction (f.up): the
// pocket runs from the row's bottom curve on the mount's centre line (b0) for
// exactly the pocket height; floor, cap, lips and side cutouts measure from there.
function mountSections(f is map, b0 is Vector, prof is map) returns map
{
    const n = f.up;
    const t0 = b0 + n * prof.pocketH;
    const above = { "origin" : t0 + n * TOP_MARGIN, "normal" : n };
    return {
            "secB" : { "origin" : b0, "normal" : n },
            "secT" : { "origin" : t0, "normal" : n },
            "secBandBottom" : { "origin" : b0 - n * prof.floorT, "normal" : n },
            "secOpenBottom" : { "origin" : b0 + n * prof.bottomLip, "normal" : n },
            "secPodTop" : { "origin" : t0 + n * prof.capT, "normal" : n },
            "secChannelTop" : prof.bendIn ? { "origin" : t0, "normal" : n } : above,
            "secOpenTop" : prof.bendIn ? { "origin" : t0 - n * prof.topLip, "normal" : n } : above,
            "secCutLo" : { "origin" : b0 + n * prof.cutOff, "normal" : n },
            "secCutHi" : { "origin" : b0 + n * (prof.cutOff + prof.cutLen), "normal" : n }
        };
}

// =====================================================================
// Existing-feature detection
// =====================================================================

// Probe rays start this far off the wall (meters), above anything a pod or a
// hub mount would add, and look back down onto the wall along its normal.
const PROBE_LIFT = 0.008;
// A wall hit further than this past the lift means the ray fell through a
// hole (the window) and hit something else, e.g. the far side of the socket.
const PROBE_HOLE = 0.003;
// Probe spacing up a row (meters). The band check and the slot check both use it,
// so a small hole or corner can't slip between one check's samples and not the other's.
const PROBE_STEP = 0.004;

// True if the footprint point p (on the mount's tangent plane) is not clear wall:
// no wall under it (window, hole), or something other than the selected wall
// faces sits on top of it (hub pods, window side faces, other features).
function pointBlocked(context is Context, pr is map, p is Vector, nIn is Vector) returns string
{
    // One ray down onto everything on the shell. Clear if the first thing it
    // hits is a selected wall face within reach. Only if it hits something else
    // is a second ray cast onto the wall alone, to allow faces flush with the
    // wall (within 0.3 mm). A ray landing exactly on an edge or seam can slip
    // through; retry a few microns to the side before calling the spot a hole.
    const e1 = perpTo(nIn);
    const e2 = cross(nIn, e1);
    for (var n in [vector(0, 0, 0), e1 * 3e-5, e2 * 1e-4])
    {
        const ray = line((p + n + nIn * PROBE_LIFT) * meter, -nIn);
        const hs = evRaycast(context, { "entities" : pr.shellFaces, "ray" : ray, "closest" : true });
        if (size(hs) == 0)
        {
            continue;
        }
        const hitS = hs[0].distance / meter;
        if (isWallFace(pr.wallList, hs[0].entity))
        {
            if (hitS > PROBE_LIFT + PROBE_HOLE)
            {
                return "no wall under it (the hub window, a hole, or a wall face that isn't selected / doesn't continue it smoothly)";
            }
            return "";
        }
        const hw = evRaycast(context, { "entities" : pr.wall, "ray" : ray, "closest" : true });
        if (size(hw) == 0)
        {
            continue;
        }
        const hitW = hw[0].distance / meter;
        if (hitW > PROBE_LIFT + PROBE_HOLE)
        {
            return "no wall under it (the hub window, a hole, or a wall face that isn't selected / doesn't continue it smoothly)";
        }
        if (hitS < hitW - 3e-4)
        {
            return "something sits " ~ mm(hitW - hitS) ~ " mm above the wall there (a hub pod, the window's side, or another feature)";
        }
        return "";
    }
    return "no wall under it (the hub window, a hole, or a wall face that isn't selected / doesn't continue it smoothly)";
}

function isWallFace(wallList is array, face) returns boolean
{
    for (var w in wallList)
    {
        if (w == face)
        {
            return true;
        }
    }
    return false;
}

// Checks one line of footprint points running up the mount (along "up") at
// sideways offset a, from uLo to uHi.
function columnBlocked(context is Context, pr is map, f is map, a is number, uLo is number, uHi is number) returns map
{
    return columnBlockedK(context, pr, f, a, uLo, uHi, 1);
}

// Same, with k times the sample density (always includes the k = 1 samples).
function columnBlockedK(context is Context, pr is map, f is map, a is number, uLo is number, uHi is number, k is number) returns map
{
    const n = (max(9, ceil(abs(uHi - uLo) / PROBE_STEP) + 1) - 1) * k + 1;
    for (var j = 0; j < n; j += 1)
    {
        const u = uLo + (uHi - uLo) * j / (n - 1);
        const p = f.c + f.across * a + f.up * u;
        const why = pointBlocked(context, pr, p, f.nIn);
        if (why != "")
        {
            return { "blocked" : true, "why" : why, "p" : p, "u" : u };
        }
    }
    return { "blocked" : false };
}

// One column of a mount's footprint at sideways offset a. For the EMG rows
// (refInfo set) it's checked along the reference curve, lifted onto the row,
// exactly like the band ends; otherwise in the mount's own frame.
function slotColumn(context is Context, sh is map, f is map, a is number, uLo is number, uHi is number, refInfo) returns map
{
    if (refInfo == undefined)
    {
        return columnBlocked(context, sh.probe, f, a, uLo, uHi);
    }
    const r = refInfo.ref;
    const d = r.hubS + refInfo.rel + a;
    const why = rowColumnWhy(context, sh, r.poly, r.cum, d, refInfo.secLo, refInfo.secT, refInfo.capT, refInfo.axis);
    return { "blocked" : why != "", "why" : why, "p" : pointAt(r.poly, r.cum, d), "u" : 0 };
}

// How far the pod can reach to one side (side = +1 / -1), from the slot edge
// halfW out to maxExt, before it would come within the clearance of an existing feature.
function clearExtent(context is Context, sh is map, f is map, side is number, halfW is number, maxExt is number,
    uLo is number, uHi is number, refInfo) returns number
{
    const steps = 4;
    var ext = halfW;
    for (var i = 1; i <= steps; i += 1)
    {
        const a = halfW + (maxExt - halfW) * i / steps;
        if (slotColumn(context, sh, f, side * (a + sh.probe.clr), uLo, uHi, refInfo).blocked)
        {
            return ext;
        }
        ext = a;
    }
    return ext;
}

// Preview drawing: a rectangle on a mount's tangent plane, from a0 to a1 across
// and u0 to u1 up, lifted a hair off the wall so it shows.
function drawBox(context is Context, f is map, a0 is number, a1 is number, u0 is number, u1 is number, color is DebugColor)
{
    const lift = f.nIn * 0.0003;
    const c = [[a0, u0], [a1, u0], [a1, u1], [a0, u1]];
    for (var i = 0; i < 4; i += 1)
    {
        const p = c[i];
        const q = c[i == 3 ? 0 : i + 1];
        addDebugLine(context, (f.c + f.across * p[0] + f.up * p[1] + lift) * meter,
            (f.c + f.across * q[0] + f.up * q[1] + lift) * meter, color);
    }
}

function drawPolyline(context is Context, pts is array, color is DebugColor)
{
    const step = max(1, floor(size(pts) / 80));
    var i = 0;
    while (i + step < size(pts))
    {
        addDebugLine(context, pts[i] * meter, pts[i + step] * meter, color);
        i += step;
    }
}

// Pod centres on one side (distances from the hub along the curve). The band
// [inner, outer] is split as gap, pod, gap, ..., pod, gap with every gap equal,
// a pod being the full mount: slot plus a rail each side. So the gap from the
// obstacle edge to the first pod wall equals the gap between pod walls and the
// gap from the last pod wall to the outer edge. Gaps must be at least minGap.
// Staggered rows (allowOverlap) whose pods can't fit side by side get the end
// pods minGap from the edges and the rest spread evenly between them.
// Returns { offs, gap }, or undefined if they don't fit.
function layoutOffsets(prof is map, inner is number, outer is number, minGap is number, allowOverlap is boolean)
{
    const N = prof.slotsPerSide;
    const W = prof.mountW + 2 * prof.railW;
    const span = outer - inner;
    var offs = [];
    const gap = (span - N * W) / (N + 1);
    if (gap >= minGap - 1e-9)
    {
        for (var i = 0; i < N; i += 1)
        {
            offs = append(offs, inner + gap * (i + 1) + W * (i + 0.5));
        }
        return { "offs" : offs, "gap" : gap };
    }
    if (!allowOverlap || span < W + 2 * minGap - 1e-9)
    {
        return undefined;
    }
    const a = inner + minGap + W / 2;
    const b = outer - minGap - W / 2;
    for (var i = 0; i < N; i += 1)
    {
        offs = append(offs, N == 1 ? (inner + outer) / 2 : a + (b - a) * i / (N - 1));
    }
    return { "offs" : offs, "gap" : minGap };
}

// =====================================================================
// Obstacle outline (fast clearance checks)
// =====================================================================

// Everything that interrupts the smooth wall (hub window, hub pods, holes, the
// wall's ends) meets it along a sharp edge. Those edges are sampled once into a
// point cloud (about every 0.5 mm), and the band ends, the gaps and the
// footprint checks are then plain geometry on it: the cutouts' curved outlines
// are used directly, and only a few rays are cast instead of thousands.
const CLOUD_STEP = 0.0005;
// Cloud points further than this from a pod's tangent plane don't count
// (e.g. the far side of the socket).
const CLOUD_NORMAL_REACH = 0.008;
// Cloud points within this of each other along the band belong to one obstacle.
const CLUSTER_GAP = 0.001;
// Points further than this from the band curve (seen along the socket axis) are ignored.
const CLOUD_CURVE_REACH = 0.01;
const EDGE_MARGIN = 1e-4;
// Outline points count only strictly inside a pod's floor-to-cap height, so an
// edge the pod just sits on or under (e.g. the wall's bottom rim right at the
// floor) isn't taken for an obstacle beside it. The clearance is only sideways.
const BAND_INSET = 5e-5;
// Sample density for the few anchor columns that are still raycast.
const ANCHOR_FINE = 4;

function obstacleCloud(context is Context, wall is Query, H is Vector, axis is Vector, hMin is number, hMax is number) returns array
{
    const others = qSubtraction(qAdjacent(wall, AdjacencyType.EDGE, EntityType.FACE), wall);
    const edges = evaluateQuery(context, qIntersection([qAdjacent(wall, AdjacencyType.EDGE, EntityType.EDGE),
                    qAdjacent(others, AdjacencyType.EDGE, EntityType.EDGE)]));
    var chunks = [];
    for (var e in edges)
    {
        const len = evLength(context, { "entities" : e }) / meter;
        const n = min(3000, max(2, ceil(len / CLOUD_STEP)));
        var params = [];
        for (var i = 0; i <= n; i += 1)
        {
            params = append(params, i / n);
        }
        var pts = [];
        for (var l in evEdgeTangentLines(context, { "edge" : e, "parameters" : params }))
        {
            const P = l.origin / meter;
            const h = dot(P - H, axis);
            if (h >= hMin && h <= hMax)
            {
                pts = append(pts, P);
            }
        }
        chunks = append(chunks, pts);
    }
    return concatenateArrays(chunks);
}

// Each cloud point's arc length on a band curve (closest point seen along the
// socket axis, which follows the wall straight up). Coarse search, then refine.
function mapCloud(cloud is array, poly is array, cum is array, axis is Vector) returns array
{
    const n = size(poly);
    if (n < 2 || size(cloud) == 0)
    {
        return [];
    }
    const stride = max(1, floor(n / 40));
    var flat = [];
    for (var q in poly)
    {
        flat = append(flat, q - axis * dot(q, axis));
    }
    var coarse = [];
    for (var i = 0; i < n; i += stride)
    {
        coarse = append(coarse, i);
    }
    const coarseLen = cum[n - 1] * stride / (n - 1);
    const reach2 = (CLOUD_CURVE_REACH + coarseLen) ^ 2;
    var out = [];
    for (var P in cloud)
    {
        const Pf = P - axis * dot(P, axis);
        var bi = 0;
        var bd = inf;
        for (var i in coarse)
        {
            const v = flat[i] - Pf;
            const d = dot(v, v);
            if (d < bd)
            {
                bd = d;
                bi = i;
            }
        }
        if (bd > reach2)
        {
            continue;
        }
        var best = inf;
        var bestS = 0;
        for (var i = max(0, bi - stride); i <= min(n - 2, bi + stride); i += 1)
        {
            const a = Pf - flat[i];
            const d = flat[i + 1] - flat[i];
            const dd = dot(d, d);
            const u = dd > 1e-20 ? min(1, max(0, dot(a, d) / dd)) : 0;
            const w = a - d * u;
            const dist = dot(w, w);
            if (dist < best)
            {
                best = dist;
                bestS = cum[i] + (cum[i + 1] - cum[i]) * u;
            }
        }
        if (best <= CLOUD_CURVE_REACH * CLOUD_CURVE_REACH)
        {
            out = append(out, { "s" : bestS, "p" : P });
        }
    }
    return out;
}

// Distances from the hub (on one side) of the mapped cloud points that lie
// within a band's height (floor to cap), sorted.
function sideDistances(mapped is array, band is map, clr is number, hubS is number, side is number) returns array
{
    var D = [];
    for (var m in mapped)
    {
        const d = side * (m.s - hubS);
        if (d <= 0)
        {
            continue;
        }
        if (dot(m.p - band.lo.origin, band.lo.normal) < BAND_INSET || dot(m.p - band.hi.origin, band.hi.normal) > band.capT - BAND_INSET)
        {
            continue;
        }
        D = append(D, d);
    }
    return sort(D, function(a, b)
        {
            return a - b;
        });
}

// Inner band end: lo if the wall is clear there, else the far end of the
// obstacle it sits in (the furthest outline point of that cluster, i.e. the
// nearest point of a curved edge to the pod), checked clear with one column.
function innerFromCloud(D is array, lo is number, hi is number, isClear is function)
{
    if (isClear(lo))
    {
        return lo;
    }
    var i = 0;
    while (i < size(D) && D[i] <= lo)
    {
        i += 1;
    }
    while (i < size(D))
    {
        var end = D[i];
        var j = i + 1;
        while (j < size(D) && D[j] - end < CLUSTER_GAP)
        {
            end = D[j];
            j += 1;
        }
        const cand = max(lo, end + EDGE_MARGIN);
        if (cand >= hi)
        {
            return undefined;
        }
        if (isClear(cand))
        {
            return cand;
        }
        i = j;
    }
    return undefined;
}

// Gap from one straight outer wall of a placed pod (dir = +1 / -1 across) to
// the nearest outline point, measured square to the wall in the pod's own
// frame, over its floor-to-cap height. Negative if the wall is
// already past it; undefined if nothing is within 30 mm.
function cloudWallGap(cloud is array, m is map, prof is map, dir is number, clr is number)
{
    const w2 = prof.mountW / 2 + prof.railW;
    const f = m.f;
    var best = undefined;
    for (var P in cloud)
    {
        const v = P - f.c;
        const u = dot(v, f.up);
        if (u < m.uLo + BAND_INSET || u > m.uHi - BAND_INSET || abs(dot(v, f.nIn)) > CLOUD_NORMAL_REACH)
        {
            continue;
        }
        const x = dir * dot(v, f.across) - w2;
        if (x <= -2 * w2 || x > 0.03)
        {
            continue;
        }
        if (best == undefined || x < best)
        {
            best = x;
        }
    }
    return best;
}

// Whether any outline point falls inside a pod's footprint (slot + rails,
// floor to cap), or there's no wall under its centre. { blocked, why, p }.
function cloudFootprintHit(context is Context, sh is map, m is map, prof is map) returns map
{
    const w2 = prof.mountW / 2 + prof.railW;
    const f = m.f;
    for (var P in sh.cloud)
    {
        const v = P - f.c;
        const u = dot(v, f.up);
        if (u < m.uLo + BAND_INSET || u > m.uHi - BAND_INSET || abs(dot(v, f.nIn)) > CLOUD_NORMAL_REACH || abs(dot(v, f.across)) > w2)
        {
            continue;
        }
        return { "blocked" : true, "why" : "an edge of an existing feature runs through it", "p" : P };
    }
    const why = pointBlocked(context, sh.probe, f.c + f.up * ((m.uLo + m.uHi) / 2), f.nIn);
    if (why != "")
    {
        return { "blocked" : true, "why" : why, "p" : f.c };
    }
    return { "blocked" : false };
}

// Each side's band [inner, outer] (distances from the hub along the curve).
// Each side is found on its own: inner = that side's nearest clear point past
// the hub window / hub pods, outer = the next obstacle, the outer end setting,
// or the end of the wall. Then the end pods are placed and the true gap from
// each pod's straight wall to the curved outline is measured in the pod's own
// frame, and the ends are moved until those gaps equal the layout gap. With
// mirroring both sides keep their own inner edge and share the shorter span.
// curve: { poly, cum, axis }. bandAt(g, combined): the height band { lo, hi,
// capT } of slot g's row (combined = every row sharing the layout).
// colAt(s, g, combined, k): raycast column, used only as an anchor.
// mountAt(rel, g): a mount's frame and floor-to-cap range.
function fitBandEnds(context is Context, sh is map, label is string, prof is map, curve is map, hubS is number, segRanges is array,
    allowOverlap is boolean, mirrorStagger is boolean, mountAt is function, bandAt is function, colAt is function) returns array
{
    const N = prof.slotsPerSide;
    const names = ["- side", "+ side"];
    const clr = sh.probe.clr;
    const W = prof.mountW + 2 * prof.railW;
    const last = size(segRanges) - 1;
    const avail = [hubS - segRanges[0][0], segRanges[last][1] - hubS];
    var wallStart = [0, 0];
    if (size(segRanges) == 2)
    {
        wallStart = [max(0, hubS - segRanges[0][1]), max(0, segRanges[1][0] - hubS)];
    }
    const mapped = sh.probe.on ? mapCloud(sh.cloud, curve.poly, curve.cum, curve.axis) : [];
    var result = undefined;
    for (var pass in (allowOverlap ? [false, true] : [false]))
    {
        const comb = pass;
        var inner = [0, 0];
        var rawOuter = [0, 0];
        var los = [0, 0];
        var his = [0, 0];
        for (var si = 0; si < 2; si += 1)
        {
            const side = si == 0 ? -1 : 1;
            const gIn = mirrorStagger ? 0 : (side < 0 ? N - 1 : N);
            const gOut = mirrorStagger ? N - 1 : (side < 0 ? 0 : 2 * N - 1);
            const lo = max(prof.innerEnd, wallStart[si]);
            const hi = min(prof.outerEnd, avail[si]);
            los[si] = lo;
            his[si] = hi;
            if (hi <= lo)
            {
                throw regenError(label ~ ", " ~ names[si] ~ " of the hub: no wall between " ~ mm(lo) ~ " and " ~ mm(hi) ~ " mm from the hub.");
            }
            if (!sh.probe.on)
            {
                inner[si] = lo;
                rawOuter[si] = hi;
                continue;
            }
            const isClear = function(d is number) returns boolean
                {
                    return colAt(hubS + side * d, gIn, comb, ANCHOR_FINE).why == "";
                };
            const a = innerFromCloud(sideDistances(mapped, bandAt(gIn, comb), clr, hubS, side), lo, hi, isClear);
            if (a == undefined)
            {
                drawPolyline(context, curve.poly, DebugColor.RED);
                addDebugPoint(context, sh.H * meter, DebugColor.RED);
                throw regenError(label ~ ", " ~ names[si] ~ " of the hub: no clear wall between " ~ mm(lo) ~ " and " ~ mm(hi) ~
                        " mm from the hub" ~ (avail[si] < prof.outerEnd ? " (the wall ends there)." : ".") ~ sh.wallNote);
            }
            inner[si] = a;
            var o = hi;
            for (var d in sideDistances(mapped, bandAt(gOut, comb), clr, hubS, side))
            {
                if (d > a + EDGE_MARGIN)
                {
                    o = min(hi, d - EDGE_MARGIN);
                    break;
                }
            }
            rawOuter[si] = o;
        }
        var outer = rawOuter;
        if (sh.mirror)
        {
            const span = min(outer[0] - inner[0], outer[1] - inner[1]);
            outer = [inner[0] + span, inner[1] + span];
        }

        // Refine against the real (straight) pods and the curved outlines.
        if (sh.probe.on)
        {
            for (var it = 0; it < 6; it += 1)
            {
                var moved = 0;
                for (var si = 0; si < 2; si += 1)
                {
                    const side = si == 0 ? -1 : 1;
                    const lay = layoutOffsets(prof, inner[si], outer[si], clr, allowOverlap);
                    if (lay == undefined)
                    {
                        continue;
                    }
                    const gIn = mirrorStagger ? 0 : (side < 0 ? N - 1 : N);
                    const gOut = mirrorStagger ? N - 1 : (side < 0 ? 0 : 2 * N - 1);
                    const oIn = lay.offs[0];
                    const oOut = lay.offs[N - 1];
                    // The nearest pod's hub-facing wall looks toward the hub (-side
                    // along the curve); the last pod's far wall looks away.
                    const xIn = cloudWallGap(sh.cloud, mountAt(side * oIn, gIn), prof, -side, clr);
                    if (xIn != undefined)
                    {
                        const e = max(los[si], oIn - W / 2 - xIn);
                        moved = max(moved, abs(e - inner[si]));
                        inner[si] = e;
                    }
                    const xOut = cloudWallGap(sh.cloud, mountAt(side * oOut, gOut), prof, side, clr);
                    if (xOut != undefined)
                    {
                        const e = min(his[si], oOut + W / 2 + xOut);
                        moved = max(moved, abs(e - rawOuter[si]));
                        rawOuter[si] = e;
                    }
                }
                outer = rawOuter;
                if (sh.mirror)
                {
                    const span = min(outer[0] - inner[0], outer[1] - inner[1]);
                    outer = [inner[0] + span, inner[1] + span];
                }
                if (moved < 2e-5)
                {
                    break;
                }
            }
        }

        // Check every pod's footprint.
        var status = "ok";
        var blocked = undefined;
        if (sh.probe.on)
        {
            for (var si = 0; si < 2 && status == "ok"; si += 1)
            {
                const side = si == 0 ? -1 : 1;
                const lay = layoutOffsets(prof, inner[si], outer[si], clr, allowOverlap);
                if (lay == undefined)
                {
                    status = "nofit";
                    break;
                }
                for (var i = 0; i < N; i += 1)
                {
                    const g = mirrorStagger ? i : (side < 0 ? N - 1 - i : N + i);
                    const fb = cloudFootprintHit(context, sh, mountAt(side * lay.offs[i], g), prof);
                    if (fb.blocked)
                    {
                        status = "blocked";
                        blocked = { "side" : names[si], "at" : lay.offs[i], "why" : fb.why, "p" : fb.p };
                        break;
                    }
                }
            }
        }
        var ends = [];
        for (var si = 0; si < 2; si += 1)
        {
            ends = append(ends, { "name" : names[si], "inner" : inner[si], "outer" : outer[si] });
        }
        result = { "ends" : ends, "status" : status, "blocked" : blocked, "inner" : inner, "outer" : outer };
        if (status == "ok")
        {
            break;
        }
    }
    if (result.status == "blocked")
    {
        const b = result.blocked;
        if (sh.preview)
        {
            addDebugPoint(context, b.p * meter, DebugColor.RED);
        }
        throw regenError(label ~ ": a pod still hits an existing feature: " ~ b.side ~ ", " ~ mm(b.at) ~
                " mm from the hub: " ~ b.why ~ " (red dot in preview). Use fewer mounts, narrower mounts, or move the rows.");
    }
    for (var si = 0; si < 2; si += 1)
    {
        const lay = layoutOffsets(prof, result.inner[si], result.outer[si], clr, allowOverlap);
        println(label ~ ", " ~ names[si] ~ ": clear wall from " ~ mm(result.inner[si]) ~ " to " ~ mm(result.outer[si]) ~
                " mm from the hub" ~ (lay == undefined ? " (pods don't fit)." : ", every gap " ~ mm(lay.gap) ~ " mm."));
    }
    return result.ends;
}

// Moves a point on the wall straight up / down the wall (along the socket axis
// projected onto the wall there) until it reaches a section plane.
function liftToPlane(context is Context, sh is map, p is Vector, sec is map, axis is Vector) returns Vector
{
    const nIn = wallPoint(context, sh.wall, p).normal * sh.sgn;
    var up = axis - nIn * dot(axis, nIn);
    if (norm(up) < 1e-9)
    {
        return p;
    }
    return linePlane(p, p + normalize(up), sec);
}

// A section curve as one polyline over its pieces (gaps bridged straight), with
// each piece's arc-length range and the layout centre: the middle of the gap the
// hub sits over (the seam) when there is one, else the point nearest the hub.
function curveFromPieces(sh is map, pieces is array, gap is boolean, axis is Vector) returns map
{
    var poly = [];
    var idx = [];
    for (var pc in pieces)
    {
        const first = size(poly);
        poly = concatenateArrays([poly, pc.pts]);
        idx = append(idx, [first, size(poly) - 1]);
    }
    const cum = cumulative(poly);
    var segRanges = [];
    for (var se in idx)
    {
        segRanges = append(segRanges, [cum[se[0]], cum[se[1]]]);
    }
    const hubS = (gap && size(pieces) == 2 && sh.centreOnGap) ? (segRanges[0][1] + segRanges[1][0]) / 2 :
        closestToAxisLine(poly, cum, sh.H, axis);
    return { "poly" : poly, "cum" : cum, "segRanges" : segRanges, "hubS" : hubS };
}

// "" if the wall under arc length s is clear from floor to cap, else why not
// (with how far up the column it tripped).
function rowColumnWhy(context is Context, sh is map, poly is array, cum is array, s is number,
    secLo is map, secT is map, capT is number, axis is Vector) returns string
{
    return rowColumnTrip(context, sh, poly, cum, s, secLo, secT, capT, axis, 1).why;
}

// Like rowColumnWhy, but also returns the exact probe point that tripped
// ({ why, p, nIn }), so the preview can show where a band end was decided.
// k: sample density up the column (k = 1 every ~PROBE_STEP; higher k adds
// points between those, so it always includes the k = 1 samples).
function rowColumnTrip(context is Context, sh is map, poly is array, cum is array, s is number,
    secLo is map, secT is map, capT is number, axis is Vector, k is number) returns map
{
    const p = pointAt(poly, cum, s);
    const nIn = wallPoint(context, sh.probe.wall, p).normal * sh.sgn;
    var up = axis - nIn * dot(axis, nIn);
    if (norm(up) < 1e-9)
    {
        return { "why" : "the wall is perpendicular to the socket axis here", "p" : p, "nIn" : nIn };
    }
    up = normalize(up);
    const u0 = dot(linePlane(p, p + up, secLo) - p, up);
    const u1 = dot(linePlane(p, p + up, secT) - p, up) + capT;
    const n = (max(9, ceil(abs(u1 - u0) / PROBE_STEP) + 1) - 1) * k + 1;
    for (var j = 0; j < n; j += 1)
    {
        const u = u0 + (u1 - u0) * j / (n - 1);
        const why = pointBlocked(context, sh.probe, p + up * u, nIn);
        if (why != "")
        {
            return { "why" : why ~ " (" ~ mm(u - u0) ~ " mm up from the row's floor)", "p" : p + up * u, "nIn" : nIn };
        }
    }
    return { "why" : "", "p" : p, "nIn" : nIn };
}

function keepSlot(pattern is SlotPattern, g is number) returns boolean
{
    if (pattern == SlotPattern.SET_A)
    {
        return isEven(g);
    }
    if (pattern == SlotPattern.SET_B)
    {
        return !isEven(g);
    }
    return true;
}

// Slide-in check: a pod in a higher row must not sit over the slot opening of a
// mount in a row just below it (closer than one pocket height).
function insertionWarnings(plans is array) returns array
{
    var out = [];
    for (var a = 0; a < size(plans); a += 1)
    {
        const A = plans[a];
        if (A.prof.bendIn)
        {
            continue; // capped inserts go in through the side cutouts or press in from the cavity, not down from the top
        }
        const pocketH = A.topAx - A.botAx;
        for (var b = 0; b < size(plans); b += 1)
        {
            const B = plans[b];
            if (b == a || B.botAx <= A.topAx - 1e-6 || B.floorAx - A.topAx >= pocketH)
            {
                continue;
            }
            for (var ma in A.mounts)
            {
                for (var mb in B.mounts)
                {
                    const lo = max(ma.rel - A.halfW, mb.rel + mb.before);
                    const hi = min(ma.rel + A.halfW, mb.rel + mb.after);
                    if (hi - lo > 1e-6)
                    {
                        out = append(out, B.label ~ "'s pod at " ~ mm(mb.rel) ~ " mm sits over the slot opening of " ~
                                A.label ~ "'s mount at " ~ mm(ma.rel) ~ " mm, so that insert can't slide straight in.");
                    }
                }
            }
        }
    }
    return out;
}

// =====================================================================
// Row geometry
// =====================================================================

function buildRow(context is Context, rid is Id, plan is map, definition is map, sh is map) returns map
{
    const prof = plan.prof;
    const depth = plan.depth;
    const halfW = plan.halfW;
    const overhang = prof.overhang;
    const M = size(plan.mounts);
    const debug = sh.debug;
    var warnings = [];

    // ---------- Layers from the wall ----------
    // Layer A: wall -> backing (where the insert backing goes).
    // Layer B: backing -> backing + lip (rail tops and lips).
    thickenWall(context, rid + "layerA", sh.wall, prof.backing, sh.sgn);
    thickenWall(context, rid + "layerB", sh.wall, depth, sh.sgn);
    thickenWall(context, rid + "layerBTool", sh.wall, prof.backing, sh.sgn);
    const layerA = qBodyType(qCreatedBy(rid + "layerA", EntityType.BODY), BodyType.SOLID);
    const layerB = qBodyType(qCreatedBy(rid + "layerB", EntityType.BODY), BodyType.SOLID);
    const layerBTool = qBodyType(qCreatedBy(rid + "layerBTool", EntityType.BODY), BodyType.SOLID);

    // ---------- Pod tools: rail + slot + rail, floor bottom to top curve ----------
    for (var k = 0; k < M; k += 1)
    {
        const m = plan.mounts[k];
        buildPrism(context, rid + "podTool" + ("m" ~ k),
            frameBoundary(m.frame, m.before), frameBoundary(m.frame, m.after),
            m.secs.secBandBottom, m.secs.secPodTop, depth);
    }
    const podTools = qBodyType(qCreatedBy(rid + "podTool", EntityType.BODY), BodyType.SOLID);

    if (!debug)
    {
        if (M > 1)
        {
            // In case neighbouring pods touch or overlap.
            opBoolean(context, rid + "joinPodTools", {
                        "tools" : podTools,
                        "operationType" : BooleanOperationType.UNION
                    });
        }
        opBoolean(context, rid + "trimA", {
                    "tools" : podTools,
                    "targets" : layerA,
                    "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                    "keepTools" : true
                });
        // Trim layer B while it's a clean thicken body, then remove the backing zone.
        opBoolean(context, rid + "trimB", {
                    "tools" : podTools,
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT
                });
        // layerBTool is untrimmed, so its side faces sit far outside the pods.
        opBoolean(context, rid + "splitLayers", {
                    "tools" : layerBTool,
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
    }

    // ---------- Slot cuts ----------
    // Separate loops: operations under one parent ID have to run back to back.
    var mountTools = [];
    for (var k = 0; k < M; k += 1)
    {
        const f = plan.mounts[k].frame;
        mountTools = append(mountTools, buildPrism(context, rid + "mountTool" + ("m" ~ k),
                    frameBoundary(f, -halfW), frameBoundary(f, halfW),
                    plan.mounts[k].secs.secB, plan.mounts[k].secs.secChannelTop, depth));
    }
    var openTools = [];
    for (var k = 0; k < M; k += 1)
    {
        const f = plan.mounts[k].frame;
        const ov = lipOverhangs(prof, plan.mounts[k].rel);
        openTools = append(openTools, buildPrism(context, rid + "openTool" + ("m" ~ k),
                    frameBoundary(f, -(halfW - ov.neg)), frameBoundary(f, halfW - ov.pos),
                    plan.mounts[k].secs.secOpenBottom, plan.mounts[k].secs.secOpenTop, depth));
    }

    // Press fit: notch the lips away at the four corners, leaving a lip in the
    // middle of each side. Each notch tool covers the slot corner only (end lip's
    // edge out to the rail's inner face, pocket end to the side lip's end) and
    // cuts the lip layer only, so the rails, floor and cap stay a closed frame.
    var tabGapTools = [];
    if (prof.pressFit && !prof.fullRim)
    {
        const mid = prof.pocketH / 2;
        const spans = [
                [0, mid - prof.sideBar / 2],
                [mid + prof.sideBar / 2, prof.pocketH]
            ];
        for (var k = 0; k < M; k += 1)
        {
            const f = plan.mounts[k].frame;
            const b0 = plan.mounts[k].secs.secB.origin;
            const n = plan.mounts[k].secs.secB.normal;
            for (var j = 0; j < 4; j += 1)
            {
                const sa = j < 2 ? -1 : 1;
                const sp = spans[j % 2];
                const a0 = sa * prof.endBar / 2;
                const a1 = sa * halfW;
                tabGapTools = append(tabGapTools, buildPrism(context, rid + "cornerCut" + ("m" ~ k ~ "c" ~ j),
                            frameBoundary(f, min(a0, a1)), frameBoundary(f, max(a0, a1)),
                            { "origin" : b0 + n * sp[0], "normal" : n },
                            { "origin" : b0 + n * sp[1], "normal" : n }, depth));
            }
        }
        if (overhang > 0.0015)
        {
            warnings = append(warnings, plan.label ~ ": a " ~ mm(overhang) ~
                    " mm lip overhang is a lot to press a pad past; about 0.8 to 1 mm is typical for press fit.");
        }
    }

    // Top hook: the top lip runs the full width (corners included). Just below it,
    // each side lip is cut away for the cutout length, so the pad's top corners
    // can go in there before it's slid up under the top lip.
    if (prof.topCornerCut > 0)
    {
        const uHi = prof.pocketH - prof.topLip;
        const uLo = max(prof.bottomLip, uHi - prof.topCornerCut);
        for (var k = 0; k < M; k += 1)
        {
            const f = plan.mounts[k].frame;
            const b0 = plan.mounts[k].secs.secB.origin;
            const n = plan.mounts[k].secs.secB.normal;
            for (var sa in [-1, 1])
            {
                // Across: the side lip strip only (slightly into the opening so it cuts clean).
                const a0 = sa * (halfW - prof.overhang - 2e-4);
                const a1 = sa * halfW;
                tabGapTools = append(tabGapTools, buildPrism(context, rid + "topCorner" + ("m" ~ k ~ "s" ~ (sa + 1)),
                            frameBoundary(f, min(a0, a1)), frameBoundary(f, max(a0, a1)),
                            { "origin" : b0 + n * uLo, "normal" : n },
                            { "origin" : b0 + n * uHi, "normal" : n }, depth));
            }
        }
    }

    // Bend in: side cutouts. One full-depth tool per mount spanning the slot plus the
    // cutout width past each edge, so lips and rails go on both sides over that length.
    var sideTools = [];
    if (prof.sideCuts)
    {
        for (var k = 0; k < M; k += 1)
        {
            const f = plan.mounts[k].frame;
            sideTools = append(sideTools, buildPrism(context, rid + "sideCutTool" + ("m" ~ k),
                        frameBoundary(f, -(halfW + prof.cutW)), frameBoundary(f, halfW + prof.cutW),
                        plan.mounts[k].secs.secCutLo, plan.mounts[k].secs.secCutHi, depth));
        }
    }

    var pods = qNothing();
    if (!debug)
    {
        opBoolean(context, rid + "cutChannels", {
                    "tools" : qUnion(mountTools),
                    "targets" : layerA,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
        opBoolean(context, rid + "cutOpenings", {
                    "tools" : qUnion(openTools),
                    "targets" : layerB,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
        if (size(tabGapTools) > 0)
        {
            opBoolean(context, rid + "cutCorners", {
                        "tools" : qUnion(tabGapTools),
                        "targets" : layerB,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }
        if (prof.sideCuts)
        {
            // Floor and cap stay intact, so each pod stays one piece.
            opBoolean(context, rid + "sideCuts", {
                        "tools" : qUnion(sideTools),
                        "targets" : qUnion([layerA, layerB]),
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }
        opBoolean(context, rid + "joinLayers", {
                    "tools" : qUnion([layerA, layerB]),
                    "operationType" : BooleanOperationType.UNION
                });
        // Pin the pod bodies down before liner or hole cuts touch anything else.
        pods = qUnion(evaluateQuery(context,
                    qSubtraction(qBodyType(qCreatedBy(rid, EntityType.BODY), BodyType.SOLID), sh.shell)));

        if (prof.pressFit && prof.leadIn > 0)
        {
            warnings = concatenateArrays([warnings, leadInChamfer(context, rid + "leadIn", pods, plan, sh.wall)]);
        }
    }

    // ---------- Liner windows (one per mount, full mount-width channel) ----------
    // Only the tools are built here (grown by half the merge gap); the main
    // feature merges the tools from every row, shrinks them back and cuts once.
    var linerToolQs = [];
    if (definition.addLinerCut)
    {
        const grow = definition.linerMergeGap / meter / 2;
        linerToolQs = buildLinerTools(context, rid + "linerTool", plan, definition, grow);
    }

    // ---------- Wiring holes (cut from the shell before merging) ----------
    var holeIds = [];
    if (prof.addHoles)
    {
        // Several attempts with slightly different start inset and depth. A boolean
        // can fail when a tool face lands exactly on existing geometry.
        const insets = [0.001, 0.0017, 0.0023, 0.0031];
        const extras = [0, 0.0013, 0.0029, 0.0041];
        var failed = [];
        for (var k = 0; k < M; k += 1)
        {
            const f = plan.mounts[k].frame;
            const ms = plan.mounts[k].secs;
            const pB = ms.secB.origin;
            const pT = ms.secT.origin;
            var done = false;
            for (var a = 0; a < size(insets); a += 1)
            {
                if (done)
                {
                    break;
                }
                const hid = rid + ("hole" ~ k ~ "_" ~ a);
                buildHoleTool(context, hid, sh.wall, sh.sgn,
                    pB, pB, pT, pT,
                    ms.secB, prof.centerHole, prof.holeFloorDist, prof.holeW, prof.holeL, prof.holeDepth,
                    insets[a], extras[a]);
                const tool = qBodyType(qCreatedBy(hid + "extrude", EntityType.BODY), BodyType.SOLID);

                if (debug)
                {
                    done = true; // keep the first tool visible, no cut
                    continue;
                }

                try silent
                {
                    opBoolean(context, hid + "cut", {
                                "tools" : tool,
                                "targets" : sh.shell,
                                "operationType" : BooleanOperationType.SUBTRACTION
                            });
                    done = true;
                }
                if (done)
                {
                    holeIds = append(holeIds, hid);
                }
                else if (size(evaluateQuery(context, tool)) > 0)
                {
                    opDeleteBodies(context, hid + "del", { "entities" : tool });
                }
            }
            if (!done)
            {
                failed = append(failed, mm(plan.mounts[k].rel));
            }
        }
        if (size(failed) > 0)
        {
            warnings = append(warnings, plan.label ~ ": could not cut wiring hole(s) for the mount(s) at " ~ toString(failed) ~
                    " mm after all retries. Turn on Debug to see where those hole tools sit.");
        }
    }

    return { "pods" : pods, "holeIds" : holeIds, "warnings" : warnings, "linerTools" : linerToolQs };
}

// =====================================================================
// Press-fit lead-in
// =====================================================================

// Chamfers every lip edge that faces the cavity and borders a slot opening (the
// side bars' inner edges and the top and bottom bars' inner edges), so the pad's
// edges ride over them when it's pressed in. Those edges sit on the pods' top
// faces (one pod depth off the wall), on the lips' inner lines, and run along
// (side) or across (ends) the slot; the corner-cut edges and outer edges don't.
function leadInChamfer(context is Context, cid is Id, pods is Query, plan is map, wall is Query) returns array
{
    const prof = plan.prof;
    var edges = [];
    for (var e in evaluateQuery(context, qOwnedByBody(pods, EntityType.EDGE)))
    {
        const d = evDistance(context, { "side0" : e, "side1" : wall }).distance / meter;
        if (abs(d - plan.depth) > 5e-5)
        {
            continue;
        }
        const tl = evEdgeTangentLine(context, { "edge" : e, "parameter" : 0.5 });
        const mid = tl.origin / meter;
        for (var m in plan.mounts)
        {
            const f = m.frame;
            const uB = dot(m.secs.secB.origin - f.c, f.up);
            const a = dot(mid - f.c, f.across);
            const u = dot(mid - f.c, f.up) - uB;
            const alongUp = abs(dot(tl.direction, f.up)) > 0.9;
            const alongAcross = abs(dot(tl.direction, f.across)) > 0.9;
            const ov = lipOverhangs(prof, m.rel);
            const innerNeg = plan.halfW - ov.neg;
            const innerPos = plan.halfW - ov.pos;
            // Side lip edge: runs up the slot at a lip's inner line. With
            // tuck-and-snap the hook side stays sharp (no lead-in).
            const onNeg = abs(a + innerNeg) < 2e-4 && ov.hookSign != -1;
            const onPos = abs(a - innerPos) < 2e-4 && ov.hookSign != 1;
            const sideLip = alongUp && (onNeg || onPos) && u > 0 && u < prof.pocketH;
            // End lip edge: runs across the slot at the bottom / top lip's inner line.
            // Top hook: its edge stays sharp (no lead-in), like a side hook.
            const endLip = alongAcross && a > -innerNeg && a < innerPos &&
                (abs(u - prof.bottomLip) < 2e-4 || (!prof.topHook && abs(u - (prof.pocketH - prof.topLip)) < 2e-4));
            if (sideLip || endLip)
            {
                edges = append(edges, e);
                break;
            }
        }
    }
    if (size(edges) == 0)
    {
        return [plan.label ~ ": no lip edges found for the lead-in chamfer."];
    }
    var ok = false;
    try silent
    {
        opChamfer(context, cid + "full", {
                    "entities" : qUnion(edges),
                    "chamferType" : ChamferType.EQUAL_OFFSETS,
                    "width" : prof.leadIn * meter
                });
        ok = true;
    }
    if (ok)
    {
        return [];
    }
    try silent
    {
        opChamfer(context, cid + "half", {
                    "entities" : qUnion(edges),
                    "chamferType" : ChamferType.EQUAL_OFFSETS,
                    "width" : prof.leadIn / 2 * meter
                });
        ok = true;
    }
    if (ok)
    {
        return [plan.label ~ ": lead-in chamfer didn't fit at " ~ mm(prof.leadIn) ~ " mm, used " ~ mm(prof.leadIn / 2) ~ " mm."];
    }
    try silent
    {
        opChamfer(context, cid + "quarter", {
                    "entities" : qUnion(edges),
                    "chamferType" : ChamferType.EQUAL_OFFSETS,
                    "width" : prof.leadIn / 4 * meter
                });
        ok = true;
    }
    if (ok)
    {
        return [plan.label ~ ": lead-in chamfer didn't fit at " ~ mm(prof.leadIn) ~ " mm, used " ~ mm(prof.leadIn / 4) ~ " mm."];
    }
    addDebugEntities(context, qUnion(edges), DebugColor.RED);
    return [plan.label ~ ": lead-in chamfer skipped, it didn't fit even at " ~ mm(prof.leadIn / 4) ~ " mm (edges in red)."];
}

// Side lip overhangs of one mount, by side of its frame (pos = +across, which
// runs away from the hub on the + side of the hub and toward it on the - side).
// Tuck-and-snap: the hook side keeps the full overhang, the other side gets the
// small snap lip. hookSign is the across sign of the hook side (0 if not tuck).
function lipOverhangs(prof is map, rel is number) returns map
{
    if (!prof.tuck)
    {
        return { "neg" : prof.overhang, "pos" : prof.overhang, "hookSign" : 0 };
    }
    const awaySign = rel >= 0 ? 1 : -1;
    const hookSign = prof.hookAway ? awaySign : -awaySign;
    return hookSign > 0 ?
        { "neg" : prof.snapLip, "pos" : prof.overhang, "hookSign" : 1 } :
        { "neg" : prof.overhang, "pos" : prof.snapLip, "hookSign" : -1 };
}

// =====================================================================
// Liner windows
// =====================================================================

// Cuts the liner windows of every row. With a merge gap g, the tools were built
// grown by g/2: they're unioned (any two windows less than g apart overlap and
// join) and shrunk back by g/2 (a morphological closing), so windows come out
// their set size but no web thinner than g is left between them. If merging
// fails, the plain windows are cut instead. Then small liner fragments are
// removed. Returns warnings.
// Returns { warnings, notes }.
function cutLinerWindows(context is Context, id is Id, definition is map, plans is array, toolQs is array) returns map
{
    var warnings = [];
    var notes = [];
    const g = definition.linerMergeGap / meter;
    var tools = qUnion(toolQs);

    // Extra cutouts (e.g. the hub window body left by the hub feature): grown
    // by g/2 like the row windows, so they take part in the merge.
    const extras = definition.linerExtraCuts == undefined ? qNothing() : definition.linerExtraCuts;
    if (size(evaluateQuery(context, extras)) > 0)
    {
        var grownOk = g <= 0;
        if (g > 0)
        {
            try silent
            {
                opOffsetFace(context, id + "linerExtraGrow", {
                            "moveFaces" : qOwnedByBody(extras, EntityType.FACE),
                            "offsetDistance" : (g / 2) * meter
                        });
                grownOk = true;
            }
        }
        if (grownOk)
        {
            tools = qUnion([tools, extras]);
        }
        else
        {
            // Can't grow it: cut it on its own, without merging.
            if (!cutTools(context, id + "linerExtraCut", extras, definition.liner))
            {
                warnings = append(warnings, "Could not cut the extra liner cutout(s).");
            }
            else
            {
                notes = append(notes, "The extra liner cutout(s) were cut without merging (couldn't grow them).");
            }
            if (size(evaluateQuery(context, extras)) > 0)
            {
                opDeleteBodies(context, id + "linerExtraDelete", { "entities" : extras });
            }
        }
    }
    if (g > 0)
    {
        var ok = false;
        try silent
        {
            if (size(evaluateQuery(context, tools)) > 1)
            {
                opBoolean(context, id + "linerUnion", {
                            "tools" : tools,
                            "operationType" : BooleanOperationType.UNION
                        });
            }
            opOffsetFace(context, id + "linerShrink", {
                        "moveFaces" : qOwnedByBody(tools, EntityType.FACE),
                        "offsetDistance" : -(g / 2) * meter
                    });
            ok = true;
        }
        if (!ok)
        {
            // Back to plain windows.
            const grown = qBodyType(qUnion([tools, qCreatedBy(id + "linerUnion", EntityType.BODY)]), BodyType.SOLID);
            if (size(evaluateQuery(context, grown)) > 0)
            {
                opDeleteBodies(context, id + "linerGrownDelete", { "entities" : grown });
            }
            var plain = [];
            for (var r = 0; r < size(plans); r += 1)
            {
                plain = concatenateArrays([plain, buildLinerTools(context, id + ("linerPlain" ~ r), plans[r], definition, 0)]);
            }
            tools = qUnion(plain);
            notes = append(notes, "Couldn't merge nearby liner windows, so they were cut separately (thin webs may be left).");
        }
    }

    const cutOk = cutTools(context, id + "linerCut", tools, definition.liner);
    if (!cutOk)
    {
        warnings = append(warnings, "Could not cut the liner windows.");
    }

    // Remove what's left of the tools.
    const left = qBodyType(qUnion([tools, qCreatedBy(id + "linerUnion", EntityType.BODY)]), BodyType.SOLID);
    if (size(evaluateQuery(context, left)) > 0)
    {
        opDeleteBodies(context, id + "linerToolCleanup", { "entities" : left });
    }

    // Small fragments the cut split off the liner.
    if (cutOk && definition.removeLinerFragments)
    {
        const pieces = evaluateQuery(context, qBodyType(qUnion([definition.liner, qCreatedBy(id + "linerCut", EntityType.BODY),
                            qCreatedBy(id + "linerExtraCut", EntityType.BODY)]), BodyType.SOLID));
        if (size(pieces) > 1)
        {
            var vols = [];
            var biggest = 0;
            for (var pc in pieces)
            {
                const v = evVolume(context, { "entities" : pc }) / (meter ^ 3);
                vols = append(vols, v);
                biggest = max(biggest, v);
            }
            var drop = [];
            for (var i = 0; i < size(pieces); i += 1)
            {
                if (vols[i] < LINER_FRAGMENT_FRACTION * biggest)
                {
                    drop = append(drop, pieces[i]);
                }
            }
            if (size(drop) > 0)
            {
                opDeleteBodies(context, id + "linerFragments", { "entities" : qUnion(drop) });
                println("Liner: removed " ~ size(drop) ~ " small fragment(s) left by the window cuts.");
            }
            if (size(pieces) - size(drop) > 1)
            {
                warnings = append(warnings, "The liner windows split the liner into " ~ (size(pieces) - size(drop)) ~
                        " separate pieces.");
            }
        }
    }
    return { "warnings" : warnings, "notes" : notes };
}

function cutTools(context is Context, cid is Id, tools is Query, target is Query) returns boolean
{
    var ok = false;
    try silent
    {
        opBoolean(context, cid, {
                    "tools" : tools,
                    "targets" : target,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
        ok = true;
    }
    return ok;
}

// One liner-window tool per mount: the slot width from the bottom curve to the
// top margin, grown by the liner offset, plus `grow` more on every side (used
// for merging nearby windows; shrunk back afterwards).
function buildLinerTools(context is Context, toolId is Id, plan is map, definition is map, grow is number) returns array
{
    const prof = plan.prof;
    const halfW = plan.halfW;
    // buildPrism adds MARGIN_IN past the depth it's given, so take it off here.
    const linerReach = max(definition.linerDepth / meter - MARGIN_IN, 1e-4);
    const lOff = definition.linerOffset / meter + grow;
    var tools = [];
    for (var k = 0; k < size(plan.mounts); k += 1)
    {
        const f = plan.mounts[k].frame;
        const ms = plan.mounts[k].secs;
        const secLinerTop = { "origin" : ms.secT.origin + ms.secT.normal * (prof.linerTopMargin + lOff), "normal" : ms.secT.normal };
        const secLinerBottom = { "origin" : ms.secB.origin - ms.secB.normal * lOff, "normal" : ms.secB.normal };
        tools = append(tools, buildPrismOut(context, toolId + ("m" ~ k),
                    frameBoundary(f, -(halfW + lOff)), frameBoundary(f, halfW + lOff),
                    secLinerBottom, secLinerTop, linerReach, max(MARGIN_OUT, linerReach)));
    }
    return tools;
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

// The pods' cavity-facing faces are exactly (backing + lip) from the wall; rows
// can have different depths. Their edges are the corners the arm can touch.
function findArmContactEdges(context is Context, id is Id, wall is Query, depths is array) returns Query
{
    var top = [];
    for (var f in evaluateQuery(context, qCreatedBy(id, EntityType.FACE)))
    {
        const d = evDistance(context, { "side0" : f, "side1" : wall }).distance / meter;
        for (var dep in depths)
        {
            if (abs(d - dep) < 5e-5)
            {
                top = append(top, f);
                break;
            }
        }
    }
    if (size(top) == 0)
    {
        return qNothing();
    }
    return boundaryEdges(context, qUnion(top));
}

// Edges at both ends of each wiring hole.
function findHoleEdges(context is Context, holeIds is array) returns Query
{
    var faces = [];
    for (var hid in holeIds)
    {
        faces = append(faces, qBodyType(qCreatedBy(hid, EntityType.FACE), BodyType.SOLID));
    }
    const holeFaces = qUnion(faces);
    if (size(evaluateQuery(context, holeFaces)) == 0)
    {
        return qNothing();
    }
    return boundaryEdges(context, holeFaces);
}

// Fillet at full radius, then half radius; returns any warnings.
function filletWithFallback(context is Context, fid is Id, edges is Query, radius is ValueWithUnits, label is string) returns array
{
    if (size(evaluateQuery(context, edges)) == 0)
    {
        return ["No " ~ label ~ " edges found to fillet."];
    }
    var ok = false;
    try silent
    {
        opFillet(context, fid + "full", { "entities" : edges, "radius" : radius });
        ok = true;
    }
    if (ok)
    {
        return [];
    }
    try silent
    {
        opFillet(context, fid + "half", { "entities" : edges, "radius" : radius / 2 });
        ok = true;
    }
    if (ok)
    {
        return ["The " ~ label ~ " fillets only fit at half the set radius."];
    }
    addDebugEntities(context, edges, DebugColor.RED);
    return ["Could not fillet the " ~ label ~ " edges at this radius (tried edges shown in red). Try a smaller radius."];
}

// =====================================================================
// Curve sampling
// =====================================================================

function sampleCurve(context is Context, edge is Query, count is number) returns map
{
    var params = [];
    for (var i = 0; i <= count; i += 1)
    {
        params = append(params, i / count);
    }
    const lines = evEdgeTangentLines(context, {
                "edge" : edge,
                "parameters" : params
            });
    var pts = [];
    var tans = [];
    for (var line in lines)
    {
        pts = append(pts, line.origin / meter);
        tans = append(tans, line.direction);
    }
    return { "pts" : pts, "tans" : tans };
}

function reverseSamples(s is map) returns map
{
    var pts = [];
    var tans = [];
    for (var i = size(s.pts) - 1; i >= 0; i -= 1)
    {
        pts = append(pts, s.pts[i]);
        tans = append(tans, -s.tans[i]);
    }
    return { "pts" : pts, "tans" : tans };
}

// Resamples a polyline to n + 1 points evenly spaced by arc length.
function resampleByArcLength(pts is array, n is number) returns array
{
    const last = size(pts) - 1;
    var cum = [0];
    for (var i = 0; i < last; i += 1)
    {
        cum = append(cum, cum[i] + norm(pts[i + 1] - pts[i]));
    }
    const total = cum[last];
    var out = [];
    var s = 0;
    for (var j = 0; j <= n; j += 1)
    {
        const target = total * j / n;
        while (s < last - 1 && cum[s + 1] < target)
        {
            s += 1;
        }
        const segLen = cum[s + 1] - cum[s];
        const u = segLen > 1e-15 ? (target - cum[s]) / segLen : 0;
        out = append(out, pts[s] + (pts[s + 1] - pts[s]) * u);
    }
    return out;
}

// Point-for-point average of the two curves at equal arc-length fractions.
function midCurve(botPts is array, topPts is array, n is number) returns array
{
    const b = resampleByArcLength(botPts, n);
    const t = resampleByArcLength(topPts, n);
    var out = [];
    for (var i = 0; i <= n; i += 1)
    {
        out = append(out, (b[i] + t[i]) / 2);
    }
    return out;
}

// Point at arc length s along a polyline with cumulative lengths cum.
function pointAt(poly is array, cum is array, s is number) returns Vector
{
    const last = size(poly) - 1;
    if (s <= 0)
    {
        return poly[0];
    }
    if (s >= cum[last])
    {
        return poly[last];
    }
    // Binary search for the segment holding s.
    var lo = 0;
    var hi = last;
    while (hi - lo > 1)
    {
        const mid = floor((lo + hi) / 2);
        if (cum[mid] <= s)
        {
            lo = mid;
        }
        else
        {
            hi = mid;
        }
    }
    const L = cum[lo + 1] - cum[lo];
    const u = L > 1e-15 ? (s - cum[lo]) / L : 0;
    return poly[lo] + (poly[lo + 1] - poly[lo]) * u;
}

// Arc length along the polyline of the point closest to the line through H
// along the socket axis (i.e. where the hub sits on this row, seen along the axis).
function closestToAxisLine(poly is array, cum is array, H is Vector, axis is Vector) returns number
{
    var best = inf;
    var bestS = 0;
    for (var i = 0; i < size(poly) - 1; i += 1)
    {
        const A = poly[i] - H;
        const B = poly[i + 1] - H;
        const a = A - axis * dot(A, axis);
        const b = B - axis * dot(B, axis);
        const d = b - a;
        const dd = dot(d, d);
        var u = dd > 1e-20 ? -dot(a, d) / dd : 0;
        u = min(1, max(0, u));
        const dist = norm(a + d * u);
        if (dist < best)
        {
            best = dist;
            bestS = cum[i] + (cum[i + 1] - cum[i]) * u;
        }
    }
    return bestS;
}

function isEven(k is number) returns boolean
{
    return k - 2 * floor(k / 2) == 0;
}

// =====================================================================
// Per-mount frames (keep each mount's rails parallel)
// =====================================================================

// - up:     socket axis projected onto the wall tangent plane at the mount centre
// - nIn:    wall normal, pointing into the cavity
// - across: perpendicular to both, pointing from mount start to mount end
function mountFrame(context is Context, wall is Query, sgn is number, pStart is Vector, pEnd is Vector, axis is Vector) returns map
{
    const wp = wallPoint(context, wall, (pStart + pEnd) / 2);
    const nIn = wp.normal * sgn;
    var upW = axis - nIn * dot(axis, nIn);
    if (norm(upW) < 1e-9)
    {
        throw regenError("The wall is perpendicular to the socket axis at a mount, so the slot direction can't be set.");
    }
    upW = normalize(upW);
    var across = normalize(cross(upW, nIn));
    if (dot(pEnd - pStart, across) < 0)
    {
        across = -across;
    }
    return { "c" : wp.point, "up" : upW, "nIn" : nIn, "across" : across, "wall" : wall };
}

// Cutting plane of a mount, shifted sideways by `offset` (meters) along its across direction.
function frameBoundary(frame is map, offset is number) returns map
{
    const P = frame.c + frame.across * offset;
    return { "B" : P, "T" : P + frame.up, "nIn" : frame.nIn, "n" : frame.across, "wall" : frame.wall };
}

// =====================================================================
// Geometry helpers
// =====================================================================

function curvePlane(pts is array) returns map
{
    const o = pts[0];
    const n = cross(pts[floor(size(pts) / 2)] - o, pts[size(pts) - 1] - o);
    if (norm(n) < 1e-12)
    {
        throw regenError("A bound curve is straight, so its plane can't be determined.");
    }
    return { "origin" : o, "normal" : normalize(n) };
}

function centroidOf(pts is array) returns Vector
{
    var sum = vector(0, 0, 0);
    for (var p in pts)
    {
        sum = sum + p;
    }
    return sum / size(pts);
}

function perpTo(n is Vector) returns Vector
{
    const a = (abs(n[0]) < 0.9) ? vector(1, 0, 0) : vector(0, 1, 0);
    return normalize(cross(n, a));
}

function linePlane(B is Vector, T is Vector, sec is map) returns Vector
{
    const d = T - B;
    const t = dot(sec.origin - B, sec.normal) / dot(d, sec.normal);
    return B + d * t;
}

// Closest point on the wall and the wall normal there (unitless).
function wallPoint(context is Context, wall is Query, p is Vector) returns map
{
    const res = evDistance(context, {
                "side0" : wall,
                "side1" : p * meter
            });
    const side = res.sides[0];
    const tp = evFaceTangentPlane(context, {
                "face" : qNthElement(wall, side.index),
                "parameter" : side.parameter
            });
    return { "point" : side.point / meter, "normal" : tp.normal };
}

// Same, reaching outMargin behind the wall instead of MARGIN_OUT.
function boundaryEndsOut(context is Context, bnd is map, sec is map, depth is number, outMargin is number) returns array
{
    var base = linePlane(bnd.B, bnd.T, sec);
    var dir = normalize(cross(bnd.n, sec.normal));
    if (dot(dir, bnd.nIn) < 0)
    {
        dir = -dir;
    }
    for (var i = 0; i < 2; i += 1)
    {
        const w = wallPoint(context, bnd.wall, base).point;
        base = base + dir * dot(w - base, dir);
    }
    return [base - dir * outMargin, base + dir * (depth + MARGIN_IN)];
}

function thickenWall(context is Context, opId is Id, wall is Query, thickness is number, sgn is number)
{
    opThicken(context, opId, {
                "entities" : wall,
                "thickness1" : (sgn > 0 ? thickness : 0) * meter,
                "thickness2" : (sgn > 0 ? 0 : thickness) * meter
            });
}

// Sketch of a closed polygon (3D points lying in the section plane).
function polygonSketch(context is Context, sketchId is Id, sec is map, points is array)
{
    const xDir = perpTo(sec.normal);
    const yDir = cross(sec.normal, xDir);
    const sk = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : plane(sec.origin * meter, sec.normal, xDir)
            });
    const n = size(points);
    for (var i = 0; i < n; i += 1)
    {
        const p = points[i];
        const q = points[(i + 1 == n) ? 0 : i + 1];
        skLineSegment(sk, "e" ~ i, {
                    "start" : vector(dot(p - sec.origin, xDir), dot(p - sec.origin, yDir)) * meter,
                    "end" : vector(dot(q - sec.origin, xDir), dot(q - sec.origin, yDir)) * meter
                });
    }
    skSolve(sk);
}

// Cutting tool between two boundaries, from section s0 up to section s1.
function buildPrism(context is Context, toolId is Id, bndA is map, bndB is map, s0 is map, s1 is map, depth is number) returns Query
{
    return buildPrismOut(context, toolId, bndA, bndB, s0, s1, depth, MARGIN_OUT);
}

// Same, reaching outMargin behind the wall (liner tools reach as far out as in,
// so the cut goes right through a liner that curves away from the mount's
// direction instead of leaving a skin on its outer side).
function buildPrismOut(context is Context, toolId is Id, bndA is map, bndB is map, s0 is map, s1 is map, depth is number,
    outMargin is number) returns Query
{
    const a0 = boundaryEndsOut(context, bndA, s0, depth, outMargin);
    const b0 = boundaryEndsOut(context, bndB, s0, depth, outMargin);
    const a1 = boundaryEndsOut(context, bndA, s1, depth, outMargin);
    const b1 = boundaryEndsOut(context, bndB, s1, depth, outMargin);

    polygonSketch(context, toolId + "s0", s0, [a0[0], a0[1], b0[1], b0[0]]);
    polygonSketch(context, toolId + "s1", s1, [a1[0], a1[1], b1[1], b1[0]]);

    opLoft(context, toolId + "loft", {
                "profileSubqueries" : [qSketchRegion(toolId + "s0"), qSketchRegion(toolId + "s1")]
            });
    return qCreatedBy(toolId + "loft", EntityType.BODY);
}

// Rounded-slot wiring hole tool behind one mount, extruded outward along the wall normal.
function buildHoleTool(context is Context, holeId is Id, wall is Query, sgn is number,
    bStart is Vector, bEnd is Vector, tStart is Vector, tEnd is Vector,
    secFloor is map, centered is boolean, floorDist is number, holeW is number, holeL is number, holeDepth is ValueWithUnits,
    startInset is number, extraDepth is number)
{
    const Mb = wallPoint(context, wall, (bStart + bEnd) / 2).point;
    const Mt = wallPoint(context, wall, (tStart + tEnd) / 2).point;
    const span = Mt - Mb;
    const spanLen = norm(span);

    var tC = 0.5;
    if (!centered)
    {
        const tFloor = dot(secFloor.origin - Mb, secFloor.normal) / dot(span, secFloor.normal);
        tC = tFloor + (floorDist + holeL / 2) / spanLen;
    }

    const wp = wallPoint(context, wall, Mb + span * tC);
    const H = wp.point;
    const nIn = wp.normal * sgn;
    const u = normalize(span - nIn * dot(span, nIn)); // along slot height
    const v = cross(nIn, u);                          // across slot

    const sketchNormal = -nIn; // extrude outward, away from the cavity
    const origin = H + nIn * startInset;
    const sk = newSketchOnPlane(context, holeId + "sketch", {
                "sketchPlane" : plane(origin * meter, sketchNormal, v)
            });

    const r = min(holeW, holeL) / 2;
    if (abs(holeW - holeL) < 1e-9)
    {
        skCircle(sk, "c", { "center" : vector(0, 0) * meter, "radius" : r * meter });
    }
    else if (holeL > holeW)
    {
        const h = holeL / 2 - r;
        skLineSegment(sk, "l1", { "start" : vector(-r, -h) * meter, "end" : vector(-r, h) * meter });
        skArc(sk, "a1", { "start" : vector(-r, h) * meter, "mid" : vector(0, h + r) * meter, "end" : vector(r, h) * meter });
        skLineSegment(sk, "l2", { "start" : vector(r, h) * meter, "end" : vector(r, -h) * meter });
        skArc(sk, "a2", { "start" : vector(r, -h) * meter, "mid" : vector(0, -h - r) * meter, "end" : vector(-r, -h) * meter });
    }
    else
    {
        const h = holeW / 2 - r;
        skLineSegment(sk, "l1", { "start" : vector(-h, r) * meter, "end" : vector(h, r) * meter });
        skArc(sk, "a1", { "start" : vector(h, r) * meter, "mid" : vector(h + r, 0) * meter, "end" : vector(h, -r) * meter });
        skLineSegment(sk, "l2", { "start" : vector(h, -r) * meter, "end" : vector(-h, -r) * meter });
        skArc(sk, "a2", { "start" : vector(-h, -r) * meter, "mid" : vector(-h - r, 0) * meter, "end" : vector(-h, r) * meter });
    }
    skSolve(sk);

    opExtrude(context, holeId + "extrude", {
                "entities" : qSketchRegion(holeId + "sketch"),
                "direction" : sketchNormal,
                "endBound" : BoundingType.BLIND,
                "endDepth" : holeDepth + (startInset + extraDepth) * meter
            });
}
