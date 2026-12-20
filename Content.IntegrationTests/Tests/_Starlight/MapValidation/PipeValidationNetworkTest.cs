// oheligs-mapping-tricks: fork-owned network, teleport, and UI coverage for pipe and docking validation.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class PipeValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task DockingWarningsAppearAutomaticallyAndTeleport()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity dock = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            dock = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("AirlockShuttle",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(2, 0))));
            actor = SEntMan.SpawnAttachedTo("AdminObserver",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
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
        Assert.That(result?.Issues.Count(i => i.Entity == dock && i.Kind == MapValidationIssueKind.Docking), Is.EqualTo(3));

        Collapsible section = default!;
        Button teleport = default!;
        PanelContainer row = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window).Single(c =>
                ((CollapsibleHeading) c.Heading!).Title == "Docking standards (3)");
            var label = FindControls<RichTextLabel>(section).Single(l =>
                l.GetMessage()?.Contains("missing anchored HV cable") == true);
            teleport = label.Parent!.Children.OfType<Button>().Single(b => b.Text == "Teleport");
            row = (PanelContainer) label.Parent.Parent!;
        });
        await ClickControl(section.Heading!);
        await ClickControl(teleport);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });
        await Client.WaitAssertion(() => Assert.That(IsHighlighted(row), Is.True));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task MissingConnectionDirectionReachesPanelAndTeleports()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity junction = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            EntityUid Spawn(string proto, int x, int y, Direction direction = Direction.South)
            {
                var entity = SEntMan.SpawnAttachedTo(proto,
                    maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                Server.System<SharedTransformSystem>().SetLocalRotation(entity, direction.ToAngle());
                return entity;
            }
            junction = SEntMan.GetNetEntity(Spawn("GasPipeFourway", 1, 1));
            Spawn("GasPipeHalf", 1, 2);
            Spawn("GasPipeHalf", 1, 0, Direction.North);
            Spawn("GasPipeHalf", 0, 1, Direction.East);
            actor = Spawn("AdminObserver", 0, 0);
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
        var issue = result?.Issues.Single(i => i.Entity == junction && i.Kind == MapValidationIssueKind.Pipes);
        Assert.That(issue?.PipeIssue, Is.EqualTo(MapValidationPipeIssue.MissingConnections));
        Assert.That(issue?.MissingPipeDirections, Is.EqualTo(PipeDirection.East));

        Collapsible section = default!;
        Button teleport = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window).Single(c => ((CollapsibleHeading) c.Heading!).Title == "Pipes test (1)");
            Assert.That(FindControls<RichTextLabel>(section).Any(l =>
                l.GetMessage()?.Contains("missing pipe connections (grid-relative): east") == true), Is.True);
            (teleport, _) = Row(section, "(1, 1)");
        });
        await ClickControl(section.Heading!);
        await ClickControl(teleport);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(1, 1)));
        });
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task PipeWarningsAppearAutomaticallyAndTeleportRowsStaySelected()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity pipe = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 4; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            EntityUid Spawn(string proto, int x) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            pipe = SEntMan.GetNetEntity(Spawn("GasPipeStraight", 2));
            Spawn("GasPipeStraight", 4);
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
        Assert.That(result?.Issues.Single(i => i.Entity == pipe && i.Kind == MapValidationIssueKind.Pipes).PipeIssue,
            Is.EqualTo(MapValidationPipeIssue.Disconnected));

        Collapsible section = default!;
        Button teleport = default!;
        PanelContainer row = default!;
        await Client.WaitAssertion(() =>
        {
            section = FindControls<Collapsible>(window).Single(c => ((CollapsibleHeading) c.Heading!).Title == "Pipes test (2)");
            (teleport, row) = Row(section, "(2, 0)");
            Assert.That(FindControls<RichTextLabel>(section).Any(l => l.GetMessage()?.Contains("check pipe direction and layer") == true),
                Is.True);
        });
        await ClickControl(section.Heading!);
        await ClickControl(teleport);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });
        await Client.WaitAssertion(() => Assert.That(IsHighlighted(row), Is.True));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, true));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            (_, row) = Row(section, "(2, 0)");
            Assert.That(IsHighlighted(row), Is.True);
        });
        Button secondTeleport = default!;
        PanelContainer secondRow = default!;
        await Client.WaitAssertion(() => (secondTeleport, secondRow) = Row(section, "(4, 0)"));
        await ClickControl(secondTeleport);
        await Client.WaitAssertion(() =>
        {
            Assert.That(IsHighlighted(row), Is.False);
            Assert.That(IsHighlighted(secondRow), Is.True);
        });
        await Client.WaitPost(window.Close);
    }

    private static (Button Button, PanelContainer Panel) Row(Control section, string position)
    {
        var label = FindControls<RichTextLabel>(section).Single(l => l.GetMessage()?.Contains(position) == true);
        return (label.Parent!.Children.OfType<Button>().Single(b => b.Text == "Teleport"), (PanelContainer) label.Parent.Parent!);
    }

    private static bool IsHighlighted(PanelContainer row) =>
        ((StyleBoxFlat) row.PanelOverride!).BackgroundColor != Color.Transparent;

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
