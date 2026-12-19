// oheligs-mapping-tricks-start: fork-owned UI bridge for the verifydisposals mapping command.
// Merge context: use the same verifier/report as the command, and keep Mapping permission and
// same-map, report-target-only teleport checks when updating sandbox or disposal systems.
using System.Linq;
using Content.Server._Starlight.Disposal.Verify;
using Content.Shared._Starlight.MapValidation;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._Starlight.MapValidation;

public sealed partial class MapValidationSystem
{
    [Dependency] private DisposalVerifySystem _disposalVerify = default!;
    [Dependency] private IPlayerManager _players = default!;

    private readonly Dictionary<NetUserId, (EntityUid Grid, HashSet<Vector2i> Tiles)> _disposalTargets = [];

    private void InitializeDisposalValidation()
    {
        SubscribeNetworkEvent<RequestDisposalGridsEvent>(OnDisposalGridsRequest);
        SubscribeNetworkEvent<RequestDisposalValidationEvent>(OnDisposalValidationRequest);
        SubscribeNetworkEvent<DisposalValidationTeleportEvent>(OnDisposalTeleport);
        _players.PlayerStatusChanged += OnDisposalPlayerStatusChanged;
    }

    private void ShutdownDisposalValidation()
    {
        _players.PlayerStatusChanged -= OnDisposalPlayerStatusChanged;
        _disposalTargets.Clear();
    }

    private void OnDisposalPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus is SessionStatus.Disconnected or SessionStatus.Zombie)
            _disposalTargets.Remove(args.Session.UserId);
    }

    private void OnDisposalGridsRequest(RequestDisposalGridsEvent ev, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        _disposalTargets.Remove(session.UserId);
        var status = DisposalAccess(session, out var player);
        if (status != MapValidationStatus.Success)
        {
            RaiseNetworkEvent(new DisposalGridsEvent(status, [], null), session);
            return;
        }

        var xform = Transform(player);
        var grids = _map.GetAllGrids(xform.MapID)
            .OrderBy(grid => MetaData(grid.Owner).EntityName)
            .ThenBy(grid => grid.Owner)
            .Select(grid => new DisposalGrid(GetNetEntity(grid.Owner), MetaData(grid.Owner).EntityName))
            .ToList();
        var current = xform.GridUid is { } gridUid ? GetNetEntity(gridUid) : (NetEntity?) null;
        RaiseNetworkEvent(new DisposalGridsEvent(MapValidationStatus.Success, grids, current), session);
    }

    private void OnDisposalValidationRequest(RequestDisposalValidationEvent ev, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        _disposalTargets.Remove(session.UserId);
        var status = DisposalGridAccess(session, ev.Grid, out _, out var grid);
        if (status != MapValidationStatus.Success)
        {
            RaiseNetworkEvent(new DisposalValidationResultEvent(status, ev.Grid, []), session);
            return;
        }

        var lines = _disposalVerify.Verify(grid, ev.IgnoreToilets).GetOutputLines()
            .Select(line => new DisposalValidationLine(line.Text, line.IsError, line.Tiles))
            .ToList();
        _disposalTargets[session.UserId] = (grid, lines.SelectMany(line => line.Tiles).ToHashSet());
        RaiseNetworkEvent(new DisposalValidationResultEvent(MapValidationStatus.Success, ev.Grid, lines), session);
    }

    private void OnDisposalTeleport(DisposalValidationTeleportEvent ev, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var status = DisposalGridAccess(session, ev.Grid, out var player, out var grid);
        if (status != MapValidationStatus.Success ||
            !_disposalTargets.TryGetValue(session.UserId, out var targets) ||
            targets.Grid != grid || !targets.Tiles.Contains(ev.Tile) ||
            !TryComp<MapGridComponent>(grid, out var gridComp) ||
            !_map.TryGetTileRef(grid, gridComp, ev.Tile, out var tile) || tile.Tile.IsEmpty)
        {
            RaiseNetworkEvent(new DisposalValidationResultEvent(
                status == MapValidationStatus.Success ? MapValidationStatus.TeleportFailed : status, ev.Grid, []), session);
            return;
        }

        Teleport(player, _map.GridTileToLocal(grid, gridComp, ev.Tile));
    }

    private MapValidationStatus DisposalAccess(ICommonSession session, out EntityUid player)
    {
        player = default;
        if (!_admin.HasAdminFlag(session, AdminFlags.Mapping))
            return MapValidationStatus.Denied;
        if (session.AttachedEntity is not { } attached || Transform(attached).MapID == MapId.Nullspace)
            return MapValidationStatus.NoMap;

        player = attached;
        return MapValidationStatus.Success;
    }

    private MapValidationStatus DisposalGridAccess(ICommonSession session, NetEntity netGrid, out EntityUid player, out EntityUid grid)
    {
        grid = default;
        var status = DisposalAccess(session, out player);
        if (status != MapValidationStatus.Success)
            return status;
        if (!TryGetEntity(netGrid, out var uid) || TerminatingOrDeleted(uid.Value) ||
            !HasComp<MapGridComponent>(uid) || Transform(uid.Value).MapID != Transform(player).MapID)
            return MapValidationStatus.InvalidGrid;

        grid = uid.Value;
        return MapValidationStatus.Success;
    }
}
// oheligs-mapping-tricks-end
