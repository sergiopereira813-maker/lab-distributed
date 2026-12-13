# STEPS — Laboratório .NET Distribuído

Mapa do que foi feito, por quê, e o que cada etapa ensinou.
Não é tutorial: é registro de decisão + artefato.

---

## Etapa 0 — Ambiente (WSL + Docker + SDK + Git)

### O que foi feito
- WSL 2 instalado (`wsl --install`), Ubuntu como distro padrão.
- Docker Desktop instalado no Windows, integrado ao WSL (Settings → Resources → WSL Integration).
- Usuário Linux adicionado ao grupo `docker` (`sudo usermod -aG docker $USER`).
- SDK .NET 8 instalado via script oficial em `~/.dotnet` (o APT do Ubuntu não tinha `dotnet-sdk-8.0`).
- `libicu` instalado (`sudo apt install -y libicu-dev`) — o runtime .NET exige ICU.
- `git config --global user.name/user.email` com e-mail associado à conta GitHub.
- Repositório criado em `~/dev/lab-distributed` (dentro do WSL, não em `/mnt/c`, para evitar bind mount lento).

### Por quê
- WSL 2 porque o Docker Desktop usa backend WSL 2 no Windows — builds e containers no mesmo ambiente Linux do código.
- SDK no WSL (não no Windows) para build/run/container coerentes.
- Repo em `~/dev` (dentro do WSL) porque bind mount de `/mnt/c` é lento e propenso a problema de permissão no Docker.

### Problemas encontrados
- `apt install dotnet-sdk-8.0` falhou (pacote não existe no repo padrão) → script oficial.
- `dotnet --version` abortou com "valid ICU package" → `libicu-dev`.
- `permission denied` no socket Docker → grupo `docker` + novo login.
- "permissão negada" no `~/.bashrc` → tentativa de executar em vez de `source`.
- Opt-in de métricas do Ubuntu → respondido `n`.

---

## Etapa 1 — Solution, Dockerfiles multi-stage, docker-compose

### O que foi feito
- Solution `LabDistributed.sln` com 3 projetos:
  - `Lab.Api` (webapi minimal API)
  - `Lab.Worker` (worker / BackgroundService)
  - `Lab.Contracts` (classlib, contratos compartilhados)
- Referências: Api e Worker referenciam Contracts.
- `Dockerfile` multi-stage para API (sdk:8.0 → aspnet:8.0) e Worker (sdk:8.0 → runtime:8.0).
- `.dockerignore` para excluir `bin/`, `obj/`, `.git/`, etc.
- `deploy/docker-compose.yml` com 3 serviços: rabbitmq (com management UI), api, worker.
- Healthcheck no RabbitMQ + `depends_on: condition: service_healthy` para API e Worker.

### Por quê
- Multi-stage: imagem final sem SDK (~220MB API / ~110MB Worker vs ~800MB com SDK). Segurança + tamanho.
- Copiar `.csproj` antes do código: cache de camadas no `dotnet restore`.
- `aspnet:8.0` na API, `runtime:8.0` no Worker: imagem mínima para cada função.
- `EXPOSE 8080` + `ASPNETCORE_URLS`: imagem .NET 8 escuta em 8080 por padrão.
- `ENTRYPOINT` em forma exec: `dotnet` vira PID 1, recebe SIGTERM (importante no K8s).
- `rabbitmq:3-management`: UI web em 15672 para ver filas/exchanges.
- Healthcheck + `depends_on`: RabbitMQ sobe pronto antes de API/Worker conectarem.
- Sem `version:` no compose (deprecado no Compose v2).

### Problemas encontrados
- `docker build` exit 1 no `dotnet publish --no-restore` → restore da camada anterior não gerava assets para `Lab.Contracts` (referência transitiva). Solução: remover `--no-restore`.
- `Swagger UI "Unable to render this definition"` com JSON válido (`openapi: 3.0.4`) → Swashbuckle antigo não reconhecia 3.0.4. Solução: atualizar `Swashbuckle.AspNetCore` para 8.1.0.
- `nano src/.../Dockerfile` "No such file or directory" → estava em `deploy/`, não na raiz. Caminho relativo errado.
- `RUN: command not found` → tentou executar instrução de Dockerfile no terminal.

---

## Etapa 2 — Mensageria com RabbitMQ (v7)

