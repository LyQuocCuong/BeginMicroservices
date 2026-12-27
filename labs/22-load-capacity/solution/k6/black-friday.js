// Open model: customers come at this rate, whether the shop is fast or not. Nobody at home waits until another customer has finished.
//   smoke: RATE=1 DURATION=10s     load: RATE=10     stress: RATE=100     soak: RATE=60 DURATION=4h
import { visit, promise, manyReplicas, report } from './lib/visit.js';

const rate = Number(__ENV.RATE || 100);                    // visits per second
const visitSeconds = 4.9;                                  // measured on a healthy shop: iteration_duration, average
const slowSeconds = 4 * visitSeconds;                      // some room, so that a slow shop still gets all its customers

export const options = {
  ...manyReplicas,
  scenarios: {
    customers: {
      executor: 'constant-arrival-rate',
      rate,
      timeUnit: '1s',
      duration: __ENV.DURATION || '40s',
      gracefulStop: '15s',                                 // who is still inside after that has given up
      preAllocatedVUs: Math.ceil(rate * slowSeconds),      // Little's law: people inside = arrivals per second x time inside
    },
  },
  thresholds: {
    ...promise,
    dropped_iterations: ['count==0'],                      // a customer whom k6 could not send is not a customer who was happy
  },
};

export default visit;
export const handleSummary = report('black-friday');
