# Khanara

**🌐 Live site: [khanara-940992710588.us-central1.run.app](https://khanara-940992710588.us-central1.run.app)**: running on Google Cloud Run + Cloud SQL, provisioned with Terraform ([plan](docs/gcp-deployment-plan.md)). The custom domain [khanara.shop](https://khanara.shop) is being connected. Previously deployed on Azure App Service + Azure SQL ([screenshots](#previously-azure-app-service)). See the [demo gif](assets/khanara.gif) below.

A home-cooked food marketplace connecting home cooks with food enthusiasts, specializing in Asian and Arabian cuisines.

[![CI/CD](https://github.com/isomer04/khanara/actions/workflows/ci.yml/badge.svg)](https://github.com/isomer04/khanara/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Angular](https://img.shields.io/badge/Angular-21-DD0031?logo=angular&logoColor=white)](https://angular.dev/)
[![TypeScript](https://img.shields.io/badge/TypeScript-5.9-3178C6?logo=typescript&logoColor=white)](https://www.typescriptlang.org/)
[![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-4-06B6D4?logo=tailwindcss&logoColor=white)](https://tailwindcss.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-EF_Core_10-4169E1?logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![Google Cloud](https://img.shields.io/badge/Google_Cloud-Cloud_Run-4285F4?logo=googlecloud&logoColor=white)](docs/gcp-deployment-plan.md)
[![Terraform](https://img.shields.io/badge/Terraform-IaC-844FBA?logo=terraform&logoColor=white)](infra/terraform)
[![Stripe](https://img.shields.io/badge/Stripe-51-635BFF?logo=stripe&logoColor=white)](https://stripe.com/)
[![Cloudinary](https://img.shields.io/badge/Cloudinary-images-3448C5?logo=cloudinary&logoColor=white)](https://cloudinary.com/)

### Demo

Here's a walkthrough of the app:

![Khanara demo](assets/khanara.gif)

---

## What is Khanara?

Khanara lets home cooks list their dishes, set daily portions, and receive orders — while customers browse authentic home-cooked meals nearby, track their order in real time, and chat directly with cooks.

---

## Features

- **Browse & discover** dishes by cuisine, dietary tags, and cook rating
- **Real-time order tracking** with live status updates via SignalR
- **In-app messaging** between customers and cooks per order
- **Daily portion control** — automatic inventory with per-batch limits
- **Cook profiles** with cuisines, service zones, and ratings
- **Reviews & ratings** with cook replies
- **Favorites** and multi-item cart
- **Admin panel** for viewing users and managing roles
- **Role-based access** — `Eater`, `Cook`, `Moderator`, `Admin`

---

## Architecture

One Cloud Run container serves the Angular app, the API and the SignalR hub.

```mermaid
flowchart LR
  browser["Browser<br/>Angular SPA"] -->|"REST /api"| api
  browser <-->|"SignalR /hubs/order"| hub
  subgraph run["Cloud Run container (ASP.NET Core)"]
    api["API controllers"] -->|"status and messages"| hub["OrderHub"]
    api --> data["Services and EF Core"]
    hub --> data
  end
  data --> db[("PostgreSQL<br/>Cloud SQL")]
  data -->|"photos"| cloudinary["Cloudinary"]
  data -->|"checkout and refunds<br/>(API only, not in the UI yet)"| stripe["Stripe"]
  stripe -->|"webhook"| api
  scheduler["Cloud Scheduler"] -->|"POST /api/jobs"| api
```

More detail in [docs/architecture.md](docs/architecture.md).

---

## Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 24 (LTS)](https://nodejs.org/)
- [Docker](https://www.docker.com/) (runs the PostgreSQL database)
- [Cloudinary account](https://cloudinary.com/) (required for photo uploads)

### Database

PostgreSQL runs in Docker. Set a password and start the container:

```bash
# Create a .env file in the repo root (docker-compose.yml reads it; it is gitignored)
echo POSTGRES_PASSWORD=YourStrong!Passw0rd > .env
docker compose up -d
```

PostgreSQL listens on `localhost:5433`.

### Backend

```bash
cd backend
copy appsettings.Development.json.example appsettings.Development.json
# Fill in the Postgres password, TokenKey (64+ chars), Cloudinary, Stripe, and CORS values
dotnet ef database update
dotnet run
```

API: `https://localhost:7071` · Swagger: `https://localhost:7071/swagger`

### Frontend

```bash
cd client
npm install
npm start
```

App: `https://localhost:5444`

### Tests

```bash
# Frontend
cd client && npm run test:ci

# Backend
cd backend/Khanara.API.Tests && dotnet test
```

---

## Deployment

**Live on Google Cloud at [khanara-940992710588.us-central1.run.app](https://khanara-940992710588.us-central1.run.app)** (custom domain [khanara.shop](https://khanara.shop) coming soon). One Cloud Run container (API + SPA) uses request-based billing and scales to zero, with Cloud SQL for PostgreSQL, Secret Manager, Cloud Scheduler for background jobs, and Cloud DNS. Infrastructure is defined in [`infra/terraform/`](infra/terraform). Cloud SQL and supporting services retain ongoing costs; figures in the [GCP deployment plan](docs/gcp-deployment-plan.md) are historical planning estimates, not a current bill or guaranteed savings.

The cost-optimization changes use a smaller .NET runtime, pause order/chat connections after 30 seconds in a hidden tab, and add bounded retries for safe reads and initial live connections. Returning to a tab restores missed updates and preserves drafts. Docker reported **432 MB → 329 MB** for baseline and optimized local image storage (~24% less); monthly savings and cold-start latency were not measured. See the [implementation plan](docs/plans/reduce-hosting-costs.md) and [ADRs](docs/adr/README.md) for the decisions, tradeoffs and validation.

When CI passes on `main`, [`deploy-gcp.yml`](.github/workflows/deploy-gcp.yml) builds the Docker image, pushes it to Artifact Registry and rolls out a new revision. It authenticates through **Workload Identity Federation**, so no service-account keys are stored. See [docs/deployment.md](docs/deployment.md) for environment variables, Stripe webhooks and the security checklist.

### Previously: Azure App Service

Before moving to Google Cloud, the app ran at `khanara.azurewebsites.net` on **Azure App Service** (Linux, .NET 10) with **Azure SQL Database**. Every push to `main` built and deployed through GitHub Actions using **OIDC federated credentials**, so no publish-profile secrets were stored. It went offline when the Azure free tier expired. The screenshots below (also in [docs/screenshots/](docs/screenshots/)) show that deployment: the Azure overview (healthy web app on Linux/.NET 10), the Deployment Center activity log and the GitHub Actions CI/CD runs.

| | |
|---|---|
| ![Azure App Service overview — web app healthy and running on .NET 10](docs/screenshots/image-1.png) | ![Azure Deployment Center — successful deployments by isomer04](docs/screenshots/image-2.png) |
| **Azure App Service overview** — khanara web app, Linux, .NET 10, last deploy June 10, 2026 | **Azure Deployment Center** — push and OneDeploy history, all succeeded |

![GitHub Actions — CI/CD pipeline runs for khanara](docs/screenshots/image-3.png)

---

## Documentation

| Guide | Description |
|---|---|
| [docs/configuration.md](docs/configuration.md) | All config keys, environment variables, and secrets |
| [docs/api-reference.md](docs/api-reference.md) | Endpoint reference, auth, roles, pagination, error shapes |
| [docs/architecture.md](docs/architecture.md) | System diagram, layer structure, auth flow, domain entities |
| [docs/adr/README.md](docs/adr/README.md) | Accepted architecture decisions, alternatives, consequences and revisit criteria |
| [docs/plans/reduce-hosting-costs.md](docs/plans/reduce-hosting-costs.md) | Cost-optimization implementation plan, validation evidence and rollout |
| [docs/gcp-deployment-plan.md](docs/gcp-deployment-plan.md) | Google Cloud architecture, costs, Terraform layout, first-time runbook |
| [docs/deployment.md](docs/deployment.md) | Production build, database migration, Stripe webhooks, security checklist |
| [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md) | Branching, commit style, PR guidelines, code standards |

---

## Project Structure

```
khanara/
├── .github/workflows/    # CI: build, test, lint, Trivy scan
├── backend/              # ASP.NET Core API (Controllers, Data, Services, SignalR)
│   └── Khanara.API.Tests/# xUnit tests (unit, integration)
├── client/               # Angular SPA (features, core, shared, types)
├── docs/                 # Guides, architecture decisions (adr/), implementation plans (plans/)
├── scripts/              # Isolated production-container smoke check
├── infra/terraform/      # GCP infrastructure (bootstrap + prod stacks)
├── Dockerfile            # Angular build → .NET publish → runtime image
├── LICENSE
└── README.md
```

---

## Contributing

Read [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md) before opening a PR.

---

## License

[MIT](LICENSE)
