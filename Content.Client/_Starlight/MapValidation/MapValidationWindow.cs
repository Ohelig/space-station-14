// oheligs-mapping-tricks-start: fork-owned map validation UI, opened from the SandboxUIController partial.
// Merge context: results and teleports use the client MapValidationSystem and shared event types.
using System.Linq;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Atmos;
using Content.Shared.Maps;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.Client._Starlight.MapValidation;

public sealed class MapValidationWindow : DefaultWindow
{
    private readonly MapValidationSystem _system;
    private readonly CheckBox _ignoreMaintenance;
    private readonly CheckBox _ignoreExternalAirlocks;
    private readonly CheckBox _ignoreBasicAirlocks;
    private readonly CheckBox _ignoreMaintenanceAirlocks;
    private readonly CheckBox _ignoreHighSecurityAirlocks;
    private readonly CheckBox _ignoreSmesBanks;
    private readonly CheckBox _ignoreDoorFirelocks;
    private readonly OptionButton _doorTile;
    private readonly List<ContentTileDefinition> _doorTiles;
    private readonly RichTextLabel _status;
    private readonly BoxContainer _results;
    private readonly DisposalValidationPanel _disposals;
    private readonly Dictionary<MapValidationIssueKind, (CollapsibleHeading Heading, BoxContainer Content)> _sections = [];
    private readonly Dictionary<MapValidationIssueKind, ValidationRowSelection<(NetEntity, string, NetEntity?, int)>> _selections = [];

