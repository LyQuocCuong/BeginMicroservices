// Customers who keep ordering while something happens to the cluster: through Envoy and the gateway, signed in, 20 a second (Labs 22, 25).
import http from 'k6/http';

const shop = 'http://sf55-control-plane:30080', login = 'http://sf55-control-plane:30081';
export const options = {
  scenarios: { customers: { executor: 'constant-arrival-rate', rate: 20, timeUnit: '1s', duration: `${__ENV.SECONDS}s`, preAllocatedVUs: 60, maxVUs: 300 } },
  summaryTrendStats: ['med', 'p(95)', 'max'],
};

// A token lives for 5 minutes, longer than any of our tests.
export function setup() {
  const answer = http.post(`${login}/realms/shopflow/protocol/openid-connect/token`,
    { grant_type: 'password', client_id: 'shop-web', client_secret: 'shop-web-dev-secret', username: 'lan', password: 'demo', scope: 'openid' });
  if (answer.status !== 200) throw new Error(`no token: ${answer.status} ${answer.body || answer.error}`);
  return answer.json('access_token');
}

export default function (token) {
  const key = `${__ENV.RUN}-${__VU}-${__ITER}`;
  const answer = http.post(`${shop}/api/orders`, '{"lines":[{"sku":"CASE","quantity":1}]}', {
    timeout: '10s', headers: { Authorization: `Bearer ${token}`, 'X-Api-Key': 'demo-key-storefront', 'Idempotency-Key': key, 'Content-Type': 'application/json' } });
  if (answer.status !== 201) console.warn(`LOST ${answer.status || answer.error} ${(answer.body || '').slice(0, 160).replace(/["\\\s]+/g, ' ')}`);
}

export function handleSummary(data) {
  const count = (name) => data.metrics[name] ? data.metrics[name].values.count : 0;
  const time = data.metrics.http_req_duration.values;
  return { stdout: `SUMMARY ${count('iterations')} ${count('dropped_iterations')} ${Math.round(time.med)} ${Math.round(time['p(95)'])} ${Math.round(time.max)}\n` };
}
