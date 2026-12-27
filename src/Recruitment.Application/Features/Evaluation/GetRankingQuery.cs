using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;

namespace Recruitment.Application.Features.Evaluation;

public record GetRankingQuery(Guid JobDescriptionId) : IQuery<CandidateRankingDto?>;

public class GetRankingQueryHandler : IQueryHandler<GetRankingQuery, CandidateRankingDto?>
{
    private readonly ITalentRepository _repository;

    public GetRankingQueryHandler(ITalentRepository repository) => _repository = repository;

    public async Task<CandidateRankingDto?> HandleAsync(GetRankingQuery query, CancellationToken ct = default)
    {
        var ranking = await _repository.GetRankingForJobAsync(query.JobDescriptionId, ct);
        return ranking?.ToDto();
    }
}
