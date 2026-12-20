#!/usr/bin/env bash
set -e

BASE=http://localhost:8080
ID=$(cat /proc/sys/kernel/random/uuid)
AGORA=$(date -u +"%Y-%m-%dT%H:%M:%SZ")

echo "== ID=$ID =="

echo "== 1. POST =="
curl -s -o /dev/null -w "%{http_code}\n" -X POST $BASE/pedidos \
  -H "Content-Type: application/json" \
  -d "{\"pedidoId\":\"$ID\",\"cliente\":\"Cliente Teste\",\"valor\":123.45,\"criadoEm\":\"$AGORA\"}"

sleep 2
echo "== 2. Status no banco (esperado: Processado) =="
docker exec -i lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed -h -1 -W \
  -Q "SELECT Status FROM Pedidos WHERE PedidoId='$ID'"

echo "== 3. PUT =="
AGORA2=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
curl -s -o /dev/null -w "%{http_code}\n" -X PUT $BASE/pedidos/$ID \
  -H "Content-Type: application/json" \
  -d "{\"pedidoId\":\"$ID\",\"cliente\":\"Cliente Atualizado\",\"valor\":999.99,\"atualizadoEm\":\"$AGORA2\"}"

sleep 2
echo "== 4. Status no banco (esperado: Atualizado) =="
docker exec -i lab-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P 'SuaSenhaForte!123' -C -d LabDistributed -h -1 -W \
  -Q "SELECT Status FROM Pedidos WHERE PedidoId='$ID'"

echo "== 5. GET lista modo banco =="
curl -s "$BASE/pedidos?skip=0&take=10" | head -c 300; echo

echo "== 6. GET lista modo fila =="
curl -s "$BASE/pedidos?skip=0&take=10&modo=fila" | head -c 300; echo

echo "== 7. GET id modo fila =="
curl -s -o /dev/null -w "%{http_code}\n" "$BASE/pedidos/$ID?modo=fila"

echo "== 8. DELETE =="
curl -s -o /dev/null -w "%{http_code}\n" -X DELETE $BASE/pedidos/$ID

sleep 2
echo "== 9. GET id (esperado 404) =="
curl -s -o /dev/null -w "%{http_code}\n" "$BASE/pedidos/$ID"

echo "== 10. GET id modo fila (esperado 404) =="
curl -s -o /dev/null -w "%{http_code}\n" "$BASE/pedidos/$ID?modo=fila"
