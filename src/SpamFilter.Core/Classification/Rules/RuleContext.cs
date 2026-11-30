using System.Collections.Generic;

namespace SpamFilter.Core.Classification.Rules
{
    public interface IRule
    {
        void Evaluate(MessageAnalysis analysis, RuleContext context);
    }

    public sealed class RuleContext
    {
        private readonly List<ClassificationReason> _reasons = new List<ClassificationReason>();

        public RuleContext(FilterSettings settings)
        {
            Settings = settings ?? FilterSettings.CreateDefault();
        }

        public FilterSettings Settings { get; }

        /// <summary>Authentication outcome, available to rules that run after the authentication rule.</summary>
        public AuthenticationResult Authentication { get; set; } = AuthenticationResult.Unknown;

        public IReadOnlyList<ClassificationReason> Reasons => _reasons;

        public double Points
        {
            get
            {
                var total = 0.0;
                foreach (var r in _reasons) total += r.Points;
                return total;
            }
        }

        public void Add(string code, string description, double points) => _reasons.Add(new ClassificationReason(code, description, points));
    }
}
