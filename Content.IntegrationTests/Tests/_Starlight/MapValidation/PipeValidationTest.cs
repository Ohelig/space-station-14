// oheligs-mapping-tricks: fork-owned coverage for pipe connectivity, layers, networks, and docking ports.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Shuttles.Components;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class PipeValidationTest : GameTest
{
    [Test]
    public async Task MissingDirectionsIgnoreUnanchoredAndWrongLayerNeighbors()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var transforms = Server.System<SharedTransformSystem>();
            for (var x = 0; x <= 10; x++)
            for (var y = 0; y <= 6; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x, int y, Direction direction = Direction.South)
            {
                var entity = SEntMan.SpawnAttachedTo(proto,
                    maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                transforms.SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }

            var junction = Spawn("GasPipeFourway", 4, 4);
            Spawn("GasPipeHalf", 4, 5);
            Spawn("GasPipeHalf", 4, 3, Direction.North);
            Spawn("GasPipeHalf", 3, 4, Direction.East);
            var loose = Spawn("GasPipeHalf", 5, 4, Direction.West);
            Assert.That(transforms.Unanchor(loose), Is.False);
            var looseVent = Spawn("GasVentPump", 5, 4, Direction.West);
            Assert.That(transforms.Unanchor(looseVent), Is.False);
            Spawn("GasPipeHalfAlt1", 5, 4, Direction.West);
            Spawn("GasPipeHalf", 5, 4);

            var pump = Spawn("GasPressurePump", 9, 4);
            Spawn("GasPipeHalf", 9, 5);
            var tee = Spawn("GasPipeTJunction", 1, 3, Direction.North);
            Spawn("GasPipeHalf", 0, 3, Direction.East);
            Spawn("GasPipeHalf", 2, 3, Direction.West);
            var issues = new List<MapValidationIssue>();
            void Validate()
            {
                issues.Clear();
                Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            }
            MapValidationIssue? Missing(EntityUid uid) => issues.SingleOrDefault(i =>
                i.Entity == SEntMan.GetNetEntity(uid) && i.PipeIssue == MapValidationPipeIssue.MissingConnections);

            Validate();
            Assert.That(Missing(junction)?.MissingPipeDirections, Is.EqualTo(PipeDirection.East));
            Assert.That(Missing(pump)?.MissingPipeDirections, Is.EqualTo(PipeDirection.South));
            Assert.That(Missing(tee)?.MissingPipeDirections, Is.EqualTo(PipeDirection.North));
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(loose)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(looseVent)), Is.False);

            Assert.That(transforms.AnchorEntity((loose, SEntMan.GetComponent<TransformComponent>(loose))), Is.True);
            Spawn("GasPipeHalf", 9, 3, Direction.North);
            Validate();
            Assert.That(Missing(junction), Is.Null);
            Assert.That(Missing(pump), Is.Null);
        });
    }

    [Test]
    public async Task DockedConnectionsSatisfyOnlyTheirFacingDirections()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var transforms = Server.System<SharedTransformSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            foreach (var grid in new EntityUid[] { map.Grid, other })
            foreach (var tile in new[] { new Vector2i(1, 1), new Vector2i(1, 2) })
                maps.SetTile(grid, SEntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(grid), tile, map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, EntityUid grid, int x, int y, Direction direction)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, x + 0.5f, y + 0.5f));
                var xform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!xform.Anchored)
                    Assert.That(transforms.AnchorEntity((entity, xform)), Is.True);
                transforms.SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }

            var pipe = Spawn("GasPipeStraight", map.Grid, 1, 1, Direction.South);
            Spawn("GasPipeHalf", map.Grid, 1, 2, Direction.South);
            var remotePipe = Spawn("GasPipeHalf", other, 1, 1, Direction.North);
            var dock = Spawn("AirlockShuttle", map.Grid, 1, 1, Direction.South);
            var remoteDock = Spawn("AirlockShuttle", other, 1, 1, Direction.North);
            SEntMan.GetComponent<DockingComponent>(dock).DockedWith = remoteDock;
            SEntMan.GetComponent<DockingComponent>(remoteDock).DockedWith = dock;
            var node = (PipeNode) SEntMan.GetComponent<NodeContainerComponent>(pipe).Nodes["pipe"];
            var remoteNode = (PipeNode) SEntMan.GetComponent<NodeContainerComponent>(remotePipe).Nodes["pipe"];
            node.AddAlwaysReachable(remoteNode);
            remoteNode.AddAlwaysReachable(node);

            var issues = new List<MapValidationIssue>();
            var validation = Server.System<MapValidationSystem>();
            validation.ValidatePipes(map.MapId, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(pipe)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(remotePipe)), Is.False);

            Assert.That(transforms.Unanchor(remotePipe), Is.False);
            issues.Clear();
            validation.ValidatePipes(map.MapId, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(pipe)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(remotePipe)), Is.False);
            SEntMan.GetComponent<DockingComponent>(dock).DockedWith = null;
            SEntMan.GetComponent<DockingComponent>(remoteDock).DockedWith = null;
        });
    }

    [Test]
    public async Task UndockedOutwardPortsAreOptionalButInwardPortsAreRequired()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 6; x++)
            for (var y = 0; y <= 3; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x, int y, Direction direction = Direction.South)
            {
                var entity = SEntMan.SpawnAttachedTo(proto,
                    maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                Server.System<SharedTransformSystem>().SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }

            Spawn("AirlockShuttle", 1, 1);
            var connected = Spawn("GasPassiveGateAlt3", 1, 1);
            Spawn("GasPipeHalfAlt3", 1, 2);
            var disconnected = Spawn("GasPassiveGateAlt4", 1, 1, Direction.North);
            Spawn("AirlockGlassShuttle", 4, 1);
            var outwardOnly = Spawn("GasPipeHalfAlt3", 4, 1);
            var unrelated = Spawn("GasPipeStraightAlt3", 6, 1);
            var looseDock = Spawn("AirlockShuttle", 6, 1);
            Assert.That(Server.System<SharedTransformSystem>().Unanchor(looseDock), Is.False);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(connected)), Is.False);
            var missing = issues.Single(i => i.Entity == SEntMan.GetNetEntity(disconnected));
            Assert.That(missing.PipeIssue, Is.EqualTo(MapValidationPipeIssue.MissingConnections));
            Assert.That(missing.MissingPipeDirections, Is.EqualTo(PipeDirection.North));
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(outwardOnly)), Is.False);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(unrelated)).PipeIssue,
                Is.EqualTo(MapValidationPipeIssue.Disconnected));
        });
    }

    [Test]
    public async Task ConnectionsRespectLayersGridsAndManifoldInternalLinks()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            for (var x = 0; x <= 12; x++)
            for (var y = 0; y <= 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            maps.SetTile(other, other, Vector2i.Zero, map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, EntityUid grid, int x, int y)
            {
                var entity = SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(grid, x + 0.5f, y + 0.5f));
                var transform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!transform.Anchored && proto != "PortableScrubber")
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, transform));
                return entity;
            }

            var wrongLayer = Spawn("GasVentPump", map.Grid, 0, 1);
            var otherLayer = Spawn("GasPipeStraightAlt1", map.Grid, 0, 0);
            Spawn("GasPipeStraight", other, 0, 0);
            var vent = Spawn("GasVentPump", map.Grid, 3, 1);
            var pipe = Spawn("GasPipeStraight", map.Grid, 3, 0);
            var disconnectedManifold = Spawn("GasPipeManifold", map.Grid, 6, 1);
            var connectedManifold = Spawn("GasPipeManifold", map.Grid, 9, 1);
            Spawn("GasPipeStraight", map.Grid, 9, 2);
            var portable = Spawn("PortableScrubber", map.Grid, 12, 0);
            var disabled = Spawn("GasPipeStraight", map.Grid, 12, 2);
            var disabledNode = (PipeNode) SEntMan.GetComponent<NodeContainerComponent>(disabled).Nodes["pipe"];
            disabledNode.ConnectionsEnabled = false;

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            bool Disconnected(EntityUid uid) => issues.Any(i =>
                i.Entity == SEntMan.GetNetEntity(uid) && i.PipeIssue == MapValidationPipeIssue.Disconnected);
            Assert.That(Disconnected(wrongLayer), Is.True);
            Assert.That(Disconnected(otherLayer), Is.True);
            Assert.That(Disconnected(vent), Is.False);
            Assert.That(Disconnected(pipe), Is.False);
            Assert.That(Disconnected(disconnectedManifold), Is.True);
            Assert.That(Disconnected(connectedManifold), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(connectedManifold)), Is.False);
            Assert.That(Disconnected(portable), Is.False);
            Assert.That(Disconnected(disabled), Is.True);

            Server.System<SharedTransformSystem>().SetLocalRotation(pipe, Direction.East.ToAngle());
            issues.Clear();
            Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            Assert.That(Disconnected(vent), Is.True);
            Assert.That(Disconnected(pipe), Is.True);
        });
    }

    [Test]
    public async Task ColorsAndSensorLabelsClassifyNetworksWithoutCrossingPumpPorts()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 21; x++)
            for (var y = 0; y <= 4; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId proto, int x, int y) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
            void Paint(EntityUid uid, string color) =>
                SEntMan.GetComponent<AtmosPipeColorComponent>(uid).Color = Color.FromHex(color);

            var sensorVent = Spawn("GasVentPump", 0, 2);
            var wasteSensor = Spawn("GasPipeSensorWaste", 0, 1);
            var sensorScrubber = Spawn("GasVentScrubberAlt1", 3, 2);
            var distroSensor = Spawn("GasPipeSensorDistributionAlt1", 3, 1);
            var coloredVent = Spawn("GasVentPump", 6, 2);
            var wastePipe = Spawn("GasPipeStraight", 6, 1);
            Paint(wastePipe, "#990000");
            var coloredScrubber = Spawn("GasVentScrubber", 9, 2);
            var distroPipe = Spawn("GasPipeStraight", 9, 1);
            Paint(distroPipe, "#0055cc");
            var unknownVent = Spawn("GasVentPump", 12, 2);
            Spawn("GasPipeStraight", 12, 1);
            var pumpVent = Spawn("GasVentPump", 15, 4);
            var upperPipe = Spawn("GasPipeStraight", 15, 3);
            Paint(upperPipe, "#990000");
            Spawn("GasPressurePump", 15, 2);
            var lowerPipe = Spawn("GasPipeStraight", 15, 1);
            Paint(lowerPipe, "#0055cc");
            var pumpScrubber = Spawn("GasVentScrubber", 15, 0);
            Server.System<SharedTransformSystem>().SetLocalRotation(pumpScrubber, Direction.North.ToAngle());
            var passiveVent = Spawn("GasPassiveVent", 18, 2);
            var passivePipe = Spawn("GasPipeStraight", 18, 1);
            Paint(passivePipe, "#990000");
            var manifoldVent = Spawn("GasVentPump", 21, 4);
            Spawn("GasPipeStraight", 21, 3);
            Spawn("GasPipeManifold", 21, 2);
            Spawn("GasPipeSensorWasteAlt1", 21, 1);

            var issues = new List<MapValidationIssue>();
            void Validate()
            {
                issues.Clear();
                Server.System<MapValidationSystem>().ValidatePipes(map.MapId, issues);
            }
            bool Has(EntityUid uid, MapValidationPipeIssue reason) =>
                issues.Any(i => i.Entity == SEntMan.GetNetEntity(uid) && i.PipeIssue == reason);

            Validate();
            Assert.That(Has(sensorVent, MapValidationPipeIssue.VentOnWaste), Is.True);
            Assert.That(Has(sensorScrubber, MapValidationPipeIssue.ScrubberOnDistribution), Is.True);
            Assert.That(Has(coloredVent, MapValidationPipeIssue.VentOnWaste), Is.True);
            Assert.That(Has(coloredScrubber, MapValidationPipeIssue.ScrubberOnDistribution), Is.True);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(unknownVent)), Is.False);
            Assert.That(Has(pumpVent, MapValidationPipeIssue.VentOnWaste), Is.True);
            Assert.That(Has(pumpScrubber, MapValidationPipeIssue.ScrubberOnDistribution), Is.True);
            Assert.That(Has(passiveVent, MapValidationPipeIssue.VentOnWaste), Is.True);
            Assert.That(Has(manifoldVent, MapValidationPipeIssue.VentOnWaste), Is.True);

            Paint(wastePipe, "#0055cc");
            Server.System<LabelSystem>().Label(wasteSensor, "Other network");
            Server.System<LabelSystem>().Label(distroSensor, "Waste loop");
            Validate();
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(sensorVent)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(sensorScrubber)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(coloredVent)), Is.False);

            Paint(distroSensor, "#0055cc");
            Validate();
            Assert.That(Has(sensorScrubber, MapValidationPipeIssue.MixedNetwork), Is.True);
        });
    }
}
