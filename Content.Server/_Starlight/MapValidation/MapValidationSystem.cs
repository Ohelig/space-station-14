// oheligs-mapping-tricks-start: fork-owned sandbox map validation.
// Merge context: orchestrates alarm and firelock checks plus the tiles, power, duplicate, name,
// pipes, docking, misplaced items, atmosphere, and disposal partials. Keep shared events, authorized teleports and
// tile fixes aligned with the client, sandbox permissions, zones, and upstream device prototypes.
using System.Numerics;
using Content.Server._Starlight.Zones;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.Construction.Commands;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Power.Components;
using Content.Server.Power.SMES;
using Content.Server.Sandbox;
using Content.Shared._Starlight.MapValidation;
using Content.Shared._Starlight.Zones;
using Content.Shared.Administration;
using Content.Shared.Atmos.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Fax.Components;
using Content.Shared.Holopad;
using Content.Shared.Maps;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.Tag;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem : EntitySystem
{
    [Dependency] private IAdminManager _admin = default!;
    [Dependency] private SandboxSystem _sandbox = default!;
    [Dependency] private ZoneSystem _zones = default!;
    [Dependency] private DeviceListSystem _deviceLists = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private TagSystem _tags = default!;

    private static readonly Vector2i[] Neighbours = [Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right];
    private static readonly ProtoId<TagPrototype> AirSensorTag = "AirSensor";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RequestMapValidationEvent>(OnRequest);
        SubscribeNetworkEvent<MapValidationTeleportEvent>(OnTeleport);
        SubscribeNetworkEvent<MapValidationTileFixEvent>(OnTileFix);
        InitializeDisposalValidation();
    }

    public override void Shutdown()
    {
        ShutdownDisposalValidation();
        base.Shutdown();
    }

    private bool Allowed(ICommonSession session) => _sandbox.IsSandboxEnabled || _admin.HasAdminFlag(session, AdminFlags.Spawn);

    private void OnRequest(RequestMapValidationEvent ev, EntitySessionEventArgs args)
    {
        if (!Allowed(args.SenderSession))
        {
            SendStatus(args.SenderSession, MapValidationStatus.Denied);
            return;
        }

        if (args.SenderSession.AttachedEntity is not { } player ||
            Transform(player).MapID == MapId.Nullspace)
        {
            SendStatus(args.SenderSession, MapValidationStatus.NoMap);
            return;
        }

        if (!_prototypes.TryIndex<ContentTileDefinition>(ev.DoorTile, out var doorTile) || doorTile.Abstract)
        {
            SendStatus(args.SenderSession, MapValidationStatus.InvalidTile);
            return;
        }

        var (issues, incomplete) = Validate(Transform(player).MapID, ev.IgnoreMaintenance, ev.IgnoreExternalAirlocks,
            ev.IgnoreBasicAirlocks, ev.IgnoreMaintenanceAirlocks, ev.IgnoreHighSecurityAirlocks);
        ValidateStructureTiles(Transform(player).MapID, doorTile, issues, ev.IgnoreDoorFirelocks);
        ValidatePower(Transform(player).MapID, issues);
        ValidateDuplicates(Transform(player).MapID, issues);
        ValidateMisplacedItems(Transform(player).MapID, issues);
        ValidateDeviceNames(Transform(player).MapID, ev.IgnoreSmesBanks, issues);
        ValidatePipes(Transform(player).MapID, issues);
        ValidateDocking(Transform(player).MapID, issues);
        RaiseNetworkEvent(new MapValidationResultEvent(MapValidationStatus.Success, incomplete, issues), args.SenderSession);
    }

    /// <summary>
    /// Checks alarm links and firelock coverage on all grids in a map.
    /// </summary>
    public (List<MapValidationIssue> Issues, bool IncompleteRooms) Validate(
        MapId map, bool ignoreMaintenance, bool ignoreExternalAirlocks = true, bool ignoreBasicAirlocks = false,
        bool ignoreMaintenanceAirlocks = false, bool ignoreHighSecurityAirlocks = false)
    {
        var links = new Dictionary<EntityUid, (int Air, int Fire, List<EntityUid>? Alarms)>();
        var unlinkedAlarms = new HashSet<EntityUid>();
        var autoModeLinks = new Dictionary<EntityUid, List<EntityUid>>();
        var specialAtmosPrototypes = new Dictionary<string, bool>();
        var alarms = AllEntityQuery<DeviceListComponent, TransformComponent>();
        while (alarms.MoveNext(out var uid, out var list, out var xform))
        {
            if (xform.MapID != map || !list.IsAllowList)
                continue;

            var air = TryComp<AirAlarmComponent>(uid, out var airAlarm);
            var fire = HasComp<FireAlarmComponent>(uid);
            if (!air && !fire)
                continue;

            var hasDevice = false;
            foreach (var device in _deviceLists.GetAllDevices(uid, list))
            {
                if (device == uid || TerminatingOrDeleted(device) || !HasComp<DeviceNetworkComponent>(device) ||
                    Transform(device).MapID != map)
                    continue;

                hasDevice = true;
                var count = links.GetValueOrDefault(device);
                count.Air += air ? 1 : 0;
                count.Fire += fire ? 1 : 0;
                count.Alarms ??= [];
                count.Alarms.Add(uid);
                links[device] = count;
                if (air && airAlarm!.AutoMode && HasSpecialAtmosSettings(device, specialAtmosPrototypes))
                {
                    if (!autoModeLinks.TryGetValue(device, out var linked))
                        autoModeLinks[device] = linked = [];
                    linked.Add(uid);
                }
            }

            if (!hasDevice)
                unlinkedAlarms.Add(uid);
        }

        var ready = new Dictionary<EntityUid, bool>();
        var incomplete = false;
        var issues = new List<MapValidationIssue>();
        MapValidationAlarmLink AlarmLink(EntityUid alarm)
        {
            var alarmXform = Transform(alarm);
            string? alarmGrid = null;
            Vector2i? alarmTile = null;
            if (alarmXform.GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var alarmGridComp))
            {
                alarmGrid = MetaData(gridUid).EntityName;
                alarmTile = _map.TileIndicesFor(gridUid, alarmGridComp, alarmXform.Coordinates);
            }
            return new MapValidationAlarmLink(GetNetEntity(alarm), MetaData(alarm).EntityName,
                alarmGrid, alarmTile, HasComp<AirAlarmComponent>(alarm), HasComp<FireAlarmComponent>(alarm));
        }

        var devices = AllEntityQuery<TransformComponent, MetaDataComponent>();
        while (devices.MoveNext(out var uid, out var xform, out var meta))
        {
            if (xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            var firelock = HasComp<FirelockComponent>(uid);
            var vent = HasComp<GasVentPumpComponent>(uid) || HasComp<GasVentScrubberComponent>(uid);
            var sensor = _tags.HasTag(uid, AirSensorTag);
            var unlinkedAlarm = unlinkedAlarms.Contains(uid);
            if (!firelock && !vent && !sensor && !unlinkedAlarm)
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var requiredFire = firelock ? 2 : 0;
            var count = links.GetValueOrDefault(uid);
            if ((firelock || vent || sensor) && count.Alarms is { } linked &&
                (count.Air > (firelock ? 2 : 1) || (firelock && count.Fire > 2)))
            {
                var alarmLinks = new List<MapValidationAlarmLink>(linked.Count);
                foreach (var alarm in linked)
                    alarmLinks.Add(AlarmLink(alarm));

                issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                    tile.X, tile.Y, count.Air, count.Fire, requiredFire, firelock, MapValidationIssueKind.ExcessAlarmLinks,
                    linkedAlarms: alarmLinks));
            }

            if (autoModeLinks.TryGetValue(uid, out var autoAlarms))
            {
                var alarmLinks = new List<MapValidationAlarmLink>(autoAlarms.Count);
                foreach (var alarm in autoAlarms)
                    alarmLinks.Add(AlarmLink(alarm));
                issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                    tile.X, tile.Y, 0, 0, 0, false, linkedAlarms: alarmLinks,
                    detail: "auto-mode", alarmIssue: MapValidationAlarmIssue.AutoModeSpecialDevice));
            }

            var requiresAirAlarm = firelock || vent || (sensor && !HasComp<GasPipeSensorComponent>(uid));
            if (!requiresAirAlarm && !unlinkedAlarm)
                continue;

            if (ignoreMaintenance)
            {
                if (RoomsReady(grid, ready, ref incomplete))
                {
                    var (maintenance, other) = AdjacentZones(grid, tile, firelock);
                    if (maintenance && !other)
                        continue;
                    if (firelock && maintenance && other)
                        requiredFire = 1;
                }
            }

            if (unlinkedAlarm)
            {
                issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                    tile.X, tile.Y, 0, 0, 0, false, unlinkedAlarm: true));
            }

            if (!requiresAirAlarm)
                continue;

            if (count.Air >= 1 && count.Fire >= requiredFire)
                continue;

            issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName, tile.X, tile.Y,
                count.Air, count.Fire, requiredFire, firelock));
        }

        ValidateAirlocks(map, issues, ignoreExternalAirlocks, ignoreBasicAirlocks, ignoreMaintenanceAirlocks,
            ignoreHighSecurityAirlocks, ready, ref incomplete);
        return (issues, incomplete);
    }

    private bool RoomsReady(EntityUid grid, Dictionary<EntityUid, bool> ready, ref bool incomplete)
    {
        if (!ready.TryGetValue(grid, out var roomsReady))
        {
            EnsureComp<ZoneGridComponent>(grid);
            ready[grid] = roomsReady = _zones.RoomsReady(grid);
        }

        incomplete |= !roomsReady;
        return roomsReady;
    }

    private void ValidateAirlocks(
        MapId map, List<MapValidationIssue> issues, bool ignoreExternalAirlocks, bool ignoreBasicAirlocks,
        bool ignoreMaintenanceAirlocks, bool ignoreHighSecurityAirlocks, Dictionary<EntityUid, bool> ready,
        ref bool incomplete)
    {
        var edgePrototypes = new Dictionary<string, bool>();
        var windoorPrototypes = new Dictionary<string, bool>();
        var externalPrototypes = new Dictionary<string, bool>();
        var shuttlePrototypes = new Dictionary<string, bool>();
        var highSecurityPrototypes = new Dictionary<string, bool>();
        var firelocks = new Dictionary<(EntityUid Grid, Vector2i Tile), (bool Glass, bool Solid)>();
        var locks = AllEntityQuery<FirelockComponent, DoorComponent, TransformComponent, MetaDataComponent>();
        while (locks.MoveNext(out _, out _, out var door, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                Inherits(meta.EntityPrototype, "FirelockEdge", edgePrototypes))
                continue;

            var key = (grid, _map.TileIndicesFor(grid, gridComp, xform.Coordinates));
            var existing = firelocks.GetValueOrDefault(key);
            firelocks[key] = (existing.Glass || !door.Occludes, existing.Solid || door.Occludes);
        }

        var airlocks = AllEntityQuery<AirlockComponent, DoorComponent, TransformComponent, MetaDataComponent>();
        while (airlocks.MoveNext(out var uid, out _, out var door, out var xform, out var meta))
        {
            if (!xform.Anchored || xform.MapID != map || xform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                Inherits(meta.EntityPrototype, "BaseWindoor", windoorPrototypes))
                continue;

            if ((ignoreBasicAirlocks && meta.EntityPrototype?.ID is "Airlock" or "AirlockGlass") ||
                (ignoreHighSecurityAirlocks && Inherits(meta.EntityPrototype, "HighSecDoor", highSecurityPrototypes)))
                continue;

            var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var available = firelocks.GetValueOrDefault((grid, tile));
            var glass = !door.Occludes;
            // External and docking airlocks do not require a firelock, but any present must still match.
            var optional = ignoreExternalAirlocks &&
                (Inherits(meta.EntityPrototype, "AirlockExternal", externalPrototypes) ||
                 Inherits(meta.EntityPrototype, "AirlockShuttle", shuttlePrototypes));
            if (!optional && ignoreMaintenanceAirlocks && RoomsReady(grid, ready, ref incomplete))
                optional = BetweenMaintenance(grid, tile);
            var missing = !optional && (glass ? !available.Glass : !available.Solid);
            var wrong = glass ? available.Solid : available.Glass;
            if (!missing && !wrong)
                continue;

            issues.Add(new MapValidationIssue(GetNetEntity(uid), meta.EntityName, MetaData(grid).EntityName,
                tile.X, tile.Y, 0, 0, 0, false, MapValidationIssueKind.AirlockFirelock, glass, missing, wrong));
        }
    }

    private bool BetweenMaintenance(EntityUid grid, Vector2i tile)
    {
        bool? Maintenance(Vector2i offset)
        {
            var adjacent = tile + offset;
            return _zones.GetRegion(grid, adjacent) == SharedZoneSystem.NoRegion
                ? null
                : _zones.IsInZone(grid, adjacent, "Maintenance");
        }

        var north = Maintenance(Vector2i.Up);
        var south = Maintenance(Vector2i.Down);
        var east = Maintenance(Vector2i.Right);
        var west = Maintenance(Vector2i.Left);
        return north != false && south != false && east != false && west != false &&
            (north == true && south == true || east == true && west == true);
    }

    private bool Inherits(EntityPrototype? prototype, string parent, Dictionary<string, bool> cache)
    {
        if (prototype == null)
            return false;
        if (cache.TryGetValue(prototype.ID, out var result))
            return result;

        foreach (var (id, _) in _prototypes.EnumerateAllParents<EntityPrototype>(prototype.ID, true))
        {
            if (id == parent)
                return cache[prototype.ID] = true;
        }

        return cache[prototype.ID] = false;
    }

    private (bool Maintenance, bool Other) AdjacentZones(EntityUid grid, Vector2i tile, bool firelock)
    {
        var maintenance = false;
        var other = false;

        void Check(Vector2i position)
        {
            if (_zones.GetRegion(grid, position) == SharedZoneSystem.NoRegion)
                return;
            if (_zones.IsInZone(grid, position, "Maintenance"))
                maintenance = true;
            else
                other = true;
        }

        Check(tile);
        if (firelock)
        {
            foreach (var offset in Neighbours)
                Check(tile + offset);
        }

        return (maintenance, other);
    }

    private void OnTeleport(MapValidationTeleportEvent ev, EntitySessionEventArgs args)
    {
        if (!Allowed(args.SenderSession))
        {
            SendStatus(args.SenderSession, MapValidationStatus.Denied);
            return;
        }

        if (args.SenderSession.AttachedEntity is not { } player ||
            !TryGetEntity(ev.Entity, out var target) ||
            TerminatingOrDeleted(target.Value) ||
            (!Transform(target.Value).Anchored &&
             !HasComp<DoorComponent>(target) && !_tags.HasTag(target.Value, TileWallsCommand.WallTag) &&
             !_tags.HasTag(target.Value, WindowTag) && !HasComp<GasVentPumpComponent>(target) &&
             !HasComp<GasVentScrubberComponent>(target) && !_tags.HasTag(target.Value, AirSensorTag) &&
             !HasComp<GasPipeSensorComponent>(target) &&
             !HasComp<SurveillanceCameraComponent>(target) && !HasComp<FaxMachineComponent>(target) &&
             !HasComp<HolopadComponent>(target) && !IsMisplacedItem(target.Value) &&
             !HasComp<ApcComponent>(target) && !HasComp<SmesComponent>(target) &&
             !Inherits(MetaData(target.Value).EntityPrototype, "CoreSubstation", new Dictionary<string, bool>()) &&
             !HasComp<AirAlarmComponent>(target) && !HasComp<FireAlarmComponent>(target)) ||
            Transform(player).MapID == MapId.Nullspace ||
            Transform(player).MapID != Transform(target.Value).MapID ||
            (Transform(target.Value).GridUid == null &&
             !HasComp<AirAlarmComponent>(target) && !HasComp<FireAlarmComponent>(target)))
        {
            SendStatus(args.SenderSession, MapValidationStatus.TeleportFailed);
            return;
        }

        Teleport(player, Transform(target.Value).Coordinates);
    }

    private void Teleport(EntityUid player, EntityCoordinates coordinates)
    {
        _transform.SetCoordinates(player, coordinates);
        _transform.AttachToGridOrMap(player);
        if (TryComp<PhysicsComponent>(player, out var physics))
            _physics.SetLinearVelocity(player, Vector2.Zero, body: physics);
    }

    private void SendStatus(ICommonSession session, MapValidationStatus status)
        => RaiseNetworkEvent(new MapValidationResultEvent(status, false, []), session);
}
// oheligs-mapping-tricks-end
