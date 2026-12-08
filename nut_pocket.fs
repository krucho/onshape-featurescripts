FeatureScript 3083;
import(path : "onshape/std/common.fs", version : "3083.0");

// Nut Pocket - Hex Pocket + Side Nut Trap

export enum NutSize
{
    annotation { "Name" : "M3" }
    M3,
    annotation { "Name" : "M4" }
    M4,
    annotation { "Name" : "M5" }
    M5,
    annotation { "Name" : "M6" }
    M6
}

export enum PocketType
{
    annotation { "Name" : "Hex Pocket" }
    HEX_POCKET,
    annotation { "Name" : "Side Nut Trap" }
    SIDE_NUT_TRAP
}

export enum HexRotationMode
{
    annotation { "Name" : "Preset" }
    PRESET,
    annotation { "Name" : "Custom" }
    CUSTOM
}

// Only two distinct hex orientations (repeats every 60 deg)
export enum HexRotationPreset
{
    annotation { "Name" : "0 deg" }
    DEG_0,
    annotation { "Name" : "30 deg" }
    DEG_30
}

export function getHexRotationAngle(definition is map) returns ValueWithUnits
{
    if (definition.rotationMode == HexRotationMode.CUSTOM)
    {
        return definition.hexRotation;
    }
    else if (definition.rotationPreset == HexRotationPreset.DEG_30)
    {
        return 30 * degree;
    }
    else
    {
        return 0 * degree;
    }
}

export type NutDimensions typecheck canBeNutDimensions;

export predicate canBeNutDimensions(value)
{
    value is map;
    isLength(value.acrossFlats);
    isLength(value.thickness);
}

export function getNutDimensions(size is NutSize) returns NutDimensions
{
    if (size == NutSize.M3)
    {
        return { "acrossFlats" : 5.5 * millimeter, "thickness" : 2.4 * millimeter } as NutDimensions;
    }
    else if (size == NutSize.M4)
    {
        return { "acrossFlats" : 7.0 * millimeter, "thickness" : 3.2 * millimeter } as NutDimensions;
    }
    else if (size == NutSize.M5)
    {
        return { "acrossFlats" : 8.0 * millimeter, "thickness" : 4.0 * millimeter } as NutDimensions;
    }
    else
    {
        return { "acrossFlats" : 10.0 * millimeter, "thickness" : 5.0 * millimeter } as NutDimensions;
    }
}

export type HoleReference typecheck canBeHoleReference;

export predicate canBeHoleReference(value)
{
    value is map;
    is3dLengthVector(value.center);
    is3dDirection(value.axis);
    isLength(value.radius);
}

export function getHoleReference(context is Context, holeEdge is Query) returns HoleReference
{
    const curve = evCurveDefinition(context, { "edge" : holeEdge });

    if (!(curve is Circle))
    {
        throw regenError("Select a circular edge (screw hole).", ["holeEdge"]);
    }

    return {
            "center" : curve.coordSystem.origin,
            "axis" : curve.coordSystem.zAxis,
            "radius" : curve.radius
        } as HoleReference;
}

export function hexCircumradius(acrossFlats is ValueWithUnits) returns ValueWithUnits
{
    return acrossFlats / sqrt(3);
}

/**
 * Direction into the solid along the hole axis.
 * Uses the planar face adjacent to the hole edge so orientation does not
 * depend on the arbitrary sense of the circular edge.
 */
export function getScrewDirection(context is Context, holeEdge is Query, hole is HoleReference, flip is boolean) returns Vector
{
    var intoPart = -hole.axis;

    const planarFaces = evaluateQuery(context, qGeometry(qEdgeAdjacent(holeEdge, EntityType.FACE), GeometryType.PLANE));
    if (size(planarFaces) == 1)
    {
        const facePlane = evPlane(context, { "face" : planarFaces[0] });
        // Face normal points out of the solid; into-part is the hole-axis
        // direction that opposes that outward normal.
        intoPart = (dot(hole.axis, facePlane.normal) > 0) ? -hole.axis : hole.axis;
    }

    return flip ? -intoPart : intoPart;
}

/**
 * Side entry from an exit face:
 * direction = from hole center toward that face (projected perp to screw),
 * distToFace = distance from hole center to the face along that direction.
 */
