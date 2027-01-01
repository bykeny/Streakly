using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg17")
    .WithDataVolume("streakly-pgdata")
    .AddDatabase("streakly");

var mailpit = builder.AddContainer("mailpit", "axllent/mailpit")
    .WithHttpEndpoint(targetPort: 8025, name: "ui")
    .WithEndpoint(targetPort: 1025, name: "smtp");

var enableOllama = string.Equals(
    Environment.GetEnvironmentVariable("ASPIRE_ENABLE_OLLAMA"),
    "true",
    StringComparison.OrdinalIgnoreCase);

var web = builder.AddDotnetProject("streakly-web", "../HabitGoalTrackerApp.csproj")
    .WithReference(postgres)
    .WaitFor(postgres)
    .WithEnvironment("EmailSettings__SmtpHost", "localhost")
    .WithEnvironment("EmailSettings__SmtpPort", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
    .WithEnvironment("EmailSettings__FromEmail", "noreply@streakly.local")
    .WithEnvironment("EmailSettings__FromName", "Streakly")
    .WithEnvironment("EmailSettings__UseSsl", "false")
    .WithEnvironment("AI__Provider", enableOllama ? "Ollama" : "None");

if (enableOllama)
{
    var ollama = builder.AddContainer("ollama", "ollama/ollama", "latest")
        .WithHttpEndpoint(port: 11434, targetPort: 11434, name: "api")
        .WithVolume("streakly-ollama", "/root/.ollama");

    web.WithEnvironment("AI__Ollama__Endpoint", ollama.GetEndpoint("api"));
}

builder.Build().Run();
