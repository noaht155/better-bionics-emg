FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Stacked superellipses
//
// Generates N superellipse curves stacked along a chosen plane's normal
// (or its reverse), evenly spaced from the plane (z = 0) to the top
// (z = totalHeight). The number of stations is set directly by "count",
// and the per-station parameter rows below auto-resize to match it via
// the Editing Logic Function.
//
// Each station is independently controlled:
//   major axis width, minor axis width, axial tilt (shared by both axes),
//   X/Y position offset from the plane's origin, and exponent n
//   (n = 2 -> true ellipse, n < 2 -> pinched, n > 2 -> squircle-like).
//
// Optionally lofts the stacked curves into a surface or solid.

// ---- Output type ----
// SURFACE_ONLY listed first so it is the default selection.
export enum StackedLoftOutputType
{
    annotation { "Name" : "Surface" }
    SURFACE_ONLY,
    annotation { "Name" : "Solid" }
    SOLID,
    annotation { "Name" : "None (curves only)" }
    NONE
}

// ---- Local bound specs ----
// LengthBoundSpec requires the FIRST unit entry to carry [min, default, max];
// every other unit entry gets just a single default value.

const POSITIVE_LENGTH_BOUNDS =
{
    (meter)      : [0, 0.05, 500],
    (centimeter) : 5,
    (millimeter) : 20,
    (inch)       : 0.75,
    (foot)       : 0.1
} as LengthBoundSpec;

const OFFSET_LENGTH_BOUNDS =
{
    (meter)      : [-0.5, 0, 0.5],
    (centimeter) : 0,
    (millimeter) : 0,
    (inch)       : 0,
    (foot)       : 0
} as LengthBoundSpec;

const TILT_ANGLE_BOUNDS =
{
    (degree) : [-360, 0, 360],
    (radian) : 0
} as AngleBoundSpec;

// ---- Self-contained math helpers (same technique as the other superellipse features) ----

function powReal(base is number, exponent is number) returns number
{
    if (base == 0)
    {
        return 0;
    }

    var intPart = floor(exponent);
    var fracPart = exponent - intPart;

    var result = 1.0;
    var squaredBase = base;
    var remainingInt = intPart;
    while (remainingInt > 0)
    {
        const half = floor(remainingInt / 2);
        if (remainingInt - half * 2 == 1)
        {
            result = result * squaredBase;
        }
        squaredBase = squaredBase * squaredBase;
        remainingInt = half;
    }

    var root = base;
    var remainingFrac = fracPart;
    for (var i = 0; i < 40; i += 1)
    {
        root = sqrt(root);
        remainingFrac = remainingFrac * 2;
        if (remainingFrac >= 1)
        {
            result = result * root;
            remainingFrac = remainingFrac - 1;
        }
    }

    return result;
}

function signReal(value is number) returns number
{
    if (value > 0) { return 1; }
    if (value < 0) { return -1; }
    return 0;
}

// Default values for a newly-added station row: circle (major == minor),
// centered on the plane origin, no tilt, n = 2 (pure ellipse).
function defaultEllipseEntry() returns map
{
    return {
        "majorAxis" : 20 * millimeter,
        "minorAxis" : 20 * millimeter,
        "tilt"      : 0 * degree,
        "xOffset"   : 0 * millimeter,
        "yOffset"   : 0 * millimeter,
        "exponent"  : 2.0
    };
}

// ---- Editing logic: keeps definition.ellipses in sync with definition.count ----
// Existing rows (up to the smaller of old/new count) keep their values;
// new rows get defaultEllipseEntry(); extra rows beyond the new count are dropped.
export function updateStackedSuperellipses(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean) returns map
{
    const targetCount = definition.count;
    const currentCount = size(definition.ellipses);

    var newEllipses = [];
    for (var i = 0; i < targetCount; i += 1)
    {
        if (i < currentCount)
        {
            newEllipses = append(newEllipses, definition.ellipses[i]);
        }
        else
        {
            newEllipses = append(newEllipses, defaultEllipseEntry());
        }
    }
    definition.ellipses = newEllipses;

    return definition;
}

