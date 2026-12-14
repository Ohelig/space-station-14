//ReSharper disable CheckNamespace

using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.Monitor.Components;
using Content.Shared._Starlight.CCVar;
using Content.Shared.Administration;
// oheligs-mapping-tricks: begin pre-mapinit air alarm editor imports
using Content.Shared.Atmos;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared.Database;
// oheligs-mapping-tricks: end pre-mapinit air alarm editor imports
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Maps;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Events; // oheligs-mapping-tricks: pre-mapinit air alarm editor
using Robust.Shared.Player;
using Robust.Shared.Prototypes; // oheligs-mapping-tricks: pre-mapinit air alarm editor
using Robust.Shared.Utility;

namespace Content.Server.Atmos.Monitor.Systems;

public sealed partial class AirAlarmSystem
{
    /// <summary>
    /// When encountering a entity on a tile: add it to the links for a air alarm.
    /// Firelocks are AtmosAlarmable, air vents / scrubbers / air sensors are AtmosMonitor.
    /// </summary>
    private readonly EntityWhitelist _airAlarmLinkableWhitelist = new()
    {
        Components = [
            "AtmosMonitor",
            "AtmosAlarmable",
        ]
    };

    /// <summary>
    /// When encountering a entity on a tile: add it to the links for a fire alarm.
    /// Firelocks are AtmosAlarmable. Linking senors to a fire alarm does nothing.
    /// </summary>
    private readonly EntityWhitelist _fireAlarmLinkableWhitelist = new()
    {
        Components = [
            "AtmosAlarmable"
        ]
    };

    /// <summary>
    /// When a tile has a entity tagged with this on it: do not queue adjacent tiles.
    /// </summary>
    private readonly EntityWhitelist _stoppingWhitelist = new()
    {
        Components = [
            "Firelock",
            "Airtight",
        ]
    };

    /// <summary>
    /// These entities will not be linked to air / fire alarms, even if they are in the _linkableWhitelist
    /// </summary>
    private readonly EntityWhitelist _doNotLinkBlacklist = new()
    {
        Components = [
            "AirAlarm",
            "FireAlarm",
            "GasPipeSensor",
        ]
    };

    private readonly Dictionary<int, Vector2i> _offset = new()
    {
        [0] = Vector2i.Down,  // South
        [1] = Vector2i.Right, // East
        [2] = Vector2i.Up,    // North
        [3] = Vector2i.Left,  // West
    };

    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private TransformSystem _xform = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    // oheligs-mapping-tricks: begin pre-mapinit air alarm editor dependencies
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private AtmosMonitorSystem _monitor = default!;
    // oheligs-mapping-tricks: end pre-mapinit air alarm editor dependencies

    // for debugging
    // private EntProtoId _lizardPlush = "PlushieLizard";

    /// <summary>
    /// Max number of tiles we'll walk away from the air alarm in search of stuff to link.
    /// </summary>
    private int _maxDepth = 32;

    // oheligs-mapping-tricks: begin pre-mapinit air alarm editor; retains the existing auto-link initialization and verb
    private void SLInitialize()
    {
        _configuration.OnValueChanged(StarlightCCVars.MaxAutoAtmosLinkDistance, x => _maxDepth = x);
        SubscribeLocalEvent<BeforeSerializationEvent>(OnMappingSave);
    }

    private void OnMappingSave(BeforeSerializationEvent ev)
    {
        var alarms = AllEntityQuery<AirAlarmComponent, TransformComponent>();
        while (alarms.MoveNext(out var uid, out _, out var transform))
        {
            if (LifeStage(uid) < EntityLifeStage.MapInitialized && ev.MapIds.Contains(transform.MapID))
                ForceCloseAllInterfaces(uid);
        }
    }

    [SubscribeLocalEvent]
    private void OnGetAirAlarmVerbs(Entity<AirAlarmComponent> ent, ref GetVerbsEvent<Verb> ev)
    {
        AddAutoLinkVerb(
            ent.Owner,
            _airAlarmLinkableWhitelist,
            "admin-trick-autolink-air-alarms",
            new SpriteSpecifier.Rsi(new("/Textures/Structures/Wallmounts/air_monitors.rsi"), "alarmp"),
            ref ev);

        if (LifeStage(ent) >= EntityLifeStage.MapInitialized || !CanEditMapping(ev.User))
            return;

        var user = ev.User;
        ev.Verbs.Add(new Verb
        {
            Text = Loc.GetString("air-alarm-ui-mapping-verb"),
            Category = VerbCategory.Tricks,
            Act = () => OpenMappingInterface(ent, ent.Comp, user),
        });
    }

    private bool CanEditMapping(EntityUid user)
        => _adminManager.HasAdminFlag(user, AdminFlags.Mapping);

    private void OpenMappingInterface(EntityUid uid, AirAlarmComponent alarm, EntityUid user)
    {
        if (LifeStage(uid) >= EntityLifeStage.MapInitialized || !CanEditMapping(user))
            return;

        UpdateUI(uid, alarm);
        _ui.OpenUi(uid, SharedAirAlarmInterfaceKey.Key, user);
    }

