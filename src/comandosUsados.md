#1. Git — criar branch, commitar, subir, trocar
# Ver branch atual
git branch --show-current
# Explica: mostra o nome da branch atual (ex.: feature/etapa4-ci-cd)

# Criar e mudar para branch nova
git checkout -b feature/etapa4-ci-cd
# Explica: -b cria a branch e já muda para ela

# Ver o que mudou no working tree / staged
git status
# Explica: mostra modified/staged/untracked. bin/obj não devem aparecer

# Ver o que mudou em um arquivo específico
git diff src/Lab.Api/Program.cs
# Explica: mostra o diff do arquivo

# Adicionar tudo
git add .
# Explica: coloca todas as mudanças no staging

# Adicionar arquivo específico
git add .github/workflows/ci.yml
# Explica: só o arquivo indicado

# Commit
git commit -m "mensagem"
# Explica: o -m é a mensagem; o commit vai para a branch ATUAL (não para master)

# Push da branch (primeira vez)
git push -u origin feature/etapa4-ci-cd
# Explica: -u configura upstream; depois git push/pull sem argumento já sabem

# Trocar para a main e atualizar
git checkout main
git pull origin main
# Explica: checkout main muda para main; pull traz o que está no remoto

# Ver log
git log --oneline -5
# Explica: lista os últimos 5 commits em uma linha cada

# Ver a branch padrão do remoto
git remote show origin
# Explica: mostra HEAD branch (main ou master) e branches rastreadas

# Ver branches locais e remotas
git branch -a
# Explica: -a lista as remotas também

#2. Git — remover bin/obj do rastreamento (o que fizemos)

# Ver o que está rastreado em bin/obj
git ls-files | grep -E '/(bin|obj)/'
# Explica: lista os arquivos rastreados que estão em bin/ ou obj/

# Remover do índice (não apaga do disco)
git ls-files | grep -E '/(bin|obj)/' | xargs git rm --cached
# Explica: --cached remove do rastreamento; os arquivos continuam no disco
# Se o grep não retornar nada, o xargs chama git rm sem argumentos e dá erro "No pathspec"

# Contar quantos
git ls-files | grep -E '/(bin|obj)/' | wc -l
# Explica: wc -l conta as linhas; 0 = nada rastreado (bom)

# Limpar bin/obj do disco (não rastreados, regenerados no build)
find src -type d \( -name bin -o -name obj \) -exec rm -rf {} +
# Explica: remove os diretórios bin e obj do disco

# Remove apenas arquivos ignorados (bin/obj) do disco, mantém untracked
git clean -fdX src/
# Explica: -X (maiúsculo) remove só o que está no .gitignore

# Verificar se o .gitignore cobre
git check-ignore -v src/Lab.Api/obj/Debug/net8.0/Lab.Api.AssemblyInfo.cs
# Explica: mostra a regra do .gitignore que cobre o arquivo

#3. .NET — build e testes

# Restaurar dependências
dotnet restore LabDistributed.sln
# Explica: baixa os pacotes NuGet (o CI faz isso)

# Build Release
dotnet build LabDistributed.sln --configuration Release
# Explica: compila todos os projetos; se houver erro, o CI falha

# Rodar os testes
dotnet test src/Lab.Tests/Lab.Tests.csproj
# Explica: executa os 4 testes (ou mais) do Lab.Tests

# Rodar testes com saída detalhada (o CI usa)
dotnet test src/Lab.Tests/Lab.Tests.csproj --logger "console;verbosity=detailed"
# Explica: mostra cada teste e o resultado

# Buscar endpoints no Program.cs
grep -nE "MapGet|MapPut|MapDelete" src/Lab.Api/Program.cs
# Explica: -n mostra a linha, -E é regex estendida

# Buscar o using duplicado
head -12 src/Lab.Api/Services/PedidoService.cs
# Explica: mostra o topo do arquivo

#4. Docker Compose — build, recreate, logs, filas
# Listar os nomes dos serviços do compose
docker compose -f deploy/docker-compose.yml config --services
# Explica: mostra sqlserver, rabbitmq, worker, api (os nomes que você usa no build/up)

# Rebuild da imagem de um serviço
docker compose -f deploy/docker-compose.yml build api
# Explica: reconstrói a imagem com o código atual (api, worker, etc.)

# Recreate do container (derruba e sobe com a imagem nova)
docker compose -f deploy/docker-compose.yml up -d --force-recreate api
# Explica: -d em background; --force-recreate derruba o antigo e sobe novo
# ATENÇÃO: restart NÃO basta — reinicia o mesmo container com a imagem antiga

# Rebuild + recreate do worker (repetido várias vezes)
docker compose -f deploy/docker-compose.yml build worker
docker compose -f deploy/docker-compose.yml up -d --force-recreate worker
# Explica: toda vez que muda código do worker, é esse par

# Ver logs do worker
docker compose -f deploy/docker-compose.yml logs worker --tail 50
# Explica: --tail 50 mostra as últimas 50 linhas

