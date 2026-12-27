using System.Diagnostics;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.DTOs;
using Recruitment.Infrastructure.Configuration;
using Recruitment.Infrastructure.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;

namespace Recruitment.Infrastructure.AI;

/// <summary>
/// Text generation via a Semantic Kernel <see cref="Kernel"/> configured from the unified
/// <see cref="LlmOptions"/> block (supports OpenAI-compatible endpoints such as Groq, as well
/// as Azure OpenAI). Automatically logs lightweight invocation telemetry via <see cref="IAiUsageLogger"/>.
/// </summary>
public class SemanticKernelTextGenerationService : ITextGenerationService
{
    private readonly Kernel? _kernel;
    private readonly IChatCompletionService? _chat;
    private readonly LlmOptions _options;
    private readonly IAiUsageLogger _usageLogger;
    private readonly ILogger<SemanticKernelTextGenerationService> _logger;

    public SemanticKernelTextGenerationService(
        LlmOptions options,
        IAiUsageLogger usageLogger,
        ILogger<SemanticKernelTextGenerationService> logger)
    {
        _options = options;
        _usageLogger = usageLogger;
        _logger = logger;

        if (options.IsConfigured)
        {
            var builder = Kernel.CreateBuilder();
            if (options.IsAzureOpenAI)
            {
                builder.AddAzureOpenAIChatCompletion(
                    deploymentName: options.Model,
                    endpoint: options.Endpoint,
                    apiKey: options.ApiKey);
            }
            else
            {
                builder.AddOpenAIChatCompletion(
                    modelId: options.Model,
                    apiKey: options.ApiKey,
                    endpoint: new Uri(options.Endpoint));
            }

            _kernel = builder.Build();
            _chat = _kernel.GetRequiredService<IChatCompletionService>();
        }
    }

    public bool IsLive => _chat is not null;

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
    {
        var feature = AiFeatureClassifier.InferFeature(systemPrompt, userPrompt);
        var model = string.IsNullOrWhiteSpace(_options.Model) ? "unconfigured" : _options.Model;

        if (_chat is null)
        {
            await TryLogAsync(feature, model, 0, success: false, usedFallback: true, "LLM provider is not configured.");
            throw new InvalidOperationException("No LLM provider is configured; the caller should use its fallback path.");
        }

        var history = new ChatHistory();
        history.AddSystemMessage(systemPrompt);
        history.AddUserMessage(userPrompt);

        var settings = new OpenAIPromptExecutionSettings
        {
            Temperature = 0.2,
            MaxTokens = 4000
        };

        var sw = Stopwatch.StartNew();
        try
        {
            var content = await RetryExecutor.ExecuteAsync(async ct =>
            {
                var response = await _chat.GetChatMessageContentAsync(history, settings, _kernel, ct);
                return response.Content ?? string.Empty;
            }, _logger, cancellationToken: cancellationToken);

            sw.Stop();
            await TryLogAsync(feature, model, sw.ElapsedMilliseconds, success: true, usedFallback: false, null);
            return content;
        }
        catch (Exception ex)
        {
            sw.Stop();
            await TryLogAsync(feature, model, sw.ElapsedMilliseconds, success: false, usedFallback: true, ex.Message);
            throw;
        }
    }

    private async Task TryLogAsync(string feature, string model, long durationMs, bool success, bool usedFallback, string? error)
    {
        try
        {
            await _usageLogger.LogAsync(new AiUsageEntryDto(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                feature,
                model,
                durationMs,
                success,
                usedFallback,
                error), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to record AI usage telemetry.");
        }
    }
}
