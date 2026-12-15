Laboratório .NET Distribuído — Documento de Revisão
1. Visão geral da arquitetura
O sistema tem quatro serviços no Docker Compose, mais dois projetos compartilhados:

text
┌─────────────────────────────────────────────────────────────────┐
│                        Docker Compose                           │
│                                                                 │
│  ┌──────────┐   ┌──────────┐   ┌──────────┐   ┌──────────┐    │
│  │  api     │   │  worker  │   │ rabbitmq │   │ sqlserver│    │
│  │ (ASP.NET)│   │ (.NET    │   │ (broker) │   │ (banco)  │    │
│  │          │   │  Worker) │   │          │   │          │    │
│  └────┬─────┘   └────┬─────┘   └────┬─────┘   └────┬─────┘    │
│       │              │              │              │           │
│       │ POST /pedidos│              │              │           │
│       │──────────────┼──────────────┼──────────────│───────────│──▶ cliente
│       │              │              │              │           │
│       │ grava Pedido + Outbox       │              │           │
│       │─────────────────────────────┼──────────────│───────────│──▶ SQL Server
│       │              │              │              │           │
│       │              │ polling outbox              │           │
│       │              │──────────────│──────────────│───────────│──▶ SQL Server (lê OutboxMessages)
│       │              │ publica      │              │           │
│       │              │──────────────│──────────────│───────────│──▶ RabbitMQ (fila lab.pedidos.criado)
│       │              │ consome      │              │           │
│       │              │◀─────────────│──────────────│───────────│─── RabbitMQ
│       │              │ atualiza Status              │           │
│       │              │──────────────│──────────────│───────────│──▶ SQL Server (Status = Processado)
└─────────────────────────────────────────────────────────────────┘
Projetos compartilhados
Lab.Contracts — contratos de mensagem (PedidoCriado, PedidoProcessado). Records imutáveis. Não depende de nada.

Lab.Data — LabDbContext + entidades (Pedido, OutboxMessage). Depende do EF Core. Referenciado por API e Worker.

Regra de ouro
Serviço não referencia outro serviço. API e Worker referenciam apenas Lab.Contracts e Lab.Data. O Worker não referencia a API. Isso quebra o acoplamento e permite que cada serviço tenha seu próprio Dockerfile, imagem e ciclo de vida.

2. O fluxo ponta a ponta (o que acontece em cada etapa)
2.1 POST /pedidos (API)
Cliente envia POST /pedidos com JSON: { pedidoId, cliente, valor, criadoEm }

API valida e abre uma transação no SQL Server

Dentro da transação:

Insere Pedido (Status = Criado)

Insere OutboxMessage (Tipo = PedidoCriado, Payload = JSON do pedido, ProcessadoEm = NULL)

Commit da transação

Retorna 202 Accepted (assíncrono — o processamento acontece depois)

Por que outbox: o Pedido e a OutboxMessage são gravados na mesma transação. Se a API cair entre o insert e a publicação no RabbitMQ, a mensagem não se perde — ela está na outbox. Se a transação falhar, nenhum dos dois é gravado. É o padrão transactional outbox.

2.2 Polling da outbox (Worker)
O Worker tem um loop (PollOutboxAsync) que roda a cada 5 segundos:

Consulta OutboxMessages WHERE ProcessadoEm IS NULL

Para cada mensagem pendente:

Publica no RabbitMQ (fila lab.pedidos.criado)

Marca ProcessadoEm = DateTimeOffset.UtcNow

SaveChangesAsync — persiste as marcações

Dorme 5s e repete

Por que polling e não trigger: simplicidade. O polling é idempotente e tolerante a falha. Se o RabbitMQ cair, o PublishAsync lança exceção, o catch incrementa consecutiveFailures, e o loop tenta de novo. Após 10 falhas consecutivas, o Worker para com LogCritical (não fica em loop infinito).

2.3 Consumo (Worker)
O Worker também tem um consumer (ConsumeAsync) rodando em paralelo:

BasicConsumeAsync na fila lab.pedidos.criado

Quando chega mensagem:

Desserializa o PedidoCriado

