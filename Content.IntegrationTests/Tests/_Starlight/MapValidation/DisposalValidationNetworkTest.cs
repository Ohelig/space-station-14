// oheligs-mapping-tricks-start: exercise the disposal validation UI's Mapping-protected network contract.
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class DisposalValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task GridReportAndTeleportRequireCurrentAuthorizedTargets()
    {
        var map = await Pair.CreateTestMap();
        var session = Pair.Player!;
        EntityUid actor = default;
        NetEntity grid = default;
        NetEntity otherGrid = default;
        var destination = new Vector2i(2, 0);
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().DeAdmin(session);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            SEntMan.SpawnAttachedTo("DisposalTrunk", maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            SEntMan.SpawnAttachedTo("DisposalUnit", maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            SEntMan.SpawnAttachedTo("DisposalTrunk", maps.GridTileToLocal(map.Grid, map.Grid.Comp, destination));
            actor = SEntMan.SpawnEntity("AdminObserver", maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(1, 0)));
            Assert.That(Server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
            grid = SEntMan.GetNetEntity(map.Grid);
            maps.CreateMap(out var otherMap);
            var foreign = maps.CreateGridEntity(otherMap);
            otherGrid = SEntMan.GetNetEntity(foreign);
        });

        DisposalGridsEvent? grids = null;
        DisposalValidationResultEvent? result = null;
        DisposalValidationPanel panel = default!;
        await Client.WaitAssertion(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.DisposalGridsReceived += ev => grids = ev;
            system.DisposalResultsReceived += ev => result = ev;
            panel = new DisposalValidationPanel(system);
        });
        await Pair.RunTicksSync(10);
        Assert.That(grids?.Status, Is.EqualTo(MapValidationStatus.Denied));

        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(session));
        await Client.WaitPost(() => panel.Refresh());
        await Pair.RunTicksSync(10);
        Assert.That(grids?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(grids!.Grids.Any(g => g.Entity == grid), Is.True);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result!.Lines.Any(line => line.Tiles.Contains(destination)), Is.True);
        await Client.WaitAssertion(() =>
            Assert.That(FindControls<Button>(panel).Single(button => button.Text == "Verify disposals").Disabled, Is.False));

        await Client.WaitPost(() => Client.System<MapValidationSystem>().VerifyDisposals(otherGrid));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.InvalidGrid));

        await Client.WaitPost(() => Client.System<MapValidationSystem>().VerifyDisposals(grid));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result!.Lines.Any(line => line.Tiles.Contains(destination)), Is.True);
        Assert.That(result.Lines.Any(line => line.Text.Contains("does not reach disposals")), Is.True);
        await Client.WaitAssertion(() =>
        {
            Assert.That(FindControls<RichTextLabel>(panel).Any(label => label.GetMessage()?.Contains("does not reach disposals") == true),
                Is.True);
            Assert.That(FindControls<Button>(panel).Any(button => button.Text == "Go to (2, 0)"), Is.True);
        });

        await Client.WaitPost(() => Client.System<MapValidationSystem>().TeleportDisposal(grid, new Vector2i(1, 0)));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));

        await Client.WaitPost(() => Client.System<MapValidationSystem>().TeleportDisposal(grid, destination));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(destination));
        });

        await Client.WaitPost(() => Client.System<MapValidationSystem>().VerifyDisposals(otherGrid));
        await Pair.RunTicksSync(10);
        await Client.WaitPost(() => Client.System<MapValidationSystem>().TeleportDisposal(grid, destination));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));

        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(session));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().VerifyDisposals(grid));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Denied));
        await Client.WaitPost(panel.Shutdown);
    }

    [Test]
    public async Task DisposalValidationRunsOnOpenAndFiltersAllToilets()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(string prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            Spawn("DisposalTrunk", 0);
            Spawn("ToiletEmpty", 0);
            Spawn("DisposalTrunk", 1);
            Spawn("ToiletGoldenDirtyWater", 1);
            Spawn("DisposalUnit", 2);
            Spawn("DisposalTrunk", 3);
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("AdminObserver", 4)), Is.True);
        });

        DisposalValidationResultEvent? result = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.DisposalResultsReceived += ev => result = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result!.Lines.Count(line => line.Text.Contains("does not reach disposals")), Is.EqualTo(3));
        Assert.That(result.Lines.Any(line => line.Text.Contains("Checked 3 disposal units")), Is.True);

        Collapsible section = default!;
        CheckBox ignoreToilets = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Disposal network verification");
            ignoreToilets = FindControls<CheckBox>(section).Single(c => c.Text == "Ignore toilets");
            Assert.That(ignoreToilets.Pressed, Is.False);
        });
        await ClickControl(section.Heading!);
        Button firstTarget = default!;
        Button secondTarget = default!;
        PanelContainer firstTargetRow = default!;
        PanelContainer secondTargetRow = default!;
        await Client.WaitAssertion(() =>
        {
            firstTarget = FindControls<Button>(section).First(b => b.Text == "Go to (0, 0)");
            secondTarget = FindControls<Button>(section).First(b => b.Text == "Go to (1, 0)");
            firstTargetRow = (PanelContainer) firstTarget.Parent!.Parent!.Parent!;
            secondTargetRow = (PanelContainer) secondTarget.Parent!.Parent!.Parent!;
        });
        await ClickControl(firstTarget);
        await Client.WaitAssertion(() =>
        {
            Assert.That(((StyleBoxFlat) firstTargetRow.PanelOverride!).BackgroundColor, Is.Not.EqualTo(Color.Transparent));
            Assert.That(firstTarget.Modulate, Is.Not.EqualTo(Color.White));
        });
        await ClickControl(secondTarget);
        await Client.WaitAssertion(() =>
        {
            Assert.That(((StyleBoxFlat) firstTargetRow.PanelOverride!).BackgroundColor, Is.EqualTo(Color.Transparent));
            Assert.That(((StyleBoxFlat) secondTargetRow.PanelOverride!).BackgroundColor, Is.Not.EqualTo(Color.Transparent));
            Assert.That(firstTarget.Modulate, Is.EqualTo(Color.White));
        });
        await ClickControl(FindControls<Button>(section).Single(b => b.Text == "Verify disposals"));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            secondTarget = FindControls<Button>(section).First(b => b.Text == "Go to (1, 0)");
            secondTargetRow = (PanelContainer) secondTarget.Parent!.Parent!.Parent!;
            Assert.That(((StyleBoxFlat) secondTargetRow.PanelOverride!).BackgroundColor, Is.Not.EqualTo(Color.Transparent));
            Assert.That(secondTarget.Modulate, Is.Not.EqualTo(Color.White));
        });
        await ClickControl(ignoreToilets);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Lines.Any(line => line.IsError), Is.False);
        Assert.That(result.Lines.Count(line => line.Text.Contains("does not reach disposals")), Is.EqualTo(1));
        Assert.That(result.Lines.Single(line => line.Text.Contains("does not reach disposals")).Tiles,
            Does.Contain(new Vector2i(2, 0)));
        Assert.That(result.Lines.Any(line => line.Text.Contains("Checked 1 disposal units")), Is.True);

        await ClickControl(ignoreToilets);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Lines.Count(line => line.Text.Contains("does not reach disposals")), Is.EqualTo(3));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task StructureTilesAndWindowContentsAreValidatedAndNavigable()
    {
        var map = await Pair.CreateTestMap();
        EntityUid actor = default;
        NetEntity wall = default;
        NetEntity diagonalWall = default;
        NetEntity goodDoor = default;
        NetEntity badDoor = default;
        NetEntity badWindow = default;
        NetEntity occupiedWindow = default;
        NetEntity allowedWindow = default;
        NetEntity directionalWindow = default;
        NetEntity diagonalWindow = default;
        NetEntity brassWindow = default;
        NetEntity diagonalBarWindow = default;
        NetEntity noGrilleWindow = default;
        NetEntity wrongTileWindow = default;
        NetEntity foreignWall = default;
        NetEntity shutter = default;
        NetEntity curtain = default;
        NetEntity windoor = default;
        NetEntity secureWindoor = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            var definitions = Server.ResolveDependency<ITileDefinitionManager>();
            var plating = new Tile(definitions["Plating"].TileId);
            var dark = new Tile(definitions["FloorTechMaintDark"].TileId);
            for (var x = 0; x <= 17; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), plating);
            foreach (var x in new[] { 1, 2, 3, 5, 9, 10, 15, 17 })
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), dark);

            EntityUid Spawn(string prototype, int x, bool anchor = true)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
                var xform = SEntMan.GetComponent<TransformComponent>(entity);
                if (anchor && !xform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, xform));
                return entity;
            }

            Spawn("WallSolid", 0);
            wall = SEntMan.GetNetEntity(Spawn("WallSolid", 1));
            diagonalWall = SEntMan.GetNetEntity(Spawn("WallSolidDiagonal", 2));
            goodDoor = SEntMan.GetNetEntity(Spawn("Airlock", 3));
            badDoor = SEntMan.GetNetEntity(Spawn("Airlock", 4));
            badWindow = SEntMan.GetNetEntity(Spawn("Window", 5));
            Spawn("Window", 6);
            Spawn("Grille", 6);
            occupiedWindow = SEntMan.GetNetEntity(Spawn("Window", 7));
            Spawn("Grille", 7);
            Spawn("WallSolid", 7);
            var wrench = Spawn("Wrench", 7, false);
            Server.System<SharedPhysicsSystem>().SetCanCollide(wrench, false);
            allowedWindow = SEntMan.GetNetEntity(Spawn("ReinforcedWindow", 8));
            Spawn("Grille", 8);
            Spawn("DisposalPipe", 8);
            Spawn("GasPipeHalf", 8);
            Spawn("CableHV", 8);
            Spawn("AirAlarm", 8);
            Spawn("FireAlarm", 8);
            shutter = SEntMan.GetNetEntity(Spawn("ShuttersNormal", 8));
            curtain = SEntMan.GetNetEntity(Spawn("CurtainsBlack", 8));
            directionalWindow = SEntMan.GetNetEntity(Spawn("WindowDirectional", 9));
            diagonalWindow = SEntMan.GetNetEntity(Spawn("WindowDiagonal", 10));
            brassWindow = SEntMan.GetNetEntity(Spawn("WindowBrassDirectional", 11));
            diagonalBarWindow = SEntMan.GetNetEntity(Spawn("BarWindowDiagonal", 12));
            noGrilleWindow = SEntMan.GetNetEntity(Spawn("Window", 13));
            wrongTileWindow = SEntMan.GetNetEntity(Spawn("Window", 15));
            Spawn("Grille", 15);
            windoor = SEntMan.GetNetEntity(Spawn("Windoor", 16));
            secureWindoor = SEntMan.GetNetEntity(Spawn("PlasmaWindoorSecureArmoryLocked", 17));
            actor = Spawn("AdminObserver", 14, false);
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor), Is.True);
            maps.CreateMap(out var foreignMap);
            var foreignGrid = maps.CreateGridEntity(foreignMap);
            maps.SetTile(foreignGrid, foreignGrid, Vector2i.Zero, plating);
            foreignWall = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("WallSolid",
                maps.GridTileToLocal(foreignGrid, foreignGrid, Vector2i.Zero)));
        });

        MapValidationResultEvent? result = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.ResultsReceived += ev => result = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.WallTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { wall }));
        Assert.That(result.Issues.Any(i => i.Entity == diagonalWall && i.Kind == MapValidationIssueKind.WallTile), Is.False);
        Assert.That(result.Issues.Where(i => i.Kind == MapValidationIssueKind.DoorTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { badDoor }));
        Assert.That(result.Issues.Any(i => i.Kind == MapValidationIssueKind.DoorTile && (i.Entity == shutter || i.Entity == curtain)),
            Is.False);
        Assert.That(result.Issues.Any(i => i.Kind == MapValidationIssueKind.DoorTile &&
            (i.Entity == windoor || i.Entity == secureWindoor)), Is.False);
        var windowIssue = result.Issues.Single(i => i.Entity == badWindow && i.Kind == MapValidationIssueKind.WindowTile);
        Assert.That(windowIssue.WrongTile && windowIssue.MissingGrille, Is.True);
        windowIssue = result.Issues.Single(i => i.Entity == noGrilleWindow && i.Kind == MapValidationIssueKind.WindowTile);
        Assert.That(windowIssue.WrongTile, Is.False);
        Assert.That(windowIssue.MissingGrille, Is.True);
        windowIssue = result.Issues.Single(i => i.Entity == wrongTileWindow && i.Kind == MapValidationIssueKind.WindowTile);
        Assert.That(windowIssue.WrongTile, Is.True);
        Assert.That(windowIssue.MissingGrille, Is.False);
        var occupants = result.Issues.Where(i => i.Entity == occupiedWindow && i.Kind == MapValidationIssueKind.WindowEntity).ToList();
        Assert.That(occupants.Count, Is.EqualTo(2), string.Join(", ", occupants.Select(i => i.Detail)));
        Assert.That(occupants.Any(i => i.Detail.Contains("wall")), Is.True);
        Assert.That(occupants.Any(i => i.Detail.Contains("wrench")), Is.True);
        Assert.That(result.Issues.Any(i => (i.Entity == allowedWindow || i.Entity == directionalWindow || i.Entity == diagonalWindow ||
                                           i.Entity == brassWindow || i.Entity == diagonalBarWindow) &&
            i.Kind is MapValidationIssueKind.WindowTile or MapValidationIssueKind.WindowEntity), Is.False,
            string.Join(", ", result.Issues.Where(i => i.Kind is MapValidationIssueKind.WindowTile or MapValidationIssueKind.WindowEntity)
                .Select(i => $"{i.Name} at {i.X}: {i.Detail}")));

        foreach (var (target, x) in new[] { (wall, 1), (badDoor, 4), (badWindow, 5), (occupiedWindow, 7) })
        {
            await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(target));
            await Pair.RunTicksSync(3);
            await Server.WaitAssertion(() =>
            {
                var xform = SEntMan.GetComponent<TransformComponent>(actor);
                Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                    Is.EqualTo(new Vector2i(x, 0)));
            });
        }

        Collapsible doorSection = default!;
        OptionButton tileSelector = default!;
        await Client.WaitAssertion(() =>
        {
            doorSection = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Tiles Under Doors (1)");
            tileSelector = FindControls<OptionButton>(doorSection).Single();
            Assert.That(tileSelector.Filterable, Is.True);
        });
        await ClickControl(doorSection.Heading!);
        await ClickControl(tileSelector);
        Button platingOption = default!;
        await Client.WaitAssertion(() =>
        {
            FindControls<LineEdit>(tileSelector.OptionsScroll).Single().SetText("(Plating)", true);
            platingOption = FindControls<Button>(tileSelector.OptionsScroll).Single(b => b.Text.EndsWith("(Plating)"));
            Assert.That(platingOption.Visible, Is.True);
            Assert.That(FindControls<Button>(tileSelector.OptionsScroll).Count(b => b.Visible), Is.EqualTo(1));
        });
        await Pair.RunTicksSync(3);
        await ClickControl(platingOption);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DoorTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { goodDoor }));
        Assert.That(result.Issues.Any(i => i.Kind == MapValidationIssueKind.DoorTile &&
            (i.Entity == windoor || i.Entity == secureWindoor)), Is.False);
        Assert.That(result.Issues.Any(i => i.Entity == occupiedWindow && i.Kind == MapValidationIssueKind.WindowEntity &&
            i.Detail == "admin observer"), Is.True);
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(foreignWall));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, true, doorTile: "NotATile"));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Status, Is.EqualTo(MapValidationStatus.InvalidTile));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task AirlockOptionAndSensorWarningsReachClientAndTeleport()
    {
        var map = await Pair.CreateTestMap();
        var session = Pair.Player!;
        EntityUid actor = default;
        EntityUid sensorUid = default;
        NetEntity sensor = default;
        NetEntity external = default;
        NetEntity firstAlarm = default;
        NetEntity secondAlarm = default;
        NetEntity fireAlarm = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(session);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 6; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(string prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));

            var door = Spawn("AirlockExternal", 0);
            var sensorEntity = Spawn("AirSensor", 1);
            sensorUid = sensorEntity;
            var firstAir = Spawn("AirAlarm", 2);
            var secondAir = Spawn("AirAlarm", 3);
            var fire = Spawn("FireAlarm", 5);
            Server.System<DeviceListSystem>().UpdateDeviceList(firstAir, [sensorEntity]);
            Server.System<DeviceListSystem>().UpdateDeviceList(secondAir, [sensorEntity]);
            Server.System<DeviceListSystem>().UpdateDeviceList(fire, [sensorEntity]);
            actor = Spawn("AdminObserver", 4);
            Assert.That(Server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
            sensor = SEntMan.GetNetEntity(sensorEntity);
            external = SEntMan.GetNetEntity(door);
            firstAlarm = SEntMan.GetNetEntity(firstAir);
            secondAlarm = SEntMan.GetNetEntity(secondAir);
            fireAlarm = SEntMan.GetNetEntity(fire);
        });

        MapValidationResultEvent? result = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.ResultsReceived += ev => result = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result!.Issues.Any(i => i.Entity == sensor && i.Kind == MapValidationIssueKind.ExcessAlarmLinks), Is.True);
        var sensorIssue = result.Issues.Single(i => i.Entity == sensor && i.Kind == MapValidationIssueKind.ExcessAlarmLinks);
        Assert.That(sensorIssue.LinkedAlarms.Select(link => link.Entity), Is.EquivalentTo(new[] { firstAlarm, secondAlarm, fireAlarm }));
        Assert.That(sensorIssue.LinkedAlarms.Select(link => link.Tile), Is.EquivalentTo(new Vector2i?[]
        {
            new Vector2i(2, 0), new Vector2i(3, 0), new Vector2i(5, 0),
        }));
        Assert.That(result.Issues.Any(i => i.Entity == external && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.False);
        Collapsible excessive = default!;
        Collapsible disposal = default!;
        await Client.WaitAssertion(() =>
        {
            Assert.That(FindControls<CheckBox>(window).Single(c => c.Text == "Ignore requirement for firelocks on external airlocks").Pressed,
                Is.True);
            Assert.That(FindControls<RichTextLabel>(window).Any(label => label.GetMessage()?.Contains("air alarms: 2 (max 1)") == true),
                Is.True);
            var sections = FindControls<Collapsible>(window).ToList();
            Assert.That(sections, Has.Count.EqualTo(13));
            Assert.That(sections.All(section => !section.BodyVisible), Is.True);
            excessive = sections.Single(section => ((CollapsibleHeading) section.Heading!).Title == "Potentially excessive alarm links (1)");
            disposal = sections.Single(section => ((CollapsibleHeading) section.Heading!).Title == "Disposal network verification");
            Assert.That(FindControls<RichTextLabel>(excessive).Count(label => label.GetMessage()?.Contains("Linked air alarm:") == true),
                Is.EqualTo(2));
            Assert.That(FindControls<RichTextLabel>(excessive).Count(label => label.GetMessage()?.Contains("Linked fire alarm:") == true),
                Is.EqualTo(1));
            Assert.That(FindControls<Button>(excessive).Count(button => button.Text == "Teleport"), Is.EqualTo(4));
        });

        await ClickControl(excessive.Heading!);
        await Client.WaitAssertion(() =>
        {
            Assert.That(excessive.BodyVisible, Is.True);
            Assert.That(disposal.BodyVisible, Is.False);
        });
        await ClickControl(disposal.Heading!);
        await Client.WaitAssertion(() =>
        {
            Assert.That(excessive.BodyVisible, Is.True);
            Assert.That(disposal.BodyVisible, Is.True);
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, false));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == external && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.True);
        Button alarmButton = default!;
        await Client.WaitAssertion(() =>
        {
            Assert.That(excessive.BodyVisible, Is.True);
            Assert.That(disposal.BodyVisible, Is.True);
            var alarmLabel = FindControls<RichTextLabel>(excessive)
                .Single(label => label.GetMessage()?.Contains(firstAlarm.ToString()) == true);
            alarmButton = alarmLabel.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(alarmButton);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });

        PanelContainer firstLinkedRow = default!;
        PanelContainer secondLinkedRow = default!;
        await Client.WaitAssertion(() =>
        {
            var firstLabel = FindControls<RichTextLabel>(excessive)
                .Single(item => item.GetMessage()?.Contains(firstAlarm.ToString()) == true);
            firstLinkedRow = (PanelContainer) firstLabel.Parent!.Parent!;
            var secondLabel = FindControls<RichTextLabel>(excessive)
                .Single(item => item.GetMessage()?.Contains(secondAlarm.ToString()) == true);
            secondLinkedRow = (PanelContainer) secondLabel.Parent!.Parent!;
            alarmButton = secondLabel.Parent.Children.OfType<Button>().Single();
            Assert.That(((StyleBoxFlat) firstLinkedRow.PanelOverride!).BackgroundColor, Is.Not.EqualTo(Color.Transparent));
        });
        await ClickControl(alarmButton);
        await Client.WaitAssertion(() =>
        {
            Assert.That(((StyleBoxFlat) firstLinkedRow.PanelOverride!).BackgroundColor, Is.EqualTo(Color.Transparent));
            Assert.That(((StyleBoxFlat) secondLinkedRow.PanelOverride!).BackgroundColor, Is.Not.EqualTo(Color.Transparent));
        });

        await Server.WaitPost(() =>
        {
            var lists = Server.System<DeviceListSystem>();
            lists.UpdateDeviceList(SEntMan.GetEntity(firstAlarm), []);
            lists.UpdateDeviceList(SEntMan.GetEntity(secondAlarm), []);
            lists.UpdateDeviceList(SEntMan.GetEntity(fireAlarm), []);
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, false));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == sensor && i.Kind == MapValidationIssueKind.Alarm &&
                                            i.AirAlarms == 0 && !i.UnlinkedAlarm), Is.True);
        foreach (var alarm in new[] { firstAlarm, secondAlarm, fireAlarm })
            Assert.That(result.Issues.Any(i => i.Entity == alarm && i.UnlinkedAlarm), Is.True);
        Collapsible missing = default!;
        await Client.WaitAssertion(() =>
        {
            missing = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Alarm links (4)");
            Assert.That(FindControls<RichTextLabel>(missing).Count(l => l.GetMessage()?.Contains("no linked devices") == true),
                Is.EqualTo(3));
            Assert.That(FindControls<RichTextLabel>(missing).Any(l => l.GetMessage()?.Contains("air alarms: 0") == true), Is.True);
        });
        await ClickControl(missing.Heading!);
        await Client.WaitAssertion(() =>
        {
            var label = FindControls<RichTextLabel>(missing)
                .Single(l => l.GetMessage()?.Contains("fire alarm") == true && l.GetMessage()?.Contains("no linked devices") == true);
            alarmButton = label.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(alarmButton);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(5, 0)));
        });
        await Server.WaitPost(() =>
        {
            var lists = Server.System<DeviceListSystem>();
            lists.UpdateDeviceList(SEntMan.GetEntity(firstAlarm), [sensorUid]);
            lists.UpdateDeviceList(SEntMan.GetEntity(secondAlarm), [sensorUid]);
            lists.UpdateDeviceList(SEntMan.GetEntity(fireAlarm), [sensorUid]);
        });

        NetEntity mapAlarm = default;
        NetEntity foreignAlarm = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var onMap = SEntMan.SpawnEntity("AirAlarm", new MapCoordinates(new Vector2(50, 0), map.MapId));
            Assert.That(SEntMan.GetComponent<TransformComponent>(onMap).GridUid, Is.Null);
            Server.System<DeviceListSystem>().UpdateDeviceList(onMap, [sensorUid]);
            mapAlarm = SEntMan.GetNetEntity(onMap);
            maps.CreateMap(out var foreignMap);
            foreignAlarm = SEntMan.GetNetEntity(SEntMan.SpawnEntity("AirAlarm", new MapCoordinates(Vector2.Zero, foreignMap)));
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, false));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Single(i => i.Entity == sensor && i.Kind == MapValidationIssueKind.ExcessAlarmLinks)
            .LinkedAlarms.Single(link => link.Entity == mapAlarm).Grid, Is.Null);
        await Client.WaitAssertion(() =>
        {
            var label = FindControls<RichTextLabel>(excessive)
                .Single(item => item.GetMessage()?.Contains(mapAlarm.ToString()) == true);
            Assert.That(label.GetMessage(), Does.Contain("no grid"));
            alarmButton = label.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(alarmButton);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(xform.MapID, Is.EqualTo(map.MapId));
            Assert.That(xform.GridUid, Is.Null);
            Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(xform), Is.EqualTo(new Vector2(50, 0)));
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(foreignAlarm));
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task AirlockFilterCheckboxesRefreshValidation()
    {
        var map = await Pair.CreateTestMap();
        NetEntity basic = default;
        NetEntity highSecurity = default;
        NetEntity styled = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 4; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(string prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            basic = SEntMan.GetNetEntity(Spawn("Airlock", 0));
            highSecurity = SEntMan.GetNetEntity(Spawn("HighSecDoor", 1));
            styled = SEntMan.GetNetEntity(Spawn("AirlockEngineering", 2));
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("AdminObserver", 3)), Is.True);
        });

        MapValidationResultEvent? result = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.ResultsReceived += ev => result = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.AirlockFirelock).Select(i => i.Entity),
            Is.EquivalentTo(new[] { basic, highSecurity, styled }));

        Collapsible section = default!;
        CheckBox basicOption = default!;
        CheckBox maintenanceOption = default!;
        CheckBox highSecurityOption = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Airlocks Without Firelocks (3)");
            basicOption = FindControls<CheckBox>(section).Single(c => c.Text == "Ignore basic airlocks and glass airlocks");
            maintenanceOption = FindControls<CheckBox>(section)
                .Single(c => c.Text == "Ignore firelock requirement between maintenance areas");
            highSecurityOption = FindControls<CheckBox>(section).Single(c => c.Text == "Ignore high-security doors");
            Assert.That(basicOption.Pressed || maintenanceOption.Pressed || highSecurityOption.Pressed, Is.False);
        });
        await ClickControl(section.Heading!);
        await ClickControl(basicOption);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == basic && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.False);
        Assert.That(result.Issues.Any(i => i.Entity == highSecurity && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.True);

        await ClickControl(highSecurityOption);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == highSecurity && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.False);
        Assert.That(result.Issues.Any(i => i.Entity == styled && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.True);

        result = null;
        await ClickControl(maintenanceOption);
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        await Client.WaitAssertion(() => Assert.That(maintenanceOption.Pressed, Is.True));
        await ClickControl(basicOption);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == basic && i.Kind == MapValidationIssueKind.AirlockFirelock), Is.True);
        await Client.WaitPost(window.Close);
    }

    private async Task ClickControl(Control control)
    {
        var position = new ScreenCoordinates(control.GlobalPixelPosition + control.PixelSize / 2, control.Window?.Id ?? default);
        var relative = position.Position / control.UIScale - control.GlobalPosition;
        var relativePixels = position.Position - control.GlobalPixelPosition;
        await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(
            EngineKeyFunctions.UIClick, BoundKeyState.Down, position, default, relative, relativePixels));
        await Pair.RunTicksSync(1);
        await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(
            EngineKeyFunctions.UIClick, BoundKeyState.Up, position, default, relative, relativePixels));
        await Pair.RunTicksSync(1);
    }

    private static IEnumerable<T> FindControls<T>(Control control) where T : Control
    {
        if (control is T match)
            yield return match;
        foreach (var child in control.Children)
        foreach (var descendant in FindControls<T>(child))
            yield return descendant;
    }
}
// oheligs-mapping-tricks-end
