using Lab.Data.Models;
using Lab.Worker;
using Lab.Worker.Llama;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Microsoft.Extensions.DependencyInjection;


namespace Lab.Worker;

public class WorkerProgram
{
    public static void Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.Services.AddDbContext<LabDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("LabDb"))
           .EnableSensitiveDataLogging()
           .LogTo(Console.WriteLine, LogLevel.Information));

        builder.Services.AddDbContext<LabDbContext>(options =>
            options.UseSqlServer(builder.Configuration.GetConnectionString("LabDb")));

        builder.Services.AddSingleton<IConnection>(sp =>
        {
            var factory = new ConnectionFactory
            {
                HostName = "rabbitmq",
                UserName = "lab",
                Password = "lab"
            };
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    return factory.CreateConnectionAsync().GetAwaiter().GetResult();
                }
                catch (BrokerUnreachableException) when (i < 9)
                {
                    Thread.Sleep(2000);
                }
            }
            return factory.CreateConnectionAsync().GetAwaiter().GetResult();
        });

        builder.Services.AddHttpClient<ILlamaClient, OllamaLlamaClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(300);
            });

        var role = Environment.GetEnvironmentVariable("WORKER_ROLE") ?? "criado";

        switch (role)
        {
            case "criado":
                builder.Services.AddHostedService<Worker>();
                break;
            case "consulta":
                builder.Services.AddHostedService<LeituraWorker>();
                break;
            case "atualizado":
                builder.Services.AddHostedService<PedidoAtualizadoWorker>();
                break;
            case "removido":
                builder.Services.AddHostedService<PedidoRemovidoWorker>();
                break;
            case "tarefa":
                builder.Services.AddHostedService<TarefaWorker>();
                break;
            case "agente":
                builder.Services.AddHostedService<AgenteWorker>();
                break;
            default:
                throw new InvalidOperationException($"WORKER_ROLE inválido: {role}");
        }

        var host = builder.Build();
        host.Run();
    }
}