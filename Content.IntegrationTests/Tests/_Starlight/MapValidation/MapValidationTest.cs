// oheligs-mapping-tricks-start: fork-owned integration tests for alarm links, maintenance and firelock coverage.
#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Server._Starlight.Zones;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared._Starlight.MapValidation;
using Content.Shared._Starlight.Zones;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class MapValidationTest : GameTest
{
    [Test]
    public async Task AlarmListsCountByTypeAndRequireTwoFireAlarms()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 5; x++)
                maps.SetTile(grid, grid, new Vector2i(x, 0), plating);

            var firelock = Spawn("FirelockGlass", grid, 0, 0);
            var vent = Spawn("GasVentPump", grid, 1, 0);
            var scrubber = Spawn("GasVentScrubber", grid, 2, 0);
            var air = Spawn("AirAlarm", grid, 3, 0);
            var fire1 = Spawn("FireAlarm", grid, 3, 0);
            var fire2 = Spawn("FireAlarm", grid, 4, 0);
            var validation = Server.System<MapValidationSystem>();
            var lists = Server.System<DeviceListSystem>();

            var initial = validation.Validate(map.MapId, false).Issues.Where(i => !i.UnlinkedAlarm).ToList();
            Assert.That(initial.Count, Is.EqualTo(3));
            Assert.That(initial.Single(i => i.Entity == SEntMan.GetNetEntity(firelock)).RequiredFireAlarms, Is.EqualTo(2));

            lists.UpdateDeviceList(air, [firelock, vent, scrubber]);
            lists.UpdateDeviceList(fire1, [firelock, vent]);
            var oneFire = validation.Validate(map.MapId, false).Issues.Where(i => !i.UnlinkedAlarm).ToList();
            Assert.That(oneFire.Count, Is.EqualTo(1));
            Assert.That(oneFire[0].FireAlarms, Is.EqualTo(1));

            lists.UpdateDeviceList(fire2, [firelock]);
            Assert.That(validation.Validate(map.MapId, false).Issues, Is.Empty);

            lists.UpdateDeviceList(air, [scrubber]);
            var missingAir = validation.Validate(map.MapId, false).Issues;
            Assert.That(missingAir.Count, Is.EqualTo(2));
            Assert.That(missingAir.Any(i => i.Entity == SEntMan.GetNetEntity(vent)), Is.True);
            Assert.That(missingAir.Any(i => i.Entity == SEntMan.GetNetEntity(firelock)), Is.True);
        });
    }

    [Test]
    public async Task MaintenanceFilteringKeepsMixedDoorway()
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridId = default;
        EntityUid firelock = default;
        EntityUid vent = default;
        EntityUid maintenanceFirelock = default;
        EntityUid maintenanceDoor = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            gridId = grid.Owner;
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 8; x++)
            for (var y = 0; y < 4; y++)
                maps.SetTile(grid, grid, new Vector2i(x, y), plating);

            for (var y = 0; y < 4; y++)
                Spawn(y == 1 ? "Airlock" : "WallSolid", grid, 4, y);

            firelock = Spawn("Firelock", grid, 4, 1);
            vent = Spawn("GasVentPump", grid, 1, 1);
            maintenanceFirelock = Spawn("Firelock", grid, 1, 2);
            maintenanceDoor = Spawn("Airlock", grid, 2, 1);
            var zone = SEntMan.AddComponent<ZoneGridComponent>(grid);
            zone.Shapes =
            [
                new ZoneShapeSet { Zone = "Maintenance", Rects = [new Box2i(0, 0, 4, 4)] },
                new ZoneShapeSet { Zone = "Hallway", Rects = [new Box2i(4, 0, 8, 4)] },
            ];
            Server.System<ZoneSystem>().RebuildHints((gridId, zone));
        });
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var zones = Server.System<ZoneSystem>();
            zones.FullRebuild((gridId, SEntMan.GetComponent<ZoneGridComponent>(gridId)));
            var validation = Server.System<MapValidationSystem>();
            var result = validation.Validate(map.MapId, true);
            Assert.That(result.IncompleteRooms, Is.False);
            Assert.That(result.Issues.Any(i => i.Entity == SEntMan.GetNetEntity(vent)), Is.False);
            Assert.That(result.Issues.Any(i => i.Entity == SEntMan.GetNetEntity(maintenanceFirelock)), Is.False);
            var doorway = result.Issues.Single(i => i.Entity == SEntMan.GetNetEntity(firelock));
            Assert.That(doorway.RequiredFireAlarms, Is.EqualTo(1));

            var air = Spawn("AirAlarm", gridId, 6, 1);
            var fire = Spawn("FireAlarm", gridId, 6, 2);
            var lists = Server.System<DeviceListSystem>();
            lists.UpdateDeviceList(air, [firelock]);
            lists.UpdateDeviceList(fire, [firelock]);
            var filtered = validation.Validate(map.MapId, true).Issues;
            Assert.That(filtered.Any(i => i.Kind == MapValidationIssueKind.Alarm), Is.False);
            Assert.That(filtered.Any(i => i.Kind == MapValidationIssueKind.AirlockFirelock &&
                                          i.Entity == SEntMan.GetNetEntity(maintenanceDoor)), Is.True);
            Assert.That(validation.Validate(map.MapId, false).Issues.Count, Is.EqualTo(4));

            lists.UpdateDeviceList(air, [firelock, vent]);
            var secondAir = Spawn("AirAlarm", gridId, 6, 3);
            lists.UpdateDeviceList(secondAir, [vent]);
            var excessive = validation.Validate(map.MapId, true).Issues;
            Assert.That(excessive.Any(i => i.Kind == MapValidationIssueKind.ExcessAlarmLinks &&
                                            i.Entity == SEntMan.GetNetEntity(vent)), Is.True);
            Assert.That(excessive.Any(i => i.Kind == MapValidationIssueKind.Alarm &&
                                            i.Entity == SEntMan.GetNetEntity(vent)), Is.False);

            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(gridId, SEntMan.GetComponent<MapGridComponent>(gridId), Vector2i.Zero, Tile.Empty);
            Assert.That(validation.Validate(map.MapId, true).IncompleteRooms, Is.True);
        });
    }

    [Test]
    public async Task AirlocksRequireMatchingFullTileFirelocks()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            var otherGrid = maps.CreateGridEntity(map.MapId);
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 13; x++)
                maps.SetTile(grid, grid, new Vector2i(x, 0), plating);
            maps.SetTile(otherGrid, otherGrid, Vector2i.Zero, plating);

            var missingSolid = Spawn("Airlock", grid, 0, 0);
            Spawn("Firelock", otherGrid, 0, 0);
            var missingGlass = Spawn("AirlockGlass", grid, 1, 0);
            var wrongSolid = Spawn("Airlock", grid, 2, 0);
            Spawn("FirelockGlass", grid, 2, 0);
            var wrongGlass = Spawn("AirlockGlass", grid, 3, 0);
            Spawn("Firelock", grid, 3, 0);
            var goodSolid = Spawn("AirlockEngineeringLocked", grid, 4, 0);
            Spawn("Firelock", grid, 4, 0);
            var goodGlass = Spawn("AirlockEngineeringGlassLocked", grid, 5, 0);
            Spawn("FirelockGlass", grid, 5, 0);
            var edgeOnly = Spawn("Airlock", grid, 6, 0);
            Spawn("FirelockEdge", grid, 6, 0);
            var windoor = Spawn("Windoor", grid, 7, 0);
            var secureWindoor = Spawn("PlasmaWindoorSecureArmoryLocked", grid, 8, 0);
            Spawn("FirelockEdge", grid, 8, 0);
            var extraWrong = Spawn("Airlock", grid, 9, 0);
            Spawn("Firelock", grid, 9, 0);
            Spawn("FirelockGlass", grid, 9, 0);
            var externalGlass = Spawn("AirlockExternalGlass", grid, 10, 0);
            Spawn("FirelockGlass", grid, 10, 0);
            var shuttleGlass = Spawn("AirlockGlassShuttle", grid, 11, 0);
            Spawn("FirelockGlass", grid, 11, 0);
            var noNeighbourMatch = Spawn("Airlock", grid, 12, 0);

            var validation = Server.System<MapValidationSystem>();
            var issues = validation.Validate(map.MapId, false).Issues
                .Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();

            MapValidationIssue Issue(EntityUid entity) =>
                issues.Single(i => i.Entity == SEntMan.GetNetEntity(entity));

            Assert.That(issues.Count, Is.EqualTo(7));
            Assert.That(Issue(missingSolid).MissingFirelock, Is.True);
            Assert.That(Issue(missingSolid).GlassDoor, Is.False);
            Assert.That(Issue(missingGlass).MissingFirelock, Is.True);
            Assert.That(Issue(missingGlass).GlassDoor, Is.True);
            Assert.That(Issue(wrongSolid).MissingFirelock && Issue(wrongSolid).WrongFirelock, Is.True);
            Assert.That(Issue(wrongGlass).MissingFirelock && Issue(wrongGlass).WrongFirelock, Is.True);
            Assert.That(Issue(edgeOnly).MissingFirelock, Is.True);
            Assert.That(Issue(extraWrong).MissingFirelock, Is.False);
            Assert.That(Issue(extraWrong).WrongFirelock, Is.True);
            Assert.That(Issue(noNeighbourMatch).MissingFirelock, Is.True);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(goodSolid) ||
                                        i.Entity == SEntMan.GetNetEntity(goodGlass) ||
                                        i.Entity == SEntMan.GetNetEntity(windoor) ||
                                        i.Entity == SEntMan.GetNetEntity(secureWindoor) ||
                                        i.Entity == SEntMan.GetNetEntity(externalGlass) ||
                                        i.Entity == SEntMan.GetNetEntity(shuttleGlass)), Is.False);

            var ignored = validation.Validate(map.MapId, true).Issues
                .Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();
            Assert.That(ignored.Count, Is.EqualTo(issues.Count), "Maintenance only filters alarm link warnings.");
        });
    }

    [Test]
    public async Task ExternalAndDockingAirlocksCanOmitFirelocks()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 6; x++)
                maps.SetTile(grid, grid, new Vector2i(x, 0), plating);

            var external = Spawn("AirlockExternal", grid, 0, 0);
            var externalGlass = Spawn("AirlockExternalGlassEngineeringLocked", grid, 1, 0);
            var docking = Spawn("AirlockShuttle", grid, 2, 0);
            var dockingGlass = Spawn("AirlockGlassShuttle", grid, 3, 0);
            var wrongExternal = Spawn("AirlockExternalGlass", grid, 4, 0);
            Spawn("Firelock", grid, 4, 0);
            var interior = Spawn("Airlock", grid, 5, 0);
            var validation = Server.System<MapValidationSystem>();

            var ignored = validation.Validate(map.MapId, false, true).Issues
                .Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();
            Assert.That(ignored.Select(i => i.Entity), Is.EquivalentTo(new[]
            {
                SEntMan.GetNetEntity(wrongExternal), SEntMan.GetNetEntity(interior),
            }));
            Assert.That(ignored.Single(i => i.Entity == SEntMan.GetNetEntity(wrongExternal)).WrongFirelock, Is.True);
            Assert.That(ignored.Single(i => i.Entity == SEntMan.GetNetEntity(wrongExternal)).MissingFirelock, Is.False);

            var required = validation.Validate(map.MapId, false, false).Issues
                .Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();
            Assert.That(required.Select(i => i.Entity), Is.EquivalentTo(new[]
            {
                SEntMan.GetNetEntity(external), SEntMan.GetNetEntity(externalGlass), SEntMan.GetNetEntity(docking),
                SEntMan.GetNetEntity(dockingGlass), SEntMan.GetNetEntity(wrongExternal), SEntMan.GetNetEntity(interior),
            }));
            Assert.That(required.All(i => i.MissingFirelock), Is.True);
        });
    }

    [Test]
    public async Task BasicAndHighSecurityFiltersOnlyExcludeTheirOwnDoors()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 6; x++)
                maps.SetTile(grid, grid, new Vector2i(x, 0), plating);

            var basic = Spawn("Airlock", grid, 0, 0);
            var glass = Spawn("AirlockGlass", grid, 1, 0);
            Spawn("Firelock", grid, 1, 0);
            var styled = Spawn("AirlockEngineering", grid, 2, 0);
            var locked = Spawn("AirlockEngineeringLocked", grid, 3, 0);
            var highSec = Spawn("HighSecDoor", grid, 4, 0);
            var highSecLocked = Spawn("HighSecCaptainLocked", grid, 5, 0);
            Spawn("FirelockGlass", grid, 5, 0);
            var validation = Server.System<MapValidationSystem>();

            void Expect(bool ignoreBasic, bool ignoreHighSecurity, params EntityUid[] expected)
            {
                var issues = validation.Validate(map.MapId, false, ignoreBasicAirlocks: ignoreBasic,
                    ignoreHighSecurityAirlocks: ignoreHighSecurity).Issues
                    .Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock);
                Assert.That(issues.Select(i => i.Entity), Is.EquivalentTo(expected.Select(entity => SEntMan.GetNetEntity(entity))));
            }

            Expect(false, false, basic, glass, styled, locked, highSec, highSecLocked);
            Expect(true, false, styled, locked, highSec, highSecLocked);
            Expect(false, true, basic, glass, styled, locked);
            Expect(true, true, styled, locked);
        });
    }

    [Test]
    public async Task MaintenanceFirelockFilterRequiresKnownMaintenanceOnBothSides()
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridId = default;
        EntityUid maintenanceDoor = default;
        EntityUid wrongMaintenanceDoor = default;
        EntityUid mixedDoor = default;
        EntityUid isolatedDoor = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            gridId = grid.Owner;
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 8; x++)
            for (var y = 0; y < 4; y++)
                maps.SetTile(grid, grid, new Vector2i(x, y), plating);
            maps.SetTile(grid, grid, new Vector2i(10, 0), plating);

            for (var y = 0; y < 4; y++)
            {
                if (y is not 1 and not 2)
                    Spawn("WallSolid", grid, 2, y);
                if (y != 1)
                    Spawn("WallSolid", grid, 5, y);
            }
            maintenanceDoor = Spawn("Airlock", grid, 2, 1);
            wrongMaintenanceDoor = Spawn("Airlock", grid, 2, 2);
            Spawn("FirelockGlass", grid, 2, 2);
            mixedDoor = Spawn("Airlock", grid, 5, 1);
            isolatedDoor = Spawn("Airlock", grid, 10, 0);
            var zone = SEntMan.AddComponent<ZoneGridComponent>(grid);
            zone.Shapes =
            [
                new ZoneShapeSet { Zone = "Maintenance", Rects = [new Box2i(0, 0, 5, 4)] },
                new ZoneShapeSet { Zone = "Hallway", Rects = [new Box2i(5, 0, 8, 4)] },
            ];
            Server.System<ZoneSystem>().RebuildHints((gridId, zone));
        });
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var zones = Server.System<ZoneSystem>();
            zones.FullRebuild((gridId, SEntMan.GetComponent<ZoneGridComponent>(gridId)));
            Assert.That(zones.IsInZone(gridId, new Vector2i(1, 1), "Maintenance"), Is.True);
            Assert.That(zones.IsInZone(gridId, new Vector2i(3, 1), "Maintenance"), Is.True);
            Assert.That(zones.IsInZone(gridId, new Vector2i(6, 1), "Maintenance"), Is.False);
            Assert.That(zones.GetRegion(gridId, new Vector2i(1, 1)),
                Is.Not.EqualTo(zones.GetRegion(gridId, new Vector2i(3, 1))));

            var validation = Server.System<MapValidationSystem>();
            var before = validation.Validate(map.MapId, false).Issues.Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();
            Assert.That(before.Count, Is.EqualTo(4));
            var result = validation.Validate(map.MapId, false, ignoreMaintenanceAirlocks: true);
            Assert.That(result.IncompleteRooms, Is.False);
            var filtered = result.Issues.Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).ToList();
            Assert.That(filtered.Select(i => i.Entity), Is.EquivalentTo(new[]
            {
                SEntMan.GetNetEntity(wrongMaintenanceDoor), SEntMan.GetNetEntity(mixedDoor), SEntMan.GetNetEntity(isolatedDoor),
            }));
            var wrong = filtered.Single(i => i.Entity == SEntMan.GetNetEntity(wrongMaintenanceDoor));
            Assert.That(wrong.WrongFirelock, Is.True);
            Assert.That(wrong.MissingFirelock, Is.False);

            Server.System<SharedMapSystem>().SetTile(gridId, SEntMan.GetComponent<MapGridComponent>(gridId),
                Vector2i.Zero, Tile.Empty);
            var pending = validation.Validate(map.MapId, false, ignoreMaintenanceAirlocks: true);
            Assert.That(pending.IncompleteRooms, Is.True);
            Assert.That(pending.Issues.Any(i => i.Kind == MapValidationIssueKind.AirlockFirelock &&
                                                i.Entity == SEntMan.GetNetEntity(maintenanceDoor)), Is.True);
        });
    }

    [Test]
    public async Task UnlinkedAirSensorsAndAlarmsAreReported()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            var sensor = Spawn("AirSensor", map.Grid, 0, 0);
            var pipeSensor = Spawn("GasPipeSensor", map.Grid, 1, 0);
            var air = Spawn("AirAlarm", map.Grid, 2, 0);
            var fire = Spawn("FireAlarm", map.Grid, 3, 0);
            var validation = Server.System<MapValidationSystem>();
            var lists = Server.System<DeviceListSystem>();
            var issues = validation.Validate(map.MapId, false).Issues;

            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(sensor)).AirAlarms, Is.Zero);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(pipeSensor) && i.Kind == MapValidationIssueKind.Alarm), Is.False);
            foreach (var alarm in new[] { air, fire })
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(alarm)).UnlinkedAlarm, Is.True);

            lists.UpdateDeviceList(fire, [sensor]);
            issues = validation.Validate(map.MapId, false).Issues;
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(fire) && i.UnlinkedAlarm), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(sensor) && i.Kind == MapValidationIssueKind.Alarm), Is.True);

            lists.UpdateDeviceList(air, [sensor]);
            issues = validation.Validate(map.MapId, false).Issues;
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(sensor) && i.Kind == MapValidationIssueKind.Alarm), Is.False);
            Assert.That(issues.Any(i => i.UnlinkedAlarm), Is.False);

            lists.UpdateDeviceList(fire, []);
            lists.UpdateDeviceList(air, [air]);
            issues = validation.Validate(map.MapId, false).Issues;
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(fire) && i.UnlinkedAlarm), Is.True);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(air) && i.UnlinkedAlarm), Is.True);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(sensor) && i.Kind == MapValidationIssueKind.Alarm), Is.True);
        });
    }

    [Test]
    public async Task ExcessAlarmLinksWarnAtDeviceSpecificThresholds()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(map.MapId);
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 11; x++)
                maps.SetTile(grid, grid, new Vector2i(x, 0), plating);

            var firelock = Spawn("FirelockGlass", grid, 0, 0);
            var vent = Spawn("GasVentPump", grid, 1, 0);
            var scrubber = Spawn("GasVentScrubber", grid, 2, 0);
            var sensor = Spawn("AirSensor", grid, 3, 0);
            var air1 = Spawn("AirAlarm", grid, 4, 0);
            var air2 = Spawn("AirAlarm", grid, 5, 0);
            var air3 = Spawn("AirAlarm", grid, 6, 0);
            var fire1 = Spawn("FireAlarm", grid, 7, 0);
            var fire2 = Spawn("FireAlarm", grid, 8, 0);
            var fire3 = Spawn("FireAlarm", grid, 9, 0);
            var lists = Server.System<DeviceListSystem>();
            var validation = Server.System<MapValidationSystem>();
            lists.UpdateDeviceList(air1, [firelock, vent, scrubber, sensor]);
            lists.UpdateDeviceList(fire1, [firelock]);
            lists.UpdateDeviceList(fire2, [firelock]);

            Assert.That(validation.Validate(map.MapId, false).Issues.Where(i => !i.UnlinkedAlarm), Is.Empty);
            lists.UpdateDeviceList(air2, [firelock, vent, scrubber, sensor]);
            var twoAir = validation.Validate(map.MapId, false).Issues.Where(i => !i.UnlinkedAlarm).ToList();
            Assert.That(twoAir.Select(i => i.Entity), Is.EquivalentTo(new[]
            {
                SEntMan.GetNetEntity(vent), SEntMan.GetNetEntity(scrubber), SEntMan.GetNetEntity(sensor),
            }));
            Assert.That(twoAir.All(i => i.Kind == MapValidationIssueKind.ExcessAlarmLinks && i.AirAlarms == 2), Is.True);

            lists.UpdateDeviceList(fire3, [firelock]);
            var tooManyFire = validation.Validate(map.MapId, false).Issues
                .Single(i => i.Entity == SEntMan.GetNetEntity(firelock));
            Assert.That(tooManyFire.Kind, Is.EqualTo(MapValidationIssueKind.ExcessAlarmLinks));
            Assert.That(tooManyFire.FireAlarms, Is.EqualTo(3));
            Assert.That(tooManyFire.LinkedAlarms.Select(alarm => alarm.Entity), Is.EquivalentTo(new[]
            {
                SEntMan.GetNetEntity(air1), SEntMan.GetNetEntity(air2), SEntMan.GetNetEntity(fire1),
                SEntMan.GetNetEntity(fire2), SEntMan.GetNetEntity(fire3),
            }));
            Assert.That(tooManyFire.LinkedAlarms.Count(alarm => alarm.Air), Is.EqualTo(2));
            Assert.That(tooManyFire.LinkedAlarms.Count(alarm => alarm.Fire), Is.EqualTo(3));
            lists.UpdateDeviceList(fire3, []);
            lists.UpdateDeviceList(air3, [firelock]);
            var tooManyAir = validation.Validate(map.MapId, false).Issues
                .Single(i => i.Entity == SEntMan.GetNetEntity(firelock));
            Assert.That(tooManyAir.Kind, Is.EqualTo(MapValidationIssueKind.ExcessAlarmLinks));
            Assert.That(tooManyAir.AirAlarms, Is.EqualTo(3));

            lists.UpdateDeviceList(air1, []);
            lists.UpdateDeviceList(air2, []);
            lists.UpdateDeviceList(air3, []);
            Assert.That(validation.Validate(map.MapId, false).Issues
                .Any(i => i.Entity == SEntMan.GetNetEntity(sensor) && i.Kind == MapValidationIssueKind.Alarm), Is.True);
        });
    }

    private EntityUid Spawn(EntProtoId proto, EntityUid grid, int x, int y)
    {
        var uid = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, x + 0.5f, y + 0.5f));
        var xform = SEntMan.GetComponent<TransformComponent>(uid);
        if (!xform.Anchored)
            Server.System<SharedTransformSystem>().AnchorEntity((uid, xform));
        return uid;
    }
}
// oheligs-mapping-tricks-end
