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

## PONTO DE RETOMADA (13/12/2026)

Estado atual:
- Etapas 0, 1 e 2 concluídas e commitadas.
- Fluxo ponta a ponta funcionando: POST /pedidos → fila lab.pedidos.criado → Worker consome e loga.
- Ambiente VS Code + WSL com IntelliSense funcionando.

Próximo passo (quando retomar):
- Etapa 2.5: DLQ + idempotência no Worker. SEM configuração nova.
- Formato: eu proponho a solução, o assistente revisa (método inverte: não é mais receita).
- Tempo estimado: 1h30–2h.

Decisões pendentes:
- Depois da 2.5: escolher entre Etapa 3 (SQL Server + outbox) ou portar para o sistema DDD real (Etapa 7).
- CI/CD e LLM ficam para depois — são configuração chata, exigem energia.

O que NÃO fazer ao retomar:
- Não abrir VS Code settings.
- Não instalar nada.
- Não tocar em Dockerfile/compose.
- Ir direto para src/Lab.Worker/Worker.cs.

"Retomando o laboratório .NET distribuído. Aqui está o steps.md atual: [cole o conteúdo]. Quero fazer a Etapa 2.5 (DLQ + idempotência), no formato: eu proponho, você revisa."


# 1. Derrubar tudo e limpar o volume do RabbitMQ
cd ~/dev/lab-distributed/deploy
docker compose down -v

# 2. Subir de novo (com build, caso tenha alterado código)
docker compose up -d --build

# 3. Conferir se os 3 serviços estão de pé
docker compose ps

# 4. Ver os logs do worker (deve estar conectado e consumindo)
docker compose logs --tail=50 worker

echo $HOME
# deve imprimir algo como /home/seunome

ls -la ~/dev/lab-distributed
# deve listar o projeto

realpath ~/dev/lab-distributed
# deve imprimir /home/seunome/dev/lab-distributed

# Ver as filas existentes
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl list_queues name messages

# Deletar a fila específica
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl delete_queue lab.pedidos.criado

## criando um pedido falso pelo curl usando diretamente o rabbit para forcar o json falso 
curl -u lab:lab -X POST http://localhost:15672/api/exchanges/%2f/amq.default/publish \
  -H "Content-Type: application/json" \
  -d '{
    "properties": {},
    "routing_key": "lab.pedidos.criado",
    "payload": "{isso não é json}",
    "payload_encoding": "string"
  }'

  # Ver o estado das filas
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl list_queues name messages

#ver logs do worker
docker compose logs --tail=20 worker

#deletar uma DLQ
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl delete_queue lab.pedidos.dlq

cd ~/dev/lab-distributed/deploy

# deletar DLQ
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl delete_queue lab.pedidos.dlq

# reiniciar worker
docker compose restart worker

# ver filas
docker exec -it $(docker ps -qf "name=rabbitmq") rabbitmqctl list_queues name messages exclusive

# logs do worker
docker compose logs --tail=50 worker

# publicar JSON inválido (Teste 2)
curl -u lab:lab -X POST http://localhost:15672/api/exchanges/%2f/amq.default/publish \
  -H "Content-Type: application/json" \
  -d '{"properties":{},"routing_key":"lab.pedidos.criado","payload":"{isso não é json}","payload_encoding":"string"}'

  # 1. Ver todos os volumes (incluindo anônimos)
docker volume ls

# 2. Ver os mounts reais do container RabbitMQ
docker inspect <nome_do_container_rabbitmq> --format '{{json .Mounts}}' | jq

# Ver os mounts reais do container RabbitMQ
docker inspect lab-rabbitmq --format '{{json .Mounts}}' | jq

# Ver todos os volumes (incluindo os anônimos antigos)
docker volume ls

# 1. Ver em qual diretório você está
pwd

# 2. Ver o conteúdo do yml que o Docker está lendo (no diretório atual)
cat docker-compose.yml

# 3. Ver se há outro docker-compose.yml em outros lugares
find ~ -name "docker-compose.yml" 2>/dev/null

# 1. Parar e remover containers
docker compose down

# 2. Remover o volume anônimo antigo (o hash que apareceu no inspect)
docker volume rm 57ba02dbeebdcb0b5d242cceeaf0a3c0658bffa70e209b9b6d0feb4d651d7343

# 3. Subir com recriação forçada
docker compose up -d --build --force-recreate

# 4. Confirmar que o container monta o volume nomeado
docker inspect lab-rabbitmq --format '{{range .Mounts}}{{.Type}} {{.Name}} {{.Destination}}{{"\n"}}{{end}}'

# testando o caminho infeliz
curl -u lab:lab -X POST http://localhost:15672/api/exchanges/%2f/amq.default/publish \
  -H "Content-Type: application/json" \
  -d '{"properties":{},"routing_key":"lab.pedidos.criado","payload":"{isso não é json}","payload_encoding":"string"}'

  #verificando s DLQ
  curl -u lab:lab http://localhost:15672/api/queues/%2f/lab.pedidos.dlq | jq '.messages'

  #logs do worker
  docker compose logs --tail=50 worker

  Decisões registradas (resumo)