# Filtrar logs
docker compose -f deploy/docker-compose.yml logs worker --tail 80 | grep -E "PedidoAtualizadoWorker|PedidoRemovidoWorker|Publicado outbox"
# Explica: grep filtra linhas que casam com o padrão

# Ver status dos containers
docker compose -f deploy/docker-compose.yml ps
# Explica: mostra containers rodando, portas, saúde

# Inspecionar imagem/created de um container
docker inspect $(docker compose -f deploy/docker-compose.yml ps -q api) --format '{{.Image}} {{.Created}}'
# Explica: ps -q pega o ID do container; inspect mostra a imagem e quando foi criado

# Listar filas e argumentos (via rabbitmqctl)
docker compose -f deploy/docker-compose.yml exec rabbitmq rabbitmqctl list_queues name arguments
# Explica: exec roda dentro do container; list_queues mostra nome e argumentos (DLX)

# Listar filas e contagem de mensagens
docker compose -f deploy/docker-compose.yml exec rabbitmq rabbitmqctl list_queues name messages
# Explica: messages = quantas estão ready (não consumidas)

# Query no SQL Server (via sqlcmd)
docker compose -f deploy/docker-compose.yml exec sqlserver /opt/mssql-tools/bin/sqlcmd \
  -S localhost -U sa -P "<SENHA>" -d <BANCO> \
  -Q "SELECT DISTINCT Tipo FROM OutboxMessages"
# Explica: -S servidor, -U usuário, -P senha, -d banco, -Q query

# Query no banco — pedidos
docker compose -f deploy/docker-compose.yml exec sqlserver /opt/mssql-tools/bin/sqlcmd \
  -S localhost -U sa -P "<SENHA>" -d <BANCO> \
  -Q "SELECT PedidoId, Cliente, Valor, Status FROM Pedidos"
# Explica: mostra os pedidos e o status (Criado/Processado/Atualizado)

# Subir tudo
docker compose -f deploy/docker-compose.yml up -d
# Explica: -d em background

# Derrubar tudo
docker compose -f deploy/docker-compose.yml down
# Explica: para e remove os containers (volumes só com -v)

#5. curl — testar os endpoints

# Criar pedido
curl -i -X POST http://localhost:8080/pedidos \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"11111111-1111-1111-1111-111111111111","cliente":"Sergio","valor":100.00,"criadoEm":"2026-12-15T12:00:00Z"}'
# Explica: -i mostra headers; -X método; -H header; -d body

# Ler por id (modo banco)
curl -i "http://localhost:8080/pedidos/11111111-1111-1111-1111-111111111111?modo=banco"
# Explica: ?modo=banco é query param

# Ler por id (modo fila)
curl -i "http://localhost:8080/pedidos/11111111-1111-1111-1111-111111111111?modo=fila"
# Explica: publica na fila lab.pedidos.consulta e espera resposta do LeituraWorker

# Listar (modo banco)
curl -i "http://localhost:8080/pedidos?skip=0&take=20&modo=banco"
# Explica: skip/take para paginação

# Atualizar
curl -i -X PUT http://localhost:8080/pedidos/11111111-1111-1111-1111-111111111111 \
  -H "Content-Type: application/json" \
  -d '{"pedidoId":"11111111-1111-1111-1111-111111111111","cliente":"Sergio Atualizado","valor":200.00,"atualizadoEm":"2026-12-16T12:00:00Z"}'
# Explica: 204 No Content = atualizado; outbox PedidoAtualizado gravada

# Remover
curl -i -X DELETE http://localhost:8080/pedidos/11111111-1111-1111-1111-111111111111
# Explica: 204 = removido; outbox PedidoRemovido gravada

#6. Leitura de logs e diagnóstico
# Ver os logs do worker e procurar erros
docker compose -f deploy/docker-compose.yml logs worker --tail 50
# Explica: procure por "fail:", "crit:", "NOT_FOUND", "PRECONDITION_FAILED"

# Ver os logs da API
docker compose -f deploy/docker-compose.yml logs api --tail 50
# Explica: o SELECT do modo banco aparece aqui (não no worker)

# Ver o log completo de um run do GitHub Actions (o caminho é a interface)
# No GitHub: Actions → run → job → step → Details

#7. Variáveis e metadados que usamos
# Nome da solution (está na raiz)
ls *.sln
# Explica: deve mostrar LabDistributed.sln

# Owner/repo (para o GHCR)
git remote -v
# Explica: https://github.com/sergiopereira813-maker/lab-distributed.git

# Branch principal
git branch --show-current
# Explica: main (a sua; não master)

#8. O que o CI faz (referência — ci.yml)
# build-and-test (roda em push/PR):
dotnet restore LabDistributed.sln
dotnet build LabDistributed.sln --no-restore --configuration Release
dotnet test src/Lab.Tests/Lab.Tests.csproj --no-build --configuration Release

# docker-push (só em main):
docker login ghcr.io
docker build -f src/Lab.Api/Dockerfile -t ghcr.io/sergiopereira813-maker/lab-api:latest .
docker push ghcr.io/sergiopereira813-maker/lab-api:latest
docker push ghcr.io/sergiopereira813-maker/lab-api:<sha>