export function getSideEntryFromFace(context is Context, exitFace is Query, holeCenter is Vector, screwDir is Vector) returns map
{
    const facePlane = evPlane(context, { "face" : exitFace });
    const signedDist = dot(holeCenter - facePlane.origin, facePlane.normal);
    const toFace = -signedDist * facePlane.normal;
    const projected = toFace - dot(toFace, screwDir) * screwDir;
    const projectedLength = norm(projected);

    if (tolerantEquals(projectedLength, 0 * meter))
    {
        throw regenError("Exit face must not be parallel to the screw axis plane. Pick the side wall.", ["exitFace"]);
    }

    return {
            "direction" : projected / projectedLength,
            "distToFace" : projectedLength
        };
}

export function subtractToolFromOwner(context is Context, id is Id, toolId is Id, holeEdge is Query, sketchId is Id)
{
    const tools = qBodyType(qEntityFilter(qCreatedBy(toolId, EntityType.BODY), EntityType.BODY), BodyType.SOLID);
    const targets = qBodyType(qEntityFilter(qOwnerBody(holeEdge), EntityType.BODY), BodyType.SOLID);

    if (size(evaluateQuery(context, tools)) == 0)
    {
        throw regenError("Cut tool was not a solid. The side profile may not have closed.");
    }
    if (size(evaluateQuery(context, targets)) == 0)
    {
        throw regenError("Screw hole must belong to a solid part.", ["holeEdge"]);
    }

    opBoolean(context, id + "cut", {
                "tools" : tools,
                "targets" : targets,
                "operationType" : BooleanOperationType.SUBTRACTION
            });

    opDeleteBodies(context, id + "deleteSketch", {
                "entities" : qCreatedBy(sketchId, EntityType.BODY)
            });
}

export function buildHexPocket(context is Context, id is Id, definition is map, hole is HoleReference, nut is NutDimensions)
{
    const pocketAcrossFlats = nut.acrossFlats + 2 * definition.clearanceXY;
    const circumRadius = hexCircumradius(pocketAcrossFlats);
    const extrudeDir = getScrewDirection(context, definition.holeEdge, hole, definition.flipDirection);

    const sketchId = id + "hexSketch";
    const sketch = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : plane(hole.center, extrudeDir)
            });

    const angle = getHexRotationAngle(definition);
    const firstVertex = vector(circumRadius * cos(angle), circumRadius * sin(angle));

    skRegularPolygon(sketch, "hex", {
                "center" : vector(0, 0) * meter,
                "firstVertex" : firstVertex,
                "sides" : 6
            });
    skSolve(sketch);

    const extrudeId = id + "hexExtrude";
    opExtrude(context, extrudeId, {
                "entities" : qSketchRegion(sketchId),
                "direction" : extrudeDir,
                "endBound" : BoundingType.BLIND,
                "endDepth" : definition.depth
            });

    subtractToolFromOwner(context, id, extrudeId, definition.holeEdge, sketchId);
}

