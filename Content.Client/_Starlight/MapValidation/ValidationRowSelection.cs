// oheligs-mapping-tricks: fork-owned selection state for validation teleport rows.
// Merge context: MapValidationWindow and DisposalValidationPanel retain selections across result rebuilds.
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Starlight.MapValidation;

internal sealed class ValidationRowSelection<TKey> where TKey : notnull
{
    private static readonly StyleBoxFlat Normal = new(Color.Transparent);
    private static readonly StyleBoxFlat Highlighted = new(Color.FromHex("#385879"));
    private TKey? _key;
    private bool _hasSelection;
    private PanelContainer? _row;
    private Button? _button;

    public static PanelContainer CreateRow() => new()
    {
        HorizontalExpand = true,
        PanelOverride = Normal,
    };

    public void ClearControls()
    {
        _row = null;
        _button = null;
    }

    public void Restore(TKey key, PanelContainer row, Button? button = null)
    {
        if (_hasSelection && EqualityComparer<TKey>.Default.Equals(_key, key))
            SetActive(row, button);
    }

    public void Select(TKey key, PanelContainer row, Button? button = null)
    {
        if (_row != null)
            _row.PanelOverride = Normal;
        if (_button != null)
            _button.Modulate = Color.White;
        _key = key;
        _hasSelection = true;
        SetActive(row, button);
    }

    private void SetActive(PanelContainer row, Button? button)
    {
        _row = row;
        _button = button;
        row.PanelOverride = Highlighted;
        if (button != null)
            button.Modulate = Color.FromHex("#BBDFFF");
    }
}
