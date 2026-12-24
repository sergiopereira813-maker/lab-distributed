#!/usr/bin/env bash
set -euo pipefail

# deploy.sh — sobe o Lab Distribuído em kind (idempotente por padrão)
# Uso:
#   ./deploy/deploy.sh            # idempotente: cria se não existir, preserva PVC
#   ./deploy/deploy.sh --recreate # teste de confiança: apaga cluster + PVC e recria do zero

CLUSTER_NAME="lab"
NAMESPACE="lab"
KIND_CONFIG="deploy/kind-config.yaml"

RECREATE=false
for arg in "$@"; do
  case "$arg" in
    --recreate) RECREATE=true ;;
    *) echo "Argumento desconhecido: $arg"; echo "Uso: $0 [--recreate]"; exit 1 ;;
  esac
done

echo "==> [1/12] Cluster kind"
if $RECREATE; then
  echo "    --recreate: apagando cluster existente (PVC incluído)"
  kind delete cluster --name "$CLUSTER_NAME" || true
fi

if ! kind get clusters | grep -qx "$CLUSTER_NAME"; then
  kind create cluster --name "$CLUSTER_NAME" --config "$KIND_CONFIG"
else
  echo "    cluster '$CLUSTER_NAME' já existe — mantendo"
fi

echo "==> [2/12] Namespace '$NAMESPACE'"
kubectl get namespace "$NAMESPACE" >/dev/null 2>&1 || kubectl create namespace "$NAMESPACE"

echo "==> [3/12] Carregar imagens no kind"
kind load docker-image lab-api:dev --name "$CLUSTER_NAME"
kind load docker-image lab-worker-crud:dev --name "$CLUSTER_NAME"

echo "==> [4/12] Aplicar RabbitMQ e SQL Server"
kubectl apply -f deploy/01-rabbitmq.yaml
kubectl apply -f deploy/02-sqlserver.yaml
kubectl apply -f deploy/08-ollama.yaml
kubectl wait --for=condition=Ready pod -l app=sqlserver -n "$NAMESPACE" --timeout=300s

echo "==> [5/12] ConfigMap db-migrations"
kubectl create configmap db-migrations \
  --from-file=db/migrations/ \
  -n "$NAMESPACE" \
  --dry-run=client -o yaml | kubectl apply -f -

echo "==> [6/12] Job db-migrate"
kubectl delete job db-migrate -n "$NAMESPACE" --ignore-not-found
kubectl apply -f deploy/05-db-migrate.yaml

for i in $(seq 1 24); do
  complete=$(kubectl get job db-migrate -n "$NAMESPACE" -o jsonpath='{.status.conditions[?(@.type=="Complete")].status}' 2>/dev/null)
  failed=$(kubectl get job db-migrate -n "$NAMESPACE" -o jsonpath='{.status.conditions[?(@.type=="Failed")].status}' 2>/dev/null)
  if [ "$complete" = "True" ]; then
    echo "    Job db-migrate completou"
    break
  fi
  if [ "$failed" = "True" ]; then
    echo "ERRO: Job db-migrate falhou"
    kubectl logs -n "$NAMESPACE" job/db-migrate
    exit 1
  fi
  sleep 5
done

echo "==> [7/12] Aplicar API e workers"
kubectl apply -f deploy/03-api.yaml
kubectl apply -f deploy/04-workers.yaml
kubectl apply -f deploy/06-worker-tarefa.yaml
kubectl apply -f deploy/07-worker-agente.yaml

echo "==> [8/12] KEDA (Helm) + ScaledObjects"
helm repo add kedacore https://kedacore.github.io/charts >/dev/null 2>&1 || true
helm repo update >/dev/null
helm upgrade --install keda kedacore/keda --namespace keda --create-namespace
kubectl apply -f deploy/keda-rabbitmq-auth.yaml
kubectl apply -f deploy/keda-worker-criado.yaml
kubectl apply -f deploy/keda-worker-consulta.yaml
kubectl apply -f deploy/keda-worker-atualizado.yaml
kubectl apply -f deploy/keda-worker-tarefa.yaml
kubectl apply -f deploy/keda-worker-agente.yaml

