// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Game.Online.API;
using osu.Game.Rulesets.Osu.Difficulty;
using osu.Game.Rulesets.Osu.Mods;
using osu.Game.Rulesets.Scoring;
using osu.Server.Queues.ScoreStatisticsProcessor.Models;
using Xunit;

namespace osu.Server.Queues.ScoreStatisticsProcessor.Tests
{
    public class ScoreMultiplierValidatorTest : DatabaseTest
    {
        // set to `null` to get the test suite running again
        private const string? skip_reason = "Relevant processor is disabled. See comment in `ScoreStatisticsQueueProcessor.createProcessors()` for detailed reasoning.";

        private readonly Beatmap beatmap;

        public ScoreMultiplierValidatorTest()
        {
            beatmap = AddBeatmap(b =>
            {
                b.diff_size = 3;
                b.diff_approach = 4;
                b.diff_drain = 5;
                b.diff_overall = 6;
            });
            AddBeatmapAttributes<OsuDifficultyAttributes>(beatmap.beatmap_id, attr => attr.Mods = [new OsuModDoubleTime()]);
        }

        [Fact(Skip = skip_reason)]
        public void TestStableScoreWhereTotalScoreWithoutModsIsMissingIsAccepted()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = null;
            score.Score.legacy_score_id = 12345678;
            score.Score.legacy_total_score = 123_123_123;
            score.Score.total_score = 245_000;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `ranked` FROM `scores` WHERE `id` = @id", 1, CancellationToken, new { score.Score.id });
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 245_000, CancellationToken, new { score.Score.id });
            // total score processor does not run for stable scores, so use rank count instead as a stopgap for covering that other processors still run for this score
            WaitForDatabaseState("SELECT `s_rank_count` FROM `osu_user_stats` WHERE user_id = 2", 1, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestLazerScoreWithoutModsWhereTotalScoreWithoutModsIsMissingIsAccepted()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = null;
            score.Score.ScoreData.Mods = [];
            score.Score.total_score = 990_000;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `ranked` FROM `scores` WHERE `id` = @id", 1, CancellationToken, new { score.Score.id });
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 990_000, CancellationToken, new { score.Score.id });
            // classic score = round(100814.25 * standardised score / 1000000)
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 99_806, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestLazerScoreWithModsWhereTotalScoreWithoutModsIsMissingIsRejected()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = null;
            score.Score.ScoreData.Mods = [new APIMod(new OsuModDoubleTime())];
            score.Score.total_score = 1_230_000;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `ranked` FROM `scores` WHERE `id` = @id", 0, CancellationToken, new { score.Score.id });
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 0, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestScoreWhereTotalScoreWithoutModsMismatchesTotalScoreIsAdjustedAutomatically()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = 1_000_000;
            score.Score.ScoreData.Mods = [new APIMod(new OsuModDoubleTime())];
            score.Score.total_score = 1_100_000;
            InsertScore(conn, score);

            PushToQueueAndWaitForProcess(score);
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 1_230_000, CancellationToken, new { score.Score.id });
            // classic score = round(100814.25 * standardised score / 1000000)
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 124_002, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestScoreWhereTotalScoreWithoutModsIsCorrectIsUntouched()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = 1_000_000;
            score.Score.ScoreData.Mods = [new APIMod(new OsuModDoubleTime())];
            score.Score.total_score = 1_230_000;
            InsertScore(conn, score);

            PushToQueueAndWaitForProcess(score);
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 1_230_000, CancellationToken, new { score.Score.id });
            // classic score = round(100814.25 * standardised score / 1000000)
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 124_002, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestModsWithSettings()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = 1_000_000;
            score.Score.ScoreData.Mods = [new APIMod(new OsuModNightcore { SpeedChange = { Value = 2 } }), new APIMod(new OsuModHidden { OnlyFadeApproachCircles = { Value = true } })];
            score.Score.total_score = 1_200_000;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 1_479_000, CancellationToken, new { score.Score.id });
            // classic score = round(100814.25 * standardised score / 1000000)
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 149_104, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestDifficultyAdjust()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = 1_000_000;
            score.Score.ScoreData.Mods =
            [
                new APIMod(new OsuModDifficultyAdjust
                {
                    ApproachRate = { Value = 4.2f },
                    CircleSize = { Value = 3.5f },
                })
            ];
            score.Score.total_score = 500_000;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 675_000, CancellationToken, new { score.Score.id });
            // classic score = round(100814.25 * standardised score / 1000000)
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 68050, CancellationToken);
        }

        [Fact(Skip = skip_reason)]
        public void TestVeryShortScore()
        {
            using var conn = Processor.GetDatabaseConnection();
            var score = CreateTestScore(0, beatmap.beatmap_id);
            score.Score.ScoreData.TotalScoreWithoutMods = 100;
            score.Score.ScoreData.Mods = [new APIMod(new OsuModDoubleTime())];
            score.Score.ScoreData.Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 3 };
            score.Score.ScoreData.MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = 3000 };
            score.Score.total_score = 110;
            score.Score.ended_at = score.Score.started_at!.Value.AddSeconds(5);
            score.Score.passed = false;
            InsertScore(conn, score);

            Processor.PushToQueue(score);
            WaitForDatabaseState("SELECT `total_score` FROM `scores` WHERE `id` = @id", 123, CancellationToken, new { score.Score.id });
            // classic score is not updated as score is too short
            WaitForDatabaseState("SELECT `total_score` FROM `osu_user_stats` WHERE user_id = 2", 0, CancellationToken);
        }
    }
}
