using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Sinks.Elasticsearch;

namespace Logging;

public static class SeriLogger
{
    public static Action<HostBuilderContext, LoggerConfiguration> Configure => (context, configuration) =>
    {
        configuration
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
            .Enrich.WithProperty("Application", context.HostingEnvironment.ApplicationName)
            .WriteTo.Debug()
            .WriteTo.Console()
            .ReadFrom.Configuration(context.Configuration);

        if (Uri.TryCreate(context.Configuration.GetValue<string>("ElasticConfiguration:Uri"),
            UriKind.Absolute, out var elasticUri))
        {
            configuration.WriteTo.Elasticsearch(new ElasticsearchSinkOptions(elasticUri)
            {
                IndexFormat = $"applogs-{context.HostingEnvironment.ApplicationName.ToLowerInvariant()}-{DateTime.UtcNow:yyyy-MM}",
                AutoRegisterTemplate = true,
                NumberOfShards = 1,
                NumberOfReplicas = 0
            });
        }
    };
}
