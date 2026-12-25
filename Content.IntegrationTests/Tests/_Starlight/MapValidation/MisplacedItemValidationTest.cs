// oheligs-mapping-tricks: fork-owned coverage for wall-mounted camera and light placement.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Shared._Starlight.MapValidation;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class MisplacedItemValidationTest : GameTest
{
    [Test]
    public async Task ChecksSupportingSurfaceBehindFixturesInEveryDirection()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 25; x++)
            for (var y = 0; y < 10; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, Vector2i tile, EntityUid? grid = null) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid ?? map.Grid, tile.X + 0.5f, tile.Y + 0.5f));
            void Rotate(EntityUid uid, Direction direction) =>
                Server.System<SharedTransformSystem>().SetLocalRotation(uid, direction.ToAngle());

            var directions = new[] { Direction.South, Direction.East, Direction.North, Direction.West };
            EntProtoId[] lights = ["Poweredlight", "SmallLight", "EmergencyLight", "AlwaysPoweredWallLight"];
            var doorMounted = new List<EntityUid>();
            for (var i = 0; i < directions.Length; i++)
            {
                var tile = new Vector2i(3 + 5 * i, 3);
                Spawn(i == 0 ? "Firelock" : "Airlock", tile - directions[i].ToIntVec());
                var light = Spawn(lights[i], tile);
                var camera = Spawn("SurveillanceCameraEngineering", tile);
                Rotate(light, directions[i]);
                Rotate(camera, directions[i].GetOpposite());
                doorMounted.Add(light);
                doorMounted.Add(camera);
            }

            Spawn("WallSolid", new Vector2i(2, 8));
            var supported = Spawn("PoweredSmallLightEmpty", new Vector2i(3, 8));
            Rotate(supported, Direction.East);
            var supportedCamera = Spawn("SurveillanceCameraEngineering", new Vector2i(3, 8));
            Rotate(supportedCamera, Direction.West);
            Spawn("Airlock", new Vector2i(5, 8));
            Spawn("WallSolid", new Vector2i(7, 8));
            var doorInFront = Spawn("Poweredlight", new Vector2i(6, 8));
            Rotate(doorInFront, Direction.West);
            Spawn("WallSolid", new Vector2i(7, 6));
            Spawn("Airlock", new Vector2i(8, 6));
            var doorOnSameTile = Spawn("Poweredlight", new Vector2i(8, 6));
            Rotate(doorOnSameTile, Direction.East);
            Spawn("WallSolid", new Vector2i(11, 8));
            var wrongWay = Spawn("Poweredlight", new Vector2i(10, 8));
            Rotate(wrongWay, Direction.East);
            var wrongWayCamera = Spawn("SurveillanceCameraEngineering", new Vector2i(10, 8));
            Rotate(wrongWayCamera, Direction.West);
            Spawn("WallSolid", new Vector2i(13, 8));
            Spawn("WallSolid", new Vector2i(14, 8));
            var inside = Spawn("SmallLight", new Vector2i(14, 8));
            Rotate(inside, Direction.East);
            Spawn("Window", new Vector2i(16, 8));
            var windowMounted = Spawn("EmergencyLight", new Vector2i(17, 8));
            Rotate(windowMounted, Direction.East);
            var floatingCamera = Spawn("SurveillanceCameraEngineering", new Vector2i(20, 8));
            var floatingStrobe = Spawn("AlwaysPoweredStrobeLight", new Vector2i(21, 8));
            var floor = Spawn("PoweredFloorLight", new Vector2i(22, 8));
            var post = Spawn("LightPostSmall", new Vector2i(23, 8));

            var rotated = maps.CreateGridEntity(map.MapId);
            Server.System<SharedTransformSystem>().SetLocalRotation(rotated, Direction.East.ToAngle());
            maps.SetTile(rotated, rotated, new Vector2i(0, 0), map.Tile.Tile);
            maps.SetTile(rotated, rotated, new Vector2i(1, 0), map.Tile.Tile);
            Spawn("Airlock", new Vector2i(0, 0), rotated);
            var rotatedCamera = Spawn("SurveillanceCameraEngineering", new Vector2i(1, 0), rotated);
            Rotate(rotatedCamera, Direction.West);
            doorMounted.Add(rotatedCamera);

            maps.CreateMap(out var otherMap);
            var otherGrid = maps.CreateGridEntity(otherMap);
            maps.SetTile(otherGrid, otherGrid, Vector2i.Zero, map.Tile.Tile);
            var otherMapLight = Spawn("Poweredlight", Vector2i.Zero, otherGrid);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateMisplacedItems(map.MapId, issues);
            MapValidationPlacementIssue? Issue(EntityUid uid) =>
                issues.SingleOrDefault(i => i.Entity == SEntMan.GetNetEntity(uid))?.PlacementIssue;

            foreach (var uid in doorMounted)
                Assert.That(Issue(uid), Is.EqualTo(MapValidationPlacementIssue.Door), $"entity {uid}");
            foreach (var uid in new[] { wrongWay, wrongWayCamera, floatingCamera, floatingStrobe })
                Assert.That(Issue(uid), Is.EqualTo(MapValidationPlacementIssue.NoSupport), $"entity {uid}");
            Assert.That(Issue(inside), Is.EqualTo(MapValidationPlacementIssue.InsideWall));
            foreach (var uid in new[] { supported, supportedCamera, doorInFront, doorOnSameTile, windowMounted, floor, post, otherMapLight })
                Assert.That(Issue(uid), Is.Null, $"entity {uid}");
            Assert.That(issues, Has.Count.EqualTo(14));
        });
    }

    [Test]
    public async Task ShuttersAndCurtainsRequireWallOrWindowBehindFixtures()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 24; x++)
            for (var y = 0; y < 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, Vector2i tile)
            {
                var uid = SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, tile));
                var xform = SEntMan.GetComponent<TransformComponent>(uid);
                if (!xform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((uid, xform));
                Assert.That(xform.Anchored, Is.True, $"{prototype} at {tile}");
                return uid;
            }

            var fixtures = new List<EntityUid>();
            EntProtoId[] overlays = ["ShuttersNormal", "HospitalCurtains"];
            for (var i = 0; i < 8; i++)
            {
                var surface = new Vector2i(i * 3, 0);
                var overlay = overlays[i % 2];
                if (i < 4)
                {
                    if (i < 2)
                    {
                        Spawn(overlay, surface);
                        Spawn("WallSolid", surface);
                    }
                    else
                    {
                        Spawn("Window", surface);
                        Spawn(overlay, surface);
                    }
                }
                else if (i < 6)
                    Spawn(overlay, surface);
                else
                {
                    Spawn("WallSolid", surface);
                    if (i == 6)
                        Spawn("Airlock", surface);
                    Spawn(overlay, surface);
                    if (i == 7)
                        Spawn("Airlock", surface);
                }

                var fixture = Spawn("Poweredlight", surface + Vector2i.Right);
                Server.System<SharedTransformSystem>().SetLocalRotation(fixture, Direction.East.ToAngle());
                fixtures.Add(fixture);
            }

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateMisplacedItems(map.MapId, issues);
            foreach (var uid in fixtures.Take(4))
                Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(uid)), Is.False, $"entity {uid}");
            foreach (var uid in fixtures.Skip(4))
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(uid)).PlacementIssue,
                    Is.EqualTo(MapValidationPlacementIssue.Door), $"entity {uid}");
            Assert.That(issues, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task IgnoresWirelessCamerasAndOnAirSigns()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 12; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(map.Grid, x + 0.5f, 0.5f));

            var wirelessAnchored = Spawn("SurveillanceWirelessCameraAnchoredEntertainment", 0);
            var wirelessMovable = Spawn("SurveillanceWirelessCameraMovableEntertainment", 1);
            var wirelessHandheld = Spawn("SurveillanceWirelessCameraHandheld", 2);
            var onAir = Spawn("OnAirSignLights", 3);
            var onAirOff = Spawn("OnAirSignLightsOff", 4);
            var camera = Spawn("SurveillanceCameraEngineering", 5);
            var light = Spawn("Poweredlight", 6);
            var otherSign = Spawn("BarSignLights", 7);
            Spawn("Airlock", 8);
            var wirelessOnDoor = Spawn("SurveillanceWirelessCameraAnchoredConstructed", 9);
            var onAirOnDoor = Spawn("OnAirSignLightsOff", 9);
            Server.System<SharedTransformSystem>().SetLocalRotation(wirelessOnDoor, Direction.West.ToAngle());
            Server.System<SharedTransformSystem>().SetLocalRotation(onAirOnDoor, Direction.East.ToAngle());
            Spawn("WallSolid", 11);
            var wirelessInsideWall = Spawn("SurveillanceWirelessCameraMovableConstructed", 11);
            var onAirInsideWall = Spawn("OnAirSignLights", 11);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateMisplacedItems(map.MapId, issues);
            foreach (var uid in new[] { wirelessAnchored, wirelessMovable, wirelessHandheld, onAir, onAirOff,
                         wirelessOnDoor, onAirOnDoor, wirelessInsideWall, onAirInsideWall })
                Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(uid)), Is.False, $"entity {uid}");
            foreach (var uid in new[] { camera, light, otherSign })
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(uid)).PlacementIssue,
                    Is.EqualTo(MapValidationPlacementIssue.NoSupport), $"entity {uid}");
        });
    }

    [Test]
    public async Task DirectionalWindowsOnlyOverlapFixturesOnTheSameSide()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 24; x++)
            for (var y = 0; y < 8; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, Vector2i tile, EntityUid? grid = null) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid ?? map.Grid, tile.X + 0.5f, tile.Y + 0.5f));
            void Rotate(EntityUid uid, Direction direction) =>
                Server.System<SharedTransformSystem>().SetLocalRotation(uid, direction.ToAngle());

            var overlapping = new List<EntityUid>();
            var separate = new List<EntityUid>();
            var sides = new[] { Direction.South, Direction.East, Direction.North, Direction.West };
            for (var i = 0; i < sides.Length; i++)
            {
                var tile = new Vector2i(3 + 5 * i, 4);
                var side = sides[i];
                var otherSide = side.GetClockwise90Degrees();
                Spawn("WallSolid", tile + side.ToIntVec());
                Spawn("WallSolid", tile + otherSide.ToIntVec());
                var window = Spawn("WindowDirectional", tile);
                Rotate(window, side);
                var light = Spawn("Poweredlight", tile);
                Rotate(light, side.GetOpposite());
                var camera = Spawn("SurveillanceCameraEngineering", tile);
                Rotate(camera, side);
                overlapping.Add(light);
                overlapping.Add(camera);
                var otherLight = Spawn("SmallLight", tile);
                Rotate(otherLight, otherSide.GetOpposite());
                var otherCamera = Spawn("SurveillanceCameraEngineering", tile);
                Rotate(otherCamera, otherSide);
                separate.Add(otherLight);
                separate.Add(otherCamera);
            }

            var fullTile = new Vector2i(3, 1);
            Spawn("WallSolid", fullTile + Vector2i.Up);
            Spawn("Window", fullTile);
            var partial = Spawn("WindowDirectional", fullTile);
            Rotate(partial, Direction.East);
            var fullWindowLight = Spawn("Poweredlight", fullTile);
            Rotate(fullWindowLight, Direction.South);
            overlapping.Add(fullWindowLight);

            var rotated = maps.CreateGridEntity(map.MapId);
            Server.System<SharedTransformSystem>().SetLocalRotation(rotated, Direction.East.ToAngle());
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
                maps.SetTile(rotated, rotated, new Vector2i(x, y), map.Tile.Tile);
            var rotatedTile = new Vector2i(1, 1);
            Spawn("WallSolid", rotatedTile + Vector2i.Up, rotated);
            Spawn("WallSolid", rotatedTile + Vector2i.Left, rotated);
            var rotatedWindow = Spawn("WindowDirectional", rotatedTile, rotated);
            Rotate(rotatedWindow, Direction.North);
            var rotatedLight = Spawn("EmergencyLight", rotatedTile, rotated);
            Rotate(rotatedLight, Direction.South);
            overlapping.Add(rotatedLight);
            var rotatedOtherLight = Spawn("SmallLight", rotatedTile, rotated);
            Rotate(rotatedOtherLight, Direction.East);
            separate.Add(rotatedOtherLight);

            var corner = new Vector2i(22, 2);
            Spawn("WallSolid", corner + Vector2i.Up);
            Spawn("WallSolid", corner + Vector2i.Right);
            var northWindow = Spawn("WindowDirectional", corner);
            var eastWindow = Spawn("WindowDirectional", corner);
            Rotate(northWindow, Direction.North);
            Rotate(eastWindow, Direction.East);
            var northLight = Spawn("SmallLight", corner);
            var eastLight = Spawn("SmallLight", corner);
            Rotate(northLight, Direction.South);
            Rotate(eastLight, Direction.West);
            overlapping.Add(northLight);
            overlapping.Add(eastLight);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateMisplacedItems(map.MapId, issues);
            foreach (var uid in overlapping)
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(uid)).PlacementIssue,
                    Is.EqualTo(MapValidationPlacementIssue.InsideWall), $"entity {uid}");
            foreach (var uid in separate)
                Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(uid)), Is.False, $"entity {uid}");
            Assert.That(issues, Has.Count.EqualTo(overlapping.Count));
        });
    }

    [Test]
    public async Task FloatingFixturesAreCheckedEvenWhenThereAreNoDoorsOrWalls()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, map.Grid.Comp, Vector2i.Zero, map.Tile.Tile);
            var light = SEntMan.SpawnAttachedTo("Poweredlight", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateMisplacedItems(map.MapId, issues);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(light)).PlacementIssue,
                Is.EqualTo(MapValidationPlacementIssue.NoSupport));
        });
    }
}
