using Lab.Data.Models;
using Lab.Worker;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

var builder = Host.CreateApplicationBuilder(args);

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
    // Retry: até 10 tentativas, intervalo de 2 segundos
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

    // Última tentativa, deixa a exceção propagar
    return factory.CreateConnectionAsync().GetAwaiter().GetResult();
});
builder.Services.AddSingleton<OutboxPublisher>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();