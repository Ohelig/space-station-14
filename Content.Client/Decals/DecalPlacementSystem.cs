using System.Numerics;
using Content.Client.Actions;
using Content.Client.Decals.Overlays;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Decals;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Placement;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map; // oheligs-mapping-tricks: decal inspector coordinates
using Robust.Shared.Map.Components; // oheligs-mapping-tricks: fine snap uses grid tile size
using Robust.Shared.Prototypes;

namespace Content.Client.Decals;

// This is shit and basically a half-rewrite of PlacementManager
// TODO refactor placementmanager so this isnt shit anymore
public sealed partial class DecalPlacementSystem : EntitySystem
{
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public static readonly EntProtoId DecalAction = "BaseMappingDecalAction";

    private string? _decalId;
    private Color _decalColor = Color.White;
    private Angle _decalAngle = Angle.Zero;
    private bool _snap;
    // oheligs-mapping-tricks: decal fine snap (1/32 tile) and decal inspector ("Decal Info" button).
    // Merge hint: changes are spread through this file (_fineSnap, _inspecting, GetActiveDecal tuple, UpdateDecalInfo
    // overload, SnapToGrid). If upstream changes GetActiveDecal's tuple, update DecalPlacementOverlay and the crayon overlay too.
    private bool _fineSnap;
    private int _zIndex;
    private bool _cleanable;

    private bool _active;
    private bool _placing;
    private bool _erasing;
    // oheligs-mapping-tricks-start: inspector state and request/response events.
    private bool _inspecting;
    private int _infoRequestId;

    public event Action<NetCoordinates?>? InspectionLocationSelected;
    public event Action<DecalInfoResponseEvent>? DecalInfoReceived;
    // oheligs-mapping-tricks-end

