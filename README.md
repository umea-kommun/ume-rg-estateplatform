# ume-rg-estateplatform

Umeå Kommun's estate platform: an ASP.NET Core API plus the internal
Fastighetsportalen Vue application.

## Overview

The repository contains two separately deployed applications that are commonly
changed together:

- **EstateService** brokers estate data and work orders between Umeå Kommun's
  internal systems and Pythagoras.
- **Fastighetsportalen** is an internal-only SPA for finding estates, buildings,
  rooms and documents, and for submitting fault reports, orders and changed
  space requirements.

## Technology Stack

- **.NET 10 / ASP.NET Core**
- **Entity Framework Core** - Persistence layer
- **Pythagoras API** - External data source integration
- **Azure Blob Storage** - Synced building image originals, cached image variants, and file storage
- **Azure OpenAI** - AI-assisted features
- **FusionCache** - Distributed L1/L2 caching for image variants and other heavy reads
- **Polly / Microsoft.Extensions.Http.Resilience** - Retry and circuit breaker policies
- **JWT Bearer Authentication** - API authentication
- **Swagger / Swashbuckle** - OpenAPI documentation
- **Application Insights / OpenTelemetry** - Telemetry
- **xUnit + Shouldly** - Testing
- **Vue 3 + TypeScript** - Frontend application
- **Vuetify 4 + Vite 6** - Frontend UI and build tooling
- **Vitest + Vue Test Utils** - Frontend testing
- **Bicep** - Infrastructure as Code
- **Azure DevOps** - CI/CD Pipelines

## Project Structure

```
src/ume-app-estateservice/
├── Umea.se.EstateService.API/           # Main API project (ASP.NET Core)
├── Umea.se.EstateService.Logic/         # Business logic layer
├── Umea.se.EstateService.ServiceAccess/ # External service integration (Pythagoras)
├── Umea.se.EstateService.DataStore/     # EF Core persistence layer
├── Umea.se.EstateService.Shared/        # Shared utilities and models
├── Umea.se.EstateService.Test/          # Unit and integration tests
├── Umea.se.Toolkit.Images/              # Shared image processing library
└── docs/                                # Additional API documentation
src/ume-stapp-estateplatform/             # Fastighetsportalen Vue SPA
iac/                                     # Infrastructure as Code (Bicep)
pipelines/                               # Azure DevOps pipeline definitions
```

## Getting Started

### Prerequisites

- .NET 10 SDK
- Node.js and npm for Fastighetsportalen
- IDE of choice (Visual Studio, JetBrains Rider, or Visual Studio Code)
- Access to Pythagoras API credentials
- Access to an Azure Key Vault with the required secrets (see Configuration)
- Access to Umeå Kommun's Azure DevOps NuGet feeds might make things easier. As of writing this is not public (yet)

### Installation

1. Clone the repository:
```bash
git clone https://github.com/[organization]/ume-rg-estateplatform.git
cd ume-rg-estateplatform
```

2. Restore backend dependencies:
```bash
dotnet restore
```

3. Configure NuGet package sources:
   - The project uses custom NuGet feeds from Umeå Kommun's Azure DevOps
   - Ensure you have access to the required package sources (see `NuGet.Config`)

4. Configure your application settings:
   - With Key Vault access nothing needs changing: secrets resolve through the `@KeyVault(...)` placeholders
   - Otherwise set local values with `dotnet user-secrets` (run from `src/ume-app-estateservice/Umea.se.EstateService.API`), e.g. `dotnet user-secrets set "Pythagoras:ApiKey" "<key>"`
   - Never put real keys or connection strings in a tracked `appsettings*.json`; `AppSettingsSecretGuardTests` fails the test run if you do

5. Build and run EstateService:
```bash
dotnet build
dotnet run --project src/ume-app-estateservice/Umea.se.EstateService.API
```

6. Install, test, and run Fastighetsportalen:

```bash
cd src/ume-stapp-estateplatform
npm ci
npm test
npm run serve
```

The Vite development server runs on port 8080. The checked-in `.env` targets
the development EstateService; use an uncommitted `.env.local` override for a
local API. See the [frontend README](src/ume-stapp-estateplatform/README.md) for
its environment, auth, and feature-gating details.

## Configuration

Most secrets are resolved from Azure Key Vault via the `@KeyVault(...)` placeholders in `appsettings.json`. Before running the application, ensure you have configured:

