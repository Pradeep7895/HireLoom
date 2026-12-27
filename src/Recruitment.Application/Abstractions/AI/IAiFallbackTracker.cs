namespace Recruitment.Application.Abstractions.AI;

/// <summary>
/// Tracks whether any AI agent fell back to its deterministic offline path during the
/// current request/evaluation scope so callers get accurate fallback reporting instead of
/// only checking whether an LLM client was configured.
/// </summary>
public interface IAiFallbackTracker
{
    bool AnyFallbackUsed { get; }
    IReadOnlyList<string> FallbackAgents { get; }
    void MarkFallback(string agentName);
    void Reset();
}

/// <summary>Default scoped implementation of <see cref="IAiFallbackTracker"/>.</summary>
public sealed class AiFallbackTracker : IAiFallbackTracker
{
    private readonly List<string> _agents = new();

    public bool AnyFallbackUsed => _agents.Count > 0;

    public IReadOnlyList<string> FallbackAgents => _agents;

    public void MarkFallback(string agentName)
    {
        if (!string.IsNullOrWhiteSpace(agentName) && !_agents.Contains(agentName, StringComparer.Ordinal))
        {
            _agents.Add(agentName);
        }
    }

    public void Reset() => _agents.Clear();
}
