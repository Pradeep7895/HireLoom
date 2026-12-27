using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;

namespace Recruitment.Application.Features.JobDescriptions;

public record ListJobDescriptionsQuery : IQuery<IReadOnlyList<JobDescriptionDto>>;

public class ListJobDescriptionsQueryHandler : IQueryHandler<ListJobDescriptionsQuery, IReadOnlyList<JobDescriptionDto>>
{
    private readonly ITalentRepository _repository;

    public ListJobDescriptionsQueryHandler(ITalentRepository repository) => _repository = repository;

    public async Task<IReadOnlyList<JobDescriptionDto>> HandleAsync(ListJobDescriptionsQuery query, CancellationToken ct = default)
    {
        var jobs = await _repository.ListJobDescriptionsAsync(ct);
        return jobs.Select(j => j.ToDto()).ToList();
    }
}
