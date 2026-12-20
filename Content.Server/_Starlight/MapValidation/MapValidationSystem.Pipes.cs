// oheligs-mapping-tricks: fork-owned pre-mapinit atmospheric pipe connectivity and network validation.
// Merge context: preserve the docking-facing port exception and shared freezer checks in the other partials.
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Shuttles.Components;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Labels.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.SprayPainter.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    private static readonly EntProtoId SprayPainterPrototype = "SprayPainter";

    [Flags]
    private enum PipeNetworkMarker : byte
    {
        None = 0,
        Waste = 1,
        Distribution = 2,
    }

    /// <summary>
    /// Checks pipe connections using the pre-map-init node topology rather than runtime pipe networks.
    /// </summary>
    public void ValidatePipes(MapId map, List<MapValidationIssue> issues)
    {
        ValidateFreezerDevices(map, issues);
        var painter = _prototypes.Index(SprayPainterPrototype);
        if (!painter.Components.TryGetComponent("SprayPainter", out var component) ||
            component is not SprayPainterComponent spray ||
            !spray.ColorPalette.TryGetValue("waste", out var wasteColor) ||
            !spray.ColorPalette.TryGetValue("distro", out var distributionColor))
            throw new InvalidOperationException("The spray painter must define waste and distro pipe colors.");

        var owners = new Dictionary<EntityUid, List<PipeNode>>();
        var nodes = new Dictionary<PipeNode, int>();
        var parents = new List<int>();
        var containers = AllEntityQuery<NodeContainerComponent, TransformComponent, MetaDataComponent>();
        while (containers.MoveNext(out var uid, out var container, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !HasComp<MapGridComponent>(grid) || TerminatingOrDeleted(uid) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            foreach (var node in container.Nodes.Values)
            {
                if (node is not PipeNode pipe || node.NodeGroupID != NodeGroupID.Pipe)
                    continue;

                if (!owners.TryGetValue(uid, out var owned))
                    owners[uid] = owned = [];
                owned.Add(pipe);
                if (!pipe.Connectable(EntityManager, xform))
                    continue;

                nodes.Add(pipe, parents.Count);
                parents.Add(parents.Count);
            }
        }

        int Root(int index)
        {
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }
            return index;
        }

        var connected = new HashSet<EntityUid>();
        var connectedDirections = new Dictionary<PipeNode, PipeDirection>();
        var nodeQuery = GetEntityQuery<NodeContainerComponent>();
        var xformQuery = GetEntityQuery<TransformComponent>();

        void RecordDirection(PipeNode node, PipeDirection direction)
        {
            if (direction != PipeDirection.None && node.CurrentPipeDirection.HasDirection(direction))
                connectedDirections[node] = connectedDirections.GetValueOrDefault(node) | direction;
        }

        PipeDirection DockDirection(TransformComponent xform, TransformComponent otherXform)
        {
            if (xform.GridUid is not { } grid || otherXform.GridUid is not { } otherGrid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                !TryComp<MapGridComponent>(otherGrid, out var otherGridComp))
                return PipeDirection.None;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var otherTile = _map.TileIndicesFor(otherGrid, otherGridComp, otherXform.Coordinates);
            foreach (var dock in _map.GetAnchoredEntities(grid, gridComp, tile))
            {
                if (!TryComp<DockingComponent>(dock, out var docking) || docking.DockedWith is not { } remote ||
                    !xformQuery.TryGetComponent(remote, out var remoteXform) || !remoteXform.Anchored ||
                    remoteXform.GridUid != otherGrid ||
                    _map.TileIndicesFor(otherGrid, otherGridComp, remoteXform.Coordinates) != otherTile)
                    continue;
                return xformQuery.GetComponent(dock).LocalRotation.GetCardinalDir().ToPipeDirection();
            }
            return PipeDirection.None;
        }

        foreach (var (node, index) in nodes)
        {
            var xform = xformQuery.GetComponent(node.Owner);
            Entity<MapGridComponent>? grid = TryComp<MapGridComponent>(xform.GridUid, out var gridComp)
                ? (xform.GridUid.Value, gridComp) : null;
            foreach (var other in node.GetReachableNodes((node.Owner, xform), nodeQuery, xformQuery, grid, EntityManager))
            {
                if (other is not PipeNode otherPipe || !nodes.TryGetValue(otherPipe, out var otherIndex))
                    continue;

                parents[Root(index)] = Root(otherIndex);
                if (node.Owner == other.Owner)
                    continue;
                connected.Add(node.Owner);
                connected.Add(other.Owner);

                var otherXform = xformQuery.GetComponent(other.Owner);
                if (xform.GridUid != otherXform.GridUid)
                {
                    RecordDirection(node, DockDirection(xform, otherXform));
                    RecordDirection(otherPipe, DockDirection(otherXform, xform));
                    continue;
                }

                if (grid is not { } gridEntity || node.CurrentPipeLayer != otherPipe.CurrentPipeLayer)
                    continue;
                var offset = _map.TileIndicesFor(gridEntity.Owner, gridEntity.Comp, otherXform.Coordinates) -
                    _map.TileIndicesFor(gridEntity.Owner, gridEntity.Comp, xform.Coordinates);
                var direction = offset == Vector2i.Up ? PipeDirection.North
                    : offset == Vector2i.Down ? PipeDirection.South
                    : offset == Vector2i.Left ? PipeDirection.West
                    : offset == Vector2i.Right ? PipeDirection.East
                    : PipeDirection.None;
                if (direction == PipeDirection.None || !node.CurrentPipeDirection.HasDirection(direction) ||
                    !otherPipe.CurrentPipeDirection.HasDirection(direction.GetOpposite()))
                    continue;
                RecordDirection(node, direction);
                RecordDirection(otherPipe, direction.GetOpposite());
            }
        }

        var markers = new Dictionary<int, PipeNetworkMarker>();
        var distributionLabel = Loc.GetString("gas-pipe-sensor-distribution-loop");
        var wasteLabel = Loc.GetString("gas-pipe-sensor-waste-loop");
        foreach (var (owner, owned) in owners)
        {
            var roots = new HashSet<int>();
            foreach (var node in owned)
            {
                if (nodes.TryGetValue(node, out var index))
                    roots.Add(Root(index));
            }

            // A multiport machine can have a different network on each port.
            if (roots.Count != 1)
                continue;

            var marker = PipeNetworkMarker.None;
            if (!HasComp<GasVentPumpComponent>(owner) && !HasComp<GasPassiveVentComponent>(owner) &&
                !HasComp<GasVentScrubberComponent>(owner) &&
                TryComp<AtmosPipeColorComponent>(owner, out var color))
            {
                if (color.Color == wasteColor)
                    marker |= PipeNetworkMarker.Waste;
                if (color.Color == distributionColor)
                    marker |= PipeNetworkMarker.Distribution;
            }
            if (HasComp<GasPipeSensorComponent>(owner) &&
                TryComp<LabelComponent>(owner, out var label) && _labels.GetMapLabel(label) is { } text)
            {
                if (string.Equals(text.Trim(), wasteLabel, StringComparison.OrdinalIgnoreCase))
                    marker |= PipeNetworkMarker.Waste;
                if (string.Equals(text.Trim(), distributionLabel, StringComparison.OrdinalIgnoreCase))
                    marker |= PipeNetworkMarker.Distribution;
            }

            foreach (var root in roots)
                markers[root] = markers.GetValueOrDefault(root) | marker;
        }

        void AddIssue(EntityUid uid, MapValidationPipeIssue reason, PipeDirection missing = PipeDirection.None)
        {
            var xform = Transform(uid);
            var grid = xform.GridUid!.Value;
            var tile = _map.TileIndicesFor(grid, Comp<MapGridComponent>(grid), xform.Coordinates);
            issues.Add(new MapValidationIssue(GetNetEntity(uid), MetaData(uid).EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.Pipes, detail: reason.ToString(), pipeIssue: reason,
                missingPipeDirections: missing));
        }

        foreach (var (owner, owned) in owners)
        {
            // Portable equipment can be anchored without being attached to a connector.
            if (owned.TrueForAll(node => node is PortablePipeNode))
                continue;
            var required = PipeDirection.None;
            var present = PipeDirection.None;
            var outward = DockOutwardDirections(Transform(owner));
            var exempt = PipeDirection.None;
            foreach (var node in owned)
            {
                if (node is PortablePipeNode)
                    continue;
                var nodeExempt = nodes.ContainsKey(node) ? node.CurrentPipeDirection & outward : PipeDirection.None;
                exempt |= nodeExempt;
                required |= node.CurrentPipeDirection & ~nodeExempt;
                present |= connectedDirections.GetValueOrDefault(node);
            }
            var missing = required & ~present;
            if (!connected.Contains(owner) && (missing != PipeDirection.None || exempt == PipeDirection.None))
                AddIssue(owner, exempt == PipeDirection.None ? MapValidationPipeIssue.Disconnected : MapValidationPipeIssue.MissingConnections,
                    missing);
            else if (connected.Contains(owner) && !HasComp<GasPipeManifoldComponent>(owner) && missing != PipeDirection.None)
                AddIssue(owner, MapValidationPipeIssue.MissingConnections, missing);

            var vent = HasComp<GasVentPumpComponent>(owner) || HasComp<GasPassiveVentComponent>(owner);
            var scrubber = HasComp<GasVentScrubberComponent>(owner);
            if (!vent && !scrubber)
                continue;

            var network = PipeNetworkMarker.None;
            foreach (var node in owned)
            {
                if (nodes.TryGetValue(node, out var index))
                    network |= markers.GetValueOrDefault(Root(index));
            }
            if (network == (PipeNetworkMarker.Waste | PipeNetworkMarker.Distribution))
                AddIssue(owner, MapValidationPipeIssue.MixedNetwork);
            else if (vent && network == PipeNetworkMarker.Waste)
                AddIssue(owner, MapValidationPipeIssue.VentOnWaste);
            else if (scrubber && network == PipeNetworkMarker.Distribution)
                AddIssue(owner, MapValidationPipeIssue.ScrubberOnDistribution);
        }
    }
}
