// =============================================================================
// Camada 4 (stress) — KEDA a escalar sob carga alta
// =============================================================================
// Objetivo: forçar a fila lab.pedidos.criado a crescer acima do threshold
// do KEDA (QueueLength / 5) e observar o scaling do worker-criado de 1 para N.
//
// Diferença em relação à camada 4 base:
//   - 100 VUs (em vez de 50)
//   - sleep(0.05) (em vez de 0.2) — ~2000 req/s teóricos
//   - O worker (cpu: 500m) não deve acompanhar; a fila cresce; o KEDA escala.
//
// O que observar:
//   - k6: latência do POST, taxa de falhas
//   - KEDA: ACTIVE=True, réplicas do worker-criado a subir (1 → N)
//   - RabbitMQ: QueueLength a crescer e depois a drenar
//   - SQL Server: contagem de Pedidos a crescer
//
// Pré-requisitos:
//   - worker-criado em 1 réplica, ScaledObject despausado
//   - fila lab.pedidos.criado vazia antes do teste
//   - port-forward da API ativo em localhost:8082
// =============================================================================

import http from 'k6/http';
import { check, sleep } from 'k6';

export const options = {
  vus: 100,
  duration: '60s',
  thresholds: {
    http_req_failed: ['rate<0.10'],
    http_req_duration: ['p(95)<5000'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8082';

export default function () {
  const payload = JSON.stringify({
    cliente: `k6-camada4-stress-${__VU}-${__ITER}`,
    valor: Math.round(Math.random() * 10000) / 100,
  });

  const res = http.post(`${BASE_URL}/pedidos`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'status é 202': (r) => r.status === 202,
  });

  sleep(0.05);
}