FeatureScript 3083;
import(path : "onshape/std/common.fs", version : "3083.0");

// G3 Fillet - curvature-continuous ("Apple style") edge blend for straight edges
//
// Cross section is a single Bezier curve whose end control points are collinear
// with each adjacent face:
//   G2 -> degree 5, 3 control points on each face  (curvature = 0 at the edges)
//   G3 -> degree 7, 4 control points on each face  (curvature AND its rate = 0)
// The profile is extruded along the edge and subtracted (convex edge) or
// added (concave edge).

export enum BlendContinuity
{
    annotation { "Name" : "G2 (curvature)" }
    G2,
    annotation { "Name" : "G3 (curvature rate)" }
    G3
}

const TEST_OFFSET = 0.01 * millimeter; // probe distance to find which side a face lies on
const END_OVERCUT = 0.1 * millimeter;  // extends convex cut tools past edge ends (avoids coplanar booleans)

/**
 * Geometry of one straight edge between two planar faces.
 * leg1 / leg2: unit vectors lying on each face, perpendicular to the edge,
 * pointing away from the edge into the face.
 */
export function getEdgeFrame(context is Context, edge is Query) returns map
{
    const tangent = evEdgeTangentLine(context, { "edge" : edge, "parameter" : 0 });
    const dir = tangent.direction;
    const start = tangent.origin;
    const length = evLength(context, { "entities" : edge });

    const faces = evaluateQuery(context, qAdjacent(edge, AdjacencyType.EDGE, EntityType.FACE));
    if (size(faces) != 2)
    {
        throw regenError("Edge must be shared by exactly two faces.", ["edges"], edge);
    }
    for (var face in faces)
    {
        if (size(evaluateQuery(context, qGeometry(face, GeometryType.PLANE))) == 0)
        {
            throw regenError("Both faces next to the edge must be planar (v1 limitation).", ["edges"], edge);
        }
    }

    const mid = start + dir * (length / 2);
    const n1 = evPlane(context, { "face" : faces[0] }).normal;
    const n2 = evPlane(context, { "face" : faces[1] }).normal;
    const leg1 = getLegIntoFace(context, faces[0], n1, dir, mid);
    const leg2 = getLegIntoFace(context, faces[1], n2, dir, mid);

    const legCos = dot(leg1, leg2);
    if (legCos < -0.985) // faces almost tangent (> ~170 deg between legs)
    {
        throw regenError("Faces are almost tangent; nothing to blend.", ["edges"], edge);
    }

    return {
            "start" : start,
            "dir" : dir,
            "length" : length,
            "leg1" : leg1,
            "leg2" : leg2,
            // Convex edge: walking along face 1 moves against face 2's outward normal
            "isConvex" : dot(leg1, n2) < 0
        };
}

function getLegIntoFace(context is Context, face is Query, normal is Vector, edgeDir is Vector, mid is Vector) returns Vector
{
    const candidate = normalize(cross(edgeDir, normal));
    const dPlus = evDistance(context, { "side0" : face, "side1" : mid + candidate * TEST_OFFSET }).distance;
    const dMinus = evDistance(context, { "side0" : face, "side1" : mid - candidate * TEST_OFFSET }).distance;
    return (dPlus <= dMinus) ? candidate : -candidate;
}

/**
 * Bezier control points (2D sketch coords, origin = corner).
 * k = continuity order (2 or 3); k + 1 points on each leg.
 * shape in (0, 1]: how far the inner control points march toward the corner.
 *   1   -> innermost points sit on the corner (fullest, closest to a sharp edge)
 *   low -> points cluster near the setback (flatter, chamfer-like)
 */
export function g3ControlPoints(u1 is Vector, u2 is Vector, setback is ValueWithUnits, shape is number, k is number) returns array
{
    var points = [];
    for (var i = 0; i <= k; i += 1)
    {
        points = append(points, u1 * setback * (1 - shape * i / k));
    }
    for (var j = 0; j <= k; j += 1)
    {
        points = append(points, u2 * setback * (1 - shape * (k - j) / k));
    }
    return points;
}

