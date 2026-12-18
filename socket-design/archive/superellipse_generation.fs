FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Superellipse custom feature
//
// Generates a closed superellipse profile on a chosen plane, driven by
// major axis width, minor axis height, and exponent n:
//
//   |x/a|^n + |y/b|^n = 1
//
// n = 2      -> true ellipse
// n < 2      -> pinched, diamond-like corners
// n > 2      -> flattened, rounded-rectangle-like ("squircle")
//
// Built via 3D point sampling + opFitSpline. opFitSpline creates a closed
// spline automatically when the first and last points coincide, so no
// separate sketch step is needed.

// ---- Local bound specs ----
// LengthBoundSpec requires the FIRST unit entry to carry [min, default, max];
// every other unit entry gets just a single default value.

const POSITIVE_LENGTH_BOUNDS =
{
    (meter)      : [0, 0.05, 500],
    (centimeter) : 5,
    (millimeter) : 50,
    (inch)       : 2,
    (foot)       : 0.2
} as LengthBoundSpec;

// ---- Self-contained math helpers ----
// pow(), sign(), and ln() are not reliably available by name in this
// FeatureScript version, so these are built from sqrt() and basic
// arithmetic only, using exponentiation by squaring (integer part) plus
// a square-root ladder (fractional part, via binary expansion). This is
// a standard, numerically stable technique and needs no logarithms.

function powReal(base is number, exponent is number) returns number
{
    if (base == 0)
    {
        return 0;
    }

    var intPart = floor(exponent);
    var fracPart = exponent - intPart;

    // Integer part: exponentiation by squaring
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

    // Fractional part: square-root ladder over the binary digits of fracPart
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
    if (value > 0)
    {
        return 1;
    }
    if (value < 0)
    {
        return -1;
    }
    return 0;
}

annotation { "Feature Type Name" : "Superellipse" }
export const superellipse = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Sketch plane", "Filter" : EntityType.FACE }
        definition.sketchPlane is Query;

        annotation { "Name" : "Width (major axis, full)" }
        isLength(definition.width, POSITIVE_LENGTH_BOUNDS);

        annotation { "Name" : "Height (minor axis, full)" }
        isLength(definition.height, POSITIVE_LENGTH_BOUNDS);

        annotation { "Name" : "Exponent n (2 = ellipse, higher = flatter/squarer)" }
        isReal(definition.exponent, POSITIVE_REAL_BOUNDS);

        annotation { "Name" : "Points per quadrant (higher = smoother)" }
        isInteger(definition.pointsPerQuadrant, POSITIVE_COUNT_BOUNDS);
    }
    {
        const plane = evPlane(context, { "face" : definition.sketchPlane });
        // Plane only stores origin, normal, and x — the in-plane y-axis
        // isn't a stored field, it has to be derived.
        const yAxis = cross(plane.normal, plane.x);

        const a = definition.width / 2;   // Length
        const b = definition.height / 2;  // Length
        const n = definition.exponent;    // unitless real
        const ptsPerQuadrant = definition.pointsPerQuadrant;
        const totalPoints = ptsPerQuadrant * 4;

        var points = [];

        for (var i = 0; i < totalPoints; i += 1)
        {
            const t = (i * (360 / totalPoints)) * degree;
            const cosT = cos(t);
            const sinT = sin(t);

            const xUnitless = signReal(cosT) * powReal(abs(cosT), 2 / n);
            const yUnitless = signReal(sinT) * powReal(abs(sinT), 2 / n);

            // Build the 3D world point from the plane's origin and in-plane axes.
            const worldPoint = plane.origin + (xUnitless * a) * plane.x + (yUnitless * b) * yAxis;
            points = append(points, worldPoint);
        }

        // Close the loop explicitly by repeating the first point.
        points = append(points, points[0]);

        opFitSpline(context, id + "superellipseSpline", {
            "points" : points
        });
    });