using Content.Client._Starlight.Light; // oheligs-mapping-tricks: client-only emergency light preview
using Content.Client.Light.Components;
using Content.Shared.Light.Components;
using Robust.Client.GameObjects;

namespace Content.Client.Light.EntitySystems;

public sealed class EmergencyLightSystem : VisualizerSystem<EmergencyLightComponent>
{
    // oheligs-mapping-tricks: emergency light preview (mapping aid). Merge hint: keep this dependency and the ReapplyPreview call
    // at the end of OnAppearanceChange; if upstream rewrites this visualizer, re-add them after the layer updates.
    [Dependency] private EmergencyLightPreviewSystem _preview = default!;

    protected override void OnAppearanceChange(EntityUid uid, EmergencyLightComponent comp, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        if (!AppearanceSystem.TryGetData<bool>(uid, EmergencyLightVisuals.On, out var on, args.Component))
            on = false;

        SpriteSystem.LayerSetVisible((uid, args.Sprite), EmergencyLightVisualLayers.LightOff, !on);
        SpriteSystem.LayerSetVisible((uid, args.Sprite), EmergencyLightVisualLayers.LightOn, on);

        if (AppearanceSystem.TryGetData<Color>(uid, EmergencyLightVisuals.Color, out var color, args.Component))
        {
            SpriteSystem.LayerSetColor((uid, args.Sprite), EmergencyLightVisualLayers.LightOn, color);
            SpriteSystem.LayerSetColor((uid, args.Sprite), EmergencyLightVisualLayers.LightOff, color);
        }

        // oheligs-mapping-tricks: lets the preview override the real appearance (can't subscribe to AppearanceChangeEvent a second time).
        _preview.ReapplyPreview(uid, args.Sprite);
    }
}
