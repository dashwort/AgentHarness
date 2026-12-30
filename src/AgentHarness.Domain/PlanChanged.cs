namespace AgentHarness.Domain;

/// <summary>Records the plan changed transition.</summary>
public sealed record PlanChanged(TaskPlan? Plan) : SessionFact;
