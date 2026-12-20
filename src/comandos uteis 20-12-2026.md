# Comandos úteis — Sessão Fase 1 + Fase 2 (kind + KEDA + db-migrate + agente)

> Formato: `# o que faz` e, na linha abaixo, o comando.

# ===== kind (cluster) =====

# Cria o cluster kind single-node com o config do projeto
kind create cluster --name lab --config deploy/kind-config.yaml

# Lista os clusters kind existentes
kind get clusters

# Apaga o cluster kind (inclui PVC)
kind delete cluster --name lab

# Carrega a imagem da API no nó do kind
kind load docker-image lab-api:dev --name lab

# Carrega a imagem do worker no nó do kind
kind load docker-image lab-worker-crud:dev --name lab

# ===== Kubernetes — namespace e manifests =====

# Cria o namespace lab
kubectl create namespace lab

# Aplica o RabbitMQ
kubectl apply -f deploy/01-rabbitmq.yaml

# Aplica o SQL Server
kubectl apply -f deploy/02-sqlserver.yaml

# Aplica a API
kubectl apply -f deploy/03-api.yaml

# Aplica os workers (criado, consulta, atualizado, removido)
kubectl apply -f deploy/04-workers.yaml

# Aplica o Job db-migrate
kubectl apply -f deploy/05-db-migrate.yaml

# Aplica o worker-tarefa
kubectl apply -f deploy/06-worker-tarefa.yaml

# Lista pods no namespace lab
kubectl get pods -n lab

# Lista serviços no namespace lab
kubectl get svc -n lab

# Descreve um pod (para diagnóstico)
kubectl describe pod -n lab -l app=sqlserver

# Logs de um deployment (últimas 30 linhas)
kubectl logs -n lab -l app=worker-tarefa --tail=30

# Logs da tentativa anterior (pod que reiniciou)
kubectl logs -n lab -l app=worker-tarefa --previous --tail=30

# Reinicia um deployment (para puxar imagem nova)
kubectl rollout restart deployment/api -n lab

# Espera um pod ficar Ready
kubectl wait --for=condition=Ready pod -l app=sqlserver -n lab --timeout=300s

# Executa um comando dentro do deployment do RabbitMQ
kubectl exec -n lab deploy/rabbitmq -- rabbitmqctl list_queues name messages

# Executa um comando dentro do deployment do SQL Server (sqlcmd)
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q "SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'agente'"

# ===== KEDA =====

# Adiciona o repo Helm do KEDA
helm repo add kedacore https://kedacore.github.io/charts

# Atualiza os repos Helm
helm repo update

# Instala/atualiza o KEDA no namespace keda
helm upgrade --install keda kedacore/keda --namespace keda --create-namespace

# Aplica o Secret + TriggerAuthentication do RabbitMQ
kubectl apply -f deploy/keda-rabbitmq-auth.yaml

# Aplica o ScaledObject do worker-criado
kubectl apply -f deploy/keda-worker-criado.yaml

# Aplica o ScaledObject do worker-consulta
kubectl apply -f deploy/keda-worker-consulta.yaml

# Aplica o ScaledObject do worker-atualizado
kubectl apply -f deploy/keda-worker-atualizado.yaml

# Aplica o ScaledObject do worker-tarefa
kubectl apply -f deploy/keda-worker-tarefa.yaml

# Lista ScaledObjects no namespace lab
kubectl get scaledobject -n lab

# Lista HPAs no namespace lab
kubectl get hpa -n lab

# ===== db-migrate =====

# Cria/atualiza o ConfigMap com os scripts SQL (idempotente)
kubectl create configmap db-migrations --from-file=db/migrations/ -n lab --dry-run=client -o yaml | kubectl apply -f -

# Deleta o Job db-migrate antigo
kubectl delete job db-migrate -n lab --ignore-not-found

# Verifica o status do Job db-migrate
kubectl get job db-migrate -n lab

# Logs do Job db-migrate
kubectl logs -n lab job/db-migrate

