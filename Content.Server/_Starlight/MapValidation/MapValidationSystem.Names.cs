// oheligs-mapping-tricks: fork-owned validation of UI-visible device names before map initialization.
// Merge context: camera, fax, holopad label, and power-monitor helpers expose the names used by their UIs.
using System.Linq;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.SMES;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos.Components;
using Content.Shared.Fax.Components;
using Content.Shared.Holopad;
using Content.Shared.Labels.Components;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.NodeContainer;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    [Dependency] private SharedSurveillanceCameraSystem _cameras = default!;
    [Dependency] private LabelSystem _labels = default!;
    [Dependency] private PowerMonitoringConsoleSystem _powerMonitoring = default!;

    private enum NamedDeviceKind : byte
    {
        Camera,
        AirAlarm,
        FireAlarm,
        Apc,
        Fax,
        Substation,
        Smes,
        GasPipeSensor,
        Holopad,
    }

    /// <summary>
    /// Checks the names used in device UIs, including names configured in prototypes.
    /// </summary>
    public void ValidateDeviceNames(MapId map, bool ignoreSmesBanks, List<MapValidationIssue> issues)
    {
        var banks = ignoreSmesBanks ? FindSmesBankMembers(map) : [];
        var substations = new Dictionary<string, bool>();
        var devices = new List<(EntityUid Uid, EntityUid Grid, Vector2i Tile, NamedDeviceKind Kind, string Name, bool Default)>();
        var counts = new Dictionary<(EntityUid Grid, NamedDeviceKind Kind, string Name), int>();
        var query = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var xform, out var meta))
        {
            if (xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform) || banks.Contains(uid))
                continue;

            var name = meta.EntityName;
            var defaultName = meta.EntityPrototype?.Name;
            NamedDeviceKind kind;
            if (TryComp<SurveillanceCameraComponent>(uid, out var camera))
            {
                kind = NamedDeviceKind.Camera;
                var (cameraName, usesEntityName) = _cameras.GetDisplayName(uid, camera);
                name = cameraName;
                if (!usesEntityName)
                    defaultName = SurveillanceCameraComponent.DefaultCameraId;
            }
            else if (HasComp<AirAlarmComponent>(uid))
                kind = NamedDeviceKind.AirAlarm;
            else if (HasComp<FireAlarmComponent>(uid))
                kind = NamedDeviceKind.FireAlarm;
            else if (HasComp<ApcComponent>(uid))
                kind = NamedDeviceKind.Apc;
            else if (TryComp<FaxMachineComponent>(uid, out var fax))
            {
                kind = NamedDeviceKind.Fax;
                name = fax.FaxName;
                defaultName = FaxMachineComponent.DefaultFaxName;
            }
            else if (HasComp<SmesComponent>(uid))
                kind = NamedDeviceKind.Smes;
            else if (Inherits(meta.EntityPrototype, "CoreSubstation", substations))
                kind = NamedDeviceKind.Substation;
            else if (HasComp<GasPipeSensorComponent>(uid))
            {
                kind = NamedDeviceKind.GasPipeSensor;
                if (TryComp<LabelComponent>(uid, out var label) && _labels.GetMapLabel(label) is { } labelName)
                    name = labelName;
            }
            else if (HasComp<HolopadComponent>(uid))
            {
                kind = NamedDeviceKind.Holopad;
                if (TryComp<LabelComponent>(uid, out var label) &&
                    _labels.GetMapLabel(label) is { Length: > 0 } labelName)
                    name = labelName;
            }
            else
                continue;

            name = name?.Trim() ?? string.Empty;
            var isDefault = !string.IsNullOrEmpty(name) &&
                string.Equals(name, defaultName?.Trim(), StringComparison.OrdinalIgnoreCase);
            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            devices.Add((uid, grid, tile, kind, name, isDefault));
            if (name.Length > 0)
            {
                var key = (grid, kind, name.ToUpperInvariant());
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        foreach (var (uid, grid, tile, kind, name, isDefault) in devices)
        {
            var missing = name.Length == 0;
            var duplicate = !missing && counts[(grid, kind, name.ToUpperInvariant())] > 1;
            if (!missing && !isDefault && !duplicate)
                continue;

            var reason = missing ? MapValidationNameIssue.Missing
                : isDefault && duplicate ? MapValidationNameIssue.DefaultAndDuplicate
                : isDefault ? MapValidationNameIssue.Default
                : MapValidationNameIssue.Duplicate;
            issues.Add(new MapValidationIssue(GetNetEntity(uid), MetaData(uid).EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.DeviceName, detail: name, nameIssue: reason));
        }
    }

    private HashSet<EntityUid> FindSmesBankMembers(MapId map)
    {
        var (nodes, groups) = BuildPowerGroups(map);
        var collections = new Dictionary<(EntityUid Grid, string Collection, string Nodes), List<EntityUid>>();
        var devices = AllEntityQuery<PowerMonitoringDeviceComponent, TransformComponent, NodeContainerComponent>();
        while (devices.MoveNext(out var uid, out var device, out var xform, out var container))
        {
            if (xform.MapID != map || xform.GridUid is not { } grid)
                continue;
            var (collection, source) = _powerMonitoring.GetCollectionInfo(device);
            if (collection.Length == 0 || !container.Nodes.TryGetValue(source, out var sourceNode) ||
                !nodes.TryGetValue(sourceNode, out var sourceGroup) || groups[sourceGroup].Count < 2)
                continue;

            var signatures = new List<string>();
            foreach (var (name, node) in container.Nodes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!nodes.TryGetValue(node, out var group))
                {
                    signatures.Clear();
                    break;
                }
                signatures.Add($"{name}:{group}");
            }
            if (signatures.Count == 0)
                continue;

            var key = (grid, collection, string.Join("|", signatures));
            if (!collections.TryGetValue(key, out var members))
                collections[key] = members = [];
            members.Add(uid);
        }

        var result = new HashSet<EntityUid>();
        foreach (var members in collections.Values)
        {
            if (members.Count < 2)
                continue;
            foreach (var member in members)
            {
                if (HasComp<SmesComponent>(member))
                    result.Add(member);
            }
        }
        return result;
    }
}