Idempotência em memória não foi implementada nesta etapa. O conceito foi entendido (record imutável + Guid no produtor + estado que muda mas dado é sagrado), mas a implementação fica para a Etapa 3, onde o banco resolve naturalmente (unique constraint / upsert por PedidoId).

DLQ única com DLX fanout é suficiente para o laboratório. DLX por tipo de erro (routing key) entra se houver necessidade concreta.

x-death headers são a fonte de verdade para diagnosticar por que uma mensagem caiu na DLQ (rejected vs expired vs max-length).

# subir stack
cd ~/dev/lab-distributed/deploy && docker compose up -d --build

# logs
docker compose logs --tail=50 worker
docker compose logs -f api

# parar
docker compose down          # mantém volumes
docker compose down -v       # limpa volumes nomeados (RabbitMQ)

# testar endpoint
curl -i -X POST http://localhost:8080/pedidos \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"<guid>","cliente":"Sergio","valor":100.00,"criadoEm":"2026-12-13T12:00:00Z"}'

# publicar JSON inválido (caminho infeliz → DLQ)
curl -u lab:lab -X POST http://localhost:15672/api/exchanges/%2f/amq.default/publish \
  -H "Content-Type: application/json" \
  -d '{"properties":{},"routing_key":"lab.pedidos.criado","payload":"{isso não é json}","payload_encoding":"string"}'

# ver mensagens na DLQ
curl -u lab:lab http://localhost:15672/api/queues/%2f/lab.pedidos.dlq | jq '.messages'

# ler conteúdo da DLQ sem remover
curl -u lab:lab -X POST http://localhost:15672/api/queues/%2f/lab.pedidos.dlq/get \
  -H "Content-Type: application/json" \
  -d '{"count":10,"ackmode":"ack_requeue_true","encoding":"auto"}'

# ver mounts do container RabbitMQ (sem jq)
docker inspect lab-rabbitmq --format '{{range .Mounts}}{{.Type}} {{.Name}} {{.Destination}}{{"\n"}}{{end}}'

# RabbitMQ UI
http://localhost:15672  (lab / lab)

# build local
dotnet build

# git
git add . && git commit -m "..." && git push


# Derrubar só o worker
docker compose stop worker

# Derrubar só o rabbitmq
docker compose stop rabbitmq

# Subir só o sqlserver
docker compose up -d sqlserver

# Derrubar tudo, menos o sqlserver
docker compose stop api worker rabbitmq

#banco de dados teste rodando no docker container somente para sql express
CREATE DATABASE LabDistributed;
GO

USE LabDistributed;
GO

CREATE TABLE Pedidos (
    PedidoId UNIQUEIDENTIFIER PRIMARY KEY,
    Cliente NVARCHAR(200) NOT NULL,
    Valor DECIMAL(18,2) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL,
    Status NVARCHAR(50) NOT NULL DEFAULT 'Criado'
);

CREATE TABLE OutboxMessages (
    Id UNIQUEIDENTIFIER PRIMARY KEY DEFAULT NEWID(),
    Tipo NVARCHAR(200) NOT NULL,
    Payload NVARCHAR(MAX) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL DEFAULT SYSDATETIMEOFFSET(),
    ProcessadoEm DATETIMEOFFSET NULL
);
Nome do servidor: localhost,1433

Autenticação: SQL Server Authentication

Login: sa

Senha: a que você definiu em MSSQL_SA_PASSWORD = SuaSenhaForte!123

#Instalar a ferramenta global dotnet-ef
dotnet tool install --global dotnet-ef --version 8.0.*

# Entre no diretório do projeto que contém o arquivo .csproj
cd ~/dev/lab-distributed/src/Lab.Api

#instale o pacote design
cd ~/dev/lab-distributed/src/Lab.Api
dotnet add package Microsoft.EntityFrameworkCore.Design --version 8.0.*

#instale package ef sql server
dotnet add package Microsoft.EntityFrameworkCore.SqlServer --version 8.0.*

# Depois execute o scaffold
dotnet-ef dbcontext scaffold "Server=localhost,1433;Database=LabDistributed;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;" Microsoft.EntityFrameworkCore.SqlServer -o Models -c LabDbContext

# importante ! caso não funcione o copia e cola do scaffolding , precisa criar um arquivo no mesmo diretorio e colar o comando e chamar depois
nano scaffold.sh
#cole dentro
#!/bin/bash
dotnet-ef dbcontext scaffold \
  "Server=localhost,1433;Database=LabDistributed;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;" \
  Microsoft.EntityFrameworkCore.SqlServer \
  -o Models \
  -c LabDbContext
  #chame no mesmo diretorio
  bash scaffold.sh


  # importante : separar as models 
  Se você preferir a Opção 2 (mais limpa)
Criar src/Lab.Data/Lab.Data.csproj (classlib)

Mover Models/ de Lab.Api para Lab.Data

Ajustar o namespace para Lab.Data.Models

Lab.Api e Lab.Worker referenciam Lab.Data

