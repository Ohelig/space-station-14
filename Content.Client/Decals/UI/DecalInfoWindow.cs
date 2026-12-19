using System.Linq;
using System.Numerics;
using Content.Shared.Decals;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Map;

namespace Content.Client.Decals.UI;

/// <summary>
/// Lists decals near a clicked point and lets admins edit or delete them.
/// oheligs-mapping-tricks: fork-owned, no upstream conflicts expected. Talks to the server via DecalPlacementSystem.RequestDecalInfo.
/// </summary>
public sealed class DecalInfoWindow : DefaultWindow
{
    private readonly DecalPlacementSystem _placement;
    private readonly BoxContainer _entries;
    private NetCoordinates _coordinates;
    private int _requestId;

    public DecalInfoWindow(DecalPlacementSystem placement)
    {
        _placement = placement;
        Title = Loc.GetString("decal-info-window-title");
        SetSize = new Vector2(500, 400);
        MinSize = new Vector2(350, 200);

        _entries = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        Contents.AddChild(new ScrollContainer { Children = { _entries } });
    }

    protected override void Opened()
    {
        base.Opened();
        _placement.DecalInfoReceived += OnDecalInfoReceived;
    }

    public override void Close()
    {
        _placement.DecalInfoReceived -= OnDecalInfoReceived;
        base.Close();
    }

    public void Inspect(NetCoordinates coordinates)
    {
        _coordinates = coordinates;
        Request(DecalInfoOperation.Inspect);
    }

    private void Request(DecalInfoOperation operation, uint id = 0, bool cleanable = false, int zIndex = 0)
    {
        _entries.RemoveAllChildren();
        _entries.AddChild(new Label { Text = Loc.GetString("decal-info-window-loading") });
        _requestId = _placement.RequestDecalInfo(_coordinates, operation, id, cleanable, zIndex);
    }

    private void OnDecalInfoReceived(DecalInfoResponseEvent ev)
    {
        if (ev.RequestId != _requestId)
            return;

        _entries.RemoveAllChildren();
        if (ev.Status != DecalInfoStatus.Success)
        {
            var message = ev.Status switch
            {
                DecalInfoStatus.NoPermission => "decal-info-window-permission",
                DecalInfoStatus.InvalidLocation => "decal-info-window-invalid",
                DecalInfoStatus.DecalNotFound => "decal-info-window-missing",
                _ => "decal-info-window-invalid",
            };
            _entries.AddChild(new Label { Text = Loc.GetString(message) });
            return;
        }

        if (ev.Decals.Count == 0)
        {
            _entries.AddChild(new Label { Text = Loc.GetString("decal-info-window-empty") });
            return;
        }

        foreach (var (id, decal) in ev.Decals.OrderBy(pair => pair.Key))
        {
            var details = new Label
            {
                Text = Loc.GetString("decal-info-window-details",
                    ("id", decal.Id),
                    ("index", id),
                    ("color", decal.Color?.ToHex() ?? Loc.GetString("decal-info-window-default-color")),
                    ("rotation", decal.Angle.Degrees.ToString("0.##")),
                    ("depth", decal.ZIndex),
                    ("position", decal.Coordinates.ToString())),
            };
            var cleanable = new CheckBox
            {
                Text = Loc.GetString("decal-info-window-cleanable"),
                Pressed = decal.Cleanable,
                HorizontalExpand = true,
            };
            cleanable.OnToggled += args => Request(DecalInfoOperation.SetCleanable, id, args.Pressed);
            var delete = new Button { Text = Loc.GetString("decal-info-window-delete") };
            delete.OnPressed += _ => Request(DecalInfoOperation.Delete, id);
            var depth = new LineEdit { Text = decal.ZIndex.ToString(), HorizontalExpand = true };
            var depthError = new Label { Text = Loc.GetString("decal-info-window-depth-invalid"), Visible = false };
            void ApplyDepth(int adjustment = 0)
            {
                if (!int.TryParse(depth.Text, out var value))
                {
                    depthError.Text = Loc.GetString("decal-info-window-depth-invalid");
                    depthError.Visible = true;
                    return;
                }

                var adjusted = (long) value + adjustment;
                if (adjusted is < int.MinValue or > int.MaxValue)
                {
                    depthError.Text = Loc.GetString("decal-info-window-depth-limit");
                    depthError.Visible = true;
                    return;
                }

                Request(DecalInfoOperation.SetZIndex, id, zIndex: (int) adjusted);
            }

            depth.OnTextEntered += _ => ApplyDepth();
            var applyDepth = new Button { Text = Loc.GetString("decal-info-window-depth-apply") };
            applyDepth.OnPressed += _ => ApplyDepth();
            var decreaseDepth = new Button { Text = "-" };
            decreaseDepth.OnPressed += _ => ApplyDepth(-1);
            var increaseDepth = new Button { Text = "+" };
            increaseDepth.OnPressed += _ => ApplyDepth(1);

            _entries.AddChild(new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                Margin = new Robust.Shared.Maths.Thickness(0, 0, 0, 10),
                Children =
                {
                    details,
                    new BoxContainer
                    {
                        Orientation = BoxContainer.LayoutOrientation.Horizontal,
                        Children =
                        {
                            new Label { Text = Loc.GetString("decal-placer-window-zindex") },
                            decreaseDepth,
                            depth,
                            increaseDepth,
                            applyDepth,
                        },
                    },
                    depthError,
                    new BoxContainer
                    {
                        Orientation = BoxContainer.LayoutOrientation.Horizontal,
                        Children = { cleanable, delete },
                    },
                },
            });
        }
    }
}
