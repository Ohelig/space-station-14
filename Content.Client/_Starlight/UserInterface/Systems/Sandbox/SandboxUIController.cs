// ReSharper disable CheckNamespace
using Content.Client._Starlight.Light; // oheligs-mapping-tricks: emergency light preview
using Content.Client._Starlight.MapValidation; // oheligs-mapping-tricks
using Content.Client._Starlight.UserInterface.Systems.Sandbox; // oheligs-mapping-tricks: preview window
using Content.Client.UserInterface.Systems.Sandbox.Windows;
using Content.Client.Weather;

namespace Content.Client.UserInterface.Systems.Sandbox;

public sealed partial class SandboxUIController
{
    // oheligs-mapping-tricks-start: map validation window lifecycle; hooks are in the main SandboxUIController partial.
    private MapValidationWindow? _mapValidationWindow;

    private void ConfigureMapValidations(SandboxWindow window)
    {
        window.MapValidationsButton.OnPressed += _ =>
        {
            if (_mapValidationWindow is { Disposed: false })
            {
                CloseMapValidations();
                return;
            }

            var validation = new MapValidationWindow(EntityManager.System<MapValidationSystem>());
            _mapValidationWindow = validation;
            validation.OnClose += () => _mapValidationWindow = null;
            validation.OpenCentered();
        };
    }

    private void CloseMapValidations()
    {
        _mapValidationWindow?.Close();
        _mapValidationWindow = null;
    }
    // oheligs-mapping-tricks-end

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
