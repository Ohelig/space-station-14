using Content.Client.Light.Components;
using Content.Client.Light.Visualizers;
using Content.Shared._Starlight.Light.BackupLight;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Map;

namespace Content.Client._Starlight.Light;

/// <summary>
/// Mapping aid: locally previews how emergency lights and normal lights look under a chosen alert level and
/// power state, without needing the map to be initialized. Purely visual and client side.
/// </summary>
/// <remarks>
/// oheligs-mapping-tricks. Opened from the Sandbox window ("Emergency Light Preview...") via <c>EmergencyLightPreviewWindow</c>.
/// Notes for later merges and debugging:
/// <list type="bullet">
/// <item>Fully fork-owned file, no upstream conflicts expected. It hooks into the client <c>EmergencyLightSystem</c>.</item>
/// <item><see cref="AlertPresets"/> is hardcoded because <c>AlertLevelPrototype</c> is server-only; keep it in sync with alert_levels.yml.</item>
/// <item>Pre-mapinit entities are paused, so queries must use <c>AllEntityQuery</c> or the preview silently skips them.</item>
/// <item>The preview is re-applied every frame because the client resets networked light state to the server's.</item>
/// <item>The base sprite of normal lights is deliberately untouched; these RSIs only have a <c>base</c> state.</item>
/// </list>
/// </remarks>
public sealed class EmergencyLightPreviewSystem : EntitySystem
{
    [Dependency] private SharedPointLightSystem _pointLight = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    /// <summary>
    /// Mirrors the alert levels in alert_levels.yml, which are not available to the client.
    /// </summary>
    public static readonly IReadOnlyList<AlertPreset> AlertPresets =
    [
        new("green", Color.LawnGreen, false, null),
        new("blue", Color.DodgerBlue, true, null),
        new("violet", Color.Violet, true, null),
        new("yellow", Color.Goldenrod, true, null),
        new("red", Color.Red, true, null),
        new("gamma", Color.PaleVioletRed, true, null),
        new("delta", Color.FromHex("#ffba9c"), true, 0.2f),
        new("epsilon", Color.FromHex("#938aff"), true, 0f),
        new("omega", Color.Gold, true, 0.2f),
        new("psi", Color.FromHex("#2288ff"), true, null),
        new("orange", Color.FromHex("#ff8119"), true, null),
    ];

    private readonly Dictionary<EntityUid, SavedEmergency> _savedEmergency = new();
    private readonly Dictionary<EntityUid, SavedNormal> _savedNormal = new();

    public bool Enabled { get; private set; }
    public int AlertIndex { get; private set; }
    public bool NormalLightsPowered { get; private set; } = true;
    public bool BackupLightsPowered { get; private set; } = true;

    public override void Initialize()
    {
        SubscribeLocalEvent<EmergencyLightComponent, ComponentStartup>(OnEmergencyStartup);
        SubscribeLocalEvent<PoweredLightVisualsComponent, ComponentStartup>(OnNormalStartup);
        SubscribeLocalEvent<EmergencyLightComponent, ComponentShutdown>(OnEmergencyShutdown);
        SubscribeLocalEvent<PoweredLightVisualsComponent, ComponentShutdown>(OnNormalShutdown);
    }

    // Other client systems (appearance, flicker) rewrite light state for visible lights, so keep re-applying.
    public override void FrameUpdate(float frameTime)
    {
        if (Enabled)
            Refresh();
    }

    public void SetEnabled(bool enabled)
    {
        if (Enabled == enabled)
            return;

        Enabled = enabled;
        Refresh();
    }

    public void SetAlertIndex(int index)
    {
        AlertIndex = Math.Clamp(index, 0, AlertPresets.Count - 1);
        Refresh();
    }

    public void SetNormalLightsPowered(bool powered)
    {
        NormalLightsPowered = powered;
        Refresh();
    }

    public void SetBackupLightsPowered(bool powered)
    {
        BackupLightsPowered = powered;
        Refresh();
    }

    private void OnEmergencyStartup(Entity<EmergencyLightComponent> ent, ref ComponentStartup args)
    {
        if (Enabled)
            ApplyEmergency(ent.Owner);
    }

    private void OnNormalStartup(Entity<PoweredLightVisualsComponent> ent, ref ComponentStartup args)
    {
        if (Enabled)
            ApplyNormal(ent.Owner);
    }

    private void OnEmergencyShutdown(Entity<EmergencyLightComponent> ent, ref ComponentShutdown args)
    {
        _savedEmergency.Remove(ent.Owner);
    }

    private void OnNormalShutdown(Entity<PoweredLightVisualsComponent> ent, ref ComponentShutdown args)
    {
        _savedNormal.Remove(ent.Owner);
    }

    /// <summary>
    /// Called by the emergency light visualizer after it applies real appearance data,
    /// so the preview isn't undone.
    /// </summary>
    public void ReapplyPreview(EntityUid uid, SpriteComponent sprite)
    {
        if (Enabled && _savedEmergency.ContainsKey(uid))
            ApplyEmergencySprite(uid, sprite);
    }

    private void Refresh()
    {
        // Pre-mapinit entities are paused, which the regular query skips.
        var emergency = AllEntityQuery<EmergencyLightComponent>();
        while (emergency.MoveNext(out var uid, out _))
        {
            if (Enabled)
                ApplyEmergency(uid);
            else
                RestoreEmergency(uid);
        }

        var normal = AllEntityQuery<PoweredLightVisualsComponent>();
        while (normal.MoveNext(out var uid, out _))
        {
            if (HasComp<EmergencyLightComponent>(uid))
                continue;

            if (Enabled)
                ApplyNormal(uid);
            else
                RestoreNormal(uid);
        }
    }

