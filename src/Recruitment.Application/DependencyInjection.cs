using FluentValidation;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Orchestration;
using Recruitment.Application.Common;
using Recruitment.Application.Features.Audit;
using Recruitment.Application.Features.Candidates;
using Recruitment.Application.Features.Evaluation;
using Recruitment.Application.Features.JobDescriptions;
using Recruitment.Application.DTOs;
using Recruitment.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Recruitment.Application;

/// <summary>Wires up the Application layer: services, orchestrator, handlers and validators.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Workflow services
        services.AddScoped<IAiFallbackTracker, AiFallbackTracker>();
        services.AddScoped<ResumeProcessingService>();
        services.AddScoped<JobDescriptionService>();
        services.AddScoped<IJobDescriptionGenerator, JobDescriptionGenerator>();

        // Semantic Kernel orchestrator (AI agent coordination)
        services.AddScoped<IRecruitmentOrchestrator, RecruitmentOrchestrator>();

        // Command handlers
        services.AddScoped<ICommandHandler<CreateJobDescriptionCommand, JobDescriptionDto>, CreateJobDescriptionCommandHandler>();
        services.AddScoped<ICommandHandler<EvaluateCandidatesCommand, RecruitmentEvaluationResultDto>, EvaluateCandidatesCommandHandler>();

        // Query handlers
        services.AddScoped<IQueryHandler<ListJobDescriptionsQuery, IReadOnlyList<JobDescriptionDto>>, ListJobDescriptionsQueryHandler>();
        services.AddScoped<IQueryHandler<GetRankingQuery, CandidateRankingDto?>, GetRankingQueryHandler>();
        services.AddScoped<IQueryHandler<ListCandidatesQuery, IReadOnlyList<CandidateDto>>, ListCandidatesQueryHandler>();
        services.AddScoped<IQueryHandler<GetAuditTrailQuery, IReadOnlyList<AuditEntryDto>>, GetAuditTrailQueryHandler>();

        // Validators
        services.AddValidatorsFromAssemblyContaining<CreateJobDescriptionValidatorMarker>();

        return services;
    }
}

/// <summary>Marker type used to locate the assembly for FluentValidation registration.</summary>
public sealed class CreateJobDescriptionValidatorMarker;
