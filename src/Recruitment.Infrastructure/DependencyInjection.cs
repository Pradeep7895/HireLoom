using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Agents;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Documents;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.Abstractions.Storage;
using Recruitment.Infrastructure.Agents;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Audit;
using Recruitment.Infrastructure.Configuration;
using Recruitment.Infrastructure.Documents;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Recruitment.Infrastructure.Search;
using Recruitment.Infrastructure.Storage;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Recruitment.Infrastructure;

/// <summary>
/// Wires up the Infrastructure layer. Each Azure-backed port is registered with its live
/// implementation when the corresponding configuration is present, and with a deterministic
/// offline fallback otherwise — delivering the "fallback during AI service disruption" requirement
/// and keeping the whole solution runnable before Azure keys are added.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var azure = new AzureOptions();
        configuration.GetSection(AzureOptions.SectionName).Bind(azure);
        services.AddSingleton(azure);
        services.AddSingleton(azure.OpenAI);
        services.AddSingleton(azure.Search);
        services.AddSingleton(azure.DocumentIntelligence);
        services.AddSingleton(azure.BlobStorage);
        services.AddSingleton(azure.CosmosDb);

        var llm = new LlmOptions();
        configuration.GetSection(LlmOptions.SectionName).Bind(llm);
        services.AddSingleton(llm);

        var sqlite = new SqliteOptions();
        configuration.GetSection(SqliteOptions.SectionName).Bind(sqlite);
        services.AddSingleton(sqlite);

        // ----- Persistence, audit, AI telemetry, RAG retrieval (SQLite when configured, otherwise in-memory) -----
        if (sqlite.IsConfigured)
        {
            services.AddDbContextFactory<RecruitmentDbContext>(options =>
                options.UseSqlite(sqlite.ConnectionString));
            services.AddSingleton<ITalentRepository, SqliteTalentRepository>();
            services.AddSingleton<IAuditLogger, SqliteAuditLogger>();
            services.AddSingleton<IAiUsageLogger, SqliteAiUsageLogger>();
        }
        else
        {
            services.AddSingleton<ITalentRepository, InMemoryTalentRepository>();
            services.AddSingleton<IAuditLogger, InMemoryAuditLogger>();
            services.AddSingleton<IAiUsageLogger, InMemoryAiUsageLogger>();
        }

        services.AddScoped<IRagRetrievalService, RagRetrievalService>();

        // ----- Cosmos DB (durable persistence for user accounts, etc.) -----
        if (azure.CosmosDb.IsConfigured)
        {
            services.AddSingleton(sp => new CosmosClient(azure.CosmosDb.Endpoint, azure.CosmosDb.Key, new CosmosClientOptions
            {
                ApplicationName = "IntelligentRecruitmentAssistant"
            }));
            services.AddSingleton<ICosmosDbService, CosmosDbService>();
        }

        // ----- Semantic Kernel text generation (live vs. fallback via IsLive flag) -----
        services.AddSingleton<ITextGenerationService, SemanticKernelTextGenerationService>();

        // ----- Embeddings -----
        if (azure.OpenAI.IsConfigured)
        {
            services.AddSingleton<IEmbeddingGenerator, AzureOpenAIEmbeddingGenerator>();
        }
        else
        {
            services.AddSingleton<IEmbeddingGenerator, DeterministicEmbeddingGenerator>();
        }

        // ----- Vector store -----
        if (azure.Search.IsConfigured)
        {
            services.AddSingleton<IVectorStore>(sp => new AzureAiSearchVectorStore(
                azure.Search,
                azure.OpenAI.EmbeddingDimensions,
                sp.GetRequiredService<ILogger<AzureAiSearchVectorStore>>()));
        }
        else if (sqlite.IsConfigured)
        {
            services.AddSingleton<IVectorStore, SqliteVectorStore>();
        }
        else
        {
            services.AddSingleton<IVectorStore, InMemoryVectorStore>();
        }

        // ----- Document extraction -----
        if (azure.DocumentIntelligence.IsConfigured)
        {
            services.AddSingleton<IDocumentExtractor, AzureDocumentIntelligenceExtractor>();
        }
        else
        {
            services.AddSingleton<IDocumentExtractor, PlainTextDocumentExtractor>();
        }

        // ----- Blob storage -----
        if (azure.BlobStorage.IsConfigured)
        {
            services.AddSingleton<IBlobStorage, AzureBlobStorage>();
        }
        else
        {
            services.AddSingleton<IBlobStorage, LocalFileBlobStorage>();
        }

        // ----- AI Agents (implementations) -----
        services.AddScoped<IResumeParserAgent, ResumeParserAgent>();
        services.AddScoped<IJobMatchingAgent, JobMatchingAgent>();
        services.AddScoped<IInterviewAgent, InterviewAgent>();
        services.AddScoped<IReviewerAgent, ReviewerAgent>();
        services.AddScoped<IRankingAgent, RankingAgent>();
        services.AddScoped<ICareerCoachService, CareerCoachService>();

        return services;
    }
}
