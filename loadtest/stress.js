// Stress test: how many lobby loads per second can one instance handle?
// Run against the test backend with the server's limits (docker-compose.loadtest.yml).
//   k6 run loadtest/stress.js
// One iteration = one lobby load (games, map, rules). The rate rises in steps until
// p95 passes 1 s or more than 5 % fail. Then the test stops by itself.
import http from 'k6/http'
import { check } from 'k6'

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5081'
const USERS = 20

// Each step: 20 s up to the rate, 40 s at the rate. The numbers are lobby loads per second (3 requests each).
const RATES = [10, 25, 50, 75, 100, 150, 200, 300]
const stages = RATES.flatMap((rate) => [
  { duration: '20s', target: rate },
  { duration: '40s', target: rate },
])

export const options = {
  setupTimeout: '3m',
  scenarios: {
    stress: {
      executor: 'ramping-arrival-rate',
      startRate: 5,
      timeUnit: '1s',
      preAllocatedVUs: 50,
      maxVUs: 500,
      stages,
    },
  },
  thresholds: {
    'http_req_duration{name:games}': [{ threshold: 'p(95)<1000', abortOnFail: true, delayAbortEval: '20s' }],
    'http_req_failed{scenario:stress}': [{ threshold: 'rate<0.05', abortOnFail: true, delayAbortEval: '20s' }],
    'http_req_duration{name:map}': ['p(95)<1000'],
    'http_req_duration{name:rules}': ['p(95)<1000'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
}

// Runs once before the test. The registrations do not count in the scenario's numbers.
export function setup() {
  const tokens = []
  for (let i = 0; i < USERS; i++) {
    const id = `stress-${i}-${Date.now()}`
    const res = http.post(
      `${BASE_URL}/api/auth/register`,
      JSON.stringify({
        userName: `k6 ${id}`,
        email: `k6-${id}@example.test`,
        password: 'belastningstest-kodeord-2026',
      }),
      { headers: { 'Content-Type': 'application/json' }, tags: { name: 'register' } },
    )
    if (res.status !== 200) throw new Error(`register gav ${res.status}: ${res.body}`)
    tokens.push(res.json('accessToken'))
  }
  return { tokens }
}

export default function (data) {
  const token = data.tokens[__VU % data.tokens.length]
  const params = (name) => ({ headers: { Authorization: `Bearer ${token}` }, tags: { name } })

  check(http.get(`${BASE_URL}/api/games`, params('games')), { 'games 200': (r) => r.status === 200 })
  check(http.get(`${BASE_URL}/api/map`, params('map')), { 'map 200': (r) => r.status === 200 })
  check(http.get(`${BASE_URL}/api/rules/card-trades`, params('rules')), {
    'rules 200': (r) => r.status === 200,
  })
}