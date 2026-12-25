// oheligs-mapping-tricks: fork-owned network and UI coverage for map device name validation.
using System.Collections.Generic;
using System.Linq;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class DeviceNameValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task DeviceNamesRefreshBankOptionAndAllowAuthorizedTeleport()
    {
        var map = await Pair.CreateTestMap();
        var session = Pair.Player!;
        EntityUid actor = default;
        NetEntity first = default;
        NetEntity second = default;
        NetEntity fax = default;
        NetEntity foreign = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(session);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 6; x++)
            for (var y = 0; y <= 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            EntityUid Spawn(string prototype, int x, int y)
            {
                var entity = SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                var transform = SEntMan.GetComponent<TransformComponent>(entity);
                if (!transform.Anchored)
                    Server.System<SharedTransformSystem>().AnchorEntity((entity, transform));
                return entity;
            }

            first = SEntMan.GetNetEntity(Spawn("SMESBasic", 0, 0));
            second = SEntMan.GetNetEntity(Spawn("SMESBasic", 4, 0));
            for (var x = 0; x <= 4; x++)
            {
                Spawn("CableHV", x, 0);
                Spawn("CableHV", x, 2);
            }
            foreach (var x in new[] { 0, 4 })
            {
                var terminal = Spawn("CableTerminal", x, 1);
                Server.System<SharedTransformSystem>().SetLocalRotation(terminal, Direction.South.ToAngle());
                Spawn("CableHV", x, 1);
            }
            var faxEntity = Spawn("FaxMachineBase", 6, 0);
            Server.System<SharedTransformSystem>().Unanchor(faxEntity);
            Assert.That(SEntMan.GetComponent<TransformComponent>(faxEntity).Anchored, Is.False);
            fax = SEntMan.GetNetEntity(faxEntity);
            actor = SEntMan.SpawnEntity("AdminObserver",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(5, 0)));
            Assert.That(Server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
            maps.CreateMap(out var otherMap);
            var other = maps.CreateGridEntity(otherMap);
            maps.SetTile(other, other, Vector2i.Zero, map.Tile.Tile);
            foreign = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("FaxMachineBase", new EntityCoordinates(other, 0.5f, 0.5f)));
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
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DeviceName).Select(i => i.Entity),
            Is.EquivalentTo(new[] { first, second, fax }));

        Collapsible section = default!;
        CheckBox ignoreBanks = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Device Names (3)");
            ignoreBanks = FindControls<CheckBox>(section).Single();
            Assert.That(ignoreBanks.Pressed, Is.False);
        });
        await ClickControl(section.Heading!);
        await ClickControl(ignoreBanks);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DeviceName).Select(i => i.Entity),
            Is.EquivalentTo(new[] { fax }));
        Button teleport = default!;
        await Client.WaitAssertion(() =>
        {
            var label = FindControls<RichTextLabel>(section).Single(l => l.GetMessage()?.Contains("Unknown") == true);
            teleport = label.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(teleport);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(6, 0)));
        });

        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(foreign));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(session));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(fax));
        await Pair.RunTicksSync(10);
        Assert.That(result!.Status, Is.EqualTo(MapValidationStatus.Denied));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task MisplacedItemsAndHolopadsAppearAndTeleport()
    {
        var map = await Pair.CreateTestMap();
        var session = Pair.Player!;
        EntityUid actor = default;
        NetEntity camera = default;
        NetEntity light = default;
        NetEntity floating = default;
        NetEntity holopad = default;
        NetEntity labelledPad = default;
        NetEntity duplicatePad = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(session);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(string prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));

            Spawn("Airlock", 0);
            var cameraEntity = Spawn("SurveillanceCameraEngineering", 1);
            var lightEntity = Spawn("EmergencyLight", 1);
            Server.System<SharedTransformSystem>().SetLocalRotation(cameraEntity, Direction.East.ToAngle());
            Server.System<SharedTransformSystem>().SetLocalRotation(lightEntity, Direction.East.ToAngle());
            camera = SEntMan.GetNetEntity(cameraEntity);
            light = SEntMan.GetNetEntity(lightEntity);
            floating = SEntMan.GetNetEntity(Spawn("AlwaysPoweredStrobeLight", 3));
            var pad = Spawn("Holopad", 2);
            Server.System<SharedTransformSystem>().Unanchor(pad);
            Assert.That(SEntMan.GetComponent<TransformComponent>(pad).Anchored, Is.False);
            holopad = SEntMan.GetNetEntity(pad);
            labelledPad = SEntMan.GetNetEntity(Spawn("HolopadGeneralTools", 2));
            duplicatePad = SEntMan.GetNetEntity(Spawn("HolopadGeneralTools", 3));
            actor = Spawn("AdminObserver", 4);
            Assert.That(Server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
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
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.MisplacedItem).Select(i => i.Entity),
            Is.EquivalentTo(new[] { camera, light, floating }));
        Assert.That(result.Issues.Single(i => i.Entity == holopad && i.Kind == MapValidationIssueKind.DeviceName).NameIssue,
            Is.EqualTo(MapValidationNameIssue.Default));
        foreach (var pad in new[] { labelledPad, duplicatePad })
            Assert.That(result.Issues.Single(i => i.Entity == pad && i.Kind == MapValidationIssueKind.DeviceName).NameIssue,
                Is.EqualTo(MapValidationNameIssue.Duplicate));

        Collapsible misplaced = default!;
        Collapsible names = default!;
        await Client.WaitAssertion(() =>
        {
            misplaced = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title == "Misplaced Items (3)");
            names = FindControls<Collapsible>(window)
                .Single(c => ((CollapsibleHeading) c.Heading!).Title.StartsWith("Device Names ("));
        });
        await ClickControl(misplaced.Heading!);
        Button lightTeleport = default!;
        await Client.WaitAssertion(() =>
        {
            var label = FindControls<RichTextLabel>(misplaced)
                .Single(l => l.GetMessage()?.Contains("emergency light") == true);
            Assert.That(label.GetMessage(), Does.Contain("mounted on"));
            Assert.That(FindControls<RichTextLabel>(misplaced).Any(l =>
                l.GetMessage()?.Contains("no wall-like surface behind this fixture") == true), Is.True);
            lightTeleport = label.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(lightTeleport);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp,
                SEntMan.GetComponent<TransformComponent>(actor).Coordinates), Is.EqualTo(new Vector2i(1, 0))));

        await ClickControl(names.Heading!);
        Button padTeleport = default!;
        await Client.WaitAssertion(() =>
        {
            var label = FindControls<RichTextLabel>(names)
                .Single(l => l.GetMessage()?.Contains("default name: holopad") == true);
            padTeleport = label.Parent!.Children.OfType<Button>().Single();
        });
        await ClickControl(padTeleport);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp,
                SEntMan.GetComponent<TransformComponent>(actor).Coordinates), Is.EqualTo(new Vector2i(2, 0))));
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
