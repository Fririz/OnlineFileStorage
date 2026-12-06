using Amazon.Runtime;
using Amazon.S3;
using FileStorageService.Application.Contracts;
using FileStorageService.Infrastructure.Multipart;
using Npgsql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Minio;
using MassTransit;
using FileStorageService.Infrastructure.Consumers;

namespace FileStorageService.Infrastructure
{
    public static class InfrastructureServiceRegistration
    {
        public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddGrpc();
            var rabbitMqSection = configuration.GetSection("RabbitMq");
            var rabbitMqUser= (rabbitMqSection["User"] ?? throw new InvalidOperationException("RabbitMq:User is not set")).Trim();                         
            var rabbitMqPass = (rabbitMqSection["Pass"] ?? throw new InvalidOperationException("RabbitMq:Pass is not set")).Trim();                        
            var rabbitMqHost = (rabbitMqSection["Host"] ?? throw new InvalidOperationException("RabbitMq:Host is not set")).Trim();                                                                               

            services.AddMassTransit(x => 
            {
                x.AddConsumer<FileDeletionRequestConsumer>();
                x.AddConsumer<FilesDeletionRequestConsumer>();
                x.UsingRabbitMq((context, cfg) => 
                {
                    cfg.Host(rabbitMqHost, "/", h =>
                    {
                        h.Username(rabbitMqUser);
                        h.Password(rabbitMqPass);
                    });
                    cfg.UseMessageRetry(retry => retry.Intervals(1000, 3000, 10000));
                    cfg.ReceiveEndpoint("file-deletion-request", e =>
                    {
                        e.ConfigureConsumer<FileDeletionRequestConsumer>(context);
                    });
                    cfg.ReceiveEndpoint("files-deletion-request", e =>
                    {
                        e.ConfigureConsumer<FilesDeletionRequestConsumer>(context);
                    });
                });
            });
            var minioSection = configuration.GetSection("Minio");

            var endpoint  = (minioSection["Endpoint"]  ?? "minio:9000").Trim();
            var accessKey = (minioSection["AccessKey"] ?? "minio").Trim();
            var secretKey = (minioSection["SecretKey"] ?? "minio123").Trim();
            var useSslStr = (minioSection["WithSSL"]    ?? "false").Trim();

            var useSsl = false;
            bool.TryParse(useSslStr, out useSsl);

            if (string.IsNullOrWhiteSpace(endpoint))
                throw new InvalidOperationException("Minio:Endpoint is not configured.");
            if (string.IsNullOrWhiteSpace(accessKey))
                throw new InvalidOperationException("Minio:AccessKey is not configured.");
            if (string.IsNullOrWhiteSpace(secretKey))
                throw new InvalidOperationException("Minio:SecretKey is not configured.");

            services.AddSingleton<IMinioClient>(_ =>
            {
                var client = new MinioClient()
                    .WithEndpoint(endpoint)
                    .WithCredentials(accessKey, secretKey);

                if (useSsl)
                {
                    client.WithSSL();
                }

                return client.Build();
            });

            services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(accessKey, secretKey, new AmazonS3Config
            {
                ServiceURL = new Uri($"{(useSsl ? "https" : "http")}://{endpoint}").AbsoluteUri,
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1",
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                MaxErrorRetry = 0
            }));
            services.AddSingleton(_ => NpgsqlDataSource.Create(
                configuration.GetConnectionString("Multipart") ??
                throw new InvalidOperationException("ConnectionStrings:Multipart is not configured.")));
            services.AddSingleton<MultipartStore>();
            services.AddSingleton<MultipartObjectStore>();
            services.AddScoped<MultipartService>();
            services.AddHostedService<MultipartMaintenance>();
            services.AddScoped<IFileRepository, FileRepository>();
            services.AddHostedService<MinioBucketInitializer>();
            return services;
        }
    }
}