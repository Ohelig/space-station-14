using System.Linq;
using Content.Server.Construction.Commands;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.SubFloor;
using Content.Shared.Tag;
using Content.Shared.Wall;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    [Dependency] private ITileDefinitionManager _tileDefinitions = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    private static readonly ProtoId<TagPrototype> WindowTag = "Window";
    private static readonly ProtoId<TagPrototype> DirectionalWindowTag = "DirectionalWindow";

    private void ValidateStructureTiles(MapId map, ContentTileDefinition doorTile, List<MapValidationIssue> issues)
    {
        var tiles = new Dictionary<(EntityUid Grid, Vector2i Tile), List<EntityUid>>();
        var windows = new List<(EntityUid Uid, EntityUid Grid, Vector2i Tile, string TileId)>();
        var grillePrototypes = new Dictionary<string, bool>();
        var shutterPrototypes = new Dictionary<string, bool>();
        var curtainPrototypes = new Dictionary<string, bool>();
        var windoorPrototypes = new Dictionary<string, bool>();
        var plating = _tileDefinitions[TileWallsCommand.TilePrototypeId].TileId;
        var entities = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (entities.MoveNext(out var uid, out var xform, out var meta))
        {
            if (xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var key = (grid, tile);
            if (!tiles.TryGetValue(key, out var occupants))
                tiles[key] = occupants = [];
            occupants.Add(uid);

            if (!xform.Anchored)
                continue;

            var isWall = _tags.HasTag(uid, TileWallsCommand.WallTag);
            var diagonal = _tags.HasTag(uid, TileWallsCommand.DiagonalTag);
            var isWindow = _tags.HasTag(uid, WindowTag) && !_tags.HasTag(uid, DirectionalWindowTag) &&
                !diagonal && !HasPartialWindowShape(uid);
            var isDoor = HasComp<DoorComponent>(uid) &&
                !Inherits(meta.EntityPrototype, "BaseCurtains", curtainPrototypes) &&
                !Inherits(meta.EntityPrototype, "BaseShutter", shutterPrototypes) &&
                !Inherits(meta.EntityPrototype, "BaseWindoor", windoorPrototypes);
            if (!isWall && !isWindow && !isDoor)
                continue;

            var tileRef = _map.GetTileRef(grid, gridComp, tile);
            var tileId = _tileDefinitions[tileRef.Tile.TypeId].ID;
            if (isWall && !diagonal && tileRef.Tile.TypeId != plating)
                issues.Add(TileIssue(uid, grid, tile, MapValidationIssueKind.WallTile, tileId));
            if (isDoor && tileRef.Tile.TypeId != doorTile.TileId)
                issues.Add(TileIssue(uid, grid, tile, MapValidationIssueKind.DoorTile, tileId, doorTile.ID));
            if (isWindow)
                windows.Add((uid, grid, tile, tileId));
        }

        foreach (var (window, grid, tile, tileId) in windows)
        {
            var occupants = tiles[(grid, tile)];
            var hasGrille = false;
            foreach (var occupant in occupants)
            {
                if (occupant == window)
                    continue;

                var meta = MetaData(occupant);
                var isGrille = Transform(occupant).Anchored &&
                    !_tags.HasTag(occupant, TileWallsCommand.DiagonalTag) &&
                    Inherits(meta.EntityPrototype, "Grille", grillePrototypes);
                if (isGrille)
                {
                    hasGrille = true;
                    continue;
                }

                if (!_tags.HasTag(occupant, TileWallsCommand.WallTag) &&
                    !_tags.HasTag(occupant, WindowTag) &&
                    (HasComp<SubFloorHideComponent>(occupant) ||
                     HasComp<WallMountComponent>(occupant) ||
                     Inherits(meta.EntityPrototype, "BaseShutter", shutterPrototypes)))
                    continue;

                issues.Add(TileIssue(window, grid, tile, MapValidationIssueKind.WindowEntity, meta.EntityName));
            }

            var wrongTile = tileId != TileWallsCommand.TilePrototypeId.Id;
            if (wrongTile || !hasGrille)
            {
                var issue = TileIssue(window, grid, tile, MapValidationIssueKind.WindowTile, tileId);
                issue.WrongTile = wrongTile;
                issue.MissingGrille = !hasGrille;
                issues.Add(issue);
            }
        }
    }

    private MapValidationIssue TileIssue(EntityUid uid, EntityUid grid, Vector2i tile, MapValidationIssueKind kind, string detail,
        string expected = "")
        => new(GetNetEntity(uid), MetaData(uid).EntityName, MetaData(grid).EntityName,
            tile.X, tile.Y, 0, 0, 0, false, kind, detail: detail, expected: expected);

    private bool HasPartialWindowShape(EntityUid uid)
    {
        if (!TryComp<FixturesComponent>(uid, out var fixtures) || !fixtures.Fixtures.TryGetValue("fix1", out var fixture))
            return false;

        // Some directional and diagonal window prototypes lack the corresponding tags.
        if (fixture.Shape is PolygonShape polygon && polygon.VertexCount > 0)
        {
            return polygon.VertexCount == 3 ||
                polygon.Vertices.Max(v => v.X) - polygon.Vertices.Min(v => v.X) < 0.5f ||
                polygon.Vertices.Max(v => v.Y) - polygon.Vertices.Min(v => v.Y) < 0.5f;
        }

        return fixture.Shape is PhysShapeAabb box && (box.LocalBounds.Width < 0.5f || box.LocalBounds.Height < 0.5f);
    }
}
