// =============================================================================
// Camada 3 — API + Broker + Worker
// =============================================================================
// Objetivo: medir o ciclo completo POST → fila → worker → SQL Server,
// em regime estável (10 VUs, sleep(1)), comparável às camadas 1 e 2.
//
// O que é exercitado:
//   - API: recebe o POST, monta o PedidoCriado (Guid + CriadoEm no servidor)
//   - PedidoService: publica no broker com Publisher Confirms
//   - RabbitMQ: fila lab.pedidos.criado (quorum, durável)
//   - Worker: consome a mensagem, materializa no SQL Server
//   - SQL Server: destino final (não escala — é o último elo)
//
// O que NÃO é exercitado (isolamento da camada):
//   - KEDA: não deve escalar em regime estável (fila baixa, 10 VUs)
//   - A latência do POST NÃO inclui o worker (o consumo é assíncrono)
//
// Métricas a observar:
//   - k6: latência do POST (deve ser ~igual à camada 2), taxa de requests
//   - RabbitMQ: QueueLength de lab.pedidos.criado (deve ficar baixo)
//   - KEDA: ACTIVE e réplicas do worker-criado (não deve escalar)
//   - SQL Server: contagem de Pedidos deve crescer (~280 novos)
//
// Pré-requisitos:
//   - worker-criado com 1 réplica (despausado)
//   - fila lab.pedidos.criado vazia antes do teste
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
    cliente: `k6-camada3-${__VU}-${__ITER}`,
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