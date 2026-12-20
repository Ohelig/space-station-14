// oheligs-mapping-tricks-start: fork-owned client network bridge for the sandbox map validation window.
// Merge context: validation, disposal, tile-fix, and teleport events are shared with the server
// MapValidationSystem; keep their shared contract and MapValidationWindow in sync.
using Content.Shared._Starlight.MapValidation;

namespace Content.Client._Starlight.MapValidation;

public sealed class MapValidationSystem : EntitySystem
{
    public event Action<MapValidationResultEvent>? ResultsReceived;
    public event Action<MapValidationTileFixResultEvent>? TileFixReceived;
    public event Action<DisposalGridsEvent>? DisposalGridsReceived;
    public event Action<DisposalValidationResultEvent>? DisposalResultsReceived;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<MapValidationResultEvent>(OnResults);
        SubscribeNetworkEvent<MapValidationTileFixResultEvent>(OnTileFix);
        SubscribeNetworkEvent<DisposalGridsEvent>(OnDisposalGrids);
        SubscribeNetworkEvent<DisposalValidationResultEvent>(OnDisposalResults);
    }

    private void OnResults(MapValidationResultEvent ev) => ResultsReceived?.Invoke(ev);
    private void OnTileFix(MapValidationTileFixResultEvent ev) => TileFixReceived?.Invoke(ev);
    private void OnDisposalGrids(DisposalGridsEvent ev) => DisposalGridsReceived?.Invoke(ev);
    private void OnDisposalResults(DisposalValidationResultEvent ev) => DisposalResultsReceived?.Invoke(ev);

    public void Request(
        bool ignoreMaintenance,
        bool ignoreExternalAirlocks,
        bool ignoreBasicAirlocks = false,
        bool ignoreMaintenanceAirlocks = false,
        bool ignoreHighSecurityAirlocks = false,
        string doorTile = MapValidationDefaults.DoorTile,
        bool ignoreSmesBanks = false,
        bool ignoreDoorFirelocks = false)
        => RaiseNetworkEvent(new RequestMapValidationEvent(ignoreMaintenance, ignoreExternalAirlocks,
            ignoreBasicAirlocks, ignoreMaintenanceAirlocks, ignoreHighSecurityAirlocks, doorTile, ignoreSmesBanks,
            ignoreDoorFirelocks));

    public void Teleport(NetEntity entity) => RaiseNetworkEvent(new MapValidationTeleportEvent(entity));
    public void FixTile(MapValidationIssue issue)
    {
        if (issue.GridEntity is not { } grid)
            throw new InvalidOperationException("Tile validation issue has no grid.");
        RaiseNetworkEvent(new MapValidationTileFixEvent(issue.Entity, grid, new Vector2i(issue.X, issue.Y),
            issue.Kind, issue.Detail, issue.Kind == MapValidationIssueKind.DoorTile ? issue.Expected : MapValidationDefaults.DoorTile));
    }
    public void RequestDisposalGrids() => RaiseNetworkEvent(new RequestDisposalGridsEvent());
    public void VerifyDisposals(NetEntity grid, bool ignoreToilets = false)
        => RaiseNetworkEvent(new RequestDisposalValidationEvent(grid, ignoreToilets));
    public void TeleportDisposal(NetEntity grid, Vector2i tile) => RaiseNetworkEvent(new DisposalValidationTeleportEvent(grid, tile));
}
// oheligs-mapping-tricks-end
