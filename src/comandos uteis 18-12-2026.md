# Comandos executados — Lab Distribuído

## Docker / Compose

# Ver contentores em execução
docker ps

# Ver todos os contentores (incluindo parados)
docker ps -a

# Derrubar o compose (remove contentores, preserva volume external)
docker compose down

# Remover contentor órfão do Minikube
docker rm -f minikube

# Ver imagens e data de criação
docker images --format "{{.Repository}}:{{.Tag}} {{.CreatedSince}}"

# Reconstruir imagem da API
docker build -t lab-api:dev -f src/Lab.Api/Dockerfile .

# Reconstruir imagem dos workers (nome CRUD)
docker build -t lab-worker-crud:dev -f src/Lab.Worker/Dockerfile .

# Confirmar limites aplicados ao contentor Minikube
docker inspect minikube --format "Memory={{.HostConfig.Memory}} NanoCpus={{.HostConfig.NanoCpus}}"

# Aplicar limite de CPU ao contentor Minikube em execução
docker update --cpus 4 minikube

# Ver volume do SQL Server
docker volume ls | grep lab_sqlserver_data

# Inspecionar volume do SQL Server
docker volume inspect lab_sqlserver_data

## Minikube

# Subir o cluster com limites
minikube start --driver=docker --memory=6g --cpus=4

# Subir com systemd forçado (tentativa de correção)
minikube start --force-systemd=true

# Ver estado do cluster
minikube status

# Apagar o cluster (USO AUTORIZADO APENAS EXPLICITAMENTE)
minikube delete

# Carregar imagem para dentro do cluster
minikube image load lab-api:dev

# Carregar imagem dos workers
minikube image load lab-worker-crud:dev

# Ver URL de um Service NodePort
minikube service rabbitmq -n lab --url

# Parar o cluster (preserva PVC e dados)
minikube stop

# Ver logs de problemas
minikube logs --problems

# Entrar no nó do cluster
minikube ssh

## Kubernetes — Namespace

# Criar namespace
kubectl apply -f 00-namespace.yaml

# Listar namespaces
kubectl get namespaces

## Kubernetes — RabbitMQ

# Aplicar manifest do RabbitMQ
kubectl apply -f 01-rabbitmq.yaml

# Ver Pods do namespace lab
kubectl get pods -n lab

# Ver Service do RabbitMQ
kubectl get svc rabbitmq -n lab -o wide

## Kubernetes — SQL Server

# Aplicar manifest do SQL Server (PVC + Deployment + Service)
kubectl apply -f 02-sqlserver.yaml

# Ver PVCs
kubectl get pvc -n lab

# Ver logs do SQL Server
kubectl logs -n lab deployment/sqlserver --tail 20

# Ver StorageClasses
kubectl get storageclass

## Kubernetes — API

# Aplicar manifest da API
kubectl apply -f 03-api.yaml

# Ver logs da API
kubectl logs -n lab deployment/api --tail 30

# Ver porta onde a API escuta
kubectl logs -n lab deployment/api --tail 50 | grep -i "listening\|now"

# Ver Service da API
kubectl get svc api -n lab -o wide

# Ver endpoints do Service
kubectl get endpoints api -n lab

# Reiniciar Deployment após nova imagem
kubectl rollout restart deployment/api -n lab

# Port-forward da API para o host
kubectl port-forward -n lab svc/api 8082:8080

# Testar POST /pedidos via port-forward
curl -s -X POST http://localhost:8082/pedidos -H "Content-Type: application/json" -d '{"cliente":"teste","valor":10}' -w "\nHTTP:%{http_code}\n"

# Testar GET /pedidos?modo=fila
curl -s "http://localhost:8082/pedidos?modo=fila" | jq 'length'

## Kubernetes — Workers

# Aplicar manifest dos 4 workers
kubectl apply -f 04-workers.yaml

# Ver estado dos Pods dos workers
kubectl get pods -n lab

# Ver logs do worker-criado
kubectl logs -n lab deployment/worker-criado --tail 20

# Ver logs do worker-consulta
kubectl logs -n lab deployment/worker-consulta --tail 50

# Ver WORKER_ROLE de um worker
kubectl exec -n lab deployment/worker-consulta -- printenv WORKER_ROLE

## RabbitMQ — verificação via API HTTP

# Ver estado da fila lab.pedidos.criado
curl -s -u lab:lab http://localhost:15672/api/queues/%2F/lab.pedidos.criado | jq '{messages, consumers}'

# Ver estado da fila lab.pedidos.dlq
curl -s -u lab:lab http://localhost:15672/api/queues/%2F/lab.pedidos.dlq | jq '{messages}'