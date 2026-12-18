FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");

// Mesh Mount Merge v3: smart merge, no mate connectors
// Full Feature Studio file: replace everything in the tab with this.
//
// What it does:
//   1. You click ONE point near where the mount should go. The feature snaps it to the shell surface,
//      reads the surface normal there, and uses world Z (projected onto the surface) as "up".
//      The mount's own axes come from its bounding box: longest side = length, thinnest = thickness.
//      Flip / Reverse ends / Roll / Spin / Tilt fix orientation; Slide up/down + sideways and Gap move it.
//   2. Ray-casts a grid over the mount: up to find the mount's back surface, down to find the shell
//      - footprint follows the mount's real outline (not a fixed ellipse)
//      - spots where the shell ray goes through a window/cutout are skipped automatically
//   3. Builds a profile at each station (spline on mount side, spline on shell side) and lofts them
//      -> a filler that conforms to BOTH curved surfaces, with a varying gap
//   4. Unions shell + filler and fillets that joint (B-rep only)
//      Optional: zip-tie slots through the backing, 45-degree pointed roof so they print without supports
//   5. Unions the mesh mount last (mixed model), so the STL's clips stay intact

const OFFSET_BOUNDS = { (millimeter) : [0, 5, 100] } as LengthBoundSpec;
const SPIN_BOUNDS = { (degree) : [-360, 0, 360] } as AngleBoundSpec;
const SLIDE_BOUNDS = { (millimeter) : [-300, 0, 300] } as LengthBoundSpec;
const SLOT_COUNT_BOUNDS = { (unitless) : [1, 2, 8] } as IntegerBoundSpec;
const SLOT_SPACING_BOUNDS = { (millimeter) : [1, 30, 300] } as LengthBoundSpec;
const SLOT_W_BOUNDS = { (millimeter) : [1, 5.5, 30] } as LengthBoundSpec;
const SLOT_H_BOUNDS = { (millimeter) : [0.5, 2, 15] } as LengthBoundSpec;
const SLOT_MINH_BOUNDS = { (millimeter) : [0.3, 1.4, 15] } as LengthBoundSpec;
const SLOT_WALL_BOUNDS = { (millimeter) : [0, 0.8, 5] } as LengthBoundSpec;
const OVERLAP_BOUNDS = { (millimeter) : [0, 1, 20] } as LengthBoundSpec;
const SHELL_OVERLAP_BOUNDS = { (millimeter) : [0, 0.8, 20] } as LengthBoundSpec;
const INSET_BOUNDS = { (millimeter) : [0, 1.5, 30] } as LengthBoundSpec;
const MAXGAP_BOUNDS = { (millimeter) : [1, 25, 200] } as LengthBoundSpec;
const SEARCH_L_BOUNDS = { (millimeter) : [5, 160, 500] } as LengthBoundSpec;
const SEARCH_W_BOUNDS = { (millimeter) : [5, 80, 300] } as LengthBoundSpec;
const FILLET_BOUNDS = { (millimeter) : [0.1, 4, 50] } as LengthBoundSpec;
const RHO_BOUNDS = { (unitless) : [0.05, 0.5, 0.95] } as RealBoundSpec;
const STATION_BOUNDS = { (unitless) : [2, 12, 60] } as IntegerBoundSpec;
const ACROSS_BOUNDS = { (unitless) : [5, 41, 200] } as IntegerBoundSpec;
const PROFILE_BOUNDS = { (unitless) : [3, 9, 40] } as IntegerBoundSpec;

annotation { "Feature Type Name" : "Mesh Mount Merge",
             "Feature Type Description" : "Places a mesh mount on a shell and builds a filler that conforms to both surfaces, then fillets and unions." }
