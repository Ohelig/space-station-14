// oheligs-mapping-tricks: fork-owned network and UI coverage for atmosphere device validation.
#nullable enable
using System.Collections.Generic;
using System.Linq;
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
public sealed class AtmosDeviceValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task FreezerAndAutoModeWarningsReachPanelAndLinkedAlarmTeleports()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity vent = default;
        NetEntity sensor = default;
        NetEntity alarm = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 6; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            EntityUid Spawn(string proto, int x) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            Spawn("AtmosFixFreezerMarker", 2);
            vent = SEntMan.GetNetEntity(Spawn("GasVentPump", 2));
            var sensorUid = Spawn("AirSensorFreezer", 4);
            sensor = SEntMan.GetNetEntity(sensorUid);
            var alarmUid = Spawn("AirAlarm", 6);
            alarm = SEntMan.GetNetEntity(alarmUid);
            Server.System<DeviceListSystem>().UpdateDeviceList(alarmUid, [sensorUid]);
            actor = Spawn("AdminObserver", 0);
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor), Is.True);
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
        Assert.That(result?.Issues.Any(i => i.Entity == vent && i.PipeIssue == MapValidationPipeIssue.WrongFreezerVariant), Is.True);
        var special = result!.Issues.Single(i => i.Entity == sensor &&
            i.AlarmIssue == MapValidationAlarmIssue.AutoModeSpecialDevice);
        Assert.That(special.LinkedAlarms.Single().Entity, Is.EqualTo(alarm));

        Collapsible alarms = default!;
        Collapsible pipes = default!;
        Button ventTeleport = default!;
        Button alarmTeleport = default!;
        await Client.WaitAssertion(() =>
        {
            pipes = FindControls<Collapsible>(window).Single(c =>
                ((CollapsibleHeading) c.Heading!).Title.StartsWith("Pipes test ("));
            var freezer = FindControls<RichTextLabel>(pipes).Single(l =>
                l.GetMessage()?.Contains("use the freezer variant") == true);
            ventTeleport = freezer.Parent!.Children.OfType<Button>().Single(b => b.Text == "Teleport");
            alarms = FindControls<Collapsible>(window).Single(c =>
                ((CollapsibleHeading) c.Heading!).Title.StartsWith("Alarm links ("));
            Assert.That(FindControls<RichTextLabel>(alarms).Any(l =>
                l.GetMessage()?.Contains("linked air alarm has auto mode enabled") == true), Is.True);
            var linked = FindControls<RichTextLabel>(alarms).Single(l =>
                l.GetMessage()?.Contains("Linked air alarm:") == true);
            alarmTeleport = linked.Parent!.Children.OfType<Button>().Single(b => b.Text == "Teleport");
        });
        await ClickControl(pipes.Heading!);
        await ClickControl(ventTeleport);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });
        await ClickControl(alarms.Heading!);
        await ClickControl(alarmTeleport);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(6, 0)));
        });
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
