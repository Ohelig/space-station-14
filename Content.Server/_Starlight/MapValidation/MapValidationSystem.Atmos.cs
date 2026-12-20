// oheligs-mapping-tricks: fork-owned atmosphere device validation for freezer markers and auto-mode links.
// Merge context: invoked by the pipe and alarm validators in the other MapValidationSystem partials.
using Content.Server.Atmos.Components;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Wall;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    private const int FreezerAtmosMode = 6;
    private static readonly EntProtoId StandardAirSensor = "AirSensor";
    private static readonly EntProtoId StandardVent = "GasVentPump";
    private static readonly EntProtoId StandardScrubber = "GasVentScrubber";

    private void ValidateFreezerDevices(MapId map, List<MapValidationIssue> issues)
    {
        var freezerTiles = new HashSet<(EntityUid Grid, Vector2i Tile)>();
        var markers = AllEntityQuery<AtmosFixMarkerComponent, TransformComponent>();
        while (markers.MoveNext(out var uid, out var marker, out var xform))
        {
            if (marker.Mode != FreezerAtmosMode || !xform.Anchored || xform.MapID != map ||
                xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp) ||
                TerminatingOrDeleted(uid))
                continue;
            freezerTiles.Add((grid, _map.TileIndicesFor(grid, gridComp, xform.Coordinates)));
        }

        if (freezerTiles.Count == 0)
            return;

        var freezerDevices = new Dictionary<string, bool>();
        var freezerAlarms = new Dictionary<string, bool>();
        var devices = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (devices.MoveNext(out var uid, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) || TerminatingOrDeleted(uid) ||
                _containers.IsEntityOrParentInContainer(uid, meta, xform))
                continue;

            var alarm = HasComp<AirAlarmComponent>(uid);
            var ambientSensor = _tags.HasTag(uid, AirSensorTag) && !HasComp<GasPipeSensorComponent>(uid);
            if (!alarm && !ambientSensor && !HasComp<GasVentPumpComponent>(uid) &&
                !HasComp<GasVentScrubberComponent>(uid))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var checkedTile = tile;
            if (alarm)
            {
                var direction = _transform.GetWorldRotation(xform) - _transform.GetWorldRotation(grid);
                if (TryComp<WallMountComponent>(uid, out var mount))
                    direction += mount.Direction;
                checkedTile += direction.GetCardinalDir().ToIntVec();
            }

            if (!freezerTiles.Contains((grid, checkedTile)) ||
                (alarm
                    ? Inherits(meta.EntityPrototype, "AirAlarmFreezer", freezerAlarms)
                    : Inherits(meta.EntityPrototype, "AirSensorFreezerBase", freezerDevices)))
                continue;

            issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.Pipes,
                detail: MapValidationPipeIssue.WrongFreezerVariant.ToString(),
                pipeIssue: MapValidationPipeIssue.WrongFreezerVariant));
        }
    }

    private bool HasSpecialAtmosSettings(EntityUid uid, Dictionary<string, bool> cache)
    {
        if (HasComp<GasPipeSensorComponent>(uid) ||
            (!HasComp<GasVentPumpComponent>(uid) && !HasComp<GasVentScrubberComponent>(uid) &&
             !_tags.HasTag(uid, AirSensorTag)) ||
            MetaData(uid).EntityPrototype is not { } prototype)
            return false;
        if (cache.TryGetValue(prototype.ID, out var cached))
            return cached;

        var standard = _prototypes.Index(StandardAirSensor);
        if (!standard.Components.TryGetComponent("AtmosMonitor", out var baselineComponent) ||
            baselineComponent is not AtmosMonitorComponent baseline)
            throw new InvalidOperationException("The standard air sensor must define atmospheric thresholds.");

        var special = false;
        if (prototype.Components.TryGetComponent("AtmosMonitor", out var monitorComponent) &&
            monitorComponent is AtmosMonitorComponent monitor)
        {
            special = monitor.TemperatureThresholdId != baseline.TemperatureThresholdId ||
                monitor.PressureThresholdId != baseline.PressureThresholdId ||
                monitor.TemperatureThreshold != null || monitor.PressureThreshold != null ||
                monitor.GasThresholds is { Count: > 0 } ||
                !SameGasThresholds(monitor.GasThresholdPrototypes, baseline.GasThresholdPrototypes);
        }

        if (!special && prototype.Components.TryGetComponent("GasVentPump", out var ventComponent) &&
            ventComponent is GasVentPumpComponent vent)
        {
            var normal = _prototypes.Index(StandardVent);
            if (!normal.Components.TryGetComponent("GasVentPump", out var normalComponent) ||
                normalComponent is not GasVentPumpComponent normalVent)
                throw new InvalidOperationException("The standard vent must define its settings.");
            var actual = vent.ToAirAlarmData();
            var expected = normalVent.ToAirAlarmData();
            special = actual.Enabled != expected.Enabled || actual.PumpDirection != expected.PumpDirection ||
                actual.PressureChecks != expected.PressureChecks || actual.ExternalPressureBound != expected.ExternalPressureBound ||
                actual.InternalPressureBound != expected.InternalPressureBound ||
                actual.PressureLockoutOverride != expected.PressureLockoutOverride;
        }

        if (!special && prototype.Components.TryGetComponent("GasVentScrubber", out var scrubberComponent) &&
            scrubberComponent is GasVentScrubberComponent scrubber)
        {
            var normal = _prototypes.Index(StandardScrubber);
            if (!normal.Components.TryGetComponent("GasVentScrubber", out var normalComponent) ||
                normalComponent is not GasVentScrubberComponent normalScrubber)
                throw new InvalidOperationException("The standard scrubber must define its settings.");
            var actualFilters = scrubber.FilterGases;
            var expectedFilters = normalScrubber.FilterGases;
            special = scrubber.Enabled != normalScrubber.Enabled ||
                scrubber.PumpDirection != normalScrubber.PumpDirection ||
                scrubber.TransferRate != normalScrubber.TransferRate || scrubber.WideNet != normalScrubber.WideNet ||
                !actualFilters.SetEquals(expectedFilters);
        }

        return cache[prototype.ID] = special;
    }

    private static bool SameGasThresholds(
        Dictionary<Gas, ProtoId<AtmosAlarmThresholdPrototype>>? first,
        Dictionary<Gas, ProtoId<AtmosAlarmThresholdPrototype>>? second)
    {
        if (first == null || second == null)
            return first == second;
        if (first.Count != second.Count)
            return false;
        foreach (var (gas, threshold) in first)
        {
            if (!second.TryGetValue(gas, out var expected) || threshold != expected)
                return false;
        }
        return true;
    }
}
