using RabbitMQ.Client;
using Lab.Contracts;
using Microsoft.EntityFrameworkCore;
using Lab.Data.Models;
using Lab.Api.Services;



var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddSingleton<IConnection>(_ =>
{
    var factory = new ConnectionFactory
    {
        HostName = "rabbitmq",
        UserName = "lab",
        Password = "lab"
    };
    return factory.CreateConnectionAsync().GetAwaiter().GetResult();
});


builder.Services.AddSingleton<ConsultaPublisher>();
builder.Services.AddScoped<PedidoService>();
builder.Services.AddScoped<TarefaService>();
builder.Services.AddScoped<PedidoReadService>();
builder.Services.AddDbContext<LabDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("LabDb")));


var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapPost("/pedidos", async (CriarPedidoRequest req, PedidoService service) =>
{
    var pedido = new PedidoCriado(
        Guid.NewGuid(),
        req.Cliente,
        req.Valor,
        DateTimeOffset.UtcNow);

    await service.CriarPedidoAsync(pedido);
    return Results.Accepted();
});

app.MapPost("/tarefas", async (CriarTarefaRequest req, TarefaService service) =>
{
    if (req.Tipo is not ("responder_pergunta" or "gerar_pdf"))
        return Results.BadRequest("Tipo inválido. Use 'responder_pergunta' ou 'gerar_pdf'.");

    var tarefa = new TarefaCriada(
        TarefaId: Guid.NewGuid(),
        ClienteId: req.ClienteId,
        Tipo: req.Tipo,
        PerguntaId: req.Pergunta is null ? null : Guid.NewGuid(),
        PerguntaTexto: req.Pergunta,
        CriadoEm: DateTimeOffset.UtcNow);

    try
    {
        await service.CriarTarefaAsync(tarefa);
        return Results.Accepted();
    }
    catch (InvalidOperationException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});


app.MapPut("/pedidos/{id:guid}", async (Guid id, PedidoAtualizado pedido, PedidoService service) =>
{
    if (pedido.PedidoId != id)
        return Results.BadRequest("PedidoId do body difere do id da rota.");

    try
    {
        await service.AtualizarPedidoAsync(pedido);
        return Results.NoContent();
    }
    catch (InvalidOperationException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapDelete("/pedidos/{id:guid}", async (Guid id, PedidoService service) =>
{
    try
    {
        await service.RemoverPedidoAsync(new PedidoRemovido(id, DateTimeOffset.UtcNow));
        return Results.NoContent();
    }
    catch (InvalidOperationException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});
app.MapGet("/pedidos", async (
    int? skip, int? take, string? modo, PedidoReadService readService, ConsultaPublisher consulta, CancellationToken ct) =>
{
    var s = skip ?? 0;
    var t = take ?? 20;
    if (s < 0 || t <= 0 || t > 100)
        return Results.BadRequest("skip >= 0 e 1 <= take <= 100.");

    if (string.Equals(modo, "fila", StringComparison.OrdinalIgnoreCase))
    {
        try
        {
            var resp = await consulta.ConsultarAsync(
                new PedidoConsulta(Guid.NewGuid(), null, s, t),
                TimeSpan.FromSeconds(5), ct);

            if (resp.Erro is not null)
                return Results.NotFound();

            return Results.Ok(resp.Pedidos ?? Array.Empty<PedidoCriado>());
        }
        catch (OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (InvalidOperationException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    var lista = await readService.ListarDiretoAsync(s, t, ct);
    return Results.Ok(lista);
});

app.MapGet("/pedidos/{id:guid}", async (
    Guid id, string? modo, PedidoReadService readService, ConsultaPublisher consulta, CancellationToken ct) =>
{
    if (string.Equals(modo, "fila", StringComparison.OrdinalIgnoreCase))
    {
        try
        {
            var resp = await consulta.ConsultarAsync(
                new PedidoConsulta(Guid.NewGuid(), id, null, null),
                TimeSpan.FromSeconds(5), ct);

            if (resp.Erro is not null || resp.Pedido is null)
                return Results.NotFound();

            return Results.Ok(resp.Pedido);
        }
        catch (OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (InvalidOperationException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    var pedido = await readService.ObterDiretoAsync(id, ct);
    return pedido is null ? Results.NotFound() : Results.Ok(pedido);
});

app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

public partial class Program { }
