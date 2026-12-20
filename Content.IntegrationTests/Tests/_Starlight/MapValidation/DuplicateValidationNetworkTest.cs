// oheligs-mapping-tricks: fork-owned network and UI coverage for duplicate anchored entity validation.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class DuplicateValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task DuplicateWarningAppearsAndAllowsAuthorizedSameMapTeleport()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity rack1 = default;
        NetEntity rack2 = default;
        NetEntity foreignRack = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            var coordinates = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(2, 0));
            rack1 = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("Rack", coordinates));
            rack2 = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("Rack", coordinates));
            actor = SEntMan.SpawnAttachedTo("AdminObserver",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor), Is.True);

            maps.CreateMap(out var foreignMap);
            var other = maps.CreateGridEntity(foreignMap);
            maps.SetTile(other, other, Vector2i.Zero, map.Tile.Tile);
            foreignRack = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("Rack",
                maps.GridTileToLocal(other, other, Vector2i.Zero)));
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
        var warning = result!.Issues.Single(i => i.Kind == MapValidationIssueKind.Duplicate);
        Assert.That(warning.Entity == rack1 || warning.Entity == rack2, Is.True);
        await Client.WaitAssertion(() =>
        {
            Assert.That(FindControls<CollapsibleHeading>(window).Any(h => h.Title == "Duplicate Anchored Entities (1)"), Is.True);
            Assert.That(FindControls<RichTextLabel>(window).Any(l => l.GetMessage()?.Contains("same position and rotation") == true),
                Is.True);
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(warning.Entity));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(foreignRack));
        await Pair.RunTicksSync(5);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
        await Server.WaitPost(() => Server.System<SharedTransformSystem>().Unanchor(SEntMan.GetEntity(warning.Entity)));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(warning.Entity));
        await Pair.RunTicksSync(5);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(Pair.Player!));
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(warning.Entity));
        await Pair.RunTicksSync(5);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.Denied));
        await Client.WaitPost(window.Close);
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