Lab.Api e Lab.Worker registram AddDbContext<LabDbContext> com using Lab.Data.Models;
Agora: seguir com a Opção 1 para o laboratório andar (o Worker.cs funciona, o fluxo é validado).

Registrar no STEPS como dívida técnica: "Worker referencia Lab.Api para acessar o DbContext; refatorar para Lab.Data na próxima iteração".

Depois (quando o fluxo estiver validado): fazer a Opção 2 — criar Lab.Data, mover Models/, ajustar referências. É mecânico e leva pouco tempo.

Dívida técnica (Etapa 3): o Lab.Worker referencia Lab.Api para acessar LabDbContext e entidades. Isso causa conflito de appsettings.json no publish (NETSDK1152), carrega ASP.NET Core no Worker e inverte a direção das dependências. Refatorar para Lab.Data (classlib com DbContext + entidades) na próxima iteração. Solução temporária aplicada: CopyToPublishDirectory="Never" nos appsettings do Lab.Api.


# para amanha
Criar src/Lab.Data/Lab.Data.csproj (classlib)

Mover Models/ (DbContext + entidades) de Lab.Api para Lab.Data

Ajustar namespace para Lab.Data.Models (ou Lab.Data)

Lab.Api e Lab.Worker referenciam Lab.Data

Lab.Worker deixa de referenciar Lab.Api; Lab.Worker.csproj perde o ProjectReference para Lab.Api

Dockerfile do Worker volta a copiar só Lab.Contracts, Lab.Data e Lab.Worker; imagem final volta a runtime:8.0

Remover o CopyToPublishDirectory="Never" do Lab.Api.csproj (o appsettings.json da API volta a ser copiado)

Remover o ErrorOnDuplicatePublishOutputFiles (não é mais necessário)

Registro para o STEPS
Se quiser, amanhã eu te ajudo a atualizar o STEPS com:

Etapa 3 (em andamento): SQL Server em container + Outbox implementado; API gravando Pedido + Outbox; Worker com polling + consumer + idempotência; fluxo feliz ainda não validado ponta a ponta (API sem connection string por causa do paliativo).

Dívida técnica aberta: acoplamento Worker→API (Opção 1) causou NETSDK1152, imagem aspnet:8.0 no Worker, appsettings.json ausente no container da API. Refatorar para Lab.Data (Opção 2) antes de validar o fluxo feliz.

Lição registrada: paliativo em cima de paliativo é sintoma de erro estrutural; a solução é a camada comum (Lab.Data), não mais um paliativo.

Decisões que ficaram para amanhã
Migrar para Opção 2 (Lab.Data): classlib com LabDbContext + entidades, referenciada por API e Worker. Worker deixa de referenciar API. Dockerfile do Worker volta a runtime:8.0. CopyToPublishDirectory="Never" sai do Lab.Api.csproj.

Depois: validar o fluxo feliz (POST → Pedido + Outbox → Worker publica → Worker consome → Status = "Processado" → ACK).

Depois: testar os cenários A/B/C (derrubar broker, Worker, banco).

O que registrar no STEPS amanhã
Etapa 3 em andamento: SQL Server em container, Outbox implementado, Worker com polling + consumer + idempotência, fluxo feliz ainda não validado (API sem connection string por causa do paliativo).

Dívida técnica: acoplamento Worker→API; refatorar para Lab.Data antes de validar o fluxo feliz.

Lição: paliativo em cima de paliativo é sintoma de erro estrutural; a solução é a camada comum, não mais um paliativo.

# Estrutura atual dos projetos
find src -maxdepth 2 -name "*.csproj"

