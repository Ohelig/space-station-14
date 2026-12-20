// oheligs-mapping-tricks: fork-owned coverage for structure tile fixes, filters, and row selection.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class StructureTileFixNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task IgnoringFirelocksStillChecksAndFixesDoorsOnTheirTiles()
    {
        var map = await Pair.CreateTestMap(false);
        NetEntity firelock = default;
        NetEntity edge = default;
        NetEntity sharedFirelock = default;
        NetEntity sharedDoor = default;
        NetEntity validDoor = default;
        NetEntity ordinaryDoor = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            var definitions = Server.ResolveDependency<ITileDefinitionManager>();
            for (var x = 0; x <= 5; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), new Tile(definitions["Plating"].TileId));
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(4, 0), new Tile(definitions["FloorTechMaintDark"].TileId));
            EntityUid Spawn(string proto, int x) =>
                SEntMan.SpawnAttachedTo(proto, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            firelock = SEntMan.GetNetEntity(Spawn("Firelock", 1));
            edge = SEntMan.GetNetEntity(Spawn("FirelockEdge", 2));
            sharedFirelock = SEntMan.GetNetEntity(Spawn("FirelockGlass", 3));
            sharedDoor = SEntMan.GetNetEntity(Spawn("Airlock", 3));
            Spawn("Firelock", 4);
            validDoor = SEntMan.GetNetEntity(Spawn("Airlock", 4));
            ordinaryDoor = SEntMan.GetNetEntity(Spawn("Airlock", 5));
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("AdminObserver", 0)), Is.True);
        });

        MapValidationResultEvent? result = null;
        MapValidationTileFixResultEvent? fixResult = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.ResultsReceived += ev => result = ev;
            system.TileFixReceived += ev => fixResult = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DoorTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { firelock, edge, sharedFirelock, sharedDoor, ordinaryDoor }));

        Collapsible doors = default!;
        CheckBox ignore = default!;
        await Client.WaitAssertion(() =>
        {
            doors = FindControls<Collapsible>(window).Single(c => ((CollapsibleHeading) c.Heading!).Title == "Tiles Under Doors (5)");
            ignore = FindControls<CheckBox>(doors).Single();
            Assert.That(ignore.Pressed, Is.False);
        });
        await ClickControl(doors.Heading!);
        await ClickControl(ignore);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DoorTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { sharedDoor, ordinaryDoor }));
        Assert.That(result.Issues.Any(i => i.Kind == MapValidationIssueKind.DoorTile && i.Entity == validDoor), Is.False);

        Button fix = default!;
        await Client.WaitAssertion(() =>
        {
            Assert.That(((CollapsibleHeading) doors.Heading!).Title, Is.EqualTo("Tiles Under Doors (2)"));
            fix = RowButton(doors, "(3, 0)", "Fix");
        });
        var beforeFix = result;
        await ClickControl(fix);
        await Pair.RunTicksSync(10);
        Assert.That(fixResult?.Status, Is.EqualTo(MapValidationStatus.Success));
        Assert.That(result, Is.SameAs(beforeFix));
        await Server.WaitAssertion(() =>
        {
            var expected = Server.ResolveDependency<ITileDefinitionManager>()["FloorTechMaintDark"].TileId;
            Assert.That(Server.System<SharedMapSystem>().GetTileRef(map.Grid, map.Grid.Comp, new Vector2i(3, 0)).Tile.TypeId,
                Is.EqualTo(expected));
        });

        await ClickControl(ignore);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Where(i => i.Kind == MapValidationIssueKind.DoorTile).Select(i => i.Entity),
            Is.EquivalentTo(new[] { firelock, edge, ordinaryDoor }));
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task FixesTilesAndHighlightsEachSectionIndependently()
    {
        var map = await Pair.CreateTestMap(false);
        NetEntity wall1 = default;
        NetEntity wall2 = default;
        NetEntity door1 = default;
        NetEntity door2 = default;
        NetEntity diagonal = default;
        NetEntity windoor = default;
        NetEntity foreignWall = default;
        NetEntity foreignGrid = default;
        NetEntity grid = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            var definitions = Server.ResolveDependency<ITileDefinitionManager>();
            for (var x = 0; x <= 6; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), new Tile(definitions["Plating"].TileId));
            foreach (var x in new[] { 1, 2, 5 })
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), new Tile(definitions["FloorTechMaintDark"].TileId));
            EntityUid Spawn(string prototype, int x) =>
                SEntMan.SpawnAttachedTo(prototype, maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, 0)));
            wall1 = SEntMan.GetNetEntity(Spawn("WallSolid", 1));
            wall2 = SEntMan.GetNetEntity(Spawn("WallSolid", 2));
            door1 = SEntMan.GetNetEntity(Spawn("Airlock", 3));
            door2 = SEntMan.GetNetEntity(Spawn("Airlock", 4));
            diagonal = SEntMan.GetNetEntity(Spawn("WallSolidDiagonal", 5));
            windoor = SEntMan.GetNetEntity(Spawn("Windoor", 6));
            grid = SEntMan.GetNetEntity(map.Grid);
            var actor = Spawn("AdminObserver", 0);
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor), Is.True);
            maps.CreateMap(out var foreignMap, runMapInit: false);
            var other = maps.CreateGridEntity(foreignMap);
            foreignGrid = SEntMan.GetNetEntity(other);
            maps.SetTile(other, other, Vector2i.Zero, new Tile(definitions["FloorTechMaintDark"].TileId));
            foreignWall = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("WallSolid",
                maps.GridTileToLocal(other, other, Vector2i.Zero)));
        });

        MapValidationResultEvent? result = null;
        MapValidationTileFixResultEvent? fixedResult = null;
        MapValidationWindow window = default!;
        await Client.WaitPost(() =>
        {
            var system = Client.System<MapValidationSystem>();
            system.ResultsReceived += ev => result = ev;
            system.TileFixReceived += ev => fixedResult = ev;
            window = new MapValidationWindow(system);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Success));
        var wallIssue = result!.Issues.Single(i => i.Entity == wall1 && i.Kind == MapValidationIssueKind.WallTile);
        Assert.That(result.Issues.Count(i => i.Kind == MapValidationIssueKind.WallTile), Is.EqualTo(2));
        Assert.That(result.Issues.Count(i => i.Kind == MapValidationIssueKind.DoorTile), Is.EqualTo(2));

        Collapsible walls = default!;
        Collapsible doors = default!;
        Button firstWallTeleport = default!;
        Button secondWallTeleport = default!;
        Button firstDoorTeleport = default!;
        PanelContainer firstWallRow = default!;
        PanelContainer secondWallRow = default!;
        PanelContainer firstDoorRow = default!;
        await Client.WaitAssertion(() =>
        {
            walls = FindControls<Collapsible>(window).Single(c => ((CollapsibleHeading) c.Heading!).Title == "Tiles Under Walls (2)");
            doors = FindControls<Collapsible>(window).Single(c => ((CollapsibleHeading) c.Heading!).Title == "Tiles Under Doors (2)");
            (firstWallTeleport, firstWallRow) = Row(walls, "(1, 0)");
            (secondWallTeleport, secondWallRow) = Row(walls, "(2, 0)");
            (firstDoorTeleport, firstDoorRow) = Row(doors, "(3, 0)");
            Assert.That(FindControls<Button>(walls).Count(b => b.Text == "Fix"), Is.EqualTo(2));
            Assert.That(FindControls<Button>(doors).Count(b => b.Text == "Fix"), Is.EqualTo(2));
        });
        await ClickControl(walls.Heading!);
        await ClickControl(firstWallTeleport);
        await Client.WaitAssertion(() =>
        {
            Assert.That(IsHighlighted(firstWallRow), Is.True);
            Assert.That(IsHighlighted(secondWallRow), Is.False);
        });
        await ClickControl(secondWallTeleport);
        await ClickControl(doors.Heading!);
        await ClickControl(firstDoorTeleport);
        await Client.WaitAssertion(() =>
        {
            Assert.That(IsHighlighted(firstWallRow), Is.False);
            Assert.That(IsHighlighted(secondWallRow), Is.True);
            Assert.That(IsHighlighted(firstDoorRow), Is.True);
        });

        await Client.WaitPost(() => Client.System<MapValidationSystem>().Request(false, true));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            (_, secondWallRow) = Row(walls, "(2, 0)");
            (_, firstDoorRow) = Row(doors, "(3, 0)");
            Assert.That(IsHighlighted(secondWallRow), Is.True);
            Assert.That(IsHighlighted(firstDoorRow), Is.True);
        });

        Button fixWall = default!;
        await Client.WaitAssertion(() => fixWall = RowButton(walls, "(1, 0)", "Fix"));
        var beforeWallFix = result;
        await ClickControl(fixWall);
        await Pair.RunTicksSync(10);
        Assert.That(fixedResult?.Status, Is.EqualTo(MapValidationStatus.Success));
        await Server.WaitAssertion(() =>
        {
            var definitions = Server.ResolveDependency<ITileDefinitionManager>();
            Assert.That(Server.System<SharedMapSystem>().GetTileRef(map.Grid, map.Grid.Comp, new Vector2i(1, 0)).Tile.TypeId,
                Is.EqualTo(definitions["Plating"].TileId));
        });
        Assert.That(result, Is.SameAs(beforeWallFix));
        await Client.WaitAssertion(() =>
        {
            Assert.That(Row(walls, "(2, 0)").Panel, Is.SameAs(secondWallRow));
            Assert.That(RowButton(walls, "(1, 0)", "Fix"), Is.SameAs(fixWall));
            Assert.That(IsHighlighted(secondWallRow), Is.True);
            Assert.That(FindControls<RichTextLabel>(window).Any(l =>
                l.GetMessage()?.Contains("Tile fixed. Refresh to update the results.") == true), Is.True);
        });
        Button refresh = default!;
        await Client.WaitAssertion(() => refresh = FindControls<Button>(window).Single(b => b.Text == "Refresh"));
        await ClickControl(refresh);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == wall1 && i.Kind == MapValidationIssueKind.WallTile), Is.False);

        OptionButton selector = default!;
        await Client.WaitAssertion(() => selector = FindControls<OptionButton>(doors).Single());
        await ClickControl(selector);
        Button tileOption = default!;
        await Client.WaitAssertion(() =>
        {
            FindControls<LineEdit>(selector.OptionsScroll).Single().SetText("(FloorTechMaint)", true);
            tileOption = FindControls<Button>(selector.OptionsScroll).Single(b => b.Text?.EndsWith("(FloorTechMaint)") == true);
        });
        await Pair.RunTicksSync(3);
        await ClickControl(tileOption);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Single(i => i.Entity == door1 && i.Kind == MapValidationIssueKind.DoorTile).Expected,
            Is.EqualTo("FloorTechMaint"));
        Button fixDoor = default!;
        await Client.WaitAssertion(() => fixDoor = RowButton(doors, "(3, 0)", "Fix"));
        var beforeDoorFix = result;
        await ClickControl(fixDoor);
        await Pair.RunTicksSync(10);
        Assert.That(fixedResult?.Status, Is.EqualTo(MapValidationStatus.Success));
        await Server.WaitAssertion(() =>
        {
            var definitions = Server.ResolveDependency<ITileDefinitionManager>();
            Assert.That(Server.System<SharedMapSystem>().GetTileRef(map.Grid, map.Grid.Comp, new Vector2i(3, 0)).Tile.TypeId,
                Is.EqualTo(definitions["FloorTechMaint"].TileId));
        });
        Assert.That(result, Is.SameAs(beforeDoorFix));
        await Client.WaitAssertion(() => Assert.That(RowButton(doors, "(3, 0)", "Fix"), Is.SameAs(fixDoor)));
        await ClickControl(refresh);
        await Pair.RunTicksSync(10);
        Assert.That(result!.Issues.Any(i => i.Entity == door1 && i.Kind == MapValidationIssueKind.DoorTile), Is.False);
        Assert.That(result.Issues.Any(i => i.Entity == door2 && i.Kind == MapValidationIssueKind.DoorTile), Is.True);

        async Task Reject(MapValidationIssue issue, MapValidationStatus status)
        {
            fixedResult = null;
            await Client.WaitPost(() => Client.System<MapValidationSystem>().FixTile(issue));
            await Pair.RunTicksSync(5);
            Assert.That(fixedResult?.Status, Is.EqualTo(status));
        }

        MapValidationIssue Fake(NetEntity entity, NetEntity targetGrid, int x, MapValidationIssueKind kind, string actual, string expected = "") =>
            new(entity, "", "", x, 0, 0, 0, 0, false, kind, detail: actual, expected: expected, gridEntity: targetGrid);

        await Reject(wallIssue, MapValidationStatus.FixFailed);
        await Reject(Fake(diagonal, grid, 5, MapValidationIssueKind.WallTile, "FloorTechMaintDark"), MapValidationStatus.FixFailed);
        await Reject(Fake(windoor, grid, 6, MapValidationIssueKind.DoorTile, "Plating", "FloorTechMaint"), MapValidationStatus.FixFailed);
        await Reject(Fake(foreignWall, grid, 0, MapValidationIssueKind.WallTile, "FloorTechMaintDark"), MapValidationStatus.FixFailed);
        await Reject(Fake(foreignWall, foreignGrid, 0, MapValidationIssueKind.WallTile, "FloorTechMaintDark"), MapValidationStatus.FixFailed);
        await Reject(Fake(wall2, grid, 2, MapValidationIssueKind.WallTile, "Plating"), MapValidationStatus.FixFailed);
        await Reject(Fake(door2, grid, 4, MapValidationIssueKind.DoorTile, "Plating", "NotATile"), MapValidationStatus.InvalidTile);
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(Pair.Player!));
        await Reject(Fake(wall2, grid, 2, MapValidationIssueKind.WallTile, "FloorTechMaintDark"), MapValidationStatus.Denied);
        await Client.WaitPost(window.Close);
    }

    private static (Button Button, PanelContainer Panel) Row(Control section, string position)
    {
        var label = FindControls<RichTextLabel>(section).Single(l => l.GetMessage()?.Contains(position) == true);
        return (label.Parent!.Children.OfType<Button>().Single(b => b.Text == "Teleport"), (PanelContainer) label.Parent.Parent!);
    }

    private static Button RowButton(Control section, string position, string name)
    {
        var label = FindControls<RichTextLabel>(section).Single(l => l.GetMessage()?.Contains(position) == true);
        return label.Parent!.Children.OfType<Button>().Single(b => b.Text == name);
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
