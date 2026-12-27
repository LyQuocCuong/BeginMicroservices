// One visit of one customer: what they click, and how long they look at it. Every script here plays the same visit,
// only the question "when does the next customer come?" is different.
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter } from 'k6/metrics';
import { uuidv4 } from './uuid.js';

const shop = __ENV.SHOP || 'http://shop:8080';

export const share = { cart: 0.3, checkout: 0.08 };        // of all visits. From the shop's own numbers of last year
const orders = new Counter('orders');
const look = () => sleep(1 + Math.random() * 2);           // 2 seconds on average

export function visit() {
  const product = 1 + Math.floor(Math.random() ** 3 * 200);  // a few products are popular, most are not
  const dice = Math.random();

  ok(http.get(`${shop}/products?page=${Math.floor(Math.random() * 10)}`, { tags: { name: 'browse' } }));
  look();
  ok(http.get(`${shop}/products/${product}`, { tags: { name: 'browse' } }));
  look();
  ok(http.get(`${shop}/products/${1 + (product % 200)}`, { tags: { name: 'browse' } }));

  if (dice < share.cart) {
    look();
    ok(http.post(`${shop}/cart`, JSON.stringify({ visit: uuidv4(), productId: product }), json('browse')));
  }
  if (dice < share.checkout) {
    look();
    const paid = ok(http.post(`${shop}/checkout`, JSON.stringify({ productId: product }), json('checkout')));
    if (paid) orders.add(1);
  }
}

const ok = (response) => check(response, { 'status is 2xx': (r) => r.status >= 200 && r.status < 300 });
const json = (name) => ({ headers: { 'Content-Type': 'application/json' }, tags: { name } });

// What a customer accepts. The same promise for every script, so that their answers can be compared.
export const promise = {
  'http_req_duration{name:browse}': ['p(95)<500'],
  'http_req_duration{name:checkout}': ['p(95)<1500'],
  http_req_failed: ['rate<0.01'],
};

// k6 talks to the replicas directly: DNS gives all their addresses, and every visit takes the next one.
export const manyReplicas = {
  dns: { ttl: '1s', select: 'roundRobin' },
  noVUConnectionReuse: true,
};

export function report(name) {
  return (data) => ({ stdout: '', [`/out/${name}.json`]: JSON.stringify(data) });
}
