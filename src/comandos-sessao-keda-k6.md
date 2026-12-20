# Comandos usados na sessão — KEDA + k6 + Git

> Formato: `# para que serve` e, na linha abaixo, o comando.

## Minikube / cluster

# Verificar o estado do cluster (Control Plane, kubelet, apiserver, kubeconfig)
minikube status

# Iniciar o cluster (preserva o PVC do SQL Server; NUNCA usar minikube delete)
minikube start

# Apontar o kubectl para o contexto do Minikube
kubectl config use-context minikube

# Ver os pods do namespace lab
kubectl get pods -n lab

# Ver o estado dos pods do KEDA
kubectl get pods -n keda

# Aguardar os pods do KEDA ficarem Ready
kubectl wait --for=condition=Ready pods --all -n keda --timeout=120s

## Docker Desktop / daemon

# Confirmar que o Docker Desktop está a responder (Server)
docker info

# Ver o contexto ativo do Docker
docker context ls

# Ver o socket exposto pelo Docker Desktop
ls -l /var/run/docker.sock

# Ver processos dockerd
ps aux | grep dockerd

## Port-forward

# Port-forward da API (8082 local → 8080 do Service)
kubectl port-forward -n lab svc/api 8082:8080

# Port-forward do SQL Server (1433 local → 1433 do Service)
kubectl port-forward -n lab svc/sqlserver 1433:1433

# Matar port-forwards antigos na 8082
pkill -f "port-forward.*8082" || true

# Ver o log do port-forward
cat /tmp/pf.log

## API — testes com curl

# POST /pedidos (payload mínimo; o servidor gera PedidoId e CriadoEm)
curl -s -o /dev/null -w "POST: %{http_code}\n" -X POST http://localhost:8082/pedidos -H "Content-Type: application/json" -d '{"cliente":"Teste Fix","valor":99.90}'

# GET /pedidos?modo=fila (consulta via broker, direct reply-to)
curl -s -m 15 -w "\nHTTP: %{http_code}\n" "http://localhost:8082/pedidos?modo=fila"

# Ver o corpo da resposta do ?modo=fila
curl -s -m 15 "http://localhost:8082/pedidos?modo=fila" | head -c 500

# Medir o tempo do ?modo=fila
time curl -s -m 15 -o /dev/null -w "HTTP: %{http_code}\n" "http://localhost:8082/pedidos?modo=fila"

## Logs da API e dos workers

# Logs da API
kubectl logs -n lab deployment/api --tail=30

# Logs do worker-consulta
kubectl logs -n lab deployment/worker-consulta --tail=30

# Filtrar logs da API por CorrelationId / pendência
kubectl logs -n lab deployment/api --tail=30 | grep -i "pendência\|CorrelationId\|AlreadyClosed\|reply"

## RabbitMQ — inspeção via rabbitmqctl

# Listar filas com mensagens e consumers
kubectl exec -n lab deployment/rabbitmq -- rabbitmqctl list_queues name messages consumers

# Filtrar só a fila lab.pedidos.criado
kubectl exec -n lab deployment/rabbitmq -- rabbitmqctl list_queues name messages consumers | grep criado

## SQL Server — verificação

# Testar conexão local ao SQL Server dentro do pod
kubectl exec -n lab deployment/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -Q "SELECT 1"

# Consultar os pedidos gravados
kubectl exec -n lab deployment/sqlserver -- /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed -Q "SELECT TOP 10 PedidoId, Cliente, Valor, CriadoEm FROM Pedidos ORDER BY CriadoEm DESC"

# Limpar os pedidos de teste do k6 (opcional)
# DELETE FROM Pedidos WHERE Cliente LIKE 'k6-camada4-%';

# Truncar a tabela Pedidos (limpeza total; schema e PVC intactos)
# TRUNCATE TABLE Pedidos;

# Ver o tipo do Service do SQL Server
kubectl get svc sqlserver -n lab

## KEDA — instalação (Helm)

# Verificar a versão do Helm
helm version

# Adicionar o repositório do KEDA
helm repo add kedacore https://kedacore.github.io/charts

# Atualizar o cache de repositórios
helm repo update

# Instalar o KEDA no namespace keda
helm install keda kedacore/keda --namespace keda --create-namespace

## KEDA — recursos do lab

# Aplicar Secret + TriggerAuthentication do RabbitMQ
kubectl apply -f deploy/keda-rabbitmq-auth.yaml

# Aplicar o ScaledObject do worker-criado
kubectl apply -f deploy/keda-worker-criado.yaml

# Aplicar os ScaledObjects do worker-consulta e worker-atualizado
kubectl apply -f deploy/keda-worker-consulta.yaml
kubectl apply -f deploy/keda-worker-atualizado.yaml