    public MapValidationWindow(MapValidationSystem system)
    {
        _system = system;
        Title = Loc.GetString("sandbox-map-validations-title");
        MinSize = new(500, 300);
        SetSize = new(650, 500);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            Margin = new Thickness(4),
            VerticalExpand = true,
        };
        var scope = new RichTextLabel();
        scope.SetMessage(Loc.GetString("sandbox-map-validations-scope"));
        root.AddChild(scope);
        _ignoreMaintenance = new CheckBox { Text = Loc.GetString("sandbox-map-validations-ignore-maintenance") };
        _ignoreMaintenance.OnToggled += _ => Refresh();
        root.AddChild(_ignoreMaintenance);
        _ignoreExternalAirlocks = new CheckBox
        {
            Text = Loc.GetString("sandbox-map-validations-ignore-external"),
            Pressed = true,
        };
        _ignoreExternalAirlocks.OnToggled += _ => Refresh();
        _ignoreBasicAirlocks = new CheckBox { Text = Loc.GetString("sandbox-map-validations-ignore-basic-airlocks") };
        _ignoreBasicAirlocks.OnToggled += _ => Refresh();
        _ignoreMaintenanceAirlocks = new CheckBox { Text = Loc.GetString("sandbox-map-validations-ignore-maintenance-airlocks") };
        _ignoreMaintenanceAirlocks.OnToggled += _ => Refresh();
        _ignoreHighSecurityAirlocks = new CheckBox { Text = Loc.GetString("sandbox-map-validations-ignore-high-security") };
        _ignoreHighSecurityAirlocks.OnToggled += _ => Refresh();
        var airlockOptions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        airlockOptions.AddChild(_ignoreExternalAirlocks);
        airlockOptions.AddChild(_ignoreBasicAirlocks);
        airlockOptions.AddChild(_ignoreMaintenanceAirlocks);
        airlockOptions.AddChild(_ignoreHighSecurityAirlocks);
        _disposals = new DisposalValidationPanel(_system);
        var refresh = new Button { Text = Loc.GetString("sandbox-map-validations-refresh") };
        refresh.OnPressed += _ =>
        {
            Refresh();
            _disposals.Refresh();
        };
        root.AddChild(refresh);
        _status = new RichTextLabel();
        _status.SetMessage(Loc.GetString("sandbox-map-validations-loading"));
        root.AddChild(_status);
        _results = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        CreateResultSection(MapValidationIssueKind.Alarm, "sandbox-map-validations-alarms-heading");
        CreateResultSection(MapValidationIssueKind.ExcessAlarmLinks, "sandbox-map-validations-excess-heading");
        CreateResultSection(MapValidationIssueKind.AirlockFirelock, "sandbox-map-validations-airlocks-heading", airlockOptions);
        _doorTiles = IoCManager.Resolve<IPrototypeManager>().EnumeratePrototypes<ContentTileDefinition>()
            .Where(tile => !tile.Abstract)
            .OrderBy(tile => tile.ID)
            .ToList();
        _doorTile = new OptionButton { Filterable = true, HorizontalExpand = true };
        for (var i = 0; i < _doorTiles.Count; i++)
        {
            var tile = _doorTiles[i];
            var name = string.IsNullOrEmpty(tile.Name) ? tile.ID : Loc.GetString(tile.Name);
            _doorTile.AddItem($"{name} ({tile.ID})", i);
        }
        _doorTile.SelectId(_doorTiles.FindIndex(tile => tile.ID == MapValidationDefaults.DoorTile));
        _doorTile.OnItemSelected += args =>
        {
            _doorTile.SelectId(args.Id);
            Refresh();
        };
        var doorOptions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        doorOptions.AddChild(new Label { Text = Loc.GetString("sandbox-map-validations-door-tile-select") });
        doorOptions.AddChild(_doorTile);
        _ignoreDoorFirelocks = new CheckBox { Text = Loc.GetString("sandbox-map-validations-door-ignore-firelocks") };
        _ignoreDoorFirelocks.OnToggled += _ => Refresh();
        doorOptions.AddChild(_ignoreDoorFirelocks);
        CreateResultSection(MapValidationIssueKind.WallTile, "sandbox-map-validations-wall-tiles-heading");
        CreateResultSection(MapValidationIssueKind.DoorTile, "sandbox-map-validations-door-tiles-heading", doorOptions);
        CreateResultSection(MapValidationIssueKind.WindowTile, "sandbox-map-validations-window-tiles-heading");
        CreateResultSection(MapValidationIssueKind.WindowEntity, "sandbox-map-validations-window-entities-heading");
        var powerOptions = new RichTextLabel { HorizontalExpand = true };
        powerOptions.SetMessage(Loc.GetString("sandbox-map-validations-power-note"));
        CreateResultSection(MapValidationIssueKind.Power, "sandbox-map-validations-power-heading", powerOptions);
        var duplicateOptions = new RichTextLabel { HorizontalExpand = true };
        duplicateOptions.SetMessage(Loc.GetString("sandbox-map-validations-duplicate-note"));
        CreateResultSection(MapValidationIssueKind.Duplicate, "sandbox-map-validations-duplicate-heading", duplicateOptions);
        CreateResultSection(MapValidationIssueKind.MisplacedItem, "sandbox-map-validations-misplaced-heading");
        _ignoreSmesBanks = new CheckBox { Text = Loc.GetString("sandbox-map-validations-names-ignore-smes-banks") };
        _ignoreSmesBanks.OnToggled += _ => Refresh();
        CreateResultSection(MapValidationIssueKind.DeviceName, "sandbox-map-validations-names-heading", _ignoreSmesBanks);
        var pipeOptions = new RichTextLabel { HorizontalExpand = true };
        pipeOptions.SetMessage(Loc.GetString("sandbox-map-validations-pipes-note"));
        CreateResultSection(MapValidationIssueKind.Pipes, "sandbox-map-validations-pipes-heading", pipeOptions);
        CreateResultSection(MapValidationIssueKind.Docking, "sandbox-map-validations-docking-heading");
        var sections = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            HorizontalExpand = true,
        };
        sections.AddChild(_results);
        sections.AddChild(CreateCollapsible(new CollapsibleHeading(Loc.GetString("sandbox-map-validations-disposals-heading")), _disposals));
        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
        scroll.AddChild(sections);
        root.AddChild(scroll);
        Contents.AddChild(root);

        _system.ResultsReceived += OnResults;
        _system.TileFixReceived += OnTileFix;
        OnClose += () =>
        {
            _system.ResultsReceived -= OnResults;
            _system.TileFixReceived -= OnTileFix;
            _disposals.Shutdown();
        };
        Refresh();
    }

    private void Refresh()
    {
        foreach (var selection in _selections.Values)
            selection.ClearControls();
        foreach (var section in _sections.Values)
            section.Content.RemoveAllChildren();
        _status.SetMessage(Loc.GetString("sandbox-map-validations-loading"));
        _system.Request(_ignoreMaintenance.Pressed, _ignoreExternalAirlocks.Pressed, _ignoreBasicAirlocks.Pressed,
            _ignoreMaintenanceAirlocks.Pressed, _ignoreHighSecurityAirlocks.Pressed, _doorTiles[_doorTile.SelectedId].ID,
            _ignoreSmesBanks.Pressed, _ignoreDoorFirelocks.Pressed);
    }

    private void OnTileFix(MapValidationTileFixResultEvent result)
    {
        if (result.Status == MapValidationStatus.Success)
        {
            _status.SetMessage(Loc.GetString("sandbox-map-validations-fix-success"));
            return;
        }

        _status.SetMessage(Loc.GetString(result.Status switch
        {
            MapValidationStatus.NoMap => "sandbox-map-validations-no-map",
            MapValidationStatus.Denied => "sandbox-map-validations-denied",
            MapValidationStatus.InvalidTile => "sandbox-map-validations-invalid-tile",
            _ => "sandbox-map-validations-fix-failed",
        }));
    }

    private void OnResults(MapValidationResultEvent result)
    {
        if (result.Status != MapValidationStatus.Success)
        {
            _status.SetMessage(Loc.GetString(result.Status switch
            {
                MapValidationStatus.NoMap => "sandbox-map-validations-no-map",
                MapValidationStatus.Denied => "sandbox-map-validations-denied",
                MapValidationStatus.InvalidTile => "sandbox-map-validations-invalid-tile",
                _ => "sandbox-map-validations-teleport-failed",
            }));
            return;
        }

        foreach (var selection in _selections.Values)
            selection.ClearControls();
        foreach (var section in _sections.Values)
            section.Content.RemoveAllChildren();
        _status.SetMessage(result.IncompleteRooms
            ? Loc.GetString("sandbox-map-validations-incomplete")
            : result.Issues.Count == 0 ? Loc.GetString("sandbox-map-validations-empty") : "");

        AddSection(result.Issues, MapValidationIssueKind.Alarm, "sandbox-map-validations-alarms-heading");
        AddSection(result.Issues, MapValidationIssueKind.ExcessAlarmLinks, "sandbox-map-validations-excess-heading");
        AddSection(result.Issues, MapValidationIssueKind.AirlockFirelock, "sandbox-map-validations-airlocks-heading");
        AddSection(result.Issues, MapValidationIssueKind.WallTile, "sandbox-map-validations-wall-tiles-heading");
        AddSection(result.Issues, MapValidationIssueKind.DoorTile, "sandbox-map-validations-door-tiles-heading");
        AddSection(result.Issues, MapValidationIssueKind.WindowTile, "sandbox-map-validations-window-tiles-heading");
        AddSection(result.Issues, MapValidationIssueKind.WindowEntity, "sandbox-map-validations-window-entities-heading");
        AddSection(result.Issues, MapValidationIssueKind.Power, "sandbox-map-validations-power-heading");
        AddSection(result.Issues, MapValidationIssueKind.Duplicate, "sandbox-map-validations-duplicate-heading");
        AddSection(result.Issues, MapValidationIssueKind.MisplacedItem, "sandbox-map-validations-misplaced-heading");
        AddSection(result.Issues, MapValidationIssueKind.DeviceName, "sandbox-map-validations-names-heading");
        AddSection(result.Issues, MapValidationIssueKind.Pipes, "sandbox-map-validations-pipes-heading");
        AddSection(result.Issues, MapValidationIssueKind.Docking, "sandbox-map-validations-docking-heading");
    }

    private void AddSection(List<MapValidationIssue> issues, MapValidationIssueKind kind, string heading)
    {
        var (title, content) = _sections[kind];
        var selection = _selections[kind];
        var occurrences = new Dictionary<(NetEntity, string), int>();
        var count = 0;
        foreach (var issue in issues)
        {
            if (issue.Kind != kind)
                continue;

            count++;
            var identity = (issue.Entity, issue.Detail);
            var occurrence = occurrences.GetValueOrDefault(identity);
            occurrences[identity] = occurrence + 1;
            string text;
            if (kind is MapValidationIssueKind.WallTile or MapValidationIssueKind.DoorTile or MapValidationIssueKind.Power or
                MapValidationIssueKind.Duplicate or MapValidationIssueKind.DeviceName or MapValidationIssueKind.Pipes or
                MapValidationIssueKind.WindowTile or MapValidationIssueKind.WindowEntity or MapValidationIssueKind.Docking or
                MapValidationIssueKind.MisplacedItem)
            {
                var problem = kind switch
                {
                    MapValidationIssueKind.WallTile => Loc.GetString("sandbox-map-validations-wall-tile-problem", ("tile", issue.Detail)),
                    MapValidationIssueKind.DoorTile => Loc.GetString("sandbox-map-validations-door-tile-problem",
                        ("tile", issue.Detail), ("expected", issue.Expected)),
                    MapValidationIssueKind.WindowEntity => Loc.GetString("sandbox-map-validations-window-entity-problem", ("entity", issue.Detail)),
                    MapValidationIssueKind.Duplicate => Loc.GetString("sandbox-map-validations-duplicate-problem", ("entity", issue.Detail)),
                    MapValidationIssueKind.MisplacedItem => Loc.GetString(issue.PlacementIssue switch
                    {
                        MapValidationPlacementIssue.Door => "sandbox-map-validations-misplaced-door",
                        MapValidationPlacementIssue.NoSupport => "sandbox-map-validations-misplaced-floating",
                        MapValidationPlacementIssue.InsideWall => "sandbox-map-validations-misplaced-inside",
                        _ => throw new ArgumentOutOfRangeException(nameof(issue.PlacementIssue)),
                    }, ("entity", issue.Detail)),
                    MapValidationIssueKind.Docking => Loc.GetString(issue.DockingIssue switch
                    {
                        MapValidationDockingIssue.MissingHighVoltage => "sandbox-map-validations-docking-hv",
                        MapValidationDockingIssue.MissingQuaternaryGate => "sandbox-map-validations-docking-quaternary-missing",
                        MapValidationDockingIssue.WrongQuaternaryGate => "sandbox-map-validations-docking-quaternary-wrong",
                        MapValidationDockingIssue.MissingQuinaryGate => "sandbox-map-validations-docking-quinary-missing",
                        MapValidationDockingIssue.WrongQuinaryGate => "sandbox-map-validations-docking-quinary-wrong",
                        MapValidationDockingIssue.ExtraGates => "sandbox-map-validations-docking-extra",
                        _ => throw new ArgumentOutOfRangeException(nameof(issue.DockingIssue)),
                    }),
                    MapValidationIssueKind.Pipes when issue.PipeIssue == MapValidationPipeIssue.MissingConnections =>
                        Loc.GetString("sandbox-map-validations-pipes-missing-connections",
                            ("directions", PipeDirectionNames(issue.MissingPipeDirections))),
                    MapValidationIssueKind.Pipes => Loc.GetString(issue.PipeIssue switch
                    {
                        MapValidationPipeIssue.Disconnected => "sandbox-map-validations-pipes-disconnected",
                        MapValidationPipeIssue.VentOnWaste => "sandbox-map-validations-pipes-vent-waste",
                        MapValidationPipeIssue.ScrubberOnDistribution => "sandbox-map-validations-pipes-scrubber-distro",
                        MapValidationPipeIssue.MixedNetwork => "sandbox-map-validations-pipes-mixed",
                        MapValidationPipeIssue.WrongFreezerVariant => "sandbox-map-validations-pipes-freezer-variant",
                        _ => throw new ArgumentOutOfRangeException(nameof(issue.PipeIssue)),
                    }),
                    MapValidationIssueKind.DeviceName => Loc.GetString(issue.NameIssue switch
                    {
                        MapValidationNameIssue.Missing => "sandbox-map-validations-names-missing",
                        MapValidationNameIssue.Default => "sandbox-map-validations-names-default",
                        MapValidationNameIssue.Duplicate => "sandbox-map-validations-names-duplicate",
                        MapValidationNameIssue.DefaultAndDuplicate => "sandbox-map-validations-names-default-duplicate",
                        _ => throw new ArgumentOutOfRangeException(nameof(issue.NameIssue)),
                    }, ("name", issue.Detail)),
                    MapValidationIssueKind.Power => Loc.GetString(issue.PowerIssue switch
                    {
                        MapValidationPowerIssue.NoNearbyProvider => "sandbox-map-validations-power-no-provider",
                        MapValidationPowerIssue.NoLowVoltageSource => "sandbox-map-validations-power-no-lv-source",
                        MapValidationPowerIssue.NoMediumVoltageSource => "sandbox-map-validations-power-no-mv-source",
                        MapValidationPowerIssue.NoHighVoltageSource => "sandbox-map-validations-power-no-hv-source",
                        _ => throw new ArgumentOutOfRangeException(nameof(issue.PowerIssue)),
                    }),
                    _ when issue.WrongTile && issue.MissingGrille =>
                        Loc.GetString("sandbox-map-validations-window-tile-and-grille-problem", ("tile", issue.Detail)),
                    _ when issue.WrongTile => Loc.GetString("sandbox-map-validations-wall-tile-problem", ("tile", issue.Detail)),
                    _ => Loc.GetString("sandbox-map-validations-window-grille-problem"),
                };
                text = Loc.GetString("sandbox-map-validations-airlock-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y), ("problem", problem));
            }
            else if (kind == MapValidationIssueKind.AirlockFirelock)
            {
                var problem = issue.GlassDoor
                    ? issue.WrongFirelock
                        ? issue.MissingFirelock ? "sandbox-map-validations-glass-mismatch" : "sandbox-map-validations-glass-extra"
                        : "sandbox-map-validations-glass-missing"
                    : issue.WrongFirelock
                        ? issue.MissingFirelock ? "sandbox-map-validations-solid-mismatch" : "sandbox-map-validations-solid-extra"
                        : "sandbox-map-validations-solid-missing";
                text = Loc.GetString("sandbox-map-validations-airlock-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y),
                    ("problem", Loc.GetString(problem)));
            }
            else if (kind == MapValidationIssueKind.ExcessAlarmLinks)
            {
                text = issue.Firelock
                    ? Loc.GetString("sandbox-map-validations-excess-firelock",
                        ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y),
                        ("air", issue.AirAlarms), ("fire", issue.FireAlarms))
                    : Loc.GetString("sandbox-map-validations-excess-air",
                        ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y),
                        ("air", issue.AirAlarms));
            }
            else if (issue.AlarmIssue == MapValidationAlarmIssue.AutoModeSpecialDevice)
            {
                text = Loc.GetString("sandbox-map-validations-airlock-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y),
                    ("problem", Loc.GetString("sandbox-map-validations-alarm-special-auto")));
            }
            else if (issue.UnlinkedAlarm)
            {
                text = Loc.GetString("sandbox-map-validations-airlock-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y),
                    ("problem", Loc.GetString("sandbox-map-validations-unlinked-alarm")));
            }
            else if (issue.Firelock)
            {
                text = Loc.GetString("sandbox-map-validations-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y), ("air", issue.AirAlarms),
                    ("fire", issue.FireAlarms), ("required", issue.RequiredFireAlarms));
            }
            else
            {
                text = Loc.GetString("sandbox-map-validations-air-row",
                    ("name", issue.Name), ("grid", issue.Grid), ("x", issue.X), ("y", issue.Y), ("air", issue.AirAlarms));
            }

            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, HorizontalExpand = true };
            var rowPanel = ValidationRowSelection<(NetEntity, string, NetEntity?, int)>.CreateRow();
            var rowKey = (issue.Entity, issue.Detail, (NetEntity?) null, occurrence);
            selection.Restore(rowKey, rowPanel);
            var label = new RichTextLabel { HorizontalExpand = true };
            label.SetMessage(text);
            row.AddChild(label);
            var teleport = new Button { Text = Loc.GetString("sandbox-map-validations-teleport") };
            teleport.OnPressed += _ =>
            {
                selection.Select(rowKey, rowPanel);
                _system.Teleport(issue.Entity);
            };
            row.AddChild(teleport);
            if (kind is MapValidationIssueKind.WallTile or MapValidationIssueKind.DoorTile)
            {
                var fix = new Button { Text = Loc.GetString("sandbox-map-validations-fix") };
                fix.OnPressed += _ => _system.FixTile(issue);
                row.AddChild(fix);
            }
            rowPanel.AddChild(row);
            content.AddChild(rowPanel);

            foreach (var alarm in issue.LinkedAlarms)
            {
                var type = Loc.GetString(alarm.Air && alarm.Fire
                    ? "sandbox-map-validations-alarm-type-both"
                    : alarm.Air ? "sandbox-map-validations-alarm-type-air" : "sandbox-map-validations-alarm-type-fire");
                var alarmText = alarm.Grid is { } grid && alarm.Tile is { } tile
                    ? Loc.GetString("sandbox-map-validations-linked-alarm",
                        ("type", type), ("name", alarm.Name), ("grid", grid), ("x", tile.X), ("y", tile.Y),
                        ("id", alarm.Entity.ToString()))
                    : Loc.GetString("sandbox-map-validations-linked-alarm-no-grid",
                        ("type", type), ("name", alarm.Name), ("id", alarm.Entity.ToString()));
                var alarmRow = new BoxContainer
                {
                    Orientation = BoxContainer.LayoutOrientation.Horizontal,
                    HorizontalExpand = true,
                    Margin = new Thickness(20, 0, 0, 0),
                };
                var alarmPanel = ValidationRowSelection<(NetEntity, string, NetEntity?, int)>.CreateRow();
                var alarmKey = (issue.Entity, issue.Detail, (NetEntity?) alarm.Entity, occurrence);
                selection.Restore(alarmKey, alarmPanel);
                var alarmLabel = new RichTextLabel { HorizontalExpand = true };
                alarmLabel.SetMessage(alarmText);
                alarmRow.AddChild(alarmLabel);
                var alarmTeleport = new Button { Text = Loc.GetString("sandbox-map-validations-teleport") };
                alarmTeleport.OnPressed += _ =>
                {
                    selection.Select(alarmKey, alarmPanel);
                    _system.Teleport(alarm.Entity);
                };
                alarmRow.AddChild(alarmTeleport);
                alarmPanel.AddChild(alarmRow);
                content.AddChild(alarmPanel);
            }
        }

        title.Title = Loc.GetString("sandbox-map-validations-section-count",
            ("heading", Loc.GetString(heading)), ("count", count));
        if (count == 0)
            content.AddChild(new Label { Text = Loc.GetString("sandbox-map-validations-section-empty") });
    }

    private static string PipeDirectionNames(PipeDirection directions)
    {
        var names = new List<string>();
        if (directions.HasDirection(PipeDirection.North))
            names.Add(Loc.GetString("sandbox-map-validations-pipes-north"));
        if (directions.HasDirection(PipeDirection.South))
            names.Add(Loc.GetString("sandbox-map-validations-pipes-south"));
        if (directions.HasDirection(PipeDirection.East))
            names.Add(Loc.GetString("sandbox-map-validations-pipes-east"));
        if (directions.HasDirection(PipeDirection.West))
            names.Add(Loc.GetString("sandbox-map-validations-pipes-west"));
        return string.Join(", ", names);
    }

    private void CreateResultSection(MapValidationIssueKind kind, string title, Control? options = null)
    {
        var heading = new CollapsibleHeading(Loc.GetString(title));
        var content = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        _sections.Add(kind, (heading, content));
        _selections.Add(kind, new());
        if (options == null)
        {
            _results.AddChild(CreateCollapsible(heading, content));
            return;
        }

        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        body.AddChild(options);
        body.AddChild(content);
        _results.AddChild(CreateCollapsible(heading, body));
    }

    private static Collapsible CreateCollapsible(CollapsibleHeading heading, Control content)
    {
        heading.AddStyleClass(ContainerButton.StyleClassButton);
        heading.HorizontalExpand = true;
        var body = new CollapsibleBody { HorizontalExpand = true };
        body.AddChild(content);
        return new Collapsible(heading, body) { HorizontalExpand = true };
    }
}
// oheligs-mapping-tricks-end
