# .NET Microservices Playground

**Goal:** in one day (6–8 hours), implement synchronous and asynchronous communication between microservices, and run them in Docker Compose and Kubernetes.

## Architecture

```text
Client → Order API → Product API (HTTP/REST)
             │
             └→ RabbitMQ → Notification Worker (OrderCreated)
```

## 1. Services

- [Done] **Product.Api** — ASP.NET Core Minimal API, 4 products (Id, Name, Price) in SQLite (EF Core, migrations + seed with fixed GUIDs).
  - `GET /products`
  - `GET /products/{id}`
- [Done] **Order.Api** — ASP.NET Core Minimal API, orders in SQLite (EF Core) (Id, ProductId, Quantity, TotalPrice).
  - `POST /orders` — accepts ProductId and Quantity.
  - `GET /orders`
  - `GET /orders/{id}`
- [Done] **Notification.Worker** — .NET Worker Service (`dotnet new worker`), no HTTP endpoints. Logs received events.
- [Done] **Contracts** — Class Library with the shared `OrderCreatedEvent` contract (OrderId, ProductName, Quantity, TotalPrice, CreatedAt).

## 2. Communication

- [Done] **Synchronous:** Typed HttpClient — Order API requests the product from Product API, checks that it exists and calculates TotalPrice.
- [ ] Add a timeout, Quantity validation and handling of Product API unavailability. (Partially: `AddStandardResilienceHandler` + timeout are in place; Quantity validation and a 503 response when Product API is unavailable are not yet.)
- [Done] **Asynchronous:** RabbitMQ + MassTransit — after an order is created, Order API publishes `OrderCreatedEvent` (OrderId, ProductName, Quantity, TotalPrice, CreatedAt).
- [Done] Notification Worker receives the event via `IConsumer<OrderCreatedEvent>` (`ConfigureEndpoints`) and logs it. Order API does not wait for the consumer to finish.
- [Done] Configure a durable queue and verify that messages are processed after a Worker restart.

## 3. Docker

- [Done] Multi-stage Dockerfile for each of the three services.
- [Done] `compose.yaml`: Product API, Order API, Notification Worker, RabbitMQ Management; named volumes for SQLite (`/data`).
- [Done] Configure service and RabbitMQ addresses via environment variables (`ProductApi__Url`, `RabbitMq__*`, typed options with fail-fast validation); use container DNS names instead of localhost.
- [Done] Add health checks for the APIs and RabbitMQ.
- [Done] Run the whole system with `docker compose up --build` and verify it using `requests.http`.

## 4. Kubernetes (local, kind)

- [Done] Create a cluster and load the local Docker images (`kind load docker-image`).
- [Done] Deployment for each service and RabbitMQ.
- [Done] ClusterIP Service for Order API, Product API and RabbitMQ. The Worker does not need a Service.
- [Done] ConfigMap for configuration, Secret for RabbitMQ credentials.
- [Done] Readiness/liveness probes for the APIs; health checks for RabbitMQ.
- [Done] Deploy with `kubectl apply -f k8s/` and access Order API via `kubectl port-forward`.

## 5. Experiments

- [Done] Create an order and verify the HTTP call and the consumer log.
- [Done] Shut down Product API — verify the timeout and error handling.
- [Done] After creating the durable queue, shut down the Worker, create an order, start the Worker — verify the accumulated messages.
- [Done] Scale the Worker to 3 replicas — verify Competing Consumers.
- [ ] Delete a Pod — verify self-healing.
