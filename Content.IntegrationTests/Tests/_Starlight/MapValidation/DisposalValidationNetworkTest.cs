// oheligs-mapping-tricks-start: exercise the disposal validation UI's Mapping-protected network contract.
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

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
            Assert.That(sections, Has.Count.EqualTo(4));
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
