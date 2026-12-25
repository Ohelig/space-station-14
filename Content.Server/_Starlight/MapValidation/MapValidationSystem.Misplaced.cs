// oheligs-mapping-tricks: fork-owned validation of wall-mounted cameras and light fixtures.
// Merge context: fixture families include always-powered variants without PoweredLight; cameras face opposite their direction.
using Content.Server.Construction.Commands;
using Content.Server.Light.Components;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Doors.Components;
using Content.Shared.Light.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.Wall;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    private bool IsMisplacedItem(EntityUid uid, Dictionary<string, bool>? fixturePrototypes = null)
    {
        if (HasComp<SurveillanceCameraComponent>(uid) || HasComp<EmergencyLightComponent>(uid) ||
            HasComp<PoweredLightComponent>(uid) && HasComp<WallMountComponent>(uid))
            return true;

        var prototype = MetaData(uid).EntityPrototype;
        if (prototype == null)
            return false;
        if (fixturePrototypes != null && fixturePrototypes.TryGetValue(prototype.ID, out var cached))
            return cached;

        foreach (var (id, _) in _prototypes.EnumerateAllParents<EntityPrototype>(prototype.ID, true))
        {
            if (id is "AlwaysPoweredWallLight" or "AlwaysPoweredStrobeLight")
            {
                if (fixturePrototypes != null)
                    fixturePrototypes[prototype.ID] = true;
                return true;
            }
        }

        if (fixturePrototypes != null)
            fixturePrototypes[prototype.ID] = false;
        return false;
    }

    /// <summary>
    /// Finds fixtures inside walls, facing away from doors, or without wall-like support.
    /// </summary>
    public void ValidateMisplacedItems(MapId map, List<MapValidationIssue> issues)
    {
        var surfaces = new Dictionary<(EntityUid Grid, Vector2i Tile), (bool Wall, EntityUid? Door, EntityUid? Overlay)>();
        var shutters = new Dictionary<string, bool>();
        var curtains = new Dictionary<string, bool>();
        var structures = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (structures.MoveNext(out var uid, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            var door = HasComp<DoorComponent>(uid);
            var wall = !door && (_tags.HasTag(uid, TileWallsCommand.WallTag) || _tags.HasTag(uid, WindowTag));
            if ((!wall && !door) || _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var key = (grid, tile);
            var existing = surfaces.GetValueOrDefault(key);
            var overlay = door && (Inherits(meta.EntityPrototype, "BaseShutter", shutters) ||
                                   Inherits(meta.EntityPrototype, "BaseCurtains", curtains));
            surfaces[key] = (existing.Wall || wall,
                door && !overlay ? uid : existing.Door,
                overlay ? uid : existing.Overlay);
        }

        var fixturePrototypes = new Dictionary<string, bool>();
        var query = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var xform, out var meta))
        {
            if (xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            if (!IsMisplacedItem(uid, fixturePrototypes) || _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var direction = _transform.GetWorldRotation(xform) - _transform.GetWorldRotation(grid);
            if (TryComp<WallMountComponent>(uid, out var mount))
                direction += mount.Direction;
            var offset = direction.GetCardinalDir().ToIntVec();
            var behind = HasComp<SurveillanceCameraComponent>(uid) ? tile + offset : tile - offset;
            var support = surfaces.GetValueOrDefault((grid, behind));
            var door = support.Door ?? (support.Wall ? null : support.Overlay);
            var inside = surfaces.GetValueOrDefault((grid, tile)).Wall;
            var reason = inside ? MapValidationPlacementIssue.InsideWall
                : door != null ? MapValidationPlacementIssue.Door
                : !support.Wall ? MapValidationPlacementIssue.NoSupport
                : (MapValidationPlacementIssue?) null;
            if (reason == null)
                continue;

            issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.MisplacedItem,
                detail: door is { } doorUid ? MetaData(doorUid).EntityName : "",
                placementIssue: reason.Value));
        }
    }
}
