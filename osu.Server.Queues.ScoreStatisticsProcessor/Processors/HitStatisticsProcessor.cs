// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using MySqlConnector;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Catch.Mods;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Server.Queues.ScoreStatisticsProcessor.Helpers;
using osu.Server.Queues.ScoreStatisticsProcessor.Models;
using StatsdClient;

namespace osu.Server.Queues.ScoreStatisticsProcessor.Processors
{
    /// <summary>
    /// Increment hit statistics (300/100/50/miss) for the user.
    /// </summary>
    [UsedImplicitly]
    public class HitStatisticsProcessor : IProcessor
    {
        public bool RunOnFailedScores => true;

        public bool RunOnLegacyScores => false;

        public void RevertFromUserStats(SoloScore score, UserStats userStats, int previousVersion, MySqlConnection conn, MySqlTransaction transaction, List<Action<ProcessorContext>> postTransactionActions,
                                        DogStatsdService dogStatsd)
        {
            if (previousVersion >= 2)
                adjustStatisticsFromScore(score, userStats, true);
        }

        public void ApplyToUserStats(SoloScore score, UserStats userStats, MySqlConnection conn, MySqlTransaction transaction, List<Action<ProcessorContext>> postTransactionActions, DogStatsdService dogStatsd)
        {
            adjustStatisticsFromScore(score, userStats);
        }

        public void ApplyGlobal(SoloScore score, MySqlConnection conn)
        {
        }

        private static void adjustStatisticsFromScore(SoloScore score, UserStats userStats, bool revert = false)
        {
            if (scoreHasDisallowedMods(score))
                return;

            int multiplier = revert ? -1 : 1;

            foreach ((var result, int count) in score.ScoreData.Statistics)
            {
                if (count < 0)
                    return;

                switch (result)
                {
                    case HitResult.Miss:
                    case HitResult.LargeTickMiss when score.ruleset_id == 2:
                        userStats.countMiss += multiplier * count;
                        break;

                    case HitResult.Meh:
                    case HitResult.SmallTickHit when score.ruleset_id == 2:
                        userStats.count50 += multiplier * count;
                        break;

                    case HitResult.Ok:
                    case HitResult.Good:
                    case HitResult.LargeTickHit when score.ruleset_id == 2:
                        userStats.count100 += multiplier * count;
                        break;

                    case HitResult.Great:
                    case HitResult.Perfect:
                        userStats.count300 += multiplier * count;
                        break;
                }
            }
        }

        private static bool scoreHasDisallowedMods(SoloScore score)
        {
            Ruleset ruleset = LegacyRulesetHelper.GetRulesetFromLegacyId(score.ruleset_id);
            Mod[] mods = score.ScoreData.Mods.Select(m => m.ToMod(ruleset)).ToArray();

            foreach (var mod in mods)
            {
                if (mod is CatchModRottenFruits)
                    return true;
            }

            return false;
        }
    }
}