    private (bool On, Color Color) GetEmergencyState()
    {
        var preset = AlertPresets[AlertIndex];

        if (!NormalLightsPowered && !BackupLightsPowered)
            return (false, preset.ForceEnable ? preset.Color : Color.Red);

        if (preset.ForceEnable)
            return (true, preset.Color);

        // Emergency lights fall back to red when station power is out.
        return NormalLightsPowered ? (false, preset.Color) : (true, Color.Red);
    }

    private void ApplyEmergency(EntityUid uid)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite) ||
            !TryComp<PointLightComponent>(uid, out var light))
        {
            return;
        }

        if (!_savedEmergency.ContainsKey(uid))
        {
            var color = _sprite.TryGetLayer((uid, sprite), EmergencyLightVisualLayers.LightOff, out var offLayer, false)
                ? offLayer.Color
                : Color.White;
            _savedEmergency[uid] = new SavedEmergency(light.Enabled, light.Color, color);
        }

        var (on, lightColor) = GetEmergencyState();
        _pointLight.SetEnabled(uid, on, light);
        _pointLight.SetColor(uid, lightColor, light);
        ApplyEmergencySprite(uid, sprite);
    }

    private void ApplyEmergencySprite(EntityUid uid, SpriteComponent? sprite)
    {
        if (sprite == null)
            return;

        var (on, color) = GetEmergencyState();
        var ent = (uid, sprite);
        _sprite.LayerSetVisible(ent, EmergencyLightVisualLayers.LightOff, !on);
        _sprite.LayerSetVisible(ent, EmergencyLightVisualLayers.LightOn, on);
        _sprite.LayerSetColor(ent, EmergencyLightVisualLayers.LightOn, color);
        _sprite.LayerSetColor(ent, EmergencyLightVisualLayers.LightOff, color);
    }

    private void RestoreEmergency(EntityUid uid)
    {
        if (!_savedEmergency.Remove(uid, out var saved))
            return;

        if (TryComp<PointLightComponent>(uid, out var light))
        {
            _pointLight.SetEnabled(uid, saved.LightEnabled, light);
            _pointLight.SetColor(uid, saved.LightColor, light);
        }

        if (TryComp<SpriteComponent>(uid, out var sprite))
        {
            var ent = (uid, sprite);
            _sprite.LayerSetColor(ent, EmergencyLightVisualLayers.LightOff, saved.SpriteColor);
            _sprite.LayerSetColor(ent, EmergencyLightVisualLayers.LightOn, saved.SpriteColor);
        }

        // Re-runs the visualizer so layer visibility matches the real appearance data.
        _appearance.QueueUpdate(uid, Comp<AppearanceComponent>(uid));
    }

    private void ApplyNormal(EntityUid uid)
    {
        if (!TryComp<PointLightComponent>(uid, out var light) ||
            !TryComp<SpriteComponent>(uid, out var sprite))
        {
            return;
        }

        var ent = (uid, sprite);
        var hasGlow = _sprite.TryGetLayer(ent, PoweredLightLayers.Glow, out var glowLayer, false);

        if (!_savedNormal.ContainsKey(uid))
        {
            _savedNormal[uid] = new SavedNormal(
                light.Enabled,
                light.Energy,
                light.Radius,
                light.Color,
                hasGlow && glowLayer!.Visible,
                hasGlow ? glowLayer!.Color : Color.White);
        }

        var saved = _savedNormal[uid];
        var multiplier = AlertPresets[AlertIndex].DimMultiplier ?? 1f;
        var backup = CompOrNull<BackupLightComponent>(uid);

        // Nothing has power before mapinit and bulbs aren't spawned yet, so ignore real state and
        // treat every fixture as having a working bulb.
        var onBackup = !NormalLightsPowered && BackupLightsPowered && backup != null && multiplier > 0f;
        var lit = NormalLightsPowered ? multiplier > 0f : onBackup;
        var color = onBackup ? backup!.Color : saved.LightColor;

        _pointLight.SetEnabled(uid, lit, light);
        _pointLight.SetColor(uid, color, light);
        _pointLight.SetEnergy(uid, saved.Energy * (onBackup ? backup!.EnergyMultiplier : NormalLightsPowered ? multiplier : 1f), light);
        _pointLight.SetRadius(uid, saved.Radius * (onBackup ? backup!.RadiusMultiplier : 1f), light);

        if (hasGlow)
        {
            _sprite.LayerSetVisible(ent, PoweredLightLayers.Glow, lit);
            _sprite.LayerSetColor(ent, PoweredLightLayers.Glow, color);
        }
    }

    private void RestoreNormal(EntityUid uid)
    {
        if (!_savedNormal.Remove(uid, out var saved))
            return;

        if (TryComp<PointLightComponent>(uid, out var light))
        {
            _pointLight.SetEnabled(uid, saved.LightEnabled, light);
            _pointLight.SetEnergy(uid, saved.Energy, light);
            _pointLight.SetRadius(uid, saved.Radius, light);
            _pointLight.SetColor(uid, saved.LightColor, light);
        }

        if (TryComp<SpriteComponent>(uid, out var sprite))
        {
            var ent = (uid, sprite);
            if (_sprite.LayerExists(ent, PoweredLightLayers.Glow))
            {
                _sprite.LayerSetVisible(ent, PoweredLightLayers.Glow, saved.GlowVisible);
                _sprite.LayerSetColor(ent, PoweredLightLayers.Glow, saved.GlowColor);
            }
        }
    }

    public sealed record AlertPreset(string Id, Color Color, bool ForceEnable, float? DimMultiplier);

    private readonly record struct SavedEmergency(bool LightEnabled, Color LightColor, Color SpriteColor);

    private readonly record struct SavedNormal(
        bool LightEnabled, float Energy, float Radius, Color LightColor, bool GlowVisible, Color GlowColor);
}
