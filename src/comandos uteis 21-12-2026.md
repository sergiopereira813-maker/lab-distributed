# Comandos usados hoje — Lab Distribuído (Fase 3 + incidente db-migrate)

> Formato: **# o que o comando faz** → comando.
> Ordem: do diagnóstico à correção.

---

## 1. Diagnóstico do cluster

# Lista os pods do namespace lab (todos os componentes)
kubectl get pods -n lab

# Lista os pods de um componente específico (ex.: worker-agente)
kubectl get pods -n lab -l app=worker-agente

# Lista os ScaledObjects do KEDA (namespace lab)
kubectl get scaledobjects -n lab

# Mostra os logs de um Deployment (últimas 30 linhas)
kubectl logs -n lab deploy/worker-tarefa --tail=30

# Mostra os logs de um container específico de um pod (initContainer)
kubectl logs -n lab -l app=ollama -c pull-model --tail=30

# Descreve um pod (eventos, init containers, status)
kubectl describe pod -n lab -l app=ollama

# Lista eventos recentes de um pod (OOM, ImagePull, Deadline)
kubectl get events -n lab --field-selector involvedObject.name=<pod> --sort-by=.lastTimestamp

# Mostra as variáveis de ambiente de um Deployment
kubectl exec -n lab deploy/worker-tarefa -- printenv | grep -i ConnectionStrings

# Mostra o comando do container de um Job (para ver o sqlcmd)
kubectl get job db-migrate -n lab -o jsonpath='{.spec.template.spec.containers[0].command[2]}'

# Mostra o status do Job db-migrate
kubectl get job db-migrate -n lab

# Mostra os endpoints de um Service (verifica se o selector bate)
kubectl get endpoints api -n lab

# Mostra o status do RabbitMQ (dentro do pod)
kubectl exec -n lab deploy/rabbitmq -- rabbitmqctl status | head -20

# Lista filas do RabbitMQ (nome, mensagens, consumidores)
kubectl exec -n lab deploy/rabbitmq -- rabbitmqctl list_queues name messages consumers | grep agente

# Purga uma fila (ex.: DLQ)
kubectl exec -n lab deploy/rabbitmq -- rabbitmqctl purge_queue lab.agente.dlq

# Aguarda o RabbitMQ aceitar conexões
kubectl exec -n lab deploy/rabbitmq -- rabbitmqctl await_startup

---

## 2. Diagnóstico do banco (SQL Server no cluster)

# Consulta no database LabDistributed (o -d é obrigatório!)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON; SELECT CAST(ClienteId AS VARCHAR(36)) AS ClienteId, Nome FROM agente.Cliente;"

# Consulta no database master (para confirmar se o schema foi parar lá)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d master \
  -Q "SET NOCOUNT ON; SELECT DB_NAME() AS CurrentDb;"

# Lista as tabelas do schema agente no LabDistributed
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON; SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('agente') ORDER BY name;"

# Lista os objetos do schema agente no master (para ver o que sobrou)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d master \
  -Q "SET NOCOUNT ON; SELECT name, type_desc FROM sys.objects WHERE schema_id = SCHEMA_ID('agente');"

# Conta linhas das tabelas do domínio agente no LabDistributed
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON;
      SELECT 'Cliente' AS T, COUNT(*) AS N FROM agente.Cliente
      UNION ALL SELECT 'Tarefa', COUNT(*) FROM agente.Tarefa
      UNION ALL SELECT 'Pergunta', COUNT(*) FROM agente.Pergunta
      UNION ALL SELECT 'Resposta', COUNT(*) FROM agente.Resposta
      UNION ALL SELECT 'ExecucaoIA', COUNT(*) FROM agente.ExecucaoIA
      UNION ALL SELECT 'Artefato', COUNT(*) FROM agente.Artefato;"

# Consulta ExecucaoIA (modelo, prompt, latência, confiança)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON; SELECT CAST(TarefaId AS VARCHAR(36)) AS TarefaId, Modelo, CAST(Prompt AS VARCHAR(80)) AS Prompt, LatenciaMs, Confianca FROM agente.ExecucaoIA;"

# Consulta Resposta (texto)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON; SELECT CAST(PerguntaId AS VARCHAR(36)) AS PerguntaId, CAST(Texto AS VARCHAR(100)) AS Texto FROM agente.Resposta;"

# Consulta Tarefa (status)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -Q "SET NOCOUNT ON; SELECT CAST(TarefaId AS VARCHAR(36)) AS TarefaId, Status FROM agente.Tarefa;"