annotation { "Feature Type Name" : "Stacked superellipses", "Editing Logic Function" : "updateStackedSuperellipses" }
export const stackedSuperellipses = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Source plane", "Filter" : EntityType.FACE, "MaxNumberOfPicks" : 1 }
        definition.sourcePlane is Query;

        annotation { "Name" : "Flip stack direction" }
        definition.flipDirection is boolean;

        annotation { "Name" : "Total height" }
        isLength(definition.totalHeight, POSITIVE_LENGTH_BOUNDS);

        annotation { "Name" : "Frequency (number of superellipses)" }
        isInteger(definition.count, POSITIVE_COUNT_BOUNDS);

        annotation { "Name" : "Points per quadrant (curve smoothness)" }
        isInteger(definition.pointsPerQuadrant, POSITIVE_COUNT_BOUNDS);

        annotation { "Name" : "Superellipses", "Item name" : "Ellipse" }
        definition.ellipses is array;
        for (var ellipse in definition.ellipses)
        {
            annotation { "Name" : "Major axis width" }
            isLength(ellipse.majorAxis, POSITIVE_LENGTH_BOUNDS);

            annotation { "Name" : "Minor axis width" }
            isLength(ellipse.minorAxis, POSITIVE_LENGTH_BOUNDS);

            annotation { "Name" : "Axial tilt" }
            isAngle(ellipse.tilt, TILT_ANGLE_BOUNDS);

            annotation { "Name" : "X position offset" }
            isLength(ellipse.xOffset, OFFSET_LENGTH_BOUNDS);

            annotation { "Name" : "Y position offset" }
            isLength(ellipse.yOffset, OFFSET_LENGTH_BOUNDS);

            annotation { "Name" : "Exponent n (2 = ellipse)" }
            isReal(ellipse.exponent, POSITIVE_REAL_BOUNDS);
        }

        annotation { "Name" : "Output type" }
        definition.outputType is StackedLoftOutputType;

        annotation { "Name" : "Keep station curves (uncheck to auto-delete after lofting)", "Default" : true }
        definition.keepCurves is boolean;
    }
    {
        const plane = evPlane(context, { "face" : definition.sourcePlane });
        const yAxis = cross(plane.normal, plane.x);
        const stackAxis = plane.normal * (definition.flipDirection ? -1 : 1);

        const count = definition.count;
        const totalHeight = definition.totalHeight;
        const ptsPerQuadrant = definition.pointsPerQuadrant;
        const totalPoints = ptsPerQuadrant * 4;

        var profiles = [];

        for (var i = 0; i < count; i += 1)
        {
            const ellipse = definition.ellipses[i];

            // Evenly spaced from the plane (z=0) to the top (z=totalHeight);
            // a single station sits right on the plane.
            const zFrac = (count == 1) ? 0 : (i / (count - 1));

            const stationOrigin = plane.origin
                + (zFrac * totalHeight) * stackAxis
                + ellipse.xOffset * plane.x
                + ellipse.yOffset * yAxis;

            const a = ellipse.majorAxis / 2;   // semi-major
            const b = ellipse.minorAxis / 2;   // semi-minor
            const n = ellipse.exponent;
            const tilt = ellipse.tilt;

            var worldPoints = [];
            for (var k = 0; k < totalPoints; k += 1)
            {
                const t = (k * (360 / totalPoints)) * degree;
                const cosT = cos(t);
                const sinT = sin(t);

                const xLocal = signReal(cosT) * powReal(abs(cosT), 2 / n) * a;
                const yLocal = signReal(sinT) * powReal(abs(sinT), 2 / n) * b;

                // Shared tilt: rotates the whole ellipse, major and minor
                // axes stay locked together (no independent per-axis tilt).
                const xTilt = xLocal * cos(tilt) - yLocal * sin(tilt);
                const yTilt = xLocal * sin(tilt) + yLocal * cos(tilt);

                const worldPoint = stationOrigin + xTilt * plane.x + yTilt * yAxis;
                worldPoints = append(worldPoints, worldPoint);
            }

            worldPoints = append(worldPoints, worldPoints[0]); // close the loop

            opFitSpline(context, id + ("ellipseCurve" ~ i), {
                "points" : worldPoints
            });

            profiles = append(profiles, qCreatedBy(id + ("ellipseCurve" ~ i), EntityType.EDGE));
        }

        if (definition.outputType == StackedLoftOutputType.SURFACE_ONLY)
        {
            opLoft(context, id + "loft1", {
                "profileSubqueries" : profiles,
                "bodyType" : ToolBodyType.SURFACE
            });
        }
        else if (definition.outputType == StackedLoftOutputType.SOLID)
        {
            opLoft(context, id + "loft1", {
                "profileSubqueries" : profiles
            });
        }

        if (!definition.keepCurves)
        {
            opDeleteBodies(context, id + "cleanupCurves", {
                "entities" : qUnion(profiles)
            });
        }
    });