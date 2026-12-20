// oheligs-mapping-tricks: fork-owned coverage for docking cable and passive gate standards.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class DockingValidationTest : GameTest
{
    [Test]
    public async Task CorrectConnectionsWorkAtEveryRotationAndOnAnotherGrid()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var transforms = Server.System<SharedTransformSystem>();
            var pod = maps.CreateGridEntity(map.MapId);
            var directions = new[] { Direction.South, Direction.North, Direction.East, Direction.West };
            foreach (var grid in new EntityUid[] { map.Grid, pod })
            for (var i = 0; i < directions.Length; i++)
                maps.SetTile(grid, SEntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(grid),
                    new Vector2i(i * 3, 0), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, EntityUid grid, int x, Direction direction)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, x + 0.5f, 0.5f));
                transforms.SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }

            foreach (var grid in new EntityUid[] { map.Grid, pod })
            for (var i = 0; i < directions.Length; i++)
            {
                var direction = directions[i];
                Spawn(grid == pod.Owner ? "AirlockGlassShuttle" : "AirlockShuttle", grid, i * 3, direction);
                Spawn("CableHV", grid, i * 3, Direction.South);
                Spawn("GasPassiveGateAlt3", grid, i * 3, direction);
                Spawn("GasPassiveGateAlt4", grid, i * 3, direction.GetOpposite());
            }

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDocking(map.MapId, issues);
            Assert.That(issues, Is.Empty);
        });
    }

    [Test]
    public async Task MissingWrongLayerReversedAndUnanchoredConnectionsAreReported()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var transforms = Server.System<SharedTransformSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            maps.SetTile(map.Grid, map.Grid.Comp, Vector2i.Zero, map.Tile.Tile);
            maps.SetTile(other, other, Vector2i.Zero, map.Tile.Tile);
            EntityUid Spawn(EntProtoId proto, EntityUid grid, Direction direction = Direction.South)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, 0.5f, 0.5f));
                transforms.SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }

            var dock = Spawn("AirlockShuttle", map.Grid);
            Spawn("CableMV", map.Grid);
            Spawn("CableHV", other);
            var looseCable = Spawn("CableHV", map.Grid);
            Assert.That(transforms.Unanchor(looseCable), Is.False);
            Spawn("GasPassiveGateAlt1", map.Grid);
            Spawn("GasPassiveGateAlt3", other);
            var looseGate = Spawn("GasPassiveGateAlt4", map.Grid, Direction.North);
            Assert.That(transforms.Unanchor(looseGate), Is.False);
            var issues = new List<MapValidationIssue>();
            void Validate()
            {
                issues.Clear();
                Server.System<MapValidationSystem>().ValidateDocking(map.MapId, issues);
            }
            MapValidationDockingIssue[] Reasons() => issues
                .Where(i => i.Entity == SEntMan.GetNetEntity(dock))
                .Select(i => i.DockingIssue).ToArray();

            Validate();
            Assert.That(Reasons(), Is.EquivalentTo(new[]
            {
                MapValidationDockingIssue.MissingHighVoltage,
                MapValidationDockingIssue.MissingQuaternaryGate,
                MapValidationDockingIssue.MissingQuinaryGate,
            }));

            Spawn("CableHV", map.Grid);
            var outward = Spawn("GasPassiveGateAlt3", map.Grid, Direction.North);
            var inward = Spawn("GasPassiveGateAlt4", map.Grid);
            Validate();
            Assert.That(Reasons(), Is.EquivalentTo(new[]
            {
                MapValidationDockingIssue.WrongQuaternaryGate,
                MapValidationDockingIssue.WrongQuinaryGate,
                MapValidationDockingIssue.ExtraGates,
            }));

            transforms.SetLocalRotation(outward, Direction.South.ToAngle());
            transforms.SetLocalRotation(inward, Direction.North.ToAngle());
            Validate();
            Assert.That(Reasons(), Is.EquivalentTo(new[] { MapValidationDockingIssue.ExtraGates }));

            var inlet = (PipeNode) SEntMan.GetComponent<NodeContainerComponent>(outward).Nodes["inlet"];
            inlet.ConnectionsEnabled = false;
            Validate();
            Assert.That(Reasons(), Is.EquivalentTo(new[]
            {
                MapValidationDockingIssue.WrongQuaternaryGate,
                MapValidationDockingIssue.ExtraGates,
            }));
            inlet.ConnectionsEnabled = true;
            inlet.CurrentPipeLayer = AtmosPipeLayer.Primary;
            Validate();
            Assert.That(Reasons(), Is.EquivalentTo(new[]
            {
                MapValidationDockingIssue.WrongQuaternaryGate,
                MapValidationDockingIssue.ExtraGates,
            }));
        });
    }
}