// Side nut trap viewed along the screw:
// house profile in the hole plane, peak opposite the exit; extruded along the
// screw by nut thickness. faceOffset is distance from the hole face (circle)
// to the start of the pocket along the screw.
export function buildSideNutTrap(context is Context, id is Id, definition is map, hole is HoleReference, nut is NutDimensions)
{
    const screwDir = getScrewDirection(context, definition.holeEdge, hole, definition.flipDirection);
    const side = getSideEntryFromFace(context, definition.exitFace, hole.center, screwDir);
    const entryDir = side.direction; // hole center -> exit face
    const distToFace = side.distToFace;

    const halfWidth = (nut.acrossFlats + 2 * definition.clearanceXY) / 2;
    const nutDepth = nut.thickness + definition.clearanceZ;
    const roofRise = halfWidth / tan(definition.roofAngle);
    const rectHalf = halfWidth;

    // Looking along screwDir (into the part):
    //   X = nut width
    //   Y = -entryDir (peak away from exit, open toward exit)
    const widthDir = normalize(cross(screwDir, entryDir));

    // Distance from the hole-face circle into the part to the pocket start.
    // Tiny minimum inset avoids a coplanar boolean with the hole face.
    const faceOffset = max(definition.faceOffset, 0.05 * millimeter);
    const openOvercut = 0.2 * millimeter;

    const sketchOrigin = hole.center + screwDir * faceOffset;
    const sketchId = id + "sideSketch";
    const sketch = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : plane(sketchOrigin, screwDir, widthDir)
            });

    const peakY = rectHalf + roofRise;
    const roofY = rectHalf;
    const bottomY = -(distToFace + openOvercut);

    // Sharp peak — a flat tip would be a horizontal overhang even at 45 deg
    const tip = vector(0 * meter, peakY);
    const rightRoof = vector(halfWidth, roofY);
    const rightBottom = vector(halfWidth, bottomY);
    const leftBottom = vector(-halfWidth, bottomY);
    const leftRoof = vector(-halfWidth, roofY);

    skLineSegment(sketch, "s1", { "start" : leftRoof, "end" : tip });
    skLineSegment(sketch, "s2", { "start" : tip, "end" : rightRoof });
    skLineSegment(sketch, "s3", { "start" : rightRoof, "end" : rightBottom });
    skLineSegment(sketch, "s4", { "start" : rightBottom, "end" : leftBottom });
    skLineSegment(sketch, "s5", { "start" : leftBottom, "end" : leftRoof });
    skSolve(sketch);

    const region = qContainsPoint(qSketchRegion(sketchId), sketchOrigin);
    if (size(evaluateQuery(context, region)) == 0)
    {
        throw regenError("Side trap sketch did not create a closed region.");
    }

    const extrudeId = id + "sideExtrude";
    opExtrude(context, extrudeId, {
                "entities" : region,
                "direction" : screwDir,
                "endBound" : BoundingType.BLIND,
                "endDepth" : nutDepth
            });

    subtractToolFromOwner(context, id, extrudeId, definition.holeEdge, sketchId);
}

annotation { "Feature Type Name" : "Nut Pocket", "Feature Type Description" : "Nut pocket / side nut trap aligned to a screw hole" }
export const nutPocket = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Screw hole", "Filter" : EntityType.EDGE && GeometryType.CIRCLE, "MaxNumberOfPicks" : 1 }
        definition.holeEdge is Query;

        annotation { "Name" : "Nut size", "Default" : NutSize.M4 }
        definition.nutSize is NutSize;

        annotation { "Name" : "Type", "Default" : PocketType.HEX_POCKET }
        definition.pocketType is PocketType;

        annotation { "Name" : "Clearance XY" }
        isLength(definition.clearanceXY, { (millimeter) : [-0.05, 0.15, 1] } as LengthBoundSpec);

        if (definition.pocketType == PocketType.HEX_POCKET)
        {
            annotation { "Name" : "Depth" }
            isLength(definition.depth, { (millimeter) : [0.1, 3.3, 50] } as LengthBoundSpec);

            annotation { "Name" : "Rotation", "Default" : HexRotationMode.PRESET }
            definition.rotationMode is HexRotationMode;

            if (definition.rotationMode == HexRotationMode.PRESET)
            {
                annotation { "Name" : "Preset angle", "Default" : HexRotationPreset.DEG_0 }
                definition.rotationPreset is HexRotationPreset;
            }
            else
            {
                annotation { "Name" : "Custom angle" }
                isAngle(definition.hexRotation, ANGLE_360_BOUNDS);
            }
        }
        else
        {
            annotation { "Name" : "Exit face", "Filter" : EntityType.FACE && GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
            definition.exitFace is Query;

            annotation { "Name" : "Clearance Z" }
            isLength(definition.clearanceZ, { (millimeter) : [-0.05, 0.10, 1] } as LengthBoundSpec);

            annotation { "Name" : "Offset from hole face" }
            isLength(definition.faceOffset, { (millimeter) : [0, 0.2, 50] } as LengthBoundSpec);

            annotation { "Name" : "Roof angle" }
            isAngle(definition.roofAngle, { (degree) : [20, 45, 60] } as AngleBoundSpec);
        }

        annotation { "Name" : "Flip direction" }
        definition.flipDirection is boolean;
    }
    {
        const hole = getHoleReference(context, definition.holeEdge);
        const nut = getNutDimensions(definition.nutSize);

        if (definition.pocketType == PocketType.HEX_POCKET)
        {
            buildHexPocket(context, id, definition, hole, nut);
        }
        else
        {
            buildSideNutTrap(context, id, definition, hole, nut);
        }
    });
