// oheligs-mapping-tricks: fork-owned coverage for freezer and linked atmosphere device validation.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared._Starlight.MapValidation;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class AtmosDeviceValidationTest : GameTest
{
    [Test]
    public async Task FreezerMarkersCheckDeviceVariantsAndAlarmFacing()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 16; x++)
            for (var y = 0; y <= 5; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x, int y) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
            void Marker(int x, int y) => Spawn("AtmosFixFreezerMarker", x, y);

            Marker(0, 0);
            var vent = Spawn("GasVentPump", 0, 0);
            Marker(1, 0);
            var freezerVent = Spawn("GasVentPumpFreezerAlt3", 1, 0);
            Marker(2, 0);
            var scrubber = Spawn("GasVentScrubber", 2, 0);
            Marker(3, 0);
            var freezerScrubber = Spawn("GasVentScrubberFreezerAlt4", 3, 0);
            Marker(4, 0);
            var sensor = Spawn("AirSensor", 4, 0);
            Marker(5, 0);
            var freezerSensor = Spawn("AirSensorFreezer", 5, 0);
            Marker(6, 0);
            var pipeSensor = Spawn("GasPipeSensor", 6, 0);
            Spawn("AtmosFixOxygenMarker", 7, 0);
            var otherAtmos = Spawn("AirSensor", 7, 0);
            var customMarker = Spawn("AtmosFixVoxMarker", 8, 0);
            SEntMan.GetComponent<AtmosFixMarkerComponent>(customMarker).Mode = 6;
            var customModeSensor = Spawn("AirSensor", 8, 0);
            Marker(9, 0);
            var looseSensor = Spawn("AirSensor", 9, 0);
            Assert.That(Server.System<SharedTransformSystem>().Unanchor(looseSensor), Is.False);
            Marker(10, 0);
            var looseVent = Spawn("GasVentPump", 10, 0);
            Assert.That(Server.System<SharedTransformSystem>().Unanchor(looseVent), Is.False);
            Marker(16, 0);
            var alarmOnMarker = Spawn("AirAlarm", 16, 0);

            var directions = new[] { Direction.South, Direction.East, Direction.North, Direction.West };
            var alarms = new List<EntityUid>();
            for (var i = 0; i < directions.Length; i++)
            {
                var pos = new Vector2i(i * 4 + 2, 3);
                var front = pos + directions[i].ToIntVec();
                Marker(front.X, front.Y);
                var alarm = Spawn("AirAlarm", pos.X, pos.Y);
                Server.System<SharedTransformSystem>().SetLocalRotation(alarm, directions[i].ToAngle());
                alarms.Add(alarm);
            }
            Marker(15, 2);
            var freezerAlarm = Spawn("AirAlarmFreezer", 15, 3);
            var wrongSideAlarm = Spawn("AirAlarm", 13, 3);
            Marker(13, 4);
            SEntMan.GetComponent<AirAlarmComponent>(alarms[0]).AutoMode = false;

            var other = maps.CreateGridEntity(map.MapId);
            Server.System<SharedTransformSystem>().SetLocalRotation(other, Direction.East.ToAngle());
            foreach (var pos in new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(1, 1) })
                maps.SetTile(other, other, pos, map.Tile.Tile);
            var isolatedSensor = SEntMan.SpawnAttachedTo("AirSensor",
                maps.GridTileToLocal(other, other, Vector2i.Zero));
            SEntMan.SpawnAttachedTo("AtmosFixFreezerMarker",
                maps.GridTileToLocal(other, other, new Vector2i(1, 0)));
            var rotatedGridAlarm = SEntMan.SpawnAttachedTo("AirAlarm",
                maps.GridTileToLocal(other, other, new Vector2i(1, 1)));

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            bool Wrong(EntityUid uid) => issues.Any(i =>
                i.Entity == SEntMan.GetNetEntity(uid) && i.PipeIssue == MapValidationPipeIssue.WrongFreezerVariant);
            Assert.That(new[] { vent, scrubber, sensor, customModeSensor }.All(Wrong), Is.True);
            Assert.That(alarms.All(Wrong), Is.True);
            Assert.That(Wrong(rotatedGridAlarm), Is.True);
            Assert.That(new[] { freezerVent, freezerScrubber, freezerSensor, freezerAlarm, pipeSensor, otherAtmos,
                wrongSideAlarm, alarmOnMarker, isolatedSensor, looseSensor, looseVent }.Any(Wrong), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(looseSensor) ||
                                        i.Entity == SEntMan.GetNetEntity(looseVent)), Is.False);
        });
    }

    [Test]
    public async Task AutoModeLinksIdentifySpecialVariantsAndOnlyEnabledAlarms()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 12; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            EntityUid Spawn(EntProtoId proto, int x) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));

            var special = new[]
            {
                Spawn("AirSensorFreezer", 0),
                Spawn("GasVentPumpVoxAlt1", 1),
                Spawn("GasVentScrubberSaunaAlt2", 2),
                Spawn("AirSensorChamber", 3),
                Spawn("GasVentPumpColdWeatherAlt3", 4),
                Spawn("GasVentScrubberNoLowerBoundAlt4", 5),
            };
            var regular = new[]
            {
                Spawn("AirSensor", 6),
                Spawn("GasVentPumpAlt1", 7),
                Spawn("GasVentScrubberAlt4", 8),
                Spawn("GasPipeSensorDistribution", 9),
            };
            var auto = Spawn("AirAlarm", 10);
            var manual = Spawn("AirAlarmFreezer", 11);
            var lists = Server.System<DeviceListSystem>();
            lists.UpdateDeviceList(auto, special.Concat(regular).ToList());
            lists.UpdateDeviceList(manual, special.ToList());

            List<MapValidationIssue> Warnings() => Server.System<MapValidationSystem>()
                .Validate(map.MapId, false).Issues
                .Where(i => i.AlarmIssue == MapValidationAlarmIssue.AutoModeSpecialDevice).ToList();
            var warnings = Warnings();
            Assert.That(warnings.Select(i => i.Entity), Is.EquivalentTo(special.Select(uid => SEntMan.GetNetEntity(uid))));
            Assert.That(warnings.All(i => i.LinkedAlarms.Count == 1 &&
                i.LinkedAlarms[0].Entity == SEntMan.GetNetEntity(auto)), Is.True);

            SEntMan.GetComponent<AirAlarmComponent>(auto).AutoMode = false;
            Assert.That(Warnings(), Is.Empty);
            SEntMan.GetComponent<AirAlarmComponent>(manual).AutoMode = true;
            warnings = Warnings();
            Assert.That(warnings.Count, Is.EqualTo(special.Length));
            Assert.That(warnings.All(i => i.LinkedAlarms.Single().Entity == SEntMan.GetNetEntity(manual)), Is.True);
        });
    }
}
