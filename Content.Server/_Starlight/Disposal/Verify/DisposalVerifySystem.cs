using System.Linq;
using Content.Shared.Conveyor;
using Content.Shared.Disposal.Components;
using Content.Shared.Disposal.Tube;
using Content.Shared.Pinpointer;
using Content.Shared.Toilet.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.Disposal.Verify;

// oheligs-mapping-tricks: originally the single commit "sloppy" on the disposal-verify-command branch, cherry-picked here.
// Fork-owned, no upstream conflicts expected. Exposed through the verifydisposals admin command.
/// <summary>
/// Checks that a grid's disposal network works: every mailing unit can reach every other mailing unit,
/// and trash from every disposal unit reaches the disposals room.
/// Reads the network only and follows the same routing rules as the game's disposal systems.
/// </summary>
public sealed partial class DisposalVerifySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private DisposalTubeSystem _tube = default!;

    private const string DisposalsBeaconText = "station-beacon-disposals";
    private const int MaxSteps = 20000;

    private sealed record Tube(EntityUid Uid, Vector2i Tile, Direction[] Exits, HashSet<string>? RouterTags, string? Tagger, bool Entry);

    private sealed record Unit(Vector2i Tile, string Name, string? Tag, bool Mail, bool Toilet);

    // oheligs-mapping-tricks: retain the route stop for UI teleport targets.
    private sealed record MailFailure(Vector2i Source, string SourceTag, string Destination, string Reason, Vector2i Stopped);

    private sealed record RouteResult(Vector2i? Reached, string Problem, Vector2i Stopped);

    public sealed class Report
    {
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();
        // oheligs-mapping-tricks-start: structured locations share the command's exact report text with the UI.
        private readonly List<OutputLine> _errors = [];
        private readonly List<OutputLine> _warnings = [];

        public sealed record OutputLine(string Text, bool IsError, List<Vector2i> Tiles);

        public void AddError(string text, IEnumerable<Vector2i> tiles)
        {
            Errors.Add(text);
            _errors.Add(new OutputLine(text, true, tiles.Distinct().ToList()));
        }

        public void AddWarning(string text, IEnumerable<Vector2i> tiles)
        {
            Warnings.Add(text);
            _warnings.Add(new OutputLine($"Warning: {text}", false, tiles.Distinct().ToList()));
        }

        public List<OutputLine> GetOutputLines()
        {
            var lines = new List<OutputLine>();
            if (DisposalsEnd is { } end)
                lines.Add(new OutputLine($"End of disposals detected at tile {end} ({DisposalsEndReason}).", false, [end]));

            lines.AddRange(_errors);
            lines.AddRange(_warnings);
            if (Errors.Count > 0)
                return lines;

            lines.Add(new OutputLine($"Checked {TrashRoutesChecked} disposal units ({TrashRoutesFailed} failed) " +
                                     $"and {MailRoutesChecked} mail routes between {MailUnits} mailing units ({MailRoutesFailed} failed).", false, []));
            lines.Add(new OutputLine(Success ? "Disposals network OK." : "Disposals network has problems, see the warnings above.", false, []));
            return lines;
        }
        // oheligs-mapping-tricks-end
        public Vector2i? DisposalsEnd;
        public string? DisposalsEndReason;
        public int MailUnits;
        public int MailRoutesChecked;
        public int MailRoutesFailed;
        public int TrashRoutesChecked;
        public int TrashRoutesFailed;
        public bool Success => Errors.Count == 0 && MailRoutesFailed == 0 && TrashRoutesFailed == 0;
    }

    public Report Verify(EntityUid gridUid, bool ignoreToilets = false)
    {
        var report = new Report();
        if (!TryComp(gridUid, out MapGridComponent? grid))
        {
            report.AddError($"{ToPrettyString(gridUid)} is not a grid.", []); // oheligs-mapping-tricks
            return report;
        }

        // AllEntityQuery so uninitialized (paused) maps work as well.
        var tubes = new Dictionary<Vector2i, List<Tube>>();
        var tubeQuery = AllEntityQuery<DisposalTubeComponent, TransformComponent>();
        while (tubeQuery.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.GridUid != gridUid || !xform.Anchored)
                continue;

            var tile = _map.CoordinatesToTile(gridUid, grid, xform.Coordinates);
            var router = TryComp(uid, out DisposalRouterComponent? routerComp) ? routerComp.Tags : null;
            var tagger = TryComp(uid, out DisposalTaggerComponent? taggerComp) && taggerComp.Tag.Length > 0 ? taggerComp.Tag : null;
            if (!tubes.TryGetValue(tile, out var list))
                tubes[tile] = list = new List<Tube>();

            list.Add(new Tube(uid, tile, _tube.GetTubeConnectableDirections((uid, comp)), router, tagger, HasComp<DisposalEntryComponent>(uid)));
        }

        var units = new List<Unit>();
        var unitQuery = AllEntityQuery<DisposalUnitComponent, TransformComponent>();
        while (unitQuery.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid != gridUid || !xform.Anchored)
                continue;

            var mail = TryComp(uid, out MailingUnitComponent? mailing);
            units.Add(new Unit(_map.CoordinatesToTile(gridUid, grid, xform.Coordinates), MetaData(uid).EntityName,
                mailing?.Tag, mail, HasComp<ToiletComponent>(uid)));
        }

        var unitTiles = units.Select(u => u.Tile).ToHashSet();
        var conveyorTiles = new HashSet<Vector2i>();
        var conveyorQuery = AllEntityQuery<ConveyorComponent, TransformComponent>();
        while (conveyorQuery.MoveNext(out _, out var xform))
        {
            if (xform.GridUid == gridUid && xform.Anchored)
                conveyorTiles.Add(_map.CoordinatesToTile(gridUid, grid, xform.Coordinates));
        }

        var beacons = new List<Vector2i>();
        var beaconQuery = AllEntityQuery<NavMapBeaconComponent, TransformComponent>();
        while (beaconQuery.MoveNext(out _, out var beacon, out var xform))
        {
            if (xform.GridUid != gridUid || beacon.DefaultText != DisposalsBeaconText)
                continue;

            beacons.Add(_map.CoordinatesToTile(gridUid, grid, xform.Coordinates));
        }

        if (!TryFindDisposalsEnd(tubes, unitTiles, conveyorTiles, beacons, report, out var end))
            return report;

        report.DisposalsEnd = end.Tile;

        if (ignoreToilets)
            units.RemoveAll(unit => unit.Toilet);

        var taggerTags = tubes.Values.SelectMany(l => l).Where(t => t.Tagger != null).Select(t => t.Tagger!).ToHashSet();
        VerifyTrash(tubes, units, end, taggerTags, report);
        VerifyMail(tubes, units, report);
        return report;
    }

    private bool TryFindDisposalsEnd(
        Dictionary<Vector2i, List<Tube>> tubes,
        HashSet<Vector2i> unitTiles,
        HashSet<Vector2i> conveyorTiles,
        List<Vector2i> beacons,
        Report report,
        out Tube end)
    {
        end = default!;
        var candidates = tubes.Values
            .SelectMany(l => l)
            .Where(t => t.Entry && !unitTiles.Contains(t.Tile))
            .ToList();

        if (candidates.Count == 0)
        {
            report.AddError("No disposals trunk without a disposal unit on top of it was found, so the end of disposals can't be detected.", []); // oheligs-mapping-tricks
            return false;
        }

        var reason = "the only trunk that is not under a disposal unit";
        if (candidates.Count > 1)
        {
            var onConveyor = candidates.Where(t => conveyorTiles.Contains(t.Tile)).ToList();
            if (onConveyor.Count > 0)
            {
                reason = $"one of {candidates.Count} trunks without a unit, chosen for being under a conveyor belt";
                candidates = onConveyor;
            }
        }

        if (candidates.Count > 1)
        {
            if (beacons.Count == 0)
            {
                // oheligs-mapping-tricks-start: retain candidate locations for the validation UI.
                report.AddError($"{candidates.Count} candidate trunks remain ({string.Join(", ", candidates.Select(t => t.Tile))}) and the grid has no Disposals station beacon to choose between them.",
                    candidates.Select(t => t.Tile));
                // oheligs-mapping-tricks-end
                return false;
            }

            var count = candidates.Count;
            candidates = candidates
                .OrderBy(t => beacons.Min(b => (b - t.Tile).Length))
                .ThenBy(t => t.Tile.X)
                .ThenBy(t => t.Tile.Y)
                .ToList();
            reason = $"closest of {count} candidate trunks to the Disposals station beacon";
        }

        end = candidates[0];
        report.DisposalsEndReason = reason;
        return true;
    }

    private void VerifyTrash(Dictionary<Vector2i, List<Tube>> tubes, List<Unit> units, Tube end, HashSet<string> taggerTags, Report report)
    {
        // Mailing units are mail-only and are not expected to reach disposals, so they are checked by VerifyMail.
        foreach (var unit in units.Where(u => !u.Mail).OrderBy(u => u.Tile.X).ThenBy(u => u.Tile.Y))
        {
            report.TrashRoutesChecked++;

            var result = Simulate(tubes, unit.Tile, null);
            if (result.Reached == end.Tile)
                continue;

            // If routing relies on pipe taggers, find out what the trash would do had it been tagged.
            var tagged = taggerTags.Any(t => Simulate(tubes, unit.Tile, t).Reached == end.Tile);

            report.TrashRoutesFailed++;
            // oheligs-mapping-tricks-start: expose both the source and route stop to the validation UI.
            report.AddWarning($"Disposal unit '{unit.Name}' at {unit.Tile} does not reach disposals: {Describe(result)}{(tagged ? " It does reach it when tagged, so a pipe tagger is probably missing." : "")}",
                [unit.Tile, result.Stopped]);
            // oheligs-mapping-tricks-end
        }
    }

    private void VerifyMail(Dictionary<Vector2i, List<Tube>> tubes, List<Unit> units, Report report)
    {
        var mailUnits = units.Where(u => u.Mail).OrderBy(u => u.Tile.X).ThenBy(u => u.Tile.Y).ToList();
        report.MailUnits = mailUnits.Count;

        foreach (var unit in mailUnits.Where(u => string.IsNullOrEmpty(u.Tag)))
        {
            report.AddWarning($"Mailing unit '{unit.Name}' at {unit.Tile} has no tag, so it can't be mailed to and is not checked.", [unit.Tile]); // oheligs-mapping-tricks
        }

        var tagged = mailUnits.Where(u => !string.IsNullOrEmpty(u.Tag)).ToList();
        foreach (var group in tagged.GroupBy(u => u.Tag!).Where(g => g.Count() > 1))
        {
            // oheligs-mapping-tricks-start: expose every affected mailing unit.
            report.AddWarning($"Mailing units {string.Join(", ", group.Select(u => u.Tile))} share the tag '{group.Key}'; mail to it is accepted at any of them.",
                group.Select(u => u.Tile));
            // oheligs-mapping-tricks-end
        }

        var failures = new List<MailFailure>();
        var tags = tagged.Select(u => u.Tag!).Distinct().OrderBy(t => t).ToList();
        foreach (var source in tagged)
        {
            foreach (var tag in tags)
            {
                if (tag == source.Tag)
                    continue;

                report.MailRoutesChecked++;
                var result = Simulate(tubes, source.Tile, tag);
                if (result.Reached is { } reached && tagged.Any(u => u.Tile == reached && u.Tag == tag))
                    continue;

                report.MailRoutesFailed++;
                failures.Add(new MailFailure(source.Tile, source.Tag!, tag, Describe(result), result.Stopped)); // oheligs-mapping-tricks
            }
        }

        foreach (var destination in tags)
        {
            var senders = tagged.Count(u => u.Tag != destination);
            var failed = failures.Where(f => f.Destination == destination).ToList();
            if (failed.Count == 0)
                continue;

            var places = string.Join(", ", tagged.Where(u => u.Tag == destination).Select(u => u.Tile));
            // oheligs-mapping-tricks-start: keep destination, source and route stop locations for UI navigation.
            var locations = tagged.Where(u => u.Tag == destination).Select(u => u.Tile)
                .Concat(failed.SelectMany(f => new[] { f.Source, f.Stopped }));
            if (failed.Count == senders)
            {
                report.AddWarning($"Mailing unit '{destination}' at {places} cannot be reached from ANY other mailing unit. Example: {failed[0].Reason}", locations);
            }
            else
            {
                var from = string.Join(", ", failed.Select(f => $"'{f.SourceTag}' {f.Source}"));
                report.AddWarning($"Mailing unit '{destination}' at {places} cannot be reached from {failed.Count} of {senders} mailing units: {from}.", locations);
            }
            // oheligs-mapping-tricks-end
        }

        foreach (var source in tagged)
        {
            var failed = failures.Count(f => f.Source == source.Tile && f.SourceTag == source.Tag);
            var total = tags.Count(t => t != source.Tag);
            if (failed > 0 && failed == total)
                report.AddWarning($"Mailing unit '{source.Tag}' at {source.Tile} cannot send to ANY other mailing unit.", [source.Tile]); // oheligs-mapping-tricks
            else if (failed > 0)
                report.AddWarning($"Mailing unit '{source.Tag}' at {source.Tile} cannot send to {failed} of {total} other mailing units.", [source.Tile]); // oheligs-mapping-tricks
        }
    }

    private static string Describe(RouteResult result) => result.Reached != null
        ? $"it ended at {result.Reached} instead."
        : $"{result.Problem} at {result.Stopped}.";

    /// <summary>
    /// Follows a holder from the trunk at <paramref name="start"/> and returns the tile where it leaves the network.
    /// </summary>
    /// <remarks>
    /// This is a standalone re-implementation of the game's holder movement, it does NOT call the real disposal systems.
    /// If disposal routing changes in the game, update this method and <see cref="ChooseNext"/> to match.
    /// The real code to compare against:
    /// SharedDisposalHolderSystem (movement, tags, loop escape), DisposalTubeSystem (SelectNextDirection, CanConnect),
    /// DisposalRouterSystem (OnGetRouterNextDirection) and DisposalTaggerSystem (OnGetTaggerNextDirection).
    /// </remarks>
    private static RouteResult Simulate(Dictionary<Vector2i, List<Tube>> tubes, Vector2i start, string? target)
    {
        // Assumption: a mailing unit adds its destination as a tag on flush (SharedMailingUnitSystem, BeforeDisposalFlushEvent)
        // and plain disposal units add none. The extra "mail" tag it also adds is ignored, as no router matches it.
        var tags = new HashSet<string>();
        if (target != null)
            tags.Add(target);

        if (!tubes.TryGetValue(start, out var startList) || startList.FirstOrDefault(t => t.Entry) is not { } tube)
            return new RouteResult(null, "the unit has no trunk under it", start);

        // Assumption: routing depends only on the tube, the direction of travel and the tags, so revisiting the same
        // state means a loop. The real holder has random loop escapes that this ignores (it would let the item out of a loop).
        var seen = new HashSet<(EntityUid, Direction, string)>();
        var incoming = Direction.Invalid;

        for (var step = 0; step < MaxSteps; step++)
        {
            if (!seen.Add((tube.Uid, incoming, string.Join(",", tags.Order()))))
                return new RouteResult(null, "the route loops forever", tube.Tile);

            var next = ChooseNext(tube, incoming, tags);

            // Assumption: a tagger only ever adds its tag (never replaces or removes tags), and does so after
            // the exit is chosen, like DisposalTaggerSystem running after DisposalTubeSystem.
            if (tube.Tagger != null)
                tags.Add(tube.Tagger);

            if (next == Direction.Invalid)
                return new RouteResult(tube.Tile, string.Empty, tube.Tile);

            // Assumption: a tube connects to a neighbour only if that tube is anchored and has an exit facing back,
            // see DisposalTubeSystem.GetTubeInDirection. Several tubes can share a tile on handmade maps, any matching one counts.
            var neighbour = tube.Tile + next.ToIntVec();
            var found = tubes.TryGetValue(neighbour, out var list)
                ? list.FirstOrDefault(t => t.Exits.Contains(next.GetOpposite()))
                : null;

            if (found == null)
            {
                // Assumption: a holder that has no tube to move into leaves the network here, which is how trash reaches
                // the end trunk. The real game also breaks the pipe and expels the contents if the tube is hidden under a tile.
                return new RouteResult(tube.Tile, string.Empty, tube.Tile);
            }

            tube = found;
            incoming = next;
        }

        return new RouteResult(null, "the route is too long", tube.Tile);
    }

    /// <summary>
    /// Mirrors the exit selection of the real tubes. Exit order matters: Exits are rotated with the tube and
    /// index 0 is the default exit, index 1 is the side, and for 3-exit tubes index 2 is the 180 degree one.
    /// Mirrors DisposalTubeSystem.SelectNextDirection and DisposalRouterSystem.OnGetRouterNextDirection.
    /// </summary>
    private static Direction ChooseNext(Tube tube, Direction incoming, HashSet<string> tags)
    {
        var exits = tube.Exits;
        if (exits.Length == 0)
            return Direction.Invalid;

        // Router: Starlight behaviour. A holder whose tags match the router (or any tag at all for a "*" wildcard router)
        // uses the normal selection below. Anything else is sent to exits[2], unless it came in from that side, then exits[1].
        // Entry direction is NOT considered for matching holders. Older behaviour (commit 31ebdaf1f7) checked the entry
        // direction before the tags, so if routers get changed back, this is the place to change.
        if (tube.RouterTags != null && exits.Length >= 3
            && !tube.RouterTags.Overlaps(tags)
            && !(tube.RouterTags.Contains("*") && tags.Count > 0))
        {
            var cameFrom = incoming.GetOpposite();
            return cameFrom == Direction.Invalid || cameFrom != exits[2] ? exits[2] : exits[1];
        }

        // Default selection: the first exit, unless the holder is coming back in through it. Then exits[1] for
        // 2-exit tubes, or exits[2] for 3+ exit tubes (the real code used to pick randomly, Starlight made it fixed
        // and relies on the 180 degree exit being defined 3rd).
        var next = exits[0];
        return exits.Length switch
        {
            1 => next.GetOpposite() == incoming ? Direction.Invalid : next,
            2 => next.GetOpposite() == incoming ? exits[1] : next,
            _ => next.GetOpposite() == incoming ? exits[2] : next,
        };
    }
}
