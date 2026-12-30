// oheligs-mapping-tricks: fork-owned coverage for duplicate anchored entities and their exceptions.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Shared._Starlight.Atmos.Components;
using Content.Shared._Starlight.MapValidation;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class DuplicateValidationTest : GameTest
{
    [Test]
    public async Task OvenAndStoveCanOverlapButDuplicatesStillWarn()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, int x)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
                Assert.That(SEntMan.GetComponent<TransformComponent>(entity).Anchored, Is.True);
                return entity;
            }

            Spawn("KitchenOven", 0);
            Spawn("KitchenStove", 0);
            Spawn("KitchenStove", 1);
            Spawn("KitchenOven", 1);
            Spawn("KitchenOven", 2);
            Spawn("KitchenStove", 2);
            Spawn("KitchenOven", 2);
            Spawn("KitchenStove", 3);
            Spawn("KitchenOven", 3);
            Spawn("KitchenStove", 3);
            Spawn("KitchenOven", 4);
            Spawn("KitchenMicrowave", 4);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDuplicates(map.MapId, issues);
            Assert.That(issues.Select(i => i.X), Is.EquivalentTo(new[] { 2, 3, 4 }));
            Assert.That(issues.Single(i => i.X == 2).Name, Is.EqualTo("oven"));
            Assert.That(issues.Single(i => i.X == 3).Name, Is.EqualTo("stove"));
        });
    }

    [Test]
    public async Task PostersAndPosterSpawnersWarnOnOverlapsExceptWallsAndWindows()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 4; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, int x, bool anchor = true)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype,
                    maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
                var xform = SEntMan.GetComponent<TransformComponent>(entity);
                if (anchor && !xform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, xform));
                return entity;
            }

            Spawn("PosterLegitNanotrasenLogo", 0, anchor: false);
            Spawn("APCBasic", 0);
            Spawn("RandomPosterAny", 1);
            Spawn("ATM", 1);
            Spawn("PosterMapMetaRight", 2, anchor: false);
            Spawn("WallSolid", 2);
            Spawn("PosterMapMetaRight", 3, anchor: false);
            Spawn("Window", 3);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDuplicates(map.MapId, issues);

            Assert.That(issues.Any(i => i.Kind == MapValidationIssueKind.Duplicate && i.X == 0), Is.True);
            Assert.That(issues.Any(i => i.Kind == MapValidationIssueKind.Duplicate && i.X == 1), Is.True);
            Assert.That(issues.Any(i => i.Kind == MapValidationIssueKind.Duplicate && i.X is 2 or 3), Is.False);
        });
    }

    [Test]
    public async Task FindsCoincidentKindsButPreservesDifferentNetworksAndRotations()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 10; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            var otherGrid = maps.CreateGridEntity(map.MapId);
            maps.SetTile(otherGrid, otherGrid, new Vector2i(5, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, EntityUid grid, float x)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid, x, 0.5f));
                var xform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!xform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, xform));
                Assert.That(xform.Anchored, Is.True, $"{prototype} at {x}");
                return entity;
            }

            EntityUid SpawnHere(EntProtoId prototype, int x) => Spawn(prototype, map.Grid, x + 0.5f);
            var firelock1 = SpawnHere("Firelock", 0);
            var firelock2 = SpawnHere("FirelockGlass", 0);
            var rotated1 = SpawnHere("Firelock", 1);
            var rotated2 = SpawnHere("FirelockGlass", 1);
            Server.System<SharedTransformSystem>().SetLocalRotation(rotated2, Direction.East.ToAngle());

            var lv1 = SpawnHere("CableApcExtension", 2);
            var lv2 = SpawnHere("CableApcExtensionUncuttable", 2);
            var hv = SpawnHere("CableHV", 2);
            var pipe1 = SpawnHere("GasPipeHalf", 3);
            var pipe2 = SEntMan.SpawnAttachedTo("GasPipeStraight", new EntityCoordinates(map.Grid, 3.5f, 0.5f));
            SEntMan.RemoveComponent<PipeRestrictOverlapComponent>(pipe2);
            var pipeTransform = SEntMan.GetComponent<TransformComponent>(pipe2);
            if (!pipeTransform.Anchored)
                Server.System<SharedTransformSystem>().AnchorEntity((pipe2, pipeTransform));
            SEntMan.AddComponent<PipeRestrictOverlapComponent>(pipe2);
            Assert.That(pipeTransform.Anchored, Is.True);
            var otherLayer = SpawnHere("GasPipeStraightAlt1", 3);
            var disposal1 = SpawnHere("DisposalPipe", 4);
            var disposal2 = SpawnHere("DisposalTagger", 4);
            var rack1 = SpawnHere("Rack", 5);
            var rack2 = SpawnHere("Rack", 5);
            var rack3 = SpawnHere("Rack", 5);
            var window1 = SpawnHere("Window", 6);
            var window2 = SpawnHere("ReinforcedWindow", 6);
            var offset1 = Spawn("Rack", map.Grid, 7.25f);
            var offset2 = Spawn("Rack", map.Grid, 7.75f);
            Server.System<SharedTransformSystem>().SetCoordinates(
                (offset2, SEntMan.GetComponent<TransformComponent>(offset2), SEntMan.GetComponent<MetaDataComponent>(offset2)),
                new EntityCoordinates(map.Grid, 7.75f, 0.5f), unanchor: false);
            var foreignGridRack = Spawn("Rack", otherGrid, 5.5f);
            var loose = SpawnHere("Rack", 5);
            Assert.That(Server.System<SharedTransformSystem>().Unanchor(loose), Is.False);
            var broken1 = SpawnHere("GasPipeBroken", 8);
            var broken2 = SpawnHere("GasPipeBroken", 8);
            var wall1 = SpawnHere("WallClock", 9);
            var wall2 = SpawnHere("WallSolid", 9);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDuplicates(map.MapId, issues);
            bool Warns(EntityUid uid) => issues.Any(i => i.Entity == SEntMan.GetNetEntity(uid));
            void PairWarns(EntityUid a, EntityUid b)
            {
                Assert.That(new[] { a, b }.Count(Warns), Is.EqualTo(1), $"{a}, {b}");
            }

            PairWarns(firelock1, firelock2);
            PairWarns(lv1, lv2);
            PairWarns(pipe1, pipe2);
            PairWarns(disposal1, disposal2);
            Assert.That(new[] { rack1, rack2, rack3 }.Count(Warns), Is.EqualTo(2));
            PairWarns(window1, window2);
            PairWarns(broken1, broken2);
            PairWarns(wall1, wall2);
            foreach (var allowed in new[] { rotated1, rotated2, hv, otherLayer, offset1, offset2, foreignGridRack, loose })
                Assert.That(Warns(allowed), Is.False, $"unexpected duplicate warning for {allowed}");
            Assert.That(issues, Has.Count.EqualTo(9));
        });
    }
}