Atualiza Pedido.Status = "Processado" no banco

BasicAckAsync (confirma o processamento)

Se falhar: BasicNackAsync(requeue: false) → mensagem vai para a DLQ (lab.pedidos.dlq)

Por que autoAck: false: se o Worker cair antes de processar, a mensagem volta para a fila e é reentregue. Com autoAck: true, a mensagem se perde.

2.4 O Task.WhenAll
O ExecuteAsync roda as duas tarefas em paralelo:

csharp
var pollingTask = PollOutboxAsync(stoppingToken);
var consumerTask = ConsumeAsync(stoppingToken);
await Task.WhenAll(pollingTask, consumerTask);
Se uma das duas lançar exceção não tratada, o WhenAll propaga e o host para. É intencional: se o polling ou o consumer morrer, o Worker inteiro deve morrer (e o Docker reinicia, ou você vê o erro).

3. Cada comando, explicado
3.1 Subir a stack
bash
cd ~/dev/lab-distributed/deploy
docker compose up -d --build
up — cria e inicia os containers

-d — detached (roda em background)

--build — rebuilda as imagens antes de subir (útil quando mudou código)

docker compose ps — mostra o estado dos containers

docker compose logs --tail=50 worker — últimas 50 linhas do log do Worker

docker compose logs -f api — segue o log da API em tempo real

3.2 Derrubar a stack
bash
docker compose down          # para e remove containers, preserva volumes
docker compose down -v       # para, remove containers E volumes nomeados
Atenção: down -v apaga volumes criados pelo Compose. Por isso o volume do SQL Server é externo (external: true) — ele não é criado pelo Compose, então o -v não o toca.

3.3 Testar o endpoint
bash
curl -i -X POST http://localhost:8080/pedidos \
  -H "Content-Type: application/json" \
  -d "{\"pedidoId\":\"$(cat /proc/sys/kernel/random/uuid)\",\"cliente\":\"Sergio\",\"valor\":100.00,\"criadoEm\":\"2026-12-15T12:00:00Z\"}"
-i — inclui os headers da resposta (para ver o 202)

-X POST — método HTTP

-H "Content-Type: application/json" — header obrigatório

-d "..." — corpo JSON

$(cat /proc/sys/kernel/random/uuid) — gera um UUID sem precisar de uuidgen

3.4 Consultar o banco
bash
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT PedidoId, Cliente, Status FROM Pedidos"
docker exec -it — executa comando dentro do container, interativo

lab-sqlserver — nome do container (do container_name no compose)

/opt/mssql-tools18/bin/sqlcmd — cliente SQL Server

-S localhost — servidor (dentro do container, é localhost)

-U sa — usuário

-P '...' — senha

-C — trust server certificate (necessário com TrustServerCertificate=True)

-d LabDistributed — banco

-Q "..." — query a executar

3.5 Consultar a fila no RabbitMQ
bash
docker exec -it lab-rabbitmq rabbitmqctl list_queues name messages
rabbitmqctl — CLI do RabbitMQ

list_queues name messages — lista filas com nome e quantidade de mensagens

Ready: 0, Unacked: 0 — fila vazia (tudo consumido e confirmado)

3.6 Publicar mensagem inválida (teste da DLQ)
bash
curl -u lab:lab -X POST http://localhost:15672/api/exchanges/%2f/amq.default/publish \
  -H "Content-Type: application/json" \
  -d '{"properties":{},"routing_key":"lab.pedidos.criado","payload":"{isso não é json}","payload_encoding":"string"}'
-u lab:lab — credenciais da management API

http://localhost:15672/api/... — management API do RabbitMQ

%2f — exchange padrão (/ URL-encoded)

routing_key — fila de destino

payload — corpo inválido, para forçar o consumer a falhar e mandar para a DLQ

3.7 Ver mensagens na DLQ
bash
curl -u lab:lab http://localhost:15672/api/queues/%2f/lab.pedidos.dlq | jq '.messages'
jq '.messages' — extrai o campo messages do JSON retornado

3.8 Ver o volume externo
bash
docker volume ls | grep sqlserver
Deve mostrar lab_sqlserver_data (o externo) e, se ainda existir, deploy_sqlserver_data (o antigo).