    private Dictionary<string, EntityUid> GetMappingSensors(EntityUid uid)
    {
        var sensors = _deviceList.GetDeviceList(uid);
        foreach (var (address, device) in sensors.ToArray())
        {
            if (LifeStage(device) >= EntityLifeStage.MapInitialized || !HasComp<AtmosMonitorComponent>(device))
                sensors.Remove(address);
        }

        return sensors;
    }

    private AtmosSensorData GetMappingSensorData(AtmosMonitorComponent monitor)
    {
        AtmosAlarmThreshold GetThreshold(AtmosAlarmThreshold? threshold, ProtoId<AtmosAlarmThresholdPrototype>? id)
            => threshold != null ? new(threshold) : id != null ? new(_prototypes.Index(id.Value)) : new();

        var gases = new Dictionary<Gas, float>();
        var thresholds = new Dictionary<Gas, AtmosAlarmThreshold>();
        foreach (var gas in Enum.GetValues<Gas>())
        {
            gases.Add(gas, 0);
            AtmosAlarmThreshold? saved = null;
            ProtoId<AtmosAlarmThresholdPrototype>? prototype = null;
            if (monitor.GasThresholds != null && monitor.GasThresholds.TryGetValue(gas, out var savedThreshold))
                saved = savedThreshold;
            if (monitor.GasThresholdPrototypes != null && monitor.GasThresholdPrototypes.TryGetValue(gas, out var prototypeId))
                prototype = prototypeId;
            thresholds.Add(gas, GetThreshold(saved, prototype));
        }

        return new AtmosSensorData(
            0, 0, 1, AtmosAlarmType.Normal, gases,
            GetThreshold(monitor.PressureThreshold, monitor.PressureThresholdId),
            GetThreshold(monitor.TemperatureThreshold, monitor.TemperatureThresholdId),
            thresholds);
    }

    private void UpdateMappingUI(EntityUid uid, AirAlarmComponent alarm)
    {
        var sensors = GetMappingSensors(uid);
        var data = new List<(string, IAtmosDeviceData)>();
        foreach (var (address, sensor) in sensors)
            data.Add((address, GetMappingSensorData(Comp<AtmosMonitorComponent>(sensor))));

        _ui.SetUiState(uid, SharedAirAlarmInterfaceKey.Key,
            new AirAlarmUIState($"UID: {uid}", sensors.Count, 0, 0, data, alarm.CurrentMode,
                AtmosAlarmType.Normal, alarm.AutoMode, alarm.PanicWireCut, mapping: true));
    }

    private void SetMappingThreshold(EntityUid uid, AirAlarmComponent alarm, AirAlarmUpdateAlarmThresholdMessage args)
    {
        if (!GetMappingSensors(uid).TryGetValue(args.Address, out var sensor)
            || !Enum.IsDefined(args.Type)
            || (args.Type == AtmosMonitorThresholdType.Gas && (args.Gas == null || !Enum.IsDefined(args.Gas.Value))))
        {
            Log.Warning($"Invalid mapped air alarm threshold update from {ToPrettyString(args.Actor)} for {ToPrettyString(uid)}.");
            UpdateUI(uid, alarm);
            return;
        }

        var monitor = Comp<AtmosMonitorComponent>(sensor);
        if (args.Type == AtmosMonitorThresholdType.Gas)
            monitor.GasThresholds ??= new();

        _monitor.SetThreshold(sensor, args.Type, new AtmosAlarmThreshold(args.Threshold), args.Gas, monitor);
        _adminLogger.Add(LogType.AtmosDeviceSetting, LogImpact.Medium,
            $"{ToPrettyString(args.Actor)} changed mapped sensor {ToPrettyString(sensor)} {args.Type} {args.Gas} threshold");
        UpdateUI(uid, alarm);
    }

