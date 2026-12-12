# .NET Microservices Playground — Phase 2

**Goal:** take the working Phase 1 system (see `microservices-playground.md`) and grow it one topic at a time: observability, reliability, real persistence, delivery automation and cluster operations.

## Starting point

- `Product.API` and `Order.API`: Minimal API endpoint groups, EF Core + SQLite, `/health/live` and `/health/ready`.
- `Notification.Worker`: consumes `OrderCreatedEvent` from RabbitMQ.
- MassTransit **8.5.x**. Version 9 requires a commercial license, so stay on 8.x.
- Runs in Docker Compose and in a local `kind` cluster (`k8s/`).

Phase 2 deliberately lifts some "first version" limitations (Outbox, Saga, Helm, a real database). Do it one step at a time and keep the system working after each step.

## Recommended order

| Stage | Topics | Why this order |
|---|---|---|
| 0 | Persistent volumes | Small change, immediately visible result |
| A | 1. Telemetry, 2. Logs | You need to see what happens before making it more complex |
| B | 4. PostgreSQL, 3. Messaging reliability | The Outbox lives in the database, so settle the database first |
| C | 7. Tests, 6. CI/CD | A safety net first, then automated delivery |
| D | 8. Cluster operations | Tune and harden what you already have |
| E | 5. New services and Saga | The biggest step, builds on everything above |

The section numbers below are topic numbers, not the execution order.

---

## 0. Prerequisite: persistent volumes

Today SQLite lives in an `emptyDir`, so data disappears when a Pod is deleted.

- [ ] Create a `PersistentVolumeClaim` for each API (`products-data`, `orders-data`). `kind` already has the `standard` StorageClass.
- [ ] Replace `emptyDir` with `persistentVolumeClaim` in both Deployments.
- [ ] Set `strategy: { type: Recreate }` so two Pods never write to the same SQLite file during a rollout.
- [ ] If you get `permission denied`, add `securityContext: { fsGroup: 1654 }` to the Pod spec.
- [Done] Optional: a PVC for RabbitMQ (`/var/lib/rabbitmq`). Also give RabbitMQ a stable node name, otherwise a new Pod will not find its old data.

**Done when:** you create an order, delete the `order-api` Pod, and `GET /orders` still returns it.

> `kind delete cluster` still removes everything, because the volume lives inside the node container.

---

## 1. Telemetry (OpenTelemetry)

**Direction:** one distributed trace that covers `POST /orders` → HTTP call to Product API → publish → consume in the Worker.

- [Done] Add `OpenTelemetry.Extensions.Hosting`, the ASP.NET Core and `HttpClient` instrumentation, and the OTLP exporter to all three services.
- [Done] Register the `MassTransit` activity source and meter, so publish and consume appear in the trace.
- [Done] Configure the endpoint with `OTEL_EXPORTER_OTLP_ENDPOINT` and a service name with `OTEL_SERVICE_NAME`.
- [Done] Run a local backend. Easiest options: the `grafana/otel-lgtm` image (Grafana, Loki, Tempo, Prometheus in one container) or the standalone Aspire Dashboard.
- [Done] Add one custom metric, for example `orders_created_total`.

**Done when:** a single trace in the UI shows spans from all three services.

---

## 2. Centralized logs

**Direction:** search logs of all services and all replicas in one place.

- [Done] Use structured logging everywhere (message templates, no string interpolation).
- [Loki] Pick one backend:
  - **Seq** (simplest for .NET), with Serilog or OTLP.
  - **Loki + Grafana** (fits naturally with topic 1).
  - **Elasticsearch + Kibana** (worth learning if you need it at work, but heavy for this project).
- [Done] Include `TraceId` and `OrderId` in logs to jump between a log line and its trace.

**Done when:** you filter by one `OrderId` and see the whole story across services, even with 3 Worker replicas.

---

## 3. Messaging reliability

**Direction:** no lost events, no duplicate side effects.

- [Done] Add a retry policy (`UseMessageRetry`) to the consumer.
- [Done] Make the consumer throw on purpose and inspect the `_error` queue in RabbitMQ Management.
- [Done] Make the consumer idempotent, so a redelivered message does not send a second notification.
- [Done] Add the **transactional Outbox** (`MassTransit.EntityFrameworkCore`), so saving an order and publishing the event become atomic.
- [ ] Add Quantity validation and return 503 when Product API is unavailable (still open from Phase 1).

