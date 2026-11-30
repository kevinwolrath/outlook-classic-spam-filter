using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SpamFilter.Core.Classification.Rules;
using SpamFilter.Core.Model;
using SpamFilter.Core.Training;

namespace SpamFilter.Core.Classification
{
    /// <summary>
    /// Hybrid classifier: rule evidence plus an adaptive Bayesian content model, combined in log-odds space and mapped
    /// to a 0–100 score. Without training data the rules alone provide protection; the Bayesian weight grows with the
    /// amount of training (full weight at <see cref="FilterSettings.MinTrainingPerClass"/> messages per class).
    /// </summary>
    public sealed class SpamClassifier
    {
        /// <summary>Prior log-odds: unknown mail is presumed legitimate (score ≈ 4.7 with no evidence).</summary>
        public const double PriorLogOdds = -3.0;

        /// <summary>Rule points per unit of log-odds.</summary>
        public const double PointsPerLogOdd = 10.0;

        public const double BayesWeight = 1.2;

        /// <summary>Scale of the logarithmic soft cap applied to Bayesian evidence (it grows ever more slowly but never saturates).</summary>
        public const double BayesSoftCap = 4.0;

        private readonly ITokenStore _store;
        private readonly FilterSettings _settings;
        private readonly IReadOnlyList<IRule> _rules;

        public SpamClassifier(ITokenStore store, FilterSettings settings)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settings = settings ?? FilterSettings.CreateDefault();
            _rules = StandardRules.Create();
        }

        public ClassificationResult Classify(EmailMessage message, SenderLists lists)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            lists = lists ?? SenderLists.Empty;
            var stopwatch = Stopwatch.StartNew();
            var analysis = MessageAnalysis.Analyze(message);
            var context = new RuleContext(_settings);
            foreach (var rule in _rules)
            {
                rule.Evaluate(analysis, context);
            }
            var rulePoints = context.Points;
            var logOdds = PriorLogOdds + rulePoints / PointsPerLogOdd;

            double? bayesProbability = null;
            var corpus = _store.GetCorpusCounts();
            if (corpus.SpamMessages > 0 && corpus.HamMessages > 0)
            {
                var hashes = Tokenizer.HashedTokens(analysis);
                var evidence = BayesianCombiner.Combine(_store.GetTokenCounts(hashes), corpus);
                var probability = evidence.Probability;
                var discriminators = evidence.Discriminators;
                bayesProbability = probability;
                var maturity = Math.Min(1.0, (double)Math.Min(corpus.SpamMessages, corpus.HamMessages) / Math.Max(1, _settings.MinTrainingPerClass));
                var bayesLogOdds = SoftCap(evidence.LogOdds) * BayesWeight * maturity;
                logOdds += bayesLogOdds;
                if (bayesLogOdds >= 0.5)
                {
                    context.Add("BAYES_SPAM", $"Content resembles messages you marked as spam ({Percent(probability)} spam-like, {discriminators} indicators, {corpus.SpamMessages + corpus.HamMessages} trained messages)", Math.Round(bayesLogOdds * PointsPerLogOdd, 1));
                }
                else if (bayesLogOdds <= -0.5)
                {
                    context.Add("BAYES_LEGITIMATE", $"Content resembles messages you marked as legitimate ({Percent(1 - probability)} legitimate-like, {discriminators} indicators)", Math.Round(bayesLogOdds * PointsPerLogOdd, 1));
                }
            }

            // Not rounded: display code formats the score; keeping full precision lets every training step register.
            var score = 100.0 / (1.0 + Math.Exp(-logOdds));
            var verdict = VerdictFor(score);
            var match = lists.Match(message.From);
            if (match == ListMatch.Allowed)
            {
                var auth = context.Authentication;
                if (auth.HasTrustedResults && auth.Dmarc == "fail")
                {
                    context.Add("ALLOWLIST_IGNORED_AUTH_FAIL", "The sender is allowlisted but failed DMARC, so the allowlist was not applied (possible forgery)", 0);
                    match = ListMatch.None;
                }
                else
                {
                    context.Add("SENDER_ALLOWLISTED", $"Sender {message.From.Address} is on your allowlist", 0);
                    verdict = Verdict.Legitimate;
                }
            }
            else if (match == ListMatch.Blocked)
            {
                context.Add("SENDER_BLOCKLISTED", $"Sender {message.From.Address} is on your blocklist", 0);
                score = 100;
                verdict = Verdict.Spam;
            }
            stopwatch.Stop();
            return new ClassificationResult(score, verdict, context.Reasons, bayesProbability, rulePoints, match, stopwatch.Elapsed);
        }

        private Verdict VerdictFor(double score)
        {
            if (score >= _settings.SpamThreshold) return Verdict.Spam;
            if (score >= _settings.SuspiciousThreshold) return Verdict.Suspicious;
            return Verdict.Legitimate;
        }

        private static double SoftCap(double logOdds) =>
            Math.Sign(logOdds) * BayesSoftCap * Math.Log(1.0 + Math.Abs(logOdds) / BayesSoftCap);

        private static string Percent(double p) => (p * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>Classification entry point bound to live settings, sender lists and training data.</summary>
    public sealed class ClassificationService
    {
        private readonly ITokenStore _store;
        private readonly Func<FilterSettings> _settings;
        private readonly Func<SenderLists> _lists;

        public ClassificationService(ITokenStore store, Func<FilterSettings> settings, Func<SenderLists> lists)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _lists = lists ?? (() => SenderLists.Empty);
        }

        public ClassificationResult Classify(EmailMessage message) =>
            new SpamClassifier(_store, _settings()).Classify(message, _lists() ?? SenderLists.Empty);
    }
}