# Ver os ScaledObjects
kubectl get scaledobject -n lab

# Ver os HPAs criados pelo KEDA
kubectl get hpa -n lab

# Ver o detalhe/eventos de um ScaledObject
kubectl describe scaledobject worker-criado-scaler -n lab

# Ver o detalhe/eventos do HPA
kubectl describe hpa keda-hpa-worker-criado-scaler -n lab

# Ver o HPA em YAML (currentMetrics, desiredReplicas)
kubectl get hpa keda-hpa-worker-criado-scaler -n lab -o yaml

# Ver os logs do KEDA operator
kubectl logs -n keda deployment/keda-operator --tail=200 | grep -i "worker-criado\|scaled"

# Pausar o ScaledObject (annotation correta; spec.paused NÃO existe)
kubectl annotate scaledobject worker-criado-scaler -n lab autoscaling.keda.sh/paused="true" --overwrite

# Despausar o ScaledObject (remover a annotation)
kubectl annotate scaledobject worker-criado-scaler -n lab autoscaling.keda.sh/paused-

# Escalar o worker-criado manualmente para 0 (com o ScaledObject pausado)
kubectl scale deployment worker-criado -n lab --replicas=0

# Escalar o worker-criado manualmente para 1
kubectl scale deployment worker-criado -n lab --replicas=1

# Ver as réplicas do worker-criado
kubectl get deployment worker-criado -n lab

# Ver os resources (limits/requests) do worker-criado
kubectl get deployment worker-criado -n lab -o jsonpath='{.spec.template.spec.containers[0].resources}'

# Ver o host do Secret do KEDA (decodificado)
kubectl get secret keda-rabbitmq-secret -n lab -o jsonpath='{.data.host}' | base64 -d

## k6 — instalação

# Limpar chave/repo antigos do k6
sudo rm -f /usr/share/keyrings/k6-archive-keyring.gpg
sudo rm -f /etc/apt/sources.list.d/k6.list

# Baixar a chave do k6 e converter para formato binário (dearmor)
curl -fsSL https://dl.k6.io/key.gpg | sudo gpg --dearmor -o /usr/share/keyrings/k6-archive-keyring.gpg

# Adicionar o repositório do k6
echo "deb [signed-by=/usr/share/keyrings/k6-archive-keyring.gpg] https://dl.k6.io/deb stable main" | sudo tee /etc/apt/sources.list.d/k6.list

# Atualizar e instalar o k6
sudo apt-get update
sudo apt-get install k6

# Confirmar a versão do k6
k6 version

## k6 — execução dos testes

# Camada 1 — API + banco (GET direto)
k6 run tests/k6/camada1-api.js

# Camada 2 — API + broker (POST, sem worker)
k6 run tests/k6/camada2-api-broker.js

# Camada 3 — API + broker + worker (regime estável)
k6 run tests/k6/camada3-api-broker-worker.js

# Camada 4 — KEDA (50 VUs, sleep 0.2)
k6 run tests/k6/camada4-keda.js

# Camada 4 stress — KEDA (100 VUs, sleep 0.05)
k6 run tests/k6/camada4-keda-stress.js

# Acompanhar o scaling durante o teste (noutro terminal)
watch -n 5 'kubectl get deployment worker-criado -n lab; kubectl exec -n lab deployment/rabbitmq -- rabbitmqctl list_queues name messages consumers | grep criado'

## Git — commits e push

# Ver o estado resumido
git status --short

# Ver a branch atual e o tracking
git branch -vv

# Ver o diff em stat
git diff --stat

# Ver o histórico recente
git log --oneline -10

# Adicionar arquivos de um tema (ex.: API)
git add src/Lab.Api/Program.cs src/Lab.Api/Services/PedidoService.cs src/Lab.Api/Services/ConsultaPublisher.cs src/Lab.Api/Services/PedidoReadService.cs src/Lab.Contracts/PedidoCriado.cs src/Lab.Contracts/PedidoAtualizado.cs src/Lab.Contracts/PedidoConsulta.cs src/Lab.Contracts/PedidoConsultaResposta.cs src/Lab.Contracts/PedidoRemovido.cs

# Commit de um tema
git commit -m "feat(api): canal único no ConsultaPublisher e CriarPedidoRequest no POST"

# Registar deleções de arquivos tracked que já não existem no disco
git add -u src/Lab.Tests/

# Remover do índice um arquivo que já não existe no disco (com --cached)
git rm --cached src/Lab.Tests/OutboxPublisherTests.cs

# Remover um arquivo tracked e do disco
git rm src/Lab.Tests/PedidoServiceTests.cs

# Push para o remoto
git push origin main

# Ver os runs do CI (gh CLI)
gh run list --limit 5

# Ver os logs do job que falhou
gh run view <run-id> --log-failed