// oheligs-mapping-tricks: fork-owned coverage for pre-mapinit power paths and provider ranges.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Starlight.MapValidation;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class PowerValidationTest : GameTest
{
    [Test]
    public async Task UninitializedPowerChainReportsTheDisconnectedStage()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -2; x <= 16; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
                var transform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!transform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, transform));
                return entity;
            }

            var device = Spawn("AirAlarm", 0);
            var outside = Spawn("FireAlarm", -1);
            var noPowerNeeded = Spawn("FireAlarm", -2);
            SEntMan.GetComponent<ApcPowerReceiverComponent>(noPowerNeeded).NeedsPower = false;
            var unanchored = Spawn("AirAlarm", -2);
            Assert.That(Server.System<SharedTransformSystem>().Unanchor(unanchored), Is.False);
            var validation = Server.System<MapValidationSystem>();
            MapValidationPowerIssue? Issue(EntityUid entity)
            {
                var issues = new List<MapValidationIssue>();
                validation.ValidatePower(map.MapId, issues);
                return issues.SingleOrDefault(i => i.Entity == SEntMan.GetNetEntity(entity))?.PowerIssue;
            }

            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
            Assert.That(Issue(noPowerNeeded), Is.Null);
            Assert.That(Issue(unanchored), Is.Null);
            var cable = Spawn("CableApcExtension", 3);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoLowVoltageSource));
            Assert.That(Issue(outside), Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
            var extensions = Server.System<ExtensionCableSystem>();
            extensions.SetProviderTransferRange(cable, 2);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
            extensions.SetProviderTransferRange(cable, 3);
            extensions.SetReceiverReceptionRange(device, 2);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
            extensions.SetReceiverReceptionRange(device, 3);
            Spawn("APCBasic", 6);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoLowVoltageSource));
            for (var x = 4; x <= 6; x++)
                Spawn("CableApcExtension", x);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoMediumVoltageSource));
            Spawn("CableMV", 6);
            var mediumSource = Spawn("DarkGenerator", 6);
            Assert.That(Issue(device), Is.Null);
            SEntMan.DeleteEntity(mediumSource);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoMediumVoltageSource));
            Spawn("SubstationBasic", 10);
            for (var x = 7; x <= 10; x++)
                Spawn("CableMV", x);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoHighVoltageSource));
            Spawn("CableHV", 10);
            Spawn("CableHV", 11);
            var highSource = Spawn("GeneratorWallmountAPU", 11);
            Assert.That(Issue(device), Is.Null);
            SEntMan.DeleteEntity(highSource);
            Assert.That(Issue(device), Is.EqualTo(MapValidationPowerIssue.NoHighVoltageSource));
            Spawn("SMESBasic", 14);
            for (var x = 12; x <= 14; x++)
                Spawn("CableHV", x);
            Assert.That(Issue(device), Is.Null);
        });
    }

    [Test]
    public async Task AlternativeSourcesAndGridIsolationAreRecognized()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            for (var x = 0; x < 5; x++)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(other, other, new Vector2i(x, 0), map.Tile.Tile);
            }
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(0, 1), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, EntityUid grid, int x)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, x + 0.5f, 0.5f));
                var transform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!transform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, transform));
                return entity;
            }

            var device = Spawn("AirAlarm", map.Grid, 0);
            var foreignDevice = Spawn("AirAlarm", other, 0);
            Spawn("CableApcExtension", map.Grid, 2);
            var validation = Server.System<MapValidationSystem>();
            var issues = new List<MapValidationIssue>();
            validation.ValidatePower(map.MapId, issues);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(device)).PowerIssue,
                Is.EqualTo(MapValidationPowerIssue.NoLowVoltageSource));
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(foreignDevice)).PowerIssue,
                Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));

            Spawn("GeneratorWallmountAPULV", map.Grid, 2);
            SEntMan.SpawnAttachedTo("CableApcExtension",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(0, 1)));
            issues.Clear();
            validation.ValidatePower(map.MapId, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(device)), Is.False);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(foreignDevice)).PowerIssue,
                Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
        });
    }

    [Test]
    public async Task TerminalKeepsSmesInputSeparateFromItsOutput()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 8; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
                var transform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!transform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, transform));
                return entity;
            }

            var device = Spawn("AirAlarm", 0);
            Spawn("APCBasic", 1);
            Spawn("SubstationBasic", 4);
            for (var x = 1; x <= 4; x++)
                Spawn("CableMV", x);
            for (var x = 4; x <= 8; x++)
                Spawn("CableHV", x);
            Spawn("SMESBasic", 8);
            var terminal = Spawn("CableTerminal", 7);
            var transforms = Server.System<SharedTransformSystem>();
            transforms.SetLocalRotation(terminal, Direction.East.ToAngle());

            var validation = Server.System<MapValidationSystem>();
            var issues = new List<MapValidationIssue>();
            validation.ValidatePower(map.MapId, issues);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(device)).PowerIssue,
                Is.EqualTo(MapValidationPowerIssue.NoHighVoltageSource));

            transforms.SetLocalRotation(terminal, Direction.North.ToAngle());
            issues.Clear();
            validation.ValidatePower(map.MapId, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(device)), Is.False);
        });
    }
}