- **Key Vault**: `KeyVaultUrl` and credentials (DefaultAzureCredential) with access to the required secrets
- **Database**: `ConnectionStrings:EstateService` for the EF Core data store
- **Pythagoras API**: `Pythagoras:ApiKey` and `Pythagoras:BaseUrl`
- **Authentication**: `Authentication:TokenServiceUrl` and `Authentication:Audience` for JWT bearer auth, plus `Api:Keys`
- **Azure OpenAI**: `OpenAI:Endpoint` and `OpenAI:Model` (no endpoint means no AI). What the AI produces is set by `WorkOrder:Analysis:Title`, `:Categorization` and `:Visibility`, each on its own; with all off no AI call is made. `Features` only holds what users can see or use. A generated title is shown to the reporter right away, but visibility is separate from showing: `Visibility` only assesses fault reports, and listing them on a building is gated by the `BuildingWorkOrders` feature flag (assess without listing to evaluate the AI unseen), with `WorkOrder:PublicHiddenCategoryIds` as a hard block list and `WorkOrder:PublicMaxAgeDays` as the listing window. The endpoint is the centralized AI Foundry resource `ume-aif-general-{env}` in `ume-rg-general` (published to Key Vault as `openai-endpoint` by IaC); `OpenAI:Model` is the deployment name there (`ume-aifd-gpt54mini-{env}`). The app authenticates with `DefaultAzureCredential`, so local runs need the *Cognitive Services OpenAI User* role on that resource
- **Images**: `ImageCache:BlobServiceUrl` and `ImageCache:BlobContainerName` for durable synced image originals and FusionCache-backed variants
- **Work orders**: `WorkOrder:FileStorage`, `WorkOrder:FileStorageContainer`, and processing/validation settings
- **Data sync**: `DataSync:Schedule` cron expressions
- **Application Insights**: `ApplicationInsights:ConnectionString`
- **CORS**: `Cors:AllowedOrigins` for your front-end origins
- **NuGet Authentication**: Access to Umeå Kommun's private package feeds

> **Note**: The Infrastructure as Code (IaC) and CI/CD pipelines included in this repository are specifically configured for Umeå Kommun's deployment environment. If you plan to use this solution in a different environment, you will need to configure your own deployment setup and Key Vault.

Additional API documentation lives in [`src/ume-app-estateservice/docs/`](src/ume-app-estateservice/docs/).

## Development Environment

### Package Sources

The project uses multiple NuGet package sources:
- **nuget.org**: Public NuGet packages
- **Umea.se**: Umeå Kommun's internal package feed
- **turkos.umea.se**: Additional internal packages

Ensure you have proper authentication configured for the private feeds.

## Contributing

We welcome contributions to improve this project. Please follow these guidelines:

### Pull Request Process

- **Target Branch**: All pull requests must be made to the `main` branch
- **Squash Commits**: All commits will be squashed when merging to maintain a clean commit history
- **Code Review**: All pull requests require review before merging

### Workflow

1. Create a feature branch from `main`
2. Make your changes following the established coding standards (see `.editorconfig`)
3. Ensure all tests pass and code analysis rules are satisfied
4. Commit with clear, descriptive messages
5. Open a pull request targeting the `main` branch
6. Address any feedback from code review
7. Once approved, your PR will be squashed and merged

## Code Quality

This project follows strict code quality standards enforced through:

- **EditorConfig**: Consistent code formatting and style rules
- **Code Analysis**: Extensive CA (Code Analysis) rules for best practices
- **SonarLint**: Additional static code analysis is preferred
- **File-scoped namespaces**: Modern C# namespace declarations
- **Warnings as errors**: Enabled in the API, DataStore, and image toolkit
  projects; other projects must still build without new warnings

Key coding standards:
- Explicit type declarations are preferred over `var` and enforced by `.editorconfig`
- Mandatory curly braces for all code blocks
- File-scoped namespace declarations
- Comprehensive CA rules for performance and maintainability


## Deployment

> **Important**: The deployment infrastructure included in this repository is tailored for Umeå Kommun's specific environment. External users must configure their own:
> - Infrastructure as Code (IaC) templates
> - CI/CD pipelines
> - Environment configurations
> - Security settings
> - Key Vaults and secrets

## Support

For questions or issues related to this project, please:

1. Check existing issues in the repository
2. Create a new issue with detailed information about your problem

## License

This project is licensed under the AGPL-3.0 License - see the [LICENSE](LICENSE) file for details.

Copyright (c) 2025 Umea Kommun

## Team

Developed and maintained by Team Turkos at Umeå Kommun.

---
 
