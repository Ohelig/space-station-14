using System.Numerics;
using Content.Shared.Decals;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Shared.Enums;

namespace Content.Client.Decals.Overlays;

[Virtual]
public partial class DecalPlacementOverlay : Overlay
{
    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    private readonly MapSystem _map;
    private readonly DecalPlacementSystem _placement;
    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    protected DecalPrototype? decal;
    protected bool snap;
    // oheligs-mapping-tricks: fine snap preview; mirrors DecalPlacementSystem.SnapToGrid. Keep the two in sync.
    protected bool fineSnap;
    protected Angle rotation;
    protected Color? color;

    public DecalPlacementOverlay(DecalPlacementSystem placement, SharedTransformSystem transform, SpriteSystem sprite)
    {
        IoCManager.InjectDependencies(this);
        _map = _entity.System<MapSystem>();
        _placement = placement;
        _transform = transform;
        _sprite = sprite;
        ZIndex = 1000;
    }

    protected virtual void LoadDecal()
    {
        (decal, snap, fineSnap, rotation, color) = _placement.GetActiveDecal(); // oheligs-mapping-tricks: include fine snap
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        LoadDecal();

        if (decal == null)
            return;

        var mouseScreenPos = _inputManager.MouseScreenPosition;
        var mousePos = _eyeManager.PixelToMap(mouseScreenPos);

        if (mousePos.MapId != args.MapId)
            return;

        // No map support for decals
        if (!_map.TryFindGridAt(mousePos, out var gridUid, out var grid))
        {
            return;
        }

        var worldMatrix = _transform.GetWorldMatrix(gridUid);
        var invMatrix = _transform.GetInvWorldMatrix(gridUid);

        var handle = args.WorldHandle;
        handle.SetTransform(worldMatrix);

        var localPos = Vector2.Transform(mousePos.Position, invMatrix);

        if (snap)
        {
            localPos = localPos.Floored() + grid.TileSizeHalfVector;
        }
        // oheligs-mapping-tricks-start: preview must match fine-snapped placement.
        else if (fineSnap)
        {
            var step = grid.TileSize / 32f;
            localPos = new Vector2(
                MathF.Round(localPos.X / step, MidpointRounding.AwayFromZero) * step,
                MathF.Round(localPos.Y / step, MidpointRounding.AwayFromZero) * step
            );
        }
        // oheligs-mapping-tricks-end

        // Nothing uses snap cardinals so probably don't need preview?
        var aabb = Box2.UnitCentered.Translated(localPos);
        var box = new Box2Rotated(aabb, rotation, localPos);

        handle.DrawTextureRect(_sprite.Frame0(decal.Sprite), box, color);
        handle.SetTransform(Matrix3x2.Identity);
    }
}
