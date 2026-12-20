# Comandos usados hoje (lab-distributed)

## Build por projeto

# Compila apenas o Lab.Data (DbContext, entidades, migrations)
dotnet build src/Lab.Data

# Compila apenas o Lab.Api (API, ConsultaPublisher, PedidoService, PedidoReadService)
dotnet build src/Lab.Api

# Compila apenas o Lab.Worker (Worker, LeituraWorker, PedidoAtualizadoWorker, PedidoRemovidoWorker)
dotnet build src/Lab.Worker

# Compila a solution inteira
dotnet build lab-distributed.sln

## Docker Compose

# Sobe todos os serviços em background (rabbitmq, sqlserver, api, 4 workers)
docker compose up -d

# Sobe apenas o RabbitMQ (útil para deletar filas antes de subir os workers)
docker compose up -d rabbitmq

# Para e remove os containers do projeto (mantém volumes)
docker compose down

# Para, remove containers e remove containers órfãos de configurações antigas
docker compose down --remove-orphans

# Lista os containers do projeto e seus status
docker compose ps

# Mostra os logs de um serviço específico
docker compose logs worker-criado
docker compose logs worker-consulta
docker compose logs worker-atualizado
docker compose logs worker-removido
docker compose logs api

# Segue os logs em tempo real
docker compose logs -f worker-criado

# Remove um container específico à força (ex.: lab-worker órfão)
docker rm -f lab-worker

## RabbitMQ (via rabbitmqctl dentro do container)

# Lista todas as filas com nome e tipo (classic/quorum)
docker exec -it lab-rabbitmq rabbitmqctl list_queues name type

# Lista os vhosts
docker exec -it lab-rabbitmq rabbitmqctl list_vhosts

# Deleta uma fila específica (necessário antes de recriar como quorum)
docker exec -it lab-rabbitmq rabbitmqctl delete_queue lab.pedidos.dlq
docker exec -it lab-rabbitmq rabbitmqctl delete_queue lab.pedidos.criado
docker exec -it lab-rabbitmq rabbitmqctl delete_queue lab.pedidos.consulta
docker exec -it lab-rabbitmq rabbitmqctl delete_queue lab.pedidos.atualizado
docker exec -it lab-rabbitmq rabbitmqctl delete_queue lab.pedidos.removido

# Management UI: http://localhost:15672 (user lab / pass lab)