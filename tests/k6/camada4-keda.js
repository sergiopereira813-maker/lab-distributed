// =============================================================================
// Camada 4 — KEDA a escalar sob carga
// =============================================================================
// Objetivo: forçar a fila lab.pedidos.criado a crescer acima do threshold
// do KEDA (QueueLength / 5), observar o scaling do worker-criado de 1 para N,
// e medir o comportamento da API + broker sob carga sustentada.
//
// O que é exercitado:
//   - API: POST /pedidos sob alta taxa
//   - PedidoService: Publisher Confirms sob pressão
//   - RabbitMQ: fila lab.pedidos.criado a acumular
//   - KEDA: ScaledObject worker-criado-scaler (ACTIVE=True, réplicas a subir)
//   - Worker: novas réplicas a consumir
//   - SQL Server: materialização sob carga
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
  vus: 50,
  duration: '60s',
  thresholds: {
    http_req_failed: ['rate<0.05'],
    http_req_duration: ['p(95)<2000'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8082';

export default function () {
  const payload = JSON.stringify({
    cliente: `k6-camada4-${__VU}-${__ITER}`,
    valor: Math.round(Math.random() * 10000) / 100,
  });

  const res = http.post(`${BASE_URL}/pedidos`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'status é 202': (r) => r.status === 202,
  });

  sleep(0.2);
}