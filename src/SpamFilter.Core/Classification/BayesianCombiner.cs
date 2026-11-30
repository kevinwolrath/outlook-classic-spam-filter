using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Training;

namespace SpamFilter.Core.Classification
{
    public readonly struct BayesianEvidence
    {
        public BayesianEvidence(double probability, double logOdds, int discriminators)
        {
            Probability = probability;
            LogOdds = logOdds;
            Discriminators = discriminators;
        }

        /// <summary>Combined spam probability 0..1.</summary>
        public double Probability { get; }

        /// <summary>Natural log-odds of the combined probability, computed without floating-point saturation.</summary>
        public double LogOdds { get; }

        public int Discriminators { get; }
    }

    /// <summary>
    /// Robinson/Fisher chi-square combining of per-token spam probabilities (the method used by SpamBayes).
    /// Deterministic: ties are broken by token hash.
    /// </summary>
    public static class BayesianCombiner
    {
        public const double UnknownWordStrength = 0.45;
        public const double UnknownWordProbability = 0.5;
        public const double MinimumProbabilityStrength = 0.1;
        public const int MaxDiscriminators = 150;

        public static double TokenProbability(TokenCounts counts, CorpusCounts corpus)
        {
            var spamRatio = corpus.SpamMessages > 0 ? Math.Min(1.0, (double)counts.Spam / corpus.SpamMessages) : 0.0;
            var hamRatio = corpus.HamMessages > 0 ? Math.Min(1.0, (double)counts.Ham / corpus.HamMessages) : 0.0;
            var n = counts.Spam + counts.Ham;
            if (spamRatio + hamRatio <= 0) return UnknownWordProbability;
            var p = spamRatio / (spamRatio + hamRatio);
            return (UnknownWordStrength * UnknownWordProbability + n * p) / (UnknownWordStrength + n);
        }

        /// <summary>
        /// Returns the combined spam probability (0..1), its log-odds and the number of contributing tokens.
        /// The log-odds are computed from the chi-square tail probabilities directly (each tail evaluated with its own
        /// convergent series), so they keep full resolution even when the probability rounds to 0 or 1 in floating point.
        /// That keeps every additional training example visible in the score.
        /// </summary>
        public static BayesianEvidence Combine(IReadOnlyDictionary<string, TokenCounts> tokenCounts, CorpusCounts corpus)
        {
            var clues = tokenCounts
                .Select(kv => (Hash: kv.Key, P: TokenProbability(kv.Value, corpus)))
                .Where(c => Math.Abs(c.P - 0.5) >= MinimumProbabilityStrength)
                .OrderByDescending(c => Math.Abs(c.P - 0.5))
                .ThenBy(c => c.Hash, StringComparer.Ordinal)
                .Take(MaxDiscriminators)
                .ToList();
            if (clues.Count == 0) return new BayesianEvidence(0.5, 0.0, 0);

            double sumLnP = 0, sumLnNotP = 0;
            foreach (var clue in clues)
            {
                sumLnP += Math.Log(clue.P);
                sumLnNotP += Math.Log(1.0 - clue.P);
            }
            var dof = 2 * clues.Count;
            // S = P(chi2 <= -2 sum ln(1-p)): spamminess; H = P(chi2 <= -2 sum ln p): hamminess.
            var (sLower, sUpper) = ChiSquaredTails(-2.0 * sumLnNotP, dof);
            var (hLower, hUpper) = ChiSquaredTails(-2.0 * sumLnP, dof);
            // probability = (S - H + 1) / 2 = (sLower + hUpper) / 2 ; 1 - probability = (sUpper + hLower) / 2.
            var spamSide = sLower + hUpper;
            var hamSide = sUpper + hLower;
            var probability = Math.Max(0.0, Math.Min(1.0, spamSide / 2.0));
            var logOdds = Math.Log(Math.Max(spamSide, double.Epsilon)) - Math.Log(Math.Max(hamSide, double.Epsilon));
            return new BayesianEvidence(probability, logOdds, clues.Count);
        }

        /// <summary>Survival function (upper tail) of the chi-squared distribution for even degrees of freedom.</summary>
        public static double ChiSquaredQ(double x2, int degreesOfFreedom) => ChiSquaredTails(x2, degreesOfFreedom).Upper;

        /// <summary>
        /// Lower and upper tails of the chi-squared distribution with even degrees of freedom 2k. The smaller tail is
        /// summed directly (Poisson series) so that tiny tail values are accurate; the other is its complement.
        /// </summary>
        public static (double Lower, double Upper) ChiSquaredTails(double x2, int degreesOfFreedom)
        {
            var k = Math.Max(1, degreesOfFreedom / 2);
            var m = Math.Max(0.0, x2 / 2.0);
            if (m == 0) return (0.0, 1.0);
            if (m > k)
            {
                // Upper tail = e^-m * sum_{i<k} m^i / i!  (small when m is large).
                var logTerm = -m;
                var upper = 0.0;
                for (var i = 0; i < k; i++)
                {
                    if (i > 0) logTerm += Math.Log(m / i);
                    upper += Math.Exp(logTerm);
                }
                upper = Math.Min(1.0, upper);
                return (1.0 - upper, upper);
            }
            else
            {
                // Lower tail = e^-m * sum_{i>=k} m^i / i!  (small when m is small).
                var logTerm = -m + k * Math.Log(m) - LogFactorial(k);
                var lower = 0.0;
                for (var i = k; i < k + 2000; i++)
                {
                    if (i > k) logTerm += Math.Log(m / i);
                    var term = Math.Exp(logTerm);
                    lower += term;
                    if (term < lower * 1e-17) break;
                }
                lower = Math.Min(1.0, lower);
                return (lower, 1.0 - lower);
            }
        }

        private static double LogFactorial(int n)
        {
            var sum = 0.0;
            for (var i = 2; i <= n; i++) sum += Math.Log(i);
            return sum;
        }
    }
}