# Limpa o schema agente do master (lixo do seed errado)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d master \
  -Q "DROP TABLE agente.Pedidos, agente.Resposta, agente.ExecucaoIA, agente.Artefato, agente.Pergunta, agente.Tarefa, agente.Cliente; DROP SCHEMA agente;"

---

## 3. Port-forward e teste da API

# Port-forward do Service da API para localhost:8080
kubectl port-forward -n lab svc/api 8080:8080

# Port-forward do RabbitMQ UI para localhost:30672
kubectl port-forward -n lab svc/rabbitmq 30672:15672

# Port-forward do SQL Server para localhost:1433 (para SSMS)
kubectl port-forward -n lab svc/sqlserver 1433:1433

# Mata port-forwards antigos
pkill -f "port-forward.*api" || true

# Testa GET /pedidos (caminho direto, sem fila)
curl -v --max-time 5 "http://localhost:8080/pedidos"

# Testa GET /pedidos?modo=fila (via broker)
curl -v --max-time 10 "http://localhost:8080/pedidos?modo=fila"

# Testa POST /pedidos
curl -i -sS -X POST "http://localhost:8080/pedidos" \
  -H 'Content-Type: application/json' \
  -d '{"cliente":"smoke-manual","valor":10.5}'

# Testa POST /tarefas com o ClienteId do seed
curl -i -sS -X POST http://localhost:8080/tarefas \
  -H 'Content-Type: application/json' \
  -d '{"clienteId":"11111111-1111-1111-1111-111111111111","tipo":"responder_pergunta","pergunta":"O que é Kubernetes?"}'

---

## 4. Build, testes e CI

# Build de todos os projetos
dotnet build

# Roda todos os testes
dotnet test

# Roda só os testes do MockLlamaClient
dotnet test --filter "FullyQualifiedName~MockLlamaClientTests"

# Roda só os testes do AgenteWorker
dotnet test --filter "FullyQualifiedName~AgenteWorkerTests"

# Roda só os testes de integração do LabDbContext
dotnet test --filter "FullyQualifiedName~LabDbContextIntegrationTests"

# Build da imagem do Worker (o deploy.sh NÃO builda — B1)
docker build -f src/Lab.Worker/Dockerfile -t lab-worker-crud:dev .

# Carrega a imagem no kind
kind load docker-image lab-worker-crud:dev --name lab

# Reinicia os Deployments que usam a imagem do Worker
kubectl rollout restart deployment/worker-tarefa -n lab
kubectl rollout restart deployment/worker-agente -n lab

# Aguarda o rollout terminar
kubectl rollout status deployment/worker-tarefa -n lab
kubectl rollout status deployment/worker-agente -n lab

# Verifica o timestamp da imagem local (para saber se o build pegou)
docker images lab-worker-crud:dev --format "{{.CreatedAt}}"

---

## 5. Deploy e smoke

# Deploy idempotente (preserva PVC)
./deploy/deploy.sh

# Deploy de confiança (apaga cluster + PVC e recria do zero)
./deploy/deploy.sh --recreate

# Verifica o ConfigMap do V001 (trecho do seed)
kubectl get configmap db-migrations -n lab -o jsonpath='{.data.V001__agente_schema\.sql}' | head -60

---

## 6. Git e push

# Status do working tree
git status

# Estatísticas do diff
git diff --stat

# Histórico dos últimos 3 commits
git log --oneline -3

# Diff de um arquivo específico
git diff origin/main -- deploy/deploy.sh

# Adiciona arquivos e commita (exemplo)
git add db/migrations/V001__agente_schema.sql deploy/05-db-migrate.yaml
git commit -m "fix(db-migrate): aplica V001 no LabDistributed (-d) + cria database; inclui Pedidos no schema agente"

# Envia para o origin
git push origin main

---

## 7. Ollama (Fase 3 — 23e)

# Aplica o manifesto do Ollama (PVC + Deployment + Service)
kubectl apply -f deploy/08-ollama.yaml

# Aguarda o pod do Ollama ficar Ready (initContainer baixa o modelo)
kubectl wait --for=condition=Ready pod -l app=ollama -n lab --timeout=600s

# Logs do initContainer que baixa o modelo
kubectl logs -n lab -l app=ollama -c pull-model --tail=30

# Logs do container principal do Ollama
kubectl logs -n lab deploy/ollama --tail=50