# Polling do Job (sai em Complete ou Failed — não trava como kubectl wait)
for i in $(seq 1 24); do complete=$(kubectl get job db-migrate -n lab -o jsonpath='{.status.conditions[?(@.type=="Complete")].status}' 2>/dev/null); failed=$(kubectl get job db-migrate -n lab -o jsonpath='{.status.conditions[?(@.type=="Failed")].status}' 2>/dev/null); if [ "$complete" = "True" ]; then echo "Job completou"; break; fi; if [ "$failed" = "True" ]; then echo "Job falhou"; kubectl logs -n lab job/db-migrate; break; fi; sleep 5; done

# ===== deploy.sh =====

# Deploy idempotente (cria se não existir, preserva PVC)
./deploy/deploy.sh

# Deploy de confiança: apaga cluster + PVC e recria do zero
./deploy/deploy.sh --recreate

# Verifica a sintaxe do deploy.sh
bash -n deploy/deploy.sh

# ===== Docker (build + load) =====

# Builda a imagem da API
docker build -f src/Lab.Api/Dockerfile -t lab-api:dev .

# Builda a imagem do worker
docker build -f src/Lab.Worker/Dockerfile -t lab-worker-crud:dev .

# Lista as imagens lab-*
docker images | grep -E 'lab-api|lab-worker-crud'

# ===== API — smoke test e endpoints =====

# Port-forward da API para localhost:8080
kubectl port-forward -n lab svc/api 8080:8080

# GET /pedidos?modo=fila (direct reply-to)
curl -i "http://localhost:8080/pedidos?modo=fila"

# POST /pedidos (cria pedido)
curl -i -X POST "http://localhost:8080/pedidos" -H 'Content-Type: application/json' -d '{"cliente":"smoke","valor":10.5}'

# POST /tarefas (cria tarefa no domínio agente)
curl -i -X POST "http://localhost:8080/tarefas" -H 'Content-Type: application/json' -d '{"clienteId":"11111111-1111-1111-1111-111111111111","tipo":"responder_pergunta","pergunta":"Qual é a capital da França?"}'

# ===== Banco — consultas úteis =====

# Lista as tabelas do schema agente
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q "SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'agente' ORDER BY TABLE_NAME"

# Lista as Tarefas gravadas
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q "SELECT TarefaId, Tipo, Status FROM agente.Tarefa ORDER BY CriadoEm DESC"

# Lista as Perguntas gravadas
kubectl exec -n lab deploy/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q "SELECT PerguntaId, TarefaId, Texto FROM agente.Pergunta ORDER BY CriadoEm DESC"

# ===== .NET — build e testes =====

# Build da solução em Release
dotnet build LabDistributed.sln --configuration Release

# Roda todos os testes
dotnet test src/Lab.Tests/Lab.Tests.csproj

# Roda só os testes do PedidoService
dotnet test src/Lab.Tests/Lab.Tests.csproj --filter "FullyQualifiedName~PedidoServiceTests"

# Roda só os testes do ConsultaPublisher
dotnet test src/Lab.Tests/Lab.Tests.csproj --filter "FullyQualifiedName~ConsultaPublisherTests"

# Roda só os testes do LeituraWorker
dotnet test src/Lab.Tests/Lab.Tests.csproj --filter "FullyQualifiedName~LeituraWorkerTests"

# Roda só os testes do POST /pedidos
dotnet test src/Lab.Tests/Lab.Tests.csproj --filter "FullyQualifiedName~PedidoMapPostTests"

# Roda só os testes de integração do LabDbContext
dotnet test src/Lab.Tests/Lab.Tests.csproj --filter "FullyQualifiedName~LabDbContextIntegrationTests"

# ===== Git =====

# Ver o estado do working tree
git status

# Ver o diff resumido
git diff --stat

# Adicionar arquivos ao stage
git add <arquivo>

# Commit
git commit -m "mensagem"

# Push para origin/main
git push

# Ver os últimos commits
git log --oneline -5