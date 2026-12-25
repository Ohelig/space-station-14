// oheligs-mapping-tricks: fork-owned coverage for default and duplicate device names before map initialization.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.MapValidation;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Fax.Components;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.SurveillanceCamera;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
[TestOf(typeof(MapValidationSystem))]
public sealed class DeviceNameValidationTest : GameTest
{
    [Test]
    public async Task NamesUseTheDisplayedValueAndAreUniquePerKindAndGrid()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            for (var x = 0; x < 24; x++)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(other, other, new Vector2i(x, 0), map.Tile.Tile);
            }

            EntityUid Spawn(EntProtoId prototype, int x, EntityUid? grid = null) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid ?? map.Grid, x + 0.5f, 0.5f));

            var metadata = Server.System<MetaDataSystem>();
            var camera = Spawn("SurveillanceCameraEngineering", 0);
            metadata.SetEntityName(camera, "Renaming metadata does not rename its camera ID");
            var cameraNamed = Spawn("SurveillanceCameraEngineering", 20);
            var cameraDuplicate = Spawn("SurveillanceCameraSecurity", 21);
            var cameraUnique = Spawn("SurveillanceCameraEngineering", 22);
            void SetCameraName(EntityUid entity, string name) =>
                SEntMan.EventBus.RaiseLocalEvent(entity, new SurveillanceCameraSetupSetName(name)
                {
                    Actor = entity,
                    UiKey = SurveillanceCameraSetupUiKey.Camera,
                });
            SetCameraName(cameraNamed, "Bridge Camera");
            SetCameraName(cameraDuplicate, "bridge camera");
            SetCameraName(cameraUnique, "Cargo Camera");
            var airAlarm = Spawn("AirAlarm", 1);
            var apc = Spawn("APCBasic", 2);
            var substation = Spawn("SubstationBasic", 3);
            var smes = Spawn("SMESBasic", 4);
            var sensor = Spawn("AirSensor", 5);
            var duplicateSensor = Spawn("AirSensor", 23);
            var blankSensor = Spawn("AirSensor", 23);
            metadata.SetEntityName(blankSensor, " ");
            var pipeSensor = Spawn("GasPipeSensor", 6);
            var captain = Spawn("FaxMachineCaptain", 7);
            var cargo = Spawn("FaxMachineCargo", 8);
            var unknown = Spawn("FaxMachineBase", 9);
            var blank = Spawn("FaxMachineBase", 10);
            SEntMan.GetComponent<FaxMachineComponent>(blank).FaxName = "  ";
            var overrideFax = Spawn("FaxMachineBase", 11);
            SEntMan.GetComponent<FaxMachineComponent>(overrideFax).FaxName = " captain ";
            var foreignFax = Spawn("FaxMachineCaptain", 12, other);
            var otherKind = Spawn("AirAlarm", 13);
            metadata.SetEntityName(otherKind, "Captain");
            var firstAir = Spawn("AirAlarm", 14);
            var secondAir = Spawn("AirAlarm", 15);
            metadata.SetEntityName(firstAir, "  Engineering  ");
            metadata.SetEntityName(secondAir, "engineering");
            var uniqueAir = Spawn("AirAlarm", 16);
            metadata.SetEntityName(uniqueAir, "Bridge");
            var labelled = Spawn("GasPipeSensorDistribution", 17);
            var sameLabel = Spawn("GasPipeSensor", 18);
            Server.System<LabelSystem>().Label(sameLabel, Loc.GetString("gas-pipe-sensor-distribution-loop"));
            var emptyLabel = Spawn("GasPipeSensor", 19);
            Server.System<LabelSystem>().Label(emptyLabel, "");

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDeviceNames(map.MapId, false, issues);
            MapValidationNameIssue? Issue(EntityUid entity) =>
                issues.SingleOrDefault(i => i.Entity == SEntMan.GetNetEntity(entity))?.NameIssue;

            foreach (var entity in new[] { camera, apc, substation, smes, unknown })
                Assert.That(Issue(entity), Is.EqualTo(MapValidationNameIssue.Default), $"entity {entity}");
            Assert.That(Issue(airAlarm), Is.EqualTo(MapValidationNameIssue.Default));
            Assert.That(Issue(pipeSensor), Is.EqualTo(MapValidationNameIssue.Default));
            Assert.That(Issue(blank), Is.EqualTo(MapValidationNameIssue.Missing));
            Assert.That(Issue(emptyLabel), Is.EqualTo(MapValidationNameIssue.Missing));
            Assert.That(Issue(captain), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(overrideFax), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(firstAir), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(secondAir), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(cameraNamed), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(cameraDuplicate), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(labelled), Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(sameLabel), Is.EqualTo(MapValidationNameIssue.Duplicate));
            foreach (var entity in new[] { cargo, foreignFax, otherKind, uniqueAir, cameraUnique, sensor, duplicateSensor, blankSensor })
                Assert.That(Issue(entity), Is.Null, $"entity {entity}");
        });
    }

    [Test]
    public async Task HolopadNamesUseLabelsAndFallBackToEntityNames()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            for (var x = 0; x < 8; x++)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(other, other, new Vector2i(x, 0), map.Tile.Tile);
            }

            EntityUid Spawn(EntProtoId prototype, int x, EntityUid? grid = null) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid ?? map.Grid, x + 0.5f, 0.5f));

            var defaultPad = Spawn("Holopad", 0);
            var defaultAgain = Spawn("Holopad", 1);
            var labelled = Spawn("HolopadGeneralTools", 2);
            var duplicate = Spawn("Holopad", 3);
            Server.System<LabelSystem>().Label(duplicate, $" {Loc.GetString("holopad-general-tools").ToUpperInvariant()} ");
            var unique = Spawn("HolopadGeneralCryosleep", 4);
            var emptyLabel = Spawn("Holopad", 5);
            Server.System<MetaDataSystem>().SetEntityName(emptyLabel, "Unique pad");
            Server.System<LabelSystem>().Label(emptyLabel, "");
            var blank = Spawn("Holopad", 6);
            Server.System<MetaDataSystem>().SetEntityName(blank, " ");
            var foreign = Spawn("HolopadGeneralTools", 2, other);

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDeviceNames(map.MapId, false, issues);
            MapValidationIssue? Issue(EntityUid entity) =>
                issues.SingleOrDefault(i => i.Entity == SEntMan.GetNetEntity(entity));

            Assert.That(Issue(defaultPad)?.NameIssue, Is.EqualTo(MapValidationNameIssue.DefaultAndDuplicate));
            Assert.That(Issue(defaultAgain)?.NameIssue, Is.EqualTo(MapValidationNameIssue.DefaultAndDuplicate));
            Assert.That(Issue(labelled)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(labelled)?.Detail, Is.EqualTo(Loc.GetString("holopad-general-tools")));
            Assert.That(Issue(duplicate)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(blank)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Missing));
            Assert.That(Issue(unique), Is.Null);
            Assert.That(Issue(emptyLabel), Is.Null);
            Assert.That(Issue(foreign), Is.Null);
        });
    }

    [Test]
    public async Task FireAlarmNamesAreValidatedPerGridAndDeviceKind()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var other = maps.CreateGridEntity(map.MapId);
            for (var x = 0; x < 6; x++)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
                maps.SetTile(other, other, new Vector2i(x, 0), map.Tile.Tile);
            }

            EntityUid Spawn(EntProtoId prototype, int x, EntityUid? grid = null) =>
                SEntMan.SpawnAttachedTo(prototype, new EntityCoordinates(grid ?? map.Grid, x + 0.5f, 0.5f));

            var metadata = Server.System<MetaDataSystem>();
            var defaultAlarm = Spawn("FireAlarm", 0);
            var blank = Spawn("FireAlarm", 1);
            metadata.SetEntityName(blank, "  ");
            var first = Spawn("FireAlarm", 2);
            var second = Spawn("FireAlarm", 3);
            metadata.SetEntityName(first, " Engineering ");
            metadata.SetEntityName(second, "engineering");
            var unique = Spawn("FireAlarm", 4);
            metadata.SetEntityName(unique, "Bridge");
            var airAlarm = Spawn("AirAlarm", 5);
            metadata.SetEntityName(airAlarm, "Bridge");
            var foreign = Spawn("FireAlarm", 2, other);
            metadata.SetEntityName(foreign, "Engineering");

            var issues = new List<MapValidationIssue>();
            Server.System<MapValidationSystem>().ValidateDeviceNames(map.MapId, false, issues);
            MapValidationIssue? Issue(EntityUid entity) =>
                issues.SingleOrDefault(i => i.Entity == SEntMan.GetNetEntity(entity));

            Assert.That(Issue(defaultAlarm)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Default));
            Assert.That(Issue(blank)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Missing));
            Assert.That(Issue(first)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(first)?.Detail, Is.EqualTo("Engineering"));
            Assert.That(Issue(second)?.NameIssue, Is.EqualTo(MapValidationNameIssue.Duplicate));
            Assert.That(Issue(unique), Is.Null);
            Assert.That(Issue(airAlarm), Is.Null);
            Assert.That(Issue(foreign), Is.Null);
        });
    }

    [Test]
    public async Task SmesBankRequiresMatchingInputAndOutputNetworks()
    {
        var map = await Pair.CreateTestMap(false);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 12; x++)
            for (var y = 0; y <= 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(EntProtoId prototype, int x, int y)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                var xform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!xform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, xform));
                return entity;
            }

            var first = Spawn("SMESBasic", 0, 0);
            var second = Spawn("SMESBasic", 4, 0);
            var third = Spawn("SMESBasic", 8, 0);
            EntityUid splitCable = default;
            for (var x = 0; x <= 8; x++)
            {
                var cable = Spawn("CableHV", x, 0);
                if (x == 2)
                    splitCable = cable;
            }
            foreach (var x in new[] { 0, 4, 8 })
            {
                var terminal = Spawn("CableTerminal", x, 1);
                Server.System<SharedTransformSystem>().SetLocalRotation(terminal, Direction.South.ToAngle());
            }
            Spawn("CableHV", 0, 1);
            Spawn("CableHV", 4, 1);
            for (var x = 0; x <= 4; x++)
                Spawn("CableHV", x, 2);

            var validation = Server.System<MapValidationSystem>();
            var issues = new List<MapValidationIssue>();
            validation.ValidateDeviceNames(map.MapId, false, issues);
            foreach (var entity in new[] { first, second, third })
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(entity)).NameIssue,
                    Is.EqualTo(MapValidationNameIssue.DefaultAndDuplicate));

            issues.Clear();
            validation.ValidateDeviceNames(map.MapId, true, issues);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(first)), Is.False);
            Assert.That(issues.Any(i => i.Entity == SEntMan.GetNetEntity(second)), Is.False);
            Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(third)).NameIssue,
                Is.EqualTo(MapValidationNameIssue.Default));

            SEntMan.DeleteEntity(splitCable);
            var disconnected1 = Spawn("SMESBasic", 10, 0);
            var disconnected2 = Spawn("SMESBasic", 12, 0);
            issues.Clear();
            validation.ValidateDeviceNames(map.MapId, true, issues);
            foreach (var entity in new[] { first, second, third, disconnected1, disconnected2 })
                Assert.That(issues.Single(i => i.Entity == SEntMan.GetNetEntity(entity)).NameIssue,
                    Is.EqualTo(MapValidationNameIssue.DefaultAndDuplicate));
        });
    }
}