3.9 Verificar mounts do container
bash
docker inspect lab-sqlserver --format '{{range .Mounts}}{{.Type}} {{.Name}} {{.Destination}}{{"\n"}}{{end}}'
Mostra os volumes montados no container. O sqlserver_data deve aparecer como volume lab_sqlserver_data /var/opt/mssql.

3.10 Criar o volume externo (uma vez)
bash
docker volume create lab_sqlserver_data
O Compose com external: true não cria o volume — ele espera que exista. Se não existir, o up falha com external volume "lab_sqlserver_data" not found.

3.11 Rebuild limpo
bash
cd ~/dev/lab-distributed/deploy
docker compose down -v          # cuidado: -v apaga volumes do Compose (não o externo)
docker compose build --no-cache api worker
docker compose up -d
--no-cache — força rebuild sem cache de camadas (útil quando o cache está corrompido ou você quer garantir que tudo é reconstruído)

3.12 Git
bash
git add .
git commit -m "Etapa 3: SQL Server + Outbox + Lab.Data"
git push
4. Decisões de arquitetura e o porquê
Decisão	Por quê
Lab.Data como classlib	API e Worker precisam do LabDbContext e das entidades. Se o Worker referenciasse a API, haveria acoplamento (e o build quebrava com NETSDK1152). A classlib é a camada comum.
Worker não referencia API	Serviço não referencia serviço. O Worker só precisa de Lab.Contracts e Lab.Data.
Connection string via env var	12-factor. Appsettings por serviço, nunca compartilhado. Segredo não vai para o repositório.
Nome da chave LabDb ≠ nome do banco LabDistributed	A chave é um identificador lógico; o nome do banco é físico. Não precisam ser iguais. O que precisa bater é: chave no código = sufixo da env var; nome do banco no CREATE DATABASE = Database= no valor.
Volume externo para o SQL Server	docker compose down -v apaga volumes criados pelo Compose. Volume externo não é criado pelo Compose, então o -v não o toca.
EnsureCreated() no startup	Cria banco e schema se não existirem. Idempotente. Resolve o down -v no laboratório. Em produção, trocar por Migrate().
autoAck: false + BasicAckAsync	Garante reentrega se o Worker cair antes de processar.
IConnection singleton + canal por operação	Conexão AMQP é cara; canal é barato e não é thread-safe para publicação concorrente.
Guid no produtor	Permite idempotência no consumer (reconhecer duplicata pelo ID).
DateTimeOffset	Mensagem carrega fuso; DateTime puro perde informação.
Backoff exponencial + limite de tentativas	Loop de retry sem backoff e sem limite é bug. Se o dependente não existe, o serviço deve parar com erro claro.
Outbox com polling	Simplicidade. O polling é idempotente e tolerante a falha.
DLQ única com DLX fanout	Suficiente para o laboratório. DLX por tipo de erro entra se houver necessidade concreta.
5. O que cada projeto contém
Lab.Contracts
PedidoCriado (record)

PedidoProcessado (record)

Lab.Data
LabDbContext (DbContext)

Pedido (entidade)

OutboxMessage (entidade)

Pacotes: Microsoft.EntityFrameworkCore.SqlServer, Microsoft.EntityFrameworkCore.Design

Lab.Api
Program.cs — DI, AddDbContext, AddSingleton<IConnection>, AddScoped<PedidoPublisher>, endpoint POST /pedidos

PedidoPublisher — publica no RabbitMQ

PedidoService — grava Pedido + OutboxMessage na mesma transação

Referências: Lab.Contracts, Lab.Data

Pacotes: RabbitMQ.Client v7, Swashbuckle.AspNetCore 8.1.0

Lab.Worker
Program.cs — DI, AddDbContext, AddSingleton<IConnection>, AddSingleton<OutboxPublisher>, AddHostedService<Worker>

Worker.cs — ExecuteAsync (ConnectWithRetry + DeclareTopology + PollOutbox + Consume em paralelo), PollOutboxAsync, ConsumeAsync

