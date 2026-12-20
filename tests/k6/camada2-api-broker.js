// =============================================================================
// Camada 2 — API + Broker (sem worker)
// =============================================================================
// Objetivo: medir o comportamento isolado da API + RabbitMQ no caminho de
// escrita (POST /pedidos), SEM o worker a consumir.
//
// O que é exercitado:
//   - API: recebe o POST, monta o PedidoCriado (Guid + CriadoEm no servidor)
//   - PedidoService: publica no broker com Publisher Confirms
//   - RabbitMQ: fila lab.pedidos.criado (quorum, durável)
//
// O que NÃO é exercitado (isolamento da camada):
//   - Worker: parado (0 réplicas) — a fila acumula
//   - KEDA: ScaledObject pausado — não escala durante o teste
//   - SQL Server: não é tocado (o POST não grava; só publica)
//
// Métricas a observar:
//   - k6: latência do POST (inclui Publisher Confirms), taxa de requests
//   - RabbitMQ: QueueLength de lab.pedidos.criado (deve crescer)
//   - KEDA: ACTIVE do worker-criado-scaler (deve ficar False, pois está pausado)
//
// Pré-requisitos:
//   - worker-criado escalado para 0
//   - ScaledObject worker-criado-scaler pausado (annotation paused=true)
//   - port-forward da API ativo em localhost:8082
// =============================================================================

import http from 'k6/http';
import { check, sleep } from 'k6';

export const options = {
  vus: 10,
  duration: '30s',
  thresholds: {
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<1000'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8082';

export default function () {
  const payload = JSON.stringify({
    cliente: `k6-camada2-${__VU}-${__ITER}`,
    valor: Math.round(Math.random() * 10000) / 100,
  });

  const res = http.post(`${BASE_URL}/pedidos`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'status é 202': (r) => r.status === 202,
  });

  sleep(1);
}