### O que foi feito
- Contratos em `Lab.Contracts`: `PedidoCriado`, `PedidoProcessado` (records imutáveis, `Guid` gerado no produtor, `DateTimeOffset`).
- Pacote `RabbitMQ.Client` v7 adicionado em Api e Worker.
- `PedidoPublisher` na API:
  - `IConnection` singleton (conexão AMQP é cara, reusa).
  - `CreateChannelAsync()` por operação (canal é barato, não é thread-safe para publicação concorrente).
  - `QueueDeclareAsync(durable: true)` — fila sobrevive a restart.
  - `BasicPublishAsync(exchange: "", routingKey: QueueName)` — publica direto na fila via default exchange (sem exchange explícita).
- `Program.cs` da API: `AddSingleton<IConnection>`, `AddScoped<PedidoPublisher>`, endpoint `POST /pedidos` retornando `202 Accepted`.
- `Worker.cs` no Worker:
  - `AsyncEventingBasicConsumer` com `ReceivedAsync`.
  - `QueueDeclareAsync` idempotente (pode subir antes da API).
  - `autoAck: false` + `BasicAckAsync` após processar (garante re-entrega se o Worker morrer).
  - `Task.Delay(Timeout.Infinite)` mantém o `BackgroundService` vivo.
- `Program.cs` do Worker: `AddSingleton<IConnection>`, `AddHostedService<Worker>`.

### Por quê
- Publicar direto na fila (sem exchange) porque há 1 tipo de mensagem e 1 consumidor. Exchange entra quando houver 2+ tipos.
- `autoAck: false`: sem ack manual, o RabbitMQ assume entrega e a mensagem se perde se o Worker cair.
- `IConnection` singleton + canal por operação: equilíbrio entre custo de conexão e concorrência de canal.
- Contratos como `record`: mensagem é imutável por natureza; igualdade por valor; intenção explícita.
- `Guid` no produtor: permite idempotência (consumer reconhece duplicata pelo ID).
- `DateTimeOffset`: mensagem carrega fuso; `DateTime` puro perde informação.

### Fluxo validado
- `POST /pedidos` → `PedidoPublisher` → fila `lab.pedidos.criado` → Worker consome → loga → ack.
- Testado com 3 pedidos (`1111`, `4444`, `5555`), todos logados pelo Worker.
- Fila no UI: `Ready: 0`, `Unacked: 0` após consumo.

### Problemas encontrados
- `Unable to resolve service for type 'RabbitMQ.Client.IConnection'` no Worker → faltava `AddSingleton<IConnection>` no `Program.cs` do Worker.
- `The type or namespace name 'Worker' could not be found` no `Program.cs` do Worker → faltava `using Lab.Worker;`.
- `curl` sem saída → normal: `202 Accepted` sem corpo. Confirmado com `-i` (headers).
- VS Code: IntelliSense sumiu no WSL (C# Dev Kit) → `dotnet.defaultSolution` + `enableFileBasedPrograms: false` + restart do language server. Voltou após `dotnet restore`/`build`.

### Decisões registradas (resumo)
- Sem persistência nesta etapa (a+a): foco em mensageria. Banco e outbox entram na Etapa 3.
- Sem exchange explícita, sem DLQ, sem idempotência ainda — cada uma entra quando houver problema concreto.

---

## Próximas etapas (planejadas)

- **2.5 — DLQ + idempotência** (opcional): `x-dead-letter-exchange`, DLQ, `BasicNack(requeue: false)`, idempotência em memória.
- **3 — SQL Server + outbox pattern**: EF Core, Worker persiste status, API grava pedido + evento na mesma transação.
- **4 — CI/CD**: GitHub Actions, build + testes + push no GHCR.
- **5 — Kubernetes local**: kind ou Docker Desktop k8s, manifests, ConfigMap/Secret.
- **6 — Observabilidade**: OpenTelemetry → Jaeger + Prometheus/Grafana + logs estruturados.
- **7 — LLM**: endpoint chamando API gratuita ou Ollama local.
- **8 — Portar template para o sistema DDD real**.

---

## Comandos úteis do dia a dia

```bash
# subir stack
cd ~/dev/lab-distributed/deploy && docker compose up -d --build

# logs
docker compose logs --tail=50 worker
docker compose logs -f api

# parar
docker compose down          # mantém volumes
docker compose down -v       # limpa volumes (RabbitMQ)

# testar endpoint
curl -i -X POST http://localhost:8080/pedidos \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"<guid>","cliente":"Sergio","valor":100.00,"criadoEm":"2026-12-13T12:00:00Z"}'

# RabbitMQ UI
http://localhost:15672  (lab / lab)

# build local
dotnet build

# git
git add . && git commit -m "..." && git push
