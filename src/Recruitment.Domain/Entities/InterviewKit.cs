using Recruitment.Domain.Common;

namespace Recruitment.Domain.Entities;

/// <summary>
/// The complete set of interview questions generated for one candidate/role pairing.
/// </summary>
public class InterviewKit : Entity
{
    private readonly List<InterviewQuestion> _questions = new();

    public Guid CandidateId { get; private set; }
    public Guid JobDescriptionId { get; private set; }
    public IReadOnlyCollection<InterviewQuestion> Questions => _questions;

    public InterviewKit(Guid candidateId, Guid jobDescriptionId)
    {
        CandidateId = candidateId;
        JobDescriptionId = jobDescriptionId;
    }

    private InterviewKit() { }

    public void AddRange(IEnumerable<InterviewQuestion> questions) => _questions.AddRange(questions);

    public void Add(InterviewQuestion question) => _questions.Add(question);
}
