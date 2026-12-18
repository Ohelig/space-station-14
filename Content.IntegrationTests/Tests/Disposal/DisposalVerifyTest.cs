using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.Disposal.Verify;
using Content.Shared.Disposal.Tube;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Disposal;

// oheligs-mapping-tricks: tests for DisposalVerifySystem (disposal-verify-command work).
[TestFixture]
public sealed class DisposalVerifyTest : GameTest
{
    private const int Length = 4;

    // Lays a straight line of pipe starting at the origin: a trunk under a unit, then pipes, then an end trunk.
    private (Vector2i End, Vector2i Step) BuildLine(Entity<Robust.Shared.Map.Components.MapGridComponent> grid, Tile tile, string unit, string? endUnit, int gapAt)
    {
        var entMan = Server.EntMan;
        var mapSystem = entMan.System<SharedMapSystem>();
        var tubeSystem = entMan.System<DisposalTubeSystem>();

        EntityUid SpawnAt(string prototype, Vector2i tile) =>
            entMan.SpawnAttachedTo(prototype, mapSystem.GridTileToLocal(grid, grid.Comp, tile));

        for (var i = -Length - 1; i <= 1; i++)
        {
            mapSystem.SetTile(grid, grid.Comp, new Vector2i(0, i), tile);
        }

        var start = SpawnAt("DisposalTrunk", Vector2i.Zero);
        var exit = tubeSystem.GetTubeConnectableDirections((start, entMan.GetComponent<DisposalTubeComponent>(start)))[0];
        var step = exit.ToIntVec();

        SpawnAt(unit, Vector2i.Zero);
        for (var i = 1; i < Length; i++)
        {
            if (i == gapAt)
                continue;

            SpawnAt("DisposalPipe", step * i);
        }

        var end = step * Length;
        var endTrunk = SpawnAt("DisposalTrunk", end);
        entMan.GetComponent<TransformComponent>(endTrunk).LocalRotation = Angle.FromDegrees(180);
        if (endUnit != null)
        {
            SpawnAt(endUnit, end);

            // The line has trunks under units only, so add a separate disposals room trunk.
            mapSystem.SetTile(grid, grid.Comp, new Vector2i(1, 0), tile);
            SpawnAt("DisposalTrunk", new Vector2i(1, 0));
        }

        return (end, step);
    }

    private async Task<DisposalVerifySystem.Report> Run(string unit, string? endUnit, int gapAt, bool initialized)
    {
        var map = await Pair.CreateTestMap(initialized);
        DisposalVerifySystem.Report report = default!;
        await Server.WaitAssertion(() =>
        {
            BuildLine(map.Grid, map.Tile.Tile, unit, endUnit, gapAt);
            report = Server.EntMan.System<DisposalVerifySystem>().Verify(map.Grid);
        });
        return report;
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TrashReachingDisposalsPasses(bool initialized)
    {
        var report = await Run("DisposalUnit", null, -1, initialized);
        Assert.That(report.Errors, Is.Empty);
        Assert.That(report.DisposalsEnd, Is.Not.Null);
        Assert.That(report.TrashRoutesChecked, Is.EqualTo(1));
        Assert.That(report.TrashRoutesFailed, Is.Zero, string.Join("\n", report.Warnings));
    }

    [Test]
    public async Task BrokenPipeIsReported()
    {
        var report = await Run("DisposalUnit", null, 2, true);
        Assert.That(report.TrashRoutesFailed, Is.EqualTo(1));
        Assert.That(report.Warnings, Has.Some.Contains("does not reach disposals"));
    }

    [Test]
    public async Task MailUnitsReachEachOther()
    {
        var report = await Run("MailingUnitMedical", "MailingUnitChemistry", -1, true);
        Assert.That(report.MailRoutesChecked, Is.EqualTo(2));
        Assert.That(report.MailRoutesFailed, Is.Zero, string.Join("\n", report.Warnings));
    }

    [Test]
    public async Task UnreachableMailUnitIsReported()
    {
        var report = await Run("MailingUnitMedical", "MailingUnitChemistry", 2, true);
        Assert.That(report.MailRoutesFailed, Is.EqualTo(2));
        Assert.That(report.Warnings, Has.Some.Contains("cannot be reached from ANY"));
        Assert.That(report.Warnings, Has.Some.Contains("cannot send to ANY"));
    }

    // oheligs-mapping-tricks-start: verify the command's report text and navigable locations stay in sync.
    [Test]
    public async Task BrokenRoutesExposeReportTargets()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (end, step) = BuildLine(map.Grid, map.Tile.Tile, "DisposalUnit", null, 2);
            var report = Server.System<DisposalVerifySystem>().Verify(map.Grid);
            var lines = report.GetOutputLines();
            Assert.That(lines.Select(line => line.Text), Is.EqualTo(new[]
            {
                $"End of disposals detected at tile {end} (the only trunk that is not under a disposal unit).",
                $"Warning: {report.Warnings.Single()}",
                "Checked 1 disposal units (1 failed) and 0 mail routes between 0 mailing units (0 failed).",
                "Disposals network has problems, see the warnings above.",
            }));
            Assert.That(lines[0].Tiles, Is.EqualTo(new[] { end }));
            Assert.That(lines[1].Tiles, Is.EquivalentTo(new[] { Vector2i.Zero, step }));
            Assert.That(lines.All(line => !line.IsError), Is.True);
        });
    }

    [Test]
    public async Task AmbiguousEndTrunksExposeCandidates()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var candidates = new[] { Vector2i.Zero, new Vector2i(1, 0) };
            foreach (var tile in candidates)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, tile, map.Tile.Tile);
                SEntMan.SpawnAttachedTo("DisposalTrunk", maps.GridTileToLocal(map.Grid, map.Grid.Comp, tile));
            }

            var report = Server.System<DisposalVerifySystem>().Verify(map.Grid);
            var line = report.GetOutputLines().Single();
            Assert.That(line.Text, Is.EqualTo(report.Errors.Single()));
            Assert.That(line.Text, Does.Contain("2 candidate trunks remain"));
            Assert.That(line.IsError, Is.True);
            Assert.That(line.Tiles, Is.EquivalentTo(candidates));
        });
    }

    [Test]
    public async Task BrokenMailRoutesExposeSourcesDestinationsAndStops()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (end, step) = BuildLine(map.Grid, map.Tile.Tile, "MailingUnitMedical", "MailingUnitChemistry", 2);
            var report = Server.System<DisposalVerifySystem>().Verify(map.Grid);
            var lines = report.GetOutputLines();
            var unreachable = lines.Where(line => line.Text.Contains("cannot be reached from ANY")).ToList();
            Assert.That(unreachable, Has.Count.EqualTo(2));
            Assert.That(unreachable.Single(line => line.Tiles.Contains(step)).Tiles,
                Is.EquivalentTo(new[] { Vector2i.Zero, end, step }));
            Assert.That(unreachable.Single(line => line.Tiles.Contains(step * 3)).Tiles,
                Is.EquivalentTo(new[] { Vector2i.Zero, end, step * 3 }));
            Assert.That(lines.Where(line => line.Text.Contains("cannot send to ANY"))
                .SelectMany(line => line.Tiles), Is.EquivalentTo(new[] { Vector2i.Zero, end }));
        });
    }
    // oheligs-mapping-tricks-end
}
