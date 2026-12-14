// oheligs-mapping-tricks: pre-mapinit air alarm editor integration tests.
using System.IO;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Interaction;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Atmos;

[TestFixture]
public sealed class AirAlarmMappingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task EditFromMappingClient()
    {
        var server = Pair.Server;
        var session = Pair.Player!;
        NetEntity netAlarm = default;
        EntityUid alarm = default;
        EntityUid sensor = default;
        MapId mapId = default;

        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IAdminManager>().PromoteHost(session);
            server.System<SharedMapSystem>().CreateMap(out mapId, runMapInit: false);
            var actor = SEntMan.SpawnEntity("AdminObserver", new MapCoordinates(Vector2.Zero, mapId));
            Assert.That(server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
            alarm = SEntMan.SpawnEntity("AirAlarm", new MapCoordinates(Vector2.Zero, mapId));
            sensor = SEntMan.SpawnEntity("AirSensor", new MapCoordinates(new Vector2(1, 0), mapId));
            server.System<DeviceListSystem>().UpdateDeviceList(alarm, new[] { sensor });
            SEntMan.EventBus.RaiseLocalEvent(alarm, new ActivateInWorldEvent(actor, alarm, true));
            netAlarm = SEntMan.GetNetEntity(alarm);
        });

        await Pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<AtmosMonitorComponent>(sensor).GasThresholds, Is.Null));
        await Client.WaitAssertion(() =>
        {
            var clientAlarm = CEntMan.GetEntity(netAlarm);
            var ui = Client.System<SharedUserInterfaceSystem>();
            Assert.That(ui.IsUiOpen(clientAlarm, SharedAirAlarmInterfaceKey.Key), Is.True);
            ui.ClientSendUiMessage(clientAlarm, SharedAirAlarmInterfaceKey.Key,
                new AirAlarmUpdateAlarmThresholdMessage($"UID: {sensor}", AtmosMonitorThresholdType.Gas,
                    new AtmosAlarmThreshold { Ignore = true }, Gas.Oxygen));
        });
        await Pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<AtmosMonitorComponent>(sensor).GasThresholds![Gas.Oxygen].Ignore, Is.True);
            server.System<SharedMapSystem>().DeleteMap(mapId);
        });
    }

    [Test]
    public async Task EditAndSaveBeforeMapInit()
    {
        var server = Pair.Server;
        var session = Pair.Player!;

        await server.WaitAssertion(() =>
        {
            var admins = server.ResolveDependency<IAdminManager>();
            admins.PromoteHost(session);
            var maps = server.System<SharedMapSystem>();
            var loader = server.System<MapLoaderSystem>();
            var deviceLists = server.System<DeviceListSystem>();
            var ui = server.System<UserInterfaceSystem>();
            var map = maps.CreateMap(out var mapId, runMapInit: false);
            var actor = SEntMan.SpawnEntity("AdminObserver", new MapCoordinates(Vector2.Zero, mapId));
            Assert.That(server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
            var alarm = SEntMan.SpawnEntity("AirAlarm", new MapCoordinates(Vector2.Zero, mapId));
            var first = SEntMan.SpawnEntity("AirSensor", new MapCoordinates(new Vector2(1, 0), mapId));
            var second = SEntMan.SpawnEntity("AirSensor", new MapCoordinates(new Vector2(2, 0), mapId));
            var unlinked = SEntMan.SpawnEntity("AirSensor", new MapCoordinates(new Vector2(3, 0), mapId));
            deviceLists.UpdateDeviceList(alarm, new[] { first, second });
            SEntMan.EventBus.RaiseLocalEvent(alarm, new ActivateInWorldEvent(actor, alarm, true));
            Assert.That(ui.IsUiOpen(alarm, SharedAirAlarmInterfaceKey.Key, actor), Is.True);

            Assert.That(ui.TryGetUiState<AirAlarmUIState>(alarm, SharedAirAlarmInterfaceKey.Key, out var state), Is.True);
            Assert.That(state!.Mapping, Is.True);
            Assert.That(state.DeviceData, Has.Count.EqualTo(2));
            var firstAddress = $"UID: {first}";
            var data = (AtmosSensorData) state.DeviceData.Single(entry => entry.Item1 == firstAddress).Item2;
            var oxygen = new AtmosAlarmThreshold(data.GasThresholds[Gas.Oxygen]) { Ignore = true };
            var attempt = new BoundUserInterfaceMessageAttempt(actor, alarm, SharedAirAlarmInterfaceKey.Key,
                new AirAlarmUpdateAlarmThresholdMessage(firstAddress, AtmosMonitorThresholdType.Gas, oxygen, Gas.Oxygen));
            SEntMan.EventBus.RaiseLocalEvent(alarm, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);

            void SetThreshold(EntityUid sender, string address)
            {
                var message = new AirAlarmUpdateAlarmThresholdMessage(address, AtmosMonitorThresholdType.Gas, oxygen, Gas.Oxygen)
                {
                    Actor = sender,
                    UiKey = SharedAirAlarmInterfaceKey.Key,
                };
                SEntMan.EventBus.RaiseLocalEvent(alarm, message);
            }

            SetThreshold(unlinked, firstAddress);
            SetThreshold(actor, $"UID: {unlinked}");
            Assert.That(SEntMan.GetComponent<AtmosMonitorComponent>(first).GasThresholds, Is.Null);
            Assert.That(SEntMan.GetComponent<AtmosMonitorComponent>(unlinked).GasThresholds, Is.Null);

            SetThreshold(actor, firstAddress);
            Assert.That(ui.TryGetUiState<AirAlarmUIState>(alarm, SharedAirAlarmInterfaceKey.Key, out state), Is.True);
            data = (AtmosSensorData) state!.DeviceData.Single(entry => entry.Item1 == firstAddress).Item2;
            Assert.That(data.GasThresholds[Gas.Oxygen].Ignore, Is.True);
            var pressure = new AtmosAlarmThreshold(data.PressureThreshold);
            pressure.SetLimit(AtmosMonitorLimitType.UpperDanger, 600);
            SEntMan.EventBus.RaiseLocalEvent(alarm,
                new AirAlarmUpdateAlarmThresholdMessage(firstAddress, AtmosMonitorThresholdType.Pressure, pressure)
                {
                    Actor = actor,
                    UiKey = SharedAirAlarmInterfaceKey.Key,
                });
            Assert.That(ui.TryGetUiState<AirAlarmUIState>(alarm, SharedAirAlarmInterfaceKey.Key, out state), Is.True);
            data = (AtmosSensorData) state!.DeviceData.Single(entry => entry.Item1 == firstAddress).Item2;
            SEntMan.EventBus.RaiseLocalEvent(alarm, new AirAlarmCopyDeviceDataMessage(data)
            {
                Actor = actor,
                UiKey = SharedAirAlarmInterfaceKey.Key,
            });
            SEntMan.EventBus.RaiseLocalEvent(alarm, new AirAlarmUpdateAutoModeMessage(false)
            {
                Actor = actor,
                UiKey = SharedAirAlarmInterfaceKey.Key,
            });
            SEntMan.EventBus.RaiseLocalEvent(alarm, new AirAlarmUpdateAlarmModeMessage(AirAlarmMode.Fill)
            {
                Actor = actor,
                UiKey = SharedAirAlarmInterfaceKey.Key,
            });

            foreach (var sensor in new[] { first, second })
            {
                var thresholds = SEntMan.GetComponent<AtmosMonitorComponent>(sensor).GasThresholds!;
                Assert.That(thresholds.Keys, Is.EquivalentTo(new[] { Gas.Oxygen }));
                Assert.That(thresholds[Gas.Oxygen].Ignore, Is.True);
            }

            using var writer = new StringWriter();
            Assert.That(loader.TrySaveMap(map, writer), Is.True);
            Assert.That(ui.IsUiOpen(alarm, SharedAirAlarmInterfaceKey.Key, actor), Is.False);
            using var reader = new StringReader(writer.ToString());
            Assert.That(loader.TryLoadMap(reader, "air alarm mapping test", out var loaded, out _), Is.True);
            var children = SEntMan.GetComponent<TransformComponent>(loaded!.Value).ChildEnumerator;
            EntityUid loadedAlarm = default;
            while (children.MoveNext(out var child))
            {
                if (SEntMan.HasComponent<AirAlarmComponent>(child))
                    loadedAlarm = child;
            }

            Assert.That(loadedAlarm, Is.Not.EqualTo(default(EntityUid)));
            var linked = SEntMan.GetComponent<DeviceListComponent>(loadedAlarm).Devices;
            Assert.That(linked, Has.Count.EqualTo(2));
            Assert.That(SEntMan.GetComponent<AirAlarmComponent>(loadedAlarm).AutoMode, Is.False);
            Assert.That(SEntMan.GetComponent<AirAlarmComponent>(loadedAlarm).CurrentMode, Is.EqualTo(AirAlarmMode.Fill));
            maps.InitializeMap(loaded.Value.Owner);
            foreach (var sensor in linked)
            {
                var monitor = SEntMan.GetComponent<AtmosMonitorComponent>(sensor);
                Assert.That(monitor.GasThresholds![Gas.Oxygen].Ignore, Is.True);
                Assert.That(monitor.GasThresholds.ContainsKey(Gas.Nitrogen), Is.True);
                Assert.That(monitor.PressureThreshold!.UpperBound.Value, Is.EqualTo(600));
            }

            maps.DeleteMap(mapId);
            maps.DeleteMap(loaded.Value.Comp.MapId);
        });
    }
}
