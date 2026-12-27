using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Recruitment.Application.Abstractions.AI;

namespace Recruitment.IntegrationTests;

/// <summary>
/// Test host spinning up the real <c>Recruitment.Api</c> pipeline against an isolated
/// SQLite database file and a controllable stub LLM (so integration tests are fast,
/// deterministic, and never hit external cloud services).
/// Uses <c>UseSetting</c> so overrides apply before top-level <c>Program.cs</c> reads
/// <c>builder.Configuration</c>.
/// </summary>
public class ApiWebApplicationFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; }
    public string BlobPath { get; }
    public bool SimulateCorruptInterviewJson { get; set; }

    public ApiWebApplicationFactory(string? dbPath = null)
    {
        DbPath = dbPath ?? Path.Combine(Path.GetTempPath(), $"ira_int_{Guid.NewGuid():N}.db");
        BlobPath = Path.Combine(Path.GetTempPath(), $"ira_blobs_{Guid.NewGuid():N}");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.UseSetting("Sqlite:ConnectionString", $"Data Source={DbPath};Pooling=False");
        builder.UseSetting("Azure:BlobStorage:LocalPath", BlobPath);
        builder.UseSetting("Azure:BlobStorage:ConnectionString", "");
        builder.UseSetting("Azure:CosmosDb:Endpoint", "");
        builder.UseSetting("Azure:CosmosDb:Key", "");
        builder.UseSetting("Azure:OpenAI:Endpoint", "");
        builder.UseSetting("Azure:OpenAI:ApiKey", "");
        builder.UseSetting("Azure:Search:Endpoint", "");
        builder.UseSetting("Azure:Search:ApiKey", "");
        builder.UseSetting("Azure:DocumentIntelligence:Endpoint", "");
        builder.UseSetting("Azure:DocumentIntelligence:ApiKey", "");
        builder.UseSetting("Azure:KeyVault:Uri", "");
        builder.UseSetting("Azure:ApplicationInsights:ConnectionString", "");
        builder.UseSetting("Llm:ApiKey", "");
        builder.UseSetting("Llm:Model", "");
        builder.UseSetting("Bootstrap:AdminUsername", "admin");
        builder.UseSetting("Bootstrap:AdminPassword", "Admin@12345");
        builder.UseSetting("Bootstrap:AdminDisplayName", "Test Admin");
        builder.UseSetting("Bootstrap:AdminEmail", "admin@test.local");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ITextGenerationService>();
            services.AddSingleton<ITextGenerationService>(new StubTextGenerationService(() => SimulateCorruptInterviewJson));
        });
    }

    private sealed class StubTextGenerationService : ITextGenerationService
    {
        private readonly Func<bool> _corruptInterview;
        public StubTextGenerationService(Func<bool> corruptInterview) => _corruptInterview = corruptInterview;
        public bool IsLive => true;

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            if (systemPrompt.Contains("resume parsing agent", StringComparison.OrdinalIgnoreCase))
            {
                if (userPrompt.Contains("Rohan", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult("""{"fullName":"Rohan Das","email":"rohan@example.com","location":"Delhi","totalYearsExperience":2,"skills":[{"name":"React","category":"Technical"},{"name":"CSS","category":"Technical"}]}""");
                }

                return Task.FromResult("""{"fullName":"Priya Nair","email":"priya@example.com","location":"Mumbai","totalYearsExperience":6,"skills":[{"name":"C#","category":"Technical"},{"name":"ASP.NET Core","category":"Technical"},{"name":"SQL","category":"Technical"},{"name":"Azure","category":"Technical"},{"name":"Docker","category":"Technical"}]}""");
            }

            if (systemPrompt.Contains("matching agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("""{"summary":"Strong alignment with backend requirements.","reasoning":"Grounded in retrieved context."}""");
            }

            if (systemPrompt.Contains("interview preparation agent", StringComparison.OrdinalIgnoreCase))
            {
                if (_corruptInterview())
                {
                    return Task.FromResult("[{\"text\":\"truncated");
                }

                return Task.FromResult("""[{"text":"Design a resilient ASP.NET Core microservice on Azure.","type":"Technical","difficulty":"Hard","evaluationCriteria":"Scalability and fault tolerance.","targetSkill":"ASP.NET Core"},{"text":"Describe resolving a production SQL bottleneck.","type":"Behavioral","difficulty":"Medium","evaluationCriteria":"Systematic debugging.","targetSkill":"SQL"}]""");
            }

            if (systemPrompt.Contains("ATS resume optimizer", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("""{"atsReadinessScore":88,"summary":"Strong backend match.","missingKeywords":["Kubernetes"],"bulletRewrites":[{"original":"Built APIs","improved":"Built high-availability ASP.NET Core APIs handling 10k RPS.","reason":"Quantified impact"}],"skillGapRoadmap":[{"skill":"Kubernetes","priority":"Medium","actionSteps":["Deploy a sample API on k8s."],"estimatedHours":6}]}""");
            }

            if (systemPrompt.Contains("technical interview coach", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("""{"score":9,"strengths":["Concrete architecture details"],"improvements":["Mention monitoring alerts"],"modelAnswerHint":"Include SLO metrics."}""");
            }

            return Task.FromResult("{}");
        }
    }
}