function buildEdgeTool(context is Context, id is Id, frame is map, definition is map) returns Id
{
    const k = (definition.continuity == BlendContinuity.G3) ? 3 : 2;

    // Convex: overshoot both ends so the cut is clean. Concave: exact length so no
    // material sticks out past the part.
    const overcut = frame.isConvex ? END_OVERCUT : 0 * meter;
    const origin = frame.start - frame.dir * overcut;
    const depth = frame.length + 2 * overcut;

    // Sketch plane: normal = edge dir, X = leg1, Y = cross(dir, leg1)
    const yAxis = cross(frame.dir, frame.leg1);
    const u1 = vector(1, 0);
    const u2 = vector(dot(frame.leg2, frame.leg1), dot(frame.leg2, yAxis));

    const sketchId = id + "sketch";
    const sketch = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : plane(origin, frame.dir, frame.leg1)
            });

    const pts = g3ControlPoints(u1, u2, definition.setback, definition.shape, k);
    const corner = vector(0, 0) * meter;

    skBezier(sketch, "blend", { "points" : pts });
    skLineSegment(sketch, "leg2", { "start" : pts[size(pts) - 1], "end" : corner });
    skLineSegment(sketch, "leg1", { "start" : corner, "end" : pts[0] });
    skSolve(sketch);

    const region = qSketchRegion(sketchId);
    if (size(evaluateQuery(context, region)) == 0)
    {
        throw regenError("Blend profile did not close.");
    }

    const extrudeId = id + "extrude";
    opExtrude(context, extrudeId, {
                "entities" : region,
                "direction" : frame.dir,
                "endBound" : BoundingType.BLIND,
                "endDepth" : depth
            });

    opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(sketchId, EntityType.BODY) });
    return extrudeId;
}

annotation { "Feature Type Name" : "G3 Fillet",
             "Feature Type Description" : "Curvature-continuous (G2/G3) blend on straight edges between planar faces" }
export const g3Fillet = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Edges", "Filter" : EntityType.EDGE && GeometryType.LINE && ConstructionObject.NO && SketchObject.NO }
        definition.edges is Query;

        annotation { "Name" : "Setback (distance from edge)" }
        isLength(definition.setback, { (millimeter) : [0.01, 5, 1000] } as LengthBoundSpec);

        annotation { "Name" : "Continuity", "Default" : BlendContinuity.G3 }
        definition.continuity is BlendContinuity;

        annotation { "Name" : "Shape (fullness)" }
        isReal(definition.shape, { (unitless) : [0.2, 0.7, 1] } as RealBoundSpec);
    }
    {
        const edges = evaluateQuery(context, definition.edges);
        if (size(edges) == 0)
        {
            throw regenError("Select at least one straight edge.", ["edges"]);
        }

        // Evaluate all geometry BEFORE modifying anything: booleans would trim edges
        // that share a vertex.
        var frames = [];
        var owners = [];
        for (var edge in edges)
        {
            frames = append(frames, getEdgeFrame(context, edge));
            const owner = evaluateQuery(context, qBodyType(qOwnerBody(edge), BodyType.SOLID));
            if (size(owner) == 0)
            {
                throw regenError("Edge must belong to a solid part.", ["edges"], edge);
            }
            owners = append(owners, owner[0]);
        }

        var cutTools = [];
        var cutTargets = [];
        var addBodies = [];  // distinct owner bodies with concave edges
        var addTools = [];   // array of arrays of tool queries, parallel to addBodies

        for (var i = 0; i < size(frames); i += 1)
        {
            const toolId = buildEdgeTool(context, id + ("edge" ~ i), frames[i], definition);
            const tool = qCreatedBy(toolId, EntityType.BODY);

            if (frames[i].isConvex)
            {
                cutTools = append(cutTools, tool);
                cutTargets = append(cutTargets, owners[i]);
            }
            else
            {
                var slot = -1;
                for (var j = 0; j < size(addBodies); j += 1)
                {
                    if (addBodies[j] == owners[i])
                        slot = j;
                }
                if (slot == -1)
                {
                    addBodies = append(addBodies, owners[i]);
                    addTools = append(addTools, [tool]);
                }
                else
                {
                    addTools[slot] = append(addTools[slot], tool);
                }
            }
        }

        if (size(cutTools) > 0)
        {
            opBoolean(context, id + "cut", {
                        "tools" : qUnion(cutTools),
                        "targets" : qUnion(cutTargets),
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }

        for (var j = 0; j < size(addBodies); j += 1)
        {
            opBoolean(context, id + ("add" ~ j), {
                        "tools" : qUnion(concatenateArrays([[addBodies[j]], addTools[j]])),
                        "operationType" : BooleanOperationType.UNION
                    });
        }
    });
