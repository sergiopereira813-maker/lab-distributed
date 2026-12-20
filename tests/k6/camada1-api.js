import http from 'k6/http';
import { check, sleep } from 'k6';

export const options = {
  vus: 10,           // 10 usuários virtuais
  duration: '30s',   // 30 segundos
  thresholds: {
    http_req_failed: ['rate<0.01'],   // <1% de falhas
    http_req_duration: ['p(95)<500'], // 95% dos requests < 500ms
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8082';

export default function () {
  const res = http.get(`${BASE_URL}/pedidos`);

  check(res, {
    'status é 200': (r) => r.status === 200,
    'resposta é JSON': (r) => r.headers['Content-Type']?.includes('application/json'),
  });

  sleep(1);
}