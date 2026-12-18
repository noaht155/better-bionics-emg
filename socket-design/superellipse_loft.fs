FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Loft from superellipse stations (editable)
//
// The imported CSV rows land in a mutable, per-station array in the
// feature dialog. The major/minor axis offsets are applied AT IMPORT TIME,
// so every value shown in the station table is final (CSV + offset), and
// the loft uses the table values exactly as written -- no offset is added
// again at regen.
//
// The table is (re)built from CSV + offsets when:
//   - the feature is first created,
//   - "Re-import stations from CSV" is checked, or
//   - the major or minor axis offset is changed.
// Any of those overwrite every UNLOCKED row. Rows with "Lock" checked are
// kept exactly as they are (matched by row position), so a fixed
// quick-disconnect size on the top station survives offset tweaks and
// re-imports. Unlocked hand edits persist until the next rebuild.
//
// Centroid points: with "Create station centroid points" on, a point body is
// made at the centre of each station that has "Centroid point" checked. A
// superellipse is symmetric about its centre, so the centroid is just
// (Center X, Center Y) at the station's final height (including any added
// height). Axis lengths, tilt and offsets don't move it. Other sketches can
// pick these points up with Use / project.
//
// Axis end points: with "Create axis end points" on, four point bodies are
// made on each station that has "Axis end points" checked -- one at each end
// of the major axis and one at each end of the minor axis. They sit exactly
// on the profile (the superellipse passes through (+/-a, 0) and (0, +/-b) for
// any exponent n), rotated by the station tilt and including global and
// per-station offsets, at the station's final height.
//
// CSV columns (unchanged): station_pct, z_mm, center_x_mm, center_y_mm,
// major_axis_mm, minor_axis_mm, tilt_deg, exponent_n, rmse_mm.
// major_axis_mm / minor_axis_mm are SEMI-axis (half-length) values as
// written by the Python fitter -- used directly, not divided by 2.
// station_pct and rmse_mm are not imported.
//
// Sculpting mode: Manual lofts the table as it is. Automated takes the shape
// and length from a second CSV in the same format (the slicer's patient fit)
// while the table keeps the first file's values. The
// station count, order and curve ids still come from the table, so features
// further down the tree keep their references. Stations are matched by their
// position between the first and last station, so the second file can have a
// different number of rows. Fit influence 1 = second file only, 0 = table
// only. The length comes from the second file too, so added height does
// nothing at influence 1. A row with "Lock" checked keeps its own size, centre,
// tilt and exponent, but its height still follows the fit. "Adjust this
// station" moves one side at a time on top of the fit, for pressure points;
// the manual per-station offsets are left out. Rows of the second file that
// fall between the table's stations become extra loft sections with ids of
// their own, so a closer fit doesn't change the table's curves. Per-station offsets are added on top of the fit.

// Arm solid: "Also make the arm" (Automated only) turns the slicer's _arm.csv
// into the arm as a solid in the same frame, whatever the fit influence.
// Subtract it from the enclosed inside of the shell and what is left is the
// liner. The loft and its ids don't depend on it: if the arm fails, the
// feature only warns.

// MANUAL first, so features made before this option keep working as they did.
export enum SculptingMode
{
    annotation { "Name" : "Manual" }
    MANUAL,
    annotation { "Name" : "Automated (fit to patient)" }
    AUTOMATED
}

// SURFACE_ONLY listed first so it is the default selection.
export enum LoftOutputType
{
    annotation { "Name" : "Surface only" }
    SURFACE_ONLY,
    annotation { "Name" : "Solid" }
    SOLID,
    annotation { "Name" : "None (curves only)" }
    NONE
}

const TILT_ANGLE_BOUNDS =
{
    (degree) : [-360, 0, 360],
    (radian) : 0
} as AngleBoundSpec;

const PLUG_SPACING_BOUNDS =
{
    (meter) : [0.001, 0.005, 0.1],
    (millimeter) : 5,
    (inch) : 0.2
} as LengthBoundSpec;

const FIT_INFLUENCE_BOUNDS =
{
    (unitless) : [0, 1, 1]
} as RealBoundSpec;

// ZERO_DEFAULT_LENGTH_BOUNDS (used for the per-station offsets) comes from
// onshape/std/valueBounds.fs via common.fs -- don't redeclare it here.

// ---- Self-contained math helpers ----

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

// ---- Fit CSV helpers ----

function mix(from, to, w is number)
{
    return from + (to - from) * w;
}