**Done when:** you stop RabbitMQ, create an order, start RabbitMQ again, and the Worker still receives the event.

---

## 4. PostgreSQL instead of SQLite

**Direction:** a real database server that allows more than one API replica.

- [Done] Add PostgreSQL to `compose.yaml` and `k8s/` (StatefulSet + PVC, or a Helm chart).
- [Done] Keep one database per service (`products`, `orders`). Services never read each other's tables.
- [Done] Switch to `Npgsql.EntityFrameworkCore.PostgreSQL` and regenerate the migrations.
- [Done] Move connection strings with passwords into a `Secret`.
- [Done] Stop migrating on application startup once you run several replicas. Use a Kubernetes `Job` or a CI step.
- [ ] Scale `order-api` to 2–3 replicas.

**Done when:** orders created through different replicas are all visible from any of them.

---

## 5. New services and Saga

**Direction:** a business process that spans several services and can fail halfway.

- [ ] Add `Inventory.Worker` (reserve stock) and `Payment.Worker` (charge, with random failures).
- [ ] Add an order status: `Pending` → `Reserved` → `Paid` → `Completed` / `Cancelled`.
- [ ] Implement a **Saga** with a MassTransit state machine.
- [ ] Add compensation: release reserved stock when payment fails.
- [ ] Add a timeout for steps that never answer.
- [ ] Optional: an API gateway (YARP) and authentication (for example Keycloak).

**Done when:** a failed payment ends with a cancelled order and restored stock, and the trace shows every step.

---

## 6. CI/CD and GitOps

**Direction:** a `git push` ends up running in the cluster without manual commands.

- [ ] Initialize a git repository and push it to GitHub. Add a `.gitignore` and keep `.env` and database files out of it.
- [ ] GitHub Actions: build, test, build images, push to `ghcr.io` with the commit SHA as the tag.
- [ ] Turn `k8s/` into environment overlays with **Kustomize**, or into a **Helm** chart.
- [ ] Install **Argo CD** in `kind` and let it sync the manifests from git.
- [ ] Practice a rollback by reverting a commit.

**Done when:** changing code and pushing results in a new Pod version without running `kubectl apply`.

---

## 7. Automated tests

**Direction:** catch broken behaviour before it reaches the cluster.

- [ ] Unit tests for domain logic (`Money`, price calculation) and endpoint handlers.
- [ ] Integration tests with `WebApplicationFactory` and **Testcontainers** (RabbitMQ, later PostgreSQL).
- [ ] Consumer tests with the MassTransit test harness.
- [ ] End-to-end API tests with **Playwright** (`APIRequestContext`) against `docker compose up`.
- [ ] Run the tests in the CI pipeline.

**Done when:** one command runs all tests, and a deliberately broken endpoint makes them fail.

---

## 8. Cluster operations

**Direction:** behave like a production cluster, still on your own machine.

- [ ] Set resource `requests` and `limits` on every container.
- [ ] Install `metrics-server` (on `kind` it usually needs `--kubelet-insecure-tls`) and add a **HorizontalPodAutoscaler**.
- [ ] Add a **NetworkPolicy** so only the services that need RabbitMQ and the database can reach them. Verify that the policy is actually enforced.
- [ ] Add a **PodDisruptionBudget** for services with more than one replica.
- [ ] Expose Order API through **Ingress** or **Gateway API** (requires a `kind` config with `extraPortMappings`). Use a maintained controller such as Traefik or Envoy Gateway.
- [ ] Script the cluster lifecycle (`scripts/k8s-up.ps1`, `scripts/k8s-down.ps1`).
- [ ] Optional: try Skaffold or Tilt for automatic rebuild and redeploy.

**Done when:** a load test makes the autoscaler add Pods, and a rolling update finishes with no failed requests.

---

## Later: cloud

After stages A–D, deploy the same system to a managed cluster (AKS, EKS or GKE) and describe the infrastructure with **Terraform**. Check pricing first and destroy resources when you finish.
