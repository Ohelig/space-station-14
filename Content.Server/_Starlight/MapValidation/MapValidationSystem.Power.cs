// oheligs-mapping-tricks: fork-owned pre-mapinit power path inference for map validation.
// Merge context: extension cable ranges come from ExtensionCableSystem; runtime power state is not initialized.
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.SMES;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    [Dependency] private ExtensionCableSystem _extensionCables = default!;

    /// <summary>
    /// Infers possible power paths from map entities rather than runtime power state.
    /// </summary>
    public void ValidatePower(MapId map, List<MapValidationIssue> issues)
    {
        var (nodes, groups) = BuildPowerGroups(map);
        var nodeQuery = GetEntityQuery<NodeContainerComponent>();

        IEnumerable<int> ConnectorGroups(EntityUid owner, NodeGroupID voltage, string? nodeId)
        {
            if (!nodeQuery.TryGetComponent(owner, out var container))
                yield break;

            foreach (var node in container.Nodes.Values)
            {
                if (node.NodeGroupID == voltage && (nodeId == null || node.Name == nodeId) &&
                    nodes.TryGetValue(node, out var index))
                    yield return index;
            }
        }

        var groupResults = new Dictionary<int, MapValidationPowerIssue?>();
        MapValidationPowerIssue? FindSource(int start)
        {
            if (groupResults.TryGetValue(start, out var cached))
                return cached;

            var failure = MapValidationPowerIssue.NoLowVoltageSource;
            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.TryDequeue(out var groupId))
            {
                if (!visited.Add(groupId))
                    continue;

                foreach (var node in groups[groupId])
                {
                    if (TryComp<PowerSupplierComponent>(node.Owner, out var supplier) &&
                        node.NodeGroupID == (NodeGroupID) supplier.Voltage &&
                        (supplier.NodeId == null || supplier.NodeId == node.Name))
                        return groupResults[start] = null;

                    if (TryComp<ApcComponent>(node.Owner, out var apc) &&
                        node.NodeGroupID == (NodeGroupID) apc.Voltage &&
                        (apc.NodeId == null || apc.NodeId == node.Name))
                    {
                        failure = MaxFailure(failure, MapValidationPowerIssue.NoMediumVoltageSource);
                        if (TryComp<BatteryChargerComponent>(node.Owner, out var charger))
                        {
                            foreach (var upstream in ConnectorGroups(node.Owner, (NodeGroupID) charger.Voltage, charger.NodeId))
                                queue.Enqueue(upstream);
                        }
                    }

                    if (!TryComp<BatteryDischargerComponent>(node.Owner, out var discharger) ||
                        node.NodeGroupID != (NodeGroupID) discharger.Voltage ||
                        (discharger.NodeId != null && discharger.NodeId != node.Name))
                        continue;

                    // Same-voltage storage, including SMES, is a source; voltage-reducing
                    // batteries such as substations require their upstream network.
                    if (HasComp<SmesComponent>(node.Owner) ||
                        !TryComp<BatteryChargerComponent>(node.Owner, out var input) ||
                        input.Voltage == discharger.Voltage)
                        return groupResults[start] = null;

                    failure = MaxFailure(failure, MapValidationPowerIssue.NoHighVoltageSource);
                    foreach (var upstream in ConnectorGroups(node.Owner, (NodeGroupID) input.Voltage, input.NodeId))
                        queue.Enqueue(upstream);
                }
            }

            return groupResults[start] = failure;
        }

        var receivers = AllEntityQuery<ApcPowerReceiverComponent, TransformComponent>();
        while (receivers.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (!receiver.NeedsPower || !xform.Anchored || xform.MapID != map ||
                xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            var failure = MapValidationPowerIssue.NoNearbyProvider;
            var powered = false;
            if (TryComp<ExtensionCableReceiverComponent>(uid, out var extension))
            {
                var range = _extensionCables.GetReceptionRange(extension);
                var nearby = _map.GetCellsInSquareArea(grid, gridComp, xform.Coordinates,
                    (int) Math.Ceiling((float) range / gridComp.TileSize));
                foreach (var candidate in nearby)
                {
                    if (candidate == uid || TerminatingOrDeleted(candidate) ||
                        !TryComp<ExtensionCableProviderComponent>(candidate, out var provider) ||
                        !_extensionCables.IsConnectable(provider) ||
                        !TryComp<ApcPowerProviderComponent>(candidate, out var powerProvider))
                        continue;

                    var candidateXform = Transform(candidate);
                    if (candidateXform.GridUid != grid ||
                        (candidateXform.LocalPosition - xform.LocalPosition).Length() >
                        Math.Min(range, _extensionCables.GetTransferRange(provider)))
                        continue;

                    failure = MaxFailure(failure, MapValidationPowerIssue.NoLowVoltageSource);
                    foreach (var group in ConnectorGroups(candidate, (NodeGroupID) powerProvider.Voltage, powerProvider.NodeId))
                    {
                        var result = FindSource(group);
                        if (result == null)
                        {
                            powered = true;
                            break;
                        }
                        failure = MaxFailure(failure, result.Value);
                    }

                    if (powered)
                        break;
                }
            }

            if (powered)
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            issues.Add(new MapValidationIssue(GetNetEntity(uid), MetaData(uid).EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.Power, powerIssue: failure));
        }
    }

    private (Dictionary<Node, int> Nodes, Dictionary<int, List<Node>> Groups) BuildPowerGroups(MapId map)
    {
        var nodes = new Dictionary<Node, int>();
        var parents = new List<int>();
        var containers = AllEntityQuery<NodeContainerComponent, TransformComponent>();
        while (containers.MoveNext(out _, out var container, out var xform))
        {
            if (xform.MapID != map || xform.GridUid == null)
                continue;

            foreach (var node in container.Nodes.Values)
            {
                if (node.NodeGroupID is not (NodeGroupID.Apc or NodeGroupID.MVPower or NodeGroupID.HVPower) ||
                    !node.Connectable(EntityManager, xform))
                    continue;

                nodes.Add(node, parents.Count);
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

        var nodeQuery = GetEntityQuery<NodeContainerComponent>();
        var xformQuery = GetEntityQuery<TransformComponent>();
        foreach (var (node, index) in nodes)
        {
            var xform = xformQuery.GetComponent(node.Owner);
            Entity<MapGridComponent>? grid = TryComp<MapGridComponent>(xform.GridUid, out var gridComp)
                ? (xform.GridUid.Value, gridComp) : null;
            foreach (var other in node.GetReachableNodes((node.Owner, xform), nodeQuery, xformQuery, grid, EntityManager))
            {
                if (other.NodeGroupID == node.NodeGroupID && nodes.TryGetValue(other, out var otherIndex))
                    parents[Root(index)] = Root(otherIndex);
            }
        }

        var groups = new Dictionary<int, List<Node>>();
        foreach (var (node, index) in nodes)
        {
            var root = Root(index);
            if (!groups.TryGetValue(root, out var group))
                groups[root] = group = [];
            group.Add(node);
        }
        foreach (var (root, group) in groups)
        foreach (var node in group)
            nodes[node] = root;
        return (nodes, groups);
    }

    private static MapValidationPowerIssue MaxFailure(MapValidationPowerIssue a, MapValidationPowerIssue b)
        => a > b ? a : b;
}