OutboxPublisher.cs — publica OutboxMessage no RabbitMQ

Referências: Lab.Contracts, Lab.Data

Pacotes: RabbitMQ.Client v7

6. Dockerfiles
API (src/Lab.Api/Dockerfile)
Multi-stage: sdk:8.0 (build) → aspnet:8.0 (runtime)

Copia Lab.Contracts, Lab.Data, Lab.Api

ENTRYPOINT ["dotnet", "Lab.Api.dll"]

Expõe 8080

Worker (src/Lab.Worker/Dockerfile)
Multi-stage: sdk:8.0 (build) → runtime:8.0 (runtime)

Copia Lab.Contracts, Lab.Data, Lab.Worker (não copia Lab.Api)

ENTRYPOINT ["dotnet", "Lab.Worker.dll"]

Por que runtime:8.0 no Worker: o Worker não é uma aplicação ASP.NET, não precisa do ASP.NET Core runtime. A imagem runtime é menor (~110MB vs ~220MB).

7. docker-compose.yml (resumo)
rabbitmq — rabbitmq:3-management, healthcheck check_port_connectivity, volume rabbitmq_data

sqlserver — mssql/server:2022-latest, healthcheck sqlcmd SELECT 1, volume sqlserver_data (externo)

api — build src/Lab.Api/Dockerfile, env ConnectionStrings__LabDb, ASPNETCORE_URLS, depends_on rabbitmq + sqlserver (healthy)

worker — build src/Lab.Worker/Dockerfile, env ConnectionStrings__LabDb, depends_on rabbitmq + sqlserver (healthy)

Volumes:

yaml
volumes:
  rabbitmq_data:
  sqlserver_data:
    external: true
    name: lab_sqlserver_data
8. Lições arquiteturais (para o STEPS.md)
Serviço não referencia outro serviço. Código compartilhado vive em classlib (Lab.Contracts, Lab.Data).

Paliativo em cima de paliativo é sintoma de erro estrutural. No segundo paliativo, pare e conserte a estrutura.

Connection string via variável de ambiente (12-factor). Appsettings por serviço, nunca compartilhado.

Estado não pode depender do ciclo de vida do container. down -v apaga volumes nomeados. Volume externo + EnsureCreated()/Migrate() no startup.

docker compose down -v não pergunta. A proteção é externa: volume externo + script wrapper com confirmação. Nunca digite -v direto.

Loop de retry sem backoff e sem limite é bug, não feature. Backoff exponencial, teto de delay, limite de tentativas, CancellationToken.

Nome da chave da connection string ≠ nome do banco. Chave no código = sufixo da env var; nome do banco = Database= no valor.

Volume externo ≠ container fora do Docker. É um volume Docker com ciclo de vida desacoplado do Compose.

EnsureCreated() no laboratório, Migrate() em produção.

9. Comandos de verificação rápida
bash
# Estado dos containers
cd ~/dev/lab-distributed/deploy && docker compose ps

# Logs
docker compose logs --tail=50 api
docker compose logs --tail=50 worker

# Banco: pedidos
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT PedidoId, Cliente, Status FROM Pedidos"

# Banco: outbox
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT Id, Tipo, ProcessadoEm FROM OutboxMessages"

# Fila
docker exec -it lab-rabbitmq rabbitmqctl list_queues name messages

# Volume externo
docker volume ls | grep sqlserver

# Healthcheck do SQL Server
docker inspect lab-sqlserver --format '{{.State.Health.Status}}'
10. Próximas etapas (planejadas)
4 — CI/CD: GitHub Actions, build + testes + push no GHCR

5 — Kubernetes local: kind ou Docker Desktop k8s, manifests, ConfigMap/Secret

6 — Observabilidade: OpenTelemetry → Jaeger + Prometheus/Grafana + logs estruturados

7 — LLM: endpoint chamando API gratuita ou Ollama local

8 — Portar template para o sistema DDD real

Este documento cobre o que foi construído, por quê, e como verificar. Se algo não bate com o que você tem no repositório, me aponta que eu ajusto — o objetivo é que ele seja a fonte de verdade para revisão.

