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
                Rotate(camera, directions[i]);
                doorMounted.Add(light);
                doorMounted.Add(camera);
            }

            Spawn("WallSolid", new Vector2i(2, 8));
            var supported = Spawn("PoweredSmallLightEmpty", new Vector2i(3, 8));
            Rotate(supported, Direction.East);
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
            Rotate(rotatedCamera, Direction.East);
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
            foreach (var uid in new[] { wrongWay, floatingCamera, floatingStrobe })
                Assert.That(Issue(uid), Is.EqualTo(MapValidationPlacementIssue.NoSupport), $"entity {uid}");
            Assert.That(Issue(inside), Is.EqualTo(MapValidationPlacementIssue.InsideWall));
            foreach (var uid in new[] { supported, doorInFront, doorOnSameTile, windowMounted, floor, post, otherMapLight })
                Assert.That(Issue(uid), Is.Null, $"entity {uid}");
            Assert.That(issues, Has.Count.EqualTo(13));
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
