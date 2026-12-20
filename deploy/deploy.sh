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

echo "==> [1/7] Cluster kind"
if $RECREATE; then
  echo "    --recreate: apagando cluster existente (PVC incluído)"
  kind delete cluster --name "$CLUSTER_NAME" || true
fi

if ! kind get clusters | grep -qx "$CLUSTER_NAME"; then
  kind create cluster --name "$CLUSTER_NAME" --config "$KIND_CONFIG"
else
  echo "    cluster '$CLUSTER_NAME' já existe — mantendo"
fi

echo "==> [2/7] Namespace '$NAMESPACE'"
kubectl get namespace "$NAMESPACE" >/dev/null 2>&1 || kubectl create namespace "$NAMESPACE"

echo "==> [3/7] Carregar imagens no kind"
kind load docker-image lab-api:dev --name "$CLUSTER_NAME"
kind load docker-image lab-worker-crud:dev --name "$CLUSTER_NAME"

echo "==> [4/7] Aplicar manifests base"
kubectl apply -f deploy/01-rabbitmq.yaml
kubectl apply -f deploy/02-sqlserver.yaml
kubectl apply -f deploy/03-api.yaml
kubectl apply -f deploy/04-workers.yaml

echo "==> [5/7] KEDA (Helm) + ScaledObjects"
helm repo add kedacore https://kedacore.github.io/charts >/dev/null 2>&1 || true
helm repo update >/dev/null
helm upgrade --install keda kedacore/keda --namespace keda --create-namespace
kubectl apply -f deploy/keda-rabbitmq-auth.yaml
kubectl apply -f deploy/keda-worker-criado.yaml
kubectl apply -f deploy/keda-worker-consulta.yaml
kubectl apply -f deploy/keda-worker-atualizado.yaml

echo "==> [6/7] Aguardar pods Ready"
kubectl wait --for=condition=Ready pod -l app=rabbitmq -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=sqlserver -n "$NAMESPACE" --timeout=300s
kubectl wait --for=condition=Ready pod -l app=api -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-criado -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-consulta -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-atualizado -n "$NAMESPACE" --timeout=180s
kubectl wait --for=condition=Ready pod -l app=worker-removido -n "$NAMESPACE" --timeout=180s
# Esperar o RabbitMQ aceitar conexões (além do Pod Ready)
kubectl exec -n "$NAMESPACE" deploy/rabbitmq -- rabbitmqctl await_startup

echo "==> [7/7] Smoke test"
kubectl port-forward -n "$NAMESPACE" svc/api 8080:8080 >/dev/null 2>&1 &
PF_PID=$!
trap 'kill $PF_PID 2>/dev/null || true' EXIT
sleep 8

ok=false
for i in $(seq 1 10); do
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

echo "==> Deploy concluído."

echo "==> Deploy concluído."