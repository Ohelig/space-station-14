using Content.Client._Starlight.Light;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Starlight.UserInterface.Systems.Sandbox;

/// <summary>
/// Popup for <see cref="EmergencyLightPreviewSystem"/>: enable toggle, alert level and normal light power.
/// oheligs-mapping-tricks: fork-owned, no upstream conflicts expected.
/// </summary>
public sealed class EmergencyLightPreviewWindow : DefaultWindow
{
    public EmergencyLightPreviewWindow(EmergencyLightPreviewSystem preview)
    {
        Title = Loc.GetString("sandbox-emergency-preview-title");
        MinWidth = 300;

        var enabled = new CheckBox
        {
            Text = Loc.GetString("sandbox-emergency-preview-enabled"),
            Pressed = preview.Enabled,
        };

        var powered = new CheckBox
        {
            Text = Loc.GetString("sandbox-emergency-preview-powered"),
            Pressed = preview.NormalLightsPowered,
        };

        var backupPowered = new CheckBox
        {
            Text = Loc.GetString("sandbox-emergency-preview-backup-powered"),
            Pressed = preview.BackupLightsPowered,
        };

        var alert = new OptionButton();
        foreach (var preset in EmergencyLightPreviewSystem.AlertPresets)
        {
            alert.AddItem(Loc.GetString($"alert-level-{preset.Id}"));
        }
        alert.SelectId(preview.AlertIndex);
        alert.OnItemSelected += args =>
        {
            alert.SelectId(args.Id);
            preview.SetAlertIndex(args.Id);
        };

        enabled.OnToggled += args => preview.SetEnabled(args.Pressed);
        powered.OnToggled += args => preview.SetNormalLightsPowered(args.Pressed);
        backupPowered.OnToggled += args => preview.SetBackupLightsPowered(args.Pressed);

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            Margin = new Thickness(4),
        };
        box.AddChild(enabled);
        box.AddChild(new Label { Text = Loc.GetString("sandbox-emergency-preview-alert-level") });
        box.AddChild(alert);
        box.AddChild(powered);
        box.AddChild(backupPowered);
        box.AddChild(new Label
        {
            Text = Loc.GetString("sandbox-emergency-preview-hint"),
            FontColorOverride = Color.Gray,
        });
        ContentsContainer.AddChild(box);
    }
}