export const meshMountMerge = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Shell OUTER face (click where the mount goes)", "Filter" : EntityType.FACE && BodyType.SOLID && AllowMeshGeometry.NO, "MaxNumberOfPicks" : 1 }
        definition.shellFace is Query;

        annotation { "Name" : "Mount (mesh)", "Filter" : EntityType.BODY && AllowMeshGeometry.YES, "MaxNumberOfPicks" : 1 }
        definition.mount is Query;

        annotation { "Name" : "Location (optional point to fine-tune position; empty = middle of face)",
                     "Filter" : EntityType.VERTEX || BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.location is Query;

        annotation { "Name" : "Slide up / down (along socket Z)" }
        isLength(definition.slideUp, SLIDE_BOUNDS);

        annotation { "Name" : "Slide sideways (around the socket)" }
        isLength(definition.slideSide, SLIDE_BOUNDS);

        annotation { "Name" : "Spin about surface normal" }
        isAngle(definition.spin, SPIN_BOUNDS);

        annotation { "Name" : "Auto-place mount", "Default" : true }
        definition.placeMount is boolean;

        if (definition.placeMount)
        {
            annotation { "Name" : "Gap offset (closest point to shell)" }
            isLength(definition.offset, OFFSET_BOUNDS);

            annotation { "Name" : "Snap to shell (measure real gap)", "Default" : true }
            definition.snapToShell is boolean;

            annotation { "Name" : "Flip (other face toward shell)", "Default" : false }
            definition.flip is boolean;

            annotation { "Name" : "Reverse ends", "Default" : false }
            definition.reverseEnds is boolean;

            annotation { "Name" : "Roll about its length (try 90 / -90 if it stands on edge)" }
            isAngle(definition.roll, SPIN_BOUNDS);

            annotation { "Name" : "Tilt (rock one end toward/away from shell)" }
            isAngle(definition.tilt, SPIN_BOUNDS);
        }

        annotation { "Name" : "Overlap into mount" }
        isLength(definition.overlapMount, OVERLAP_BOUNDS);

        annotation { "Name" : "Overlap into shell (keep < wall thickness)" }
        isLength(definition.overlapShell, SHELL_OVERLAP_BOUNDS);

        annotation { "Name" : "Edge inset from mount outline" }
        isLength(definition.inset, INSET_BOUNDS);

        annotation { "Name" : "Max gap (rays longer than this are treated as holes)" }
        isLength(definition.maxGap, MAXGAP_BOUNDS);

        annotation { "Name" : "Stations along length" }
        isInteger(definition.stations, STATION_BOUNDS);

        annotation { "Name" : "Samples across (outline detection)" }
        isInteger(definition.acrossSamples, ACROSS_BOUNDS);

        annotation { "Name" : "Points per profile" }
        isInteger(definition.profilePoints, PROFILE_BOUNDS);

        annotation { "Name" : "Search length (only if mesh can't be measured)" }
        isLength(definition.searchLength, SEARCH_L_BOUNDS);

        annotation { "Name" : "Search width (only if mesh can't be measured)" }
        isLength(definition.searchWidth, SEARCH_W_BOUNDS);

        annotation { "Name" : "Fillet shell joint", "Default" : true }
        definition.doFillet is boolean;

        if (definition.doFillet)
        {
            annotation { "Name" : "Fillet radius" }
            isLength(definition.filletRadius, FILLET_BOUNDS);

            annotation { "Name" : "Conic rho (0.5 = smooth blend)" }
            isReal(definition.rho, RHO_BOUNDS);
        }

        annotation { "Name" : "Zip-tie slots through the backing", "Default" : false }
        definition.addSlots is boolean;

        if (definition.addSlots)
        {
            annotation { "Name" : "Number of slots" }
            isInteger(definition.slotCount, SLOT_COUNT_BOUNDS);

            annotation { "Name" : "Slot spacing (along length)" }
            isLength(definition.slotSpacing, SLOT_SPACING_BOUNDS);

            annotation { "Name" : "Slot shift (along length)" }
            isLength(definition.slotShift, SLIDE_BOUNDS);

            annotation { "Name" : "Slot angle (0 = straight across, keep within +/-45 for support-free)" }
            isAngle(definition.slotAngle, SPIN_BOUNDS);

            annotation { "Name" : "Slot width (zip-tie width + clearance)" }
            isLength(definition.slotWidth, SLOT_W_BOUNDS);

            annotation { "Name" : "Slot height (straight slots) / MAX height (contoured slots)" }
            isLength(definition.slotHeight, SLOT_H_BOUNDS);

            annotation { "Name" : "Min slot height (contoured slots; zip-tie thickness + clearance)" }
            isLength(definition.slotMinHeight, SLOT_MINH_BOUNDS);

            annotation { "Name" : "Min wall above/below slot" }
            isLength(definition.slotWall, SLOT_WALL_BOUNDS);

            annotation { "Name" : "Flip slot roof (45 degree point) direction", "Default" : false }
            definition.flipRoof is boolean;

            annotation { "Name" : "Contour slots to both surfaces (height follows the gap)", "Default" : true }
            definition.slotFollow is boolean;

            annotation { "Name" : "Debug slots (draw paths + print details)", "Default" : false }
            definition.debugSlots is boolean;

            annotation { "Name" : "Debug: show slot tools instead of cutting", "Default" : false }
            definition.debugKeepTools is boolean;
        }

        annotation { "Name" : "Union mount (mesh)", "Default" : true }
        definition.mergeMount is boolean;

        annotation { "Name" : "Show sample points", "Default" : false }
        definition.showSamples is boolean;
    }
    {
        const shellQ = qOwnerBody(definition.shellFace);

        // ---------- 1. Snap to the picked OUTER face and read the surface there ----------
        var surfPt;
        var tp;
        if (isQueryEmpty(context, definition.location))
        {
            // No point given: use the middle of the picked face
            tp = evFaceTangentPlane(context, { "face" : definition.shellFace, "parameter" : vector(0.5, 0.5) });
            surfPt = tp.origin;
        }
        else
        {
            var p;
            if (!isQueryEmpty(context, qBodyType(definition.location, BodyType.MATE_CONNECTOR)))
                p = evMateConnector(context, { "mateConnector" : definition.location }).origin;
            else
                p = evVertexPoint(context, { "vertex" : definition.location });

            // Only snap onto the face you picked, never the inside or an edge face
            const dist = evDistance(context, { "side0" : definition.shellFace, "side1" : p });
            tp = evFaceTangentPlane(context, { "face" : definition.shellFace, "parameter" : dist.sides[0].parameter });
            surfPt = dist.sides[0].point;
        }
        // Slide up/down (world Z flattened onto the surface) and sideways, then re-snap to the face
        if (definition.slideUp != 0 * meter || definition.slideSide != 0 * meter)
        {
            const up0 = upOnSurface(tp.normal);
            const side0 = cross(tp.normal, up0);
            const moved = surfPt + definition.slideUp * up0 + definition.slideSide * side0;
            const dist2 = evDistance(context, { "side0" : definition.shellFace, "side1" : moved });
            tp = evFaceTangentPlane(context, { "face" : definition.shellFace, "parameter" : dist2.sides[0].parameter });
            surfPt = dist2.sides[0].point;
            if (dist2.distance > 0.5 * millimeter)
                reportFeatureInfo(context, id, "Slid past the edge of the picked face; clamped to its edge.");
        }

        const zOut = tp.normal; // outward normal of the shell at that spot
        const lenDir = upOnSurface(zOut);

        const xF = rotationMatrix3d(zOut, definition.spin) * lenDir;
        const yF = cross(zOut, xF);
        const F = coordSystem(surfPt, xF, zOut);

        if (definition.showSamples)
            debug(context, line(surfPt, zOut), DebugColor.BLUE);

        // ---------- 2. Auto-place the mount from its own bounding box ----------
        if (definition.placeMount)
        {
            var mb;
            try
            {
                mb = evBox3d(context, { "topology" : definition.mount, "tight" : true });
            }
            catch (error)
            {
                throw regenError("Couldn't measure the mesh to orient it. Turn off 'Auto-place mount' and place it with Transform instead.", ["mount"]);
            }
            const d = mb.maxCorner - mb.minCorner;
            const axes = [vector(1, 0, 0), vector(0, 1, 0), vector(0, 0, 1)];
            var iL = 0; // longest side = length
            var iT = 0; // thinnest side = thickness
            for (var k = 1; k < 3; k += 1)
            {
                if (d[k] > d[iL])
                    iL = k;
                if (d[k] < d[iT])
                    iT = k;
            }
            if (iL == iT)
                throw regenError("Mount's bounding box is a cube, so its length can't be detected. Place it with Transform instead.", ["mount"]);

            const center = (mb.minCorner + mb.maxCorner) / 2;
            const sx = definition.reverseEnds ? -axes[iL] : axes[iL];
            const sz0 = definition.flip ? -axes[iT] : axes[iT];
            const sz = rotationMatrix3d(sx, definition.roll) * sz0; // direction from mount toward shell
            const S = coordSystem(center, sx, sz);
            // How thick the mount is along that direction (bounding-box projection)
            var thick = 0 * meter;
            for (var k = 0; k < 3; k += 1)
                thick += abs(dot(sz, axes[k])) * d[k];
            // Tilt rocks the mount about the surface's sideways axis, pivoting at its centre
            const tiltR = rotationMatrix3d(yF, definition.tilt);
            const M = coordSystem(surfPt + (definition.offset + thick / 2) * zOut, tiltR * xF, tiltR * -zOut);
            opTransform(context, id + "place", { "bodies" : definition.mount, "transform" : toWorld(M) * fromWorld(S) });

            // The bounding box overestimates how close a curved part sits, so measure the real
            // gap with rays and drop the mount until its closest point is exactly at Gap offset.
            if (definition.snapToShell)
            {
                const minGap = measureMinGap(context, F, definition.mount, shellQ);
                if (minGap == undefined)
                    reportFeatureWarning(context, id, "Couldn't measure the real gap (no rays hit both parts). Try Flip or Roll.");
                else
                    opTransform(context, id + "snap", {
                                "bodies" : definition.mount,
                                "transform" : transform(-(minGap - definition.offset) * zOut)
                            });
            }
        }

        // ---------- 2. Bounds of the mount in the target frame ----------
        var minX;
        var maxX;
        var minY;
        var maxY;
        var minZ;
        var gotBox = false;
        try silent
        {
            const bounds = evBox3d(context, { "topology" : definition.mount, "cSys" : F, "tight" : true });
            minX = bounds.minCorner[0];
            maxX = bounds.maxCorner[0];
            minY = bounds.minCorner[1];
            maxY = bounds.maxCorner[1];
            minZ = bounds.minCorner[2];
            gotBox = true;
        }
        if (!gotBox)
        {
            minX = -definition.searchLength / 2;
            maxX = definition.searchLength / 2;
            minY = -definition.searchWidth / 2;
            maxY = definition.searchWidth / 2;
            minZ = (definition.placeMount ? definition.offset / 2 : 1 * millimeter) + 0.5 * millimeter;
            reportFeatureInfo(context, id, "Couldn't measure the mesh bounds; using the search length/width instead.");
        }

        const zStart = minZ - 0.5 * millimeter; // rays start just under the mount's lowest point
        const x0 = minX + definition.inset;
        const x1 = maxX - definition.inset;
        if (x1 <= x0)
            throw regenError("Mount is shorter than twice the edge inset.", ["inset"]);

        const N = definition.stations;
        const MS = definition.acrossSamples;
        const K = definition.profilePoints;

        var profiles = [];
        var sketchIds = [];

        // ---------- 3. Sample stations and build profiles ----------
        for (var i = 0; i < N; i += 1)
        {
            const x = x0 + (x1 - x0) * i / (N - 1);

            // Find the widest continuous run across where both rays hit
            var bestA = -1;
            var bestB = -1;
            var runA = -1;
            for (var j = 0; j < MS; j += 1)
            {
                const y = minY + (maxY - minY) * j / (MS - 1);
                const s = sampleAt(context, F, definition.mount, shellQ, x, y, zStart, definition.maxGap);
                if (s.ok)
                {
                    if (runA < 0)
                        runA = j;
                    if (bestA < 0 || (j - runA) > (bestB - bestA))
                    {
                        bestA = runA;
                        bestB = j;
                    }
                }
                else
                {
                    runA = -1;
                }
            }
            if (bestA < 0 || bestB - bestA < 2)
                continue;

            const yLo = minY + (maxY - minY) * bestA / (MS - 1) + definition.inset;
            const yHi = minY + (maxY - minY) * bestB / (MS - 1) - definition.inset;
            if (yHi - yLo < 1 * millimeter)
                continue;

            var top = [];
            var bot = [];
            for (var k = 0; k < K; k += 1)
            {
                const y = yLo + (yHi - yLo) * k / (K - 1);
                const s = sampleAt(context, F, definition.mount, shellQ, x, y, zStart, definition.maxGap);
                if (!s.ok)
                    continue;
                top = append(top, vector(y, s.zMount + definition.overlapMount));
                bot = append(bot, vector(y, s.zShell - definition.overlapShell));
            }
            if (size(top) < 3)
                continue;

            if (definition.showSamples)
            {
                for (var p in top)
                    debug(context, toWorld(F, vector(x, p[0], p[1])));
                for (var p in bot)
                    debug(context, toWorld(F, vector(x, p[0], p[1])));
            }

            // Station plane: normal = frame X, sketch u = frame Y, sketch v = frame Z
            const skId = id + ("st" ~ i);
            const sk = newSketchOnPlane(context, skId, {
                        "sketchPlane" : plane(toWorld(F, vector(x, 0 * meter, 0 * meter)), xF, yF)
                    });
            skFitSpline(sk, "top", { "points" : top });
            skFitSpline(sk, "bot", { "points" : bot });
            skLineSegment(sk, "sideA", { "start" : bot[0], "end" : top[0] });
            skLineSegment(sk, "sideB", { "start" : bot[size(bot) - 1], "end" : top[size(top) - 1] });
            skSolve(sk);

            profiles = append(profiles, qSketchRegion(skId));
            sketchIds = append(sketchIds, skId);
        }

        if (size(profiles) < 2)
            throw regenError("Couldn't find the mount over the shell. Check the mount sits outside the shell at the picked point (try Flip), or turn on 'Show sample points'. If nothing shows, raycasting doesn't reach this mesh.", ["mount", "location"]);

        // ---------- Loft the filler ----------
        try
        {
            opLoft(context, id + "loft", { "profileSubqueries" : profiles, "bodyType" : ToolBodyType.SOLID });
        }
        catch (error)
        {
            throw regenError("Loft through the sampled profiles failed. Try fewer stations, more inset, or fewer points per profile.", ["stations", "inset", "profilePoints"]);
        }

        var sketchBodies = [];
        for (var sid in sketchIds)
            sketchBodies = append(sketchBodies, qCreatedBy(sid, EntityType.BODY));
        opDeleteBodies(context, id + "delSketches", { "entities" : qUnion(sketchBodies) });

        // ---------- Plan zip-tie slots (measured BEFORE the filler is merged) ----------
        // Slots run sideways through the backing, between shell and mount. Cross-section is a
        // rectangle with a 45-degree pointed roof on the side facing world +Z (print up, assuming
        // the socket prints standing up), so nothing overhangs more than 45 degrees.
        var slotPlan = [];
        if (definition.addSlots)
        {
            const W = definition.slotWidth;
            const H = definition.slotHeight;
            const upDot = dot(vector(0, 0, 1), xF);
            if (abs(upDot) < 0.5)
                reportFeatureWarning(context, id, "Mount is spun far from vertical, so the slot roof may not point straight up for printing.");
            const th = definition.slotAngle;
            if (abs(th) > 45 * degree)
                reportFeatureWarning(context, id, "Slot angle over 45 degrees: the slot roof may need supports.");
            // Slot direction and its cross-section "length" axis, in the surface frame
            const dirW = -sin(th) * xF + cos(th) * yF;
            const xRotW = cos(th) * xF + sin(th) * yF;
            const roofSign = (dot(vector(0, 0, 1), xRotW) >= 0 ? 1 : -1) * (definition.flipRoof ? -1 : 1);
            const yc = (minY + maxY) / 2;
            const halfLen = (maxY - minY) / 2 / max(abs(cos(th)), 0.2);
            const xMid = (minX + maxX) / 2 + definition.slotShift;
            const n = definition.slotCount;
            for (var si = 0; si < n; si += 1)
            {
                const xc = xMid + (si - (n - 1) / 2) * definition.slotSpacing;
                if (xc - W / 2 - H / 2 < x0 || xc + W / 2 + H / 2 > x1)
                {
                    reportFeatureWarning(context, id, "A slot falls past the end of the backing and was skipped. Reduce spacing or shift.");
                    continue;
                }
                if (definition.slotFollow)
                {
                    // Curved: path runs through the middle of the gap at every point, so the slot
                    // follows both surfaces and only needs room locally, not across the whole width
                    const cp = slotSectionsAt(context, F, definition.mount, shellQ, xc, yc, -sin(th), cos(th), halfLen, zStart,
                        definition.maxGap, definition.acrossSamples, max(definition.profilePoints, 7), definition.inset,
                        W, definition.slotWall, definition.slotMinHeight, H, definition.debugSlots);
                    if (definition.debugSlots)
                    {
                        println("---- Slot " ~ si ~ " ----");
                        println("  centre along length (mm): " ~ roundToPrecision(xc / millimeter, 2));
                        println("  min slot height (mm): " ~ roundToPrecision(definition.slotMinHeight / millimeter, 2)
                                ~ ", walls (mm): " ~ roundToPrecision(definition.slotWall / millimeter, 2)
                                ~ ", so needs room (mm): " ~ roundToPrecision((definition.slotMinHeight + 2 * definition.slotWall) / millimeter, 2));
                        for (var key in keys(cp))
                        {
                            if (key != "secs")
                                println("  " ~ key ~ ": " ~ toString(cp[key]));
                        }
                    }
                    if (!cp.ok)
                    {
                        reportFeatureWarning(context, id, "Slot " ~ si ~ " skipped: " ~ cp.reason);
                        continue;
                    }
                    slotPlan = append(slotPlan, { "index" : si, "curved" : true, "secs" : cp.secs, "roofSign" : roofSign,
                                "xc" : xc, "yc" : yc, "dx" : -sin(th), "dy" : cos(th), "dir" : dirW, "xRot" : xRotW });
                    continue;
                }

                const g = gapAt(context, F, definition.mount, shellQ, xc, yc, -sin(th), cos(th), halfLen, zStart, definition.maxGap, definition.acrossSamples);
                if (!g.ok)
                {
                    reportFeatureWarning(context, id, "Couldn't measure the gap at a slot, so it was skipped.");
                    continue;
                }
                if (g.mountBottom - g.shellTop < H + 2 * definition.slotWall)
                {
                    reportFeatureWarning(context, id, "Not enough gap for a slot (need slot height + 2x wall). Increase Gap offset or reduce slot height.");
                    continue;
                }
                slotPlan = append(slotPlan, { "index" : si, "curved" : false, "xc" : xc, "yc" : yc, "zc" : (g.shellTop + g.mountBottom) / 2,
                            "roofSign" : roofSign, "dir" : dirW, "xRot" : xRotW, "halfLen" : halfLen });
            }
            if (size(slotPlan) == 0)
                reportFeatureWarning(context, id, "No zip-tie slots were made.");
        }

        // ---------- 4. Shell + filler, then fillet (all B-rep) ----------
        opBoolean(context, id + "joinFill", {
                    "tools" : qUnion([shellQ, qCreatedBy(id + "loft", EntityType.BODY)]),
                    "operationType" : BooleanOperationType.UNION
                });

        if (definition.doFillet)
        {
            const loftFaces = qCreatedBy(id + "loft", EntityType.FACE);
            const shellFaces = qSubtraction(qOwnedByBody(shellQ, EntityType.FACE), loftFaces);
            const joint = qIntersection([
                        qAdjacent(loftFaces, AdjacencyType.EDGE, EntityType.EDGE),
                        qAdjacent(shellFaces, AdjacencyType.EDGE, EntityType.EDGE)
                    ]);

            if (isQueryEmpty(context, joint))
            {
                reportFeatureWarning(context, id, "Couldn't find the shell/filler joint edges, so no fillet was added.");
            }
            else
            {
                try silent
                {
                    opFillet(context, id + "fillet", {
                                "entities" : joint,
                                "radius" : definition.filletRadius,
                                "crossSection" : FilletCrossSection.CONIC,
                                "rho" : definition.rho
                            });
                }
                if (isQueryEmpty(context, qCreatedBy(id + "fillet", EntityType.FACE)))
                    reportFeatureWarning(context, id, "Fillet failed (try a smaller radius). The merge was kept without it.");
            }
        }

        // ---------- 4b. Cut the planned zip-tie slots ----------
        for (var sp in slotPlan)
        {
            const si = sp.index;
            const r = sp.roofSign;
            const hu = definition.slotWidth / 2;

            if (sp.curved)
            {
                // Contoured: one section per sample, each spanning from (shell + wall) to (mount - wall)
                // at that spot, with the 45-degree roof on the print-up side. Lofted together.
                var regions = [];
                var secSketches = [];
                var mi = 0;
                for (var sec in sp.secs)
                {
                    const skId = id + ("slotSk" ~ si ~ "s" ~ mi);
                    const origin = toWorld(F, vector(sp.xc + sec.t * sp.dx, sp.yc + sec.t * sp.dy, 0 * meter));
                    // sketch u = along the socket (xRot), sketch v = -surface normal
                    const sk = newSketchOnPlane(context, skId, { "sketchPlane" : plane(origin, sp.dir, sp.xRot) });
                    const vb = -sec.zBot; // shell side
                    const vt = -sec.zTop; // mount side
                    const h = sec.zTop - sec.zBot;
                    skPolyline(sk, "slot", { "points" : [
                                    vector(-r * hu, vb),
                                    vector(r * hu, vb),
                                    vector(r * (hu + h / 2), (vb + vt) / 2), // 45-degree roof apex
                                    vector(r * hu, vt),
                                    vector(-r * hu, vt),
                                    vector(-r * hu, vb)
                                ] });
                    skSolve(sk);
                    if (definition.debugSlots)
                        debug(context, qSketchRegion(skId), DebugColor.CYAN);
                    regions = append(regions, qSketchRegion(skId));
                    secSketches = append(secSketches, qCreatedBy(skId, EntityType.BODY));
                    mi += 1;
                }
                var lofted = false;
                try silent
                {
                    opLoft(context, id + ("slotCut" ~ si), { "profileSubqueries" : regions, "bodyType" : ToolBodyType.SOLID });
                    lofted = true;
                }
                opDeleteBodies(context, id + ("slotSkDel" ~ si), { "entities" : qUnion(secSketches) });
                if (!lofted)
                {
                    reportFeatureWarning(context, id, "Slot " ~ si ~ ": contoured loft failed and was skipped. Try fewer points per profile.");
                    if (definition.debugSlots)
                        println("Slot " ~ si ~ ": loft FAILED (sections shown in cyan)");
                    continue;
                }
            }
            else
            {
                const slotSkId = id + ("slotSk" ~ si);
                const hv = definition.slotHeight / 2;
                const slotSk = newSketchOnPlane(context, slotSkId, {
                            "sketchPlane" : plane(toWorld(F, vector(sp.xc, sp.yc, sp.zc)) - (sp.halfLen + 2 * millimeter) * sp.dir, sp.dir, sp.xRot)
                        });
                skPolyline(slotSk, "slot", { "points" : [
                                vector(-r * hu, -hv),
                                vector(r * hu, -hv),
                                vector(r * (hu + hv), 0 * meter), // 45-degree roof apex
                                vector(r * hu, hv),
                                vector(-r * hu, hv),
                                vector(-r * hu, -hv)
                            ] });
                skSolve(slotSk);
                if (definition.debugSlots)
                    debug(context, qSketchRegion(slotSkId), DebugColor.CYAN);
                opExtrude(context, id + ("slotCut" ~ si), {
                            "entities" : qSketchRegion(slotSkId),
                            "direction" : sp.dir,
                            "endBound" : BoundingType.BLIND,
                            "endDepth" : 2 * sp.halfLen + 4 * millimeter
                        });
                opDeleteBodies(context, id + ("slotSkDel" ~ si), { "entities" : qCreatedBy(slotSkId, EntityType.BODY) });
            }

            if (definition.debugSlots)
            {
                debug(context, qCreatedBy(id + ("slotCut" ~ si), EntityType.BODY), DebugColor.ORANGE);
                println("Slot " ~ si ~ ": tool body built" ~ (definition.debugKeepTools ? " (kept, not cut)" : ", cutting"));
            }
            if (definition.debugKeepTools)
                continue;
            opBoolean(context, id + ("slotSub" ~ si), {
                        "tools" : qCreatedBy(id + ("slotCut" ~ si), EntityType.BODY),
                        "targets" : shellQ,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }

        // ---------- 5. Mesh union last ----------
        if (definition.mergeMount)
        {
            try
            {
                opBoolean(context, id + "joinMount", {
                            "tools" : qUnion([shellQ, definition.mount]),
                            "operationType" : BooleanOperationType.UNION
                        });
            }
            catch (error)
            {
                throw regenError("Mesh union failed. Turn off 'Union mount' and merge the two parts in the slicer instead.", ["mergeMount"]);
            }
        }
    });

// Casts one ray up to the mount and one down to the shell from a point in the target frame.
function sampleAt(context is Context, F is CoordSystem, mountQ is Query, shellQ is Query, x, y, zStart, maxGap) returns map
{
    const p = toWorld(F, vector(x, y, zStart));
    const up = castDist(context, mountQ, p, F.zAxis);
    const down = castDist(context, shellQ, p, -F.zAxis);
    if (up == undefined || down == undefined || up + down > maxGap)
        return { "ok" : false };
    return { "ok" : true, "zMount" : zStart + up, "zShell" : zStart - down };
}

// Distance to the closest hit, or undefined if the ray misses.
function castDist(context is Context, bodies is Query, from is Vector, dir is Vector)
{
    var hits = [];
    try silent
    {
        hits = evRaycast(context, { "entities" : bodies, "ray" : line(from, dir) });
    }
    var best = undefined;
    for (var h in hits)
    {
        if (best == undefined || h.distance < best)
            best = h.distance;
    }
    return best;
}

// World Z flattened onto the surface (falls back to world X if the normal is vertical).
function upOnSurface(n is Vector) returns Vector
{
    var u = vector(0, 0, 1) - dot(vector(0, 0, 1), n) * n;
    if (norm(u) < 1e-6)
        u = vector(1, 0, 0) - dot(vector(1, 0, 0), n) * n;
    return normalize(u);
}

// Smallest straight-down gap between mount and shell, sampled on a grid under the mount.
function measureMinGap(context is Context, F is CoordSystem, mountQ is Query, shellQ is Query)
{
    var b;
    try silent
    {
        b = evBox3d(context, { "topology" : mountQ, "cSys" : F, "tight" : true });
    }
    if (b == undefined)
        return undefined;
    const zStart = b.minCorner[2] - 0.5 * millimeter;
    const NX = 25;
    const NY = 13;
    var best = undefined;
    for (var i = 0; i < NX; i += 1)
    {
        for (var j = 0; j < NY; j += 1)
        {
            const x = b.minCorner[0] + (b.maxCorner[0] - b.minCorner[0]) * i / (NX - 1);
            const y = b.minCorner[1] + (b.maxCorner[1] - b.minCorner[1]) * j / (NY - 1);
            const p = toWorld(F, vector(x, y, zStart));
            const up = castDist(context, mountQ, p, F.zAxis);
            const down = castDist(context, shellQ, p, -F.zAxis);
            if (up == undefined || down == undefined)
                continue;
            if (best == undefined || up + down < best)
                best = up + down;
        }
    }
    return best;
}

// Highest shell point and lowest mount point across one station (for slot clearance).
function gapAt(context is Context, F is CoordSystem, mountQ is Query, shellQ is Query, xc, yc, dx is number, dy is number, halfLen, zStart, maxGap, n is number) returns map
{
    var shellTop = undefined;
    var mountBottom = undefined;
    for (var j = 0; j < n; j += 1)
    {
        const t = -halfLen + 2 * halfLen * j / (n - 1);
        const s = sampleAt(context, F, mountQ, shellQ, xc + t * dx, yc + t * dy, zStart, maxGap);
        if (!s.ok)
            continue;
        if (shellTop == undefined || s.zShell > shellTop)
            shellTop = s.zShell;
        if (mountBottom == undefined || s.zMount < mountBottom)
            mountBottom = s.zMount;
    }
    if (shellTop == undefined)
        return { "ok" : false };
    return { "ok" : true, "shellTop" : shellTop, "mountBottom" : mountBottom };
}

// Builds contoured slot sections between shell and mount.
// Each section spans (highest shell point + wall) to (lowest mount point - wall), checked at the
// slot's centre line and both side edges, capped at maxH (centred). Fails if any spot is below minH.
// Returns { ok, reason, secs: [{ t, zBot, zTop }], ...debug info }.
function slotSectionsAt(context is Context, F is CoordSystem, mountQ is Query, shellQ is Query, xc, yc, dx is number, dy is number,
    halfLen, zStart, maxGap, n is number, k is number, inset, W, wall, minH, maxH, dbg is boolean) returns map
{
    // Longest continuous run where both surfaces are found along the centre line
    var hitCount = 0;
    var bestA = -1;
    var bestB = -1;
    var runA = -1;
    for (var j = 0; j < n; j += 1)
    {
        const t = -halfLen + 2 * halfLen * j / (n - 1);
        const s = sampleAt(context, F, mountQ, shellQ, xc + t * dx, yc + t * dy, zStart, maxGap);
        if (dbg)
        {
            debug(context, toWorld(F, vector(xc + t * dx, yc + t * dy, zStart)), DebugColor.BLACK);
            if (s.ok)
            {
                debug(context, toWorld(F, vector(xc + t * dx, yc + t * dy, s.zMount)), DebugColor.RED);
                debug(context, toWorld(F, vector(xc + t * dx, yc + t * dy, s.zShell)), DebugColor.BLUE);
            }
        }
        if (s.ok)
        {
            hitCount += 1;
            if (runA < 0)
                runA = j;
            if (bestA < 0 || (j - runA) > (bestB - bestA))
            {
                bestA = runA;
                bestB = j;
            }
        }
        else
        {
            runA = -1;
        }
    }
    if (bestA < 0 || bestB - bestA < 2)
        return { "ok" : false, "reason" : "no continuous run where rays hit both parts", "samples" : n, "samplesHittingBoth" : hitCount };

    const tA = -halfLen + 2 * halfLen * bestA / (n - 1) + inset;
    const tB = -halfLen + 2 * halfLen * bestB / (n - 1) - inset;
    if (tB - tA < 2 * millimeter)
        return { "ok" : false, "reason" : "run too short after inset", "samples" : n, "samplesHittingBoth" : hitCount };

    // Side-edge offsets (perpendicular to the slot, along the socket)
    const ux = dy;
    const uy = -dx;
    const offs = [-W / 2, 0 * meter, W / 2];

    var secs = [];
    var heights = [];
    var tooTight = [];
    for (var m = 0; m < k; m += 1)
    {
        const t = tA + (tB - tA) * m / (k - 1);
        var shellTop = undefined;
        var mountBot = undefined;
        for (var o in offs)
        {
            const s = sampleAt(context, F, mountQ, shellQ, xc + t * dx + o * ux, yc + t * dy + o * uy, zStart, maxGap);
            if (!s.ok)
                continue;
            if (shellTop == undefined || s.zShell > shellTop)
                shellTop = s.zShell;
            if (mountBot == undefined || s.zMount < mountBot)
                mountBot = s.zMount;
        }
        if (shellTop == undefined)
            continue;
        var zBot = shellTop + wall;
        var zTop = mountBot - wall;
        const h = zTop - zBot;
        heights = append(heights, roundToPrecision(h / millimeter, 2));
        if (h < minH)
        {
            tooTight = append(tooTight, roundToPrecision((t - tA) / millimeter, 1));
            continue;
        }
        if (h > maxH)
        {
            const mid = (zBot + zTop) / 2;
            zBot = mid - maxH / 2;
            zTop = mid + maxH / 2;
        }
        secs = append(secs, { "t" : t, "zBot" : zBot, "zTop" : zTop });
    }

    const info = { "samples" : n, "samplesHittingBoth" : hitCount, "pathLengthMm" : roundToPrecision((tB - tA) / millimeter, 2),
            "availableHeightAlongSlotMm" : heights, "tooTightAtMmFromStart" : tooTight };

    if (size(tooTight) > 0)
        return mergeMaps(info, { "ok" : false, "reason" : "gap too small for min slot height + walls at " ~ size(tooTight) ~ " spot(s). Lower Min slot height or walls, raise Gap offset, or shift the slot" });
    if (size(secs) < 2)
        return mergeMaps(info, { "ok" : false, "reason" : "fewer than 2 usable sections" });

    // Extra sections past both edges (same heights as the end sections) so the slot opens cleanly
    const ext = inset + 3 * millimeter;
    const first = secs[0];
    const last = secs[size(secs) - 1];
    secs = concatenateArrays([[{ "t" : first.t - ext, "zBot" : first.zBot, "zTop" : first.zTop }], secs,
                [{ "t" : last.t + ext, "zBot" : last.zBot, "zTop" : last.zTop }]]);

    if (dbg)
    {
        for (var sec in secs)
        {
            debug(context, toWorld(F, vector(xc + sec.t * dx, yc + sec.t * dy, sec.zBot)), DebugColor.MAGENTA);
            debug(context, toWorld(F, vector(xc + sec.t * dx, yc + sec.t * dy, sec.zTop)), DebugColor.MAGENTA);
        }
    }
    return mergeMaps(info, { "ok" : true, "reason" : "ok", "secs" : secs, "sections" : size(secs) });
}