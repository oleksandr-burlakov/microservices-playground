# .NET Microservices Playground — Phase 3: Observability in depth

**Goal:** go from "telemetry is connected" to "I can find the cause of a failure using telemetry only, and I know what that telemetry costs".

## Starting point

Finish topic 1 of Phase 2 first (see `microservices-playground-2.md`): OTLP export, a local backend, one custom metric, and a single trace across all three services.

Some topics depend on later Phase 2 work. They are marked **Needs**.

## Recommended order

| Stage | Topics | Why this order |
|---|---|---|
| A | 1. Signal quality, 2. Custom instrumentation | Make the data useful before processing it |
| B | 3. Collector, 4. Sampling | Control where the data goes and how much of it you keep |
| C | 6. Metrics, dashboards and alerts, 7. Incident drills | Use the data to answer questions |
| D | 5. Asynchronous boundaries, 8. Failure of the telemetry itself | Edge cases that need the rest in place |

The section numbers below are topic numbers, not the execution order.

---

## 1. Signal quality

**Direction:** less noise, enough context, no secrets.

- [Done] Exclude health check requests from traces.
- [ ] Add resource attributes: service version, environment and instance ID.
- [ ] Add database spans for EF Core (check the release status of the package you choose).
- [ ] Add .NET runtime metrics (GC, memory, thread pool).
- [ ] Compare your attribute names with the OpenTelemetry semantic conventions.
- [ ] Review what is exported: no tokens, passwords, personal data or request bodies.

**Done when:** an idle system produces almost no traces, and you can tell which replica and which version produced a span.

---

## 2. Custom instrumentation

**Direction:** describe business operations, not only HTTP and messaging.

- [ ] Add your own `ActivitySource` and a span around one business operation.
- [ ] Add attributes such as `OrderId` to spans.
- [ ] Mark spans as failed when you catch an exception and handle it.
- [ ] Add a counter and a histogram. Choose histogram buckets that fit your latencies.
- [ ] Try high cardinality on purpose: use `OrderId` as a metric tag, count the time series, then remove it.

**Done when:** a failed business operation is visible as a failed span, and you can explain why `OrderId` belongs on a span but not on a metric.

---

## 3. OpenTelemetry Collector

**Direction:** services send data to one place, and routing is decided outside the code.

- [ ] Run a Collector in `compose.yaml` and `k8s/`, and send all services to it.
- [ ] Build pipelines with receivers, processors and exporters.
- [ ] Add batching and a memory limit.
- [ ] Remove or mask one sensitive attribute in the Collector.
- [ ] Send the same data to a second backend.

**Done when:** you change the backend without rebuilding or reconfiguring any service.

---

## 4. Sampling

**Direction:** keep the interesting traces and drop most of the rest.

**Needs:** topic 3 for tail sampling.

- [ ] Configure head sampling (for example 10%) and check that all services make the same decision for one trace.
- [ ] Configure tail sampling: keep every failed and slow trace, and a small share of the successful ones.
- [ ] Check what happens to logs and metrics when a trace is dropped.
- [ ] Find out what tail sampling requires when you run more than one Collector.

**Done when:** every failed order has a trace, while most successful ones are dropped.

---

## 5. Asynchronous boundaries

**Direction:** keep the story connected when work does not happen immediately.

**Needs:** Phase 2 topics 3 (Outbox) and 5 (Saga).

- [ ] Check whether the trace stays connected through the Outbox.
- [ ] Follow a retried message and a message that ends in the `_error` queue.
- [ ] Learn when a child span is right and when a **span link** is better (batches, fan-in).
- [ ] Follow a Saga with a timeout step.
- [ ] Try baggage with one harmless value and see where it travels.

**Done when:** you can show the full history of an order that was delayed and retried.

---

## 6. Metrics, dashboards and alerts

**Direction:** notice a problem before reading any log.

- [ ] Define two SLIs for `POST /orders` (success rate, latency) and an SLO for each.
- [ ] Build a dashboard with request rate, error rate and p95 / p99 latency.
- [ ] Track queue length, consume duration and the `_error` queue.
- [ ] Add one alert based on the SLO.
- [ ] Use exemplars to jump from a latency spike to a trace.

**Done when:** you break Product API, an alert fires, and two clicks take you to a failing trace.

---

## 7. Incident drills

**Direction:** diagnose with telemetry only, without reading the code.

- [ ] Use Chaos to add latency to Product API and find where the time goes.
- [ ] Make the consumer fail and find the affected orders.
- [ ] Stop RabbitMQ and describe what each signal shows.
- [ ] Ask someone else (or a script) to pick the fault, so you do not know it in advance.
- [ ] After each drill, write down which question you could not answer, then add the missing telemetry.

**Done when:** you find an unknown fault and can prove the cause with a trace, a metric and a log.

---

## 8. Failure of the telemetry itself

**Direction:** observability must not take the application down.

- [ ] Stop the Collector under load and watch latency and memory of the services.
- [ ] Find the batch queue limits and what happens when they are full.
- [ ] Kill a Pod and check which spans were lost, then compare with a graceful shutdown.
- [ ] Measure the overhead: run the same load test with telemetry on and off.
- [ ] Find the SDK self-diagnostics and use it to debug a wrong OTLP endpoint.
- [ ] Estimate the data volume per day and set a retention period.

**Done when:** you can say what is lost when the backend is down, and what the telemetry costs in CPU, memory and storage.
