# .NET Microservices Playground — Phase 2

**Goal:** take the working Phase 1 system (see `microservices-playground.md`) and grow it one topic at a time: reliability, real persistence, tests, a multi-service business process (Saga), observability in depth and cluster operations. At the end, "I can find the cause of a failure using telemetry only, and I know what that telemetry costs".

## Starting point

- `Product.API` and `Order.API`: Minimal API endpoint groups, EF Core + PostgreSQL, `/health/live` and `/health/ready`.
- `Notification.Worker`: consumes `OrderCreatedEvent` from RabbitMQ.
- MassTransit **8.5.x**. Version 9 requires a commercial license, so stay on 8.x.
- Runs in Docker Compose and in a local `kind` cluster (`k8s/`).
- OpenTelemetry + Grafana LGTM (Loki for logs) already connected.

Phase 2 deliberately lifts some "first version" limitations (Saga, a real database). Do it one step at a time and keep the system working after each step.

## Recommended order

| Stage | Topics | Why this order |
|---|---|---|
| A (done) | 1. Telemetry, 2. Logs, 3. PostgreSQL, 4. Messaging reliability | Foundation: see what happens, real DB, no lost events |
| B | 5. Tests | A safety net before the biggest change |
| C | 6. New services and Saga | The biggest step, builds on everything above |
| D | 7. Observability in depth | Use the data to answer questions; incident drills are the payoff |
| E | 8. Cluster operations | Tune and harden what you already have |
| F | 9. Extra topics | Pick what interests you |

The section numbers below are topic numbers, not the execution order.

**Deliberately skipped:** CI/CD and GitOps (already done in another project), Skaffold/Tilt, the cloud/Terraform step.

---

## 1. Telemetry (OpenTelemetry)

**Direction:** one distributed trace that covers `POST /orders` → HTTP call to Product API → publish → consume in the Worker.

- [Done] Add `OpenTelemetry.Extensions.Hosting`, the ASP.NET Core and `HttpClient` instrumentation, and the OTLP exporter to all three services.
- [Done] Register the `MassTransit` activity source and meter, so publish and consume appear in the trace.
- [Done] Configure the endpoint with `OTEL_EXPORTER_OTLP_ENDPOINT` and a service name with `OTEL_SERVICE_NAME`.
- [Done] Run a local backend (`grafana/otel-lgtm`).
- [Done] Add one custom metric, for example `orders_created_total`.

**Done when:** a single trace in the UI shows spans from all three services.

---

## 2. Centralized logs

**Direction:** search logs of all services and all replicas in one place.

- [Done] Use structured logging everywhere (message templates, no string interpolation).
- [Done] Backend: Loki + Grafana.
- [Done] Include `TraceId` and `OrderId` in logs to jump between a log line and its trace.

**Done when:** you filter by one `OrderId` and see the whole story across services, even with 3 Worker replicas.

---

## 3. PostgreSQL instead of SQLite

**Direction:** a real database server that allows more than one API replica.

- [Done] Add PostgreSQL to `compose.yaml` and `k8s/`.
- [Done] Keep one database per service (`products`, `orders`). Services never read each other's tables.
- [Done] Switch to `Npgsql.EntityFrameworkCore.PostgreSQL` and regenerate the migrations.
- [Done] Move connection strings with passwords into a `Secret`.
- [Done] Stop migrating on application startup once you run several replicas (Kubernetes `Job` migrators).
- [Done] Scale `order-api` to 2–3 replicas.

**Done when:** orders created through different replicas are all visible from any of them.

---

## 4. Messaging reliability

**Direction:** no lost events, no duplicate side effects.

- [Done] Add a retry policy (`UseMessageRetry`) to the consumer.
- [Done] Make the consumer throw on purpose and inspect the `_error` queue in RabbitMQ Management.
- [Done] Make the consumer idempotent, so a redelivered message does not send a second notification.
- [Done] Add the **transactional Outbox** (`MassTransit.EntityFrameworkCore`).
- [Done] Add Quantity validation and return 503 when Product API is unavailable.

**Done when:** you stop RabbitMQ, create an order, start RabbitMQ again, and the Worker still receives the event.

---

## 5. Automated tests

**Direction:** catch broken behaviour before it reaches the cluster. Do this before the Saga so you can change it safely.

- [Done] Unit tests for domain logic (`Money`, price calculation) and endpoint handlers.
- [Done] Integration tests with `WebApplicationFactory` and **Testcontainers** (RabbitMQ, PostgreSQL).
- [Wait for saga because currently covered by manual testcontainers] Consumer tests with the MassTransit test harness.
- [Done] End-to-end API tests with **Playwright** (`APIRequestContext`) against `docker compose up`.
- [ ] Contract test (for example **Pact**) for the HTTP call between Order API and Product API.

**Done when:** one command runs all tests, and a deliberately broken endpoint makes them fail.

---

## 6. New services and Saga

**Direction:** a business process that spans several services and can fail halfway.

