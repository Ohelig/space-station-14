// oheligs-mapping-tricks: fork-owned validation of overlapping anchored entities and allowed combinations.
// Merge context: cable type access is provided by CableSystem.
using System;
using System.Linq;
using System.Numerics;
using Content.Server.Construction;
using Content.Server.Construction.Commands;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Starlight.Atmos;
using Content.Shared._Starlight.Atmos.EntitySystems;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Disposal.Tube;
using Content.Shared.Doors.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    [Dependency] private ConstructionSystem _construction = default!;
    [Dependency] private CableSystem _cables = default!;
    [Dependency] private PipeRestrictOverlapSystem _pipeOverlap = default!;

    /// <summary>
    /// Checks coincident anchored entities without combining separate cable or atmos networks.
    /// </summary>
    public void ValidateDuplicates(MapId map, List<MapValidationIssue> issues)
    {
        var positions = new Dictionary<(EntityUid Grid, Vector2 Position), List<(EntityUid Entity, Angle Rotation)>>();
        var pipePrototypes = new Dictionary<string, bool>();
        var ovenPrototypes = new Dictionary<string, bool>();
        var stovePrototypes = new Dictionary<string, bool>();
        var posterPrototypes = new Dictionary<string, bool>();
        var ancestors = new Dictionary<string, HashSet<string>>();

        HashSet<string> ConcreteAncestors(EntityPrototype prototype)
        {
            if (ancestors.TryGetValue(prototype.ID, out var cached))
                return cached;

            var result = new HashSet<string>();
            foreach (var (id, parent) in _prototypes.EnumerateAllParents<EntityPrototype>(prototype.ID, true))
            {
                if (parent is { Abstract: false })
                    result.Add(id);
            }
            return ancestors[prototype.ID] = result;
        }

        bool SameKind(EntityUid first, EntityUid second)
        {
            var firstPoster = IsPosterOrSpawner(first);
            var secondPoster = IsPosterOrSpawner(second);
            if (firstPoster || secondPoster)
            {
                var other = firstPoster ? second : first;
                return !_tags.HasTag(other, TileWallsCommand.WallTag) && !_tags.HasTag(other, WindowTag);
            }

            var firstPrototype = MetaData(first).EntityPrototype;
            var secondPrototype = MetaData(second).EntityPrototype;
            var firstCable = TryComp<CableComponent>(first, out var cable1);
            var secondCable = TryComp<CableComponent>(second, out var cable2);
            if (firstCable || secondCable)
                return cable1 != null && cable2 != null && _cables.GetCableType(cable1) == _cables.GetCableType(cable2);

            if ((Inherits(firstPrototype, "KitchenOven", ovenPrototypes) &&
                 Inherits(secondPrototype, "KitchenStove", stovePrototypes)) ||
                (Inherits(firstPrototype, "KitchenStove", stovePrototypes) &&
                 Inherits(secondPrototype, "KitchenOven", ovenPrototypes)))
                return false;

            var firstPipe = Inherits(firstPrototype, "GasPipeSansLayers", pipePrototypes);
            var secondPipe = Inherits(secondPrototype, "GasPipeSansLayers", pipePrototypes);
            if (firstPipe || secondPipe)
            {
                if (!firstPipe || !secondPipe ||
                    !TryComp<NodeContainerComponent>(first, out var nodes1) ||
                    !TryComp<NodeContainerComponent>(second, out var nodes2))
                    return false;

                if (!nodes1.Nodes.Values.Any(node => node is IPipeNode) &&
                    !nodes2.Nodes.Values.Any(node => node is IPipeNode))
                    return firstPrototype?.ID == secondPrototype?.ID;

                return _pipeOverlap.PipeNodesOverlap((first, nodes1, Transform(first)), (second, nodes2, Transform(second)));
            }

            var firstDisposal = HasComp<DisposalTubeComponent>(first);
            var secondDisposal = HasComp<DisposalTubeComponent>(second);
            if (firstDisposal || secondDisposal)
                return firstDisposal && secondDisposal;

            var firstFirelock = HasComp<FirelockComponent>(first);
            var secondFirelock = HasComp<FirelockComponent>(second);
            if (firstFirelock || secondFirelock)
                return firstFirelock && secondFirelock;

            var firstWall = _tags.HasTag(first, TileWallsCommand.WallTag);
            var secondWall = _tags.HasTag(second, TileWallsCommand.WallTag);
            if (firstWall || secondWall)
                return firstWall && secondWall;

            var firstWindow = _tags.HasTag(first, WindowTag);
            var secondWindow = _tags.HasTag(second, WindowTag);
            if (firstWindow || secondWindow)
                return firstWindow && secondWindow;

            if (firstPrototype == null || secondPrototype == null)
                return false;

            if (firstPrototype.ID == secondPrototype.ID ||
                ConcreteAncestors(firstPrototype).Overlaps(ConcreteAncestors(secondPrototype)))
                return true;

            var graph = _construction.GetCurrentGraph(first);
            return graph != null && graph == _construction.GetCurrentGraph(second);
        }

        bool IsPosterOrSpawner(EntityUid entity)
        {
            var prototype = MetaData(entity).EntityPrototype;
            return Inherits(prototype, "PosterBase", posterPrototypes) ||
                   prototype?.ID.StartsWith("RandomPoster", StringComparison.Ordinal) == true;
        }

        var entities = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (entities.MoveNext(out var uid, out var xform, out var meta))
        {
            var poster = Inherits(meta.EntityPrototype, "PosterBase", posterPrototypes) ||
                         meta.EntityPrototype?.ID.StartsWith("RandomPoster", StringComparison.Ordinal) == true;
            if ((!xform.Anchored && !poster) || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var position = _map.LocalToGrid(grid, gridComp, xform.Coordinates);
            var rotation = _transform.GetWorldRotation(xform).Reduced();
            var key = (grid, position);
            if (!positions.TryGetValue(key, out var previous))
                positions[key] = previous = [];

            foreach (var other in previous)
            {
                if (other.Rotation != rotation && !poster && !IsPosterOrSpawner(other.Entity))
                    continue;

                if (!SameKind(other.Entity, uid))
                    continue;

                var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
                issues.Add(TileIssue(uid, grid, tile, MapValidationIssueKind.Duplicate, MetaData(other.Entity).EntityName));
                break;
            }
            previous.Add((uid, rotation));
        }
    }
}
