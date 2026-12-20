// oheligs-mapping-tricks: fork-owned coverage for the client-side emergency light mapping preview.
using Content.Client._Starlight.Light;
using Content.IntegrationTests.Fixtures;
using Content.Shared._Starlight.Light.BackupLight;
using Content.Shared.Light;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Starlight.Light;

[TestFixture]
public sealed class EmergencyLightPreviewTest : GameTest
{
    [Test]
    public async Task BackupPowerPreviewAndRestore()
    {
        var client = Pair.Client;
        var preview = client.System<EmergencyLightPreviewSystem>();
        var sprites = client.System<SpriteSystem>();

        await client.WaitAssertion(() =>
        {
            var fixture = client.EntMan.Spawn("Poweredlight");
            var post = client.EntMan.Spawn("PoweredLightPostSmall");
            var emergency = client.EntMan.Spawn("EmergencyLight");
            try
            {
                var light = client.EntMan.GetComponent<PointLightComponent>(fixture);
                var backup = client.EntMan.GetComponent<BackupLightComponent>(fixture);
                var sprite = client.EntMan.GetComponent<SpriteComponent>(fixture);
                var postLight = client.EntMan.GetComponent<PointLightComponent>(post);
                var emergencyLight = client.EntMan.GetComponent<PointLightComponent>(emergency);
                Assert.That(sprites.TryGetLayer((fixture, sprite), PoweredLightLayers.Glow, out var glow, false), Is.True);

                var originalColor = light.Color;
                var originalEnergy = light.Energy;
                var originalRadius = light.Radius;
                var originalEnabled = light.Enabled;
                var originalGlowColor = glow.Color;
                var originalGlowVisible = glow.Visible;

                preview.SetAlertIndex(0);
                preview.SetNormalLightsPowered(false);
                preview.SetBackupLightsPowered(true);
                preview.SetEnabled(true);

                Assert.That(light.Enabled, Is.True);
                Assert.That(light.Color, Is.EqualTo(backup.Color));
                Assert.That(light.Energy, Is.EqualTo(originalEnergy * backup.EnergyMultiplier).Within(0.0001f));
                Assert.That(light.Radius, Is.EqualTo(originalRadius * backup.RadiusMultiplier).Within(0.0001f));
                Assert.That(glow.Visible, Is.True);
                Assert.That(glow.Color, Is.EqualTo(backup.Color));
                Assert.That(postLight.Enabled, Is.False);
                Assert.That(emergencyLight.Enabled, Is.True);
                Assert.That(emergencyLight.Color, Is.EqualTo(Color.Red));

                preview.SetAlertIndex(7);
                Assert.That(light.Enabled, Is.False);
                Assert.That(emergencyLight.Enabled, Is.True);
                preview.SetAlertIndex(0);
                Assert.That(light.Enabled, Is.True);

                preview.SetBackupLightsPowered(false);
                Assert.That(light.Enabled, Is.False);
                Assert.That(emergencyLight.Enabled, Is.False);

                preview.SetAlertIndex(4);
                Assert.That(emergencyLight.Enabled, Is.False);
                preview.SetNormalLightsPowered(true);
                Assert.That(light.Enabled, Is.True);
                Assert.That(light.Color, Is.EqualTo(originalColor));
                Assert.That(light.Radius, Is.EqualTo(originalRadius));
                Assert.That(emergencyLight.Enabled, Is.True);

                preview.SetEnabled(false);
                Assert.That(light.Enabled, Is.EqualTo(originalEnabled));
                Assert.That(light.Color, Is.EqualTo(originalColor));
                Assert.That(light.Energy, Is.EqualTo(originalEnergy));
                Assert.That(light.Radius, Is.EqualTo(originalRadius));
                Assert.That(glow.Visible, Is.EqualTo(originalGlowVisible));
                Assert.That(glow.Color, Is.EqualTo(originalGlowColor));
            }
            finally
            {
                preview.SetEnabled(false);
                preview.SetAlertIndex(0);
                preview.SetNormalLightsPowered(true);
                preview.SetBackupLightsPowered(true);
                client.EntMan.DeleteEntity(fixture);
                client.EntMan.DeleteEntity(post);
                client.EntMan.DeleteEntity(emergency);
            }
        });
    }
}
