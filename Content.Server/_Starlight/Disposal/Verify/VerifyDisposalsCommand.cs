using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.Disposal.Verify;

// oheligs-mapping-tricks: part of the disposal-verify-command work; see DisposalVerifySystem.
/// <summary>
/// Checks that every mailing unit can reach every other one, and that all disposal units reach the disposals room.
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class VerifyDisposalsCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;

    public string Command => "verifydisposals";
    public string Description => "Verifies that all mailing units can reach each other and all disposal units reach the disposals room.";
    public string Help => $"{Command} <gridId>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError($"Expected 1 argument.\n{Help}");
            return;
        }

        if (!NetEntity.TryParse(args[0], out var netEntity) || !_entities.TryGetEntity(netEntity, out var gridUid))
        {
            shell.WriteError($"Failed to parse grid id '{args[0]}'.");
            return;
        }

        if (!_entities.HasComponent<MapGridComponent>(gridUid))
        {
            shell.WriteError($"Entity '{args[0]}' is not a grid.");
            return;
        }

        var report = _entities.System<DisposalVerifySystem>().Verify(gridUid.Value);

        // oheligs-mapping-tricks-start: share formatted output with the map validation UI.
        foreach (var line in report.GetOutputLines())
        {
            if (line.IsError)
                shell.WriteError(line.Text);
            else
                shell.WriteLine(line.Text);
        }
        // oheligs-mapping-tricks-end
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1 || shell.Player?.AttachedEntity is not { } attached)
            return CompletionResult.Empty;

        var map = _entities.GetComponent<TransformComponent>(attached).MapID;
        var mapSystem = _entities.System<SharedMapSystem>();
        return CompletionResult.FromOptions(mapSystem.GetAllGrids(map)
            .OrderBy(g => g.Owner)
            .Select(g => new CompletionOption(
                g.Owner.ToString(),
                $"{_entities.GetComponent<MetaDataComponent>(g.Owner).EntityName} - Map {map}")));
    }
}