function readFitRows(table) returns array
{
    if (table == undefined || table.csvData == undefined || size(table.csvData) < 3)
    {
        throw regenError("Select a fit CSV with at least two stations.", ["fitTable"]);
    }
    const rows = table.csvData;
    // The slicer's offsets CSV also has 9 columns, so check the header.
    if (size(rows[0]) < 8 || !(rows[0][4] is string) || !match(rows[0][4], ".*major_axis_mm.*").hasMatch)
    {
        throw regenError("The fit CSV has to be a stations file (with a major_axis_mm column), not an offsets file.", ["fitTable"]);
    }

    var fit = [];
    for (var i = 1; i < size(rows); i += 1)
    {
        const row = rows[i];
        if (size(row) < 8 || !(row[1] is number))
        {
            continue;
        }
        const z = row[1] * millimeter;
        if (size(fit) > 0 && z <= fit[size(fit) - 1].z)
        {
            throw regenError("The fit CSV's heights have to increase from row to row.", ["fitTable"]);
        }
        var next = {
            "z"    : z,
            "cx"   : row[2] * millimeter,
            "cy"   : row[3] * millimeter,
            "a"    : row[4] * millimeter,
            "b"    : row[5] * millimeter,
            "tilt" : row[6] * degree,
            "n"    : row[7]
        };
        if (size(fit) > 0)
        {
            next = alignToTilt(next, fit[size(fit) - 1].tilt);
        }
        fit = append(fit, next);
    }
    if (size(fit) < 2)
    {
        throw regenError("The fit CSV needs at least two stations.", ["fitTable"]);
    }
    return fit;
}

// The same superellipse can be written with its tilt 180 degrees off, or 90
// degrees off with the axes swapped. Returns the version nearest the given
// tilt, otherwise the curve's start point jumps and twists the loft.
function alignToTilt(row is map, tilt is ValueWithUnits) returns map
{
    const quarters = round((tilt - row.tilt) / (90 * degree));
    var out = row;
    out.tilt = row.tilt + quarters * 90 * degree;
    if (quarters - 2 * floor(quarters / 2) == 1)
    {
        out.a = row.b;
        out.b = row.a;
    }
    return out;
}

function sectionPoints(section is map, totalPoints is number) returns array
{
    var points = [];
    for (var k = 0; k < totalPoints; k += 1)
    {
        const t = (k * (360 / totalPoints)) * degree;
        const cosT = cos(t);
        const sinT = sin(t);

        const xLocal = signReal(cosT) * powReal(abs(cosT), 2 / section.n) * section.a;
        const yLocal = signReal(sinT) * powReal(abs(sinT), 2 / section.n) * section.b;

        const xWorld = section.cx + xLocal * cos(section.tilt) - yLocal * sin(section.tilt);
        const yWorld = section.cy + xLocal * sin(section.tilt) + yLocal * cos(section.tilt);

        points = append(points, vector(xWorld, yWorld, section.z));
    }
    return append(points, points[0]); // close the loop
}

// The fit at a point between two stations, plus what the stations either side
// differ from the fit by (locks, adjustments, influence), blended.
function sectionBetween(fit is map, below is map, belowFit is map, above is map, aboveFit is map, w is number) returns map
{
    var out = {};
    for (var key in ["z", "cx", "cy", "a", "b", "tilt", "n"])
    {
        out[key] = fit[key] + mix(below[key] - belowFit[key], above[key] - aboveFit[key], w);
    }
    return out;
}

// Sections lofted between each pair of stations. Changing it moves every face
// pick on the shell once.
const SECTIONS_PER_GAP = 7;

// Catmull-Rom through the sections (z as the parameter), so the in-between
// sections follow the same smooth path a loft through the stations would.
function smoothBetween(rows is array, i is number, w is number) returns map
{
    const last = size(rows) - 1;
    const lo = rows[i];
    const hi = rows[i + 1];
    const before = rows[max(i - 1, 0)];
    const after = rows[min(i + 2, last)];
    const dz = hi.z - lo.z;
    const h00 = 2 * w * w * w - 3 * w * w + 1;
    const h10 = w * w * w - 2 * w * w + w;
    const h01 = -2 * w * w * w + 3 * w * w;
    const h11 = w * w * w - w * w;
    var out = { "z" : mix(lo.z, hi.z, w) };
    for (var key in ["cx", "cy", "a", "b", "tilt", "n"])
    {
        const slopeLo = (hi[key] - before[key]) / (hi.z - before.z);
        const slopeHi = (after[key] - lo[key]) / (after.z - lo.z);
        out[key] = h00 * lo[key] + h10 * dz * slopeLo + h01 * hi[key] + h11 * dz * slopeHi;
    }
    return out;
}

