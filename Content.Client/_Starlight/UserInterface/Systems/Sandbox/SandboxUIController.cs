// ReSharper disable CheckNamespace
using Content.Client._Starlight.Light;
using Content.Client._Starlight.UserInterface.Systems.Sandbox;
using Content.Client.UserInterface.Systems.Sandbox.Windows;
using Content.Client.Weather;

namespace Content.Client.UserInterface.Systems.Sandbox;

public sealed partial class SandboxUIController
{
    // oheligs-mapping-tricks: Sandbox window button that toggles the emergency light preview popup.
    // Lives in this partial (like the weather toggle) so the upstream SandboxUIController only needs a one-line hook.
    private EmergencyLightPreviewWindow? _emergencyPreviewWindow;

    private void ConfigureEmergencyPreview(SandboxWindow window)
    {
        window.EmergencyLightPreviewButton.OnPressed += _ =>
        {
            if (_emergencyPreviewWindow is { Disposed: false })
            {
                _emergencyPreviewWindow.Close();
                _emergencyPreviewWindow = null;
                return;
            }

            _emergencyPreviewWindow = new EmergencyLightPreviewWindow(EntityManager.System<EmergencyLightPreviewSystem>());
            _emergencyPreviewWindow.OpenCentered();
        };
    }

    private void ConfigureWeatherToggle(SandboxWindow window)
    {
        window.OnOpen += () => window.ToggleWeatherButton.Pressed = !EntityManager.System<WeatherSystem>().DrawWeather;
        window.ToggleWeatherButton.OnToggled += args => EntityManager.System<WeatherSystem>().DrawWeather = !args.Pressed;
    }
}