# Referências atuais (o que está acoplado)
grep -r "ProjectReference" src/*/*.csproj

# Onde está o DbContext e as entidades hoje
find src -path "*/Models/*" -type f

#criar o projeto lab.Data
cd ~/dev/lab-distributed

dotnet new classlib -n Lab.Data -o src/Lab.Data -f net8.0

# Remover o Class1.cs default
rm src/Lab.Data/Class1.cs

#adicionar a solution
dotnet sln add src/Lab.Data/Lab.Data.csproj

#Pacotes no Lab.Data (ele é dono do DbContext, então precisa do EF):

cd src/Lab.Data
dotnet add package Microsoft.EntityFrameworkCore.SqlServer --version 8.0.*
dotnet add package Microsoft.EntityFrameworkCore.Design --version 8.0.*

#Passo 2 — Mover Models para Lab.Data
cd ~/dev/lab-distributed

# Criar a pasta Models dentro do Lab.Data
mkdir -p src/Lab.Data/Models

# Mover os arquivos (ajuste se o scaffold gerou em outro lugar)
mv src/Lab.Api/Models/*.cs src/Lab.Data/Models/

# Remover a pasta vazia
rmdir src/Lab.Api/Models

#Critério de aceite: Lab.Data compila sozinho: não se esqueca de mudar os namespaces
dotnet build src/Lab.Data/Lab.Data.csproj

#Passo 3 — Referências: Api e Worker apontam para Lab.Data
cd ~/dev/lab-distributed

# Api referencia Lab.Data
dotnet add src/Lab.Api/Lab.Api.csproj reference src/Lab.Data/Lab.Data.csproj

# Worker referencia Lab.Data
dotnet add src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Data/Lab.Data.csproj

# Worker DEIXA de referenciar Lab.Api
dotnet remove src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Api/Lab.Api.csproj

#Busque todos os using Lab.Api.Models no repo:
grep -rn "Lab.Api.Models" src/

# Só remova se você adicionou especificamente para o scaffold e a API não usa diretamente
# Verifique primeiro:
grep -rn "EntityFrameworkCore" src/Lab.Api/

#ajustar Dockerfile do worker
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/Lab.Contracts/Lab.Contracts.csproj src/Lab.Contracts/
COPY src/Lab.Data/Lab.Data.csproj src/Lab.Data/
COPY src/Lab.Worker/Lab.Worker.csproj src/Lab.Worker/

RUN dotnet restore src/Lab.Worker/Lab.Worker.csproj

COPY src/ src/
RUN dotnet publish src/Lab.Worker/Lab.Worker.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Lab.Worker.dll"]

# confirme se nao existe referencia de worker na api e vice-versa (desacoplados)

#0.5.1 — Descobrir o que a API realmente usa de EF
cd ~/dev/lab-distributed

# Pacotes EF no csproj da API
grep -i "EntityFrameworkCore" src/Lab.Api/Lab.Api.csproj

# Onde a API toca EF no código
grep -rn "EntityFrameworkCore\|DbContext\|LabDbContext\|Models" src/Lab.Api/ --include="*.cs"

#0.5.2 — Remover os pacotes do csproj
cd ~/dev/lab-distributed/src/Lab.Api

dotnet remove package Microsoft.EntityFrameworkCore.Design
dotnet remove package Microsoft.EntityFrameworkCore.SqlServer

dotnet remove package Microsoft.EntityFrameworkCore
dotnet remove package Microsoft.EntityFrameworkCore.Tools

#0.5.3 — Limpar bin/obj da API (as DLLs antigas)
cd ~/dev/lab-distributed

# Limpar só o projeto da API
dotnet clean src/Lab.Api/Lab.Api.csproj

# Remover bin/obj na mão (dotnet clean às vezes deixa resíduo)
rm -rf src/Lab.Api/bin src/Lab.Api/obj
# Confirmar que não há resíduo de EF no bin/obj da API
find src/Lab.Api -name "*EntityFramework*" 2>/dev/null
# não deve retornar nada

#tirar tudo, suas dlls tbm
grep -rn "using Microsoft.EntityFrameworkCore\|using Lab.Api.Models" src/Lab.Api/ --include="*.cs"

#Confirme qual é o caso( program.cs em api não acha using Lab.Data.Models; )
cd ~/dev/lab-distributed

# 1. O Lab.Data existe?
ls -la src/Lab.Data/ 2>/dev/null
cat src/Lab.Data/Lab.Data.csproj 2>/dev/null

# 2. A API referencia o Lab.Data?
grep -i "Lab.Data" src/Lab.Api/Lab.Api.csproj

# 3. Qual namespace está dentro dos Models movidos?
grep -rn "^namespace" src/Lab.Data/Models/ 2>/dev/null
# ou, se ainda não moveu:
grep -rn "^namespace" src/Lab.Api/Models/ 2>/dev/null

# 4. Onde está o using que falhou?
grep -rn "using Lab.Data.Models" src/Lab.Api/

#1. Confirmar o estado real
cd ~/dev/lab-distributed

# Lab.Data existe?
ls -la src/Lab.Data/ 2>/dev/null || echo "NAO EXISTE"

# API referencia Lab.Data?
grep -i "Lab.Data" src/Lab.Api/Lab.Api.csproj || echo "SEM REFERENCIA"

# Onde estão os Models hoje?
find src -path "*/Models/*.cs" -type f

# Referenciar Lab.Data na API e no Worker; remover Worker→Api (Passo 3)
cd ~/dev/lab-distributed

dotnet add src/Lab.Api/Lab.Api.csproj reference src/Lab.Data/Lab.Data.csproj
dotnet add src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Data/Lab.Data.csproj
dotnet remove src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Api/Lab.Api.csproj

# Trocar usings antigos no código
grep -rn "using Lab.Api.Models" src/ --include="*.cs"

cd ~/dev/lab-distributed

# 1. Confirmar o estado dos csproj
echo "=== API ==="
grep -i "ProjectReference" src/Lab.Api/Lab.Api.csproj
echo "=== WORKER ==="
grep -i "ProjectReference" src/Lab.Worker/Lab.Worker.csproj

#Correção (Worker)
# Worker ganha referência ao Lab.Data
dotnet add src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Data/Lab.Data.csproj

# Worker perde a referência ao Lab.Api
dotnet remove src/Lab.Worker/Lab.Worker.csproj reference src/Lab.Api/Lab.Api.csproj

# 1. O Lab.Data compila sozinho?
dotnet build src/Lab.Data/Lab.Data.csproj

# Remover os paliativos do Lab.Api.csproj
cd ~/dev/lab-distributed
cat src/Lab.Api/Lab.Api.csproj  #Critério de aceite: o csproj da API tem só SDK, TargetFramework, PackageReferences legítimos e ProjectReferences (Lab.Contracts, Lab.Data). Nada de hack de publish.


#Passo 7 — Build limpo e validação
cd ~/dev/lab-distributed

# Build local primeiro (pega erro de compilação rápido)
dotnet build

# Limpar imagens antigas para forçar rebuild real
cd deploy
docker compose down -v
docker compose build --no-cache api worker

# Subir
docker compose up -d

# Conferir
docker compose ps
docker compose logs --tail=50 api
docker compose logs --tail=50 worker

#validar o arquivo de deploy - veja a identacao e o padrao 
services:
  rabbitmq:
    image: rabbitmq:3-management
    container_name: lab-rabbitmq
    hostname: rabbitmq
    ports:
      - "5672:5672"
      - "15672:15672"
    environment:
      RABBITMQ_DEFAULT_USER: lab
      RABBITMQ_DEFAULT_PASS: lab
    volumes:
      - rabbitmq_data:/var/lib/rabbitmq
    healthcheck:
      test: ["CMD", "rabbitmq-diagnostics", "-q", "ping"]
      interval: 10s
      timeout: 5s
      retries: 5

  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    container_name: lab-sqlserver
    hostname: sqlserver
    ports:
      - "1433:1433"
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "SuaSenhaForte!123"
      MSSQL_PID: "Express"
    volumes:
      - sqlserver_data:/var/opt/mssql
    healthcheck:
      test: ["CMD-SHELL", "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q 'SELECT 1' || exit 1"]
      interval: 10s
      timeout: 5s
      retries: 5

  api:
    build:
      context: ..
      dockerfile: src/Lab.Api/Dockerfile
    container_name: lab-api
    ports:
      - "8080:8080"
    environment:
      ConnectionStrings__LabDb: "Server=sqlserver,1433;Database=LabDistributed;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;"
      ASPNETCORE_URLS: "http://+:8080"
    depends_on:
      rabbitmq:
        condition: service_healthy
      sqlserver:
        condition: service_healthy

  worker:
    build:
      context: ..
      dockerfile: src/Lab.Worker/Dockerfile
    container_name: lab-worker
    environment:
      ConnectionStrings__LabDb: "Server=sqlserver,1433;Database=LabDistributed;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;"
    depends_on:
      rabbitmq:
        condition: service_healthy
      sqlserver:
        condition: service_healthy

volumes:
  rabbitmq_data:
  sqlserver_data:

  #validar antes de subir 
  cd ~/dev/lab-distributed/deploy

# O compose lê o arquivo sem erro?
docker compose config

# A env var aparece nos dois serviços?
docker compose config | grep -A2 ConnectionStrings


#Passo 7 — Build limpo e subir
cd ~/dev/lab-distributed

# 1. Build local primeiro (pega erro de compilação rápido)
dotnet build

# 2. Se compilar, limpar tudo e rebuildar do zero
cd deploy
docker compose down -v
docker compose build --no-cache api worker

# 3. Subir
docker compose up -d

# 4. Conferir estado
docker compose ps
docker compose logs --tail=50 api
docker compose logs --tail=50 worker

#Passo 7 — Rebuild limpo e subir
cd ~/dev/lab-distributed/deploy

# Limpar tudo (containers + volumes) e rebuildar do zero
docker compose down -v
docker compose build --no-cache api worker
docker compose up -d

# Conferir
docker compose ps
docker compose logs --tail=50 api
docker compose logs --tail=50 worker

#atenção : build e run não garante que o serviço esta up de fato: precisa sempre rodar os logs de serviço
cd ~/dev/lab-distributed/deploy
docker compose down -v
docker compose up -d

# Verificar logs do worker
docker compose logs -f worker

#atenção : docker compose down -v pode ter destruido o banco criado da imagem docker , e vamos verificar
docker exec -it $(docker ps -qf "name=sqlserver") /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C \
  -Q "SELECT name FROM sys.databases"

# neste caso desapareceu o banco mesmo, temos que recria-lo
docker exec -it $(docker ps -qf "name=sqlserver") /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C \
  -Q "CREATE DATABASE LabDistributed"

#se o docker não estiver com o bando rondando
cd ~/dev/lab-distributed/deploy
docker compose up -d sqlserver
docker compose logs --tail=30 sqlserver

#criar o banco e as tabelas por script bash 
# Criar o banco
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C \
  -Q "CREATE DATABASE LabDistributed"

# Criar as tabelas
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "
CREATE TABLE Pedidos (
    PedidoId UNIQUEIDENTIFIER PRIMARY KEY,
    Cliente NVARCHAR(200) NOT NULL,
    Valor DECIMAL(18,2) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL,
    Status NVARCHAR(50) NOT NULL DEFAULT 'Criado'
);
CREATE TABLE OutboxMessages (
    Id UNIQUEIDENTIFIER PRIMARY KEY DEFAULT NEWID(),
    Tipo NVARCHAR(200) NOT NULL,
    Payload NVARCHAR(MAX) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL DEFAULT SYSDATETIMEOFFSET(),
    ProcessadoEm DATETIMEOFFSET NULL
);
"

#5. Reiniciar o Worker
cd ~/dev/lab-distributed/deploy
docker compose restart worker
docker compose logs --tail=30 worker

#atenção : nunca digitar -v  pois apaga o banco , por isso estamos criando um alias no docker para nunca deletar o banco sem querer
alias dcd='docker compose down'
alias dcdv='echo "⚠️  ATENÇÃO: isso apaga o banco! Digite CONFIRMO para continuar"; read x; [ "$x" = "CONFIRMO" ] && docker compose down -v'

#opçao melhor : deixar o volume do banco fora do compose , assim o -v não afeta o banco 

#1. Criar o volume manualmente (uma vez)
cd ~/dev/lab-distributed/deploy
docker compose config | grep -A3 "volumes:"

# veja o nome do projeto
docker compose ls

# Com name: lab_sqlserver_data, o Compose procura exatamente esse volume, independente do nome do projeto. Aí você cria:
docker volume create lab_sqlserver_data

#3. Testar a proteção

# Derruba tudo com -v
docker compose down -v

# O volume do SQL Server deve continuar existindo
docker volume ls | grep lab_sqlserver_data

# Ver o estado real dos containers (qual container esta rodando)
cd ~/dev/lab-distributed/deploy
docker compose ps

# Containers rodando (todos, não só do compose)
docker ps

# Containers parados (todos)
docker ps -a

# Volumes existentes
docker volume ls

# Projetos compose conhecidos
docker compose ls

# remover banco vazio criado a toa 
docker volume rm lab_sqlserver_data

#verificar se algum volume existe o sql server 
docker volume ls | grep sqlserver

# caso não exista , recriar com o mesmo nome da referencia no yml
docker volume create lab_sqlserver_data
docker compose up -d

#recriar as tables no container externo novo ( agora docker compose down -v não apaga este volume pois esta fora do compose)
cd ~/dev/lab-distributed/deploy
docker compose up -d sqlserver
# aguardar healthy
docker compose ps

docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C \
  -Q "CREATE DATABASE LabDistributed"

docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "
CREATE TABLE Pedidos (
    PedidoId UNIQUEIDENTIFIER PRIMARY KEY,
    Cliente NVARCHAR(200) NOT NULL,
    Valor DECIMAL(18,2) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL,
    Status NVARCHAR(50) NOT NULL DEFAULT 'Criado'
);
CREATE TABLE OutboxMessages (
    Id UNIQUEIDENTIFIER PRIMARY KEY DEFAULT NEWID(),
    Tipo NVARCHAR(200) NOT NULL,
    Payload NVARCHAR(MAX) NOT NULL,
    CriadoEm DATETIMEOFFSET NOT NULL DEFAULT SYSDATETIMEOFFSET(),
    ProcessadoEm DATETIMEOFFSET NULL
);
"

# worker.cs consideracoes 
Para o laboratório agora, EnsureCreatedAsync resolve: cria banco e tabelas se não existirem. 
Quando você entrar na etapa de migrations (produção), troca por MigrateAsync.
 Por ora, EnsureCreatedAsync é o caminho.

 #rebuild do worker
 docker compose build worker && docker compose up -d worker

 #com os 4 servicos de pe , caminho feliz
 # 1. POST
curl -i -X POST http://localhost:8080/pedidos \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"'$(uuidgen)'","cliente":"Sergio","valor":100.00,"criadoEm":"2026-12-15T12:00:00Z"}'

#caso der problema com uuid
sudo apt install -y uuid-runtime

#uma vez dando 202 accepted , agora valida o resto do fluxo
# 2. Pedido no banco (deve estar "Criado" logo após o POST)
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT PedidoId, Cliente, Status FROM Pedidos"

# 3. OutboxMessage (ProcessadoEm NULL logo após o POST)
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT Id, Tipo, ProcessadoEm FROM OutboxMessages"

# 4. Logs do Worker (publicou + consumiu)
docker compose logs --tail=50 worker

# 5. Status depois do processamento (deve ser "Processado")
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT PedidoId, Status FROM Pedidos"

# 6. Fila vazia
docker exec -it lab-rabbitmq rabbitmqctl list_queues name messages

#. Teste do loop (backoff) loop infinito não acontece mais
# Para o SQL Server
docker compose stop sqlserver

# Observa os logs do Worker por ~2 minutos -> Desistindo do polling após 10 falhas consecutivas. apos 2 minutos
docker compose logs -f worker

#depois suba novamente os servicos 
docker compose start sqlserver
docker compose up -d worker
docker compose logs --tail=30 worker

#3. Teste do down -v (proteção do volume externo)
cd ~/dev/lab-distributed/deploy
docker compose down -v

# O volume externo deve sobreviver
docker volume ls | grep lab_sqlserver_data

# Subir de novo
docker compose up -d
docker compose ps

#teste de centenas de requisições :
sudo apt install -y hey
#Gera carga HTTP concorrente:
hey -n 1000 -c 50 -m POST \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"'$(cat /proc/sys/kernel/random/uuid)'","cliente":"Sergio","valor":100.00,"criadoEm":"2026-12-15T12:00:00Z"}' \
  http://localhost:8080/pedidos

  -n 1000 — 1000 requisições no total

-c 50 — 50 concorrentes simultâneos

-m POST — método

-d — corpo (mas atenção: o pedidoId é fixo no comando acima; para variar, precisa de script)

Limitação: o pedidoId é o mesmo em todas as requisições. Para variar, use um script que gere UUID por requisição.

#opção B : k6 (mais poderoso, para cenários)
sudo apt install -y k6

Script load.js:

import http from 'k6/http';
import { check } from 'k6';
import { randomUUID } from 'https://jslib.k6.io/k6-utils/1.4.0/index.js';

export const options = {
  scenarios: {
    constant_load: {
      executor: 'constant-arrival-rate',
      rate: 100,           // 100 req/s
      timeUnit: '1s',
      duration: '30s',     // 30 segundos
      preAllocatedVUs: 50, // 50 VUs pré-alocadas
      maxVUs: 200,
    },
  },
};

export default function () {
  const payload = JSON.stringify({
    pedidoId: randomUUID(),
    cliente: `Cliente-${__VU}-${__ITER}`,
    valor: Math.random() * 1000,
    criadoEm: new Date().toISOString(),
  });

  const res = http.post('http://localhost:8080/pedidos', payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'status is 202': (r) => r.status === 202,
  });
}

#como rodar:
k6 run load.js


#3. O que observar durante o teste

#3.1 Na API
docker compose logs -f api | grep -E "POST|error|fail"

Taxa de 202 vs 500

Exceções de conexão com o banco (pool esgotado?)

Tempo de resposta (se logar)

#3.2 No Worker
docker compose logs -f worker | grep -E "Outbox|Publicado|Processado|Falha"

Quantas mensagens pendentes por ciclo (Outbox: N mensagens pendentes)

Se o N cresce (backpressure) ou se mantém estável (Worker dá conta)

Falhas de publicação (RabbitMQ sobrecarregado?)

#3.3 No banco
# Quantos pedidos criados vs processados
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT Status, COUNT(*) FROM Pedidos GROUP BY Status"

# Quantas outbox pendentes
docker exec -it lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed \
  -Q "SELECT COUNT(*) FROM OutboxMessages WHERE ProcessadoEm IS NULL"

  #3.4 Na fila do RabbitMQ
  docker exec -it lab-rabbitmq rabbitmqctl list_queues name messages messages_ready messages_unacknowledged

  #3.5 No Docker (CPU/memória)
  docker stats

CPU de cada container

Memória

Se algum container está em 100% de CPU, é o gargalo

#4. Cenários de teste (do mais simples ao mais revelador)

Cenário 1 — Carga constante moderada
100 req/s por 30s = 3.000 pedidos

Observar: taxa de 202, latência, se o Worker dá conta, se a outbox drena

O que aprende: throughput sustentado do sistema.

Cenário 2 — Ramp-up (carga crescente)
10 → 50 → 100 → 200 → 500 req/s, 10s cada

Observar: em que ponto o sistema quebra (500? taxa de erro sobe?)

O que aprende: ponto de saturação.

Cenário 3 — Spike (pico súbito)
0 → 500 req/s por 5s → 0

Observar: a fila cresce? O Worker drena depois? O banco aguenta o pico?

O que aprende: comportamento sob pico (backpressure, recuperação).

Cenário 4 — Derrubar o Worker sob carga
Carga de 100 req/s, derrubar o Worker no meio (docker compose stop worker)

Observar: a fila cresce? A outbox acumula? Quando o Worker volta, drena?

O que aprende: resiliência do consumer; acúmulo de mensagens.

Cenário 5 — Derrubar o RabbitMQ sob carga
Carga de 100 req/s, derrubar o RabbitMQ (docker compose stop rabbitmq)

Observar: a API continua aceitando POST? (Sim, outbox segura.) O Worker loga falhas de publicação? Após 10 falhas, para?

Subir o RabbitMQ de novo: o Worker reconecta? Publica o acumulado?

O que aprende: resiliência do publisher; backoff; recuperação.

Cenário 6 — Derrubar o SQL Server sob carga
Carga de 100 req/s, derrubar o SQL Server (docker compose stop sqlserver)

Observar: a API retorna 500? O Worker para após 10 falhas? Quando volta, reconecta?

O que aprende: resiliência do banco; comportamento do ConnectWithRetryAsync.

Cenário 7 — Soak test (longa duração)
50 req/s por 30 minutos

Observar: memória cresce? Conexões vazam? Latência degrada?

O que aprende: vazamentos, degradação.

#5. O que você vai descobrir (e por que isso é valioso)

Alguns problemas que só aparecem sob carga:

Pool de conexões do EF Core esgotado. A API abre uma conexão por request; com 50 concorrentes, o pool (default 100) pode esgotar. Sintoma: Timeout expired no log da API.

Contenção no banco. Muitos INSERT simultâneos em Pedidos e OutboxMessages → locks, deadlocks, latência alta. Sintoma: SqlException de deadlock.

Polling da outbox não dá conta. Se a API grava 100/s e o Worker publica 50/s, a outbox cresce. Sintoma: Outbox: N mensagens pendentes com N crescente.

Canal do RabbitMQ não é thread-safe. Se o Worker publica em paralelo no mesmo canal, pode corromper. Sintoma: AlreadyClosedException ou InvalidOperationException.

autoAck: false com consumer lento. Se o Worker não dá BasicAck a tempo, o RabbitMQ reentrega. Sintoma: mensagens processadas duas vezes (idempotência importa!).

DLQ enche. Se muitas mensagens falham, a DLQ cresce. Sintoma: lab.pedidos.dlq com muitas mensagens.

Cada um desses é uma lição de arquitetura que o laboratório atual não te ensinou — e que o teste de carga vai ensinar.

#6. O que fazer agora

Passo 1 — Escolher a ferramenta
Recomendo k6 (Opção B) para cenários mais ricos, ou o script bash (Opção C) para um primeiro teste rápido. O hey é limitado pelo pedidoId fixo.

Passo 2 — Criar o harness no repositório
text
deploy/
  load/
    load.js          # k6 script
    run-load.sh      # wrapper que sobe a stack, roda o k6, coleta métricas
O run-load.sh pode:

Subir a stack (docker compose up -d)

Rodar o k6

Coletar docker stats, list_queues, contagens do banco

Salvar em deploy/load/results/<timestamp>/

Passo 3 — Rodar o Cenário 1 (carga constante moderada)
100 req/s por 30s. Observar os cinco pontos (API, Worker, banco, fila, Docker stats). Registrar os números.

Passo 4 — Rodar os Cenários 4, 5, 6 (falhas sob carga)
Derrubar Worker, RabbitMQ, SQL Server sob carga. Observar recuperação.

Passo 5 — Registrar no STEPS.md
Nova seção "Etapa 3.5 — Teste de carga" com:

Ferramenta usada

Cenários rodados

Números observados (throughput, latência, taxa de erro)

Gargalos encontrados

Lições aprendidas

#7. Uma sugestão de método
Como você disse "só testando", sugiro um método científico:

Hipótese: "O sistema sustenta 100 req/s sem erro."

Experimento: rodar o Cenário 1.

Observação: taxa de 202, latência, fila, banco.

Conclusão: confirmou ou refutou? Se refutou, onde está o gargalo?

Próxima hipótese: "O gargalo é o pool de conexões." → testar com pool maior.

Repetir.

Cada ciclo é uma lição. O objetivo não é "passar no teste" — é descobrir onde quebra e por quê.

#Uma sugestão para o dia do stress
Quando for rodar o teste de carga, lembra do método: hipótese → experimento → observação → conclusão. Não é "rodar e ver o que acontece". É:

Escrever a hipótese ("o sistema sustenta 100 req/s sem erro")

Rodar o cenário

Coletar os cinco pontos (API, Worker, banco, fila, Docker stats)

Comparar com a hipótese

Registrar no STEPS.md

Cada ciclo é uma lição. O objetivo não é "passar" — é descobrir onde quebra e por quê.

#sobre commitar

#1. Ver o que está pendente
cd ~/dev/lab-distributed
git status
git diff --stat

#2. Conferir que o build está limpo
dotnet build

#3. Conferir que a stack sobe do zero
cd deploy
docker compose down
docker compose up -d --build
docker compose ps

#4. Commit
cd ~/dev/lab-distributed
git add .
git commit -m "Etapa 3: SQL Server + Outbox + Lab.Data + volume externo + backoff"

#Mensagem sugerida (ou a sua, se preferir):
"Etapa 3: SQL Server + Outbox + Lab.Data

- Lab.Data: classlib com LabDbContext + entidades (Pedido, OutboxMessage)
- API e Worker referenciam Lab.Data; Worker não referencia mais a API
- Connection string via env var (ConnectionStrings__LabDb)
- Volume externo lab_sqlserver_data (protegido do down -v)
- EnsureCreated no startup do Worker
- PollOutboxAsync com backoff exponencial e limite de tentativas
- OutboxPublisher registrado no DI do Worker
- Fluxo feliz validado: POST → Pedido + Outbox → Worker publica → consome → Status Processado"
#5. Push
git push
#Se o remoto ainda não estiver configurado:
git remote -v
# se não tiver origin:
git remote add origin https://github.com/<seu-usuario>/lab-distributed.git
git push -u origin main
#6. Conferir no GitHub

#Sobre o que não commitar
cat .gitignore

# exemplos do que não subir
bin/
obj/
.vs/
*.user