// fitAt, but smooth between the fit rows instead of straight.
function smoothFitAt(fit is array, along is number) returns map
{
    const top = size(fit) - 1;
    const z = mix(fit[0].z, fit[top].z, min(max(along, 0), 1));
    var k = 0;
    while (k < top - 1 && z > fit[k + 1].z)
    {
        k += 1;
    }
    return smoothBetween(fit, k, (z - fit[k].z) / (fit[k + 1].z - fit[k].z));
}

// along: 0 at the first station, 1 at the last
function fitAt(fit is array, along is number) returns map
{
    const top = size(fit) - 1;
    const z = mix(fit[0].z, fit[top].z, min(max(along, 0), 1));
    var k = 0;
    while (k < top - 1 && z > fit[k + 1].z)
    {
        k += 1;
    }
    const lower = fit[k];
    const upper = fit[k + 1];
    const w = (z - lower.z) / (upper.z - lower.z);
    return {
        "z"    : z,
        "cx"   : mix(lower.cx, upper.cx, w),
        "cy"   : mix(lower.cy, upper.cy, w),
        "a"    : mix(lower.a, upper.a, w),
        "b"    : mix(lower.b, upper.b, w),
        "tilt" : mix(lower.tilt, upper.tilt, w),
        "n"    : mix(lower.n, upper.n, w)
    };
}

// One ring per CSV row: z_mm, x1_mm, y1_mm, x2_mm, y2_mm...
function makeArmSolid(context is Context, id is Id, table)
{
    if (table == undefined || table.csvData == undefined || size(table.csvData) < 3)
    {
        throw "No arm outlines";
    }
    const rows = table.csvData;
    const columns = size(rows[0]);
    if (columns < 17)
    {
        throw "Not an arm outline file";
    }

    // A solid loft needs faces as profiles, so each ring is a sketch region.
    var profiles = [];
    var sketches = [];
    for (var i = 1; i < size(rows); i += 1)
    {
        const row = rows[i];
        if (size(row) < columns || !(row[0] is number))
        {
            continue;
        }
        var points = [];
        for (var c = 1; c + 1 < columns; c += 2)
        {
            points = append(points, vector(row[c], row[c + 1]) * millimeter);
        }
        points = append(points, points[0]); // close the loop

        const ringId = id + ("ring" ~ i);
        const ring = newSketchOnPlane(context, ringId, {
                    "sketchPlane" : plane(vector(0, 0, row[0]) * millimeter, vector(0, 0, 1), vector(1, 0, 0))
                });
        skFitSpline(ring, "outline", { "points" : points });
        skSolve(ring);
        profiles = append(profiles, qSketchRegion(ringId));
        sketches = append(sketches, qCreatedBy(ringId, EntityType.BODY));
    }

    opLoft(context, id + "solid", { "profileSubqueries" : profiles });
    opDeleteBodies(context, id + "cleanupRings", { "entities" : qUnion(sketches) });
    setProperty(context, { "entities" : qCreatedBy(id + "solid", EntityType.BODY), "propertyType" : PropertyType.NAME, "value" : "arm" });
    // Liner split + locks finds the arm by this attribute, so it needs no pick.
    setAttribute(context, { "entities" : qCreatedBy(id + "solid", EntityType.BODY), "name" : "socketArm", "attribute" : true });
}

