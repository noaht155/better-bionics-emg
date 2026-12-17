FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Arm solid from the slicer's <name>_arm.csv, to cut a liner with.
//
// The file is in the same frame as the superellipse loft's fit CSV from the
// same run, so the arm lands inside the shell without a mate or transform
// (loft on Automated, fit influence 1). Subtract it from the enclosed inside
// of the shell and what is left is the liner.
//
// CSV: one ring per row, z_mm, x1_mm, y1_mm, x2_mm, y2_mm... The sketch ids
// come from the row number, so a new file with as many rows keeps them.

annotation { "Feature Type Name" : "Arm solid from scan" }
export const armSolidFromScan = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Arm outlines (CSV ending in _arm)" }
        definition.armTable is TableData;
    }
    {
        if (definition.armTable.csvData == undefined || size(definition.armTable.csvData) < 3)
        {
            throw regenError("Select the slicer's CSV ending in _arm.", ["armTable"]);
        }
        const rows = definition.armTable.csvData;
        const columns = size(rows[0]);
        if (columns < 17 || !(rows[0][0] is string) || !match(rows[0][0], ".*z_mm.*").hasMatch)
        {
            throw regenError("This isn't an arm outline file, pick the CSV ending in _arm.", ["armTable"]);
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

        opLoft(context, id + "arm", { "profileSubqueries" : profiles });
        opDeleteBodies(context, id + "cleanupRings", { "entities" : qUnion(sketches) });
    });
