#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Linq;
using Content.Client.Decals;
using Content.Client.Decals.UI;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Content.Shared.Decals;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using ServerDecalSystem = Content.Server.Decals.DecalSystem;

namespace Content.IntegrationTests.Tests._Starlight.Decals;

// oheligs-mapping-tricks: covers the decal inspector (inspect, delete, cleanable, permissions).
[TestFixture]
public sealed class DecalInfoTest : GameTest
{
    [Test]
    public async Task InspectAndEditNearbyDecals()
    {
        var testMap = await Pair.CreateTestMap();
        var session = ServerSession!;
        var admins = Server.ResolveDependency<IAdminManager>();
        var tileDefs = Server.ResolveDependency<ITileDefinitionManager>();
        var decals = SEntMan.System<ServerDecalSystem>();
        var client = CEntMan.System<DecalPlacementSystem>();
        NetCoordinates location = default;
        EntityUid gridId = default;
        uint first = 0;
        uint second = 0;
        uint distant = 0;
        var wasAdmin = false;
        DecalInfoResponseEvent? response = null;
        void Received(DecalInfoResponseEvent ev) => response = ev;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(testMap.MapId);
            gridId = grid.Owner;
            var tile = new Tile(tileDefs["Plating"].TileId);
            for (var x = 0; x <= 3; x++)
                maps.SetTile(grid, new Vector2i(x, 0), tile);
            location = new NetCoordinates(SEntMan.GetNetEntity(gridId), 0.5f, 0.5f);
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedTransformSystem>().GetGrid(new EntityCoordinates(gridId, 0, 0)), Is.EqualTo(gridId));
            Assert.That(SEntMan.HasComponent<DecalGridComponent>(gridId), Is.True);
            Assert.That(decals.TryAddDecal("burnt1", new EntityCoordinates(gridId, 0, 0), out first, Color.Red, Angle.FromDegrees(90)), Is.True);
            Assert.That(decals.TryAddDecal("burnt2", new EntityCoordinates(gridId, 0.25f, 0), out second), Is.True);
            Assert.That(decals.TryAddDecal("burnt3", new EntityCoordinates(gridId, 3, 0), out distant), Is.True);
        });

        await Client.WaitPost(() => client.DecalInfoReceived += Received);
        await Server.WaitPost(() =>
        {
            wasAdmin = admins.HasAdminFlag(session, AdminFlags.Spawn);
            if (wasAdmin)
                admins.DeAdmin(session);
        });
        await Send(DecalInfoOperation.Delete, first);
        Assert.That(response!.Status, Is.EqualTo(DecalInfoStatus.NoPermission));
        await Server.WaitAssertion(() => Assert.That(decals.GetDecalsInRange(gridId, location.Position), Has.Count.EqualTo(2)));

        await Server.WaitPost(() =>
        {
            if (wasAdmin)
                admins.ReAdmin(session);
            else
                admins.PromoteHost(session);
        });
        await RunTicksSync(30);
        await Server.WaitAssertion(() => Assert.That(admins.HasAdminFlag(session, AdminFlags.Spawn), Is.True));

        await Send(DecalInfoOperation.Inspect);
        Assert.That(response!.Status, Is.EqualTo(DecalInfoStatus.Success));
        Assert.That(response.Decals.Keys, Is.EquivalentTo(new[] { first, second }));
        Assert.That(response.Decals[first].Color, Is.EqualTo(Color.Red));
        Assert.That(response.Decals[first].Angle, Is.EqualTo(Angle.FromDegrees(90)));

        DecalInfoWindow? window = null;
        await Client.WaitPost(() =>
        {
            window = new DecalInfoWindow(client);
            window.OpenCentered();
            window.Inspect(location);
        });
        await RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var labels = FindControls<Label>(window!).Select(label => label.Text).ToArray();
            Assert.That(labels.Any(text => text != null && text.Contains("burnt1") && text.Contains("#FF0000FF") && text.Contains("90")), Is.True);
            Assert.That(labels.Any(text => text != null && text.Contains("burnt2")), Is.True);
            Assert.That(FindControls<CheckBox>(window!).Count(), Is.EqualTo(2));
            window!.Close();
        });

        await Send(DecalInfoOperation.SetCleanable, first, true);
        Assert.That(response!.Status, Is.EqualTo(DecalInfoStatus.Success));
        Assert.That(response.Decals[first].Cleanable, Is.True);
        Assert.That(response.Decals[second].Cleanable, Is.False);

        await Send(DecalInfoOperation.Delete, distant);
        Assert.That(response!.Status, Is.EqualTo(DecalInfoStatus.DecalNotFound));

        await Send(DecalInfoOperation.Delete, first);
        Assert.That(response!.Status, Is.EqualTo(DecalInfoStatus.Success));
        Assert.That(response.Decals.Keys, Is.EquivalentTo(new[] { second }));
        await Server.WaitAssertion(() =>
        {
            Assert.That(decals.GetDecalsInRange(gridId, location.Position), Has.Count.EqualTo(1));
            Assert.That(decals.GetDecalsInRange(gridId, new Vector2(3.5f, 0.5f)), Has.Count.EqualTo(1));
            if (!wasAdmin)
                admins.DeAdmin(session);
        });
        await Client.WaitPost(() => client.DecalInfoReceived -= Received);
        return;

        async Task Send(DecalInfoOperation operation, uint id = 0, bool cleanable = false)
        {
            response = null;
            await Client.WaitPost(() => client.RequestDecalInfo(location, operation, id, cleanable));
            await RunTicksSync(10);
            await Client.WaitAssertion(() => Assert.That(response, Is.Not.Null));
        }
    }

    private static IEnumerable<T> FindControls<T>(Control control) where T : Control
    {
        if (control is T found)
            yield return found;

        foreach (var child in control.Children)
        foreach (var descendant in FindControls<T>(child))
            yield return descendant;
    }
}