// ---- Editing logic: builds the station table from CSV + offsets ----
export function updateLoftStations(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean) returns map
{
    var shouldRebuild = isCreating;

    if (!isCreating)
    {
        // One-time migration for instances made with the old script, where
        // the table held raw CSV values and the global offset was added at
        // regen. On the first dialog edit, bake that offset into the rows so
        // the geometry stays identical under the new model. Until then, the
        // regen code keeps using the old behaviour (see offsetsBakedIn below).
        if (definition.offsetsBakedIn != true)
        {
            var migrated = [];
            for (var s in definition.stations)
            {
                var m = s;
                if (s.majorAxis != undefined) { m.majorAxis = s.majorAxis + oldDefinition.majorOffset; }
                if (s.minorAxis != undefined) { m.minorAxis = s.minorAxis + oldDefinition.minorOffset; }
                migrated = append(migrated, m);
            }
            definition.stations = migrated;
            definition.offsetsBakedIn = true;
        }

        const triggeredReimport = definition.reimportFromCsv && !oldDefinition.reimportFromCsv;
        const majorOffsetChanged = !tolerantEquals(definition.majorOffset, oldDefinition.majorOffset);
        const minorOffsetChanged = !tolerantEquals(definition.minorOffset, oldDefinition.minorOffset);
        shouldRebuild = triggeredReimport || majorOffsetChanged || minorOffsetChanged;
    }

    if (shouldRebuild)
    {
        const rows = definition.stationTable.csvData;
        // Current table (including any lock just toggled) -- locked rows
        // are carried over untouched, matched by row position.
        const currentStations = (definition.stations == undefined) ? [] : definition.stations;
        const csvStationCount = (rows == undefined) ? 0 : max(size(rows) - 1, 0);

        var newStations = [];
        if (rows != undefined)
        {
            for (var i = 1; i < size(rows); i += 1)
            {
                const stationIndex = i - 1;
                if (stationIndex < size(currentStations) && currentStations[stationIndex].locked == true)
                {
                    newStations = append(newStations, currentStations[stationIndex]);
                    continue;
                }

                // Per-station sculpting offsets and the point checkboxes are
                // user choices, not CSV data, so they carry over on rebuild.
                const prev = (stationIndex < size(currentStations)) ? currentStations[stationIndex] : {};
                const prevUseLocal = prev.useLocalOffset == true;

                const row = rows[i];
                newStations = append(newStations, {
                    "locked"           : false,
                    "makeCentroid"     : prev.makeCentroid == true,   // new rows default off
                    "makeAxisEnds"     : prev.makeAxisEnds == true,   // new rows default off
                    "useLocalOffset"   : prevUseLocal,
                    "localMajorOffset" : (prev.localMajorOffset != undefined) ? prev.localMajorOffset : 0 * millimeter,
                    "reliefMajorPos"  : (prev.reliefMajorPos != undefined) ? prev.reliefMajorPos : 0 * millimeter,
                    "reliefMajorNeg"  : (prev.reliefMajorNeg != undefined) ? prev.reliefMajorNeg : 0 * millimeter,
                    "reliefMinorPos"  : (prev.reliefMinorPos != undefined) ? prev.reliefMinorPos : 0 * millimeter,
                    "reliefMinorNeg"  : (prev.reliefMinorNeg != undefined) ? prev.reliefMinorNeg : 0 * millimeter,
                    "adjustFit"        : prev.adjustFit == true,
                    "localMinorOffset" : (prev.localMinorOffset != undefined) ? prev.localMinorOffset : 0 * millimeter,
                    "stationZ"  : row[1] * millimeter,
                    "centerX"   : row[2] * millimeter,
                    "centerY"   : row[3] * millimeter,
                    // Offsets baked in here -- the table shows final values.
                    "majorAxis" : row[4] * millimeter + definition.majorOffset,
                    "minorAxis" : row[5] * millimeter + definition.minorOffset,
                    "tilt"      : row[6] * degree,
                    "exponent"  : row[7]
                });
            }
        }

        // Keep any locked rows that sit past the end of the CSV (e.g. a
        // station you added by hand) instead of silently dropping them.
        for (var k = csvStationCount; k < size(currentStations); k += 1)
        {
            if (currentStations[k].locked == true)
            {
                newStations = append(newStations, currentStations[k]);
            }
        }

        definition.stations = newStations;
        definition.reimportFromCsv = false;
        definition.offsetsBakedIn = true;
    }

    return definition;
}

