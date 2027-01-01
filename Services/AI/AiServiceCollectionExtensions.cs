using System.ClientModel;
using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

namespace HabitGoalTrackerApp.Services.AI;

public static class AiServiceCollectionExtensions
{
    public const string TelemetrySourceName = "Streakly.AI";

    public static IServiceCollection AddStreaklyAi(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AiOptions.SectionName);
        services.Configure<AiOptions>(section);

        var options = section.Get<AiOptions>() ?? new AiOptions();
        var provider = (options.Provider ?? "None").Trim();

        AiStatusInfo status;

        if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = new Uri(options.Ollama.Endpoint);
            var chatClient = new OllamaApiClient(endpoint, options.Ollama.ChatModel);
            var embeddingGenerator = new OllamaApiClient(endpoint, options.Ollama.EmbeddingModel);

            services.AddChatClient(chatClient)
                .UseFunctionInvocation()
                .UseOpenTelemetry(sourceName: TelemetrySourceName, configure: c => c.EnableSensitiveData = false)
                .UseDistributedCache();

            services.AddEmbeddingGenerator<string, Embedding<float>>(embeddingGenerator)
                .UseOpenTelemetry(sourceName: TelemetrySourceName);

            status = new AiStatusInfo(true, true, "Ollama", options.Ollama.ChatModel, options.Ollama.EmbeddingModel);
        }
        else if (provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(options.OpenAI.ApiKey))
        {
            var clientOptions = new OpenAIClientOptions();
            if (!string.IsNullOrWhiteSpace(options.OpenAI.Endpoint))
            {
                clientOptions.Endpoint = new Uri(options.OpenAI.Endpoint);
            }

            var openAi = new OpenAIClient(new ApiKeyCredential(options.OpenAI.ApiKey), clientOptions);
            var chatClient = openAi.GetChatClient(options.OpenAI.ChatModel).AsIChatClient();
            var embeddingGenerator = openAi.GetEmbeddingClient(options.OpenAI.EmbeddingModel)
                .AsIEmbeddingGenerator(options.EmbeddingDimensions);

            services.AddChatClient(chatClient)
                .UseFunctionInvocation()
                .UseOpenTelemetry(sourceName: TelemetrySourceName, configure: c => c.EnableSensitiveData = false)
                .UseDistributedCache();

            services.AddEmbeddingGenerator<string, Embedding<float>>(embeddingGenerator)
                .UseOpenTelemetry(sourceName: TelemetrySourceName);

            status = new AiStatusInfo(true, true, "OpenAI", options.OpenAI.ChatModel, options.OpenAI.EmbeddingModel);
        }
        else if (provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(options.AzureOpenAI.Endpoint) &&
                 !string.IsNullOrWhiteSpace(options.AzureOpenAI.ApiKey))
        {
            var azureClient = new AzureOpenAIClient(
                new Uri(options.AzureOpenAI.Endpoint),
                new AzureKeyCredential(options.AzureOpenAI.ApiKey));

            var chatClient = azureClient.GetChatClient(options.AzureOpenAI.ChatDeployment).AsIChatClient();
            var embeddingGenerator = azureClient.GetEmbeddingClient(options.AzureOpenAI.EmbeddingDeployment)
                .AsIEmbeddingGenerator(options.EmbeddingDimensions);

            services.AddChatClient(chatClient)
                .UseFunctionInvocation()
                .UseOpenTelemetry(sourceName: TelemetrySourceName, configure: c => c.EnableSensitiveData = false)
                .UseDistributedCache();

            services.AddEmbeddingGenerator<string, Embedding<float>>(embeddingGenerator)
                .UseOpenTelemetry(sourceName: TelemetrySourceName);

            status = new AiStatusInfo(true, true, "AzureOpenAI", options.AzureOpenAI.ChatDeployment, options.AzureOpenAI.EmbeddingDeployment);
        }
        else
        {
            status = new AiStatusInfo(false, false, "None", null, null);
        }

        services.AddSingleton(status);
        services.AddSingleton<IJournalEmbeddingQueue, JournalEmbeddingQueue>();
        services.AddHostedService<JournalEmbeddingWorker>();
        services.AddScoped<IJournalSemanticSearchService, JournalSemanticSearchService>();
        services.AddScoped<CoachToolFactory>();
        services.AddScoped<IHabitCoachService, HabitCoachService>();

        return services;
    }
}
