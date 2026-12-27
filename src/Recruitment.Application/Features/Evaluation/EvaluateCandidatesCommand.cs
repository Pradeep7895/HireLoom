using Recruitment.Application.Abstractions.Orchestration;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;

namespace Recruitment.Application.Features.Evaluation;

public record EvaluateCandidatesCommand(EvaluateCandidatesRequestDto Request, string Actor)
    : ICommand<RecruitmentEvaluationResultDto>;

public class EvaluateCandidatesCommandHandler : ICommandHandler<EvaluateCandidatesCommand, RecruitmentEvaluationResultDto>
{
    private readonly IRecruitmentOrchestrator _orchestrator;

    public EvaluateCandidatesCommandHandler(IRecruitmentOrchestrator orchestrator) => _orchestrator = orchestrator;

    public Task<RecruitmentEvaluationResultDto> HandleAsync(EvaluateCandidatesCommand command, CancellationToken ct = default) =>
        _orchestrator.RunEvaluationAsync(command.Request, command.Actor, ct);
}
