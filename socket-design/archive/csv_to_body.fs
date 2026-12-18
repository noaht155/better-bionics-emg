FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

export enum LoftOutputType
{
    annotation { "Name" : "None (curves only)" }
    NONE,
    annotation { "Name" : "Surface only" }
    SURFACE_ONLY,
    annotation { "Name" : "Solid" }
    SOLID
}

annotation { "Feature Type Name" : "Test all stations" }
export const testAllStations = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        // CSV reference parameter: lets the user pick any CSV tab from the
        // feature dialog, rather than hard-coding a specific tab's path
        // and version into the import statement. Anyone using this feature
        // can now point it at their own CSV without touching the code.
        annotation { "Name" : "Station data (CSV)" }
        definition.stationTable is TableData;

        annotation { "Name" : "Offset" }
        isLength(definition.offset, LENGTH_BOUNDS);

        annotation { "Name" : "Expected spacing (for validation only)" }
        isLength(definition.spacing, LENGTH_BOUNDS);

        annotation { "Name" : "Output type" }
        definition.outputType is LoftOutputType;
    }
    {
        const rows = definition.stationTable.csvData;

        var stationIds = [];
        var stationZs = [];
        for (var i = 1; i < size(rows); i += 1)
        {
            const row = rows[i];
            var alreadyHave = false;
            for (var sid in stationIds)
            {
                if (sid == row[0])
                {
                    alreadyHave = true;
                }
            }
            if (!alreadyHave)
            {
                stationIds = append(stationIds, row[0]);
                stationZs = append(stationZs, row[3] * millimeter);
            }
        }

        // Sort stations by height using freshly-built arrays (never mutating
        // by index), so we can trust and verify the ordering before opLoft.
        var sortedIndices = [];
        var used = makeArray(size(stationZs), false);
        for (var a = 0; a < size(stationZs); a += 1)
        {
            var minIdx = -1;
            var minVal = 0 * millimeter;
            for (var b = 0; b < size(stationZs); b += 1)
            {
                if (!used[b] && (minIdx == -1 || stationZs[b] < minVal))
                {
                    minIdx = b;
                    minVal = stationZs[b];
                }
            }
            sortedIndices = append(sortedIndices, minIdx);
            used[minIdx] = true;
        }

        var sortedStationIds = [];
        var sortedStationZs = [];
        for (var idx in sortedIndices)
        {
            sortedStationIds = append(sortedStationIds, stationIds[idx]);
            sortedStationZs = append(sortedStationZs, stationZs[idx]);
        }

        stationIds = sortedStationIds;
        stationZs = sortedStationZs;

        println("Sorted station order: " ~ toString(stationZs));

        for (var j = 1; j < size(stationZs); j += 1)
        {
            const actualGap = abs(stationZs[j] - stationZs[j - 1]);
            if (abs(actualGap - definition.spacing) > 0.5 * millimeter)
            {
                println("Warning: station gap " ~ toString(actualGap) ~ " does not match declared spacing " ~ toString(definition.spacing));
            }
        }

        var profiles = [];

        for (var stationId in stationIds)
        {
            var stationPoints = [];
            var stationZ = 0 * millimeter;
            for (var i = 1; i < size(rows); i += 1)
            {
                const row = rows[i];
                if (row[0] == stationId)
                {
                    stationPoints = append(stationPoints, vector(row[1], row[2]) * millimeter);
                    stationZ = row[3] * millimeter;
                }
            }

            var sumX = 0 * millimeter;
            var sumY = 0 * millimeter;
            for (var p in stationPoints)
            {
                sumX = sumX + p[0];
                sumY = sumY + p[1];
            }
            const n = size(stationPoints);
            const centroid = vector(sumX / n, sumY / n);

            var offsetPoints = [];
            for (var p in stationPoints)
            {
                const dx = p[0] - centroid[0];
                const dy = p[1] - centroid[1];
                const r = sqrt(dx * dx + dy * dy);
                const scale = (r + definition.offset) / r;
                offsetPoints = append(offsetPoints, vector(centroid[0] + dx * scale, centroid[1] + dy * scale));
            }

            const planeId = id + ("plane" ~ stationId);
            opPlane(context, planeId, {
                "plane" : plane(vector(0 * millimeter, 0 * millimeter, stationZ), vector(0, 0, 1))
            });
            const sketchPlane = qCreatedBy(planeId, EntityType.FACE);

            const sketchId = id + ("sketch" ~ stationId);
            var sketchN = newSketch(context, sketchId, { "sketchPlane" : sketchPlane });
            skFitSpline(sketchN, "spline1", { "points" : offsetPoints });
            skSolve(sketchN);

            profiles = append(profiles, qSketchRegion(sketchId, false));
        }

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
    });