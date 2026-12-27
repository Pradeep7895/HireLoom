using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;

namespace Recruitment.Application.Features.Candidates;

public record ListCandidatesQuery : IQuery<IReadOnlyList<CandidateDto>>;

public class ListCandidatesQueryHandler : IQueryHandler<ListCandidatesQuery, IReadOnlyList<CandidateDto>>
{
    private readonly ITalentRepository _repository;

    public ListCandidatesQueryHandler(ITalentRepository repository) => _repository = repository;

    public async Task<IReadOnlyList<CandidateDto>> HandleAsync(ListCandidatesQuery query, CancellationToken ct = default)
    {
        var candidates = await _repository.ListCandidatesAsync(ct);
        var result = new List<CandidateDto>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var latestResume = await _repository.GetLatestResumeForCandidateAsync(candidate.Id, ct);
            result.Add(candidate.ToDto(latestResume));
        }

        return result;
    }
}
