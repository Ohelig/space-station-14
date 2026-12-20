// oheligs-mapping-tricks-start: fork-owned UI for the existing verifydisposals report.
// Merge context: MapValidationSystem handles the Mapping-protected grid, report and teleport events;
// report text and tile targets come from the server DisposalVerifySystem, not client-side parsing.
using Content.Shared._Starlight.MapValidation;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Starlight.MapValidation;

public sealed class DisposalValidationPanel : BoxContainer
{
    private readonly MapValidationSystem _system;
    private readonly OptionButton _grids;
    private readonly Button _verify;
    private readonly CheckBox _ignoreToilets;
    private readonly RichTextLabel _status;
    private readonly BoxContainer _lines;
    private readonly ValidationRowSelection<(NetEntity Grid, string Text, Vector2i Tile, int Line)> _selection = new();
    private List<DisposalGrid> _available = [];
    private NetEntity? _selected;

    public DisposalValidationPanel(MapValidationSystem system)
    {
        _system = system;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 4;
        HorizontalExpand = true;
        _status = new RichTextLabel();
        _lines = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4, HorizontalExpand = true };
        var controls = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4 };
        _grids = new OptionButton { HorizontalExpand = true, Disabled = true };
        _grids.OnItemSelected += args =>
        {
            _grids.SelectId(args.Id);
            _selected = _available[args.Id].Entity;
            Verify();
        };
        controls.AddChild(_grids);
        _verify = new Button { Text = Loc.GetString("sandbox-map-validations-disposals-run"), Disabled = true };
        _verify.OnPressed += _ => Verify();
        controls.AddChild(_verify);
        AddChild(controls);

        _ignoreToilets = new CheckBox { Text = Loc.GetString("sandbox-map-validations-disposals-ignore-toilets") };
        _ignoreToilets.OnToggled += _ => Verify();
        AddChild(_ignoreToilets);
        AddChild(_status);
        AddChild(_lines);

        _system.DisposalGridsReceived += OnGrids;
        _system.DisposalResultsReceived += OnResults;
        Refresh();
    }

    public void Shutdown()
    {
        _system.DisposalGridsReceived -= OnGrids;
        _system.DisposalResultsReceived -= OnResults;
    }

    public void Refresh()
    {
        _grids.Disabled = true;
        _verify.Disabled = true;
        _selection.ClearControls();
        _lines.RemoveAllChildren();
        _status.SetMessage(Loc.GetString("sandbox-map-validations-loading"));
        _system.RequestDisposalGrids();
    }

    private void Verify()
    {
        if (_selected is not { } grid || _grids.Disabled)
            return;

        _selection.ClearControls();
        _lines.RemoveAllChildren();
        _status.SetMessage(Loc.GetString("sandbox-map-validations-loading"));
        _system.VerifyDisposals(grid, _ignoreToilets.Pressed);
    }

    private void OnGrids(DisposalGridsEvent ev)
    {
        _grids.Clear();
        _available = ev.Grids;
        if (ev.Status != MapValidationStatus.Success)
        {
            _selected = null;
            ShowStatus(ev.Status);
            return;
        }

        for (var i = 0; i < _available.Count; i++)
        {
            var grid = _available[i];
            _grids.AddItem(Loc.GetString("sandbox-map-validations-disposals-grid",
                ("name", grid.Name), ("id", grid.Entity.ToString())), i);
        }

        if (_available.Count == 0)
        {
            _selected = null;
            _status.SetMessage(Loc.GetString("sandbox-map-validations-disposals-no-grids"));
            return;
        }

        var selected = _available.FindIndex(g => g.Entity == _selected);
        if (selected < 0 && ev.CurrentGrid is { } current)
            selected = _available.FindIndex(g => g.Entity == current);
        if (selected < 0)
            selected = 0;

        _grids.SelectId(selected);
        _selected = _available[selected].Entity;
        _grids.Disabled = false;
        _verify.Disabled = false;
        Verify();
    }

    private void OnResults(DisposalValidationResultEvent ev)
    {
        if (ev.Grid != _selected)
            return;
        if (ev.Status != MapValidationStatus.Success)
        {
            ShowStatus(ev.Status);
            return;
        }

        _status.SetMessage("");
        _selection.ClearControls();
        _lines.RemoveAllChildren();
        var occurrences = new Dictionary<string, int>();
        foreach (var line in ev.Lines)
        {
            var currentLine = occurrences.GetValueOrDefault(line.Text);
            occurrences[line.Text] = currentLine + 1;
            var text = new RichTextLabel { HorizontalExpand = true };
            text.SetMessage(line.Text, line.IsError ? Color.Red : null);
            if (line.Tiles.Count == 0)
            {
                _lines.AddChild(text);
                continue;
            }

            var rowPanel = ValidationRowSelection<(NetEntity, string, Vector2i, int)>.CreateRow();
            var row = new BoxContainer { Orientation = LayoutOrientation.Vertical, HorizontalExpand = true };
            row.AddChild(text);
            var targets = new GridContainer { Columns = 3, HorizontalExpand = true };
            foreach (var tile in line.Tiles)
            {
                var button = new Button
                {
                    Text = Loc.GetString("sandbox-map-validations-disposals-teleport", ("x", tile.X), ("y", tile.Y)),
                };
                var key = (ev.Grid, line.Text, tile, currentLine);
                _selection.Restore(key, rowPanel, button);
                button.OnPressed += _ =>
                {
                    _selection.Select(key, rowPanel, button);
                    _system.TeleportDisposal(ev.Grid, tile);
                };
                targets.AddChild(button);
            }
            row.AddChild(targets);
            rowPanel.AddChild(row);
            _lines.AddChild(rowPanel);
        }
    }

    private void ShowStatus(MapValidationStatus status)
    {
        _status.SetMessage(Loc.GetString(status switch
        {
            MapValidationStatus.Denied => "sandbox-map-validations-disposals-denied",
            MapValidationStatus.NoMap => "sandbox-map-validations-no-map",
            MapValidationStatus.InvalidGrid => "sandbox-map-validations-disposals-invalid-grid",
            _ => "sandbox-map-validations-teleport-failed",
        }));
    }
}
// oheligs-mapping-tricks-end
