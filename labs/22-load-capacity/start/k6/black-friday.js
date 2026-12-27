// TODO Lab 22 (2): this is the test of last year with another name. 100 "users" are not 100 customers per second.
//   - Use the executor constant-arrival-rate: `rate` visits per timeUnit '1s'. Customers come, whether the shop is fast or not.
//   - gracefulStop '15s': who is still inside after that has given up.
//   - preAllocatedVUs: k6 needs a "user" for everybody who is in the shop at the same time. Little's law tells how many:
//     run it once with RATE=5 and look at "s each". Take 4 times as much, so that a slow shop still gets all its customers.
//   - Add the threshold dropped_iterations 'count==0'. A customer whom k6 could not send is not a customer who was happy.
import { visit, promise, manyReplicas, report } from './lib/visit.js';

const rate = Number(__ENV.RATE || 100);                    // visits per second

export const options = {
  ...manyReplicas,
  scenarios: {
    customers: { executor: 'constant-vus', vus: rate, duration: __ENV.DURATION || '40s' },
  },
  thresholds: promise,
};

export default visit;
export const handleSummary = report('black-friday');