    // oheligs-mapping-tricks: include fine snap and suppress the preview during inspection.
    public (DecalPrototype? Decal, bool Snap, bool FineSnap, Angle Angle, Color Color) GetActiveDecal()
    {
        return _active && !_inspecting && _decalId != null ?
            (_protoMan.Index<DecalPrototype>(_decalId), _snap, _fineSnap, _decalAngle, _decalColor) :
            (null, false, false, Angle.Zero, Color.Wheat);
    }

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new DecalPlacementOverlay(this, _transform, _sprite));

        CommandBinds.Builder.Bind(EngineKeyFunctions.EditorPlaceObject, new PointerStateInputCmdHandler(
            (session, coords, uid) =>
            {
                if (!_active || _placing || (!_inspecting && _decalId == null)) // oheligs-mapping-tricks: allow inspection without a decal
                    return false;

                _placing = true;

                // oheligs-mapping-tricks-start: consume the click as an inspector location instead of placing a decal.
                if (_inspecting)
                {
                    _inspecting = false;
                    InspectionLocationSelected?.Invoke(GetNetCoordinates(coords));
                    return true;
                }

                if (_decalId == null)
                    return false;
                // oheligs-mapping-tricks-end

                if (_snap)
                {
                    var newPos = new Vector2(
                        (float) (MathF.Round(coords.X - 0.5f, MidpointRounding.AwayFromZero) + 0.5),
                        (float) (MathF.Round(coords.Y - 0.5f, MidpointRounding.AwayFromZero) + 0.5)
                    );
                    coords = coords.WithPosition(newPos);
                }
                // oheligs-mapping-tricks-start: fine snap must match the placement overlay and mapping action.
                else if (_fineSnap && _transform.GetGrid(coords) is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
                {
                    coords = coords.WithPosition(SnapToGrid(coords.Position, grid.TileSize / 32f));
                }
                // oheligs-mapping-tricks-end

                coords = coords.Offset(new Vector2(-0.5f, -0.5f));

                if (!coords.IsValid(EntityManager))
                    return false;

                var decal = new Decal(coords.Position, _decalId, _decalColor, _decalAngle, _zIndex, _cleanable);
                RaiseNetworkEvent(new RequestDecalPlacementEvent(decal, GetNetCoordinates(coords)));

                return true;
            },
            (session, coords, uid) =>
            {
                if (!_active)
                    return false;

                _placing = false;
                return true;
            }, true))
            .BindBefore(EngineKeyFunctions.EditorCancelPlace, new PointerStateInputCmdHandler( // Starlight, revert this when wizden makes a proper decal fix patch
            (session, coords, uid) =>
            {
                if (!_active || _erasing)
                    return false;

                _erasing = true;

                // oheligs-mapping-tricks-start: right-click cancels inspection without erasing.
                if (_inspecting)
                {
                    _inspecting = false;
                    InspectionLocationSelected?.Invoke(null);
                    return true;
                }
                // oheligs-mapping-tricks-end

                RaiseNetworkEvent(new RequestDecalRemovalEvent(GetNetCoordinates(coords)));

                return true;
            }, (session, coords, uid) =>
            {
                if (!_active)
                    return false;
                _erasing = false;

                return true;
            }, true), typeof(PlacementSystem)).Register<DecalPlacementSystem>(); // Starlight, revert this when wizden makes a proper decal fix patch

        SubscribeLocalEvent<FillActionSlotEvent>(OnFillSlot);
        SubscribeLocalEvent<PlaceDecalActionEvent>(OnPlaceDecalAction);
        SubscribeNetworkEvent<DecalInfoResponseEvent>(OnDecalInfoResponse); // oheligs-mapping-tricks: inspector responses
    }

    // oheligs-mapping-tricks-start: inspector bridge for DecalPlacerWindow and DecalInfoWindow.
    private void OnDecalInfoResponse(DecalInfoResponseEvent ev) => DecalInfoReceived?.Invoke(ev);

    public void SetInspecting(bool inspecting) => _inspecting = inspecting;

    public int RequestDecalInfo(NetCoordinates coordinates, DecalInfoOperation operation, uint decalId = 0, bool cleanable = false, int zIndex = 0)
    {
        var id = ++_infoRequestId;
        RaiseNetworkEvent(new RequestDecalInfoEvent(id, coordinates, operation, decalId, cleanable, zIndex));
        return id;
    }
    // oheligs-mapping-tricks-end

    private void OnPlaceDecalAction(PlaceDecalActionEvent args)
    {
        if (args.Handled)
            return;

        if (_transform.GetGrid(args.Target) == null)
            return;

        args.Handled = true;

        if (args.Snap)
        {
            var newPos = new Vector2(
                (float) (MathF.Round(args.Target.X - 0.5f, MidpointRounding.AwayFromZero) + 0.5),
                (float) (MathF.Round(args.Target.Y - 0.5f, MidpointRounding.AwayFromZero) + 0.5)
            );
            args.Target = args.Target.WithPosition(newPos);
        }
        // oheligs-mapping-tricks-start: mapping actions use the same fine snap as mouse placement.
        else if (args.FineSnap && _transform.GetGrid(args.Target) is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
        {
            args.Target = args.Target.WithPosition(SnapToGrid(args.Target.Position, grid.TileSize / 32f));
        }
        // oheligs-mapping-tricks-end

        args.Target = args.Target.Offset(new Vector2(-0.5f, -0.5f));

        var decal = new Decal(args.Target.Position, args.DecalId, args.Color, Angle.FromDegrees(args.Rotation), args.ZIndex, args.Cleanable);
        RaiseNetworkEvent(new RequestDecalPlacementEvent(decal, GetNetCoordinates(args.Target)));
    }

    private void OnFillSlot(FillActionSlotEvent ev)
    {
        if (!_active || _placing)
            return;

        if (ev.Action != null)
            return;

        if (_decalId == null || !_protoMan.TryIndex<DecalPrototype>(_decalId, out var decalProto))
            return;

        var actionEvent = new PlaceDecalActionEvent()
        {
            DecalId = _decalId,
            Color = _decalColor,
            Rotation = _decalAngle.Degrees,
            Snap = _snap,
            FineSnap = _fineSnap, // oheligs-mapping-tricks: preserve fine snap in mapping actions
            ZIndex = _zIndex,
            Cleanable = _cleanable,
        };

        var actionId = Spawn(DecalAction);
        var action = Comp<ActionComponent>(actionId);
        var ent = (actionId, action);
        _actions.SetEvent(actionId, actionEvent);
        _actions.SetIcon(ent, decalProto.Sprite);
        _actions.SetIconColor(ent, _decalColor);

        _metaData.SetEntityName(actionId, $"{_decalId} ({_decalColor.ToHex()}, {(int) _decalAngle.Degrees})");

        ev.Action = actionId;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlay.RemoveOverlay<DecalPlacementOverlay>();
        CommandBinds.Unregister<DecalPlacementSystem>();
    }

    // oheligs-mapping-tricks-start: keep the original overload and persist fine snap for the extended UI.
    public void UpdateDecalInfo(string id, Color color, float rotation, bool snap, int zIndex, bool cleanable)
    {
        UpdateDecalInfo(id, color, rotation, snap, zIndex, cleanable, false);
    }

    public void UpdateDecalInfo(string id, Color color, float rotation, bool snap, int zIndex, bool cleanable, bool fineSnap)
    {
        _decalId = id;
        _decalColor = color;
        _decalAngle = Angle.FromDegrees(rotation);
        _snap = snap;
        _fineSnap = fineSnap;
        _zIndex = zIndex;
        _cleanable = cleanable;
    }

    private static Vector2 SnapToGrid(Vector2 position, float step)
    {
        return new Vector2(
            MathF.Round(position.X / step, MidpointRounding.AwayFromZero) * step,
            MathF.Round(position.Y / step, MidpointRounding.AwayFromZero) * step
        );
    }
    // oheligs-mapping-tricks-end

    public void SetActive(bool active)
    {
        _active = active;
        // oheligs-mapping-tricks-start: leaving decal placement also cancels inspection.
        if (!active)
            _inspecting = false;
        // oheligs-mapping-tricks-end
        if (_active)
            _inputManager.Contexts.SetActiveContext("editor");
        else
            _inputSystem.SetEntityContextActive();
    }
}
