using System.Threading.Channels;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public sealed class StockfishIntelligenceTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string EnPassantFen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string WhiteInCheckFen = "4k3/8/8/8/8/8/4r3/4K3 w - - 0 1";
    private const string BlackInCheckFen = "4k3/8/8/8/8/8/4R3/4K3 b - - 0 1";

    private static IConfiguration BuildConfig() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Stockfish:MultiPV"] = "3",
            ["Stockfish:Depth"] = "12",
            ["Stockfish:MoveTimeMs"] = "600",
            ["Stockfish:Threads"] = "4",
            ["Stockfish:HashMB"] = "256",
            ["Stockfish:TimeoutMs"] = "5000"
        }).Build();

    [Theory]
    [InlineData("beginner", true, 1350, 20)]
    [InlineData("club", true, 1800, 20)]
    [InlineData("master", true, 2200, 20)]
    [InlineData("gm", true, 2600, 20)]
    [InlineData("max", false, 3190, 20)]
    public async Task ApplyOptionsAsync_SkillProfiles_EmitExactUciCommands(
        string profile,
        bool expectedLimitStrength,
        int expectedElo,
        int expectedSkillLevel)
    {
        var sentCommands = new List<string>();
        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd => sentCommands.Add(cmd),
            waitReadyOverride: (_, _) => Task.FromResult(true),
            logicalCoresOverride: 8);

        var policy = EffectiveAnalysisPolicy.Resolve(new KazakSettings { EngineSkillProfile = profile });
        await service.ApplyOptionsAsync(policy.EffectiveEngineOptions.ToEngineOptions());

        var active = service.GetActiveOptions();
        Assert.Equal(profile, active.SkillProfile);
        Assert.Equal(expectedLimitStrength, active.LimitStrength);
        Assert.Equal(expectedElo, active.UciElo);
        Assert.Equal(expectedSkillLevel, active.SkillLevel);

        if (expectedLimitStrength)
        {
            Assert.Equal(
                [
                    "setoption name UCI_LimitStrength value true",
                    $"setoption name UCI_Elo value {expectedElo}",
                    "isready"
                ],
                sentCommands);
        }
        else
        {
            // "max" matches startup defaults -> diff-only emits ZERO commands!
            Assert.Empty(sentCommands);
        }
    }

    [Fact]
    public async Task ApplyOptionsAsync_CustomSkillAndDiffOnlyEmission_AvoidsRedundantCommandsAndHashFlush()
    {
        var sentCommands = new List<string>();
        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd => sentCommands.Add(cmd),
            waitReadyOverride: (_, _) => Task.FromResult(true),
            logicalCoresOverride: 8);

        // 1. Transition max -> beginner
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(
            new KazakSettings { EngineSkillProfile = "beginner" }).EffectiveEngineOptions.ToEngineOptions());
        Assert.Equal(
            [
                "setoption name UCI_LimitStrength value true",
                "setoption name UCI_Elo value 1350",
                "isready"
            ],
            sentCommands);

        // 2. Re-apply identical beginner -> ZERO commands emitted!
        sentCommands.Clear();
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(
            new KazakSettings { EngineSkillProfile = "beginner" }).EffectiveEngineOptions.ToEngineOptions());
        Assert.Empty(sentCommands);

        // 3. Transition beginner -> club -> ONLY UCI_Elo changes!
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(
            new KazakSettings { EngineSkillProfile = "club" }).EffectiveEngineOptions.ToEngineOptions());
        Assert.Equal(
            [
                "setoption name UCI_Elo value 1800",
                "isready"
            ],
            sentCommands);

        // 4. Transition club -> custom(limit=false, skill=8) -> disables LimitStrength, sets Skill Level 8, NO UCI_Elo!
        sentCommands.Clear();
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(new KazakSettings
        {
            EngineSkillProfile = "custom",
            EngineLimitStrength = false,
            EngineUciElo = 1500,
            EngineSkillLevel = 8
        }).EffectiveEngineOptions.ToEngineOptions());
        Assert.Equal(
            [
                "setoption name UCI_LimitStrength value false",
                "setoption name Skill Level value 8",
                "isready"
            ],
            sentCommands);

        // 5. Transition custom(limit=false, skill=8) -> custom(limit=true, elo=2050, skill=8)
        sentCommands.Clear();
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(new KazakSettings
        {
            EngineSkillProfile = "custom",
            EngineLimitStrength = true,
            EngineUciElo = 2050,
            EngineSkillLevel = 8
        }).EffectiveEngineOptions.ToEngineOptions());
        Assert.Equal(
            [
                "setoption name UCI_LimitStrength value true",
                "setoption name UCI_Elo value 2050",
                "isready"
            ],
            sentCommands);

        // None of the skill transitions ever touched Hash!
        Assert.DoesNotContain(sentCommands, c => c.Contains("Hash", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RestartHandshake_ReappliesAllActiveUciOptionsIncludingSkillStrength()
    {
        var sentCommands = new List<string>();
        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd => sentCommands.Add(cmd),
            waitReadyOverride: (_, _) => Task.FromResult(true),
            logicalCoresOverride: 8);

        await service.ApplyOptionsAsync(new EngineOptions(
            Preset: "custom",
            Threads: 6,
            HashMb: 512,
            Depth: 16,
            MoveTimeMs: 1200,
            MultiPv: 4,
            SkillProfile: "custom",
            LimitStrength: true,
            UciElo: 1950,
            SkillLevel: 12));

        sentCommands.Clear();

        // Simulate unexpected process restart re-applying startup UCI handshake.
        service.SendStartupUciOptions();

        Assert.Equal(
            [
                "setoption name MultiPV value 4",
                "setoption name Threads value 6",
                "setoption name Hash value 512",
                "setoption name UCI_LimitStrength value true",
                "setoption name UCI_Elo value 1950",
                "setoption name Skill Level value 12",
                "isready"
            ],
            sentCommands);
    }

    [Fact]
    public void FlipFenSideToMove_SwapsSideClearsEnPassantAndRejectsUnsafeOrInvalidFens()
    {
        // Swaps b -> w and clears e3 en-passant square to '-'.
        var flippedFromBlack = StockfishService.FlipFenSideToMove(EnPassantFen);
        Assert.Equal("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 1", flippedFromBlack);

        // Swaps w -> b and preserves castling + move counters.
        var flippedFromWhite = StockfishService.FlipFenSideToMove(StartFen);
        Assert.Equal("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR b KQkq - 0 1", flippedFromWhite);

        // Handles minimal 2-field FEN cleanly.
        var flippedMinimal = StockfishService.FlipFenSideToMove("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w");
        Assert.Equal("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR b - - 0 1", flippedMinimal);

        // Rejects invalid/malformed FENs.
        Assert.Null(StockfishService.FlipFenSideToMove(null));
        Assert.Null(StockfishService.FlipFenSideToMove(""));
        Assert.Null(StockfishService.FlipFenSideToMove("not-a-fen"));
        Assert.Null(StockfishService.FlipFenSideToMove("8/8/8/8/8/8/8/8 w - - 0 1")); // missing kings
        Assert.Null(StockfishService.FlipFenSideToMove("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR x KQkq - 0 1"));

        // Rejects positions where king is in check (null-move flip would leave king capturable!).
        Assert.True(StockfishService.IsKingInCheck(WhiteInCheckFen));
        Assert.True(StockfishService.IsKingInCheck(BlackInCheckFen));
        Assert.Null(StockfishService.FlipFenSideToMove(WhiteInCheckFen));
        Assert.Null(StockfishService.FlipFenSideToMove(BlackInCheckFen));
    }

    [Fact]
    public async Task AnalyzeThreatAsync_UsesFlippedFenFastLookupAndSkipsCheckPositions()
    {
        var channel = Channel.CreateUnbounded<string>();
        var sentCommands = new List<string>();

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd =>
            {
                sentCommands.Add(cmd);
                if (cmd == "isready")
                {
                    channel.Writer.TryWrite("readyok");
                }
                else if (cmd.StartsWith("go ", StringComparison.Ordinal))
                {
                    channel.Writer.TryWrite("info depth 8 multipv 1 score cp 45 pv d2d4");
                    channel.Writer.TryWrite("bestmove d2d4");
                }
            },
            stdoutChannelOverride: channel,
            simulateAlive: true);

        // 1. King in check -> skipped with ZERO UCI commands!
        var checkThreat = await service.AnalyzeThreatAsync(WhiteInCheckFen);
        Assert.Null(checkThreat);
        Assert.Empty(sentCommands);

        // 2. Legal non-check position with en-passant -> flipped FEN with '-' ep & depth 8 movetime 120 MultiPV 1.
        var threat = await service.AnalyzeThreatAsync(EnPassantFen);
        Assert.Equal("d2d4", threat);
        Assert.Contains("setoption name MultiPV value 1", sentCommands);
        Assert.Contains("position fen rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 1", sentCommands);
        Assert.Contains("go depth 8 movetime 120", sentCommands);
        Assert.DoesNotContain(sentCommands, c => c.Contains("Hash", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnalyzePositionExactAsync_RunsExactDepthWithoutMovetimeOrStateMutation()
    {
        var channel = Channel.CreateUnbounded<string>();
        var sentCommands = new List<string>();

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd =>
            {
                sentCommands.Add(cmd);
                if (cmd == "isready")
                {
                    channel.Writer.TryWrite("readyok");
                }
                else if (cmd.StartsWith("go ", StringComparison.Ordinal))
                {
                    channel.Writer.TryWrite("info depth 14 multipv 1 score cp -35 pv e7e5");
                    channel.Writer.TryWrite("info depth 14 multipv 2 score cp -42 pv c7c5");
                    channel.Writer.TryWrite("bestmove e7e5");
                }
            },
            stdoutChannelOverride: channel,
            simulateAlive: true);

        // Configure live engine to limited "club" strength first to ensure exact review runs objective full strength
        // without mutating live options.
        await service.ApplyOptionsAsync(EffectiveAnalysisPolicy.Resolve(
            new KazakSettings { EngineSkillProfile = "club", EngineMultiPv = 1 }).EffectiveEngineOptions.ToEngineOptions());
        sentCommands.Clear();

        var result = await service.AnalyzePositionExactAsync(EnPassantFen, depth: 14, multiPv: 2);

        Assert.Equal(EnPassantFen, result.Fen);
        Assert.Equal(2, result.BestMoves.Count);
        Assert.Equal("e7e5", result.BestMoves[0].Move);
        Assert.Equal("e5", result.BestMoves[0].San);
        Assert.Equal(14, result.BestMoves[0].Depth);
        Assert.Equal("c7c5", result.BestMoves[1].Move);
        Assert.Equal("c5", result.BestMoves[1].San);

        // Black to move with -35cp from Black's perspective -> +35cp from White's perspective.
        Assert.Equal(35, result.Evaluation);

        // Exact depth command MUST NOT include movetime!
        Assert.Contains("go depth 14", sentCommands);
        Assert.DoesNotContain(sentCommands, c => c.Contains("movetime", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("setoption name MultiPV value 2", sentCommands);
        Assert.Contains("setoption name UCI_LimitStrength value false", sentCommands);

        // Stored live engine options remain untouched ("club").
        var liveAfter = service.GetActiveOptions();
        Assert.Equal("club", liveAfter.SkillProfile);
        Assert.True(liveAfter.LimitStrength);
        Assert.Equal(1800, liveAfter.UciElo);

        // Invalid FEN throws ArgumentException.
        await Assert.ThrowsAsync<ArgumentException>(() => service.AnalyzePositionExactAsync("bad-fen", depth: 12));
    }
}