- [Done] Add `Inventory.Worker` (reserve stock) and `Payment.Worker` (charge, with random failures).
- [Done] Add an order status: `Pending` → `Reserved` → `Paid` / `Cancelled` (choreography: the services react to each other's events; `Completed` comes with the Saga).
- [ ] Implement a **Saga** with a MassTransit state machine.
- [Done] Add compensation: release reserved stock when payment fails (as an event reaction for now; the Saga will own it).
- [ ] Add a timeout for steps that never answer.
- [ ] Optional: an API gateway (YARP) and authentication (for example Keycloak).

**Done when:** a failed payment ends with a cancelled order and restored stock, and the trace shows every step.

---

## 7. Observability in depth

**Direction:** go from "telemetry is connected" to "I can diagnose failures from telemetry alone". Suggested order inside this topic: 7a → 7b (minimum) → 7e → 7f (incident drills) → 7c → 7d → 7g → 7h.

### 7a. Signal quality

- [Done] Exclude health check requests from traces.
- [ ] Add resource attributes: service version, environment and instance ID.
- [ ] Add database spans for EF Core (check the release status of the package you choose).
- [ ] Add .NET runtime metrics (GC, memory, thread pool).
- [ ] Compare your attribute names with the OpenTelemetry semantic conventions.
- [ ] Review what is exported: no tokens, passwords, personal data or request bodies.

**Done when:** an idle system produces almost no traces, and you can tell which replica and which version produced a span.

### 7b. Custom instrumentation

- [ ] Add your own `ActivitySource` and a span around one business operation.
- [ ] Add attributes such as `OrderId` to spans.
- [ ] Mark spans as failed when you catch an exception and handle it.
- [ ] Add a counter and a histogram. Choose histogram buckets that fit your latencies.
- [ ] Try high cardinality on purpose: use `OrderId` as a metric tag, count the time series, then remove it.

**Done when:** a failed business operation is visible as a failed span, and you can explain why `OrderId` belongs on a span but not on a metric.

### 7c. OpenTelemetry Collector

`otel-collector-config.yaml` already exists; check how far it goes before starting.

- [ ] Run a Collector in `compose.yaml` and `k8s/`, and send all services to it.
- [ ] Build pipelines with receivers, processors and exporters.
- [ ] Add batching and a memory limit.
- [ ] Remove or mask one sensitive attribute in the Collector.
- [ ] Send the same data to a second backend.

**Done when:** you change the backend without rebuilding or reconfiguring any service.

### 7d. Sampling

**Needs:** 7c for tail sampling.

- [ ] Configure head sampling (for example 10%) and check that all services make the same decision for one trace.
- [ ] Configure tail sampling: keep every failed and slow trace, and a small share of the successful ones.
- [ ] Check what happens to logs and metrics when a trace is dropped.
- [ ] Find out what tail sampling requires when you run more than one Collector.

**Done when:** every failed order has a trace, while most successful ones are dropped.

### 7e. Metrics, dashboards and alerts

- [ ] Define two SLIs for `POST /orders` (success rate, latency) and an SLO for each.
- [ ] Build a dashboard with request rate, error rate and p95 / p99 latency.
- [ ] Track queue length, consume duration and the `_error` queue.
- [ ] Add one alert based on the SLO.
- [ ] Use exemplars to jump from a latency spike to a trace.

**Done when:** you break Product API, an alert fires, and two clicks take you to a failing trace.

### 7f. Incident drills

Uses the existing `Shared/Chaos` tooling. This is the payoff of the whole topic.

- [ ] Use Chaos to add latency to Product API and find where the time goes.
- [ ] Make the consumer fail and find the affected orders.
- [ ] Stop RabbitMQ and describe what each signal shows.
- [ ] Have someone else (or a script) pick the fault, so you do not know it in advance.
- [ ] After each drill, write down which question you could not answer, then add the missing telemetry.

**Done when:** you find an unknown fault and can prove the cause with a trace, a metric and a log.

### 7g. Asynchronous boundaries

**Needs:** the Saga (topic 6). The Outbox is already done.

- [ ] Check whether the trace stays connected through the Outbox.
- [ ] Follow a retried message and a message that ends in the `_error` queue.
- [ ] Learn when a child span is right and when a **span link** is better (batches, fan-in).
- [ ] Follow a Saga with a timeout step.
- [ ] Try baggage with one harmless value and see where it travels.

**Done when:** you can show the full history of an order that was delayed and retried.

### 7h. Failure of the telemetry itself (selective)

- [ ] Stop the Collector under load and watch latency and memory of the services.
- [ ] Measure the overhead: run the same load test with telemetry on and off.
- [ ] Find the SDK self-diagnostics and use it to debug a wrong OTLP endpoint.
- [ ] Optional: batch queue limits, lost spans on Pod kill vs graceful shutdown, data volume and retention estimate.

**Done when:** you can say what is lost when the backend is down, and what the telemetry costs.

---

## 8. Cluster operations

**Direction:** behave like a production cluster, still on your own machine.

- [ ] Set resource `requests` and `limits` on every container.
- [ ] Install `metrics-server` (on `kind` it usually needs `--kubelet-insecure-tls`) and add a **HorizontalPodAutoscaler**.
- [ ] Add a **NetworkPolicy** so only the services that need RabbitMQ and the database can reach them. Verify that the policy is actually enforced (the default `kind` CNI does not enforce it).
- [ ] Add a **PodDisruptionBudget** for services with more than one replica.
- [ ] Scale the Worker on RabbitMQ queue length with **KEDA**.
- [ ] Optional: expose Order API through **Ingress** or **Gateway API** (requires a `kind` config with `extraPortMappings`).
- [ ] Optional: script the cluster lifecycle (`scripts/k8s-up.ps1`, `scripts/k8s-down.ps1`).

**Done when:** a load test makes the autoscaler add Pods, and a rolling update finishes with no failed requests.

---

## 9. Extra topics

Small, independent topics. Pick any.

- [ ] **Idempotency key on `POST /orders`.** The consumer is idempotent, but a client retry on the API still creates a duplicate order.
- [ ] **Inbox pattern and `_error` replay.** Decide what to do with messages that end in `_error`, and replay them safely.
- [ ] **Event versioning.** Change `OrderCreatedEvent` while old messages are still queued and see what breaks.
- [ ] **Authentication.** Keycloak or another IdP, with YARP as the gateway (see the optional item in topic 6).