echo "==> [9/12] Aguardar pods Ready"
kubectl wait --for=condition=Ready pod -l app=rabbitmq -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=api -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-criado -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-consulta -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-atualizado -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-removido -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-tarefa -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-agente -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=ollama -n "$NAMESPACE" --timeout=600s
# Esperar o RabbitMQ aceitar conexões (além do Pod Ready)
kubectl exec -n "$NAMESPACE" deploy/rabbitmq -- rabbitmqctl await_startup

echo "==> [10/12] Smoke test"
kubectl port-forward -n "$NAMESPACE" svc/api 8080:8080 >/dev/null 2>&1 &
PF_PID=$!
trap 'kill $PF_PID 2>/dev/null || true' EXIT
sleep 8

ok=false
for i in $(seq 1 24); do
  code=$(curl -s -o /dev/null -w "%{http_code}" "http://localhost:8080/pedidos?modo=fila" || true)
  if [ "$code" = "200" ]; then
    echo "GET /pedidos?modo=fila -> 200 (tentativa $i)"
    ok=true
    break
  fi
  echo "GET tentativa $i -> $code, aguardando..."
  sleep 5
done
if ! $ok; then
  echo "ERRO: GET ?modo=fila não retornou 200 após 10 tentativas"
  exit 1
fi

curl -fsS -o /dev/null -w "POST /pedidos -> %{http_code}\n" \
  -X POST "http://localhost:8080/pedidos" \
  -H 'Content-Type: application/json' \
  -d '{"cliente":"smoke-deploy","valor":10.5}'

# --- Smoke do fluxo agente (POST /tarefas -> Tarefa ok) ---
curl -fsS -o /dev/null -w "POST /tarefas -> %{http_code}\n" \
  -X POST "http://localhost:8080/tarefas" \
  -H 'Content-Type: application/json' \
  -d '{"clienteId":"11111111-1111-1111-1111-111111111111","tipo":"responder_pergunta","pergunta":"smoke-deploy-agente"}'

# Espera o fluxo: TarefaWorker -> lab.agente.execucao -> AgenteWorker -> banco
TAREFA_OK=false
for i in $(seq 1 12); do
  status=$(kubectl exec -n "$NAMESPACE" deploy/sqlserver -- \
    /opt/mssql-tools18/bin/sqlcmd \
    -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
    -h -1 -Q "SET NOCOUNT ON; SELECT TOP 1 Status FROM agente.Tarefa WHERE Status = 'ok' AND TarefaId <> '22222222-2222-2222-2222-222222222222' ORDER BY CriadoEm DESC;" 2>/dev/null | tr -d '[:space:]')
  if [ "$status" = "ok" ]; then
    echo "Fluxo agente -> Tarefa ok (tentativa $i)"
    TAREFA_OK=true
    break
  fi
  echo "Fluxo agente tentativa $i -> status '$status', aguardando..."
  sleep 5
done
if ! $TAREFA_OK; then
  echo "ERRO: fluxo agente não gravou Tarefa com Status=ok após 12 tentativas"
  exit 1
fi

echo "==> [11/12] Verificação final (Ollama real)"
modelo=$(kubectl exec -n "$NAMESPACE" deploy/sqlserver -- \
  /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -W -d LabDistributed \
  -h -1 -Q "SET NOCOUNT ON; SELECT TOP 1 Modelo FROM agente.ExecucaoIA ORDER BY CriadoEm DESC;" 2>/dev/null | tr -d '[:space:]')
if [ "$modelo" != "llama3.1:8b" ]; then
  echo "ERRO: ExecucaoIA.Modelo='$modelo' (esperado 'llama3.1:8b') — o Ollama real não respondeu?"
  exit 1
fi
echo "ExecucaoIA.Modelo = $modelo (Ollama real)"

echo "==> [12/12] Deploy concluído."