annotation { "Feature Type Name" : "Loft from superellipse stations", "Editing Logic Function" : "updateLoftStations" }
export const loftFromSuperellipseStations = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Superellipse station data (CSV)" }
        definition.stationTable is TableData;

        annotation { "Name" : "Re-import stations from CSV (overwrites the table below)" }
        definition.reimportFromCsv is boolean;

        // Internal flag: false on instances created by the old script (global
        // offset still added at regen), true once offsets live in the table.
        annotation { "Name" : "Offsets baked into table (internal)", "UIHint" : UIHint.ALWAYS_HIDDEN, "Default" : false }
        definition.offsetsBakedIn is boolean;

        annotation { "Name" : "Major axis offset (applied to CSV; overwrites table)", "Default" : 0 }
        isLength(definition.majorOffset, LENGTH_BOUNDS);

        annotation { "Name" : "Minor axis offset (applied to CSV; overwrites table)", "Default" : 0 }
        isLength(definition.minorOffset, LENGTH_BOUNDS);

        annotation { "Name" : "Sculpting" }
        definition.sculpting is SculptingMode;

        if (definition.sculpting == SculptingMode.AUTOMATED)
        {
            annotation { "Name" : "Patient fit stations (CSV)" }
            definition.fitTable is TableData;

            annotation { "Name" : "Fit influence (0 = table, 1 = fit CSV)" }
            isReal(definition.fitInfluence, FIT_INFLUENCE_BOUNDS);

            annotation { "Name" : "Fit offset (added to both semi-axes of the fit)" }
            isLength(definition.fitOffset, ZERO_DEFAULT_LENGTH_BOUNDS);

            annotation { "Name" : "Also make the arm (solid, to cut a liner with)", "Default" : false }
            definition.makeArm is boolean;

            if (definition.makeArm)
            {
                annotation { "Name" : "Arm outlines (CSV ending in _arm)" }
                definition.armTable is TableData;
            }
        }

        annotation { "Name" : "Expected spacing (for validation only)" }
        isLength(definition.spacing, LENGTH_BOUNDS);

        annotation { "Name" : "Added height (distributed evenly across stations)", "Default" : 0 }
        isLength(definition.addedHeight, LENGTH_BOUNDS);

        annotation { "Name" : "Points per quadrant (curve smoothness)" }
        isInteger(definition.pointsPerQuadrant, POSITIVE_COUNT_BOUNDS);

        annotation { "Name" : "Create station centroid points", "Default" : false }
        definition.makeCentroids is boolean;

        annotation { "Name" : "Create axis end points (4 per station)", "Default" : false }
        definition.makeAxisPoints is boolean;

        annotation { "Name" : "Also make the insert (the solid inside the loft, named socket insert)", "Default" : false }
        definition.makeInsert is boolean;

        annotation { "Name" : "Plug points between the bottom two stations", "Default" : false }
        definition.makePlugPoints is boolean;

        if (definition.makePlugPoints)
        {
            annotation { "Name" : "Plug point spacing" }
            isLength(definition.plugSpacing, PLUG_SPACING_BOUNDS);
        }

        annotation { "Name" : "Stations", "Item name" : "Station" }
        definition.stations is array;
        for (var station in definition.stations)
        {
            annotation { "Name" : "Lock (keep these values on offset change / re-import)", "Default" : false }
            station.locked is boolean;

            if (definition.makeCentroids)
            {
                annotation { "Name" : "Centroid point", "Default" : false }
                station.makeCentroid is boolean;
            }

            if (definition.makeAxisPoints)
            {
                annotation { "Name" : "Axis end points", "Default" : false }
                station.makeAxisEnds is boolean;
            }

            annotation { "Name" : "Station height (Z)" }
            isLength(station.stationZ, LENGTH_BOUNDS);

            annotation { "Name" : "Center X" }
            isLength(station.centerX, LENGTH_BOUNDS);

            annotation { "Name" : "Center Y" }
            isLength(station.centerY, LENGTH_BOUNDS);

            annotation { "Name" : "Major axis (semi-axis length, final)" }
            isLength(station.majorAxis, LENGTH_BOUNDS);

            annotation { "Name" : "Minor axis (semi-axis length, final)" }
            isLength(station.minorAxis, LENGTH_BOUNDS);

            annotation { "Name" : "Tilt" }
            isAngle(station.tilt, TILT_ANGLE_BOUNDS);

            annotation { "Name" : "Exponent n (2 = ellipse)" }
            isReal(station.exponent, POSITIVE_REAL_BOUNDS);

            if (definition.sculpting == SculptingMode.AUTOMATED)
            {
                annotation { "Name" : "Adjust this station (+ relieves, - tightens)", "Default" : false }
                station.adjustFit is boolean;

                if (station.adjustFit)
                {
                    annotation { "Name" : "Major axis, + end (near +X)" }
                    isLength(station.reliefMajorPos, ZERO_DEFAULT_LENGTH_BOUNDS);

                    annotation { "Name" : "Major axis, - end (near -X)" }
                    isLength(station.reliefMajorNeg, ZERO_DEFAULT_LENGTH_BOUNDS);

                    annotation { "Name" : "Minor axis, + end (near +Y)" }
                    isLength(station.reliefMinorPos, ZERO_DEFAULT_LENGTH_BOUNDS);

                    annotation { "Name" : "Minor axis, - end (near -Y)" }
                    isLength(station.reliefMinorNeg, ZERO_DEFAULT_LENGTH_BOUNDS);
                }
            }
            else
            {
                annotation { "Name" : "Per-station offset (sculpting)", "Default" : false }
                station.useLocalOffset is boolean;

                if (station.useLocalOffset)
                {
                    annotation { "Name" : "Station major offset" }
                    isLength(station.localMajorOffset, ZERO_DEFAULT_LENGTH_BOUNDS);

                    annotation { "Name" : "Station minor offset" }
                    isLength(station.localMinorOffset, ZERO_DEFAULT_LENGTH_BOUNDS);
                }
            }
        }

        annotation { "Name" : "Output type" }
        definition.outputType is LoftOutputType;

        annotation { "Name" : "Keep station curves (uncheck to auto-delete after lofting)", "Default" : true }
        definition.keepCurves is boolean;
    }
    {
        // Spacing validation against the (possibly hand-edited) station heights.
        var stationZs = [];
        for (var station in definition.stations)
        {
            stationZs = append(stationZs, station.stationZ);
        }

        for (var j = 1; j < size(stationZs); j += 1)
        {
            const actualGap = abs(stationZs[j] - stationZs[j - 1]);
            if (abs(actualGap - definition.spacing) > 0.5 * millimeter)
            {
                println("Warning: station gap " ~ toString(actualGap) ~ " does not match declared spacing " ~ toString(definition.spacing));
            }
        }

        var profiles = [];
        const ptsPerQuadrant = definition.pointsPerQuadrant;
        const totalPoints = ptsPerQuadrant * 4;
        const stationCount = size(definition.stations);

        // Added height is stretched evenly across the gaps: station 0 stays
        // put, the last station rises by the full addedHeight.
        const extraPerGap = (stationCount > 1) ? (definition.addedHeight / (stationCount - 1)) : (0 * millimeter);

        // Legacy instances (not yet migrated) still get the global offset at
        // regen, exactly like the old script. Migrated/new ones already have
        // it in the table.
        const legacyOffsets = definition.offsetsBakedIn != true;
        const globalMajor = legacyOffsets ? definition.majorOffset : 0 * millimeter;
        const globalMinor = legacyOffsets ? definition.minorOffset : 0 * millimeter;

        const useFit = definition.sculpting == SculptingMode.AUTOMATED;
        var fitRows = useFit ? readFitRows(definition.fitTable) : [];
        const tableLength = (stationCount > 1) ? stationZs[stationCount - 1] - stationZs[0] : 0 * millimeter;
        if (useFit && tableLength <= 0 * millimeter)
        {
            throw regenError("The fit needs at least two stations in the table, lowest first.", ["stations"]);
        }
        if (useFit)
        {
            // Turn the whole fit by quarter turns to the table's tilts. Station
            // by station would let neighbours swap axes and twist the loft.
            var tiltOff = 0 * degree;
            for (var i = 0; i < stationCount; i += 1)
            {
                const along = (stationZs[i] - stationZs[0]) / tableLength;
                tiltOff += (definition.stations[i].tilt - fitAt(fitRows, along).tilt) / stationCount;
            }
            for (var i = 0; i < size(fitRows); i += 1)
            {
                fitRows[i] = alignToTilt(fitRows[i], fitRows[i].tilt + tiltOff);
            }
        }

        var sections = [];
        for (var i = 0; i < stationCount; i += 1)
        {
            const station = definition.stations[i];
            const stationZ = station.stationZ;
            var finalZ = stationZ + i * extraPerGap;
            var cx = station.centerX;
            var cy = station.centerY;
            var baseMajor = station.majorAxis + globalMajor;
            var baseMinor = station.minorAxis + globalMinor;
            var tilt = station.tilt;
            var n = station.exponent;

            if (useFit)
            {
                const w = definition.fitInfluence;
                const fit = fitAt(fitRows, (stationZ - stationZs[0]) / tableLength);
                finalZ = mix(finalZ, fit.z, w);
                if (station.locked != true)
                {
                    cx = mix(cx, fit.cx, w);
                    cy = mix(cy, fit.cy, w);
                    baseMajor = mix(baseMajor, fit.a + definition.fitOffset, w);
                    baseMinor = mix(baseMinor, fit.b + definition.fitOffset, w);
                    tilt = mix(tilt, fit.tilt, w);
                    n = mix(n, fit.n, w);
                }
                if (station.adjustFit == true)
                {
                    // One side out by d: half goes into the axis, half moves the centre.
                    const majorShift = (station.reliefMajorPos - station.reliefMajorNeg) / 2;
                    const minorShift = (station.reliefMinorPos - station.reliefMinorNeg) / 2;
                    baseMajor += (station.reliefMajorPos + station.reliefMajorNeg) / 2;
                    baseMinor += (station.reliefMinorPos + station.reliefMinorNeg) / 2;
                    cx += majorShift * cos(tilt) - minorShift * sin(tilt);
                    cy += majorShift * sin(tilt) + minorShift * cos(tilt);
                }
            }

            // Table values already include the global offsets (applied on
            // import). Per-station sculpting offsets are added here, at regen,
            // so they stay visible as separate numbers in the dialog.
            const useLocal = !useFit && station.useLocalOffset == true;
            const localMajor = (useLocal && station.localMajorOffset != undefined) ? station.localMajorOffset : 0 * millimeter;
            const localMinor = (useLocal && station.localMinorOffset != undefined) ? station.localMinorOffset : 0 * millimeter;

            const a = baseMajor + localMajor;   // semi-major
            const b = baseMinor + localMinor;   // semi-minor

            // Warning only (not an error) so nothing that regenerated before
            // starts failing now.
            if (a <= 0 * millimeter || b <= 0 * millimeter)
            {
                reportFeatureWarning(context, id, "Station " ~ (i + 1) ~ " has a zero or negative semi-axis after offsets.");
            }

            const section = { "z" : finalZ, "cx" : cx, "cy" : cy, "a" : a, "b" : b, "tilt" : tilt, "n" : n };
            sections = append(sections, section);

            opFitSpline(context, id + ("stationCurve" ~ i), {
                "points" : sectionPoints(section, totalPoints)
            });

            profiles = append(profiles, qCreatedBy(id + ("stationCurve" ~ i), EntityType.EDGE));

            // Centroid point. Only made when explicitly checked; a missing
            // value (older rows) counts as off.
            if (definition.makeCentroids && station.makeCentroid == true)
            {
                opPoint(context, id + ("centroid" ~ i), {
                    "point" : vector(cx, cy, finalZ)
                });
            }

            // Axis end points: local (+/-a, 0) and (0, +/-b), rotated by tilt.
            // The superellipse hits these exactly for any n, so the points lie
            // on the station curve. Only made when explicitly checked; a
            // missing value (older rows) counts as off.
            if (definition.makeAxisPoints && station.makeAxisEnds == true)
            {
                const cosTilt = cos(tilt);
                const sinTilt = sin(tilt);

                // Major axis direction = (cos, sin); minor = (-sin, cos).
                const majDx = a * cosTilt;
                const majDy = a * sinTilt;
                const minDx = -b * sinTilt;
                const minDy = b * cosTilt;

                opPoint(context, id + ("majorPos" ~ i), {
                    "point" : vector(cx + majDx, cy + majDy, finalZ)
                });
                opPoint(context, id + ("majorNeg" ~ i), {
                    "point" : vector(cx - majDx, cy - majDy, finalZ)
                });
                opPoint(context, id + ("minorPos" ~ i), {
                    "point" : vector(cx + minDx, cy + minDy, finalZ)
                });
                opPoint(context, id + ("minorNeg" ~ i), {
                    "point" : vector(cx - minDx, cy - minDy, finalZ)
                });
            }
        }

        // The same number of sections between every pair of stations, with or without
        // a fit. Onshape finds a picked face again by the sections it was lofted
        // from, so a fit with its own row count lost every pick on the shell.
        var extraCurves = [];
        var ordered = [];
        for (var i = 0; i < stationCount; i += 1)
        {
            ordered = append(ordered, profiles[i]);
            if (i == stationCount - 1)
            {
                break;
            }
            const from = useFit ? (stationZs[i] - stationZs[0]) / tableLength : 0;
            const to = useFit ? (stationZs[i + 1] - stationZs[0]) / tableLength : 0;
            for (var j = 1; j <= SECTIONS_PER_GAP; j += 1)
            {
                const w = j / (SECTIONS_PER_GAP + 1);
                const extra = useFit ?
                    sectionBetween(smoothFitAt(fitRows, mix(from, to, w)), sections[i], smoothFitAt(fitRows, from),
                        sections[i + 1], smoothFitAt(fitRows, to), w) :
                    smoothBetween(sections, i, w);
                const curveId = id + ("fillCurve" ~ i ~ "_" ~ j);
                opFitSpline(context, curveId, { "points" : sectionPoints(extra, totalPoints) });
                ordered = append(ordered, qCreatedBy(curveId, EntityType.EDGE));
                extraCurves = append(extraCurves, qCreatedBy(curveId, EntityType.BODY));
            }
        }
        profiles = ordered;

        if (definition.outputType == LoftOutputType.SURFACE_ONLY)
        {
            opLoft(context, id + "loft1", {
                "profileSubqueries" : profiles,
                "bodyType" : ToolBodyType.SURFACE
            });
        }
        else if (definition.outputType == LoftOutputType.SOLID)
        {
            opLoft(context, id + "loft1", {
                "profileSubqueries" : profiles
            });
        }

        // The insert from the loft's own sections, so it follows any fit; picking
        // faces for an Enclose by hand breaks when the fit changes the loft.
        if (definition.makeInsert == true)
        {
            if (definition.outputType != LoftOutputType.SURFACE_ONLY)
            {
                reportFeatureWarning(context, id, "The insert needs Output type Surface only.");
            }
            else
            {
                opFillSurface(context, id + "insertCapLow", { "edgesG0" : profiles[0] });
                opFillSurface(context, id + "insertCapHigh", { "edgesG0" : profiles[size(profiles) - 1] });
                const caps = qUnion([qCreatedBy(id + "insertCapLow", EntityType.BODY), qCreatedBy(id + "insertCapHigh", EntityType.BODY)]);
                opEnclose(context, id + "insert", {
                            "entities" : qUnion([qCreatedBy(id + "loft1", EntityType.BODY), caps]),
                            "mergeResults" : true
                        });
                opDeleteBodies(context, id + "insertCaps", { "entities" : caps });
                setProperty(context, {
                            "entities" : qCreatedBy(id + "insert", EntityType.BODY),
                            "propertyType" : PropertyType.NAME,
                            "value" : "socket insert"
                        });
            }
        }

        // Points on the lofted wall for the liner plugs, in the four axis directions,
        // every plugSpacing between the first two stations. Nothing is built from them.
        if (definition.makePlugPoints == true && size(sections) > 1)
        {
            if (definition.outputType == LoftOutputType.NONE)
            {
                reportFeatureWarning(context, id, "Plug points need the loft: set Output type to Surface only or Solid.");
            }
            else
            {
                const wall = qCreatedBy(id + "loft1", EntityType.FACE);
                const lo = sections[0];
                const hi = sections[1];
                var k = 0;
                for (var z = lo.z + definition.plugSpacing; z < hi.z - definition.plugSpacing / 2; z += definition.plugSpacing)
                {
                    const w = (z - lo.z) / (hi.z - lo.z);
                    const centre = vector(mix(lo.cx, hi.cx, w), mix(lo.cy, hi.cy, w), z);
                    const tilt = mix(lo.tilt, hi.tilt, w);
                    for (var quarter = 0; quarter < 4; quarter += 1)
                    {
                        const turn = tilt + quarter * 90 * degree;
                        const hits = evRaycast(context, {
                                    "entities" : wall,
                                    "ray" : line(centre, vector(cos(turn), sin(turn), 0))
                                });
                        if (size(hits) > 0)
                        {
                            opPoint(context, id + ("plugPoint" ~ k), { "point" : hits[size(hits) - 1].intersection });
                            k += 1;
                        }
                    }
                }
                if (k == 0)
                {
                    reportFeatureWarning(context, id, "No plug points: the bottom two stations are closer than the spacing.");
                }
            }
        }

        if (size(extraCurves) > 0 && definition.keepCurves && definition.outputType != LoftOutputType.NONE)
        {
            opDeleteBodies(context, id + "cleanupFitCurves", {
                "entities" : qUnion(extraCurves)
            });
        }

        if (!definition.keepCurves)
        {
            opDeleteBodies(context, id + "cleanupCurves", {
                "entities" : qUnion(profiles)
            });
        }

        if (useFit && definition.makeArm == true)
        {
            try
            {
                makeArmSolid(context, id + "arm", definition.armTable);
            }
            catch (e)
            {
                reportFeatureWarning(context, id, "The arm wasn't made (" ~ toString(e) ~ "). Pick the CSV ending in _arm from the same slicer run as the fit CSV.");
            }
        }
    });
