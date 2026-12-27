namespace SafeSave.Core.Models
{
    /// <summary>The safety gate's verdict for one attempted save/sync.</summary>
    public class GateResult
    {
        public GateOutcome Outcome { get; private set; }
        public SkipReason Skip { get; private set; }
        public PostponeReason Postpone { get; private set; }

        private GateResult(GateOutcome outcome, SkipReason skip, PostponeReason postpone)
        {
            Outcome = outcome;
            Skip = skip;
            Postpone = postpone;
        }

        public static GateResult Allow()
        {
            return new GateResult(GateOutcome.Allow, SkipReason.None, PostponeReason.None);
        }

        public static GateResult Postponed(PostponeReason reason)
        {
            return new GateResult(GateOutcome.Postpone, SkipReason.None, reason);
        }

        public static GateResult Skipped(SkipReason reason)
        {
            return new GateResult(GateOutcome.Skip, reason, PostponeReason.None);
        }

        public bool IsAllowed
        {
            get { return Outcome == GateOutcome.Allow; }
        }
    }
}
