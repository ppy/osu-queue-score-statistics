// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using JetBrains.Annotations;
using MySqlConnector;
using osu.Game.Database;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Server.Queues.ScoreStatisticsProcessor.Models;
using StatsdClient;

namespace osu.Server.Queues.ScoreStatisticsProcessor.Processors
{
    /// <summary>
    /// Processor used to help in deploying changes to score multipliers.
    /// After a score multiplier change is deployed and propagated to this project, this processor will ensure
    /// that all incoming scores adhere to the new multipliers, using <see cref="SoloScoreData.TotalScoreWithoutMods"/>.
    /// The point is to ensure that all incoming scores are using the new multipliers, even if they are submitted from old clients.
    /// When a score multiplier change is not in progress, this processor is expected to do mostly nothing,
    /// but it is left in place for future use.
    /// </summary>
    [UsedImplicitly]
    public class ScoreMultiplierValidator : IProcessor
    {
        private const string scores_modified_metric = $@"{nameof(ScoreMultiplierValidator)}.scores_modified";

        public bool RunOnFailedScores => true;

        /// <summary>
        /// Legacy scores are excluded from validation for two reasons:
        /// <list type="bullet">
        /// <item>They are imported via a server-side process, so there is no room for user tampering or version mismatches there.</item>
        /// <item>
        /// In the case of legacy scores, both <see cref="SoloScore.total_score"/> and <see cref="SoloScoreData.TotalScoreWithoutMods"/>
        /// are derived wholly from <see cref="SoloScore.legacy_total_score"/> through the estimated score conversion process
        /// (see <see cref="StandardisedScoreMigrationTools"/>).
        /// </item>
        /// </list>
        /// </summary>
        public bool RunOnLegacyScores => false;

        public bool RunOnVeryShortPlays => true;

        // Must run before any processor that reads total score.
        public int Order => int.MinValue;

        public void RevertFromUserStats(SoloScore score, UserStats userStats, int previousVersion, MySqlConnection conn, MySqlTransaction transaction, List<Action<ProcessorContext>> postTransactionActions,
                                        DogStatsdService dogStatsd)
        {
        }

        public void ApplyToUserStats(SoloScore score, UserStats userStats, MySqlConnection conn, MySqlTransaction transaction, List<Action<ProcessorContext>> postTransactionActions,
                                     DogStatsdService dogStatsd)
        {
            /*
             * This processor is currently intentionally left as a no-op.
             * It has been long enough since the last score multiplier rebalance that the count of actual valid corrections has decreased to effectively zero.
             *
             * Keeping the correction disabled prevents deployment accidents such as deploying a new game build with a new mod that has a non-1.0x multiplier.
             * If this processor were active in such a scenario, it would apply an incorrect multiplier as it is not aware of the mod.
             *
             * If another score multiplier rebalance occurs, uncomment the call below and unignore the `ScoreMultiplierValidatorTest` test suite.
             */

            // validateScoreMultiplier(score, conn, transaction, dogStatsd);
        }

        // ReSharper disable once UnusedMember.Local
        private static void validateScoreMultiplier(SoloScore score, MySqlConnection conn, MySqlTransaction transaction, DogStatsdService dogStatsd)
        {
            if (score.ScoreData.Mods.Length == 0)
                return;

            if (score.ScoreData.TotalScoreWithoutMods is not long totalScoreWithoutMods)
            {
                dogStatsd.Increment(scores_modified_metric, tags: ["unranked"]);
                throw new ProcessingAbortedException("Score is missing total score without mods.");
            }

            Ruleset ruleset = ScoreStatisticsQueueProcessor.AVAILABLE_RULESETS.Single(r => r.RulesetInfo.OnlineID == score.ruleset_id);
            var scoreMultiplierCalculator = ruleset.CreateScoreMultiplierCalculator(new ScoreMultiplierContext(score.beatmap!.GetLegacyBeatmapConversionDifficultyInfo()));
            uint expectedTotalScore = (uint)Math.Round(totalScoreWithoutMods * scoreMultiplierCalculator.CalculateFor(score.ScoreData.Mods.Select(m => m.ToMod(ruleset))));

            if (expectedTotalScore != score.total_score)
            {
                score.total_score = expectedTotalScore;
                conn.Execute(@"UPDATE `scores` SET `total_score` = @expectedTotal WHERE `id` = @id", new
                {
                    expectedTotal = expectedTotalScore,
                    id = score.id,
                }, transaction);
                dogStatsd.Increment(scores_modified_metric, tags: ["total_score_corrected"]);
            }
        }

        public void ApplyGlobal(SoloScore score, MySqlConnection conn)
        {
        }
    }
}
