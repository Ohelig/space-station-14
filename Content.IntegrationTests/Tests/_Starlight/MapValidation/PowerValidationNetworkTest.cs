// oheligs-mapping-tricks: fork-owned network and UI coverage for inferred power validation.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._Starlight.MapValidation;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.Power.Components;
using Content.Shared._Starlight.MapValidation;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.MapValidation;

[TestFixture]
public sealed class PowerValidationNetworkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task PowerWarningsReachPanelAndAllowSameMapTeleport()
    {
        var map = await Pair.CreateTestMap(false);
        EntityUid actor = default;
        NetEntity device = default;
        NetEntity foreign = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IAdminManager>().PromoteHost(Pair.Player!);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            var target = SEntMan.SpawnAttachedTo("VendingMachineCola",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(2, 0)));
            var xform = SEntMan.GetComponent<TransformComponent>(target);
            if (!xform.Anchored)
                Server.System<SharedTransformSystem>().AnchorEntity((target, xform));
            Assert.That(SEntMan.HasComponent<ApcPowerReceiverComponent>(target), Is.True);
            device = SEntMan.GetNetEntity(target);
            actor = SEntMan.SpawnAttachedTo("AdminObserver",
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            Assert.That(Server.PlayerMan.SetAttachedEntity(Pair.Player!, actor), Is.True);

            maps.CreateMap(out var foreignMap);
            var other = maps.CreateGridEntity(foreignMap);
            maps.SetTile(other, other, Vector2i.Zero, map.Tile.Tile);
            foreign = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("VendingMachineCola",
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
        Assert.That(result?.Issues.Single(i => i.Entity == device && i.Kind == MapValidationIssueKind.Power).PowerIssue,
            Is.EqualTo(MapValidationPowerIssue.NoNearbyProvider));
        await Client.WaitAssertion(() =>
        {
            Assert.That(FindControls<CollapsibleHeading>(window).Any(h => h.Title == "Devices Without Power (1)"), Is.True);
            Assert.That(FindControls<RichTextLabel>(window).Any(l => l.GetMessage()?.Contains("no LV cable or APC within range") == true),
                Is.True);
        });

        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(device));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(actor);
            Assert.That(Server.System<SharedMapSystem>().CoordinatesToTile(map.Grid, map.Grid.Comp, xform.Coordinates),
                Is.EqualTo(new Vector2i(2, 0)));
        });
        await Client.WaitPost(() => Client.System<MapValidationSystem>().Teleport(foreign));
        await Pair.RunTicksSync(5);
        Assert.That(result?.Status, Is.EqualTo(MapValidationStatus.TeleportFailed));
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
