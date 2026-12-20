// oheligs-mapping-tricks: fork-owned docking cable and passive gate validation.
// Merge context: keep the outward-port exception in MapValidationSystem.Pipes aligned with docking direction.
using Content.Server.Atmos.Piping.Binary.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Content.Server.Shuttles.Components;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Doors.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Power;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    /// <summary>
    /// Checks the physical docking connections without relying on initialized networks.
    /// </summary>
    public void ValidateDocking(MapId map, List<MapValidationIssue> issues)
    {
        var docks = AllEntityQuery<DockingComponent, AirlockComponent, TransformComponent, MetaDataComponent>();
        while (docks.MoveNext(out var uid, out _, out _, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) || TerminatingOrDeleted(uid) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var outward = xform.LocalRotation.GetCardinalDir().ToPipeDirection();
            var hv = false;
            var gateCount = 0;
            var quaternary = false;
            var quinary = false;
            var quaternaryValid = false;
            var quinaryValid = false;
            foreach (var entity in _map.GetAnchoredEntities(grid, gridComp, tile))
            {
                var entityXform = Transform(entity);
                if (TryComp<CableComponent>(entity, out var cable) && cable.CableType == CableType.HighVoltage &&
                    TryComp<NodeContainerComponent>(entity, out var cableNodes))
                {
                    foreach (var node in cableNodes.Nodes.Values)
                    {
                        if (node is CableNode && node.NodeGroupID == NodeGroupID.HVPower &&
                            node.Connectable(EntityManager, entityXform))
                            hv = true;
                    }
                }

                if (!TryComp<GasPassiveGateComponent>(entity, out var gate))
                    continue;

                gateCount++;
                if (!TryComp<AtmosPipeLayersComponent>(entity, out var layers) ||
                    layers.CurrentPipeLayer is not (AtmosPipeLayer.Quaternary or AtmosPipeLayer.Quinary))
                    continue;

                var isOutward = layers.CurrentPipeLayer == AtmosPipeLayer.Quaternary;
                quaternary |= isOutward;
                quinary |= !isOutward;
                if (!TryComp<NodeContainerComponent>(entity, out var container) ||
                    !container.Nodes.TryGetValue(gate.InletName, out var inletNode) ||
                    inletNode is not PipeNode inlet ||
                    !container.Nodes.TryGetValue(gate.OutletName, out var outletNode) ||
                    outletNode is not PipeNode outlet ||
                    inlet.NodeGroupID != NodeGroupID.Pipe || outlet.NodeGroupID != NodeGroupID.Pipe ||
                    inlet.CurrentPipeLayer != layers.CurrentPipeLayer || outlet.CurrentPipeLayer != layers.CurrentPipeLayer ||
                    !inlet.Connectable(EntityManager, entityXform) || !outlet.Connectable(EntityManager, entityXform))
                    continue;

                var expectedInlet = isOutward ? outward.GetOpposite() : outward;
                var expectedOutlet = expectedInlet.GetOpposite();
                if (inlet.CurrentPipeDirection != expectedInlet || outlet.CurrentPipeDirection != expectedOutlet)
                    continue;

                quaternaryValid |= isOutward;
                quinaryValid |= !isOutward;
            }

            void AddIssue(MapValidationDockingIssue reason) =>
                issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                    tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.Docking,
                    detail: reason.ToString(), dockingIssue: reason));

            if (!hv)
                AddIssue(MapValidationDockingIssue.MissingHighVoltage);
            if (!quaternaryValid)
                AddIssue(quaternary ? MapValidationDockingIssue.WrongQuaternaryGate : MapValidationDockingIssue.MissingQuaternaryGate);
            if (!quinaryValid)
                AddIssue(quinary ? MapValidationDockingIssue.WrongQuinaryGate : MapValidationDockingIssue.MissingQuinaryGate);
            if (gateCount > 2)
                AddIssue(MapValidationDockingIssue.ExtraGates);
        }
    }

    private PipeDirection DockOutwardDirections(TransformComponent xform)
    {
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return PipeDirection.None;

        var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
        var directions = PipeDirection.None;
        foreach (var entity in _map.GetAnchoredEntities(grid, gridComp, tile))
        {
            if (HasComp<DockingComponent>(entity))
                directions |= Transform(entity).LocalRotation.GetCardinalDir().ToPipeDirection();
        }
        return directions;
    }
}