    private void CopyMappingThresholds(EntityUid uid, AirAlarmComponent alarm, AtmosSensorData data, EntityUid actor)
    {
        if (data.GasThresholds.Keys.Any(gas => !Enum.IsDefined(gas)))
        {
            Log.Warning($"Invalid mapped air alarm threshold copy from {ToPrettyString(actor)} for {ToPrettyString(uid)}.");
            UpdateUI(uid, alarm);
            return;
        }

        static bool Equal(AtmosAlarmThreshold a, AtmosAlarmThreshold b)
            => a.Ignore == b.Ignore
               && a.LowerBound == b.LowerBound
               && a.UpperBound == b.UpperBound
               && a.LowerWarningPercentage == b.LowerWarningPercentage
               && a.UpperWarningPercentage == b.UpperWarningPercentage;

        foreach (var sensor in GetMappingSensors(uid).Values)
        {
            var monitor = Comp<AtmosMonitorComponent>(sensor);
            var current = GetMappingSensorData(monitor);
            if (!Equal(current.PressureThreshold, data.PressureThreshold))
                _monitor.SetThreshold(sensor, AtmosMonitorThresholdType.Pressure, new(data.PressureThreshold), monitor: monitor);
            if (!Equal(current.TemperatureThreshold, data.TemperatureThreshold))
                _monitor.SetThreshold(sensor, AtmosMonitorThresholdType.Temperature, new(data.TemperatureThreshold), monitor: monitor);
            foreach (var (gas, threshold) in data.GasThresholds)
            {
                if (Equal(current.GasThresholds[gas], threshold))
                    continue;

                monitor.GasThresholds ??= new();
                _monitor.SetThreshold(sensor, AtmosMonitorThresholdType.Gas, new(threshold), gas, monitor);
            }
        }

        _adminLogger.Add(LogType.AtmosDeviceSetting, LogImpact.Medium,
            $"{ToPrettyString(actor)} copied mapped sensor thresholds using {ToPrettyString(uid)}");
        UpdateUI(uid, alarm);
    }
    // oheligs-mapping-tricks: end pre-mapinit air alarm editor

    [SubscribeLocalEvent]
    private void OnGetFireAlarmVerbs(Entity<FireAlarmComponent> ent, ref GetVerbsEvent<Verb> ev)
        => AddAutoLinkVerb(
            ent.Owner,
            _fireAlarmLinkableWhitelist,
            "admin-trick-autolink-fire-alarms",
            new SpriteSpecifier.Rsi(new("/Textures/Structures/Wallmounts/air_monitors.rsi"), "fire0"),
            ref ev);

    private void AddAutoLinkVerb(EntityUid ent, EntityWhitelist linkableWhitelist, string text, SpriteSpecifier icon, ref GetVerbsEvent<Verb> ev)
    {
        if (!TryComp(ev.User, out ActorComponent? actor))
            return;

        var player = actor.PlayerSession;

        if (!_adminManager.HasAdminFlag(player, AdminFlags.Mapping))
            return;

        ev.Verbs.Add(new Verb()
        {
            Text = Loc.GetString(text),
            Icon = icon,
            Category = VerbCategory.Tricks,
            Act = () =>
            {
                if (!TryComp<DeviceListComponent>(ent, out var devList))
                    return;

                var xform = Transform(ent);
                var offset = _offset[(int)(
                    xform.LocalRotation.FlipPositive().Degrees / 90 //make it into a mutiple of 90
                    % 4 //and then normalize to NSEW
                )];

                if (!_xform.TryGetMapOrGridCoordinates(ent, out var coords, xform))
                    return; //no coords?

                var seen = new HashSet<EntityCoordinates>();
                var start = coords.Value.Offset(offset);
                var work = new HashSet<(EntityCoordinates, int)>
                {
                    (start,1)
                };

                // debug
                //Log.Info($"starting at {start}");

                while (work.Count > 0)
                {
                    var part = work.First();
                    var test = part.Item1;
                    work.Remove(part);
                    seen.Add(test);

                    // debug visualizer (all important plushie)
                    // SpawnAtPosition(_lizardPlush, test);

                    var tref = _turf.GetTileRef(test);

                    if (tref == null)
                        continue; //in space. so we dont continue propogation

                    var entities = _turf.GetEntitiesInTile(test, LookupFlags.StaticSundries)
                        .Where(x => //Filter for entities on the tile we are checking (stupid walls are just slightly too fat)
                        {
                            var tile = _xform.GetGridTilePositionOrDefault(x);
                            return tile != Vector2i.Zero && tref.Value.GridIndices == tile;
                        })
                        .ToList();

                    // link devices before checking a stopping condition
                    // this prevents e.g. firelocks on top of airlocks from being skipped (as both are stopping conditions)
                    foreach (var x in entities)
                    {
                        // don't link to other air alarms
                        if (_whitelist.IsWhitelistPass(_doNotLinkBlacklist, x))
                            continue;

                        if (_whitelist.IsWhitelistPass(linkableWhitelist, x) && TryComp<DeviceNetworkComponent>(x, out var devNetwork))
                        {
                            _deviceList.TryAddDeviceToList(
                                new(ent, devList),
                                new(x, devNetwork)
                            );
                        }

                        // debug
                        //Log.Info($"euid: {x} WLPass: {_whitelist.IsWhitelistPass(linkableWhitelist, x)} DNComp: {HasComp<DeviceNetworkComponent>(x)}");
                    }

                    // check if we should stop on this tile
                    var stop = entities.Any(x => _whitelist.IsWhitelistPass(_stoppingWhitelist, x));

                    if (stop || part.Item2 >= _maxDepth)
                        continue;

                    foreach (var direction in _offset.Values)
                    {
                        var newWork = test.Offset(direction);
                        if (!seen.Contains(newWork))
                            work.Add((newWork, part.Item2 + 1));
                    }
                }
            }
        });
    }
}
